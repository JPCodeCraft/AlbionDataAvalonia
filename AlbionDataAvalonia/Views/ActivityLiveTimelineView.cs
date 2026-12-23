using AlbionDataAvalonia.Localization;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Input;
using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Items;
using AlbionDataAvalonia.Ui;
using AlbionDataAvalonia.ViewModels;
using AlbionDataAvalonia.Views.Controls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace AlbionDataAvalonia.Views;

public sealed record ActivityTimelineReplayRequest(string ContextKey, DateTime WindowStartUtc, DateTime WindowEndUtc);

/// <summary>A presentation-only rolling view with event tooltips and optional history replay.</summary>
public sealed class ActivityLiveTimelineView : UserControl
{
    public static readonly StyledProperty<ActivityLiveTimelineSnapshot?> SnapshotProperty =
        AvaloniaProperty.Register<ActivityLiveTimelineView, ActivityLiveTimelineSnapshot?>(nameof(Snapshot));
    public static readonly StyledProperty<ICommand?> OpenEncounterCommandProperty =
        AvaloniaProperty.Register<ActivityLiveTimelineView, ICommand?>(nameof(OpenEncounterCommand));
    public static readonly StyledProperty<ActivityTimelineChartMode> ChartModeProperty =
        AvaloniaProperty.Register<ActivityLiveTimelineView, ActivityTimelineChartMode>(nameof(ChartMode));
    public static readonly StyledProperty<int> WindowMinutesProperty =
        AvaloniaProperty.Register<ActivityLiveTimelineView, int>(nameof(WindowMinutes), 5);
    public static readonly StyledProperty<bool> IsRollingProperty =
        AvaloniaProperty.Register<ActivityLiveTimelineView, bool>(nameof(IsRolling), true);
    public static readonly StyledProperty<bool> ShowWindowSelectorProperty =
        AvaloniaProperty.Register<ActivityLiveTimelineView, bool>(nameof(ShowWindowSelector), true);
    public static readonly StyledProperty<string> TitleProperty =
        AvaloniaProperty.Register<ActivityLiveTimelineView, string>(nameof(Title), "");
    public static readonly StyledProperty<bool> ShowReplayControlsProperty =
        AvaloniaProperty.Register<ActivityLiveTimelineView, bool>(nameof(ShowReplayControls));
    public static readonly StyledProperty<ActivityLiveTimelineSnapshot?> ReplaySnapshotProperty =
        AvaloniaProperty.Register<ActivityLiveTimelineView, ActivityLiveTimelineSnapshot?>(nameof(ReplaySnapshot));
    public static readonly StyledProperty<ICommand?> ReplayWindowCommandProperty =
        AvaloniaProperty.Register<ActivityLiveTimelineView, ICommand?>(nameof(ReplayWindowCommand));
    public static readonly StyledProperty<bool> IsCompactProperty =
        AvaloniaProperty.Register<ActivityLiveTimelineView, bool>(nameof(IsCompact));
    // The map's tooltips list as many items or mobs before "and N more".
    private const int TooltipEntriesShown = 6;
    private readonly ActivityLiveTimelineCanvas canvas = new();
    private readonly Canvas tooltipLayer = new() { IsHitTestVisible = false, ClipToBounds = false };
    private readonly Border tooltipPanel = new()
    {
        IsVisible = false,
        IsHitTestVisible = false,
        Padding = new Thickness(10, 8),
        CornerRadius = new CornerRadius(ChartDrawing.TooltipRadius),
        BorderThickness = new Thickness(1)
    };
    private readonly SegmentedSelector mode = new()
    {
        ItemsSource = new[] { new Option<ActivityTimelineChartMode>(ActivityTimelineChartMode.Combat, AppText.Get("chart.mode.combat")),
            new(ActivityTimelineChartMode.Gathering, AppText.Get("chart.mode.gathering")), new(ActivityTimelineChartMode.Fame, AppText.Get("chart.mode.fame")) },
        SelectedIndex = 0
    };
    private readonly SegmentedSelector direction = new()
    {
        ItemsSource = new[] { new Option<bool>(false, AppText.Get("chart.dealt")), new Option<bool>(true, AppText.Get("chart.received")) },
        SelectedIndex = 0
    };
    private readonly ComboBox window = new()
    {
        Name = "ActivityTimelineWindow",
        ItemsSource = new[] { 5, 15, 30, 60, 120 }.Select(minutes => new Option<int>(minutes, minutes < 60
            ? AppText.Get("chart.minutes", ("count", minutes))
            : AppText.Get("chart.hours", ("count", minutes / 60)))).ToArray(),
        SelectedIndex = 0,
        Width = 108,
        Height = 32,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top
    };
    private readonly TextBlock titleText = new() { Classes = { "UiTitle" } };
    private readonly TextBlock stateText = new()
    {
        Classes = { "UiLabel" },
        TextWrapping = TextWrapping.NoWrap,
        VerticalAlignment = VerticalAlignment.Center,
        MaxWidth = 200,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    private readonly WrapPanel legends = new();
    private readonly DispatcherTimer renderTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly Stopwatch sinceSnapshot = new();
    private readonly Stopwatch replayClock = new();
    private readonly Stopwatch sinceReplayRequest = new();
    private readonly Button playReplay = ReplayButton(AppText.Get("chart.replay"), "ActivityReplayPlay");
    private readonly Button overviewReplay = ReplayButton(AppText.Get("chart.overview"), "ActivityReplayOverview");
    private readonly Button restartReplay = ReplayButton(AppText.Get("chart.restart"), "ActivityReplayRestart");
    private readonly ComboBox replaySpeedSelector = new()
    {
        Name = "ActivityReplaySpeed",
        ItemsSource = new[] { new Option<double>(1, "1×"), new Option<double>(2, "2×"), new Option<double>(4, "4×"), new Option<double>(8, "8×") },
        SelectedIndex = 0,
        Width = 74,
        Height = 32,
        Margin = new Thickness(6, 0, 0, 0)
    };
    private readonly Slider replaySeek = new() { Name = "ActivityReplaySeek", Minimum = 0, Maximum = 1, IsEnabled = false, MinWidth = 120 };
    private readonly TextBlock replayPosition = new() { Classes = { "UiLabel" }, VerticalAlignment = VerticalAlignment.Center, MinWidth = 105, TextAlignment = TextAlignment.Right };
    private readonly Grid replaySeekRow = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10, IsVisible = false };
    private readonly WrapPanel replayActions = new() { IsVisible = false };
    private readonly ActionRow heading = new() { Spacing = 0 };
    private readonly Border frame = new() { Classes = { "UiCard" } };
    private ActivityLiveTimelineSnapshot? latest;
    private ActivityLiveTimelineSnapshot? replayFrame;
    private ActivityTimelineReplayRequest? lastReplayRequest;
    private DateTime replayCursorUtc;
    private double replaySpeed = 1;
    private bool replayMode;
    private bool replayPlaying;
    private bool replayScrubbing;
    private bool updatingReplayPosition;

    public ActivityLiveTimelineSnapshot? Snapshot { get => GetValue(SnapshotProperty); set => SetValue(SnapshotProperty, value); }
    public ICommand? OpenEncounterCommand { get => GetValue(OpenEncounterCommandProperty); set => SetValue(OpenEncounterCommandProperty, value); }
    public ActivityTimelineChartMode ChartMode { get => GetValue(ChartModeProperty); set => SetValue(ChartModeProperty, value); }
    public int WindowMinutes { get => GetValue(WindowMinutesProperty); set => SetValue(WindowMinutesProperty, value); }
    public bool IsRolling { get => GetValue(IsRollingProperty); set => SetValue(IsRollingProperty, value); }
    public bool ShowWindowSelector { get => GetValue(ShowWindowSelectorProperty); set => SetValue(ShowWindowSelectorProperty, value); }
    public string Title { get => GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public bool ShowReplayControls { get => GetValue(ShowReplayControlsProperty); set => SetValue(ShowReplayControlsProperty, value); }
    public ActivityLiveTimelineSnapshot? ReplaySnapshot { get => GetValue(ReplaySnapshotProperty); set => SetValue(ReplaySnapshotProperty, value); }
    public ICommand? ReplayWindowCommand { get => GetValue(ReplayWindowCommandProperty); set => SetValue(ReplayWindowCommandProperty, value); }
    // Compact charts drop the heading controls, as in the streamer window. The plot keeps its fixed geometry.
    public bool IsCompact { get => GetValue(IsCompactProperty); set => SetValue(IsCompactProperty, value); }

    public ActivityLiveTimelineView()
    {
        mode.SelectionChanged += (_, _) =>
        {
            if (mode.SelectedItem is Option<ActivityTimelineChartMode> option) SetCurrentValue(ChartModeProperty, option.Value);
        };
        direction.SelectionChanged += (_, _) =>
        {
            canvas.ShowReceived = direction.SelectedIndex == 1;
            UpdateMode();
        };
        window.SelectionChanged += (_, _) =>
        {
            if (window.SelectedItem is Option<int> option) SetCurrentValue(WindowMinutesProperty, option.Value);
        };
        ToolTip.SetTip(window, AppText.Get("chart.rangeTip"));
        playReplay.Click += (_, _) => ToggleReplay();
        overviewReplay.Click += (_, _) => ResetReplay();
        restartReplay.Click += (_, _) => StartReplay();
        replaySpeedSelector.SelectionChanged += (_, _) =>
        {
            HoldReplayCursor();
            replaySpeed = (replaySpeedSelector.SelectedItem as Option<double>)?.Value ?? 1;
            UpdateReplayClock();
        };
        ToolTip.SetTip(replaySpeedSelector, AppText.Get("chart.speedTip"));
        replaySeek.PropertyChanged += (_, change) =>
        {
            if (change.Property != Slider.ValueProperty || updatingReplayPosition || !replayMode || latest == null) return;
            SetReplayCursor(latest.WindowStartUtc.AddSeconds(replaySeek.Value));
            RequestReplayWindow(false);
            DrawLatest();
            UpdateState();
        };
        replaySeek.AddHandler(PointerPressedEvent, (_, _) =>
        {
            HoldReplayCursor();
            replayScrubbing = true;
            UpdateReplayClock();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        replaySeek.AddHandler(PointerReleasedEvent, (_, _) => FinishSeeking(), RoutingStrategies.Bubble, handledEventsToo: true);
        replaySeek.PointerCaptureLost += (_, _) => FinishSeeking();
        replaySeek.KeyUp += (_, _) => RequestReplayWindow(true);
        replayActions.Children.Add(playReplay);
        replayActions.Children.Add(overviewReplay);
        replayActions.Children.Add(restartReplay);
        replayActions.Children.Add(replaySpeedSelector);
        replaySeekRow.Children.Add(replaySeek);
        replaySeekRow.Children.Add(replayPosition);
        Grid.SetColumn(replayPosition, 1);
        var headingContent = new WrapPanel { Orientation = Orientation.Horizontal };
        headingContent.Children.Add(new StackPanel
        {
            Spacing = 3,
            Margin = new Thickness(0, 0, 24, 8),
            Width = 190,
            Children = { titleText, stateText }
        });
        var actions = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        mode.Margin = new Thickness(0, 0, 8, 8);
        direction.Margin = new Thickness(0, 0, 12, 8);
        window.Margin = new Thickness(12, 0, 0, 8);
        replayActions.Margin = new Thickness(0, 0, 0, 8);
        actions.Children.Add(mode);
        actions.Children.Add(direction);
        headingContent.Children.Add(actions);
        heading.Children.Add(headingContent);
        // How much time shows, or the replay, on the right. They move under the heading when there is no room.
        heading.Children.Add(new WrapPanel { ItemsAlignment = WrapPanelItemsAlignment.End, Children = { replayActions, window } });

        // The tooltip shares the chart's host rather than its clipped drawing surface. Keeping
        // the entire overlay out of hit testing lets pointer movement continue through it.
        UiPalette.Bind(tooltipPanel, Border.BackgroundProperty, "UiTooltipBrush");
        UiPalette.Bind(tooltipPanel, Border.BorderBrushProperty, "UiBorderStrongBrush");
        tooltipLayer.Children.Add(tooltipPanel);
        var chartHost = new Grid { ClipToBounds = false, Children = { canvas, tooltipLayer } };
        frame.Child = new StackPanel { Spacing = 6, Children = { heading, replaySeekRow, legends, chartHost } };
        Content = frame;
        canvas.InspectionChanged += ShowTooltip;
        canvas.EncounterSelected += id => { if (OpenEncounterCommand?.CanExecute(id) == true) OpenEncounterCommand.Execute(id); };
        renderTimer.Tick += (_, _) => RenderTick();
        AttachedToVisualTree += (_, _) => { renderTimer.Start(); UpdateReplayClock(); };
        DetachedFromVisualTree += (_, _) =>
        {
            HoldReplayCursor();
            replayClock.Stop();
            renderTimer.Stop();
            canvas.ClearInspection();
        };
        UpdateMode();
    }

    private void RenderTick()
    {
        UpdateReplayClock();
        if (!IsEffectivelyVisible || TopLevel.GetTopLevel(this) is Window { WindowState: WindowState.Minimized }) return;
        if (replayMode)
        {
            if (replayPlaying && ReplayCursorUtc() >= latest!.WindowEndUtc)
            {
                HoldReplayCursor();
                replayPlaying = false;
                UpdateReplayClock();
                RequestReplayWindow(true);
            }
            else RequestReplayWindow(false);
            DrawLatest();
            UpdateState();
        }
        else if (IsRolling) DrawLatest();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ChartModeProperty) { UpdateMode(); return; }
        if (change.Property == IsCompactProperty)
        {
            heading.IsVisible = !IsCompact;
            frame.Padding = new Thickness(IsCompact ? 8 : 12);
            return;
        }
        if (change.Property == ReplaySnapshotProperty)
        {
            var value = ReplaySnapshot;
            if (!replayMode || value == null || lastReplayRequest == null ||
                value.ContextKey != lastReplayRequest.ContextKey || value.WindowStartUtc != lastReplayRequest.WindowStartUtc ||
                value.WindowEndUtc != lastReplayRequest.WindowEndUtc || value.WindowEndUtc > ReplayCursorUtc()) return;
            replayFrame = value;
            DrawLatest();
            return;
        }
        if (change.Property == ReplayWindowCommandProperty) { RequestReplayWindow(true); UpdateState(); return; }
        if (change.Property == ShowReplayControlsProperty)
        {
            if (!ShowReplayControls) ResetReplay();
            UpdateState();
            return;
        }
        if (change.Property == WindowMinutesProperty || change.Property == IsRollingProperty ||
            change.Property == ShowWindowSelectorProperty || change.Property == TitleProperty)
        {
            HoldReplayCursor();
            window.SelectedIndex = WindowMinutes switch { 15 => 1, 30 => 2, 60 => 3, 120 => 4, _ => 0 };
            if (IsRolling && replayMode) ResetReplay();
            RefreshDisplay();
            if (change.Property == WindowMinutesProperty) RequestReplayWindow(true);
            return;
        }
        if (change.Property != SnapshotProperty) return;
        var snapshot = Snapshot;
        var contextChanged = snapshot?.ContextKey != latest?.ContextKey || snapshot?.HasContext != latest?.HasContext ||
            snapshot?.SessionId != latest?.SessionId || snapshot?.Scope != latest?.Scope || snapshot?.Categories != latest?.Categories;
        latest = snapshot;
        sinceSnapshot.Restart();
        if (contextChanged)
        {
            canvas.ClearInspection();
            ResetReplay();
        }
        else if (replayMode) SetReplayCursor(ReplayCursorUtc());
        DrawLatest();
        UpdateState();
    }

    private void UpdateMode()
    {
        canvas.ChartMode = ChartMode;
        mode.SelectedIndex = (int)ChartMode;
        direction.IsVisible = ChartMode == ActivityTimelineChartMode.Combat;
        legends.Children.Clear();
        foreach (var series in canvas.ModeSeries)
            legends.Children.Add(Legend(series, ChartMode == ActivityTimelineChartMode.Gathering ? AppText.Get("chart.perSecond", ("label", series.Label)) : series.Label));
        RefreshDisplay();
    }

    private void RefreshDisplay()
    {
        canvas.ClearInspection();
        UpdateReplayClock();
        DrawLatest();
        UpdateState();
    }

    private bool CanReplay => ShowReplayControls && !IsRolling && latest?.HasContext == true &&
        latest.WindowEndUtc > latest.WindowStartUtc && ReplayWindowCommand != null &&
        (latest.Markers.Count > 0 || latest.Encounters.Count > 0 || latest.Samples.Any(sample =>
            sample.DamageDealt > 0 || sample.DamageReceived > 0 || sample.HealingDone > 0 || sample.HealingReceived > 0 ||
            sample.GatheringQuantity > 0 || sample.FishingQuantity > 0 || sample.PveFame > 0 || sample.PvpFame > 0 ||
            sample.GatheringFame > 0 || sample.FishingFame > 0 || sample.UnknownFame > 0));

    private void ToggleReplay()
    {
        if (!CanReplay) return;
        if (!replayMode || ReplayCursorUtc() >= latest!.WindowEndUtc) { StartReplay(); return; }
        HoldReplayCursor();
        replayPlaying = !replayPlaying;
        UpdateReplayClock();
        RequestReplayWindow(true);
        DrawLatest();
        UpdateState();
    }

    private void StartReplay()
    {
        if (!CanReplay) return;
        replayClock.Reset();
        replayMode = true;
        replayPlaying = true;
        replayScrubbing = false;
        replayCursorUtc = latest!.WindowStartUtc;
        replayFrame = null;
        lastReplayRequest = null;
        sinceReplayRequest.Reset();
        canvas.ClearInspection();
        UpdateReplayClock();
        RequestReplayWindow(true);
        DrawLatest();
        UpdateState();
    }

    private void ResetReplay()
    {
        replayClock.Reset();
        replayMode = false;
        replayPlaying = false;
        replayScrubbing = false;
        replayFrame = null;
        lastReplayRequest = null;
        sinceReplayRequest.Reset();
        replayCursorUtc = latest?.WindowStartUtc ?? default;
        canvas.ClearInspection();
        DrawLatest();
        UpdateState();
    }

    private DateTime ReplayCursorUtc()
    {
        if (latest == null) return replayCursorUtc;
        var remaining = Math.Max(0, latest.WindowEndUtc.Ticks - replayCursorUtc.Ticks);
        var elapsed = Math.Min(remaining, replayClock.Elapsed.Ticks * replaySpeed);
        return new DateTime(Math.Clamp(replayCursorUtc.Ticks + (long)elapsed,
            latest.WindowStartUtc.Ticks, latest.WindowEndUtc.Ticks), DateTimeKind.Utc);
    }

    private void HoldReplayCursor()
    {
        if (!replayMode) return;
        replayCursorUtc = ReplayCursorUtc();
        replayClock.Reset();
    }

    private void SetReplayCursor(DateTime value)
    {
        if (latest == null) return;
        replayClock.Reset();
        replayCursorUtc = new DateTime(Math.Clamp(value.Ticks, latest.WindowStartUtc.Ticks, latest.WindowEndUtc.Ticks), DateTimeKind.Utc);
        // A grouped marker can include several later rewards. A backwards seek must wait for
        // evidence bounded to the new cursor rather than display amounts from that future group.
        if (replayFrame?.WindowEndUtc > replayCursorUtc) replayFrame = null;
        UpdateReplayClock();
    }

    private void UpdateReplayClock()
    {
        var shouldRun = replayMode && replayPlaying && !replayScrubbing &&
            IsEffectivelyVisible && renderTimer.IsEnabled;
        if (shouldRun && !replayClock.IsRunning) replayClock.Start();
        else if (!shouldRun && replayClock.IsRunning) HoldReplayCursor();
    }

    private void RequestReplayWindow(bool force)
    {
        if (!replayMode || latest == null || !CanReplay || (!force && sinceReplayRequest.IsRunning && sinceReplayRequest.Elapsed.TotalSeconds < 1)) return;
        var end = new DateTime(ReplayCursorUtc().Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, DateTimeKind.Utc);
        var start = new DateTime(Math.Max(DateTime.MinValue.Ticks, end.Ticks - ReplayWindowMinutes * TimeSpan.TicksPerMinute), DateTimeKind.Utc);
        var request = new ActivityTimelineReplayRequest(latest.ContextKey, start, end);
        if (!force && request == lastReplayRequest) return;
        if (ReplayWindowCommand?.CanExecute(request) != true) return;
        lastReplayRequest = request;
        sinceReplayRequest.Restart();
        ReplayWindowCommand.Execute(request);
    }

    private int ReplayWindowMinutes => WindowMinutes is 15 or 30 or 60 or 120 ? WindowMinutes : 5;

    private void FinishSeeking()
    {
        if (!replayScrubbing) return;
        replayScrubbing = false;
        UpdateReplayClock();
        RequestReplayWindow(true);
    }

    private ActivityLiveTimelineSnapshot? ReplayDisplay()
    {
        if (latest == null) return null;
        var cursor = ReplayCursorUtc();
        var start = new DateTime(Math.Max(DateTime.MinValue.Ticks, cursor.Ticks - ReplayWindowMinutes * TimeSpan.TicksPerMinute), DateTimeKind.Utc);
        return replayFrame is { } frame ? frame with
        {
            WindowStartUtc = start,
            WindowEndUtc = cursor,
            Encounters = frame.Encounters.Where(encounter => encounter.StartedAtUtc < frame.WindowEndUtc)
                .Select(encounter => encounter.LastCombatAtUtc <= frame.WindowEndUtc ? encounter :
                    encounter with { LastCombatAtUtc = frame.WindowEndUtc, State = ActivityState.Open }).ToArray()
        } :
            latest with { WindowStartUtc = start, WindowEndUtc = cursor, Samples = [], Markers = [], Encounters = [], Gaps = [] };
    }

    private DateTime LiveEndUtc()
    {
        if (latest is null) return DateTime.UtcNow;
        if (!IsRolling) return latest.WindowEndUtc;
        return new DateTime(Math.Min(DateTime.MaxValue.Ticks,
            latest.WindowEndUtc.Ticks + sinceSnapshot.Elapsed.Ticks), DateTimeKind.Utc);
    }

    private void ShowTooltip(ActivityLiveTimelineTooltip? tooltip, Point pointer)
    {
        if (tooltip is null)
        {
            tooltipPanel.IsVisible = false;
            return;
        }
        var availableWidth = Math.Max(1, canvas.Bounds.Width - 16);
        tooltipPanel.MaxWidth = Math.Min(384, availableWidth);
        var header = new WrapPanel { Orientation = Orientation.Horizontal };
        header.Children.Add(new TextBlock
        {
            Text = tooltip.Title,
            FontSize = ChartDrawing.TooltipTitleSize,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, 0, 12, 0),
            TextWrapping = TextWrapping.Wrap
        });
        if (!string.IsNullOrEmpty(tooltip.TimeText)) header.Children.Add(new TextBlock { Text = tooltip.TimeText, Classes = { "UiLabel" } });
        var content = new StackPanel { Spacing = 4, IsHitTestVisible = false };
        content.Children.Add(header);
        if (!string.IsNullOrEmpty(tooltip.ContextText)) content.Children.Add(TooltipLine(tooltip.ContextText, true));
        // Items and mobs show like the map's tooltips: icon, name and value, with the totals under them.
        var entries = tooltip.Entries ?? [];
        if (entries.Count > 0)
        {
            var rows = new StackPanel { Margin = new Thickness(0, 2) };
            foreach (var entry in entries.Take(TooltipEntriesShown)) rows.Children.Add(TooltipEntry(entry));
            content.Children.Add(rows);
            if (entries.Count > TooltipEntriesShown)
                content.Children.Add(TooltipLine(entries[0].Icon == ActivityTooltipIcon.Mob
                    ? AppText.Get("chart.moreMobs", ("count", entries.Count - TooltipEntriesShown))
                    : AppText.Get("chart.moreItems", ("count", entries.Count - TooltipEntriesShown)), true));
        }
        foreach (var line in tooltip.Lines) content.Children.Add(TooltipLine(line, entries.Count > 0));
        tooltipPanel.Child = content;
        tooltipPanel.IsVisible = true;
        tooltipPanel.Measure(new Size(availableWidth, double.PositiveInfinity));
        var size = tooltipPanel.DesiredSize;
        var left = Math.Clamp(pointer.X + 12, 8, Math.Max(8, canvas.Bounds.Width - size.Width - 8));
        var top = pointer.Y + 16;
        if (top + size.Height > canvas.Bounds.Height - 4) top = Math.Max(4, pointer.Y - size.Height - 12);
        Canvas.SetLeft(tooltipPanel, left);
        Canvas.SetTop(tooltipPanel, top);
    }

    private static Grid TooltipEntry(ActivityTooltipEntry entry)
    {
        var icon = new Image
        {
            Width = ChartDrawing.TooltipIconSize,
            Height = ChartDrawing.TooltipIconSize,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center
        };
        var mob = entry.Icon == ActivityTooltipIcon.Mob;
        if (mob) LazyMobImage.SetMobUniqueName(icon, entry.UniqueName);
        else
        {
            LazyItemImage.SetQuality(icon, entry.Quality);
            LazyItemImage.SetItemUniqueName(icon, entry.UniqueName);
        }
        var name = new TextBlock
        {
            Text = mob ? entry.Name : $"{entry.Name}{(entry.Quality > 1 ? $" ({UiText.Quality(entry.Quality)})" : "")} ×{UiFormat.Whole(entry.Count)}",
            FontSize = ChartDrawing.TooltipLineSize,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        var value = new TextBlock
        {
            Text = mob ? "×" + UiFormat.Whole(entry.Count) : entry.Unpriced > 0 && entry.Value <= 0 ? "no price" : UiFormat.Compact(entry.Value),
            FontSize = ChartDrawing.TooltipLineSize,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(name, 1);
        Grid.SetColumn(value, 2);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
            MinHeight = ChartDrawing.TooltipIconSize + 4,
            Children = { icon, name, value }
        };
    }

    private static TextBlock TooltipLine(string text, bool muted = false)
    {
        var line = new TextBlock { Text = text, FontSize = ChartDrawing.TooltipLineSize, TextWrapping = TextWrapping.Wrap };
        if (muted) line.Classes.Add("UiMuted");
        return line;
    }

    private void DrawLatest()
    {
        var display = replayMode ? ReplayDisplay() : latest;
        canvas.SetSnapshot(display, replayMode ? display?.WindowEndUtc ?? DateTime.UtcNow : LiveEndUtc());
    }

    private void UpdateState()
    {
        canvas.IsLive = IsRolling;
        canvas.IsReplay = replayMode;
        canvas.InvalidateVisual();
        window.IsVisible = IsRolling && ShowWindowSelector || replayMode && ShowReplayControls;
        replayActions.IsVisible = ShowReplayControls && !IsRolling;
        playReplay.IsEnabled = CanReplay;
        overviewReplay.IsVisible = replayMode;
        overviewReplay.IsEnabled = replayMode;
        restartReplay.IsVisible = replayMode;
        restartReplay.IsEnabled = replayMode && CanReplay;
        replaySeekRow.IsVisible = replayMode && replayActions.IsVisible;
        replaySpeedSelector.IsEnabled = CanReplay;
        replaySeek.IsEnabled = replayMode && CanReplay;
        var cursor = replayMode ? ReplayCursorUtc() : latest?.WindowStartUtc ?? default;
        var finished = replayMode && cursor >= latest!.WindowEndUtc;
        playReplay.Content = !replayMode || finished ? AppText.Get("chart.replay") : replayPlaying ? AppText.Get("chart.pause") : AppText.Get("chart.play");
        updatingReplayPosition = true;
        try
        {
            var total = latest == null ? 0 : Math.Max(0, (latest.WindowEndUtc - latest.WindowStartUtc).TotalSeconds);
            var elapsed = latest == null ? 0 : Math.Max(0, (cursor - latest.WindowStartUtc).TotalSeconds);
            replaySeek.Maximum = Math.Max(1, total);
            replaySeek.Value = Math.Min(total, elapsed);
            replayPosition.Text = UiFormat.Duration(elapsed) + " / " + UiFormat.Duration(total);
        }
        finally { updatingReplayPosition = false; }
        var windowTitle = WindowMinutes switch
        {
            60 => AppText.Get("chart.title.lastHour"),
            120 => AppText.Get("chart.title.lastHours", ("count", 2)),
            _ => AppText.Get("chart.title.lastMinutes", ("count", WindowMinutes))
        };
        titleText.Text = replayMode ? AppText.Get("chart.title.replay") : string.IsNullOrWhiteSpace(Title) ? IsRolling ? windowTitle : AppText.Get("chart.title.history") : Title;
        stateText.Text = latest?.HasContext != true ? AppText.Get("chart.state.waiting") : IsRolling
            ? AppText.Get("chart.state.live")
            : replayMode ? $"{UiFormat.LocalTime(cursor)} · " + (finished ? AppText.Get("chart.state.finished") : replayPlaying ? AppText.Get("chart.state.playing") : AppText.Get("chart.state.paused"))
            : $"{UiFormat.LocalTime(latest.WindowStartUtc)} – {UiFormat.LocalTime(latest.WindowEndUtc)}";
        if (latest?.IsPartial == true && IsRolling) stateText.Text += UiText.Separator + AppText.Get("chart.state.missing");
        var warnings = new List<string>();
        if (latest?.IsPartial == true) warnings.Add(AppText.Get("chart.partial"));
        if (latest?.IsTruncated == true) warnings.Add(AppText.Get("chart.truncated"));
        ToolTip.SetTip(stateText, warnings.Count > 0 ? string.Join("\n", warnings) : null);
    }

    // The same legend toggle as the map: a dot in the series color, faded while the series is hidden.
    private ToggleButton Legend(ActivityLiveTimelineCanvas.Series series, string label)
    {
        var toggle = new ToggleButton
        {
            Classes = { "UiLegend" },
            IsChecked = !canvas.HiddenSeries.Contains(series.Label),
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    new Ellipse { Width = 8, Height = 8, Fill = UiPalette.Brush(series.Color), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }
                }
            }
        };
        ToolTip.SetTip(toggle, series.ToggleTip);
        toggle.IsCheckedChanged += (_, _) =>
        {
            if (toggle.IsChecked == true) canvas.HiddenSeries.Remove(series.Label);
            else canvas.HiddenSeries.Add(series.Label);
            canvas.ClearInspection();
            canvas.InvalidateVisual();
        };
        return toggle;
    }

    private static Button ReplayButton(string label, string name) => new()
    {
        Name = name,
        Content = label,
        Height = 32,
        Margin = new Thickness(0, 0, 6, 0)
    };

}
