using AlbionDataAvalonia.Activity.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AlbionDataAvalonia.Activity;

// What the live meter counts from: the fight in progress (or the last one), or everything since Reset meter.
public enum ActivityMeterSpan { Fight, SinceReset }

/// <summary>A player's main-hand weapon: its item id for the icon and its name for the tooltip.</summary>
public sealed record ActivityMeterWeapon(string UniqueName, string Name);

public sealed record ActivityMeterPlayer(string ActorId, string Name, ActorRelationship Relationship,
    double Damage, double Healing, double DamageTaken, double FightSeconds, double Overheal = 0);

// PartySeconds is the party's fight time: the same rule as a player's, over everyone's hits.
public sealed record ActivityMeterSnapshot(double PartySeconds,
    IReadOnlyList<ActivityMeterPlayer> Players, IReadOnlyList<ActivityCombatTarget> Targets)
{
    public static readonly ActivityMeterSnapshot Empty = new(0, [], []);
}

/// <summary>
/// The live damage meter: damage, healing, damage taken and fight time of you and your party, for the fight in
/// progress and since the last reset. It counts hits as they are recorded, so the meter can update every second
/// without reading the database. Resetting starts a new count; it deletes nothing. Hits on and from each mob are
/// also counted on their own, for the meter's target choice, and each player's weapon is kept from their gear.
/// Each player's numbers are also kept by spell, with their biggest hit, their best 5 and 10 seconds and their
/// overhealing, for the breakdown a player opens.
/// The numbers follow the same rules as History › Players (<see cref="ActivityFightClock"/>, no self-damage).
/// </summary>
public sealed class ActivityDamageMeter
{
    private const int MaximumTargets = 20;
    private const int MaximumWeapons = 4096;
    private readonly object sync = new();
    private readonly Dictionary<string, ActivityMeterWeapon> weapons = new();
    private Tally fight = new();
    // A fight that has only healing so far; it becomes the fight on show with its first hit.
    private Tally? next;
    private Tally sinceReset = new();
    private long version;
    private long weaponVersion;
    private bool paused;
    private int segment;

    /// <summary>Changes whenever a count changes, so readers can skip unchanged snapshots.</summary>
    public long Version { get { lock (sync) return version; } }

    /// <summary>Changes whenever the weapon of you or a party member changes.</summary>
    public long WeaponVersion { get { lock (sync) return weaponVersion; } }

    /// <summary>When Reset meter was last pressed; null until then, when the count runs since the client started.</summary>
    public DateTime? ResetAtUtc { get { lock (sync) return sinceReset.ResetAtUtc; } }

    public event EventHandler? WasReset;
    public event EventHandler? PauseChanged;
    public bool IsPaused { get { lock (sync) return paused; } }

    public void TogglePause()
    {
        lock (sync)
        {
            paused = !paused;
            // Even a short pause breaks every fight clock and peak window at the next hit.
            if (!paused) segment++;
        }
        PauseChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Counts one hit or heal. <paramref name="spell"/> is the spell number it names as its cause (none for an auto
    /// attack) and <paramref name="overheal"/> the part of a heal that the target's health had no room for.
    /// Returns the meter segment to save on the same hit. A negative value skips it only in the meter.
    /// </summary>
    internal int Observe(ActivityEvent value, int? spell = null, double overheal = 0)
    {
        lock (sync)
        {
            if (paused) return -1;
            if (value.IsRetracted || value.EncounterId is null || value.Amount <= 0 ||
                value.Kind is not (ActivityEventKind.Damage or ActivityEventKind.Healing)) return segment;
            var cause = spell is > 0 ? spell.Value : 0;
            if (fight.EncounterId == value.EncounterId) fight.Add(value, cause, overheal, segment);
            else
            {
                // Healing alone opens a fight too (topping up after a boss); it must not clear the last fight's numbers.
                if (next?.EncounterId != value.EncounterId) next = new Tally { EncounterId = value.EncounterId };
                next.Add(value, cause, overheal, segment);
                if (next.HasHits || !fight.HasHits)
                {
                    fight = next;
                    next = null;
                }
            }
            sinceReset.Add(value, cause, overheal, segment);
            version++;
            return segment;
        }
    }

    public void Reset(DateTime nowUtc)
    {
        lock (sync)
        {
            sinceReset = new Tally { ResetAtUtc = nowUtc };
            version++;
        }
        WasReset?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The weapon (main hand) a player last wore; none clears it. Everyone seen is kept, so a player who joins the
    /// party later already has theirs; <paramref name="shown"/> is true for you and party members, whose rows show it.
    /// </summary>
    internal void SetWeapon(string actorId, ActivityMeterWeapon? weapon, bool shown = true)
    {
        lock (sync)
        {
            if (weapon is null)
            {
                if (weapons.Remove(actorId) && shown) weaponVersion++;
                return;
            }
            if (weapons.TryGetValue(actorId, out var current) && current == weapon) return;
            // When full, only the players on the meter keep their weapon; the others send theirs again when next seen.
            if (weapons.Count >= MaximumWeapons && !weapons.ContainsKey(actorId))
                foreach (var id in weapons.Keys.Where(id => !sinceReset.Players.ContainsKey(id) && !fight.Players.ContainsKey(id)).ToArray())
                    weapons.Remove(id);
            weapons[actorId] = weapon;
            if (shown) weaponVersion++;
        }
    }

    public ActivityMeterWeapon? Weapon(string actorId)
    {
        lock (sync) return weapons.GetValueOrDefault(actorId);
    }

    /// <summary>The players and targets of one span; with a target, only hits on and from mobs of that name.</summary>
    public ActivityMeterSnapshot Snapshot(ActivityMeterSpan span, string? target = null)
    {
        lock (sync)
        {
            var tally = span == ActivityMeterSpan.Fight ? fight : sinceReset;
            var on = string.IsNullOrWhiteSpace(target) ? null : tally.Targets.GetValueOrDefault(target);
            var players = string.IsNullOrWhiteSpace(target) ? tally.Players : on?.Players ?? new Dictionary<string, PlayerTally>();
            var partySeconds = string.IsNullOrWhiteSpace(target) ? tally.Clock.Seconds : on?.Clock.Seconds ?? 0;
            return new ActivityMeterSnapshot(partySeconds,
                players.Select(x => new ActivityMeterPlayer(x.Key, x.Value.Name, x.Value.Relationship,
                    x.Value.Dealt.Amount, x.Value.Healed.Amount, x.Value.Taken.Amount, x.Value.Clock.Seconds, x.Value.Healed.Overheal)).ToArray(),
                tally.Targets.OrderByDescending(x => x.Value.Damage).Take(MaximumTargets)
                    .Select(x => new ActivityCombatTarget(x.Key, x.Value.Damage)).ToArray());
        }
    }

    /// <summary>One player's numbers by spell in a span; with a target, only the hits on and from mobs of that name.</summary>
    public ActivityPlayerDetail? Detail(ActivityMeterSpan span, string actorId, string? target = null)
    {
        lock (sync)
        {
            var tally = span == ActivityMeterSpan.Fight ? fight : sinceReset;
            var players = string.IsNullOrWhiteSpace(target) ? tally.Players : tally.Targets.GetValueOrDefault(target)?.Players;
            return players is not null && players.TryGetValue(actorId, out var player)
                ? new ActivityPlayerDetail(player.Dealt.Detail(), player.Healed.Detail(), player.Taken.Detail()) : null;
        }
    }

    private static bool IsMember(string? actorId, ActivityActorKind kind, ActorRelationship relationship) =>
        actorId is not null && kind == ActivityActorKind.Player && relationship is ActorRelationship.Self or ActorRelationship.Party;

    private sealed class Tally
    {
        public Guid? EncounterId { get; init; }
        public DateTime? ResetAtUtc { get; init; }
        // False while the fight has only healing or self-damage: nobody has hit or been hit yet.
        public bool HasHits { get; private set; }
        public Dictionary<string, PlayerTally> Players { get; } = new();
        public Dictionary<string, TargetTally> Targets { get; } = new(StringComparer.Ordinal);
        public ActivityFightClock Clock { get; } = new();

        public void Add(ActivityEvent value, int spell, double overheal, int segment)
        {
            var second = ActivityFightClock.SecondOf(value.CapturedAtUtc);
            var damage = value.Kind == ActivityEventKind.Damage;
            // Damage a player does to themselves (health-cost spells) is not damage dealt, as in History.
            var selfDamage = damage && value.SourceActorId == value.TargetActorId;
            if (damage && !selfDamage) HasHits = true;
            if (IsMember(value.SourceActorId, value.SourceKind, value.SourceRelationship))
            {
                var source = Player(Players, value.SourceActorId!, value.SourceName, value.SourceRelationship);
                if (!damage)
                {
                    source.Healed.Add(second, segment, value.Amount, spell, value.TargetName, value.TargetKind);
                    source.Healed.Overheal += Math.Min(overheal, value.Amount);
                }
                else if (!selfDamage) source.Dealt.Add(second, segment, value.Amount, spell, value.TargetName, value.TargetKind);
                source.Clock.Add(second, segment);
                Clock.Add(second, segment);
                if (damage && !selfDamage && value.TargetKind == ActivityActorKind.Mob && value.TargetName.Length > 0)
                {
                    var target = Target(value.TargetName);
                    target.Damage += value.Amount;
                    var onTarget = Player(target.Players, value.SourceActorId!, value.SourceName, value.SourceRelationship);
                    onTarget.Dealt.Add(second, segment, value.Amount, spell, value.TargetName, value.TargetKind);
                    onTarget.Clock.Add(second, segment);
                    target.Clock.Add(second, segment);
                }
            }
            if (damage && IsMember(value.TargetActorId, value.TargetKind, value.TargetRelationship))
            {
                var hit = Player(Players, value.TargetActorId!, value.TargetName, value.TargetRelationship);
                hit.Taken.Add(second, segment, value.Amount, spell, value.SourceName, value.SourceKind);
                hit.Clock.Add(second, segment);
                Clock.Add(second, segment);
                if (value.SourceKind == ActivityActorKind.Mob && value.SourceName.Length > 0)
                {
                    var target = Target(value.SourceName);
                    var fromTarget = Player(target.Players, value.TargetActorId!, value.TargetName, value.TargetRelationship);
                    fromTarget.Taken.Add(second, segment, value.Amount, spell, value.SourceName, value.SourceKind);
                    fromTarget.Clock.Add(second, segment);
                    target.Clock.Add(second, segment);
                }
            }
        }

        private TargetTally Target(string name)
        {
            if (!Targets.TryGetValue(name, out var target)) Targets[name] = target = new TargetTally();
            return target;
        }

        private static PlayerTally Player(Dictionary<string, PlayerTally> players, string actorId, string name, ActorRelationship relationship)
        {
            if (!players.TryGetValue(actorId, out var player)) players[actorId] = player = new PlayerTally { Name = name, Relationship = relationship };
            // A name learned later replaces "Unknown"; you stay you.
            if (!string.IsNullOrWhiteSpace(name) && name != "Unknown") player.Name = name;
            if (relationship == ActorRelationship.Self) player.Relationship = relationship;
            return player;
        }
    }

    private sealed class TargetTally
    {
        public double Damage;
        public Dictionary<string, PlayerTally> Players { get; } = new();
        public ActivityFightClock Clock { get; } = new();
    }

    private sealed class PlayerTally
    {
        public string Name = "";
        public ActorRelationship Relationship;
        public Side Dealt { get; } = new();
        public Side Healed { get; } = new();
        public Side Taken { get; } = new();
        public ActivityFightClock Clock { get; } = new();
    }

    // One kind of number for a player (damage dealt, healing done or damage taken): its total, and what the breakdown shows.
    private sealed class Side
    {
        // More spells than anyone casts; past this the rest is counted together.
        private const int MaximumSpells = 512;
        private readonly Dictionary<int, SpellTally> spells = new();
        private readonly ActivityPeakWindow peak = new();
        private double biggest;
        private int biggestSpell;
        private string biggestOther = "";
        private bool biggestOtherIsMob;
        public double Amount;
        public double Overheal;

        public void Add(long second, int segment, double amount, int spell, string other, ActivityActorKind otherKind)
        {
            Amount += amount;
            peak.Add(second, amount, segment);
            if (amount > biggest) (biggest, biggestSpell, biggestOther, biggestOtherIsMob) = (amount, spell, other, otherKind == ActivityActorKind.Mob);
            if (!spells.TryGetValue(spell, out var tally))
            {
                if (spells.Count >= MaximumSpells) spell = ActivitySpellTotal.OtherSpells;
                if (!spells.TryGetValue(spell, out tally)) spells[spell] = tally = new SpellTally();
            }
            tally.Amount += amount;
            tally.Hits++;
            if (amount > tally.Biggest) tally.Biggest = amount;
        }

        public ActivityCombatDetail Detail() => new(
            spells.Select(x => new ActivitySpellTotal(x.Key, x.Value.Amount, x.Value.Hits, x.Value.Biggest)).ToArray(),
            biggest, biggestSpell, biggestOther, peak.Peak5, peak.Peak10, Overheal, biggestOtherIsMob);
    }

    private sealed class SpellTally
    {
        public double Amount;
        public long Hits;
        public double Biggest;
    }
}
