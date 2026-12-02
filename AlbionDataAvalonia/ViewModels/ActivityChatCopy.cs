using AlbionDataAvalonia.Activity.Models;
using AlbionDataAvalonia.Ui;
using AlbionDataAvalonia.Ui.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using Serilog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace AlbionDataAvalonia.ViewModels;

public enum ActivityChatMetric { Damage, Healing }

/// <summary>
/// Copies your party's damage or healing as one line for the game chat, like a DPS meter:
/// "Damage · Dungeon (12m 30s): 1. Liam 1.2M 33% 1,612 DPS · 2. …", ranked by each player's own DPS.
/// The button shows whether it worked.
/// </summary>
public sealed partial class ActivityChatCopy : ObservableObject
{
    public const int MaximumPlayers = 5;
    private const string ReadyLabel = "Copy for chat";
    private readonly IClipboardService? clipboard;
    private int version;

    [ObservableProperty] private string label = ReadyLabel;

    public ActivityChatCopy(IClipboardService? clipboard) => this.clipboard = clipboard;

    public bool IsAvailable => clipboard is not null;

    /// <summary>Builds the line with <paramref name="read"/> and copies it; null from it means there was nothing to copy.</summary>
    public async Task CopyAsync(Func<Task<string?>> read)
    {
        if (clipboard is null) return;
        var current = ++version;
        string result;
        try
        {
            result = await read() is { Length: > 0 } text ? await clipboard.SetTextAsync(text) ? "Copied" : "Couldn't copy" : "Nothing to copy";
        }
        catch (Exception error)
        {
            Log.Warning(error, "Could not build the chat text.");
            result = "Couldn't copy";
        }
        Label = result;
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (current == version) Label = ReadyLabel;
    }

    /// <summary>
    /// One line with the top players of you and your party by their rate (DPS or HPS), each over their own fight
    /// time, with their amount and share. Null when nobody in the party did any.
    /// </summary>
    public static string? Build(ActivityChatMetric metric, string title, double combatSeconds, IEnumerable<ActivityActorTotal> totals)
    {
        var players = totals.Where(x => x.Relationship is ActorRelationship.Self or ActorRelationship.Party)
            .GroupBy(x => x.ActorId)
            .Select(g => (Name: ActivityDisplay.ActorName(g.First().Name),
                Amount: g.Sum(x => metric == ActivityChatMetric.Damage ? x.DamageDealt : x.HealingDone),
                Seconds: g.Max(x => x.FightSeconds)))
            .Where(x => x.Amount > 0)
            .Select(x => (x.Name, x.Amount, Rate: x.Seconds > 0 ? x.Amount / x.Seconds : 0))
            .OrderByDescending(x => x.Rate).ThenByDescending(x => x.Amount)
            .ToArray();
        return Line(metric == ActivityChatMetric.Damage ? "Damage" : "Healing", metric == ActivityChatMetric.Damage ? "DPS" : "HPS",
            title, combatSeconds, players);
    }

    /// <summary>The line for players already ranked: "Damage · Title (time): 1. Name 7.6M 25% 2,711 DPS · 2. …".</summary>
    public static string? Line(string heading, string rateName, string title, double seconds,
        IReadOnlyList<(string Name, double Amount, double Rate)> players)
    {
        if (players.Count == 0) return null;
        var total = players.Sum(x => x.Amount);
        var head = $"{heading} · {(string.IsNullOrWhiteSpace(title) ? "Activity" : title.Trim())}" +
            (seconds > 0 ? $" ({UiFormat.Duration(seconds)})" : "");
        var ranked = players.Take(MaximumPlayers).Select((x, index) =>
            $"{index + 1}. {x.Name} {UiFormat.Compact(x.Amount)} {Math.Round(x.Amount / total * 100):0}%" +
            (x.Rate > 0 ? $" {UiFormat.Whole(x.Rate)} {rateName}" : ""));
        return $"{head}: {string.Join(" · ", ranked)}";
    }
}
