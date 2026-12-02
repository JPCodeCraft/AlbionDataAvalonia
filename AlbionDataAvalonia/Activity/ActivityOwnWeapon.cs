using System;
using System.Collections.Generic;
using System.Linq;

namespace AlbionDataAvalonia.Activity;

/// <summary>
/// Finds your own weapon from the spells you cast. The game tells the client the gear of other players as they come
/// into view, but your own only when you change it. It does describe every item you carry, with the spells chosen
/// on it, so the first hit or heal of one of those spells names the weapon. Gear you change is still read directly.
/// </summary>
public sealed class ActivityOwnWeapon
{
    private const int MaximumItems = 256;
    // Your own items are described as you enter a map; items seen later are mostly other people's, in chests.
    private static readonly TimeSpan EntryWindow = TimeSpan.FromSeconds(15);
    private readonly List<Item> items = new();
    private readonly HashSet<int> unmatched = new();
    private DateTime enteredAtUtc;

    /// <summary>An item the game described, with the spell numbers chosen on it.</summary>
    public void Note(int itemIndex, IReadOnlyList<int> spells, DateTime atUtc)
    {
        var chosen = spells.Where(x => x > 0).ToArray();
        if (itemIndex <= 0 || chosen.Length == 0) return;
        items.RemoveAll(x => x.ItemIndex == itemIndex && x.Spells.SequenceEqual(chosen));
        if (items.Count >= MaximumItems) items.RemoveAt(0);
        items.Add(new Item(itemIndex, chosen, atUtc));
        unmatched.Clear();
    }

    public void EnteredMap(DateTime atUtc) => enteredAtUtc = atUtc;

    /// <summary>
    /// The weapon (item number) that has this spell, or null. <paramref name="spellName"/> gives a spell number's file
    /// name once the spell list has loaded, so the hit of a spell (MULTISHOT2_EFFECT) finds the spell on the weapon
    /// (MULTISHOT2); <paramref name="isWeapon"/> keeps armour, capes and potions out.
    /// </summary>
    public int? Find(int spell, Func<int, string?> spellName, Func<int, bool> isWeapon)
    {
        if (spell <= 0 || unmatched.Contains(spell)) return null;
        var name = spellName(spell);
        var matches = items.Where(x => isWeapon(x.ItemIndex) && x.Spells.Any(slot => slot == spell || IsPartOf(name, spellName(slot)))).ToArray();
        if (matches.Length == 0)
        {
            // Asked again when another item is described, or the spell names load.
            if (name is not null && unmatched.Count < 4096) unmatched.Add(spell);
            return null;
        }
        var own = matches.Where(x => (x.SeenAtUtc - enteredAtUtc).Duration() <= EntryWindow).ToArray();
        return (own.Length > 0 ? own : matches).MaxBy(x => x.SeenAtUtc)!.ItemIndex;
    }

    private static bool IsPartOf(string? hit, string? slot) => !string.IsNullOrEmpty(hit) && !string.IsNullOrEmpty(slot)
        && hit.Length > slot.Length && hit[slot.Length] == '_' && hit.StartsWith(slot, StringComparison.OrdinalIgnoreCase);

    private sealed record Item(int ItemIndex, int[] Spells, DateTime SeenAtUtc);
}
