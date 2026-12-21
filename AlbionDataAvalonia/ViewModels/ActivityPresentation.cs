using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Items;
using AlbionDataAvalonia.Network.Models;
using AlbionDataAvalonia.Ui;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AlbionDataAvalonia.ViewModels;

public sealed class ActivitySummaryPresentation
{
    public static ActivitySummaryPresentation Empty { get; } = new(new(), ActivityProjection.GetRates(new(), 0));

    public ActivitySummaryPresentation(ActivitySummary summary, ActivityRates rates, bool isSessionAverage = false, bool hasRecordedDuration = true)
    {
        Summary = summary;
        Rates = rates;
        IsSessionAverage = isSessionAverage;
        HasRecordedDuration = hasRecordedDuration;
    }

    public ActivitySummary Summary { get; }
    public bool IsImported => Summary.IsLegacyAggregate;
    public ActivityRates Rates { get; }
    public bool IsSessionAverage { get; }
    public bool HasRecordedDuration { get; }
    public string DamageDealt => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Compact(Summary.DamageDealt);
    public string DamageReceived => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Compact(Summary.DamageReceived);
    public string HealingDone => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Compact(Summary.HealingDone);
    public string HealingReceived => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Compact(Summary.HealingReceived);
    public string Fame => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Compact(Summary.Fame);
    public string CombatFame => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Compact(Summary.CombatFame);
    public string GatheringFame => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Compact(Summary.GatheringFame + Summary.FishingFame);
    public string UnknownFame => UiFormat.Compact(Summary.UnclassifiedFame);
    public bool HasUnknownFame => Summary.UnclassifiedFame > 0 && !Summary.IsLegacyAggregate;
    public bool HasPvpFame => Summary.PvpFame > 0;
    public string TotalSilver => UiFormat.Silver(Summary.Silver + Summary.LootValue + Summary.ResourceValue);
    public string TotalSilverPerHour => HasRecordedDuration ? UiFormat.Silver(Rates.SilverPerHour + Rates.LootValuePerHour + Rates.ResourceValuePerHour) : UiText.Unavailable;
    public string TotalSilverDetailsText => (IsImported ? "Imported gathering EMV only" : "Silver + loot EMV + gathering EMV")
        + (HasMissingItemPrices || HasUnknownSilver ? "\nExcludes items without EMV and unknown silver" : "");
    // Items the character trashed come off the EMV they were counted in; the hover cards say how many.
    private static string TrashedText(long items) => $"{UiFormat.Count(items, "item")} trashed";
    public string Silver => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Silver(Summary.Silver);
    public string LootValue => Summary.LootValue == 0 && Summary.MissingLootPriceCount > 0 ? UiText.Unavailable : UiFormat.Silver(Summary.LootValue);
    public string LootItemsText => $"{UiFormat.Compact(Summary.LootItems)} items picked up";
    public string MobKills => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Compact(Summary.MobKills);
    public string PlayerKills => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Compact(Summary.PlayerKills);
    public string DamageRate => Summary.IsLegacyAggregate ? UiText.NotRecorded : $"{UiFormat.Compact(Rates.DamagePerSecond)} DPS";
    public string DamageReceivedRate => Summary.IsLegacyAggregate ? UiText.NotRecorded : $"{UiFormat.Compact(Rates.DamageReceivedPerSecond)} DPS";
    public string HealingRate => Summary.IsLegacyAggregate ? UiText.NotRecorded : $"{UiFormat.Compact(Rates.HealingPerSecond)} HPS";
    public string HealingReceivedRate => Summary.IsLegacyAggregate ? UiText.NotRecorded : $"{UiFormat.Compact(Rates.HealingReceivedPerSecond)} HPS";
    public string FameRate => Summary.IsLegacyAggregate || !HasRecordedDuration ? UiText.NotRecorded : $"{UiFormat.Compact(Rates.FamePerHour)} / hour";
    public string CombatFameRate => FameRateText(Summary.CombatFame);
    public string GatheringFameRate => FameRateText(Summary.GatheringFame + Summary.FishingFame);
    public string CombatFameDetailsText => HasPvpFame ? $"PvE {UiFormat.Compact(Summary.PveFame)} · PvP {UiFormat.Compact(Summary.PvpFame)}" : "Your combat fame";
    public string GatheringFameDetailsText => Summary.FishingFame > 0 ? $"Gathering {UiFormat.Compact(Summary.GatheringFame)} · Fishing {UiFormat.Compact(Summary.FishingFame)}" : "Your gathering fame";
    public string CombatFameFooterText => (IsSessionAverage ? CombatFameRate : "")
        + (HasPvpFame ? $"{(IsSessionAverage ? " · " : "")}PvP {UiFormat.Compact(Summary.PvpFame)}" : "");
    public string UnknownFameText => $"Unknown fame {UnknownFame}";
    public string SilverRate => Summary.IsLegacyAggregate || !HasRecordedDuration ? UiText.NotRecorded : $"{UiFormat.Silver(Rates.SilverPerHour)} / hour";
    public string LootValueRate => HasRecordedDuration ? ValueRateText(Summary.LootValue, Summary.MissingPriceItems, Rates.LootValuePerHour) : "Hourly rate unavailable";
    public bool HasUnknownSilver => Summary.UnknownSilverCount > 0;
    public bool HasMissingLootPrices => Summary.MissingLootPriceCount > 0;
    public string UnknownSilver => $"{Summary.UnknownSilverCount:N0} pickups with an unknown amount";
    public string SilverFooterText => (IsSessionAverage ? SilverRate : "")
        + (HasUnknownSilver ? $"{(IsSessionAverage ? " · " : "")}{Summary.UnknownSilverCount:N0} unknown" : "");
    public string SilverDetailsText => "After taxes and penalties"
        + (HasUnknownSilver ? $"\n{UnknownSilver}" : "");
    public string MissingLootPrices => $"{Summary.MissingLootPriceCount:N0} items without EMV";
    // Non-lethal kills and deaths count in the totals and are labelled wherever they appear.
    public string PlayerKillsLabel => Summary.NonLethalPlayerKills <= 0 ? "PvP kills"
        : Summary.NonLethalPlayerKills == Summary.PlayerKills ? "PvP kills · non-lethal" : $"PvP kills · {Summary.NonLethalPlayerKills:N0} non-lethal";
    public string DeathsAndKnockdowns => Summary.IsLegacyAggregate ? "" : string.Join(" · ", new[]
    {
        Summary.Deaths <= 0 ? null : Summary.NonLethalDeaths == Summary.Deaths
            ? UiFormat.Count(Summary.Deaths, "non-lethal death")
            : UiFormat.Count(Summary.Deaths, "death") + ActivityDisplay.NonLethal(Summary.NonLethalDeaths),
        Summary.Knockdowns > 0 ? UiFormat.Count(Summary.Knockdowns, "knockdown") : null
    }.Where(value => value is not null));
    public string OutcomesDetailsText => $"Mob kills: {MobKills}\nPvP kills: {PlayerKills}{ActivityDisplay.NonLethal(Summary.NonLethalPlayerKills)}" +
        $"\nDeaths: {Summary.Deaths:N0}{ActivityDisplay.NonLethal(Summary.NonLethalDeaths)}\nKnockdowns: {Summary.Knockdowns:N0}" +
        (Summary.NonLethalPlayerKills + Summary.NonLethalDeaths > 0 ? "\nNon-lethal: no lethal flag, e.g. arenas" : "");
    public bool HasResources => Summary.ResourceItems > 0;
    public bool HasMissingItemPrices => Summary.MissingPriceItems + Summary.MissingResourcePriceItems > 0;
    public string ResourceItemsText => $"{UiFormat.Compact(Summary.ResourceItems)} items gathered";
    // What's left after trashing, like the EMV beside it.
    public string ResourceQuantityText => UiFormat.Compact(Summary.ResourceItems - Summary.TrashedResourceItems);
    public string ResourceBreakdownText => $"Gathering {UiFormat.Compact(Summary.GatheringItems)}" + (Summary.FishingItems > 0 ? $" · Fishing {UiFormat.Compact(Summary.FishingItems)}" : "") + (Summary.UnclassifiedResourceItems > 0 ? $" · Other {UiFormat.Compact(Summary.UnclassifiedResourceItems)}" : "");
    public string ResourceValueText => Summary.ResourceValue == 0 && Summary.MissingResourcePriceItems > 0 ? UiText.Unavailable : UiFormat.Silver(Summary.ResourceValue);
    public string ResourceRateText => HasRecordedDuration ? $"{UiFormat.Compact(Rates.ResourceItemsPerHour)} items / hour · {ValueRateText(Summary.ResourceValue, Summary.MissingResourcePriceItems, Rates.ResourceValuePerHour)}" : "Hourly rate unavailable";
    public string ItemsCountText => $"{UiFormat.Compact(Summary.LootItems + Summary.ResourceItems)} items acquired";
    public string ItemsFooterText => $"{UiFormat.Compact(Summary.LootItems)} items"
        + (IsSessionAverage && HasRecordedDuration && (Summary.LootValue > 0 || !HasMissingLootPrices) ? $" · {UiFormat.Silver(Rates.LootValuePerHour)} / h" : "")
        + (HasMissingLootPrices ? " *" : "");
    public string ItemsDetailsText => (HasLoot ? $"{LootItemsText}\n" : "") + ActivityDisplay.LootEmvBasis
        + (Summary.TrashedLootItems > 0 ? $"\n{TrashedText(Summary.TrashedLootItems)}" : "")
        + (HasMissingLootPrices ? $"\n{MissingLootPrices}" : "");
    private static string ValueRateText(long knownValue, long missingItems, double rate) => missingItems > 0 && knownValue == 0
        ? "EMV / hour unavailable" : $"{UiFormat.Silver(rate)} EMV / hour";

    // The stat cards: Silver, Fame, Combat and Kills. A headline per card, short "/ h" rates in the rows,
    // and empty rows dimmed rather than hidden so the cards keep one shape. The EMV rows have no room for
    // item counts, so their hover cards carry them.
    public string TotalSilverUnit => HasRecordedDuration ? $"{TotalSilverPerHour} / hour" : "";
    public string SilverRowRate => IsImported ? "" : ShortSilverRate(Rates.SilverPerHour);
    public string LootValueRowText => LootValue + (HasMissingLootPrices ? " *" : "");
    public string LootRowRate => HasRecordedDuration && Summary.LootValue > 0 ? ShortSilverRate(Rates.LootValuePerHour) : "";
    public bool HasLoot => Summary.LootItems > 0;
    public string ResourceValueRowText => ResourceValueText + (Summary.MissingResourcePriceItems > 0 ? " *" : "");
    public string GatheringRowDetails => (HasResources ? ResourceItemsText + (Summary.FishingItems > 0 ? $", {UiFormat.Compact(Summary.FishingItems)} of them fished" : "") : "Gathered and fished")
        + (HasResources && HasRecordedDuration && !IsImported ? $"\n{UiFormat.Compact(Rates.ResourceItemsPerHour)} items / hour" : "")
        + (Summary.TrashedResourceItems > 0 ? $"\n{TrashedText(Summary.TrashedResourceItems)}" : "")
        + (Summary.MissingResourcePriceItems > 0 ? $"\n{Summary.MissingResourcePriceItems:N0} items without EMV" : "");

    public string TotalFame => IsImported ? UiText.Unavailable : UiFormat.Compact(Summary.Fame);
    public string TotalFameUnit => IsImported || !HasRecordedDuration ? "" : $"{UiFormat.Compact(Rates.FamePerHour)} / hour";
    public string TotalFameDetailsText => "PvE + PvP + gathering fame" + (HasUnknownFame ? " + fame without a known activity" : "");
    public string PveFame => IsImported ? UiText.Unavailable : UiFormat.Compact(Summary.PveFame);
    public string PvpFame => IsImported ? UiText.Unavailable : UiFormat.Compact(Summary.PvpFame);
    public bool HasPveFame => Summary.PveFame > 0;
    public bool HasGatheringFame => Summary.GatheringFame + Summary.FishingFame > 0;
    public string PveFameRowRate => HasPveFame ? ShortFameRate(Summary.PveFame) : "";
    public string PvpFameRowRate => HasPvpFame ? ShortFameRate(Summary.PvpFame) : "";
    public string GatheringFameRowRate => HasGatheringFame ? ShortFameRate(Summary.GatheringFame + Summary.FishingFame) : "";

    public string DamageDealtUnit => IsImported ? "" : $"dealt · {DamageRate}";
    public string DeathsText => UiFormat.Compact(Summary.Deaths);
    public string DeathsRowRate => Summary.NonLethalDeaths <= 0 ? "" : Summary.NonLethalDeaths == Summary.Deaths ? "non-lethal" : $"{Summary.NonLethalDeaths:N0} non-lethal";
    public string KnockdownsText => UiFormat.Compact(Summary.Knockdowns);
    public bool HasPlayerKills => Summary.PlayerKills > 0;
    public bool HasDeaths => Summary.Deaths > 0;
    public bool HasKnockdowns => Summary.Knockdowns > 0;
    public string PlayerKillsRowLabel => "PvP kills";
    public string PlayerKillsRowRate => Summary.NonLethalPlayerKills <= 0 ? "" : Summary.NonLethalPlayerKills == Summary.PlayerKills ? "non-lethal" : $"{Summary.NonLethalPlayerKills:N0} non-lethal";

    public string ResourceValueRate => HasRecordedDuration && Summary.ResourceValue > 0 ? ShortSilverRate(Rates.ResourceValuePerHour) : "";

    private string ShortSilverRate(double perHour) => HasRecordedDuration ? $"{UiFormat.Silver(perHour)} / h" : "";
    private string ShortFameRate(double amount) => IsImported || !HasRecordedDuration ? "" : $"{UiFormat.Compact(ActivityProjection.GetFameRate(amount, Rates))} / h";
    private string FameRateText(double amount) => Summary.IsLegacyAggregate || !HasRecordedDuration ? UiText.NotRecorded : $"{UiFormat.Compact(ActivityProjection.GetFameRate(amount, Rates))} / hour";

}

public sealed class ActivitySessionRow : ObservableObject
{
    public ActivitySessionRow(ActivitySession source, ActivityScope scope)
    {
        Source = source;
        Update(source, scope);
    }

    public void Update(ActivitySession source, ActivityScope scope)
    {
        if (summary is not null && Source == source && this.scope == scope) return;
        Source = source;
        this.scope = scope;
        summary = ActivityProjection.GetSummary(source, scope);
        OnPropertyChanged(string.Empty);
    }

    public void RefreshDuration() => OnPropertyChanged(nameof(DurationText));

    public void RefreshSilver()
    {
        OnPropertyChanged(nameof(TotalSilverText));
        OnPropertyChanged(nameof(RunSummaryText));
        OnPropertyChanged(nameof(RunDetailsText));
    }

    public ActivitySession Source { get; private set; }
    public Guid Id => Source.Id;
    public string Title => ActivityDisplay.SessionTitle(Source);
    public string DurationText => UiFormat.Duration(ActivityProjection.GetDurationSeconds(Source, Source.State == ActivityState.Open ? DateTime.UtcNow : null));
    public string RunLabel => ActivityDisplay.RunLabel(Source);
    public string TotalSilverText => UiFormat.Silver((summary?.Silver ?? 0) + (summary?.LootValue ?? 0) + (summary?.ResourceValue ?? 0));
    public string RunSummaryText => $"{DurationText} · {TotalSilverText} silver";
    public string RunDetailsText => $"{Title}\n{UiFormat.LocalTime(Source.StartedAtUtc)} · {DurationText}\nSilver and items {TotalSilverText}";
    // The run the tracker has open now.
    private bool isLive;
    public bool IsLive { get => isLive; set => SetProperty(ref isLive, value); }
    private ActivityScope scope;
    private ActivitySummary? summary;
}

public sealed class ActivityEncounterRow : ObservableObject
{
    public ActivityEncounterRow(ActivityEncounter source, ActivityScope scope)
    {
        Source = source;
        Update(source, scope);
    }

    public void Update(ActivityEncounter source, ActivityScope scope)
    {
        if (hasSummary && Source == source && this.scope == scope) return;
        Source = source;
        this.scope = scope;
        hasSummary = true;
        var summary = ActivityProjection.GetSummary(source, scope);
        var rates = ActivityProjection.GetRates(summary, source);
        DamageDealt = summary.DamageDealt;
        HealingDone = summary.HealingDone;
        DamagePerSecond = rates.DamagePerSecond;
        HealingPerSecond = rates.HealingPerSecond;
        DamageText = UiFormat.Compact(DamageDealt);
        HealingText = UiFormat.Compact(HealingDone);
        DamageRateText = UiFormat.Compact(DamagePerSecond);
        HealingRateText = UiFormat.Compact(HealingPerSecond);
        OnPropertyChanged(string.Empty);
    }

    private ActivityScope scope;
    private bool hasSummary;

    public ActivityEncounter Source { get; private set; }
    public Guid Id => Source.Id;
    public int Number => Source.Number;
    public string StartedText => UiFormat.LocalTime(Source.StartedAtUtc);
    public string Location => Source.LocationName;
    public string Classification => ActivityDisplay.EncounterKind(Source.Kind);
    public string DurationText => UiFormat.Duration(Source.CombatDurationSeconds);
    // The numbers behind the texts, which the table sorts by.
    public double DamageDealt { get; private set; }
    public double DamagePerSecond { get; private set; }
    public double HealingDone { get; private set; }
    public double HealingPerSecond { get; private set; }
    public string DamageText { get; private set; } = "0";
    public string DamageRateText { get; private set; } = "0";
    public string HealingText { get; private set; } = "0";
    public string HealingRateText { get; private set; } = "0";
    public string StateText => ActivityDisplay.State(Source.State, Source.EndReason);
}

// totalDamage is everyone's damage in the table and topDamage the most one player did, for the share and its bar.
public sealed class ActivityPlayerRow(ActivityActorTotal source, double totalDamage = 0, double topDamage = 0)
{
    public ActivityActorTotal Source { get; } = source;
    public string ActorId => Source.ActorId;
    public string Name => ActivityDisplay.ActorName(Source.Name);
    public string Relationship => ActivityDisplay.Relationship(Source.Relationship);
    public bool IsYou => Source.Relationship == ActorRelationship.Self;
    public double Share => totalDamage > 0 ? Source.DamageDealt / totalDamage : 0;
    public double ShareBar => topDamage > 0 ? Source.DamageDealt / topDamage : 0;
    public bool HasShare => Share > 0;
    public string ShareText => HasShare ? UiFormat.Percent(Share) : "";
    // Rates divide by the player's own fight time (ActivityFightClock), as whole numbers so close players differ.
    public double DamagePerSecond => Source.FightSeconds > 0 ? Source.DamageDealt / Source.FightSeconds : 0;
    public double HealingPerSecond => Source.FightSeconds > 0 ? Source.HealingDone / Source.FightSeconds : 0;
    public string DamageRateText => Source.DamageDealt > 0 && Source.FightSeconds > 0 ? UiFormat.Whole(DamagePerSecond) : "";
    public string HealingRateText => Source.HealingDone > 0 && Source.FightSeconds > 0 ? UiFormat.Whole(HealingPerSecond) : "";
    public string FightTimeText => Source.FightSeconds > 0 ? UiFormat.Duration(Source.FightSeconds) : "";
    public string DamageDealt => UiFormat.Compact(Source.DamageDealt);
    public string DamageReceived => UiFormat.Compact(Source.DamageReceived);
    public string HealingDone => UiFormat.Compact(Source.HealingDone);
    public string HealingReceived => UiFormat.Compact(Source.HealingReceived);
    // Earnings stay blank when nothing was recorded; the game reports fame only for you.
    public string Fame => Source.Fame > 0 ? UiFormat.Compact(Source.Fame) : "";
    public string Silver => Source.SilverRaw > 0 ? UiFormat.Silver(Source.SilverRaw / 10000d) : "";
    public string Loot => ItemsText(Source.LootItems, Source.LootValue);
    public string Gathered => ItemsText(Source.GatheredItems, Source.GatheredValue);
    public string Deaths => Source.Deaths > 0 ? Source.Deaths.ToString("N0", CultureInfo.CurrentCulture) + ActivityDisplay.NonLethal(Source.NonLethalDeaths) : "";
    private static string ItemsText(long items, long value) => items <= 0 ? ""
        : $"{(value > 0 ? UiFormat.Silver(value) : UiText.None)} ({items.ToString("N0", CultureInfo.CurrentCulture)})";
}

// Players-table columns with at least one recorded value.
public sealed record ActivityPlayerColumns(bool Fame, bool Silver, bool Loot, bool Gathered, bool Deaths)
{
    /// <summary>Rows with each player's share of the damage in the table.</summary>
    public static IEnumerable<ActivityPlayerRow> Rows(IReadOnlyList<ActivityActorTotal> totals)
    {
        var total = totals.Sum(x => x.DamageDealt);
        var top = totals.Count == 0 ? 0 : totals.Max(x => x.DamageDealt);
        return totals.Select(x => new ActivityPlayerRow(x, total, top));
    }

    public static readonly ActivityPlayerColumns None = new(false, false, false, false, false);
    public static ActivityPlayerColumns From(IEnumerable<ActivityActorTotal> totals)
    {
        var rows = totals.ToArray();
        return new(rows.Any(x => x.Fame > 0), rows.Any(x => x.SilverRaw > 0), rows.Any(x => x.LootItems > 0),
            rows.Any(x => x.GatheredItems > 0), rows.Any(x => x.Deaths > 0));
    }
}

public sealed class ActivityMobRow(ActivityMobTotal source)
{
    // Kills without a known mob are grouped as "Unknown".
    public string MobUniqueName => source.MobId == "Unknown" ? "" : source.MobId;
    public string Name => ActivityDisplay.MobName(source.Name);
    public long Kills => source.Kills;
    public string Count => UiFormat.Compact(source.Kills);
    public string KillsText => UiFormat.Count(source.Kills, "kill");
    public string InferredCount => UiFormat.Compact(source.InferredKills);
    public ActivityTip Tip => new(Name, KillsText, Mob: MobUniqueName);
}

/// <summary>
/// A hover card for an item or a mob in the Activity tables and tiles: its image larger than the row shows it, a title
/// and details under it, like the chart and map tooltips.
/// </summary>
public sealed record ActivityTip(string Title, string Details = "", string ItemUniqueName = "", int Quality = 1, string Mob = "")
{
    public bool IsItem => ItemUniqueName.Length > 0;
    public bool IsMob => Mob.Length > 0;
    public bool HasDetails => Details.Length > 0;
}

public sealed class ActivityLootRow(ActivityEvent source)
{
    public ActivityEvent SourceEvent { get; } = source;
    public Guid Id => source.Id;
    public bool IsImported => source.Kind == ActivityEventKind.LegacyGatheringAggregate;
    public DateTime CapturedAtUtc => source.CapturedAtUtc;
    public string TimeText => IsImported ? "Session total" : UiFormat.LocalTime(source.CapturedAtUtc);
    public string DateTimeText => UiFormat.LocalDateTime(source.CapturedAtUtc) + (IsImported ? " · session total" : "");
    public string Recipient => ActivityDisplay.ActorName(source.SourceName, source.SourceKind);
    public string Guild => source.SourceGuild;
    public string Alliance => source.SourceAlliance;
    // Target affiliation is the looted player's when the loot came from a player.
    public string LootSourceGuild => source.TargetGuild;
    public string LootSourceAlliance => source.TargetAlliance;
    public string Relationship => ActivityDisplay.Relationship(source.SourceRelationship);
    public string ItemUniqueName => source.ItemUniqueName ?? "";
    public string ItemName => ActivityDisplay.ItemName(source.ItemName);
    public int ImageQuality => source.Quality ?? 1;
    public string Quality => ItemQuality.Format(source.Quality);
    // The table sorts by these; rows without a quantity or an EMV sort below every number.
    // A trashed item is listed with what it took off: its quantity and EMV count down.
    public bool IsTrashed => source.Kind == ActivityEventKind.Trashed;
    private int Sign => IsTrashed ? -1 : 1;
    public long? Quantity => source.Quantity > 0 ? Sign * source.Quantity : null;
    public long? Value => source.Quantity > 0 ? Sign * ActivityProjection.GetLootValue(source) : null;
    public string AmountText => source.Quantity > 0 ? UiFormat.Compact(Sign * source.Quantity) : source.Evidence == ActivityEvidence.Supplemental ? "Pending" : UiText.Unknown;
    public string UnitValueText => source.EstimatedUnitValue is { } value ? UiFormat.Silver(value) : UiText.Unavailable;
    public string ValueText => source.Quantity <= 0 ? source.Evidence == ActivityEvidence.Supplemental ? "Quantity pending" : "Unknown quantity" : ActivityProjection.GetLootValue(source) is { } value
        ? UiFormat.Silver(Sign * value) + (EmvName == BlackMarketEmv ? $" ({BlackMarketEmv})" : "") : UiText.Unavailable;
    private const string BlackMarketEmv = "Black Market EMV";
    // Loot uses the EMV chosen in Settings › Trackers; rows priced before the kind was recorded cannot tell which.
    private string EmvName => ActivityItemValuationService.ValuedAs(source) != ActivityEventKind.Loot ? "EMV" : ActivityItemValuationService.IsBlackMarketEmv(source) switch
    {
        true => BlackMarketEmv,
        false => "Royal EMV",
        null => "Black Market EMV or Royal EMV"
    };
    public string Source => source.Kind switch
    {
        ActivityEventKind.Gathered => "Gathering",
        ActivityEventKind.FishingReward => "Fishing",
        ActivityEventKind.LegacyGatheringAggregate => "Gathering",
        ActivityEventKind.Trashed => "Trashed",
        _ => ActivityDisplay.LootSource(source.LootSourceName, source.LootSourceKind)
    };
    public string Location => string.IsNullOrWhiteSpace(source.LocationName) ? UiText.Unavailable : source.LocationName;
    public string Evidence => IsImported ? "Imported summary" : source.Evidence == ActivityEvidence.Supplemental ? "Pending" : source.Evidence.ToString();
    public ActivityTip ItemTip => new(ItemName, Quality + "\n" + (source.EstimatedUnitValue is null
        ? "EMV unavailable" : $"{EmvName} each: {UnitValueText} silver")
        + (source.EstimatedUnitValue is not null && source.Quality is null
            ? ActivityItemValuationService.ValuedAs(source) == ActivityEventKind.Loot ? $"\nAverage {EmvName} across qualities 1-4" : "\nNormal-quality EMV" : "")
        + (source.Evidence != ActivityEvidence.Confirmed ? "\nNot included in totals" : ""), ItemUniqueName, ImageQuality);
    public string RecipientDetails => $"{Recipient} · {Relationship}{(string.IsNullOrWhiteSpace(Guild) ? "" : $"\nGuild: {Guild}")}{(string.IsNullOrWhiteSpace(Alliance) ? "" : $"\nAlliance: {Alliance}")}";
    public string ContextDetails => Location;
}

// History › Loot grouped by item: one item's pickups added up, as the loot totals count them.
public sealed class ActivityLootTotalRow(ActivityLootTotal source)
{
    public string ItemUniqueName => source.UniqueName ?? "";
    public string ItemName => ActivityDisplay.ItemName(source.Name);
    public int ImageQuality => source.Quality ?? 1;
    public string Quality => ItemQuality.Format(source.Quality);
    // What's left of what was picked up: a bin beside the amount marks trashed ones, and its hover says how many.
    public long Quantity => source.Quantity - source.TrashedQuantity;
    public string QuantityText => UiFormat.Compact(Quantity);
    public bool HasTrashed => source.TrashedQuantity > 0;
    public string? QuantityDetails => HasTrashed
        ? $"{UiFormat.Compact(source.Quantity)} picked up · {UiFormat.Compact(source.TrashedQuantity)} trashed" : null;
    // The table sorts by these; an item without any EMV sorts below every number.
    public long? Value => source.PricedPickups > 0 ? source.KnownValue : null;
    // Like a pickup's EMV, it says when the Black Market EMV priced it, and how many items had no EMV.
    public string ValueText
    {
        get
        {
            if (Value is not { } value) return UiText.Unavailable;
            var notes = new List<string>();
            if (source.BlackMarketPickups == source.PricedPickups) notes.Add("Black Market EMV");
            if (source.MissingPriceItems > 0) notes.Add($"{source.MissingPriceItems:N0} without EMV");
            return UiFormat.Silver(value) + (notes.Count > 0 ? $" ({string.Join(", ", notes)})" : "");
        }
    }
    public long Pickups => source.Pickups;
    public string PickupsText => UiFormat.Whole(source.Pickups);
    public DateTime LastPickedUpUtc => source.LastPickedUpUtc;
    public string LastPickedUpText => UiFormat.LocalTime(source.LastPickedUpUtc);
}

public sealed class ActivityEventRow(ActivityEvent source)
{
    public ActivityEvent SourceEvent { get; } = source;
    public Guid Id => source.Id;
    public DateTime CapturedAtUtc => source.CapturedAtUtc;
    public string TimeText => UiFormat.LocalTime(source.CapturedAtUtc);
    public string Kind => source.Kind switch
    {
        ActivityEventKind.MobKilled => "Mob killed",
        ActivityEventKind.Fame => ActivityDisplay.FameKind(ActivityClassification.GetFameCategory(source)),
        ActivityEventKind.PlayerKilled => "Player killed",
        ActivityEventKind.CaptureGap => "Recording paused",
        ActivityEventKind.OutcomeEvidence => "Other activity",
        ActivityEventKind.Gathered => "Gathered",
        ActivityEventKind.FishingReward => "Fishing",
        ActivityEventKind.LegacyGatheringAggregate => "Imported gathering total",
        ActivityEventKind.Silver => "Silver picked up",
        ActivityEventKind.Loot => "Loot picked up",
        ActivityEventKind.Trashed => "Trashed",
        ActivityEventKind.Knockdown => "Knocked down",
        ActivityEventKind.Location => "Location changed",
        ActivityEventKind.LegacyImportMarker => "Imported gathering",
        ActivityEventKind.PartyJoined => ActivityPartyDetails.Parse(source.DetailsJson) is { Roster: true } ? "In party" : "Joined party",
        ActivityEventKind.PartyLeft => "Left party",
        ActivityEventKind.Death => ActivityDatabaseFunctions.JsonLong(source.DetailsJson, "$.Lethal") == 0 ? "Death (non-lethal)" : "Death",
        _ => source.Kind.ToString()
    };
    public string Source => string.IsNullOrWhiteSpace(source.SourceName) && source.Kind is not (ActivityEventKind.Damage or ActivityEventKind.Healing or ActivityEventKind.PlayerKilled or ActivityEventKind.Death or ActivityEventKind.Knockdown)
        ? "" : ActivityDisplay.ActorName(source.SourceName, source.SourceKind);
    public string Target => source.Kind is ActivityEventKind.Damage or ActivityEventKind.Healing or ActivityEventKind.MobKilled or ActivityEventKind.PlayerKilled or ActivityEventKind.Death or ActivityEventKind.Knockdown
        ? ActivityDisplay.ActorName(source.TargetName, source.TargetKind) : "";
    // A mob shows its portrait beside its name. Kills keep the mob's unique name; other events find it by name.
    public string SourceMob => Source.Length > 0 && source.SourceKind == ActivityActorKind.Mob && Source != "Unknown mob" ? source.SourceName : "";
    public bool HasSourceMob => SourceMob.Length > 0;
    public ActivityTip? SourceTip => HasSourceMob ? new(Source, Mob: SourceMob) : null;
    public string TargetMob => Target.Length == 0 || Target == "Unknown mob" ? "" : source.Kind == ActivityEventKind.MobKilled
        ? string.IsNullOrWhiteSpace(source.MobUniqueName) ? source.TargetName : source.MobUniqueName
        : source.TargetKind == ActivityActorKind.Mob ? source.TargetName : "";
    public bool HasTargetMob => TargetMob.Length > 0;
    public ActivityTip? TargetTip => HasTargetMob ? new(Target, Mob: TargetMob) : null;
    // Loot, gathering and fishing rows show the item's icon beside their details.
    public string ItemUniqueName => source.Kind is ActivityEventKind.Loot or ActivityEventKind.Gathered or ActivityEventKind.FishingReward
        or ActivityEventKind.LegacyGatheringAggregate or ActivityEventKind.Trashed ? source.ItemUniqueName ?? "" : "";
    public bool HasItem => ItemUniqueName.Length > 0;
    public int ImageQuality => source.Quality is >= 1 and <= 5 ? source.Quality.Value : 1;
    public ActivityTip? ItemTip => HasItem ? new(ActivityDisplay.ItemName(source.ItemName), ItemQuality.Format(source.Quality), ItemUniqueName, ImageQuality) : null;
    public string Location => source.LocationName;
    public string Evidence => source.Evidence == ActivityEvidence.Supplemental ? source.Kind == ActivityEventKind.Loot ? "Pending" : "Unverified" : source.Evidence.ToString();
    public string Description => source.Kind switch
    {
        ActivityEventKind.Fame when source.Evidence == ActivityEvidence.Supplemental => "Amount unknown",
        ActivityEventKind.Fame => UiFormat.Compact(ActivityProjection.Contribution(source, ActivityScope.AllObserved).Fame),
        ActivityEventKind.Damage or ActivityEventKind.Healing => UiFormat.Compact(source.Amount),
        ActivityEventKind.Silver => source.HasKnownNetSilver ? $"{source.SilverRaw / 10000d:N0} silver" : "Amount unknown",
        ActivityEventKind.Loot or ActivityEventKind.Gathered or ActivityEventKind.FishingReward or ActivityEventKind.LegacyGatheringAggregate or ActivityEventKind.Trashed => source.Quantity > 0 ? $"{UiFormat.Compact(source.Quantity)} × {ActivityDisplay.ItemName(source.ItemName)}" : $"Quantity unknown · {ActivityDisplay.ItemName(source.ItemName)}",
        ActivityEventKind.PartyJoined or ActivityEventKind.PartyLeft => ActivityPartyDetails.Parse(source.DetailsJson) is { PartySize: > 0 } party
            ? party.PartySize == 1 ? "Now solo" : $"Party size {party.PartySize:N0}" : "",
        _ => ""
    };
}

internal static class ActivityDisplay
{
    /// <summary>Which EMV loot uses, as chosen in Settings › Trackers.</summary>
    public static string LootEmvBasis => ActivityItemValuationService.LootEmvChoice == ActivityLootEmv.Royal
        ? "Royal EMV when available, otherwise Black Market EMV"
        : "Black Market EMV when available, otherwise Royal EMV";
    public static string Server(string value) => string.IsNullOrWhiteSpace(value) ? "Unknown server" : int.TryParse(value, out var id) ? AlbionServers.Get(id)?.Name ?? value : value;
    public static string EncounterKind(ActivityEncounterKind value) => value switch
    { ActivityEncounterKind.Pve => "PvE", ActivityEncounterKind.Pvp => "PvP", _ => value.ToString() };
    public static string FameKind(ActivityFameCategory value) => value switch
    {
        ActivityFameCategory.Pve => "Combat fame",
        ActivityFameCategory.Pvp => "PvP fame",
        ActivityFameCategory.Gathering => "Gathering fame",
        ActivityFameCategory.Fishing => "Fishing fame",
        _ => "Fame"
    };
    public static string SessionTitle(ActivitySession value)
    {
        if (ActivityProjection.GetSummary(value, ActivityScope.Personal).IsLegacyAggregate) return string.IsNullOrWhiteSpace(value.Title) ? "Gathering · Imported summary" : value.Title;
        if (value.Kind == ActivitySessionKind.Roaming) return string.IsNullOrWhiteSpace(value.LocationName) ? "Activity" : $"Activity in {value.LocationName}";
        var kind = SessionKind(value.Kind);
        return string.IsNullOrWhiteSpace(value.LocationName) || string.Equals(kind, value.LocationName, StringComparison.OrdinalIgnoreCase)
            ? kind : $"{kind} · {value.LocationName}";
    }
    // Short run names for chips and play session titles: the zone for open world, the activity otherwise.
    public static string RunLabel(ActivitySession value)
    {
        if (ActivityProjection.GetSummary(value, ActivityScope.Personal).IsLegacyAggregate) return "Imported gathering";
        if (value.Kind == ActivitySessionKind.Roaming) return string.IsNullOrWhiteSpace(value.LocationName) ? "Open world" : value.LocationName;
        return value.Kind switch
        {
            ActivitySessionKind.Corrupted => "Corrupted",
            ActivitySessionKind.MistsDungeon => "Mists dungeon",
            ActivitySessionKind.StaticDungeon => "Static dungeon",
            _ => SessionKind(value.Kind)
        };
    }

    // "Wyre Forest · Mists ×2 · Dungeon", in the order first visited. Open-world stretches you only walked
    // through are left out while another run has something in it.
    public static string PlaySessionTitle(IReadOnlyList<ActivitySession> runs)
    {
        if (runs.Count == 0) return "Session";
        var named = runs.Where(x => x.Kind != ActivitySessionKind.Roaming || HasActivity(x)).ToArray();
        if (named.Length == 0) named = runs.ToArray();
        if (named.Length == 1) return SessionTitle(named[0]);
        var labels = named.OrderBy(x => x.StartedAtUtc).GroupBy(RunLabel, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key).ToArray();
        return labels.Length <= 3 ? string.Join(" · ", labels) : $"{string.Join(" · ", labels.Take(3))} · +{labels.Length - 3} more";
    }

    // Whether you or your party did anything in a run; a run you only walked through has its path and nothing else.
    public static bool HasActivity(ActivitySession run)
    {
        var s = ActivityProjection.GetSummary(run, ActivityScope.Party);
        return s.Tags != ActivityTags.None || s.IsLegacyAggregate || s.DamageDealt + s.DamageReceived + s.HealingDone + s.HealingReceived > 0
            || s.Fame != 0 || s.SilverRaw != 0 || s.UnknownSilverEvents > 0 || s.LootItems > 0 || s.ResourceItems > 0
            || s.MobKills + s.PlayerKills + s.Deaths + s.Knockdowns > 0;
    }

    public static string SessionKind(ActivitySessionKind value) => value switch
    {
        ActivitySessionKind.Roaming => "Open world",
        ActivitySessionKind.Corrupted => "Corrupted dungeon",
        ActivitySessionKind.MistsDungeon => "Mists dungeon",
        ActivitySessionKind.AbyssalDepths => "Abyssal Depths",
        ActivitySessionKind.DragonArea => "Ancient Lands",
        ActivitySessionKind.StaticDungeon => "Static dungeon",
        _ => value.ToString()
    };
    public static string Tags(ActivityTags tags) => string.Join(" · ", new[]
    {
        tags.HasFlag(ActivityTags.Gathering) ? "Gathering" : null,
        tags.HasFlag(ActivityTags.Pve) ? "PvE" : null,
        tags.HasFlag(ActivityTags.Pvp) ? "PvP" : null
    }.Where(value => value is not null));
    public static string ItemName(string? value) => string.IsNullOrWhiteSpace(value) || value == "Unset" || value.StartsWith('@') || value.Contains('_') ? "Unknown item" : value;
    public static string ActorName(string? value, ActivityActorKind kind = ActivityActorKind.Unknown)
        => kind == ActivityActorKind.Mob ? MobName(value) : string.IsNullOrWhiteSpace(value) || Guid.TryParse(value, out _) ? UiText.Unknown : value;
    public static string MobName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "Unknown" || value.StartsWith('@') || value.Contains('_')
            || value.StartsWith("Mob ", StringComparison.Ordinal) && (value[4..] == "?" || int.TryParse(value[4..], out _))) return "Unknown mob";
        return value;
    }
    public static string LootSource(string? name, string? kind)
    {
        if (string.Equals(kind, "Player", StringComparison.OrdinalIgnoreCase)) return ActorName(name);
        if (string.Equals(kind, "Chest", StringComparison.OrdinalIgnoreCase)
            || name?.Contains("CHEST", StringComparison.OrdinalIgnoreCase) == true
            || name?.Contains("TREASURE", StringComparison.OrdinalIgnoreCase) == true) return "Chest";
        if (string.Equals(kind, "Mob", StringComparison.OrdinalIgnoreCase) || name?.StartsWith("@MOB", StringComparison.OrdinalIgnoreCase) == true)
            return string.IsNullOrWhiteSpace(name) || name.StartsWith('@') || name.Contains('_') ? "Mob" : name;
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, "Unknown", StringComparison.OrdinalIgnoreCase))
            return string.Equals(kind, "Player", StringComparison.OrdinalIgnoreCase) ? "Player" : UiText.Unknown;
        return name.StartsWith('@') || Guid.TryParse(name, out _) ? UiText.Unknown : name;
    }
    public static string NonLethal(long count) => count > 0 ? $" ({count:N0} non-lethal)" : "";
    public static string Relationship(ActorRelationship value) => value switch { ActorRelationship.Self => "You", ActorRelationship.Party => "Party", ActorRelationship.Other => "Other", _ => UiText.Unknown };
    public static string State(ActivityState state, ActivityEndReason reason) => state == ActivityState.Open ? "Active"
        : state == ActivityState.Interrupted ? "Interrupted" : reason == ActivityEndReason.Finished ? "Finished" : "Ended";
}

public sealed class ActivityResourceRow(ActivityResourceTotal source)
{
    public string ItemUniqueName => source.UniqueName ?? "";
    public string ItemName => ActivityDisplay.ItemName(source.Name);
    public int ImageQuality => source.Quality ?? 1;
    public string Method => source.Source switch { ActivityResourceMethod.Gathering => "Gathering", ActivityResourceMethod.Fishing => "Fishing", _ => "Gathered resources" };
    // What's left of what was gathered: a bin beside the amount marks trashed ones, and the hover says how many.
    public string QuantityText => UiFormat.Compact(source.Quantity - source.TrashedQuantity);
    public bool HasTrashed => source.TrashedQuantity > 0;
    public string ValueText => source.KnownValue == 0 && source.MissingPriceItems > 0 ? UiText.Unavailable : UiFormat.Silver(source.KnownValue);
    public bool HasMissingPrices => source.MissingPriceItems > 0;
    public string ValueLabel => "Total EMV";
    public string MissingPricesText => source.MissingPriceItems > 0 ? $"{source.MissingPriceItems:N0} without EMV" : "";
    private string Acquired => source.Source switch { ActivityResourceMethod.Fishing => "caught", ActivityResourceMethod.Gathering => "gathered", _ => "picked up" };
    private string TrashedText => HasTrashed ? $"\n{UiFormat.Compact(source.Quantity)} {Acquired} · {UiFormat.Compact(source.TrashedQuantity)} trashed" : "";
    public ActivityTip Tip => new(ItemName, $"{ItemQuality.Format(source.Quality)}\n{QuantityText} items · EMV {ValueText} silver" + TrashedText +
        (JournalValueText is { } journal ? $"\n{journal}" : "") +
        (HasMissingPrices ? $"\n{MissingPricesText}" : ""), ItemUniqueName, ImageQuality);

    // A filled journal is worth the full journal minus the empty one it replaced.
    private string? JournalValueText
    {
        get
        {
            if (source.FullJournalValue <= 0) return null;
            var journals = UiFormat.Noun(source.Quantity - source.MissingPriceItems, "journal");
            return $"Full {journals} EMV {UiFormat.Silver(source.FullJournalValue)} − empty {journals} EMV {UiFormat.Silver(source.EmptyJournalValue)}" +
                $" = {UiFormat.Silver(source.KnownValue)} silver";
        }
    }
}
