using AFMDataClient.Core.Tests;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.ViewModels;
using Xunit;

namespace AlbionDataAvalonia.Tests;

public sealed class LocalizationTests
{
    private static readonly string App = TextProblems.SourceFolder("../AlbionDataAvalonia");

    [Fact]
    public void TranslationsMatchEnglish() => Assert.Empty(TextProblems.InTranslations(App));

    [Fact]
    public void EveryTextTheAppAsksForExists() => Assert.Empty(TextProblems.InSources(App));

    [Fact]
    public void StreamerLabelsThePlayerDidNotWriteFollowTheLanguage()
    {
        var settings = new UserSettings
        {
            StreamerViews =
            [
                new() { Id = 1, Period = StreamerPeriod.LastHours, LastHours = 3, Label = "Last 3 hours" },
                new() { Id = 2, Period = StreamerPeriod.Today, Label = "Road to T8" }
            ]
        };

        AppText.Use("pt-br");
        try
        {
            StreamerSettingsViewModel.TranslateDefaultLabels(settings);
            Assert.Equal(["Últimas 3 horas", "Road to T8"], settings.StreamerViews.Select(view => view.Label));
        }
        finally
        {
            AppText.Use("en");
        }

        StreamerSettingsViewModel.TranslateDefaultLabels(settings);
        Assert.Equal(["Last 3 hours", "Road to T8"], settings.StreamerViews.Select(view => view.Label));
    }
}
