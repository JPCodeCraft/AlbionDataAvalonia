namespace AlbionDataAvalonia.Localization;

/// <summary>A text by its key in XAML: <c>Text="{l:T settings.general.tab}"</c>.</summary>
public sealed class TExtension(string key)
{
    public string ProvideValue() => AppText.Get(key);
}
