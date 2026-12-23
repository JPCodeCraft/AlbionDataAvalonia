using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace AlbionDataAvalonia.Settings;

/// <summary>What a streamer view adds up. The numbers are saved, so new ones go last.</summary>
public enum StreamerPeriod { Session, CurrentRun, LastHours, Today, Stream }

/// <summary>One streamer window's settings. Its number stays with it, because streaming apps find the window by its title.</summary>
public sealed partial class StreamerViewSettings : ObservableObject
{
    public const int MaxViews = 3;
    public const int MiniSize = 3;
    public const int OneLineSize = 4;

    public int Id { get; init; } = 1;

    private StreamerPeriod period;
    public StreamerPeriod Period
    {
        get => period;
        set => SetProperty(ref period, Enum.IsDefined(value) ? value : StreamerPeriod.Session);
    }

    // How far back the last hours period looks, as on the Activity page.
    private int lastHours = 3;
    public int LastHours { get => lastHours; set => SetProperty(ref lastHours, Math.Clamp(value, 1, 168)); }

    // When the player pressed Start now for the stream period; null until then.
    [ObservableProperty] private DateTime? streamStartedAtUtc;

    // A short text above the numbers, such as "Today"; empty shows none.
    private string label = "";
    public string Label
    {
        get => label;
        set { if (SetProperty(ref label, value ?? "")) LabelCleared = label.Length == 0; }
    }

    // The player emptied the label, so it stays empty when the period changes. The first view also starts without one.
    [ObservableProperty] private bool labelCleared;

    // The window shows only the sections chosen here.
    [ObservableProperty] private bool showSilver = true;
    [ObservableProperty] private bool showCombat = true;
    [ObservableProperty] private bool showGathering;
    [ObservableProperty] private bool showChart;
    [ObservableProperty] private bool partyTotals;
    [ObservableProperty] private bool chromaKey;

    // 0 combat, 1 gathering, 2 fame, matching the activity chart modes.
    private int chartModeIndex;
    public int ChartModeIndex { get => chartModeIndex; set => SetProperty(ref chartModeIndex, Math.Clamp(value, 0, 2)); }

    // 0 small (headline numbers only), 1 medium, 2 large (with breakdowns), 3 mini (time, total silver and silver per
    // hour), 4 the same three in one line. The last two came later, so they don't renumber the sizes people already chose.
    private int sizeIndex = 1;
    public int SizeIndex { get => sizeIndex; set => SetProperty(ref sizeIndex, Math.Clamp(value, 0, OneLineSize)); }

    // Remembered so the window reopens on the next start; quitting the app keeps it set.
    [ObservableProperty] private bool windowOpen;
    // Where the window was last closed; none opens it at the default spot.
    [ObservableProperty] private WindowPlacement? windowPlacement;

    /// <summary>A new view that looks like this one, with its own window.</summary>
    public StreamerViewSettings CopyAs(int id) => new()
    {
        Id = id,
        Period = Period,
        LastHours = LastHours,
        Label = Label,
        ShowSilver = ShowSilver,
        ShowCombat = ShowCombat,
        ShowGathering = ShowGathering,
        ShowChart = ShowChart,
        PartyTotals = PartyTotals,
        ChromaKey = ChromaKey,
        ChartModeIndex = ChartModeIndex,
        SizeIndex = SizeIndex
    };

    /// <summary>The views a settings file can hold: up to three with their own numbers, in order, and always the first.</summary>
    public static IReadOnlyList<StreamerViewSettings> Normalize(IEnumerable<StreamerViewSettings?>? views)
    {
        var valid = (views ?? []).OfType<StreamerViewSettings>().Where(x => x.Id is >= 1 and <= MaxViews)
            .DistinctBy(x => x.Id).OrderBy(x => x.Id).ToList();
        if (valid.Count == 0 || valid[0].Id != 1) valid.Insert(0, new());
        return valid;
    }

    /// <summary>The first view, from settings saved when there was only one streamer window.</summary>
    public static StreamerViewSettings FromSingleWindow(string settingsJson)
    {
        var saved = JsonSerializer.Deserialize<SingleWindowSettings>(settingsJson) ?? new();
        return new()
        {
            ShowSilver = saved.StreamerShowSilver,
            ShowCombat = saved.StreamerShowCombat,
            ShowGathering = saved.StreamerShowGathering,
            ShowChart = saved.StreamerShowChart,
            PartyTotals = saved.StreamerPartyTotals,
            ChromaKey = saved.StreamerChromaKey,
            ChartModeIndex = saved.StreamerChartModeIndex,
            SizeIndex = saved.StreamerSizeIndex,
            WindowOpen = saved.StreamerWindowOpen,
            WindowPlacement = saved.StreamerWindowPlacement
        };
    }

    private sealed record SingleWindowSettings(bool StreamerShowSilver = true, bool StreamerShowCombat = true,
        bool StreamerShowGathering = false, bool StreamerShowChart = false, bool StreamerPartyTotals = false,
        bool StreamerChromaKey = false, int StreamerChartModeIndex = 0, int StreamerSizeIndex = 1,
        bool StreamerWindowOpen = false, WindowPlacement? StreamerWindowPlacement = null);
}
