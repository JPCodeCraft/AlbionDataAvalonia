using AlbionDataAvalonia.Activity.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AlbionDataAvalonia.Activity;

// What the live meter counts from: the fight in progress (or the last one), or everything since Reset meter.
public enum ActivityMeterSpan { Fight, SinceReset }

public sealed record ActivityMeterPlayer(string ActorId, string Name, ActorRelationship Relationship,
    double Damage, double Healing, double DamageTaken, double FightSeconds);

// PartySeconds is the party's fight time: the same rule as a player's, over everyone's hits.
public sealed record ActivityMeterSnapshot(DateTime? StartedAtUtc, DateTime? LastCombatAtUtc, double PartySeconds,
    IReadOnlyList<ActivityMeterPlayer> Players, IReadOnlyList<ActivityCombatTarget> Targets)
{
    public static readonly ActivityMeterSnapshot Empty = new(null, null, 0, [], []);
}

/// <summary>
/// The live damage meter: damage, healing, damage taken and fight time of you and your party, for the fight in
/// progress and since the last reset. It counts hits as they are recorded, so the meter can update every second
/// without reading the database. Resetting starts a new count; it deletes nothing. Hits on and from each mob are
/// also counted on their own, for the meter's target choice, and each player's weapon is kept from their gear.
/// The numbers follow the same rules as History › Players (<see cref="ActivityFightClock"/>, no self-damage).
/// </summary>
public sealed class ActivityDamageMeter
{
    private const int MaximumTargets = 20;
    private const int MaximumWeapons = 4096;
    private readonly object sync = new();
    private readonly Dictionary<string, string> weapons = new();
    private Tally fight = new();
    private Tally sinceReset = new();
    private long version;

    /// <summary>Changes whenever a count or a weapon changes, so readers can skip unchanged snapshots.</summary>
    public long Version { get { lock (sync) return version; } }

    /// <summary>When Reset meter was last pressed; null until then, when the count runs since the client started.</summary>
    public DateTime? ResetAtUtc { get { lock (sync) return sinceReset.ResetAtUtc; } }

    public event EventHandler? WasReset;

    internal void Observe(ActivityEvent value)
    {
        if (value.IsRetracted || value.EncounterId is null || value.Amount <= 0 ||
            value.Kind is not (ActivityEventKind.Damage or ActivityEventKind.Healing)) return;
        lock (sync)
        {
            if (fight.EncounterId != value.EncounterId) fight = new Tally { EncounterId = value.EncounterId };
            fight.Add(value);
            sinceReset.Add(value);
            version++;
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

    /// <summary>The weapon (main hand) a player last wore; none clears it.</summary>
    internal void SetWeapon(string actorId, string? uniqueName)
    {
        lock (sync)
        {
            if (string.IsNullOrWhiteSpace(uniqueName))
            {
                if (weapons.Remove(actorId)) version++;
                return;
            }
            if (weapons.TryGetValue(actorId, out var current) && current == uniqueName) return;
            if (weapons.Count >= MaximumWeapons && !weapons.ContainsKey(actorId)) weapons.Clear();
            weapons[actorId] = uniqueName;
            version++;
        }
    }

    public string? Weapon(string actorId)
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
            return new ActivityMeterSnapshot(tally.StartedAtUtc, tally.LastCombatAtUtc, partySeconds,
                players.Select(x => new ActivityMeterPlayer(x.Key, x.Value.Name, x.Value.Relationship,
                    x.Value.Damage, x.Value.Healing, x.Value.Taken, x.Value.Clock.Seconds)).ToArray(),
                tally.Targets.OrderByDescending(x => x.Value.Damage).Take(MaximumTargets)
                    .Select(x => new ActivityCombatTarget(x.Key, x.Value.Damage)).ToArray());
        }
    }

    private static bool IsMember(string? actorId, ActivityActorKind kind, ActorRelationship relationship) =>
        actorId is not null && kind == ActivityActorKind.Player && relationship is ActorRelationship.Self or ActorRelationship.Party;

    private sealed class Tally
    {
        public Guid? EncounterId { get; init; }
        public DateTime? ResetAtUtc { get; init; }
        public DateTime? StartedAtUtc { get; private set; }
        public DateTime? LastCombatAtUtc { get; private set; }
        public Dictionary<string, PlayerTally> Players { get; } = new();
        public Dictionary<string, TargetTally> Targets { get; } = new(StringComparer.Ordinal);
        public ActivityFightClock Clock { get; } = new();

        public void Add(ActivityEvent value)
        {
            var at = value.CapturedAtUtc;
            if (StartedAtUtc is null || at < StartedAtUtc) StartedAtUtc = at;
            if (LastCombatAtUtc is null || at > LastCombatAtUtc) LastCombatAtUtc = at;
            var second = ActivityFightClock.SecondOf(at);
            var damage = value.Kind == ActivityEventKind.Damage;
            // Damage a player does to themselves (health-cost spells) is not damage dealt, as in History.
            var selfDamage = damage && value.SourceActorId == value.TargetActorId;
            if (IsMember(value.SourceActorId, value.SourceKind, value.SourceRelationship))
            {
                var source = Player(Players, value.SourceActorId!, value.SourceName, value.SourceRelationship);
                if (!damage) source.Healing += value.Amount;
                else if (!selfDamage) source.Damage += value.Amount;
                source.Clock.Add(second);
                Clock.Add(second);
                if (damage && !selfDamage && value.TargetKind == ActivityActorKind.Mob && value.TargetName.Length > 0)
                {
                    var target = Target(value.TargetName);
                    target.Damage += value.Amount;
                    var onTarget = Player(target.Players, value.SourceActorId!, value.SourceName, value.SourceRelationship);
                    onTarget.Damage += value.Amount;
                    onTarget.Clock.Add(second);
                    target.Clock.Add(second);
                }
            }
            if (damage && IsMember(value.TargetActorId, value.TargetKind, value.TargetRelationship))
            {
                var hit = Player(Players, value.TargetActorId!, value.TargetName, value.TargetRelationship);
                hit.Taken += value.Amount;
                hit.Clock.Add(second);
                Clock.Add(second);
                if (value.SourceKind == ActivityActorKind.Mob && value.SourceName.Length > 0)
                {
                    var target = Target(value.SourceName);
                    var fromTarget = Player(target.Players, value.TargetActorId!, value.TargetName, value.TargetRelationship);
                    fromTarget.Taken += value.Amount;
                    fromTarget.Clock.Add(second);
                    target.Clock.Add(second);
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
        public double Damage;
        public double Healing;
        public double Taken;
        public ActivityFightClock Clock { get; } = new();
    }
}
