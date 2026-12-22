using AlbionDataAvalonia.Legendary;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Ui;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace AlbionDataAvalonia.ViewModels;

public sealed record LegendarySaleInput(string PriceSilver, string InGameName);

/// <summary>
/// Lists an awakened item for sale, updates its price or relists it, then reports where the listing appeared:
/// on the AFM website, on Discord, or why Discord was skipped.
/// </summary>
public sealed partial class LegendarySaleViewModel : ViewModelBase
{
    private static string DiscordSetupHelp => AppText.Get("awakened.sale.discordSetupHelp");

    private readonly Func<LegendarySaleInput, Task<LegendarySaleOperationResult>> submitAsync;
    private readonly SaleAction action;
    private readonly string submitText;
    private string? discordMessageUrl;

    public LegendarySaleViewModel(
        LegendaryItemRowViewModel item,
        string defaultInGameName,
        Func<LegendarySaleInput, Task<LegendarySaleOperationResult>> submitAsync)
    {
        Item = item;
        this.submitAsync = submitAsync;
        action = !item.HasListing ? SaleAction.List : item.IsActiveListing ? SaleAction.UpdatePrice : SaleAction.Relist;
        submitText = item.SaleActionText;
        inGameName = defaultInGameName;
        priceText = item.Listing?.LatestPriceSilver ?? "";
        title = Pick(AppText.Get("awakened.sale.title.list"), AppText.Get("awakened.sale.title.update"), AppText.Get("awakened.sale.title.relist"));
        subtitle = item.ServerName + UiText.Separator + Pick(AppText.Get("awakened.sale.preview.list"), AppText.Get("awakened.sale.preview.update"), AppText.Get("awakened.sale.preview.relist"));
        websiteStatus = Pick(AppText.Get("awakened.sale.website.list"), AppText.Get("awakened.sale.website.update"), AppText.Get("awakened.sale.website.relist"));
    }

    public LegendaryItemRowViewModel Item { get; }
    public event Action? CloseRequested;

    [ObservableProperty] private string title;
    [ObservableProperty] private string subtitle;
    [ObservableProperty] private string deliveryTitle = AppText.Get("awakened.sale.where");
    [ObservableProperty] private string websiteStatus;
    [ObservableProperty] private string discordStatus = AppText.Get("awakened.sale.discordAuto");
    [ObservableProperty] private string discordHelp = AppText.Get("awakened.sale.discordAutoHelp");
    [ObservableProperty] private bool showDiscordSetup = true;
    [ObservableProperty] private bool showAccountLink = true;
    [ObservableProperty] private bool showDiscordInvite = true;
    [ObservableProperty] private bool showOpenDiscordPost;
    [ObservableProperty] private string priceText;
    [ObservableProperty] private string inGameName;
    [ObservableProperty] private string validationText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditInputs), nameof(SubmitText))]
    private bool isPosting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditInputs), nameof(ShowSubmit), nameof(CancelText))]
    private bool isPosted;

    public bool CanEditInputs => !IsPosting && !IsPosted;
    public bool ShowSubmit => !IsPosted;
    public string SubmitText => IsPosting ? Pick(AppText.Get("awakened.sale.running.list"), AppText.Get("awakened.sale.running.update"), AppText.Get("awakened.sale.running.relist")) : submitText;
    public string CancelText => IsPosted ? AppText.Get("app.actions.close") : AppText.Get("shared.actions.cancel");

    [RelayCommand]
    private async Task Submit()
    {
        if (IsPosting || IsPosted) return;

        if (NormalizePrice(PriceText) is not { } price)
        {
            ValidationText = AppText.Get("awakened.sale.badPrice");
            return;
        }

        var name = (InGameName ?? "").Trim();
        if (name.Length is < 1 or > 100 || name.Any(char.IsControl))
        {
            ValidationText = AppText.Get("awakened.sale.badName");
            return;
        }

        ValidationText = "";
        IsPosting = true;
        try
        {
            var result = await submitAsync(new LegendarySaleInput(price, name));
            if (result.Success) ShowPosted(result);
            else ShowFailed(result.Message);
        }
        catch (Exception error)
        {
            Log.Warning(error, "Could not post the awakened item listing.");
            ShowFailed(AppText.Get("awakened.sale.failed"));
        }
        finally
        {
            IsPosting = false;
        }
    }

    [RelayCommand]
    private void Cancel()
    {
        if (!IsPosting) CloseRequested?.Invoke();
    }

    [RelayCommand] private void OpenCalculator() => SystemLauncher.TryOpenOptionalUrl(Item.CalculatorUrl);
    [RelayCommand] private void OpenAccount() => SystemLauncher.TryOpenOptionalUrl(SystemLauncher.AfmAccountUrl);
    [RelayCommand] private void OpenDiscordInvite() => SystemLauncher.TryOpenOptionalUrl(SystemLauncher.AfmDiscordUrl);
    [RelayCommand] private void OpenDiscordPost() => SystemLauncher.TryOpenOptionalUrl(discordMessageUrl);

    private void ShowPosted(LegendarySaleOperationResult result)
    {
        IsPosted = true;
        Title = Pick(AppText.Get("awakened.sale.doneTitle.list"), AppText.Get("awakened.sale.doneTitle.update"), AppText.Get("awakened.sale.doneTitle.relist"));
        Subtitle = Item.ServerName + UiText.Separator + Pick(AppText.Get("awakened.sale.doneNow.list"), AppText.Get("awakened.sale.doneNow.update"), AppText.Get("awakened.sale.doneNow.relist"));
        DeliveryTitle = Pick(AppText.Get("awakened.sale.doneDelivery.list"), AppText.Get("awakened.sale.doneDelivery.update"), AppText.Get("awakened.sale.doneDelivery.relist"));
        WebsiteStatus = Pick(AppText.Get("awakened.sale.doneWebsite.list"), AppText.Get("awakened.sale.doneWebsite.update"), AppText.Get("awakened.sale.doneWebsite.relist"));
        ShowDiscordSetup = false;
        ShowOpenDiscordPost = false;
        discordMessageUrl = result.MessageUrl;
        ValidationText = "";

        switch (result.DiscordStatus)
        {
            case "posted":
                DiscordStatus = AppText.Get("awakened.sale.discord.posted");
                DiscordHelp = AppText.Get("awakened.sale.discord.postedHelp");
                ShowOpenDiscordPost = !string.IsNullOrWhiteSpace(discordMessageUrl);
                break;
            case "not_linked":
                ShowWebsiteOnly(AppText.Get("awakened.sale.discord.notLinked"));
                break;
            case "not_member":
                ShowWebsiteOnly(AppText.Get("awakened.sale.discord.notMember"));
                break;
            case "rate_limited":
                DiscordStatus = AppText.Get("awakened.sale.discord.rateLimited");
                DiscordHelp = result.RetryAfterSeconds is { } retryAfter
                    ? AppText.Get("awakened.result.discordRetry", ("time", $"{TimeSpan.FromSeconds(retryAfter):g}"))
                    : AppText.Get("awakened.sale.discord.rateLimitedHelp");
                break;
            case "failed":
                DiscordStatus = AppText.Get("awakened.sale.discord.failed");
                DiscordHelp = AppText.Get("awakened.sale.discord.failedHelp");
                break;
            case "pending":
                DiscordStatus = AppText.Get("awakened.sale.discord.pending");
                DiscordHelp = AppText.Get("awakened.sale.discord.pendingHelp");
                break;
            default:
                ShowWebsiteOnly(AppText.Get("awakened.sale.discord.unknown"));
                break;
        }
    }

    private void ShowWebsiteOnly(string status)
    {
        DiscordStatus = status;
        DiscordHelp = DiscordSetupHelp;
        ShowDiscordSetup = true;
        ShowAccountLink = true;
        ShowDiscordInvite = true;
    }

    private void ShowFailed(string message)
    {
        var updating = action == SaleAction.UpdatePrice;
        DeliveryTitle = updating ? AppText.Get("awakened.sale.notUpdated") : AppText.Get("awakened.sale.notPosted");
        WebsiteStatus = updating ? AppText.Get("awakened.sale.websiteUnchanged") : AppText.Get("awakened.sale.websiteNotPosted");
        DiscordStatus = AppText.Get("awakened.sale.discord.notPosted");
        DiscordHelp = updating
            ? AppText.Get("awakened.sale.unchangedHelp")
            : AppText.Get("awakened.sale.notPostedHelp");
        ShowDiscordSetup = false;
        ValidationText = message;
    }

    private string Pick(string list, string updatePrice, string relist) => action switch
    {
        SaleAction.UpdatePrice => updatePrice,
        SaleAction.Relist => relist,
        _ => list
    };

    private static string? NormalizePrice(string? value)
    {
        var normalized = (value ?? "").Trim();
        if (normalized.Length is < 1 or > 18 || normalized.Any(character => character is < '0' or > '9')) return null;
        normalized = normalized.TrimStart('0');
        return normalized.Length == 0 ? null : normalized;
    }

    private enum SaleAction { List, UpdatePrice, Relist }
}
