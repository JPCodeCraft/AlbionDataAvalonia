using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Items;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Network.Models;
using AlbionDataAvalonia.Ui;
using CommunityToolkit.Mvvm.ComponentModel;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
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
    public string TotalSilver => UiFormat.Compact(Summary.Silver + Summary.LootValue + Summary.ResourceValue);
    public string TotalSilverPerHour => HasRecordedDuration ? UiFormat.Compact(Rates.SilverPerHour + Rates.LootValuePerHour + Rates.ResourceValuePerHour) : UiText.Unavailable;
    public string TotalSilverDetailsText => (IsImported ? AppText.Get("activity.stats.silverImportedTip") : AppText.Get("activity.stats.silverTip"))
        + (HasMissingItemPrices || HasUnknownSilver ? "\n" + AppText.Get("activity.stats.silverExcludes") : "");
    // Items the character trashed come off the EMV they were counted in; the hover cards say how many.
    private static string TrashedText(long items) => AppText.Get("activity.stats.trashed", ("count", items));
    public string Silver => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Compact(Summary.Silver);
    public string LootValue => Summary.LootValue == 0 && Summary.MissingLootPriceCount > 0 ? UiText.Unavailable : UiFormat.Compact(Summary.LootValue);
    public string LootItemsText => AppText.Get("activity.stats.itemsPickedUp", ("count", Summary.LootItems), ("amount", UiFormat.Compact(Summary.LootItems)));
    public string MobKills => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Compact(Summary.MobKills);
    public string PlayerKills => Summary.IsLegacyAggregate ? UiText.Unavailable : UiFormat.Compact(Summary.PlayerKills);
    public string DamageRate => Summary.IsLegacyAggregate ? UiText.NotRecorded : UiText.Dps(Rates.DamagePerSecond);
    public string DamageReceivedRate => Summary.IsLegacyAggregate ? UiText.NotRecorded : UiText.Dps(Rates.DamageReceivedPerSecond);
    public string HealingRate => Summary.IsLegacyAggregate ? UiText.NotRecorded : UiText.Hps(Rates.HealingPerSecond);
    public string HealingReceivedRate => Summary.IsLegacyAggregate ? UiText.NotRecorded : UiText.Hps(Rates.HealingReceivedPerSecond);
    public string GatheringFameDetailsText => Summary.FishingFame > 0
        ? AppText.Get("activity.stats.gatheringFameSplit", ("gathering", UiFormat.Compact(Summary.GatheringFame)), ("fishing", UiFormat.Compact(Summary.FishingFame)))
        : AppText.Get("activity.stats.gatheringFameTip");
    public bool HasUnknownSilver => Summary.UnknownSilverCount > 0;
    public bool HasMissingLootPrices => Summary.MissingLootPriceCount > 0;
    public string UnknownSilver => AppText.Get("activity.stats.unknownPickups", ("count", Summary.UnknownSilverCount));
    public string SilverDetailsText => AppText.Get("activity.stats.pickedUpTip")
        + (HasUnknownSilver ? $"\n{UnknownSilver}" : "");
    public string MissingLootPrices => AppText.Get("activity.stats.withoutEmv", ("count", Summary.MissingLootPriceCount));
    // Non-lethal kills and deaths count in the totals and are labelled wherever they appear.
    public string DeathsAndKnockdowns => Summary.IsLegacyAggregate ? "" : string.Join(" · ", new[]
    {
        Summary.Deaths <= 0 ? null : Summary.NonLethalDeaths == Summary.Deaths
            ? AppText.Get("activity.stats.nonLethalDeathCount", ("count", Summary.Deaths))
            : AppText.Get("activity.stats.deathCount", ("count", Summary.Deaths)) + ActivityDisplay.NonLethal(Summary.NonLethalDeaths),
        Summary.Knockdowns > 0 ? AppText.Get("activity.stats.knockdownCount", ("count", Summary.Knockdowns)) : null
    }.Where(value => value is not null));
    public string OutcomesDetailsText => AppText.Get("activity.stats.outcomes", ("mobs", MobKills),
            ("kills", PlayerKills + ActivityDisplay.NonLethal(Summary.NonLethalPlayerKills)),
            ("deaths", UiFormat.Whole(Summary.Deaths) + ActivityDisplay.NonLethal(Summary.NonLethalDeaths)),
            ("knockdowns", UiFormat.Whole(Summary.Knockdowns))) +
        (Summary.NonLethalPlayerKills + Summary.NonLethalDeaths > 0 ? "\n" + AppText.Get("activity.stats.nonLethalTip") : "");
    public bool HasResources => Summary.ResourceItems > 0;
    public bool HasMissingItemPrices => Summary.MissingPriceItems + Summary.MissingResourcePriceItems > 0;
    // What's left after trashing, like the EMV beside it.
    public string ResourceQuantityText => UiFormat.Compact(Summary.ResourceItems - Summary.TrashedResourceItems);
    public string ResourceValueText => Summary.ResourceValue == 0 && Summary.MissingResourcePriceItems > 0 ? UiText.Unavailable : UiFormat.Compact(Summary.ResourceValue);
    public string ItemsDetailsText => (HasLoot ? $"{LootItemsText}\n" : "") + ActivityDisplay.LootEmvBasis
        + (Summary.TrashedLootItems > 0 ? $"\n{TrashedText(Summary.TrashedLootItems)}" : "")
        + (HasMissingLootPrices ? $"\n{MissingLootPrices}" : "");

    // The stat cards: Silver, Fame, Combat and Kills. A headline per card, short "/ h" rates in the rows,
    // and empty rows dimmed rather than hidden so the cards keep one shape. The EMV rows have no room for
    // item counts, so their hover cards carry them.
    public string TotalSilverUnit => HasRecordedDuration ? AppText.Get("app.rates.perHour", ("amount", TotalSilverPerHour)) : "";
    public string SilverRowRate => IsImported ? "" : ShortRate(Rates.SilverPerHour);
    public string LootValueRowText => LootValue + (HasMissingLootPrices ? " *" : "");
    public string LootRowRate => HasRecordedDuration && Summary.LootValue > 0 ? ShortRate(Rates.LootValuePerHour) : "";
    public bool HasLoot => Summary.LootItems > 0;
    public string ResourceValueRowText => ResourceValueText + (Summary.MissingResourcePriceItems > 0 ? " *" : "");
    public string GatheringRowDetails => (!HasResources ? AppText.Get("activity.stats.gatheredTip")
            : Summary.FishingItems > 0 ? AppText.Get("activity.stats.itemsGatheredFished", ("count", Summary.ResourceItems),
                ("amount", UiFormat.Compact(Summary.ResourceItems)), ("fished", UiFormat.Compact(Summary.FishingItems)))
            : AppText.Get("activity.stats.itemsGathered", ("count", Summary.ResourceItems), ("amount", UiFormat.Compact(Summary.ResourceItems))))
        + (HasResources && HasRecordedDuration && !IsImported
            ? "\n" + AppText.Get("activity.stats.itemsPerHour", ("amount", UiFormat.Compact(Rates.ResourceItemsPerHour))) : "")
        + (Summary.TrashedResourceItems > 0 ? $"\n{TrashedText(Summary.TrashedResourceItems)}" : "")
        + (Summary.MissingResourcePriceItems > 0
            ? "\n" + AppText.Get("activity.stats.withoutEmv", ("count", Summary.MissingResourcePriceItems)) : "");

    public string TotalFame => IsImported ? UiText.Unavailable : UiFormat.Compact(Summary.Fame);
    public string TotalFameUnit => IsImported || !HasRecordedDuration ? "" : UiText.PerHour(Rates.FamePerHour);
    public string TotalFameDetailsText => HasUnknownFame ? AppText.Get("activity.stats.fameUnknownTip") : AppText.Get("activity.stats.fameTip");
    public string PveFame => IsImported ? UiText.Unavailable : UiFormat.Compact(Summary.PveFame);
    public string PvpFame => IsImported ? UiText.Unavailable : UiFormat.Compact(Summary.PvpFame);
    public bool HasPveFame => Summary.PveFame > 0;
    public bool HasGatheringFame => Summary.GatheringFame + Summary.FishingFame > 0;
    public string CombatFameRate => FameRateText(Summary.CombatFame);
    public string GatheringFameRate => FameRateText(Summary.GatheringFame + Summary.FishingFame);
    public string ResourceItemsText => AppText.Get("activity.stats.itemsGathered",
        ("count", Summary.ResourceItems), ("amount", UiFormat.Compact(Summary.ResourceItems)));
    public string ResourceRateText
    {
        get
        {
            var items = UiFormat.Compact(Rates.ResourceItemsPerHour);
            return !HasRecordedDuration ? AppText.Get("streamer.noRate")
                : Summary.MissingResourcePriceItems > 0 && Summary.ResourceValue == 0 ? AppText.Get("streamer.gatheringRateNoEmv", ("items", items))
                : AppText.Get("streamer.gatheringRate", ("items", items), ("value", UiFormat.Compact(Rates.ResourceValuePerHour)));
        }
    }
    public string PveFameRowRate => HasPveFame ? ShortFameRate(Summary.PveFame) : "";
    public string PvpFameRowRate => HasPvpFame ? ShortFameRate(Summary.PvpFame) : "";
    public string GatheringFameRowRate => HasGatheringFame ? ShortFameRate(Summary.GatheringFame + Summary.FishingFame) : "";

    public string DamageDealtUnit => IsImported ? "" : AppText.Get("activity.stats.dealt", ("rate", DamageRate));
    public string DeathsText => UiFormat.Compact(Summary.Deaths);
    public string DeathsRowRate => NonLethalPart(Summary.NonLethalDeaths, Summary.Deaths);
    public string KnockdownsText => UiFormat.Compact(Summary.Knockdowns);
    public bool HasPlayerKills => Summary.PlayerKills > 0;
    public bool HasDeaths => Summary.Deaths > 0;
    public bool HasKnockdowns => Summary.Knockdowns > 0;
    public string PlayerKillsRowRate => NonLethalPart(Summary.NonLethalPlayerKills, Summary.PlayerKills);
    private static string NonLethalPart(long nonLethal, long total) => nonLethal <= 0 ? ""
        : nonLethal == total ? AppText.Get("activity.stats.nonLethal") : AppText.Get("activity.stats.nonLethalCount", ("count", nonLethal));

    public string ResourceValueRate => HasRecordedDuration && Summary.ResourceValue > 0 ? ShortRate(Rates.ResourceValuePerHour) : "";

    private string ShortRate(double perHour) => HasRecordedDuration ? UiText.PerHourShort(perHour) : "";
    private string FameRateText(double amount) => Summary.IsLegacyAggregate || !HasRecordedDuration ? UiText.NotRecorded
        : UiText.PerHour(ActivityProjection.GetFameRate(amount, Rates));
    private string ShortFameRate(double amount) => IsImported || !HasRecordedDuration ? "" : UiText.PerHourShort(ActivityProjection.GetFameRate(amount, Rates));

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
    public void RefreshNumbers() => OnPropertyChanged(string.Empty);

    public ActivitySession Source { get; private set; }
    public Guid Id => Source.Id;
    public string Title => ActivityDisplay.SessionTitle(Source);
    public string DurationText => UiFormat.Duration(ActivityProjection.GetDurationSeconds(Source, Source.State == ActivityState.Open ? DateTime.UtcNow : null));
    public string RunLabel => ActivityDisplay.RunLabel(Source);
    public string TotalSilverText => UiFormat.Compact((summary?.Silver ?? 0) + (summary?.LootValue ?? 0) + (summary?.ResourceValue ?? 0));
    public string RunSummaryText => AppText.Get("activity.run.summary", ("duration", DurationText), ("silver", TotalSilverText));
    public string RunDetailsText => $"{Title}\n{UiFormat.LocalTime(Source.StartedAtUtc)} · {DurationText}\n" + AppText.Get("activity.run.silverAndItems", ("silver", TotalSilverText));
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
        OnPropertyChanged(string.Empty);
    }

    public void RefreshNumbers() => OnPropertyChanged(string.Empty);

    private ActivityScope scope;
    private bool hasSummary;

    public ActivityEncounter Source { get; private set; }
    public Guid Id => Source.Id;
    public int Number => Source.Number;
    public string StartedText => UiFormat.LocalTime(Source.StartedAtUtc);
    public string Location => AppText.Texts.Place(Source.LocationName);
    public string Classification => ActivityDisplay.EncounterKind(Source.Kind);
    public string DurationText => UiFormat.Duration(Source.CombatDurationSeconds);
    // The numbers behind the texts, which the table sorts by.
    public double DamageDealt { get; private set; }
    public double DamagePerSecond { get; private set; }
    public double HealingDone { get; private set; }
    public double HealingPerSecond { get; private set; }
    public string DamageText => UiFormat.Compact(DamageDealt);
    public string DamageRateText => UiFormat.Compact(DamagePerSecond);
    public string HealingText => UiFormat.Compact(HealingDone);
    public string HealingRateText => UiFormat.Compact(HealingPerSecond);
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
    public string Silver => Source.SilverRaw > 0 ? UiFormat.Compact(Source.SilverRaw / 10000d) : "";
    public string Loot => ItemsText(Source.LootItems, Source.LootValue);
    public string Gathered => ItemsText(Source.GatheredItems, Source.GatheredValue);
    public string Deaths => Source.Deaths > 0 ? Source.Deaths.ToString("N0", CultureInfo.CurrentCulture) + ActivityDisplay.NonLethal(Source.NonLethalDeaths) : "";
    private static string ItemsText(long items, long value) => items <= 0 ? ""
        : $"{(value > 0 ? UiFormat.Compact(value) : UiText.None)} ({items.ToString("N0", CultureInfo.CurrentCulture)})";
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
    public string KillsText => AppText.Get("activity.counts.kills", ("count", source.Kills));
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
    public string TimeText => IsImported ? AppText.Get("activity.loot.sessionTotal") : UiFormat.LocalTime(source.CapturedAtUtc);
    public string DateTimeText => IsImported
        ? AppText.Get("activity.loot.dateSessionTotal", ("date", UiFormat.LocalDateTime(source.CapturedAtUtc))) : UiFormat.LocalDateTime(source.CapturedAtUtc);
    public string Recipient => ActivityDisplay.ActorName(source.SourceName, source.SourceKind);
    private bool InferredPickup => source.Kind == ActivityEventKind.Loot && source.Evidence == ActivityEvidence.Inferred;
    public string Guild => source.SourceGuild;
    public string Alliance => source.SourceAlliance;
    // Target affiliation is the looted player's when the loot came from a player.
    public string LootSourceGuild => source.TargetGuild;
    public string LootSourceAlliance => source.TargetAlliance;
    public string Relationship => ActivityDisplay.Relationship(source.SourceRelationship);
    public string ItemUniqueName => source.ItemUniqueName ?? "";
    public string ItemName => ActivityDisplay.ItemName(source.ItemName, source.ItemUniqueName);
    public int ImageQuality => source.Quality ?? 1;
    public string Quality => UiText.Quality(source.Quality);
    // The table sorts by these; rows without a quantity or an EMV sort below every number.
    // A trashed item is listed with what it took off: its quantity and EMV count down.
    public bool IsTrashed => source.Kind == ActivityEventKind.Trashed;
    private int Sign => IsTrashed ? -1 : 1;
    public long? Quantity => source.Quantity > 0 ? Sign * source.Quantity : null;
    public long? Value => source.Quantity > 0 ? Sign * ActivityProjection.GetLootValue(source) : null;
    public string AmountText => source.Quantity > 0 ? UiFormat.Compact(Sign * source.Quantity) : source.Evidence == ActivityEvidence.Supplemental ? AppText.Get("activity.loot.pending") : UiText.Unknown;
    public string UnitValueText => source.EstimatedUnitValue is { } value ? UiFormat.Compact(value) : UiText.Unavailable;
    public string ValueText => source.Quantity <= 0 ? source.Evidence == ActivityEvidence.Supplemental ? AppText.Get("activity.loot.quantityPending") : AppText.Get("activity.loot.unknownQuantity") : ActivityProjection.GetLootValue(source) is { } value
        ? UiFormat.Compact(Sign * value) + (IsBlackMarketEmv ? $" ({AppText.Get("shared.lootValue.blackMarket")})" : "") : UiText.Unavailable;
    private bool IsValuedAsLoot => ActivityItemValuationService.ValuedAs(source) == ActivityEventKind.Loot;
    private bool IsBlackMarketEmv => IsValuedAsLoot && ActivityItemValuationService.IsBlackMarketEmv(source) == true;
    // Loot uses the EMV chosen in Settings › Trackers; rows priced before the kind was recorded cannot tell which.
    private string EmvName => !IsValuedAsLoot ? AppText.Get("activity.emv.emv") : ActivityItemValuationService.IsBlackMarketEmv(source) switch
    {
        true => AppText.Get("shared.lootValue.blackMarket"),
        false => AppText.Get("shared.lootValue.royal"),
        null => AppText.Get("activity.emv.either")
    };
    public string Source => source.Kind switch
    {
        ActivityEventKind.Gathered or ActivityEventKind.LegacyGatheringAggregate => AppText.Get("activity.stats.gathering"),
        ActivityEventKind.FishingReward => AppText.Get("activity.event.fishing"),
        ActivityEventKind.Trashed => AppText.Get("activity.event.trashed"),
        _ => ActivityDisplay.LootSource(source.LootSourceName, source.LootSourceKind)
    };
    public string Location => string.IsNullOrWhiteSpace(source.LocationName) ? UiText.Unavailable : AppText.Texts.Place(source.LocationName);
    public ActivityTip ItemTip => new(ItemName, Quality + "\n" + (source.EstimatedUnitValue is null
        ? AppText.Get("activity.emv.unavailable") : AppText.Get("activity.emv.each", ("emv", EmvName), ("value", UnitValueText)))
        + (source.EstimatedUnitValue is not null && source.Quality is null
            ? "\n" + (IsValuedAsLoot ? AppText.Get("activity.emv.average", ("emv", EmvName)) : AppText.Get("activity.emv.normalQuality")) : "")
        + (InferredPickup ? "\n" + AppText.Get("activity.loot.inferred")
            : source.Evidence != ActivityEvidence.Confirmed ? "\n" + AppText.Get("activity.emv.notIncluded") : ""), ItemUniqueName, ImageQuality);
    public string RecipientDetails => InferredPickup ? AppText.Get("activity.loot.inferred") : $"{Recipient} · {Relationship}" +
        (string.IsNullOrWhiteSpace(Guild) ? "" : "\n" + AppText.Get("activity.loot.guild", ("name", Guild))) +
        (string.IsNullOrWhiteSpace(Alliance) ? "" : "\n" + AppText.Get("activity.loot.alliance", ("name", Alliance)));
    public string ContextDetails => Location;
}

// History › Loot grouped by item: one item's pickups added up, as the loot totals count them.
public sealed class ActivityLootTotalRow(ActivityLootTotal source)
{
    public string ItemUniqueName => source.UniqueName ?? "";
    public string ItemName => ActivityDisplay.ItemName(source.Name, source.UniqueName);
    public int ImageQuality => source.Quality ?? 1;
    public string Quality => UiText.Quality(source.Quality);
    // What's left of what was picked up: a bin beside the amount marks trashed ones, and its hover says how many.
    public long Quantity => source.Quantity - source.TrashedQuantity;
    public string QuantityText => UiFormat.Compact(Quantity);
    public bool HasTrashed => source.TrashedQuantity > 0;
    public string? QuantityDetails => HasTrashed
        ? AppText.Get("activity.loot.pickedUpTrashed", ("amount", UiFormat.Compact(source.Quantity)), ("trashed", UiFormat.Compact(source.TrashedQuantity))) : null;
    // The table sorts by these; an item without any EMV sorts below every number.
    public long? Value => source.PricedPickups > 0 ? source.KnownValue : null;
    // Like a pickup's EMV, it says when the Black Market EMV priced it, and how many items had no EMV.
    public string ValueText
    {
        get
        {
            if (Value is not { } value) return UiText.Unavailable;
            var notes = new List<string>();
            if (source.BlackMarketPickups == source.PricedPickups) notes.Add(AppText.Get("shared.lootValue.blackMarket"));
            if (source.MissingPriceItems > 0) notes.Add(AppText.Get("activity.emv.withoutEmv", ("count", source.MissingPriceItems)));
            return UiFormat.Compact(value) + (notes.Count > 0 ? $" ({AppText.Texts.List(notes)})" : "");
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
        ActivityEventKind.MobKilled => AppText.Get("activity.event.mobKilled"),
        ActivityEventKind.Fame => ActivityDisplay.FameKind(ActivityClassification.GetFameCategory(source)),
        ActivityEventKind.PlayerKilled => AppText.Get("activity.event.playerKilled"),
        ActivityEventKind.CaptureGap => AppText.Get("activity.event.recordingPaused"),
        ActivityEventKind.OutcomeEvidence => AppText.Get("activity.event.other"),
        ActivityEventKind.Gathered => AppText.Get("activity.event.gathered"),
        ActivityEventKind.FishingReward => AppText.Get("activity.event.fishing"),
        ActivityEventKind.LegacyGatheringAggregate => AppText.Get("activity.event.importedTotal"),
        ActivityEventKind.Silver => AppText.Get("activity.event.silver"),
        ActivityEventKind.Loot => AppText.Get("activity.event.loot"),
        ActivityEventKind.Trashed => AppText.Get("activity.event.trashed"),
        ActivityEventKind.Knockdown => AppText.Get("activity.event.knockdown"),
        ActivityEventKind.Location => AppText.Get("activity.event.location"),
        ActivityEventKind.LegacyImportMarker => AppText.Get("activity.event.imported"),
        ActivityEventKind.PartyJoined => ActivityPartyDetails.Parse(source.DetailsJson) is { Roster: true } ? AppText.Get("activity.event.inParty") : AppText.Get("activity.event.joinedParty"),
        ActivityEventKind.PartyLeft => AppText.Get("activity.event.leftParty"),
        ActivityEventKind.Death => ActivityDatabaseFunctions.JsonLong(source.DetailsJson, "$.Lethal") == 0 ? AppText.Get("activity.event.deathNonLethal") : AppText.Get("activity.event.death"),
        ActivityEventKind.Damage => AppText.Get("activity.event.damage"),
        ActivityEventKind.Healing => AppText.Get("activity.event.healing"),
        _ => source.Kind.ToString()
    };
    public string Source => string.IsNullOrWhiteSpace(source.SourceName) && source.Kind is not (ActivityEventKind.Damage or ActivityEventKind.Healing or ActivityEventKind.PlayerKilled or ActivityEventKind.Death or ActivityEventKind.Knockdown or ActivityEventKind.Loot)
        ? "" : ActivityDisplay.ActorName(source.SourceName, source.SourceKind);
    public string Target => source.Kind is ActivityEventKind.Damage or ActivityEventKind.Healing or ActivityEventKind.MobKilled or ActivityEventKind.PlayerKilled or ActivityEventKind.Death or ActivityEventKind.Knockdown
        ? ActivityDisplay.ActorName(source.TargetName, source.TargetKind) : "";
    // A mob shows its portrait beside its name. Kills keep the mob's unique name; other events find it by name.
    public string SourceMob => Source.Length > 0 && source.SourceKind == ActivityActorKind.Mob && ActivityDisplay.IsKnownMob(source.SourceName) ? source.SourceName : "";
    public bool HasSourceMob => SourceMob.Length > 0;
    public ActivityTip? SourceTip => HasSourceMob ? new(Source, Mob: SourceMob) : null;
    public string TargetMob => Target.Length == 0 || !ActivityDisplay.IsKnownMob(source.TargetName) ? "" : source.Kind == ActivityEventKind.MobKilled
        ? string.IsNullOrWhiteSpace(source.MobUniqueName) ? source.TargetName : source.MobUniqueName
        : source.TargetKind == ActivityActorKind.Mob ? source.TargetName : "";
    public bool HasTargetMob => TargetMob.Length > 0;
    public ActivityTip? TargetTip => HasTargetMob ? new(Target, Mob: TargetMob) : null;
    // Loot, gathering and fishing rows show the item's icon beside their details.
    public string ItemUniqueName => source.Kind is ActivityEventKind.Loot or ActivityEventKind.Gathered or ActivityEventKind.FishingReward
        or ActivityEventKind.LegacyGatheringAggregate or ActivityEventKind.Trashed ? source.ItemUniqueName ?? "" : "";
    public bool HasItem => ItemUniqueName.Length > 0;
    public int ImageQuality => source.Quality is >= 1 and <= 5 ? source.Quality.Value : 1;
    public ActivityTip? ItemTip => HasItem ? new(ActivityDisplay.ItemName(source.ItemName, source.ItemUniqueName), UiText.Quality(source.Quality), ItemUniqueName, ImageQuality) : null;
    public string Location => AppText.Texts.Place(source.LocationName);
    public string Description => source.Kind switch
    {
        ActivityEventKind.Fame when source.Evidence == ActivityEvidence.Supplemental => AppText.Get("activity.event.amountUnknown"),
        ActivityEventKind.Fame => UiFormat.Compact(ActivityProjection.Contribution(source, ActivityScope.AllObserved).Fame),
        ActivityEventKind.Damage or ActivityEventKind.Healing => UiFormat.Compact(source.Amount),
        ActivityEventKind.Silver => source.HasKnownNetSilver ? AppText.Get("activity.event.silverAmount", ("amount", UiFormat.Whole(source.SilverRaw / 10000d))) : AppText.Get("activity.event.amountUnknown"),
        ActivityEventKind.Loot or ActivityEventKind.Gathered or ActivityEventKind.FishingReward or ActivityEventKind.LegacyGatheringAggregate or ActivityEventKind.Trashed => source.Quantity > 0 ? $"{UiFormat.Compact(source.Quantity)} × {ActivityDisplay.ItemName(source.ItemName, source.ItemUniqueName)}" : AppText.Get("activity.event.quantityUnknown", ("item", ActivityDisplay.ItemName(source.ItemName, source.ItemUniqueName))),
        ActivityEventKind.PartyJoined or ActivityEventKind.PartyLeft => ActivityPartyDetails.Parse(source.DetailsJson) is { PartySize: > 0 } party
            ? party.PartySize == 1 ? AppText.Get("activity.event.nowSolo") : AppText.Get("activity.event.partySize", ("count", party.PartySize)) : "",
        _ => ""
    };
}

internal static class ActivityDisplay
{
    /// <summary>Which EMV loot uses, as chosen in Settings › Trackers.</summary>
    public static string LootEmvBasis => ActivityItemValuationService.LootEmvChoice == ActivityLootEmv.Royal
        ? AppText.Get("activity.emv.royalFirst")
        : AppText.Get("activity.emv.blackMarketFirst");
    public static string Server(string value) => string.IsNullOrWhiteSpace(value) ? AppText.Get("activity.names.unknownServer")
        : AppText.Texts.Server(int.TryParse(value, out var id) ? AlbionServers.Get(id)?.Name ?? value : value);
    public static string EncounterKind(ActivityEncounterKind value) => value switch
    { ActivityEncounterKind.Pve => AppText.Get("activity.tags.pve"), ActivityEncounterKind.Pvp => AppText.Get("activity.tags.pvp"),
      ActivityEncounterKind.Mixed => AppText.Get("activity.tags.mixed"), ActivityEncounterKind.Healing => AppText.Get("activity.tags.healing"), _ => UiText.Unknown };
    public static string FameKind(ActivityFameCategory value) => value switch
    {
        ActivityFameCategory.Pve => AppText.Get("activity.event.combatFame"),
        ActivityFameCategory.Pvp => AppText.Get("activity.event.pvpFame"),
        ActivityFameCategory.Gathering => AppText.Get("activity.event.gatheringFame"),
        ActivityFameCategory.Fishing => AppText.Get("activity.event.fishingFame"),
        _ => AppText.Get("activity.event.fame")
    };
    public static string SessionTitle(ActivitySession value)
    {
        if (ActivityProjection.GetSummary(value, ActivityScope.Personal).IsLegacyAggregate) return string.IsNullOrWhiteSpace(value.Title) ? AppText.Get("activity.run.importedSummary") : value.Title;
        if (value.Kind == ActivitySessionKind.Roaming) return string.IsNullOrWhiteSpace(value.LocationName) ? AppText.Get("activity.run.activity") : AppText.Get("activity.run.activityIn", ("place", AppText.Texts.Place(value.LocationName)));
        var kind = SessionKind(value.Kind);
        return string.IsNullOrWhiteSpace(value.LocationName) || string.Equals(kind, AppText.Texts.Place(value.LocationName), StringComparison.OrdinalIgnoreCase)
            ? kind : $"{kind} · {AppText.Texts.Place(value.LocationName)}";
    }
    // Short run names for chips and play session titles: the zone for open world, the activity otherwise.
    public static string RunLabel(ActivitySession value)
    {
        if (ActivityProjection.GetSummary(value, ActivityScope.Personal).IsLegacyAggregate) return AppText.Get("activity.run.imported");
        if (value.Kind == ActivitySessionKind.Roaming) return string.IsNullOrWhiteSpace(value.LocationName) ? AppText.Get("activity.run.openWorld") : AppText.Texts.Place(value.LocationName);
        return value.Kind switch
        {
            ActivitySessionKind.Corrupted => AppText.Get("activity.run.corrupted"),
            _ => SessionKind(value.Kind)
        };
    }

    // "Wyre Forest · Mists ×2 · Dungeon", in the order first visited. Open-world stretches you only walked
    // through are left out while another run has something in it.
    public static string PlaySessionTitle(IReadOnlyList<ActivitySession> runs)
    {
        if (runs.Count == 0) return AppText.Get("activity.run.session");
        var named = runs.Where(x => x.Kind != ActivitySessionKind.Roaming || HasActivity(x)).ToArray();
        if (named.Length == 0) named = runs.ToArray();
        if (named.Length == 1) return SessionTitle(named[0]);
        var labels = named.OrderBy(x => x.StartedAtUtc).GroupBy(RunLabel, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Count() > 1 ? $"{g.Key} ×{g.Count()}" : g.Key).ToArray();
        return labels.Length <= 3 ? string.Join(" · ", labels) : $"{string.Join(" · ", labels.Take(3))} · " + AppText.Get("activity.run.more", ("count", labels.Length - 3));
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
        ActivitySessionKind.Roaming => AppText.Get("activity.run.openWorld"),
        ActivitySessionKind.Corrupted => AppText.Texts.Place("Corrupted dungeon"),
        ActivitySessionKind.MistsDungeon => AppText.Texts.Place("Mists dungeon"),
        ActivitySessionKind.AbyssalDepths => AppText.Texts.Place("Abyssal Depths"),
        ActivitySessionKind.DragonArea => AppText.Texts.Place("Ancient Lands"),
        ActivitySessionKind.StaticDungeon => AppText.Texts.Place("Static dungeon"),
        _ => AppText.Texts.Place(value.ToString())
    };
    public static string Tags(ActivityTags tags) => string.Join(" · ", new[]
    {
        tags.HasFlag(ActivityTags.Gathering) ? AppText.Get("activity.tags.gathering") : null,
        tags.HasFlag(ActivityTags.Pve) ? AppText.Get("activity.tags.pve") : null,
        tags.HasFlag(ActivityTags.Pvp) ? AppText.Get("activity.tags.pvp") : null
    }.Where(value => value is not null));
    /// <summary>The name to show for an item saved under its English name, in the language chosen for item names.</summary>
    public static string ItemName(string? value, string? uniqueName) => string.IsNullOrWhiteSpace(value) || value == "Unset" || value.StartsWith('@') || value.Contains('_')
        ? AppText.Get("activity.names.unknownItem") : GameNames.Current.Item(uniqueName, value);
    public static string ActorName(string? value, ActivityActorKind kind = ActivityActorKind.Unknown)
        => kind == ActivityActorKind.Mob ? MobName(value) : string.IsNullOrWhiteSpace(value) || value == "Unknown" || Guid.TryParse(value, out _) ? UiText.Unknown : value;
    public static string MobName(string? value) => IsKnownMob(value) ? GameNames.Current.Mob(value) : AppText.Get("activity.names.unknownMob");
    /// <summary>Whether a saved name is a mob's name, rather than an empty, internal or numbered one.</summary>
    public static bool IsKnownMob([NotNullWhen(true)] string? value) => !(string.IsNullOrWhiteSpace(value) || value == "Unknown"
        || value.StartsWith('@') || value.Contains('_')
        || value.StartsWith("Mob ", StringComparison.Ordinal) && (value[4..] == "?" || int.TryParse(value[4..], out _)));
    public static string LootSource(string? name, string? kind)
    {
        if (string.Equals(kind, "Player", StringComparison.OrdinalIgnoreCase)) return ActorName(name);
        if (string.Equals(kind, "Chest", StringComparison.OrdinalIgnoreCase)
            || name?.Contains("CHEST", StringComparison.OrdinalIgnoreCase) == true
            || name?.Contains("TREASURE", StringComparison.OrdinalIgnoreCase) == true) return AppText.Get("activity.names.chest");
        if (string.Equals(kind, "Mob", StringComparison.OrdinalIgnoreCase) || name?.StartsWith("@MOB", StringComparison.OrdinalIgnoreCase) == true)
            return string.IsNullOrWhiteSpace(name) || name.StartsWith('@') || name.Contains('_') ? AppText.Get("activity.names.mob") : GameNames.Current.Mob(name);
        if (string.IsNullOrWhiteSpace(name) || string.Equals(name, "Unknown", StringComparison.OrdinalIgnoreCase))
            return string.Equals(kind, "Player", StringComparison.OrdinalIgnoreCase) ? AppText.Get("activity.names.player") : UiText.Unknown;
        return name.StartsWith('@') || Guid.TryParse(name, out _) ? UiText.Unknown : name;
    }
    public static string NonLethal(long count) => count > 0 ? AppText.Get("activity.stats.nonLethalNote", ("count", count)) : "";
    public static string Relationship(ActorRelationship value) => value switch { ActorRelationship.Self => AppText.Get("activity.names.you"), ActorRelationship.Party => AppText.Get("activity.names.party"), ActorRelationship.Other => AppText.Get("activity.names.other"), _ => UiText.Unknown };
}

public sealed class ActivityResourceRow(ActivityResourceTotal source)
{
    public string ItemUniqueName => source.UniqueName ?? "";
    public string ItemName => ActivityDisplay.ItemName(source.Name, source.UniqueName);
    public int ImageQuality => source.Quality ?? 1;
    // What's left of what was gathered: a bin beside the amount marks trashed ones, and the hover says how many.
    public string QuantityText => UiFormat.Compact(source.Quantity - source.TrashedQuantity);
    public bool HasTrashed => source.TrashedQuantity > 0;
    public string ValueText => source.KnownValue == 0 && source.MissingPriceItems > 0 ? UiText.Unavailable : UiFormat.Compact(source.KnownValue);
    public bool HasMissingPrices => source.MissingPriceItems > 0;
    public string ValueLabel => AppText.Get("activity.gathered.totalEmv");
    public string MissingPricesText => source.MissingPriceItems > 0 ? AppText.Get("activity.emv.withoutEmv", ("count", source.MissingPriceItems)) : "";
    private string TrashedText
    {
        get
        {
            if (!HasTrashed) return "";
            var (amount, trashed) = (UiFormat.Compact(source.Quantity), UiFormat.Compact(source.TrashedQuantity));
            return "\n" + source.Source switch
            {
                ActivityResourceMethod.Fishing => AppText.Get("activity.gathered.caughtTrashed", ("amount", amount), ("trashed", trashed)),
                ActivityResourceMethod.Gathering => AppText.Get("activity.gathered.gatheredTrashed", ("amount", amount), ("trashed", trashed)),
                _ => AppText.Get("activity.loot.pickedUpTrashed", ("amount", amount), ("trashed", trashed))
            };
        }
    }
    public ActivityTip Tip => new(ItemName, $"{UiText.Quality(source.Quality)}\n" + AppText.Get("activity.gathered.items", ("amount", QuantityText), ("value", ValueText)) + TrashedText +
        (JournalValueText is { } journal ? $"\n{journal}" : "") +
        (HasMissingPrices ? $"\n{MissingPricesText}" : ""), ItemUniqueName, ImageQuality);

    // A filled journal is worth the full journal minus the empty one it replaced.
    private string? JournalValueText
    {
        get
        {
            if (source.FullJournalValue <= 0) return null;
            return AppText.Get("activity.gathered.journals", ("count", source.Quantity - source.MissingPriceItems),
                ("full", UiFormat.Compact(source.FullJournalValue)), ("empty", UiFormat.Compact(source.EmptyJournalValue)),
                ("total", UiFormat.Compact(source.KnownValue)));
        }
    }
}
