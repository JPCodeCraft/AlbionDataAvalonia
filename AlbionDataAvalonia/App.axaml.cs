using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Auth.Services;
using AlbionDataAvalonia.Activity;
using AlbionDataAvalonia.DB;
using AlbionDataAvalonia.Hotkeys;
using AlbionDataAvalonia.Legendary;
using AlbionDataAvalonia.Items;
using AlbionDataAvalonia.Items.Services;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Locations;
using AlbionDataAvalonia.Logging;
using AlbionDataAvalonia.Maps;
using AlbionDataAvalonia.Network.Services;
using AlbionDataAvalonia.Party;
using AlbionDataAvalonia.Players;
using AlbionDataAvalonia.ReferenceData;
using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.State;
using AlbionDataAvalonia.Ui;
using AlbionDataAvalonia.Ui.Services;
using AlbionDataAvalonia.ViewModels;
using AlbionDataAvalonia.Views;
using AlbionDataAvalonia.Views.Dialogs;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Events;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AlbionDataAvalonia;

public partial class App : Application
{
    private System.Timers.Timer? _updateTimer;
    private DatabaseBackupService? _databaseBackupService;
    private NetworkListenerService? _networkListenerService;
    private DesktopClientCore? _clientCore;
    private ActivityTrackerService? _activityTracker;
    private ActivityPersistence? _activityPersistence;
    private readonly object _shutdownLock = new();
    private Task? _shutdownTask;
    private readonly HashSet<string> _shownManualUpdateDialogs = new();
    private readonly object _shownManualUpdateDialogsLock = new();
    private bool _showMainWindowWhenReady;

    // Set for the copy that Restart now starts, to the process ID of the one that is closing.
    private const string RestartedFromVariable = "AFM_RESTARTED_FROM";

    MainViewModel? vm;

    public override void Initialize()
    {
        try
        {
            WaitForRestartedApp();
            CheckAppAlreadyRunning();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to check whether app is already running.");
        }

        // Before any XAML: the tray menu reads its texts here.
        var (language, itemNamesLanguage) = SettingsManager.ReadSavedLanguages();
        AppText.Use(language);
        GameNames.Use(itemNamesLanguage, AppText.Language);
        AvaloniaXamlLoader.Load(this);
        UiFonts.Load(this);
    }

    public override async void OnFrameworkInitializationCompleted()
    {
        try
        {
            await OnFrameworkInitializationCompletedAsync();
        }
        catch (Exception ex)
        {
            DisposeNetworkListener();
            _clientCore?.Dispose();
            _databaseBackupService?.Dispose();
            TryWriteStartupCrashLog(ex);

            try
            {
                Log.Fatal(ex, "Application startup failed.");
                Log.CloseAndFlush();
            }
            catch
            {
            }

            ShutdownApplication();
        }
    }

    private async Task OnFrameworkInitializationCompletedAsync()
    {
        var startupStopwatch = Stopwatch.StartNew();

        //DI SETUP
        var collection = new ServiceCollection();
        collection.AddCommonServices();
        var services = collection.BuildServiceProvider();
        LazyItemImage.Configure(services.GetRequiredService<ItemImageService>());
        LazySpellImage.Configure(services.GetRequiredService<ItemImageService>());
        LazyMobImage.Configure(services.GetRequiredService<MobImageService>());
        WindowsTitleBar.Register();

        //LOGGING
        SetupLogging(services.GetRequiredService<ListSink>());

        //AN UPDATE DOWNLOADED IN AN EARLIER SESSION INSTALLS NOW, BEFORE ANYTHING OPENS THE DATABASE
        if (ClientUpdater.TryStartDownloadedUpdate())
        {
            Log.CloseAndFlush();
            Environment.Exit(0);
        }

        //MIGRATIONS
        using (var db = new LocalContext())
        {
            try
            {
                var knownMigrations = db.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
                var unknownAppliedMigrations = (await db.Database.GetAppliedMigrationsAsync())
                    .Where(migration => !knownMigrations.Contains(migration))
                    .ToArray();

                if (unknownAppliedMigrations.Length > 0)
                {
                    var compatibilityException = new InvalidOperationException(
                        $"The local database was upgraded by a newer application version. " +
                        $"This version cannot safely use it. Unknown migrations: {string.Join(", ", unknownAppliedMigrations)}");

                    await TryInstallDatabaseCompatibilityUpdateAsync(services, unknownAppliedMigrations);
                    throw compatibilityException;
                }

                await db.Database.MigrateAsync();
                Log.Information("Migrations [if any] completed successfully");
                await TradeService.BackfillOrderAmountsAsync();
            }
            catch (Exception e)
            {
                Log.Fatal(e, "Local database migration failed. Keeping the existing database untouched.");
                throw;
            }
        }

        _databaseBackupService = services.GetRequiredService<DatabaseBackupService>();
        _databaseBackupService.Start();

        //INITIALIZE SETTINGS
        var settings = services.GetRequiredService<SettingsManager>();
        await settings.InitializeSettings();
        StreamerSettingsViewModel.TranslateDefaultLabels(settings.UserSettings);
        StreamerSettingsViewModel.LabelFirstView(settings.UserSettings);
        // Subscribed before the view models, so they already format with the new decimals when they hear of a change.
        UiFormat.CompactDecimals = settings.UserSettings.NumberDecimals;
        settings.UserSettings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UserSettings.NumberDecimals)) UiFormat.CompactDecimals = settings.UserSettings.NumberDecimals;
        };
        // The CDN sends the JSON 6 to 18 times smaller when asked; otherwise each start downloads about 26 MB.
        var referenceDataHandler = new System.Net.Http.SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All };
        ReferenceDataLoader.ConfigureShared(new System.Net.Http.HttpClient(referenceDataHandler) { Timeout = Timeout.InfiniteTimeSpan },
            Path.Combine(AppData.LocalPath, "cache", "reference-data"));
        ReferenceDataLoader.Shared.Configure(() => new ReferenceDataOptions
        {
            ReferenceDataFirstRetryDelaySeconds = settings.AppSettings.ReferenceDataFirstRetryDelaySeconds,
            ReferenceDataSecondRetryDelaySeconds = settings.AppSettings.ReferenceDataSecondRetryDelaySeconds,
            ReferenceDataRequestTimeoutSeconds = settings.AppSettings.ReferenceDataRequestTimeoutSeconds
        });
        ReferenceDataLoader.Shared.ConfigureBundled(OpenBundledReferenceData);

        //GETTING SERVICES
        var listener = services.GetRequiredService<NetworkListenerService>();
        _networkListenerService = listener;
        _clientCore = services.GetRequiredService<DesktopClientCore>();
        var emvBackendLoader = services.GetRequiredService<ItemEstimatedMarketValueBackendLoader>();
        var mobsService = services.GetRequiredService<MobsService>();
        var authService = services.GetRequiredService<AuthService>();
        _activityPersistence = services.GetRequiredService<ActivityPersistence>();
        await _activityPersistence.RecoverInterruptedAsync();
        _activityTracker = services.GetRequiredService<ActivityTrackerService>();

        //CONFIGURE AUTHENTICATED BACKENDS BEFORE VIEWMODELS SUBSCRIBE TO LOGIN CHANGES
        emvBackendLoader.Initialize();

        //VIEWMODEL AND SHELL
        vm = services.GetRequiredService<MainViewModel>();
        DataContext = vm;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            desktop.Exit += (_, _) =>
            {
                ShutdownAsync().GetAwaiter().GetResult();
            };

            if (desktop.MainWindow == null)
            {
                desktop.MainWindow = new MainWindow(settings)
                {
                    DataContext = vm
                };
            }

            if (!NpCapInstallationChecker.IsNpCapInstalled())
            {
                desktop.MainWindow.Show();
                desktop.MainWindow.Activate();
            }
            else
            {
                switch (settings.UserSettings.StartupWindowMode)
                {
                    case StartupWindowMode.ShowMainWindow:
                        desktop.MainWindow.Show();
                        desktop.MainWindow.Activate();
                        break;
                    case StartupWindowMode.MinimizedToTaskbar:
                        if (desktop.MainWindow is MainWindow mainWindow)
                        {
                            mainWindow.ShowMinimizedToTaskbar();
                        }
                        else
                        {
                            desktop.MainWindow.Show();
                            desktop.MainWindow.WindowState = WindowState.Minimized;
                        }

                        break;
                    case StartupWindowMode.HiddenToTray:
                        break;
                }
            }

            if (_showMainWindowWhenReady)
            {
                _showMainWindowWhenReady = false;
                ShowOrQueueMainWindow();
            }

#if DEBUG
            // A page of every token and shared control, for checking a theme change.
            if (Environment.GetEnvironmentVariable("AFM_UI_KIT") == "1") new UiKitWindow().Show();
#endif
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            singleViewPlatform.MainView = new MainView
            {
                DataContext = vm
            };
        }

        base.OnFrameworkInitializationCompleted();
        Log.Information("Startup shell created in {ElapsedMilliseconds} ms", startupStopwatch.ElapsedMilliseconds);

        //UPDATER
        _updateTimer = new System.Timers.Timer
        {
            AutoReset = true,
            Interval = TimeSpan.FromMinutes(settings.AppSettings.FirstUpdateCheckDelayMins).TotalMilliseconds, // Delay for the first run
            Enabled = true
        };
        _updateTimer.Elapsed += async (sender, e) =>
        {
            // Change the interval to one hour after the first run
            _updateTimer.Interval = TimeSpan.FromHours(settings.AppSettings.UpdateCheckIntervalHours).TotalMilliseconds;

            var updateResult = await ClientUpdater.CheckForUpdatesAsync(
                settings.AppSettings.LatestVersionUrl,
                settings.AppSettings.LatesVersionDownloadUrl,
                settings.AppSettings.FileNameFormat,
                settings.UserSettings.JoinBetaProgram);

            if (OperatingSystem.IsWindows())
            {
                // Downloads only: the player installs it with Update now, or it installs on the next start.
                await ClientUpdater.PrepareUpdateAsync(updateResult);
                return;
            }

            if (!updateResult.UpdateAvailable || updateResult.Update == null)
            {
                return;
            }

            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                await ShowManualUpdateDialogOnceAsync(updateResult.Update);
            }
        };
        _updateTimer.Start();
        settings.UserSettings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UserSettings.JoinBetaProgram))
                ClientUpdater.OnUpdateChannelChanged(settings.UserSettings.JoinBetaProgram);
        };

        try
        {
            //AUTH AND REFERENCE DATA
            await Task.WhenAll(
                authService.TryAutoLoginAsync(),
                Task.Run(mobsService.InitializeAsync),
                _clientCore.Core.InitializeAsync());

            // Import immutable legacy gathering snapshots before packets arrive.
            // The importer never runs the old checkpoint deletion/recovery path.
            var gatheringImport = await _activityPersistence.ImportLegacyGatheringAsync();
            foreach (var error in gatheringImport.Errors)
                Log.Warning("Legacy gathering history import needs attention: {ImportError}", error);
            await _activityPersistence.RebuildActivityTagsAsync();

            //LISTENER
            _ = listener.StartNetworkListeningAsync().ContinueWith(t =>
            {
                if (t.IsFaulted)
                {
                    Log.Error(t.Exception, "Error in listener, exception: {exception}", t.Exception);
                }
            });
        }
        finally
        {
            vm.CompleteInitialization();
            services.GetRequiredService<ActivityStreamerWindowService>().RestoreIfOpen();
            services.GetRequiredService<ActivityMapWindowService>().RestoreIfOpen();
            services.GetRequiredService<ActivityMeterWindowService>().RestoreIfOpen();
            services.GetRequiredService<EndSessionHotkeyService>().Start();
            Log.Information("Startup initialization completed in {ElapsedMilliseconds} ms", startupStopwatch.ElapsedMilliseconds);
            _ = ReleaseStartupMemoryAsync();
        }
    }

    private static async Task TryInstallDatabaseCompatibilityUpdateAsync(
        IServiceProvider services,
        IReadOnlyCollection<string> unknownAppliedMigrations)
    {
        Log.Warning(
            "The local database contains migrations unknown to this application version: {UnknownMigrations}. " +
            "Checking for a newer eligible version before stopping startup.",
            string.Join(", ", unknownAppliedMigrations));

        if (!OperatingSystem.IsWindows())
        {
            Log.Warning(
                "Automatic database compatibility recovery is only supported on Windows. " +
                "Install a newer application version manually.");
            return;
        }

        try
        {
            var settings = services.GetRequiredService<SettingsManager>();
            await settings.InitializeSettings();

            var updateResult = await ClientUpdater.CheckForUpdatesAsync(
                settings.AppSettings.LatestVersionUrl,
                settings.AppSettings.LatesVersionDownloadUrl,
                settings.AppSettings.FileNameFormat,
                settings.UserSettings.JoinBetaProgram);

            if (!updateResult.UpdateAvailable || updateResult.Update == null)
            {
                Log.Error(
                    "No newer eligible application version is available. " +
                    "Database startup remains blocked for version {CurrentVersion}.",
                    updateResult.CurrentVersion);
                return;
            }

            Log.Warning(
                "Installing {Channel} version {Version} to recover compatibility with the local database.",
                updateResult.Update.Channel,
                updateResult.Update.Version);

            await ClientUpdater.InstallUpdateAsync(updateResult.Update);

            Log.Error(
                "The compatibility update installer did not start. Database startup remains blocked.");
        }
        catch (Exception ex)
        {
            Log.Error(
                ex,
                "Failed to check for or install a database compatibility update. Database startup remains blocked.");
        }
    }

    private Task ShowManualUpdateDialogOnceAsync(ClientUpdateInfo update)
    {
        var updateKey = $"{update.Channel}:{update.Version}";
        lock (_shownManualUpdateDialogsLock)
        {
            if (!_shownManualUpdateDialogs.Add(updateKey))
            {
                return Task.CompletedTask;
            }
        }

        Log.Warning(
            "There's a new {Channel} version available, but automatic updates are not supported on this platform. Please update manually.",
            update.Channel);

        Dispatcher.UIThread.Post(() => _ = ShowManualUpdateDialogAsync(update));
        return Task.CompletedTask;
    }

    private async Task ShowManualUpdateDialogAsync(ClientUpdateInfo update)
    {
        try
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                var dialog = new ConfirmDialog(
                    AppText.Get("app.update.availableTitle"),
                    AppText.Get("app.update.availableHeading", ("channel", update.IsBeta ? AppText.Get("settings.general.updates.beta") : AppText.Get("settings.general.updates.stable"))),
                    AppText.Get("app.update.availableText", ("version", update.Version)),
                    AppText.Get("app.update.openReleases"),
                    destructive: false,
                    cancel: AppText.Get("shared.actions.ok"));
                if (await dialog.ShowAsync(desktop.MainWindow)
                    && Uri.TryCreate(update.ReleasePageUrl, UriKind.Absolute, out var releases))
                {
                    SystemLauncher.TryOpenUrl(releases);
                }
                return;
            }

            Log.Warning("Could not show update dialog because the current application lifetime is not desktop.");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to show update dialog.");
        }
    }

    internal static async Task ShowUpdateInstallationFailureAsync(string version)
    {
        var dialogTask = await Dispatcher.UIThread.InvokeAsync<Task>(() =>
        {
            var owner = (Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
            return new AlertDialog(
                AppText.Get("app.update.restartTitle"),
                AppText.Get("app.update.failedHeading", ("version", version)),
                AppText.Get("app.update.failedText"),
                AppText.Get("app.update.closeApp")).ShowAsync(owner);
        });
        await dialogTask.ConfigureAwait(false);
    }

    private static void TryWriteStartupCrashLog(Exception exception)
    {
        try
        {
            var logDir = Path.Combine(AppData.LocalPath, "logs");
            Directory.CreateDirectory(logDir);
            File.WriteAllText(Path.Combine(logDir, "startup-crash.txt"), exception.ToString());
        }
        catch
        {
        }
    }

    private void DisposeNetworkListener()
    {
        var listener = Interlocked.Exchange(ref _networkListenerService, null);
        if (listener is null)
        {
            return;
        }

        try
        {
            listener.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to dispose the network listener.");
        }
    }

    public static Task ShutdownAsync()
    {
        if (Current is not App app) return Task.CompletedTask;
        lock (app._shutdownLock) return app._shutdownTask ??= app.StopServicesAsync();
    }

    /// <summary>Closes the app as Exit does and opens it again, with its window on screen whatever the startup setting.</summary>
    public static async Task RestartAsync()
    {
        if (Environment.ProcessPath is not { } path) return;
        Log.Information("Restarting the application");
        await ShutdownAsync();
        var start = new ProcessStartInfo(path) { UseShellExecute = false };
        start.Environment[RestartedFromVariable] = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        try
        {
            Process.Start(start);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Could not open the application again. It closes and has to be opened by hand.");
        }

        Log.CloseAndFlush();
        Environment.Exit(0);
    }

    public static bool IsShuttingDown => Current is App { _shutdownTask: not null };

    private async Task StopServicesAsync()
    {
        _updateTimer?.Stop();
        // Ingress stops before the activity journal is finalized and drained.
        DisposeNetworkListener();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            if (_activityTracker is not null) await _activityTracker.StopAsync(deadline.Token).ConfigureAwait(false);
        }
        catch (Exception error) { Log.Error(error, "Activity journal could not fully drain during shutdown; recovery will mark unfinished activity Interrupted."); }
        _activityTracker?.Dispose();
        if (_activityPersistence is not null) await _activityPersistence.DisposeAsync().ConfigureAwait(false);
        _clientCore?.Dispose();
        _databaseBackupService?.Dispose();
    }

    private static void ShutdownApplication()
    {
        if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
            return;
        }

        Environment.Exit(1);
    }

    private void SetupLogging(ListSink listSink)
    {
        string logFilePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AFMDataClient", "logs", "log-.txt");

        Log.Logger = new LoggerConfiguration()
            .WriteTo.Sink(listSink, restrictedToMinimumLevel: LogEventLevel.Verbose)
            .WriteTo.Console()
            .WriteTo.Debug()
            .WriteTo.File(logFilePath, LogEventLevel.Debug, rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7)
            .MinimumLevel.Verbose()
            .CreateLogger();
    }
    public void OnTrayClicked(object sender, EventArgs e) => ShowOrQueueMainWindow();

    /// <summary>Brings the main window back from the tray or the taskbar.</summary>
    public static void ShowMainWindow() => (Current as App)?.ShowOrQueueMainWindow();

    // A request that arrives before the window exists is kept until startup creates it.
    private void ShowOrQueueMainWindow()
    {
        Log.Verbose("Showing MainWindow");
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop) return;
        if (desktop.MainWindow is null)
        {
            _showMainWindowWhenReady = true;
            return;
        }

        desktop.MainWindow.WindowState = WindowState.Normal;
        desktop.MainWindow.IsVisible = true;
        desktop.MainWindow.Activate();
    }

    // The closing app still runs for a moment, and a second one with its name would stop itself.
    private void WaitForRestartedApp()
    {
        var restartedFrom = Environment.GetEnvironmentVariable(RestartedFromVariable);
        if (restartedFrom is null) return;
        Environment.SetEnvironmentVariable(RestartedFromVariable, null);
        _showMainWindowWhenReady = true;
        try
        {
            if (int.TryParse(restartedFrom, out var id)) Process.GetProcessById(id).WaitForExit(TimeSpan.FromSeconds(10));
        }
        catch (ArgumentException)
        {
            // It has already closed.
        }
    }

    private void CheckAppAlreadyRunning()
    {
        var currentProcess = Process.GetCurrentProcess();
        var runningProcess = Process.GetProcesses().FirstOrDefault(p => p.Id != currentProcess.Id && p.ProcessName.Equals(currentProcess.ProcessName, StringComparison.Ordinal));

        if (runningProcess != null)
        {
            currentProcess.Kill();
        }
    }

    // Parsing the reference data leaves about 100 MB behind: garbage that an idle client may not collect for hours, and
    // the large buffers the shared array pool keeps. The pool only drops a buffer at a full collection a minute after
    // an earlier one first saw it unused, so the first collection marks them and the second hands everything back.
    private static async Task ReleaseStartupMemoryAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(30)).ConfigureAwait(false);
        GC.Collect();
        await Task.Delay(TimeSpan.FromSeconds(70)).ConfigureAwait(false);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
    }

    // Base copies shipped with the app for a first load that cannot download or use a cache.
    private static Stream? OpenBundledReferenceData(string fileName)
    {
        var stream = typeof(App).Assembly.GetManifestResourceStream($"ReferenceData.{fileName}.gz");
        return stream is null ? null : new GZipStream(stream, CompressionMode.Decompress);
    }
}

public static class ServiceCollectionExtensions
{
    public static void AddCommonServices(this IServiceCollection collection)
    {
        collection.AddSingleton<NetworkListenerService>();
        collection.AddSingleton<PlayerState>();
        collection.AddSingleton<SettingsManager>();
        collection.AddSingleton<ListSink>();
        collection.AddSingleton<Uploader>();
        collection.AddSingleton<AFMUploader>();
        collection.AddSingleton<DesktopUploadAuthSession>();
        collection.AddSingleton<DesktopClientCore>();
        collection.AddSingleton<MailService>();
        collection.AddSingleton<TradeService>();
        collection.AddSingleton(provider => new PortfolioUploadService(provider.GetRequiredService<DesktopClientCore>().Core, AppText.Texts));
        collection.AddSingleton<MobsService>();
        collection.AddSingleton(provider => provider.GetRequiredService<DesktopClientCore>().Core.Items);
        collection.AddSingleton(provider => provider.GetRequiredService<DesktopClientCore>().Core.Achievements);
        collection.AddSingleton<ItemImageService>();
        collection.AddSingleton<MobImageService>();
        collection.AddSingleton<ItemEstimatedMarketValueService>();
        collection.AddSingleton<ItemEstimatedMarketValueBackendLoader>();
        collection.AddSingleton<AuthService>();
        collection.AddSingleton<CsvExportService>();
        collection.AddSingleton<PartyTrackerService>();
        collection.AddSingleton<PlayerIdentityService>();
        collection.AddSingleton<ActivityPersistence>();
        collection.AddSingleton<ActivityItemValuationService>();
        collection.AddSingleton<ActivitySpellCatalog>();
        collection.AddSingleton<ActivityTrackerService>();
        collection.AddSingleton<ActivityStreamerWindowService>();
        collection.AddSingleton<MapDataService>();
        collection.AddSingleton<ActivityMapWindowService>();
        collection.AddSingleton<ActivityMeterWindowService>();
        collection.AddSingleton<LegendaryDefinitionsService>();
        collection.AddSingleton<LegendaryItemTrackerService>();
        collection.AddSingleton<LegendarySaleService>();
        collection.AddSingleton<EndSessionHotkeyService>();
        collection.AddSingleton<WindowsStartupService>();
        collection.AddSingleton<DatabaseBackupService>();
        collection.AddSingleton<DataCleanupService>();
        collection.AddSingleton<PacketDiagnostics>();
        collection.AddSingleton<DiagnosticsReport>();

        collection.AddSingleton<IDialogService, DialogService>();
        collection.AddSingleton<IClipboardService, ClipboardService>();
        collection.AddSingleton<IFileDialogService, FileDialogService>();

        collection.AddSingleton<ClientUpdateViewModel>();
        collection.AddSingleton<MainViewModel>();
        collection.AddSingleton<SettingsViewModel>();
        collection.AddSingleton<LogsViewModel>();
        collection.AddSingleton<TradesViewModel>();
        collection.AddSingleton<ActivityViewModel>();
        collection.AddSingleton<LegendaryViewModel>();
    }
}
