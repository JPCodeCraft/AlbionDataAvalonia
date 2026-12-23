using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Auth.Services;
using AlbionDataAvalonia.Items;
using AlbionDataAvalonia.Legendary;
using AlbionDataAvalonia.Legendary.Models;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Network.Models;
using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.State;
using AlbionDataAvalonia.Ui;
using AlbionDataAvalonia.Ui.Services;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AlbionDataAvalonia.ViewModels;

public enum LegendarySaleFilter { All, Active, Sold, Canceled, NotListed }

public partial class LegendaryViewModel : ViewModelBase
{
    private readonly LegendaryItemTrackerService tracker;
    private readonly LegendaryDefinitionsService definitions;
    private readonly LegendarySaleService saleService;
    private readonly AuthService authService;
    private readonly PlayerState playerState;
    private readonly SettingsManager settingsManager;
    private readonly IDialogService dialogs;
    private List<LegendaryItemRowViewModel> unfilteredItems = new();
    private IReadOnlyDictionary<(int ServerId, Guid SoulId), LegendarySaleListing> saleListings =
        new Dictionary<(int ServerId, Guid SoulId), LegendarySaleListing>();
    private bool loaded;
    private UiDebouncer? itemsChanged;
    private readonly SemaphoreSlim itemLoadGate = new(1, 1);
    private readonly LatestLoad itemLoads = new();
    private readonly LatestLoad saleListingLoads = new();
    private Task? definitionsLoadTask;
    private string? currentUserId;
    private (int ServerId, string PlayerName)? lastKnownPlayer;
    private (int ServerId, string PlayerName)? filterPlayer;

    public ObservableCollection<LegendaryItemRowViewModel> Items { get; } = new();
    public IReadOnlyList<Option<int?>> Servers => UiOptions.Servers;
    public IReadOnlyList<Option<LegendarySaleFilter>> SaleStatuses { get; } =
    [
        new(LegendarySaleFilter.All, UiText.All),
        new(LegendarySaleFilter.Active, AppText.Get("awakened.status.active")),
        new(LegendarySaleFilter.Sold, AppText.Get("awakened.status.sold")),
        new(LegendarySaleFilter.Canceled, AppText.Get("awakened.status.canceled")),
        new(LegendarySaleFilter.NotListed, AppText.Get("awakened.status.notListed"))
    ];

    [ObservableProperty]
    private string filterText = string.Empty;

    [ObservableProperty]
    private Option<int?> selectedServer = UiOptions.Servers[0];

    [ObservableProperty]
    private bool onlyAttunedToMe;

    [ObservableProperty]
    private Option<LegendarySaleFilter>? selectedSaleStatus = new(LegendarySaleFilter.All, UiText.All);

    [ObservableProperty]
    private LegendaryItemRowViewModel? selectedItem;

    [ObservableProperty]
    private string saleStatus = AppText.Get("awakened.ready.select");

    [ObservableProperty]
    private bool isPosting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLoadError))]
    [NotifyPropertyChangedFor(nameof(EmptyStateText))]
    private string loadError = string.Empty;

    public bool HasLoadError => !string.IsNullOrEmpty(LoadError);
    public bool HasItems => Items.Count > 0;
    public string EmptyStateText => HasLoadError
        ? AppText.Get("awakened.empty.failed")
        : unfilteredItems.Count == 0 ? AppText.Get("awakened.empty.none") : AppText.Get("awakened.empty.noMatch");

    public bool CanListSelectedItem =>
        SelectedItem?.CanPost == true
        && IsSignedIn
        && !IsPosting;

    public bool CanCancelSelectedListing =>
        SelectedItem?.IsActiveListing == true
        && IsSignedIn
        && !IsPosting;

    public bool HasSelectedItem => SelectedItem is not null;

    public bool CanFilterAttunedToMe => filterPlayer.HasValue;
    public string AttunedToMeHint => filterPlayer is { } player
        ? AppText.Get("awakened.attunedToMeHint", ("name", player.PlayerName), ("server", UiOptions.ServerName(player.ServerId)))
        : AppText.Get("awakened.attunedToMeUnknown");

    public bool IsSignedIn => !string.IsNullOrWhiteSpace(authService?.FirebaseUserId);

    public LegendaryViewModel()
    {
        tracker = null!;
        definitions = null!;
        saleService = null!;
        authService = null!;
        playerState = null!;
        settingsManager = null!;
        dialogs = null!;
    }

    public LegendaryViewModel(
        LegendaryItemTrackerService tracker,
        LegendaryDefinitionsService definitions,
        LegendarySaleService saleService,
        AuthService authService,
        PlayerState playerState,
        SettingsManager settingsManager,
        IDialogService dialogs)
    {
        this.tracker = tracker;
        this.definitions = definitions;
        this.saleService = saleService;
        this.authService = authService;
        this.playerState = playerState;
        this.settingsManager = settingsManager;
        this.dialogs = dialogs;
        currentUserId = authService.FirebaseUserId;
        UpdateFilterPlayer();
        tracker.ItemsChanged += HandleItemsChanged;
        authService.FirebaseUserChanged += user => Dispatcher.UIThread.Post(async () => await HandleAuthChangedAsync(user?.LocalId));
        playerState.OnPlayerStateChanged += (_, _) =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (UpdateFilterPlayer() && OnlyAttunedToMe)
                {
                    ApplyFilter();
                }
            });
        };
    }

    public void EnsureLoaded()
    {
        if (loaded)
        {
            return;
        }
        loaded = true;
        _ = RefreshAsync();
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        try
        {
            await LoadItemsAsync();
            // Saved items are usable immediately; online data only enriches the list.
            await Task.WhenAll(
                definitionsLoadTask ??= LoadDefinitionsAsync(),
                LoadSaleListingsAsync());
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to refresh awakened items");
            LoadError = AppText.Get("awakened.refreshFailed");
        }
    }

    public async Task<int> DeleteSelectedItemsAsync(
        IEnumerable<LegendaryItemRowViewModel> selected,
        CancellationToken cancellationToken = default)
    {
        var selectedItems = selected.ToList();
        if (selectedItems.Count == 0)
        {
            return 0;
        }

        var deletedCount = await tracker.DeleteItemsAsync(
            selectedItems.Select(item => item.Source.Id),
            cancellationToken);
        await LoadItemsAsync();
        SaleStatus = AppText.Get("awakened.delete.done", ("count", deletedCount));
        return deletedCount;
    }

    public string DefaultInGameName => IsDefinedPlayerName(playerState?.PlayerName)
        ? playerState!.PlayerName
        : SelectedItem?.Source.SeenByPlayerName ?? string.Empty;

    public async Task<LegendarySaleOperationResult> CreateSellOrderAsync(string priceSilver, string inGameName)
    {
        var selectedItem = SelectedItem;
        if (selectedItem is null)
        {
            return LegendarySaleOperationResult.Failed(AppText.Get("awakened.result.selectFirst"));
        }
        if (!IsSignedIn)
        {
            return LegendarySaleOperationResult.Failed(AppText.Get("awakened.result.signInToList"));
        }
        if (!selectedItem.CanPost)
        {
            return LegendarySaleOperationResult.Failed(AppText.Get("awakened.ready.missing"));
        }

        IsPosting = true;
        SaleStatus = AppText.Get("awakened.result.listing");
        try
        {
            var result = await saleService.CreateSellOrderAsync(selectedItem.Source, priceSilver, inGameName);
            SaleStatus = result.RetryAfterSeconds is { } retry
                ? AppText.Texts.Sentences(result.Message, AppText.Get("awakened.result.discordRetry", ("time", $"{TimeSpan.FromSeconds(retry):g}")))
                : result.Message;
            if (result.Listing is not null)
            {
                StoreListing(result.Listing);
                await LoadItemsAsync();
            }
            return result;
        }
        finally
        {
            IsPosting = false;
        }
    }

    public async Task<LegendarySaleOperationResult> SetSelectedSoldAsync(bool sold)
    {
        var selected = SelectedItem;
        if (selected?.Source.SoulId is not { } soulId || !selected.HasListing)
        {
            return LegendarySaleOperationResult.Failed(AppText.Get("awakened.result.noListing"));
        }

        IsPosting = true;
        SaleStatus = sold ? AppText.Get("awakened.result.markingSold") : AppText.Get("awakened.result.markingAvailable");
        try
        {
            var result = await saleService.SetSoldAsync(selected.Source.AlbionServerId, soulId, sold);
            SaleStatus = result.Message;
            if (result.Listing is not null)
            {
                StoreListing(result.Listing);
                await LoadItemsAsync();
            }
            return result;
        }
        finally
        {
            IsPosting = false;
        }
    }

    public async Task<LegendarySaleOperationResult> CancelSelectedListingAsync()
    {
        var selected = SelectedItem;
        if (selected?.Source.SoulId is not { } soulId || !selected.IsActiveListing)
        {
            return LegendarySaleOperationResult.Failed(AppText.Get("awakened.result.noActiveListing"));
        }

        IsPosting = true;
        SaleStatus = AppText.Get("awakened.result.canceling");
        try
        {
            var result = await saleService.CancelAsync(selected.Source.AlbionServerId, soulId);
            SaleStatus = result.Message;
            if (result.Listing is not null)
            {
                StoreListing(result.Listing);
                await LoadItemsAsync();
            }
            return result;
        }
        finally
        {
            IsPosting = false;
        }
    }

    partial void OnFilterTextChanged(string value) => ApplyFilter();
    partial void OnSelectedServerChanged(Option<int?> value) => ApplyFilter();
    partial void OnOnlyAttunedToMeChanged(bool value) => ApplyFilter();
    partial void OnSelectedSaleStatusChanged(Option<LegendarySaleFilter>? value) => ApplyFilter();
    partial void OnSelectedItemChanged(LegendaryItemRowViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelectedItem));
        OnPropertyChanged(nameof(CanListSelectedItem));
        OnPropertyChanged(nameof(CanCancelSelectedListing));
        OnPropertyChanged(nameof(SelectedItemSold));
        OnPropertyChanged(nameof(CanChangeSelectedSold));
        UpdateSaleStatus();
    }
    partial void OnIsPostingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanListSelectedItem));
        OnPropertyChanged(nameof(CanCancelSelectedListing));
        OnPropertyChanged(nameof(CanChangeSelectedSold));
    }

    private async Task LoadDefinitionsAsync()
    {
        try
        {
            await Task.Run(() => definitions.InitializeAsync());
            await LoadItemsAsync();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to refresh awakened item definitions");
        }
    }

    private async Task HandleAuthChangedAsync(string? userId)
    {
        if (string.Equals(currentUserId, userId, StringComparison.Ordinal))
        {
            return;
        }
        currentUserId = userId;
        saleListingLoads.Invalidate();
        saleListings = new Dictionary<(int ServerId, Guid SoulId), LegendarySaleListing>();
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(CanListSelectedItem));
        OnPropertyChanged(nameof(CanCancelSelectedListing));
        if (loaded)
        {
            await RefreshAsync();
        }
        UpdateSaleStatus();
    }

    private async Task LoadSaleListingsAsync()
    {
        var version = saleListingLoads.Begin();
        var userId = authService.FirebaseUserId;
        var listings = new Dictionary<(int ServerId, Guid SoulId), LegendarySaleListing>();
        if (!string.IsNullOrWhiteSpace(userId))
        {
            foreach (var listing in await saleService.GetListingsAsync())
            {
                if (Guid.TryParse(listing.SoulId, out var soulId) && soulId != Guid.Empty)
                {
                    listings[(listing.ServerId, soulId)] = listing;
                }
            }
        }
        // An older request must not overwrite an account change or a sale just updated here.
        if (!saleListingLoads.IsCurrent(version)
            || !string.Equals(userId, authService.FirebaseUserId, StringComparison.Ordinal))
        {
            return;
        }
        saleListings = listings;
        await LoadItemsAsync();
    }

    private void StoreListing(LegendarySaleListing listing)
    {
        if (!Guid.TryParse(listing.SoulId, out var soulId) || soulId == Guid.Empty)
        {
            return;
        }
        saleListingLoads.Invalidate();
        saleListings = new Dictionary<(int ServerId, Guid SoulId), LegendarySaleListing>(saleListings)
        {
            [(listing.ServerId, soulId)] = listing
        };
    }

    private async Task LoadItemsAsync()
    {
        var version = itemLoads.Begin();
        await itemLoadGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!itemLoads.IsCurrent(version))
            {
                return;
            }
            var items = await Task.Run(() => tracker.GetItemsAsync()).ConfigureAwait(false);
            var listings = saleListings;
            var rows = items.Select(item => new LegendaryItemRowViewModel(
                item,
                definitions,
                item.SoulId is { } soulId
                    && listings.TryGetValue((item.AlbionServerId, soulId), out var listing)
                    ? listing
                    : null)).ToList();
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!itemLoads.IsCurrent(version))
                {
                    return;
                }
                var selectedId = SelectedItem?.Source.Id;
                unfilteredItems = rows;
                ApplyFilter();
                SelectedItem = Items.FirstOrDefault(row => row.Source.Id == selectedId) ?? Items.FirstOrDefault();
                LoadError = string.Empty;
            });
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to load legendary items");
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (itemLoads.IsCurrent(version))
                {
                    LoadError = AppText.Get("awakened.loadFailed");
                }
            });
        }
        finally
        {
            itemLoadGate.Release();
        }
    }

    private void UpdateSaleStatus()
    {
        SaleStatus = SelectedItem switch
        {
            null => AppText.Get("awakened.ready.select"),
            { CanPost: false } => AppText.Get("awakened.ready.missing"),
            _ when !IsSignedIn => AppText.Get("awakened.ready.signIn"),
            { HasListing: true, IsSold: true } => AppText.Get("awakened.ready.sold"),
            { HasListing: true, IsCanceled: true } => AppText.Get("awakened.ready.canceled"),
            { HasListing: true } => AppText.Get("awakened.ready.listed"),
            _ => AppText.Get("awakened.ready.ready")
        };
    }

    // The tracker reports each item it sees; a bag full of items reloads the list once.
    private void HandleItemsChanged() => (itemsChanged ??= new(TimeSpan.FromMilliseconds(150), () => _ = LoadItemsAsync())).Trigger();

    private void ApplyFilter()
    {
        if (UiDispatch.Repost(ApplyFilter)) return;
        var filter = FilterText.Trim();
        UpdateFilterPlayer();
        var player = filterPlayer;
        var rows = unfilteredItems.Where(row =>
            (SelectedServer?.Value is not { } serverId || row.Source.AlbionServerId == serverId)
            && (!OnlyAttunedToMe
                || (player is { } identity
                    && row.Source.AlbionServerId == identity.ServerId
                    && string.Equals(row.Source.AttunedToPlayerName, identity.PlayerName, StringComparison.OrdinalIgnoreCase)))
            && MatchesSaleStatus(row, SelectedSaleStatus?.Value ?? LegendarySaleFilter.All)
            && (string.IsNullOrWhiteSpace(filter) || row.SearchText.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        Items.Clear();
        foreach (var row in rows)
        {
            Items.Add(row);
        }
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(EmptyStateText));
    }

    private bool UpdateFilterPlayer()
    {
        var liveServerId = playerState?.AlbionServer?.Id;
        if (liveServerId is >= 1 and <= 3 && IsDefinedPlayerName(playerState?.PlayerName))
        {
            lastKnownPlayer = (liveServerId.Value, playerState!.PlayerName.Trim());
        }
        else if (liveServerId.HasValue && lastKnownPlayer?.ServerId != liveServerId)
        {
            lastKnownPlayer = null;
        }

        var serverId = SelectedServer?.Value ?? liveServerId;
        var next = lastKnownPlayer;
        if (serverId.HasValue && next?.ServerId != serverId)
        {
            next = null;
        }
        if (next is null)
        {
            // SeenBy is the local observer, whereas AttunedTo can belong to another player.
            var latest = unfilteredItems.Select(row => row.Source)
                .Where(item => item.AlbionServerId is >= 1 and <= 3
                    && (!serverId.HasValue || item.AlbionServerId == serverId)
                    && IsDefinedPlayerName(item.SeenByPlayerName))
                .MaxBy(item => item.LastSeenAtUtc);
            if (latest is not null)
            {
                next = (latest.AlbionServerId, latest.SeenByPlayerName.Trim());
            }
        }
        if (filterPlayer == next)
        {
            return false;
        }
        filterPlayer = next;
        OnPropertyChanged(nameof(CanFilterAttunedToMe));
        OnPropertyChanged(nameof(AttunedToMeHint));
        if (!CanFilterAttunedToMe)
        {
            OnlyAttunedToMe = false;
        }
        return true;
    }

    private static bool IsDefinedPlayerName(string? playerName)
    {
        return !string.IsNullOrWhiteSpace(playerName)
            && !string.Equals(playerName, "Not set", StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesSaleStatus(LegendaryItemRowViewModel row, LegendarySaleFilter status)
    {
        return status switch
        {
            LegendarySaleFilter.Active => row.IsActiveListing,
            LegendarySaleFilter.Sold => row.IsSold,
            LegendarySaleFilter.Canceled => row.IsCanceled,
            LegendarySaleFilter.NotListed => !row.HasListing,
            _ => true
        };
    }

}

public sealed class LegendaryItemRowViewModel
{
    public LegendaryItemRowViewModel(
        LegendaryItem source,
        LegendaryDefinitionsService definitions,
        LegendarySaleListing? listing)
    {
        Source = source;
        Listing = listing;
        SellOrders = listing?.SellOrders
            .OrderByDescending(order => order.CreatedAt)
            .Select((order, index) => new LegendarySellOrderRowViewModel(order, index == 0))
            .ToList()
            ?? [];
        var itemNameFallback = string.IsNullOrWhiteSpace(source.ItemName) ? source.ItemUniqueName : source.ItemName;
        var englishName = ItemNameFormatter.FormatUsName(
            source.ItemUniqueName,
            definitions.FindItemUsName(source.ItemUniqueName, itemNameFallback));
        ItemName = GameNames.Current.Item(source.ItemUniqueName, englishName);
        var awakenedItemPowerBonus = definitions.CalculateAwakenedItemPowerBonus(source.Traits);
        Traits = source.Traits
            .OrderBy(trait => trait.Position)
            .Select(trait => new LegendaryTraitRowViewModel(
                trait,
                definitions.FindTrait(trait.TraitId),
                definitions.CalculateTraitValue(
                    source.ItemUniqueName,
                    source.Quality,
                    trait.TraitId,
                    trait.Value,
                    CultureInfo.CurrentCulture,
                    awakenedItemPowerBonus)))
            .ToList();
        LegendaryRatingValue = definitions.CalculateLegendaryRating(
            source.ItemUniqueName,
            source.Traits.Select(trait => trait.Value));
        CalculatorUrl = AwakenedCalculatorUrlBuilder.Build(source, listing);
        SearchText = string.Join(' ', new[]
        {
            ItemName,
            Quality,
            source.AttunedToPlayerName,
            string.Join(' ', Traits.Select(trait => trait.Name)),
            // The English names find an item in every language.
            englishName,
            string.Join(' ', source.Traits.Select(trait => definitions.FindTrait(trait.TraitId)?.UsName))
        }.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    public LegendaryItem Source { get; }
    public LegendarySaleListing? Listing { get; }
    public IReadOnlyList<LegendaryTraitRowViewModel> Traits { get; }
    public IReadOnlyList<LegendarySellOrderRowViewModel> SellOrders { get; }
    public string SearchText { get; }
    public string ItemName { get; }
    public string SoulName => Source.SoulName ?? string.Empty;
    public bool HasSoulName => !string.IsNullOrWhiteSpace(Source.SoulName);
    public string ItemUniqueName => Source.ItemUniqueName;
    public string? CalculatorUrl { get; }
    public bool CanViewInCalculator => CalculatorUrl is not null;
    public string ServerName => UiOptions.ServerName(Source.AlbionServerId);
    public string Quality => UiText.Quality(Source.Quality);
    // Quality and soul share one line in the compact table.
    public string QualityAndSoulText => HasSoulName ? $"{Quality} · {SoulName}" : Quality;
    public int ImageQuality => Source.Quality <= 0 ? 1 : Source.Quality;
    public string AttunedTo => string.IsNullOrWhiteSpace(Source.AttunedToPlayerName)
        ? UiText.Unknown
        : Source.AttunedToPlayerName;
    public string Attunement => Source.Attunement?.ToString("N0", CultureInfo.CurrentCulture) ?? UiText.Unknown;
    public long? LegendaryRatingValue { get; }
    public string LegendaryRating => LegendaryRatingValue?.ToString("N0", CultureInfo.CurrentCulture) ?? UiText.Unknown;
    public string Strain => Source.Strain?.ToString("N2", CultureInfo.CurrentCulture) ?? UiText.Unknown;
    public string PvPFameGained => Source.PvPFameGained?.ToString("N0", CultureInfo.CurrentCulture) ?? UiText.Unknown;
    public string AttunementSpent => Source.AttunementSpent?.ToString("N0", CultureInfo.CurrentCulture) ?? UiText.Unknown;
    public string TraitsSummary => Traits.Count == 0 ? AppText.Get("awakened.details.noTraitsShort") : string.Join("; ", Traits.Select(trait => $"{trait.Value} {trait.Name}"));
    public bool HasTraits => Traits.Count > 0;
    public string Location => string.IsNullOrWhiteSpace(Source.LocationName) ? UiText.Unknown : AppText.Texts.Place(Source.LocationName);
    public bool HasListing => Listing is not null;
    public bool IsSold => Listing?.Sold == true;
    public bool IsCanceled => Listing?.Canceled == true;
    public bool IsActiveListing => HasListing && !IsSold && !IsCanceled;
    public bool CanChangeSold => HasListing && !IsCanceled;
    public string SaleState => Listing is null ? UiText.None : IsSold ? AppText.Get("awakened.status.sold") : IsCanceled ? AppText.Get("awakened.status.canceled") : AppText.Get("awakened.status.active");
    public string SaleStatusSummary => Listing is null
        ? AppText.Get("awakened.listing.none")
        : IsSold
            ? AppText.Get("awakened.listing.sold")
            : IsCanceled
                ? AppText.Get("awakened.listing.canceled")
                : AppText.Get("awakened.listing.live");
    public string SaleActionText => !HasListing
        ? AppText.Get("awakened.action.list")
        : IsActiveListing
            ? AppText.Get("awakened.action.updatePrice")
            : AppText.Get("awakened.action.relist");
    public bool HasSellOrders => SellOrders.Count > 0;
    public string SellOrdersHeading => AppText.Get("awakened.details.orders", ("count", SellOrders.Count));
    public string LatestPrice => Listing is null ? UiText.None : FormatPrice(Listing.LatestPriceSilver);
    public string LastListed => Listing is { } listing
        ? UiFormat.LocalDateTime(listing.LastListedAt.UtcDateTime)
        : UiText.None;
    public string LastSeen => UiFormat.LocalDateTime(Source.LastSeenAtUtc);
    public string FirstSeen => UiFormat.LocalDateTime(Source.FirstSeenAtUtc);
    public bool CanPost => Source.HasItemDetails
        && Source.HasLegendaryDetails
        && Source.AlbionServerId is >= 1 and <= 3
        && Source.SoulId is { } soulId
        && soulId != Guid.Empty
        && Source.Era is not null
        && Source.PvPFameGained is not null
        && Source.AttunementSpent is not null
        && LegendaryRatingValue is not null
        && !string.IsNullOrWhiteSpace(Source.ItemUniqueName);

    internal static string FormatPrice(string value)
    {
        return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var price)
            ? AppText.Get("awakened.details.silver", ("amount", UiFormat.Whole(price)))
            : AppText.Get("awakened.details.silver", ("amount", value));
    }
}

public sealed partial class LegendarySellOrderRowViewModel
{
    public LegendarySellOrderRowViewModel(LegendarySellOrder source, bool isLatest)
    {
        Source = source;
        IsLatest = isLatest;
    }

    public LegendarySellOrder Source { get; }
    public bool IsLatest { get; }
    public string OrderLabel => IsLatest ? AppText.Get("awakened.details.latestOrder") : AppText.Get("awakened.details.previousOrder");
    public string ListedAt => UiFormat.LocalDateTime(Source.CreatedAt.UtcDateTime);
    public string Price => LegendaryItemRowViewModel.FormatPrice(Source.PriceSilver);
    public string Contact => string.IsNullOrWhiteSpace(Source.DiscordUsername)
        ? Source.InGameName
        : AppText.Get("awakened.details.contactDiscord", ("name", Source.InGameName), ("discord", Source.DiscordUsername));
    public string DiscordStatus => Source.Discord.Status switch
    {
        "posted" => AppText.Get("awakened.discord.posted"),
        "not_linked" => AppText.Get("awakened.discord.notLinked"),
        "not_member" => AppText.Get("awakened.discord.notMember"),
        "rate_limited" => AppText.Get("awakened.discord.rateLimited"),
        "failed" => AppText.Get("awakened.discord.failed"),
        "pending" => AppText.Get("awakened.discord.pending"),
        _ => AppText.Get("awakened.discord.unavailable")
    };
    public string? MessageUrl => Source.Discord.MessageUrl;
    public bool HasDiscordPost => !string.IsNullOrWhiteSpace(MessageUrl);

    [RelayCommand] private void OpenDiscordPost() => SystemLauncher.TryOpenOptionalUrl(MessageUrl);
}

public sealed class LegendaryTraitRowViewModel
{
    public LegendaryTraitRowViewModel(
        LegendaryItemTrait source,
        LegendaryTraitDefinition? definition,
        LegendaryCalculatedValue calculatedValue)
    {
        Id = source.TraitId;
        Name = string.IsNullOrWhiteSpace(definition?.Name) ? source.TraitId : definition.Name;
        Value = FormatDisplayValue(calculatedValue.FormattedText);
        RollPercentage = calculatedValue.RollPercentage;
        Rarity = definition?.Rarity.ToLowerInvariant() switch
        {
            "common" => AppText.Get("awakened.rarity.common"),
            "uncommon" => AppText.Get("awakened.rarity.uncommon"),
            _ => string.Empty
        };
    }

    public string Id { get; }
    public string Name { get; }
    public string Value { get; }
    public double RollPercentage { get; }
    public string Rarity { get; }

    private static string FormatDisplayValue(string value)
    {
        var suffix = value.EndsWith('%') ? "%" : string.Empty;
        var numericText = suffix.Length == 0 ? value : value[..^1];
        return double.TryParse(numericText, NumberStyles.Number, CultureInfo.CurrentCulture, out var numericValue)
            ? $"{numericValue.ToString("+0.00;-0.00;+0.00", CultureInfo.CurrentCulture)}{suffix}"
            : value;
    }
}
