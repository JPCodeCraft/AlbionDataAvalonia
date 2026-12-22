using AFMDataClient.Core.Localization;
using System;

namespace AlbionDataAvalonia.Localization;

/// <summary>
/// The app's texts in the language the player chose, or the computer's. Texts are for display: saved data, exports,
/// logs and uploads stay in English. A screen reads its texts once, so another language shows after a restart.
/// </summary>
public static class AppText
{
    // English until the app says otherwise, so tests and tools don't depend on the computer's language.
    private static TextCatalog catalog = In(AppLanguages.English.Code);

    /// <summary>The language on screen.</summary>
    public static AppLanguage Language => catalog.Language;

    /// <summary>Loads the chosen language; an empty choice follows the computer. Runs before the first screen is built.</summary>
    public static void Use(string choice) => catalog = In(choice);

    /// <summary>The texts of a language other than the one on screen.</summary>
    public static TextCatalog In(string choice) => TextCatalog.Load(choice, typeof(AppText).Assembly);

    /// <summary>The text of a key. See <see cref="TextCatalog.Get"/> for what to pass as numbers and what as text.</summary>
    public static string Get(string key, params ReadOnlySpan<(string Name, object? Value)> arguments) => catalog.Get(key, arguments);
}
