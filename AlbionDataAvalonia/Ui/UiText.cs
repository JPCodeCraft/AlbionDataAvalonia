using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Localization;

namespace AlbionDataAvalonia.Ui;

/// <summary>
/// Words the app shows in many places, so a filter or a missing value reads the same everywhere. They follow the
/// language, so code never compares or saves them.
/// </summary>
public static class UiText
{
    /// <summary>A filter that doesn't narrow the list.</summary>
    public static string Any => AppText.Get("app.words.any");

    /// <summary>A status filter that shows every state.</summary>
    public static string All => AppText.Get("app.words.all");

    /// <summary>A value the game didn't send, such as an unread name or a missing number.</summary>
    public static string Unknown => AppText.Get("app.words.unknown");

    /// <summary>A value that can't be worked out, such as an estimated value without a price.</summary>
    public static string Unavailable => AppText.Get("app.words.unavailable");

    /// <summary>A value that older data didn't store.</summary>
    public static string NotRecorded => AppText.Get("app.words.notRecorded");

    /// <summary>An empty cell or a value not reached yet.</summary>
    public const string None = "—";

    /// <summary>Separates short facts on one line: "Ashvale · Europe".</summary>
    public const string Separator = " · ";

    /// <summary>An item's quality from 1 to 5, or Unknown.</summary>
    public static string Quality(int? quality) => AppText.Texts.Quality(quality ?? 0);

    /// <summary>What several screens put after an amount: "1.2k / hour" and, where there is little room, "1.2k / h".</summary>
    public static string PerHour(double amount) => AppText.Get("app.rates.perHour", ("amount", UiFormat.Compact(amount)));
    public static string PerHourShort(double amount) => AppText.Get("app.rates.perHourShort", ("amount", UiFormat.Compact(amount)));
    public static string Dps(double amount) => AppText.Get("app.rates.dps", ("amount", UiFormat.Compact(amount)));
    public static string Hps(double amount) => AppText.Get("app.rates.hps", ("amount", UiFormat.Compact(amount)));
}
