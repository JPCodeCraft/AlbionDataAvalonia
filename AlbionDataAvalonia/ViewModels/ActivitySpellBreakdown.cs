using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Ui;
using System.Collections.Generic;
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
    public string HitsText => UiFormat.Count(Hits, "hit");
    public string AverageText => Hits > 0 ? UiFormat.Compact(Amount / Hits) : UiText.None;
    public string BiggestText => UiFormat.Compact(Biggest);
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
        var (what, rate, hit, best) = metric switch
        {
            ActivityMeterMetric.Healing => ("healing", "HPS", "Biggest heal", "Best"),
            ActivityMeterMetric.DamageTaken => ("damage taken", "taken/s", "Biggest hit taken", "Worst"),
            _ => ("damage", "DPS", "Biggest hit", "Best")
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
            rows.Add(new ActivitySpellRow(UiFormat.Count(rest.Length, "other spell"), null, rest.Sum(x => x.Amount),
                rest.Sum(x => x.Hits), rest.Max(x => x.Biggest), total, top));
        }

        var stats = new List<ActivityBreakdownStat>();
        if (side.Biggest > 0)
        {
            var other = string.IsNullOrWhiteSpace(side.BiggestOther) || side.BiggestOther == "Unknown" ? ""
                : metric == ActivityMeterMetric.DamageTaken ? $" from {side.BiggestOther}" : $" on {side.BiggestOther}";
            stats.Add(new(hit, UiFormat.Compact(side.Biggest), SpellName(side.BiggestSpell, catalog) + other, "The largest single hit"));
            stats.Add(new($"{best} 5 s", $"{UiFormat.Whole(side.Peak5)} {rate}", null, $"The most {what} in any 5 seconds, per second"));
            stats.Add(new($"{best} 10 s", $"{UiFormat.Whole(side.Peak10)} {rate}", null, $"The most {what} in any 10 seconds, per second"));
        }
        if (metric == ActivityMeterMetric.Healing && total > 0)
            stats.Add(new("Overheal", UiFormat.Compact(side.Overheal), UiFormat.Percent(side.Overheal / total) + " of healing",
                "Healing that landed on a target with no room for it. Counted from this version on; older sessions show 0."));
        return new ActivitySpellBreakdown(actorId, $"{player} · {what} by spell", metric, stats, rows,
            $"No {what} recorded for {player} here.");
    }

    private static string SpellName(int spell, ActivitySpellCatalog? catalog) => spell == ActivitySpellTotal.OtherSpells ? "Other spells"
        : catalog?.Name(spell) ?? (spell > 0 ? $"Spell {spell}" : ActivitySpellCatalog.AutoAttackName);
}
