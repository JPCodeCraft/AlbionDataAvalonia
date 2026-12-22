using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Localization;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Ui;
using AlbionDataAvalonia.ViewModels;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using Avalonia.Threading;

namespace AlbionDataAvalonia.Views;

/// <summary>Bounded drawing of the rolling projection; has no capture or accounting logic.</summary>
internal sealed class ActivityLiveTimelineCanvas : Control
{
    private static readonly Series[] CombatDealtSeries =
    [
        new(AppText.Get("chart.series.damageDealt"), AppText.Get("chart.toggle.damageDealt"), ActivityPalette.Damage, sample => sample.DamageDealt),
        new(AppText.Get("chart.series.healingDone"), AppText.Get("chart.toggle.healingDone"), ActivityPalette.Healing, sample => sample.HealingDone)
    ];
    private static readonly Series[] CombatReceivedSeries =
    [
        new(AppText.Get("chart.series.damageReceived"), AppText.Get("chart.toggle.damageReceived"), ActivityPalette.Damage, sample => sample.DamageReceived),
        new(AppText.Get("chart.series.healingReceived"), AppText.Get("chart.toggle.healingReceived"), ActivityPalette.Healing, sample => sample.HealingReceived)
    ];
    // Fishing counts as gathering, as everywhere else; only its markers stay apart.
    private static readonly Series[] GatheringSeries =
    [
        new(AppText.Get("chart.series.gathering"), AppText.Get("chart.toggle.gathering"), ActivityPalette.Gathering, sample => sample.GatheringQuantity + sample.FishingQuantity)
    ];
    private static readonly Series[] FameSeries =
    [
        new(AppText.Get("chart.series.pveFame"), AppText.Get("chart.toggle.pveFame"), ActivityPalette.Damage, sample => sample.PveFame),
        new(AppText.Get("chart.series.pvpFame"), AppText.Get("chart.toggle.pvpFame"), ActivityPalette.Kill, sample => sample.PvpFame),
        new(AppText.Get("chart.series.gatheringFame"), AppText.Get("chart.toggle.gatheringFame"), ActivityPalette.Gathering, sample => sample.GatheringFame + sample.FishingFame),
        new(AppText.Get("chart.series.unknownFame"), AppText.Get("chart.toggle.unknownFame"), ActivityPalette.Unknown, sample => sample.UnknownFame)
    ];
    private static ImmutablePen GridPen => UiPalette.Pen(UiPalette.Grid);
    private readonly List<MarkerHit> markerHits = new();
    private readonly List<EncounterHit> encounterHits = new();
    private readonly Dictionary<string, long> introducedMarkers = new();
    private readonly Dictionary<Series, SeriesShape> shapes = new();
    private ShapeKey? shapeKey;
    private DateTime shapesStartUtc;
    private HashSet<string> knownMarkerIds = new();
    private ActivityLiveTimelineSnapshot? snapshot;
    private ActivityLiveTimelineSnapshot? groupedSnapshot;
    private ActivityLiveTimelineMarker[] visibleMarkers = [];
    private IReadOnlyList<ActivityLiveTimelineMarker> groupedMarkers = [];
    private double groupedWidth;
    private DateTime endUtc = DateTime.UtcNow;
    private Point? pointer;
    private string? lastInspection;
    private const double ChartTop = 100;
    private const double ChartBottom = 226;
    private const double EncounterTop = 268;
    private const int MarkerLanes = 4;
    private const double MarkerSpacing = 2;
    private Rect Plot => new(52, ChartTop, Math.Max(1, Bounds.Width - 68), ChartBottom - ChartTop);
    private double WindowSeconds => snapshot is { } value && value.WindowEndUtc > value.WindowStartUtc
        ? (value.WindowEndUtc - value.WindowStartUtc).TotalSeconds : ActivityLiveTimeline.WindowSeconds;
    private double SampleSeconds => Math.Max(1, snapshot?.SampleSeconds ?? 1);
    private DateTime StartUtc => new(Math.Max(DateTime.MinValue.Ticks,
        endUtc.Ticks - (long)(WindowSeconds * TimeSpan.TicksPerSecond)), DateTimeKind.Utc);
    private DateTime BucketEndUtc(ActivityLiveTimelineSample sample) => new(sample.CapturedAtUtc.Ticks +
        Math.Min(DateTime.MaxValue.Ticks - sample.CapturedAtUtc.Ticks, (long)(SampleSeconds * TimeSpan.TicksPerSecond)), DateTimeKind.Utc);

    public event Action<ActivityLiveTimelineTooltip?, Point>? InspectionChanged;
    public event Action<Guid>? EncounterSelected;
    public bool ShowReceived { get; set; }
    public ActivityTimelineChartMode ChartMode { get; set; }
    // Every series the chart mode has, in legend order.
    internal IReadOnlyList<Series> ModeSeries => ChartMode switch
    {
        ActivityTimelineChartMode.Gathering => GatheringSeries,
        ActivityTimelineChartMode.Fame => FameSeries,
        _ => ShowReceived ? CombatReceivedSeries : CombatDealtSeries
    };

    /// <summary>Series turned off in the legend, by label.</summary>
    internal HashSet<string> HiddenSeries { get; } = new();

    internal IReadOnlyList<Series> VisibleSeries => ModeSeries.Where(series => !HiddenSeries.Contains(series.Label)).ToArray();
    private string RateUnit => ChartMode switch
    {
        ActivityTimelineChartMode.Gathering => AppText.Get("chart.unit.items"),
        ActivityTimelineChartMode.Fame => AppText.Get("chart.unit.fame"),
        _ => AppText.Get("chart.unit.hp")
    };
    public bool IsLive { get; set; } = true;
    public bool IsReplay { get; set; }

    public ActivityLiveTimelineCanvas()
    {
        Height = 304;
        ClipToBounds = true;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Cross);
        DetachedFromVisualTree += (_, _) => ClearInspection();
    }

    public void SetSnapshot(ActivityLiveTimelineSnapshot? value, DateTime windowEndUtc)
    {
        if (!ReferenceEquals(snapshot, value))
        {
            var ids = value?.Markers.Select(marker => marker.Id).ToHashSet() ?? new HashSet<string>();
            if (snapshot?.ContextKey != value?.ContextKey || snapshot?.HasContext != value?.HasContext ||
                snapshot?.SessionId != value?.SessionId || snapshot?.Scope != value?.Scope || snapshot?.Categories != value?.Categories)
            {
                introducedMarkers.Clear();
                ClearInspection();
            }
            else
            {
                foreach (var id in ids.Where(id => !knownMarkerIds.Contains(id))) introducedMarkers[id] = Stopwatch.GetTimestamp();
                foreach (var id in introducedMarkers.Keys.Where(id => !ids.Contains(id)).ToArray()) introducedMarkers.Remove(id);
            }
            knownMarkerIds = ids;
        }
        snapshot = value;
        endUtc = windowEndUtc;
        InvalidateVisual();
    }

    public void ClearInspection()
    {
        pointer = null;
        lastInspection = null;
        InspectionChanged?.Invoke(null, default);
        Cursor = new Cursor(StandardCursorType.Cross);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        if (Bounds.Width < 120) return;
        var plot = Plot;
        markerHits.Clear();
        encounterHits.Clear();
        context.DrawRectangle(UiPalette.Brush(UiPalette.Chart), null, plot, 4, 4);
        var samples = snapshot?.Samples ?? Array.Empty<ActivityLiveTimelineSample>();
        var series = VisibleSeries;
        var maximum = 0d;
        foreach (var sample in samples)
        {
            if (BucketEndUtc(sample) <= StartUtc || sample.CapturedAtUtc >= endUtc) continue;
            foreach (var item in series) maximum = Math.Max(maximum, item.Value(sample));
        }
        var max = NiceMaximum(maximum);
        for (var line = 0; line <= 3; line++)
        {
            var y = plot.Bottom - plot.Height * line / 3;
            context.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            // The scale is round and its margin narrow, so it keeps one decimal.
            Text(context, UiFormat.Compact(max * line / 3, 1), new Point(plot.Left - 7, y - 7), 11, UiPalette.Muted, rightAligned: true);
        }
        Text(context, RateUnit, new Point(3, ChartTop - 19), 10, UiPalette.Muted);
        using (context.PushClip(plot))
        {
            var key = new ShapeKey(samples, snapshot?.Gaps ?? [], max, plot.Width, WindowSeconds, SampleSeconds);
            if (key != shapeKey)
            {
                shapes.Clear();
                shapeKey = key;
                shapesStartUtc = StartUtc;
            }
            foreach (var item in series) DrawArea(context, item);
            DrawGaps(context);
        }
        DrawAxis(context);
        DrawEncounters(context);
        DrawMarkers(context);
        if (snapshot?.HasContext != true || (samples.Count == 0 && snapshot.Markers.Count == 0))
            Text(context, AppText.Get("chart.empty"), new Point(plot.Center.X, plot.Center.Y - 8), 12, UiPalette.Muted, centered: true);
        if (pointer is { } position && position.X >= plot.Left && position.X <= plot.Right)
        {
            context.DrawLine(UiPalette.Pen(UiPalette.Cursor), new Point(position.X, ChartTop), new Point(position.X, ChartBottom));
        }
        // The chart moves under a stationary pointer. Refresh against the newly drawn hit bounds,
        // after rendering finishes so tooltip layout changes do not mutate the visual tree here.
        if (pointer is not null) Dispatcher.UIThread.Post(RefreshInspection, DispatcherPriority.Background);
    }

    private void RefreshInspection()
    {
        if (pointer is { } position) Inspect(position);
    }

    // The chart slides left between snapshots, so each series is built once per snapshot, scale and width and moved
    // into place: Skia strokes a line once and keeps it, but strokes a new one on every redraw. The plot's clip
    // trims what lies outside the window.
    private void DrawArea(DrawingContext context, Series series)
    {
        if (shapeKey is not { } key) return;
        if (!shapes.TryGetValue(series, out var shape)) shapes[series] = shape = BuildShape(key, series.Value);
        using (context.PushTransform(Matrix.CreateTranslation(X(shapesStartUtc) - Plot.Left, 0)))
        {
            context.DrawGeometry(UiPalette.Brush(UiPalette.WithAlpha(series.Color, 65)), null, shape.Area);
            context.DrawGeometry(null, UiPalette.Pen(series.Color, 1.5), shape.Line);
        }
    }

    // Laid out as the window stood when the shapes were built.
    private SeriesShape BuildShape(ShapeKey key, Func<ActivityLiveTimelineSample, double> value)
    {
        double LocalX(DateTime time) => Plot.Left + (time - shapesStartUtc).TotalSeconds / key.Window * key.Width;
        var area = new StreamGeometry();
        var line = new StreamGeometry();
        var points = new List<Point>(key.Samples.Count);
        using (var areaPath = area.Open())
        using (var linePath = line.Open())
        {
            void EndSegment()
            {
                if (points.Count == 0) return;
                areaPath.BeginFigure(new Point(points[0].X, ChartBottom), true);
                foreach (var point in points) areaPath.LineTo(point);
                areaPath.LineTo(new Point(points[^1].X, ChartBottom));
                areaPath.EndFigure(true);
                linePath.BeginFigure(points[0], false);
                foreach (var point in points.Skip(1)) linePath.LineTo(point);
                linePath.EndFigure(false);
                points.Clear();
            }
            var gaps = key.Gaps.OrderBy(gap => gap.StartedAtUtc).ToArray();
            foreach (var sample in key.Samples)
            {
                var bucketEnd = BucketEndUtc(sample);
                var segmentStart = sample.CapturedAtUtc;
                var y = ChartBottom - Math.Clamp(value(sample) / key.Maximum, 0, 1) * Plot.Height;
                foreach (var gap in gaps.Where(gap => gap.EndedAtUtc > segmentStart && gap.StartedAtUtc < bucketEnd))
                {
                    if (gap.StartedAtUtc > segmentStart)
                    {
                        points.Add(new Point(LocalX(segmentStart), y));
                        points.Add(new Point(LocalX(gap.StartedAtUtc), y));
                    }
                    EndSegment();
                    if (gap.EndedAtUtc > segmentStart) segmentStart = gap.EndedAtUtc;
                    if (segmentStart >= bucketEnd) break;
                }
                if (segmentStart < bucketEnd)
                {
                    points.Add(new Point(LocalX(segmentStart), y));
                    points.Add(new Point(LocalX(bucketEnd), y));
                }
            }
            EndSegment();
        }
        return new SeriesShape(area, line);
    }

    private void DrawGaps(DrawingContext context)
    {
        if (snapshot == null) return;
        foreach (var gap in snapshot.Gaps)
        {
            var left = Math.Max(Plot.Left, X(gap.StartedAtUtc));
            var right = Math.Min(Plot.Right, X(gap.EndedAtUtc));
            if (right <= left) continue;
            var rect = new Rect(left, ChartTop, right - left, Plot.Height);
            context.DrawRectangle(UiPalette.Brush(UiPalette.Gap), null, rect);
            using (context.PushClip(rect))
                for (var x = left - Plot.Height; x < right; x += 10)
                    context.DrawLine(UiPalette.Pen(UiPalette.Hatch), new Point(x, ChartBottom), new Point(x + Plot.Height, ChartTop));
            var label = GapLabel(gap.Reason);
            if (right - left > MakeText(label, 11, UiPalette.Text).Width + 12)
                Text(context, label, new Point(rect.Center.X, rect.Center.Y - 6), 11, UiPalette.Text, centered: true);
        }
    }

    private void DrawAxis(DrawingContext context)
    {
        var divisions = Bounds.Width < 620 ? 3 : 5;
        for (var step = 0; step <= divisions; step++)
        {
            var x = Plot.Left + Plot.Width * step / divisions;
            var time = StartUtc.AddSeconds(WindowSeconds * step / divisions);
            var label = step == divisions && IsLive ? AppText.Get("chart.now") : UiFormat.LocalTime(time);
            context.DrawLine(GridPen, new Point(x, ChartBottom), new Point(x, ChartBottom + 4));
            Text(context, label, new Point(x, ChartBottom + 10), 11, UiPalette.Muted, centered: step != divisions, rightAligned: step == divisions);
        }
    }

    private void DrawEncounters(DrawingContext context)
    {
        if (snapshot == null) return;
        foreach (var encounter in snapshot.Encounters)
        {
            var left = Math.Max(Plot.Left, X(encounter.StartedAtUtc));
            var combatEnd = encounter.LastCombatAtUtc > encounter.StartedAtUtc.AddSeconds(1)
                ? encounter.LastCombatAtUtc : encounter.StartedAtUtc.AddSeconds(1);
            var right = Math.Min(Plot.Right, X(combatEnd));
            if (right < Plot.Left || left > Plot.Right || right <= left) continue;
            var rect = new Rect(left, EncounterTop, Math.Max(3, right - left), 23);
            var color = ActivityPalette.Encounter(encounter.Kind);
            context.DrawRectangle(UiPalette.Brush(UiPalette.WithAlpha(color, 35)), UiPalette.Pen(color, encounter.State == ActivityState.Open ? 1.5 : 0.7), rect, 3, 3);
            encounterHits.Add(new EncounterHit(rect, encounter));
            using (context.PushClip(rect.Deflate(3)))
            {
                var label = ("#" + encounter.Number + " " + EncounterKind(encounter.Kind)).TrimEnd();
                if (rect.Width >= 64) Text(context, label, new Point(rect.Center.X, rect.Top + 4), 11, UiPalette.Text, centered: true);
                else if (rect.Width >= 22) Text(context, "#" + encounter.Number, new Point(rect.Center.X, rect.Top + 4), 10, UiPalette.Text, centered: true);
            }
        }
        if (encounterHits.Count == 0) Text(context, AppText.Get("chart.encounters"), new Point(Plot.Left, EncounterTop + 5), 11, UiPalette.Muted);
    }

    private void DrawMarkers(DrawingContext context)
    {
        if (snapshot == null) return;
        var occupied = new List<Rect>();
        var crowded = new List<ActivityLiveTimelineMarker>();
        var visible = GetGroupedMarkers()
            .OrderByDescending(marker => Priority(marker.Kind)).ThenByDescending(marker => marker.CapturedAtUtc).ToArray();
        foreach (var marker in visible)
        {
            var drawn = false;
            // The final lane holds remaining individual markers, combining only local collisions.
            for (var lane = 0; lane < MarkerLanes - 1; lane++)
            {
                var rect = MarkerBounds(marker.CapturedAtUtc, MarkerWidth(marker), lane);
                if (occupied.Any(other => other.Inflate(MarkerSpacing).Intersects(rect))) continue;
                occupied.Add(rect);
                DrawMarker(context, marker, rect);
                drawn = true;
                break;
            }
            if (!drawn) crowded.Add(marker);
        }

        var groups = new List<List<ActivityLiveTimelineMarker>>();
        foreach (var marker in crowded.OrderBy(marker => marker.CapturedAtUtc).ThenBy(marker => marker.Id))
        {
            var bounds = MarkerBounds(marker.CapturedAtUtc, MarkerWidth(marker), MarkerLanes - 1);
            if (groups.Count > 0 && CrowdedBounds(groups[^1]).Inflate(MarkerSpacing).Intersects(bounds))
                groups[^1].Add(marker);
            else
                groups.Add([marker]);
            // A growing count can widen a badge; merge only adjacent colliding groups.
            while (groups.Count > 1 && CrowdedBounds(groups[^2]).Inflate(MarkerSpacing).Intersects(CrowdedBounds(groups[^1])))
            {
                groups[^2].AddRange(groups[^1]);
                groups.RemoveAt(groups.Count - 1);
            }
        }
        foreach (var group in groups)
        {
            var rect = CrowdedBounds(group);
            if (group.Count == 1)
            {
                DrawMarker(context, group[0], rect);
                continue;
            }
            var time = group[0].CapturedAtUtc;
            var lines = group.Take(4).Select(marker => (marker.Tooltip?.TimeText ??
                UiFormat.LocalTime(marker.CapturedAtUtc)) +
                " · " + marker.Label + " · " + marker.ValueText).ToList();
            if (group.Count > 4) lines.Add(AppText.Get("chart.moreGroups", ("count", group.Count - 4)));
            var tooltip = new ActivityLiveTimelineTooltip(AppText.Get("chart.moreActivity"), "", AppText.Get("chart.groups", ("count", group.Count)), lines);
            var overflow = new ActivityLiveTimelineMarker("timeline-overflow:" + group[0].Id, ActivityLiveTimelineMarkerKind.Overflow, time,
                AppText.Get("chart.moreActivity"), string.Join("\n", lines), group.SelectMany(marker => marker.EventIds).Distinct().ToArray(), null,
                group.Count, ValueText: $"+{group.Count:N0}", Tooltip: tooltip,
                EndedAtUtc: group.Max(marker => marker.EndedAtUtc ?? marker.CapturedAtUtc));
            var x = X(time);
            context.DrawLine(GridPen, new Point(x, rect.Bottom), new Point(x, ChartTop));
            context.DrawEllipse(UiPalette.Brush(UiPalette.Muted), null, new Point(x, ChartTop), 2, 2);
            context.DrawRectangle(UiPalette.Brush(UiPalette.Pill), GridPen, rect, 4, 4);
            Text(context, overflow.ValueText, new Point(rect.Center.X, rect.Top + 2), 11, UiPalette.Text, centered: true);
            markerHits.Add(new MarkerHit(rect, overflow));
        }
    }

    private IReadOnlyList<ActivityLiveTimelineMarker> GetGroupedMarkers()
    {
        if (snapshot == null) return [];
        var visible = snapshot.Markers.Where(marker => marker.CapturedAtUtc >= StartUtc && marker.CapturedAtUtc <= endUtc).ToArray();
        if (!ReferenceEquals(groupedSnapshot, snapshot) || groupedWidth != Plot.Width || !visible.SequenceEqual(visibleMarkers))
        {
            // Roughly one badge width; zooming out combines nearby awards before they consume extra lanes.
            groupedMarkers = ActivityLiveTimeline.GroupMarkers(visible, snapshot.Gaps, WindowSeconds * 48 / Plot.Width);
            visibleMarkers = visible;
            groupedSnapshot = snapshot;
            groupedWidth = Plot.Width;
        }
        return groupedMarkers;
    }

    private static double MarkerWidth(ActivityLiveTimelineMarker marker) => MakeText(marker.ValueText, 11, UiPalette.Text).Width + 25;

    private Rect MarkerBounds(DateTime time, double width, int lane)
    {
        width = Math.Min(Plot.Width, width);
        var left = Math.Clamp(X(time) - width / 2, Plot.Left, Math.Max(Plot.Left, Plot.Right - width));
        return new Rect(left, 7 + lane * 22, width, 19);
    }

    private Rect CrowdedBounds(IReadOnlyList<ActivityLiveTimelineMarker> group) => MarkerBounds(group[0].CapturedAtUtc,
        group.Count == 1 ? MarkerWidth(group[0]) :
            Math.Max(30, MakeText($"+{group.Count:N0}", 11, UiPalette.Text).Width + 12), MarkerLanes - 1);

    private void DrawMarker(DrawingContext context, ActivityLiveTimelineMarker marker, Rect rect)
    {
        var x = X(marker.CapturedAtUtc);
        var color = ActivityPalette.Marker(marker.Kind);
        context.DrawLine(UiPalette.Pen(UiPalette.WithAlpha(color, 65)), new Point(x, rect.Bottom), new Point(x, ChartTop));
        var highlight = introducedMarkers.TryGetValue(marker.Id, out var introduced)
            ? Math.Max(0, 1 - Stopwatch.GetElapsedTime(introduced).TotalSeconds / 1.2) : 0;
        var fill = UiPalette.Brush(highlight > 0 ? UiPalette.WithAlpha(color, 45 + highlight * 65) : UiPalette.Pill);
        context.DrawRectangle(fill, new ImmutablePen(UiPalette.Brush(color), 1 + highlight), rect, 4, 4);
        DrawIcon(context, marker.Kind, new Point(rect.Left + 10, rect.Center.Y), color);
        Text(context, marker.ValueText, new Point(rect.Left + 20, rect.Top + 2), 11, UiPalette.Text);
        context.DrawEllipse(UiPalette.Brush(color), null, new Point(x, ChartTop), 2, 2);
        markerHits.Add(new MarkerHit(rect, marker));
    }

    private void Inspect(Point point)
    {
        ActivityLiveTimelineTooltip tooltip;
        var marker = markerHits.LastOrDefault(hit => hit.Bounds.Contains(point));
        var encounter = encounterHits.LastOrDefault(hit => hit.Bounds.Contains(point));
        var time = StartUtc.AddSeconds(Math.Clamp((point.X - Plot.Left) / Plot.Width, 0, 1) * WindowSeconds);
        var gap = snapshot?.Gaps.FirstOrDefault(item => time >= item.StartedAtUtc && time < item.EndedAtUtc);
        var timeText = UiFormat.LocalTime(time);
        if (marker != null) tooltip = marker.Marker.Tooltip ?? new(marker.Marker.Label,
            UiFormat.LocalTime(marker.Marker.CapturedAtUtc), "", [marker.Marker.Detail]);
        else if (encounter != null) tooltip = EncounterTooltip(encounter.Encounter);
        else if (gap != null && Plot.Contains(point)) tooltip = new(GapLabel(gap.Reason), timeText, "", []);
        else
        {
            if (!Plot.Contains(point) || snapshot?.HasContext != true)
            {
                HideTooltip();
                return;
            }
            var sample = snapshot?.Samples.LastOrDefault(item => item.CapturedAtUtc <= time &&
                time < BucketEndUtc(item));
            var title = ChartMode switch
            {
                ActivityTimelineChartMode.Gathering => AppText.Get("chart.hover.gathering"),
                ActivityTimelineChartMode.Fame => AppText.Get("chart.hover.fame"),
                _ => ShowReceived ? AppText.Get("chart.hover.received") : AppText.Get("chart.hover.dealt")
            };
            tooltip = new(title, timeText, "", VisibleSeries.Select(item =>
                Rate(item.Label, UiFormat.Compact(sample != null ? item.Value(sample) : 0))).ToArray());
        }
        Cursor = new Cursor(encounter != null ? StandardCursorType.Hand : StandardCursorType.Cross);
        var text = tooltip.Title + "\n" + tooltip.TimeText + "\n" + tooltip.ContextText + "\n" + string.Join("\n", tooltip.Lines) +
            string.Concat((tooltip.Entries ?? []).Select(entry => $"\n{entry.UniqueName}:{entry.Quality}:{entry.Count}"));
        if (text == lastInspection) return;
        lastInspection = text;
        InspectionChanged?.Invoke(tooltip, point);
    }

    private ActivityLiveTimelineTooltip EncounterTooltip(ActivityLiveTimelineEncounter encounter)
    {
        var open = encounter.State == ActivityState.Open;
        var kind = EncounterKind(encounter.Kind);
        var seconds = Math.Max(1, (encounter.LastCombatAtUtc - encounter.StartedAtUtc).TotalSeconds);
        var time = UiFormat.Duration(seconds);
        var duration = IsReplay && open ? AppText.Get("chart.encounter.soFar", ("time", time)) : AppText.Get("chart.encounter.ofCombat", ("time", time));
        var lines = new List<string>();
        if (encounter.Summary is { } summary)
        {
            var rates = ActivityProjection.GetRates(summary, seconds);
            if (summary.DamageDealt > 0) lines.Add(AppText.Get("chart.encounter.damageDealt", ("amount", UiFormat.Compact(summary.DamageDealt)), ("rate", UiFormat.Compact(rates.DamagePerSecond))));
            if (summary.DamageReceived > 0) lines.Add(AppText.Get("chart.encounter.damageReceived", ("amount", UiFormat.Compact(summary.DamageReceived))));
            if (summary.HealingDone > 0) lines.Add(AppText.Get("chart.encounter.healingDone", ("amount", UiFormat.Compact(summary.HealingDone)), ("rate", UiFormat.Compact(rates.HealingPerSecond))));
            if (summary.HealingReceived > 0) lines.Add(AppText.Get("chart.encounter.healingReceived", ("amount", UiFormat.Compact(summary.HealingReceived))));
            if (summary.CombatFame > 0) lines.Add(summary.PvpFame > 0
                ? AppText.Get("chart.encounter.combatFamePvp", ("amount", UiFormat.Compact(summary.CombatFame)), ("pvp", UiFormat.Compact(summary.PvpFame)))
                : AppText.Get("chart.encounter.combatFame", ("amount", UiFormat.Compact(summary.CombatFame))));
            if (summary.Silver > 0) lines.Add(AppText.Get("chart.encounter.silver", ("amount", UiFormat.Compact(summary.Silver))));
            if (summary.LootItems > 0) lines.Add(summary.LootValue > 0
                ? AppText.Get("chart.encounter.loot", ("amount", UiFormat.Compact(summary.LootItems)), ("value", UiFormat.Compact(summary.LootValue)))
                : AppText.Get("chart.encounter.lootNoEmv", ("amount", UiFormat.Compact(summary.LootItems))));
            var kills = new List<string>();
            if (summary.MobKills > 0) kills.Add(AppText.Get("activity.counts.mobs", ("count", summary.MobKills)));
            if (summary.PlayerKills > 0) kills.Add(AppText.Get("activity.counts.players", ("count", summary.PlayerKills)) + ActivityDisplay.NonLethal(summary.NonLethalPlayerKills));
            var outcomes = new List<string>();
            if (kills.Count > 0) outcomes.Add(AppText.Get("chart.encounter.kills", ("list", string.Join(" · ", kills))));
            if (summary.Deaths > 0) outcomes.Add(AppText.Get("chart.encounter.deaths", ("count", UiFormat.Whole(summary.Deaths) + ActivityDisplay.NonLethal(summary.NonLethalDeaths))));
            if (summary.Knockdowns > 0) outcomes.Add(AppText.Get("chart.encounter.knockdowns", ("count", summary.Knockdowns)));
            if (outcomes.Count > 0) lines.Add(string.Join(" · ", outcomes));
        }
        lines.Add(AppText.Get("chart.encounter.openInHistory"));
        var number = encounter.Number.ToString(CultureInfo.InvariantCulture);
        var title = kind.Length == 0
            ? open ? AppText.Get("chart.encounter.open", ("number", number)) : AppText.Get("chart.encounter.ended", ("number", number))
            : open ? AppText.Get("chart.encounter.openKind", ("number", number), ("kind", kind)) : AppText.Get("chart.encounter.endedKind", ("number", number), ("kind", kind));
        return new(title,
            UiFormat.LocalTime(encounter.StartedAtUtc),
            string.Join(" · ", new[] { AppText.Texts.Place(encounter.LocationName), duration }.Where(x => !string.IsNullOrWhiteSpace(x))), lines);
    }

    private string Rate(string label, string amount) => ChartMode switch
    {
        ActivityTimelineChartMode.Gathering => AppText.Get("chart.rate.items", ("label", label), ("amount", amount)),
        ActivityTimelineChartMode.Fame => AppText.Get("chart.rate.fame", ("label", label), ("amount", amount)),
        _ => AppText.Get("chart.rate.hp", ("label", label), ("amount", amount))
    };

    private void HideTooltip()
    {
        lastInspection = null;
        InspectionChanged?.Invoke(null, default);
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        pointer = e.GetPosition(this);
        Inspect(pointer.Value);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ClearInspection();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var position = e.GetPosition(this);
        var encounter = encounterHits.LastOrDefault(hit => hit.Bounds.Contains(position));
        if (encounter != null) { EncounterSelected?.Invoke(encounter.Encounter.Id); e.Handled = true; }
    }

    private double X(DateTime time) => Plot.Left + (time - StartUtc).TotalSeconds / WindowSeconds * Plot.Width;
    private static string EncounterKind(ActivityEncounterKind kind) => kind == ActivityEncounterKind.Unknown ? "" : ActivityDisplay.EncounterKind(kind);
    private static string GapLabel(string reason) => reason switch
    {
        "Capture paused" => AppText.Get("chart.gap.paused"),
        "Outside the session" => AppText.Get("chart.gap.outside"),
        "No tracked activity" => AppText.Get("chart.gap.none"),
        "Before session" => AppText.Get("chart.gap.beforeSession"),
        "Before selected period" => AppText.Get("chart.gap.beforePeriod"),
        _ => reason
    };
    private static int Priority(ActivityLiveTimelineMarkerKind kind) => kind switch
    {
        ActivityLiveTimelineMarkerKind.Death => 7,
        ActivityLiveTimelineMarkerKind.PlayerKill => 6,
        ActivityLiveTimelineMarkerKind.Knockdown => 5,
        ActivityLiveTimelineMarkerKind.Loot or ActivityLiveTimelineMarkerKind.Gathering or ActivityLiveTimelineMarkerKind.Fishing
            or ActivityLiveTimelineMarkerKind.Trashed => 4,
        ActivityLiveTimelineMarkerKind.MobKill or ActivityLiveTimelineMarkerKind.Party => 3,
        ActivityLiveTimelineMarkerKind.Fame => 2,
        _ => 1
    };
    private static void DrawIcon(DrawingContext context, ActivityLiveTimelineMarkerKind kind, Point center, Color color)
    {
        var brush = UiPalette.Brush(color);
        var pen = UiPalette.Pen(color, 1.5);
        switch (kind)
        {
            case ActivityLiveTimelineMarkerKind.Death:
                context.DrawLine(pen, center + new Vector(-4, -4), center + new Vector(4, 4));
                context.DrawLine(pen, center + new Vector(-4, 4), center + new Vector(4, -4));
                context.DrawEllipse(null, pen, center, 6, 6);
                break;
            case ActivityLiveTimelineMarkerKind.Knockdown:
                context.DrawLine(pen, center + new Vector(-4, -2), center + new Vector(0, 3));
                context.DrawLine(pen, center + new Vector(0, 3), center + new Vector(4, -2));
                context.DrawLine(pen, center + new Vector(-4, 5), center + new Vector(4, 5));
                break;
            case ActivityLiveTimelineMarkerKind.Loot:
                context.DrawRectangle(null, pen, new Rect(center.X - 5, center.Y - 3, 10, 8), 1, 1);
                context.DrawLine(pen, center + new Vector(-3, -3), center + new Vector(-2, -6));
                context.DrawLine(pen, center + new Vector(-2, -6), center + new Vector(2, -6));
                context.DrawLine(pen, center + new Vector(2, -6), center + new Vector(3, -3));
                break;
            case ActivityLiveTimelineMarkerKind.Gathering:
                context.DrawLine(pen, center + new Vector(-4, 5), center + new Vector(3, -4));
                context.DrawLine(pen, center + new Vector(-5, -3), center + new Vector(0, -6));
                context.DrawLine(pen, center + new Vector(0, -6), center + new Vector(5, -3));
                break;
            case ActivityLiveTimelineMarkerKind.Fishing:
                context.DrawLine(pen, center + new Vector(-4, 5), center + new Vector(1, -6));
                context.DrawLine(pen, center + new Vector(1, -6), center + new Vector(5, -3));
                context.DrawLine(pen, center + new Vector(5, -3), center + new Vector(5, 2));
                context.DrawEllipse(null, pen, center + new Vector(3, 3), 2, 2);
                break;
            case ActivityLiveTimelineMarkerKind.Silver:
                context.DrawEllipse(null, pen, center, 5, 6);
                context.DrawLine(pen, center + new Vector(0, -3), center + new Vector(0, 3));
                break;
            case ActivityLiveTimelineMarkerKind.PlayerKill:
                context.DrawEllipse(null, pen, center + new Vector(0, -2), 4.5, 4);
                context.DrawLine(pen, center + new Vector(-3, 1), center + new Vector(-3, 5));
                context.DrawLine(pen, center + new Vector(-3, 5), center + new Vector(3, 5));
                context.DrawLine(pen, center + new Vector(3, 5), center + new Vector(3, 1));
                context.DrawEllipse(brush, null, center + new Vector(-2, -2), 0.8, 0.8);
                context.DrawEllipse(brush, null, center + new Vector(2, -2), 0.8, 0.8);
                context.DrawLine(pen, center + new Vector(0, 2), center + new Vector(0, 5));
                break;
            case ActivityLiveTimelineMarkerKind.Party:
                // Two heads and shoulders.
                context.DrawEllipse(null, pen, center + new Vector(-2.5, -2.5), 2, 2);
                context.DrawEllipse(null, pen, center + new Vector(3, -3), 1.8, 1.8);
                context.DrawLine(pen, center + new Vector(-6, 5), center + new Vector(-5, 1.5));
                context.DrawLine(pen, center + new Vector(-5, 1.5), center + new Vector(0, 1.5));
                context.DrawLine(pen, center + new Vector(0, 1.5), center + new Vector(1, 5));
                context.DrawLine(pen, center + new Vector(1.5, 0.5), center + new Vector(5, 0.5));
                context.DrawLine(pen, center + new Vector(5, 0.5), center + new Vector(6, 4));
                break;
            case ActivityLiveTimelineMarkerKind.Trashed:
                // A bin: lid with a handle, a tapered body and a rib.
                context.DrawLine(pen, center + new Vector(-5.5, -4), center + new Vector(5.5, -4));
                context.DrawLine(pen, center + new Vector(-1.5, -4), center + new Vector(-1.5, -6));
                context.DrawLine(pen, center + new Vector(-1.5, -6), center + new Vector(1.5, -6));
                context.DrawLine(pen, center + new Vector(1.5, -6), center + new Vector(1.5, -4));
                context.DrawLine(pen, center + new Vector(-4, -4), center + new Vector(-3, 6));
                context.DrawLine(pen, center + new Vector(-3, 6), center + new Vector(3, 6));
                context.DrawLine(pen, center + new Vector(3, 6), center + new Vector(4, -4));
                context.DrawLine(pen, center + new Vector(0, -1.5), center + new Vector(0, 3.5));
                break;
            case ActivityLiveTimelineMarkerKind.Fame:
                context.DrawLine(pen, center + new Vector(-5, 0), center + new Vector(5, 0));
                context.DrawLine(pen, center + new Vector(0, -6), center + new Vector(0, 6));
                context.DrawLine(pen, center + new Vector(-3, -3), center + new Vector(3, 3));
                context.DrawLine(pen, center + new Vector(-3, 3), center + new Vector(3, -3));
                break;
            default:
                context.DrawLine(pen, center + new Vector(-5, -5), center + new Vector(5, 5));
                context.DrawLine(pen, center + new Vector(-5, 5), center + new Vector(5, -5));
                context.DrawLine(pen, center + new Vector(-5, 2), center + new Vector(-2, 5));
                context.DrawLine(pen, center + new Vector(2, 5), center + new Vector(5, 2));
                break;
        }
    }
    private static double NiceMaximum(double maximum)
    {
        if (!double.IsFinite(maximum) || maximum <= 1) return 1;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(maximum)));
        var ratio = maximum / magnitude;
        return (ratio <= 2 ? 2 : ratio <= 5 ? 5 : 10) * magnitude;
    }
    private static TextLayout MakeText(string value, double size, Color color) => ChartDrawing.Text(value, size, color);
    private static void Text(DrawingContext context, string value, Point position, double size, Color color, bool centered = false, bool rightAligned = false) =>
        ChartDrawing.DrawText(context, value, position, size, color, centered ? TextAlign.Center : rightAligned ? TextAlign.Right : TextAlign.Left);
    internal sealed record Series(string Label, string ToggleTip, Color Color, Func<ActivityLiveTimelineSample, double> Value);
    // Lists compare by reference: a new snapshot brings new lists.
    private sealed record ShapeKey(IReadOnlyList<ActivityLiveTimelineSample> Samples, IReadOnlyList<ActivityLiveTimelineGap> Gaps,
        double Maximum, double Width, double Window, double SampleSeconds);
    private sealed record SeriesShape(StreamGeometry Area, StreamGeometry Line);
    private sealed record MarkerHit(Rect Bounds, ActivityLiveTimelineMarker Marker);
    private sealed record EncounterHit(Rect Bounds, ActivityLiveTimelineEncounter Encounter);
}
