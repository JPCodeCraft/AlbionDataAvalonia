using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.Auth.Models;
using AlbionDataAvalonia.Auth.Services;
using AlbionDataAvalonia.DB;
using AlbionDataAvalonia.Hotkeys;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Logging;
using AlbionDataAvalonia.Network.Models;
using AlbionDataAvalonia.Network.Services;
using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.State;
using AlbionDataAvalonia.Ui;
using AlbionDataAvalonia.Ui.Services;
using AlbionDataAvalonia.Views;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlbionDataAvalonia.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    public const int GeneralTabIndex = 0;
    public const int UploadsTabIndex = 1;
    public const int StreamerTabIndex = 3;

    private readonly SettingsManager _settingsManager;
    private readonly PlayerState _playerState;
    private readonly ActivityTrackerService? activityTracker;
    private readonly AuthService? authService;
    private readonly DatabaseBackupService? databaseBackupService;
    private readonly PacketDiagnostics? packetDiagnostics;
    private readonly IDialogService? dialogs;

    [ObservableProperty]
    private UserSettings userSettings;

    [ObservableProperty]
    private int selectedTabIndex;

    [ObservableProperty]
    private double powSolveTimeAverage;

    [ObservableProperty]
    private double powSolveTimeMedian;

    [ObservableProperty]
    private double powSolveTimePercentile95;

    [ObservableProperty]
    private double powSolveTimeMin;

    [ObservableProperty]
    private double powSolveTimeMax;

    [ObservableProperty]
    private double powSolveTimeLatest;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PowSolveSummaryText))]
    private int powSolveSampleCount;

    [ObservableProperty]
    private double powSolveTimeStandardDeviation;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActivityRecordingText))]
    private string activityRecordingStatus = AppText.Get("settings.trackers.status.kept");

    [ObservableProperty]
    private string currentFirebaseUserId = string.Empty;

    [ObservableProperty]
    private bool isUserLoggedIn;

    private readonly TimeSpan powSolveStatsRefreshInterval = TimeSpan.FromSeconds(3);
    private DateTimeOffset lastPowSolveStatsRefresh = DateTimeOffset.MinValue;
    private IDisposable? pendingPowSolveStatsRefreshRegistration;

    partial void OnSelectedTabIndexChanged(int value)
    {
        Streamer.SetVisible(value == StreamerTabIndex);
        if (value == DataTabIndex) _ = RefreshStorageAsync();
    }

    /// <summary>The Streamer tab.</summary>
    public StreamerSettingsViewModel Streamer { get; }

    /// <summary>The End session hotkey on the Trackers tab.</summary>
    public EndSessionHotkeyViewModel SessionHotkey { get; }

    /// <summary>The Update now button in Settings › About.</summary>
    public ClientUpdateViewModel Update { get; }

    public SettingsViewModel()
    {
        UserSettings = new UserSettings();
        Streamer = new StreamerSettingsViewModel(UserSettings, null);
        SessionHotkey = new EndSessionHotkeyViewModel(UserSettings, null);
        Update = new ClientUpdateViewModel();
    }

    public SettingsViewModel(
        SettingsManager settingsManager,
        PlayerState playerState,
        ActivityTrackerService activityTracker,
        AuthService authService,
        AFMUploader afmUploader,
        DatabaseBackupService databaseBackupService,
        ActivityStreamerWindowService? streamerWindow = null,
        DataCleanupService? dataCleanup = null,
        PacketDiagnostics? packetDiagnostics = null,
        IDialogService? dialogs = null,
        IClipboardService? clipboard = null,
        ClientUpdateViewModel? clientUpdate = null,
        EndSessionHotkeyService? sessionHotkey = null)
    {
        Update = clientUpdate ?? new ClientUpdateViewModel();
        _settingsManager = settingsManager;
        _playerState = playerState;
        this.activityTracker = activityTracker;
        this.authService = authService;
        Sharing = new PrivateSharingViewModel(afmUploader, clipboard);
        this.databaseBackupService = databaseBackupService;
        Streamer = new StreamerSettingsViewModel(settingsManager.UserSettings, streamerWindow);
        SessionHotkey = new EndSessionHotkeyViewModel(settingsManager.UserSettings, sessionHotkey);
        this.dataCleanup = dataCleanup;
        this.packetDiagnostics = packetDiagnostics;
        this.dialogs = dialogs;
        if (packetDiagnostics is not null)
            packetDiagnostics.IsEnabledChanged += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                OnPropertyChanged(nameof(DiagnosticsEnabled));
                OnPropertyChanged(nameof(DiagnosticsFilePath));
            });
        InitializeCleanup();

        UserSettings = _settingsManager.UserSettings;
        UserSettings.PropertyChanged += OnUserSettingsPropertyChanged;

        UpdatePowSolveStatistics();
        lastPowSolveStatsRefresh = DateTimeOffset.UtcNow;
        _playerState.OnPlayerStateChanged += (_, _) => MaybeUpdatePowSolveStatistics();

        UpdateActivityRecordingStatus();
        this.activityTracker.Changed += (_, _) => UpdateActivityRecordingStatus();

        this.authService.FirebaseUserChanged += OnFirebaseUserChanged;
        ApplyFirebaseUser(this.authService.CurrentFirebaseUser);
    }

    public string PowSolveSummaryText => AppText.Get("settings.about.pow.summary",
        ("count", PowSolveSampleCount), ("max", _playerState?.PowSolveWindowSize ?? 0));
    public string ActivityRecordingText => $"{AppText.Get("settings.trackers.activity.recordHint")}\n{ActivityRecordingStatus}";
    public bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
    public string BackupFolderPath => AppData.BackupDirectoryPath;
    public string DataFolderPath => AppData.DataDirectoryPath;

    public bool CloseButtonHidesToTray
    {
        get => !UserSettings.ShutDownOnClose;
        set
        {
            if (UserSettings.ShutDownOnClose == value)
            {
                UserSettings.ShutDownOnClose = !value;
                OnPropertyChanged(nameof(CloseButtonHidesToTray));
            }
        }
    }

    [RelayCommand]
    private void OpenBackupFolder()
    {
        databaseBackupService?.OpenBackupFolder();
    }

    /// <summary>The computer's language first, as an empty choice, then every language by its own name.</summary>
    public IReadOnlyList<Option<string>> LanguageOptions { get; } =
        [new("", AppText.Get("settings.general.language.sameComputer", ("language", AppLanguages.ForCulture(CultureInfo.CurrentUICulture).NativeName))),
         .. AppLanguages.All.Select(language => new Option<string>(language.Code, language.NativeName))];

    public Option<string> SelectedLanguage
    {
        get => UiOptions.Find(LanguageOptions, UserSettings.Language);
        set { if (value is not null) UserSettings.Language = value.Value; }
    }

    // Screens read their texts once, so another language shows after a restart.
    public bool NeedsRestartForLanguage => AppLanguages.Resolve(UserSettings.Language) != AppText.Language;
    public string LanguageText => NeedsRestartForLanguage
        ? AppText.Get("settings.general.language.restartHint", ("language", AppLanguages.Resolve(UserSettings.Language).NativeName))
        : "";

    /// <summary>The app's own language first, as an empty choice, for the names of items, mobs and spells.</summary>
    public IReadOnlyList<Option<string>> ItemNamesLanguageOptions { get; } =
        [new("", AppText.Get("shared.itemNames.sameAsApp")),
         .. AppLanguages.All.Select(language => new Option<string>(language.Code, language.NativeName))];

    public Option<string> SelectedItemNamesLanguage
    {
        get => UiOptions.Find(ItemNamesLanguageOptions, UserSettings.ItemNamesLanguage);
        set { if (value is not null) UserSettings.ItemNamesLanguage = value.Value; }
    }

    // Names that follow the app change with its restart, so only a language of their own asks for one here.
    private AppLanguage ChosenItemNamesLanguage => AppLanguages.Find(UserSettings.ItemNamesLanguage) ?? AppText.Language;
    public bool NeedsRestartForItemNames => ChosenItemNamesLanguage != GameNames.Current.Language;
    public string ItemNamesText => NeedsRestartForItemNames
        ? AppText.Get("settings.general.language.restartHint", ("language", ChosenItemNamesLanguage.NativeName))
        : AppText.Get("shared.itemNames.hint");

    [RelayCommand]
    private Task Restart() => App.RestartAsync();

    public IReadOnlyList<Option<int>> StartupWindowModeOptions { get; } =
        [new(0, AppText.Get("settings.general.startup.showWindow")), new(1, AppText.Get("settings.general.startup.minimize")),
         new(2, AppText.Get("settings.general.startup.hideInTray"))];

    public int StartupWindowModeIndex
    {
        get => (int)UserSettings.StartupWindowMode;
        set => UserSettings.StartupWindowMode = (StartupWindowMode)Math.Clamp(value, 0, StartupWindowModeOptions.Count - 1);
    }

    public IReadOnlyList<Option<int>> UpdateChannelOptions { get; } =
        [new(0, AppText.Get("settings.general.updates.stable")), new(1, AppText.Get("settings.general.updates.beta"))];

    public int UpdateChannelIndex
    {
        get => UserSettings.JoinBetaProgram ? 1 : 0;
        set => UserSettings.JoinBetaProgram = value == 1;
    }

    public string UpdateChannelText => UserSettings.JoinBetaProgram
        ? AppText.Get("settings.general.updates.betaHint")
        : AppText.Get("settings.general.updates.stableHint");

    public string AppVersionText => $"AFM Data Client {ClientUpdater.GetVersion() ?? UiText.Unknown}";
    public string UpdatesText => IsWindows
        ? AppText.Get("settings.about.version.updatesWindows")
        : AppText.Get("settings.about.version.updatesOther");

    public IReadOnlyList<Option<int>> LootEmvOptions { get; } =
        [new(0, AppText.Get("shared.lootValue.blackMarket")), new(1, AppText.Get("shared.lootValue.royal"))];
    public string LootEmvText => (UserSettings.LootEmvIndex == 1 ? AppText.Get("shared.lootValue.royalHint") : AppText.Get("shared.lootValue.blackMarketHint"))
        + "\n" + AppText.Get("shared.lootValue.switchHint");

    public IReadOnlyList<Option<int>> NumberDecimalOptions { get; } = [new(1, "1"), new(2, "2"), new(3, "3")];

    public Option<int> SelectedNumberDecimals
    {
        get => UiOptions.Find(NumberDecimalOptions, UserSettings.NumberDecimals);
        set { if (value is not null) UserSettings.NumberDecimals = value.Value; }
    }

    public string NumberDecimalsText => AppText.Get("settings.trackers.activity.decimalsHint",
        ("example", UiFormat.Compact(11_254_300)), ("hundredsExample", UiFormat.Compact(845_670)));

    public bool TrackAwakenedItems
    {
        get => !UserSettings.DisableAwakeningItemsTracker;
        set => UserSettings.DisableAwakeningItemsTracker = !value;
    }

    public bool IsPublicMode
    {
        get => !UserSettings.UploadToAfmOnly;
        set
        {
            if (value) UserSettings.UploadToAfmOnly = false;
        }
    }

    public bool IsPrivateMode
    {
        get => UserSettings.UploadToAfmOnly;
        set
        {
            if (value) UserSettings.UploadToAfmOnly = true;
        }
    }

    public bool CanUsePrivateSharing => IsUserLoggedIn && UserSettings.UploadToAfmOnly;

    /// <summary>The friends who see your private market orders.</summary>
    public PrivateSharingViewModel Sharing { get; } = new();

    [RelayCommand]
    private void OpenDataFolder() => SystemLauncher.OpenFolder(DataFolderPath);

    public bool DiagnosticsEnabled
    {
        get => packetDiagnostics?.IsEnabled == true;
        set => packetDiagnostics?.SetEnabled(value);
    }

    public string DiagnosticsFilePath => packetDiagnostics?.CurrentFilePath ?? string.Empty;

    [RelayCommand]
    private void OpenLogsFolder() => SystemLauncher.OpenFolder(PacketDiagnostics.LogsDirectoryPath);

    [RelayCommand]
    private void OpenAfmWebsite() => SystemLauncher.TryOpenUrl(SystemLauncher.AfmWebsiteUrl);

    [RelayCommand]
    private void OpenAodpWebsite() => SystemLauncher.TryOpenUrl(SystemLauncher.AodpWebsiteUrl);

    [RelayCommand]
    private void OpenDiscord() => SystemLauncher.TryOpenUrl(SystemLauncher.AfmDiscordUrl);

    [RelayCommand]
    private void ClearPowSolveStats()
    {
        if (_playerState == null)
        {
            return;
        }

        _playerState.ClearPowSolveStatistics();
        pendingPowSolveStatsRefreshRegistration?.Dispose();
        pendingPowSolveStatsRefreshRegistration = null;
        lastPowSolveStatsRefresh = DateTimeOffset.MinValue;
        UpdatePowSolveStatistics();
    }

    private void MaybeUpdatePowSolveStatistics()
    {
        if (UiDispatch.Repost(MaybeUpdatePowSolveStatistics)) return;

        var now = DateTimeOffset.UtcNow;
        var elapsed = now - lastPowSolveStatsRefresh;
        if (elapsed < powSolveStatsRefreshInterval)
        {
            if (pendingPowSolveStatsRefreshRegistration == null)
            {
                var remaining = powSolveStatsRefreshInterval - elapsed;
                if (remaining < TimeSpan.Zero)
                {
                    remaining = TimeSpan.Zero;
                }

                pendingPowSolveStatsRefreshRegistration = DispatcherTimer.RunOnce(() =>
                {
                    pendingPowSolveStatsRefreshRegistration = null;
                    lastPowSolveStatsRefresh = DateTimeOffset.UtcNow;
                    UpdatePowSolveStatistics();
                }, remaining);
            }

            return;
        }

        pendingPowSolveStatsRefreshRegistration?.Dispose();
        pendingPowSolveStatsRefreshRegistration = null;
        lastPowSolveStatsRefresh = now;
        UpdatePowSolveStatistics();
    }

    private void UpdatePowSolveStatistics()
    {
        if (UiDispatch.Repost(UpdatePowSolveStatistics)) return;

        if (_playerState == null)
        {
            PowSolveSampleCount = 0;
            PowSolveTimeAverage = 0;
            PowSolveTimeMedian = 0;
            PowSolveTimePercentile95 = 0;
            PowSolveTimeMin = 0;
            PowSolveTimeMax = 0;
            PowSolveTimeLatest = 0;
            PowSolveTimeStandardDeviation = 0;
            return;
        }

        PowSolveSampleCount = _playerState.PowSolveSampleCount;
        PowSolveTimeAverage = _playerState.PowSolveTimeAverage;
        PowSolveTimeMedian = _playerState.PowSolveTimeMedian;
        PowSolveTimePercentile95 = _playerState.PowSolveTimePercentile95;
        PowSolveTimeMin = _playerState.PowSolveTimeMin;
        PowSolveTimeMax = _playerState.PowSolveTimeMax;
        PowSolveTimeLatest = _playerState.PowSolveTimeLatest;
        PowSolveTimeStandardDeviation = _playerState.PowSolveTimeStandardDeviation;
    }

    private void OnUserSettingsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UserSettings.ShutDownOnClose))
        {
            OnPropertyChanged(nameof(CloseButtonHidesToTray));
            return;
        }

        if (e.PropertyName == nameof(UserSettings.StartupWindowMode))
        {
            OnPropertyChanged(nameof(StartupWindowModeIndex));
            return;
        }

        if (e.PropertyName == nameof(UserSettings.JoinBetaProgram))
        {
            OnPropertyChanged(nameof(UpdateChannelIndex));
            OnPropertyChanged(nameof(UpdateChannelText));
            return;
        }

        if (e.PropertyName == nameof(UserSettings.Language))
        {
            OnPropertyChanged(nameof(SelectedLanguage));
            OnPropertyChanged(nameof(NeedsRestartForLanguage));
            OnPropertyChanged(nameof(LanguageText));
            return;
        }

        if (e.PropertyName == nameof(UserSettings.ItemNamesLanguage))
        {
            OnPropertyChanged(nameof(SelectedItemNamesLanguage));
            OnPropertyChanged(nameof(NeedsRestartForItemNames));
            OnPropertyChanged(nameof(ItemNamesText));
            return;
        }

        if (e.PropertyName == nameof(UserSettings.LootEmvIndex)) OnPropertyChanged(nameof(LootEmvText));
        if (e.PropertyName == nameof(UserSettings.NumberDecimals))
        {
            OnPropertyChanged(nameof(SelectedNumberDecimals));
            OnPropertyChanged(nameof(NumberDecimalsText));
            return;
        }

        if (e.PropertyName == nameof(UserSettings.DisableAwakeningItemsTracker))
        {
            OnPropertyChanged(nameof(TrackAwakenedItems));
            return;
        }

        if (e.PropertyName == nameof(UserSettings.UploadToAfmOnly))
        {
            OnPropertyChanged(nameof(IsPublicMode));
            OnPropertyChanged(nameof(IsPrivateMode));
            OnPropertyChanged(nameof(CanUsePrivateSharing));
            return;
        }

        if (e.PropertyName == nameof(UserSettings.ActivityRecordingEnabled))
        {
            UpdateActivityRecordingStatus();
        }
    }

    partial void OnIsUserLoggedInChanged(bool value)
    {
        OnPropertyChanged(nameof(CanUsePrivateSharing));
    }

    private void OnFirebaseUserChanged(FirebaseAuthResponse? user)
    {
        if (UiDispatch.Repost(() => OnFirebaseUserChanged(user))) return;

        ApplyFirebaseUser(user);
    }

    private void ApplyFirebaseUser(FirebaseAuthResponse? user)
    {
        var userId = user?.LocalId ?? string.Empty;
        if (user is not null
            && IsUserLoggedIn
            && string.Equals(CurrentFirebaseUserId, userId, StringComparison.Ordinal))
        {
            return;
        }

        IsUserLoggedIn = user is not null;
        CurrentFirebaseUserId = userId;
        Sharing.SetUser(userId);
    }

    private void UpdateActivityRecordingStatus()
    {
        if (UiDispatch.Repost(UpdateActivityRecordingStatus)) return;
        ActivityRecordingStatus = activityTracker?.StatusText ??
            (UserSettings.ActivityRecordingEnabled ? AppText.Get("settings.trackers.status.enabled") : AppText.Get("settings.trackers.status.disabled"));
    }
}
