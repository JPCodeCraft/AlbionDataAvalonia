using AFMDataClient.Core.Localization;
using System;

namespace AlbionDataAvalonia.Localization;

/// <summary>
/// The app's texts in the language the player chose, or the computer's. Texts are for display: saved data, exports,
/// logs and uploads stay in English. A screen reads its texts once, so another language shows after a restart.
/// </summary>
public static class AppText
{
    /// <summary>The English texts, for Copy diagnostics and logs.</summary>
    public static TextCatalog English { get; } = In(AppLanguages.English.Code);

    // English until the app says otherwise, so tests and tools don't depend on the computer's language.
    private static TextCatalog catalog = English;

    /// <summary>All texts, for the words both apps share: <c>AppText.Texts.Server(name)</c>.</summary>
    public static TextCatalog Texts => catalog;

    /// <summary>The language on screen.</summary>
    public static AppLanguage Language => catalog.Language;

    /// <summary>Loads the chosen language; an empty choice follows the computer. Runs before the first screen is built.</summary>
    public static void Use(string choice) => catalog = In(choice);

    /// <summary>The texts of a language other than the one on screen.</summary>
    public static TextCatalog In(string choice) => TextCatalog.Load(choice, typeof(AppText).Assembly);

    /// <summary>The text of a key. See <see cref="TextCatalog.Get"/> for what to pass as numbers and what as text.</summary>
    public static string Get(string key, params ReadOnlySpan<(string Name, object? Value)> arguments) => catalog.Get(key, arguments);

    /// <summary>A text that also keeps its English, for what Copy diagnostics repeats from the screen.</summary>
    public static Phrase Phrase(string key, params ReadOnlySpan<(string Name, object? Value)> arguments) =>
        new(catalog.Get(key, arguments), English.Get(key, arguments));
}

/// <summary>What the screen shows, and the same in English for diagnostics.</summary>
public readonly record struct Phrase(string Text, string English)
{
    /// <summary>A name or a symbol, which reads the same in every language.</summary>
    public static implicit operator Phrase(string text) => new(text, text);
}
