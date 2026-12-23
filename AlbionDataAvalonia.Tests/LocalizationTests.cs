using AFMDataClient.Core.Tests;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.ViewModels;
using System.Text.Json;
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

    [Fact]
    public void FirstStreamerViewGetsALabelUnlessThePlayerClearedIt()
    {
        var settings = new UserSettings();
        var streamer = new StreamerSettingsViewModel(settings, null);
        var first = streamer.View;

        streamer.LastHours = first.LastHours; // The box repeats its value when the page opens.
        Assert.Equal("", first.Label);

        streamer.AddViewCommand.Execute(null);
        Assert.Equal(["Session", "Today"], settings.StreamerViews.Select(view => view.Label));

        streamer.SelectedTab = streamer.Tabs[0];
        streamer.SelectedPeriod = streamer.PeriodOptions.Single(option => option.Value == StreamerPeriod.LastHours);
        Assert.Equal("Last 3 hours", first.Label);

        first.Label = "";
        var restarted = JsonSerializer.Deserialize<UserSettings>(JsonSerializer.Serialize(settings))!;
        StreamerSettingsViewModel.LabelFirstView(restarted);
        new StreamerSettingsViewModel(restarted, null).LastHours = 5;
        Assert.Equal("", restarted.StreamerViews[0].Label);
    }
}
