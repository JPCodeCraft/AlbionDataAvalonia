using AlbionDataAvalonia.ReferenceData;
using Serilog;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace AlbionDataAvalonia.Activity;

/// <summary>A spell as the meter shows it: its name, and the spell whose icon stands for it.</summary>
public sealed record ActivitySpell(string UniqueName, string Name, string Icon);

/// <summary>
/// Names the spell numbers that hits and heals carry. The game numbers the spells of its spells.xml in file order:
/// one number for each passive, active and toggle spell, and one more right after an active spell that has a
/// channelling part. Names come from the English game texts; a spell without its own text (the hit of a spell,
/// such as MULTISHOT2_EFFECT) takes the name and icon of the spell it belongs to. The list loads once, when the
/// first fight starts, so a player who never fights never downloads it.
/// </summary>
public sealed class ActivitySpellCatalog
{
    public const string AutoAttackName = "Auto attack";
    private const string SpellsUrl = "https://cdn.albionfreemarket.com/ao-bin-dumps/spells.xml";
    private const string LocalizationUrl = "https://cdn.albionfreemarket.com/AlbionLocalization/processed_localization/en-US.json";
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);
    private readonly object sync = new();
    private ActivitySpell[] spells = [];
    private Task? loading;
    private DateTime failedAtUtc;

    public bool IsLoaded => Volatile.Read(ref spells).Length > 0;

    /// <summary>Raised once, on a background thread, when the names are ready.</summary>
    public event EventHandler? Loaded;

    /// <summary>Starts loading the list if it has not loaded yet; a failed load is tried again after five minutes.</summary>
    public void EnsureLoading()
    {
        if (IsLoaded) return;
        lock (sync)
        {
            if (loading is { IsCompleted: false } || DateTime.UtcNow - failedAtUtc < RetryAfter) return;
            loading = Task.Run(LoadAsync);
        }
    }

    private async Task LoadAsync()
    {
        try
        {
            var texts = ReferenceDataLoader.Shared.LoadAsync(LocalizationUrl, ParseTexts);
            var xml = await ReferenceDataLoader.Shared.LoadAsync(SpellsUrl, x => x).ConfigureAwait(false);
            Use(Parse(xml, await texts.ConfigureAwait(false)));
            Log.Debug("Loaded {Count} spell numbers for the damage meter.", spells.Length);
        }
        catch (Exception error)
        {
            lock (sync) failedAtUtc = DateTime.UtcNow;
            Log.Warning(error, "Could not load the spell list for the damage meter.");
        }
    }

    internal void Use(ActivitySpell[] loaded)
    {
        if (loaded.Length == 0) throw new InvalidDataException("The spell list is empty.");
        Volatile.Write(ref spells, loaded);
        Loaded?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The spell with this number; null for an auto attack (no number), an unknown number or before the list loads.</summary>
    public ActivitySpell? Find(int? index)
    {
        var loaded = Volatile.Read(ref spells);
        return index is > 0 && index < loaded.Length ? loaded[index.Value] : null;
    }

    /// <summary>The name to show for a spell number: hits without a spell are auto attacks.</summary>
    public string Name(int? index) => index is not > 0 ? AutoAttackName
        : Find(index)?.Name ?? $"Spell {index.Value.ToString(CultureInfo.InvariantCulture)}";

    private static Dictionary<string, string> ParseTexts(string json)
    {
        var texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(json);
        foreach (var text in document.RootElement.EnumerateObject())
            if (text.Value.ValueKind == JsonValueKind.String && text.Name.StartsWith("spells_", StringComparison.OrdinalIgnoreCase)
                && text.Value.GetString() is { Length: > 0 } value)
                texts[text.Name] = value;
        return texts.Count > 0 ? texts : throw new InvalidDataException("The game texts have no spell names.");
    }

    /// <summary>Numbers the spells of a spells.xml and names them from the game texts (keys such as spells_multishot2).</summary>
    public static ActivitySpell[] Parse(string xml, IReadOnlyDictionary<string, string> texts)
    {
        var listed = new List<(string UniqueName, string? NameKey)>(10000);
        using (var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
        { IgnoreComments = true, IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Ignore }))
        {
            var channelling = false;
            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element) continue;
                if (reader.Depth == 1)
                {
                    channelling = false;
                    if (reader.LocalName is not ("passivespell" or "activespell" or "togglespell")) continue;
                    // An active spell with a channelling part takes two numbers.
                    channelling = reader.LocalName == "activespell";
                    listed.Add((reader.GetAttribute("uniquename") ?? "", reader.GetAttribute("namelocatag")));
                }
                else if (reader.Depth == 2 && channelling && reader.LocalName == "channelingspell")
                {
                    channelling = false;
                    listed.Add(listed[^1]);
                }
            }
        }

        var named = new Dictionary<string, ActivitySpell>(StringComparer.OrdinalIgnoreCase);
        foreach (var (uniqueName, nameKey) in listed)
            if (uniqueName.Length > 0 && !named.ContainsKey(uniqueName) && OwnName(uniqueName, nameKey, texts) is { } name)
                named[uniqueName] = new ActivitySpell(uniqueName, name, uniqueName);
        var result = new ActivitySpell[listed.Count];
        var resolved = new Dictionary<string, ActivitySpell>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < listed.Count; index++)
        {
            var uniqueName = listed[index].UniqueName;
            if (!resolved.TryGetValue(uniqueName, out var spell))
                resolved[uniqueName] = spell = named.GetValueOrDefault(uniqueName) ?? Parent(uniqueName, named)
                    ?? new ActivitySpell(uniqueName, Readable(uniqueName), uniqueName);
            result[index] = spell;
        }
        return result;
    }

    private static string? OwnName(string uniqueName, string? nameKey, IReadOnlyDictionary<string, string> texts)
    {
        if (nameKey is { Length: > 1 } && texts.TryGetValue(nameKey.TrimStart('@'), out var tagged)) return tagged;
        return texts.TryGetValue("SPELLS_" + uniqueName, out var own) ? own : null;
    }

    // MULTISHOT2_EFFECT is the hit of MULTISHOT2: the longest named spell its name starts with, part by part.
    private static ActivitySpell? Parent(string uniqueName, Dictionary<string, ActivitySpell> named)
    {
        for (var cut = uniqueName.LastIndexOf('_'); cut > 0; cut = uniqueName.LastIndexOf('_', cut - 1))
            if (named.TryGetValue(uniqueName[..cut], out var parent)) return new ActivitySpell(uniqueName, parent.Name, parent.Icon);
        return null;
    }

    // A spell without a game text (mostly mob spells) shows its file name in words: "Keeper boss slam".
    private static string Readable(string uniqueName)
    {
        var words = uniqueName.Replace('_', ' ').Trim().ToLowerInvariant();
        return words.Length == 0 ? "Unknown spell" : char.ToUpperInvariant(words[0]) + words[1..];
    }
}
