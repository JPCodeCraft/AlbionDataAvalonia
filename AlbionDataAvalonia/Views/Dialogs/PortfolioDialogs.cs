using AlbionDataAvalonia.Items;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Network.Models;
using AlbionDataAvalonia.Ui;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using System.Collections.Generic;
using System.Linq;

namespace AlbionDataAvalonia.Views.Dialogs;

public sealed record PortfolioUploadConfirmationResult(bool? PremiumOverride);

public sealed record PortfolioQualitySelectionGroup(PortfolioTradeQualityKey Key, string ItemName, string ServerName, int Count);

/// <summary>Confirms a Portfolio upload and lets the user correct the Premium status of the selected sales.</summary>
public sealed class PortfolioUploadDialog : AppDialog<PortfolioUploadConfirmationResult>
{
    public PortfolioUploadDialog(int selectedCount, IReadOnlyList<bool> sellPremiumStatuses) : base(AppText.Get("trades.portfolio.confirmTitle"), 500)
    {
        var sellCount = sellPremiumStatuses.Count;
        var distinct = sellPremiumStatuses.Distinct().ToList();
        bool? initial = distinct.Count == 1 ? distinct[0] : null;

        AddHeading(AppText.Get("trades.portfolio.confirmTitle"));
        AddMessage(AppText.Get("trades.portfolio.confirmText", ("count", selectedCount)));

        CheckBox? premium = null;
        if (sellCount > 0)
        {
            premium = Add(new CheckBox
            {
                Content = AppText.Get("trades.portfolio.premium", ("count", sellCount)),
                IsChecked = initial,
                IsThreeState = distinct.Count > 1
            });
            if (distinct.Count > 1)
            {
                AddNote(AppText.Get("trades.portfolio.premiumMixed"), "UiWarning");
            }
            else
            {
                AddNote(AppText.Get("trades.portfolio.premiumNote"));
            }
        }
        else
        {
            AddNote(AppText.Get("trades.portfolio.premiumPurchases"));
        }

        AddCancelButton();
        AddActionButton(AppText.Get("trades.portfolio.upload"), DialogButtonRole.Primary, () =>
        {
            var chosen = premium?.IsChecked;
            Finish(new PortfolioUploadConfirmationResult(chosen != initial ? chosen : null));
        }, isDefault: true);
    }
}

/// <summary>Sets the quality of the selected trades.</summary>
public sealed class TradeQualityDialog : AppDialog<int?>
{
    public TradeQualityDialog(int selectedCount) : base(AppText.Get("trades.quality.title"), 420)
    {
        AddHeading(AppText.Get("trades.quality.title"));
        AddMessage(AppText.Get("trades.quality.text", ("count", selectedCount)));
        var picker = Add(QualityPicker.Create(QualityPicker.OptionsWithUnknown, AppText.Get("trades.quality.name")));
        picker.HorizontalAlignment = HorizontalAlignment.Left;
        AddCancelButton();
        AddActionButton(AppText.Get("app.actions.save"), DialogButtonRole.Primary,
            () => Finish((picker.SelectedItem as Option<int>)?.Value ?? 0), isDefault: true);
    }
}

/// <summary>Picks a Portfolio quality for each group of trades whose quality is unknown.</summary>
public sealed class PortfolioQualityDialog : AppDialog<IReadOnlyDictionary<PortfolioTradeQualityKey, int>>
{
    public PortfolioQualityDialog(IReadOnlyList<PortfolioQualitySelectionGroup> groups) : base(AppText.Get("trades.portfolio.qualityTitle"), 620)
    {
        AddHeading(AppText.Get("trades.portfolio.qualityTitle"));
        AddMessage(AppText.Get("trades.portfolio.qualityText"));

        var pickers = new List<(PortfolioQualitySelectionGroup Group, ComboBox Picker)>();
        var rows = new StackPanel { Spacing = 8 };
        foreach (var group in groups)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,170") };
            row.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = group.ItemName, Classes = { "UiRowTitle" } },
                    new TextBlock { Text = AppText.Get("trades.portfolio.qualityGroup", ("server", group.ServerName), ("count", group.Count)), Classes = { "UiLabel" } }
                }
            });
            var picker = QualityPicker.Create(QualityPicker.Options, AppText.Get("trades.portfolio.qualityFor", ("item", group.ItemName)));
            picker.HorizontalAlignment = HorizontalAlignment.Right;
            picker.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(picker, 1);
            row.Children.Add(picker);
            rows.Children.Add(row);
            pickers.Add((group, picker));
        }
        Add(new ScrollViewer { Content = rows, MaxHeight = 420, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });

        AddCancelButton();
        AddActionButton(AppText.Get("app.actions.continue"), DialogButtonRole.Primary, () => Finish(pickers.ToDictionary(
            entry => entry.Group.Key,
            entry => (entry.Picker.SelectedItem as Option<int>)?.Value ?? 1)), isDefault: true);
    }
}

internal static class QualityPicker
{
    public static IReadOnlyList<Option<int>> Options { get; } = ItemQuality.Options.Select(quality => new Option<int>(quality.Index, UiText.Quality(quality.Index))).ToArray();
    public static IReadOnlyList<Option<int>> OptionsWithUnknown { get; } = [new(0, UiText.Quality(0)), .. Options];

    public static ComboBox Create(IEnumerable<Option<int>> options, string name)
    {
        var picker = new ComboBox { ItemsSource = options, SelectedIndex = 0, Width = 170 };
        Avalonia.Automation.AutomationProperties.SetName(picker, name);
        return picker;
    }
}
