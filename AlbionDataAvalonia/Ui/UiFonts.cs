using AlbionDataAvalonia.Localization;
using Avalonia;
using Avalonia.Media;

namespace AlbionDataAvalonia.Ui;

/// <summary>The window font: the UiFontFamily resource for views, and <see cref="Family"/> for code that draws text.</summary>
public static class UiFonts
{
    private const string Names = "avares://AlbionDataAvalonia/Assets/Fonts#Sofia Sans, fonts:Inter#Inter";

    public static FontFamily Family { get; private set; } = new(Names);

    /// <summary>
    /// Sets the resource, once the app's language is known. Chinese, Japanese and Korean share characters that each
    /// language draws its own way. Left alone, the system picks the font by its own language, which can differ from the
    /// app's, so these languages name the fonts Windows, macOS and Linux have for them.
    /// </summary>
    public static void Load(Application app)
    {
        var systemFonts = AppText.Language.Code switch
        {
            "zh-cn" => ", Microsoft YaHei UI, PingFang SC, Noto Sans CJK SC",
            "zh-tw" => ", Microsoft JhengHei UI, PingFang TC, Noto Sans CJK TC",
            "ja" => ", Yu Gothic UI, Hiragino Sans, Noto Sans CJK JP",
            "ko" => ", Malgun Gothic, Apple SD Gothic Neo, Noto Sans CJK KR",
            _ => ""
        };
        Family = new FontFamily(Names + systemFonts);
        app.Resources["UiFontFamily"] = Family;
    }
}
