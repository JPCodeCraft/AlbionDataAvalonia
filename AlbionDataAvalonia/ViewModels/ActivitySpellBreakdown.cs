using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Ui;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AlbionDataAvalonia.ViewModels;

/// <summary>A headline number of a player's breakdown, such as their biggest hit.</summary>
public sealed record ActivityBreakdownStat(string Label, string Value, string? Detail, string Tip);

/// <summary>One spell of a player's breakdown; spells with the same name (a spell and its hits) are one row.</summary>
public sealed class ActivitySpellRow(string name, string? icon, double amount, long hits, double biggest, double total, double top)
{
    public string Name { get; } = name;
    public string? Icon { get; } = icon;
    public double Amount { get; } = amount;
    public long Hits { get; } = hits;
    public double Biggest { get; } = biggest;
    public double Share { get; } = total > 0 ? amount / total : 0;
    // The bar compares each spell with the player's strongest one.
    public double ShareBar { get; } = top > 0 ? amount / top : 0;
    public string AmountText => UiFormat.Compact(Amount);
    public string ShareText => UiFormat.Percent(Share);
    // "12 hits · avg 1.2k · max 3.4k"
    public string DetailText => string.Join(UiText.Separator,
        AppText.Get("activity.counts.hits", ("count", Hits)),
        AppText.Get("meter.spells.average", ("amount", Hits > 0 ? UiFormat.Compact(Amount / Hits) : UiText.None)),
        AppText.Get("meter.spells.max", ("amount", UiFormat.Compact(Biggest))));
}

/// <summary>
/// What opens under a player on the damage meter and in History › Players: their damage, healing or damage taken by
/// spell, with the biggest hit, the best 5 and 10 seconds and, for healing, how much overhealed.
/// </summary>
public sealed class ActivitySpellBreakdown
{
    public const int MaximumRows = 12;

    private ActivitySpellBreakdown(string actorId, string title, ActivityMeterMetric metric,
        IReadOnlyList<ActivityBreakdownStat> stats, IReadOnlyList<ActivitySpellRow> spells, string emptyText)
    {
        ActorId = actorId;
        Title = title;
        Metric = metric;
        Stats = stats;
        Spells = spells;
        EmptyText = emptyText;
    }

    public string ActorId { get; }
    public string Title { get; }
    public ActivityMeterMetric Metric { get; }
    public bool IsHealing => Metric == ActivityMeterMetric.Healing;
    public bool IsTaken => Metric == ActivityMeterMetric.DamageTaken;
    public IReadOnlyList<ActivityBreakdownStat> Stats { get; }
    public IReadOnlyList<ActivitySpellRow> Spells { get; }
    public bool HasSpells => Spells.Count > 0;
    public string EmptyText { get; }

    public static ActivitySpellBreakdown From(string actorId, string player, ActivityMeterMetric metric,
        ActivityPlayerDetail? detail, ActivitySpellCatalog? catalog)
    {
        var side = (metric switch
        {
            ActivityMeterMetric.Healing => detail?.Healing,
            ActivityMeterMetric.DamageTaken => detail?.Taken,
            _ => detail?.Damage
        }) ?? ActivityCombatDetail.Empty;
        var words = metric switch
        {
            ActivityMeterMetric.Healing => (Rate: AppText.Get("meter.hps"),
                Title: AppText.Get("meter.spells.healing.title", ("player", player)), Empty: AppText.Get("meter.spells.healing.empty", ("player", player)),
                Hit: AppText.Get("meter.spells.healing.hit"), Best5: AppText.Get("meter.spells.healing.best5"), Best10: AppText.Get("meter.spells.healing.best10"),
                Best5Tip: AppText.Get("meter.spells.healing.best5Tip"), Best10Tip: AppText.Get("meter.spells.healing.best10Tip")),
            ActivityMeterMetric.DamageTaken => (Rate: AppText.Get("meter.takenRate"),
                Title: AppText.Get("meter.spells.damageTaken.title", ("player", player)), Empty: AppText.Get("meter.spells.damageTaken.empty", ("player", player)),
                Hit: AppText.Get("meter.spells.damageTaken.hit"), Best5: AppText.Get("meter.spells.damageTaken.best5"), Best10: AppText.Get("meter.spells.damageTaken.best10"),
                Best5Tip: AppText.Get("meter.spells.damageTaken.best5Tip"), Best10Tip: AppText.Get("meter.spells.damageTaken.best10Tip")),
            _ => (Rate: AppText.Get("meter.dps"),
                Title: AppText.Get("meter.spells.damage.title", ("player", player)), Empty: AppText.Get("meter.spells.damage.empty", ("player", player)),
                Hit: AppText.Get("meter.spells.damage.hit"), Best5: AppText.Get("meter.spells.damage.best5"), Best10: AppText.Get("meter.spells.damage.best10"),
                Best5Tip: AppText.Get("meter.spells.damage.best5Tip"), Best10Tip: AppText.Get("meter.spells.damage.best10Tip"))
        };
        var total = side.Spells.Sum(x => x.Amount);
        // A spell and the hits it causes carry different numbers but one name.
        var grouped = side.Spells.GroupBy(x => SpellName(x.Spell, catalog))
            .Select(g => (Name: g.Key, Icon: catalog?.Find(g.MaxBy(x => x.Amount)!.Spell)?.Icon,
                Amount: g.Sum(x => x.Amount), Hits: g.Sum(x => x.Hits), Biggest: g.Max(x => x.Biggest)))
            .OrderByDescending(x => x.Amount).ToArray();
        var top = grouped.Length == 0 ? 0 : grouped[0].Amount;
        var rows = grouped.Take(MaximumRows).Select(x => new ActivitySpellRow(x.Name, x.Icon, x.Amount, x.Hits, x.Biggest, total, top)).ToList();
        if (grouped.Length > MaximumRows)
        {
            var rest = grouped.Skip(MaximumRows).ToArray();
            rows.Add(new ActivitySpellRow(AppText.Get("meter.spells.others", ("count", rest.Length)), null, rest.Sum(x => x.Amount),
                rest.Sum(x => x.Hits), rest.Max(x => x.Biggest), total, top));
        }

        var stats = new List<ActivityBreakdownStat>();
        if (side.Biggest > 0)
        {
            var spell = SpellName(side.BiggestSpell, catalog);
            var other = side.BiggestOtherIsMob ? GameNames.Current.Mob(side.BiggestOther) : side.BiggestOther;
            var detailText = string.IsNullOrWhiteSpace(side.BiggestOther) || side.BiggestOther == "Unknown" ? spell
                : metric == ActivityMeterMetric.DamageTaken ? AppText.Get("meter.spells.from", ("spell", spell), ("source", other))
                : AppText.Get("meter.spells.on", ("spell", spell), ("target", other));
            stats.Add(new(words.Hit, UiFormat.Compact(side.Biggest), detailText, AppText.Get("meter.spells.hitTip")));
            stats.Add(new(words.Best5, $"{UiFormat.Whole(side.Peak5)} {words.Rate}", null, words.Best5Tip));
            stats.Add(new(words.Best10, $"{UiFormat.Whole(side.Peak10)} {words.Rate}", null, words.Best10Tip));
        }
        if (metric == ActivityMeterMetric.Healing && total > 0)
            stats.Add(new(AppText.Get("meter.overheal"), UiFormat.Compact(side.Overheal), AppText.Get("meter.spells.ofHealing", ("percent", UiFormat.Percent(side.Overheal / total))),
                AppText.Get("meter.spells.overhealTip")));
        return new ActivitySpellBreakdown(actorId, words.Title, metric, stats, rows, words.Empty);
    }

    private static string SpellName(int spell, ActivitySpellCatalog? catalog) => spell == ActivitySpellTotal.OtherSpells ? AppText.Get("meter.spells.other")
        : catalog?.Name(spell) ?? (spell > 0 ? AppText.Get("meter.spells.unknown", ("number", spell.ToString(CultureInfo.InvariantCulture))) : AppText.Get("meter.spells.autoAttack"));
}
