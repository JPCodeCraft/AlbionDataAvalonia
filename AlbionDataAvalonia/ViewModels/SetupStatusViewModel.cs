using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Locations;
using AlbionDataAvalonia.Locations.Models;
using AlbionDataAvalonia.Network.Models;
using AlbionDataAvalonia.Network.Services;
using AlbionDataAvalonia.State;
using AlbionDataAvalonia.Ui;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Input;

namespace AlbionDataAvalonia.ViewModels;

public enum SetupHeroKind
{
    Waiting,
    Idle,
    Warning,
    Blocked,
    Zone
}

public enum SetupSummarySeverity
{
    Ok,
    Waiting,
    Warning,
    Blocked,
    Idle
}

/// <summary>
/// Walks through what the client needs before it can upload: the capture driver, adapters, game traffic, server,
/// character and location. The Main tab shows the steps and the title bar a summary. Everything is recomputed once a
/// second from live state.
/// </summary>
public sealed partial class SetupStatusViewModel : ViewModelBase
{
    private enum SetupStage
    {
        CheckingDriver,
        DriverBlocked,
        StartingCapture,
        AdaptersBlocked,
        NoAdapters,
        Waiting,
        Stuck,
        Closed,
        LoggingIn,
        UnknownServer,
        ChangeZones,
        Ready
    }

    private readonly NetworkListenerService networkListener = null!;
    private readonly PlayerState playerState = null!;

    public SetupStatusViewModel()
    {
    }

    /// <param name="installDriver">Opens the Npcap download.</param>
    /// <param name="installMacPermissions">Installs the macOS capture permission and restarts the client.</param>
    public SetupStatusViewModel(NetworkListenerService networkListener, PlayerState playerState, ICommand installDriver, ICommand installMacPermissions)
    {
        this.networkListener = networkListener;
        this.playerState = playerState;
        windowsDriverActions = [new(AppText.Get("setup.actions.downloadNpcap"), installDriver, true), new(AppText.Get("setup.actions.checkAgain"), CheckCaptureAgainCommand)];
        linuxDriverActions = [new(AppText.Get("setup.actions.checkAgain"), CheckCaptureAgainCommand, true)];
        macPermissionActions = [new(AppText.Get("app.macPermissions.install"), installMacPermissions, true)];

        _ = CheckCaptureDriverAsync();
        setupTimer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => Update());
        setupTimer.Start();
        Update();
    }

    /// <summary>Market orders arrive encrypted, so the summary warns even when every step is done.</summary>
    [ObservableProperty] private bool ordersEncrypted;

    partial void OnOrdersEncryptedChanged(bool value) => Update();

    /// <summary>Every step is done and the client can upload.</summary>
    [ObservableProperty] private bool isReady;

    private static readonly TimeSpan HelpDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan LoginGrace = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan GameProcessCheckInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DriverRecheckInterval = TimeSpan.FromSeconds(15);

    private readonly SetupStepViewModel driverStep = new(OperatingSystemName switch
    {
        "macOS" => AppText.Phrase("setup.steps.macPermission"),
        "Linux" => AppText.Phrase("setup.steps.library"),
        _ => AppText.Phrase("setup.steps.driver")
    });
    private readonly SetupStepViewModel adaptersStep = new(AppText.Phrase("setup.steps.adapters"));
    private readonly SetupStepViewModel trafficStep = new(AppText.Phrase("setup.steps.traffic"));
    private readonly SetupStepViewModel serverStep = new(AppText.Phrase("setup.steps.server"));
    private readonly SetupStepViewModel characterStep = new(AppText.Phrase("setup.steps.character"));
    private readonly SetupStepViewModel locationStep = new(AppText.Phrase("setup.steps.location"));

    private DispatcherTimer? setupTimer;
    private bool? captureDriverReady;
    private bool isCheckingDriver;
    private DateTime lastDriverCheckUtc;
    private DateTime? listeningSinceUtc;
    private DateTime? inGameSinceUtc;
    private bool gameProcessRunning;
    private IReadOnlyList<string> trafficRouters = [];
    private bool isCheckingGameProcess;
    private DateTime lastGameProcessCheckUtc;
    private bool troubleshootingAutoOpened;
    private SetupStage setupStage = SetupStage.CheckingDriver;
    private CaptureStatus captureStatus = CaptureStatus.NotStarted;
    private IReadOnlyList<SetupStepAction>? windowsDriverActions;
    private IReadOnlyList<SetupStepAction>? linuxDriverActions;
    private IReadOnlyList<SetupStepAction>? macPermissionActions;

    private IReadOnlyList<SetupStepViewModel>? setupSteps;
    private bool isUpdatingSetup;

    public IReadOnlyList<SetupStepViewModel> SetupSteps => setupSteps ??= [driverStep, adaptersStep, trafficStep, serverStep, characterStep, locationStep];

    [ObservableProperty] private bool showReadyView;
    [ObservableProperty] private string heroTitle = AppText.Get("setup.hero.checking");
    [ObservableProperty] private string heroText = "";
    [ObservableProperty] private string heroMeta = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeroIsRadar), nameof(HeroIsIdle), nameof(HeroIsWarning), nameof(HeroIsBlocked), nameof(HeroIsZone))]
    private SetupHeroKind heroKind;

    [ObservableProperty] private bool showTroubleshooting;
    [ObservableProperty] private bool isTroubleshootingOpen;
    [ObservableProperty] private string statusTitle = AppText.Get("setup.summary.checking");
    [ObservableProperty] private string statusSubtitle = AppText.Get("setup.step", ("number", 1), ("total", 6));
    [ObservableProperty] private string statusTooltip = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusIsOk), nameof(StatusIsWaiting), nameof(StatusIsWarning), nameof(StatusIsBlocked), nameof(StatusIsIdle))]
    private SetupSummarySeverity statusSeverity = SetupSummarySeverity.Waiting;

    [ObservableProperty] private string checksPassedText = "";
    [ObservableProperty] private bool allChecksPassed;
    [ObservableProperty] private bool isLocationUnrecognized;

    public bool HeroIsRadar => HeroKind is SetupHeroKind.Waiting;
    public bool HeroIsIdle => HeroKind is SetupHeroKind.Idle;
    public bool HeroIsWarning => HeroKind is SetupHeroKind.Warning;
    public bool HeroIsBlocked => HeroKind is SetupHeroKind.Blocked;
    public bool HeroIsZone => HeroKind is SetupHeroKind.Zone;
    public bool StatusIsOk => StatusSeverity is SetupSummarySeverity.Ok;
    public bool StatusIsWaiting => StatusSeverity is SetupSummarySeverity.Waiting;
    public bool StatusIsWarning => StatusSeverity is SetupSummarySeverity.Warning;
    public bool StatusIsBlocked => StatusSeverity is SetupSummarySeverity.Blocked;
    public bool StatusIsIdle => StatusSeverity is SetupSummarySeverity.Idle;

    public string TroubleshootingTitle => AppText.Get("setup.help.title", ("system", OperatingSystemName));
    public IReadOnlyList<TroubleshootingStep> TroubleshootingSteps { get; } = CreateTroubleshootingSteps();

    private static string OperatingSystemName =>
        RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "macOS"
        : RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "Linux"
        : "Windows";

    private static string LinuxCaptureCommand =>
        $"sudo setcap cap_net_admin,cap_net_raw+eip \"{Environment.ProcessPath ?? "/path/to/AFMDataClient_Linux64"}\"";

    private static IReadOnlyList<TroubleshootingStep> CreateTroubleshootingSteps() => OperatingSystemName switch
    {
        "Linux" =>
        [
            HelpStep(1, AppText.Get("setup.help.vpn.title"), AppText.Get("setup.help.vpn.text")),
            HelpStep(2, AppText.Get("setup.help.linuxRights.title"), AppText.Get("setup.help.linuxRights.text"), LinuxCaptureCommand),
            HelpStep(3, AppText.Get("setup.help.restart.title"), AppText.Get("setup.help.restart.text")),
            HelpStep(4, AppText.Get("setup.help.stuck.title"), AppText.Get("setup.help.stuck.text"))
        ],
        "macOS" =>
        [
            HelpStep(1, AppText.Get("setup.help.macPermissions.title"), AppText.Get("setup.help.macPermissions.text")),
            HelpStep(2, AppText.Get("setup.help.macDenied.title"), AppText.Get("setup.help.macDenied.text")),
            HelpStep(3, AppText.Get("setup.help.vpn.title"), AppText.Get("setup.help.vpn.text")),
            HelpStep(4, AppText.Get("setup.help.stuck.title"), AppText.Get("setup.help.stuck.text"))
        ],
        _ =>
        [
            HelpStep(1, AppText.Get("setup.help.windowsVpn.title"), AppText.Get("setup.help.windowsVpn.text")),
            HelpStep(2, AppText.Get("setup.help.restart.title"), AppText.Get("setup.help.restart.text")),
            HelpStep(3, AppText.Get("setup.help.npcap.title"), AppText.Get("setup.help.npcap.text")),
            HelpStep(4, AppText.Get("setup.help.stuck.title"), AppText.Get("setup.help.stuck.text"))
        ]
    };

    private static TroubleshootingStep HelpStep(int number, string title, string text, string? code = null) => new($"{number}.", title, text, code);

    [RelayCommand]
    private Task CheckCaptureAgain() => CheckCaptureDriverAsync();

    private async Task CheckCaptureDriverAsync()
    {
        if (isCheckingDriver) return;
        isCheckingDriver = true;
        lastDriverCheckUtc = DateTime.UtcNow;
        try
        {
            captureDriverReady = await Task.Run(NpCapInstallationChecker.IsNpCapInstalled);
        }
        catch (Exception error)
        {
            Log.Warning(error, "Could not check the capture driver.");
            captureDriverReady = false;
        }
        finally
        {
            isCheckingDriver = false;
        }

        Update();
    }

    private void CheckGameProcess()
    {
        if (isCheckingGameProcess || DateTime.UtcNow - lastGameProcessCheckUtc < GameProcessCheckInterval) return;
        isCheckingGameProcess = true;
        lastGameProcessCheckUtc = DateTime.UtcNow;
        Task.Run(() =>
        {
            try
            {
                return GameProcessDetector.Scan();
            }
            catch (Exception error)
            {
                Log.Debug(error, "Could not list processes to look for the game.");
                return new GameProcessScan(false, []);
            }
        }).ContinueWith(task => Dispatcher.UIThread.Post(() =>
        {
            isCheckingGameProcess = false;
            gameProcessRunning = task.Result.IsGameRunning;
            trafficRouters = task.Result.TrafficRouters;
        }));
    }

    /// <summary>Recomputes every step now; it also runs once a second.</summary>
    public void Update()
    {
        if (UiDispatch.Repost(Update)) return;

        // Reading IsInGame can raise a player state change that lands back here.
        if (playerState is null || networkListener is null || isUpdatingSetup) return;
        isUpdatingSetup = true;
        try
        {
            UpdateCore();
        }
        finally
        {
            isUpdatingSetup = false;
        }
    }

    private void UpdateCore()
    {
        var now = DateTime.UtcNow;
        captureStatus = networkListener.GetCaptureStatus();
        var macBlocked = networkListener.IsMacOSCapturePermissionSetupRequired;
        if (captureStatus.IsStarted) listeningSinceUtc ??= now;

        var inGame = playerState.IsInGame;
        if (inGame) inGameSinceUtc ??= now;
        else inGameSinceUtc = null;

        var lastPacket = playerState.LastPacketTime;
        var everReceived = lastPacket != DateTime.MinValue;
        var quietSince = listeningSinceUtc ?? now;
        if (everReceived && lastPacket > quietSince) quietSince = lastPacket;
        var quietFor = now - quietSince;
        var loggingIn = inGame && now - inGameSinceUtc < LoginGrace;

        var server = playerState.AlbionServer;
        var character = playerState.PlayerName;
        var hasCharacter = !string.IsNullOrWhiteSpace(character);
        var location = playerState.Location;
        var locationUnset = location == AlbionLocations.Unset;
        var locationUnknown = location == AlbionLocations.Unknown;

        if (!inGame && captureStatus.IsStarted) CheckGameProcess();
        else if (inGame) gameProcessRunning = false;
        if (captureDriverReady == false && now - lastDriverCheckUtc >= DriverRecheckInterval) _ = CheckCaptureDriverAsync();

        // 1. Capture driver, library or permission.
        var driverReady = captureDriverReady == true && !macBlocked;
        if (macBlocked)
        {
            driverStep.Set(SetupStepState.Blocked, AppText.Phrase("setup.driver.macBlocked"),
                AppText.Get("setup.driver.macBlockedHint"),
                macPermissionActions);
        }
        else if (captureDriverReady is null)
        {
            driverStep.Set(SetupStepState.Active, AppText.Phrase("setup.driver.checking"));
        }
        else if (captureDriverReady == false)
        {
            if (OperatingSystemName == "Linux")
            {
                driverStep.Set(SetupStepState.Blocked, AppText.Phrase("setup.driver.notFound"),
                    AppText.Get("setup.driver.notFoundHint"),
                    linuxDriverActions, AppText.Get("setup.driver.eitherCommand", ("first", "sudo apt install libpcap0.8"), ("second", "sudo dnf install libpcap")));
            }
            else
            {
                driverStep.Set(SetupStepState.Blocked, AppText.Phrase("setup.driver.notInstalled"),
                    AppText.Get("setup.driver.notInstalledHint"),
                    windowsDriverActions);
            }
        }
        else
        {
            driverStep.Set(SetupStepState.Done, OperatingSystemName switch
            {
                "macOS" => AppText.Phrase("setup.driver.allowed"),
                "Linux" => AppText.Phrase("setup.driver.libpcapFound"),
                _ => AppText.Phrase("setup.driver.installed")
            });
        }

        // 2. Network adapters.
        var adaptersReady = false;
        if (!driverReady)
        {
            adaptersStep.Set(SetupStepState.Pending, AppText.Phrase("setup.adapters.later"));
        }
        else if (!captureStatus.IsStarted)
        {
            adaptersStep.Set(SetupStepState.Active, AppText.Phrase("setup.starting"));
        }
        else if (captureStatus.SelectedDeviceName is { } selected)
        {
            adaptersReady = true;
            adaptersStep.Set(SetupStepState.Done, AppText.Phrase("setup.adapters.using", ("name", selected)));
        }
        else if (captureStatus.ListeningDeviceCount > 0)
        {
            adaptersReady = true;
            adaptersStep.Set(SetupStepState.Done, AppText.Phrase("setup.adapters.listening", ("count", captureStatus.ListeningDeviceCount)));
        }
        else if (captureStatus.AvailableDeviceCount == 0)
        {
            adaptersStep.Set(SetupStepState.Warning, AppText.Phrase("setup.adapters.none"),
                AppText.Get("setup.adapters.noneHint"));
        }
        else
        {
            switch (OperatingSystemName)
            {
                case "Linux":
                    adaptersStep.Set(SetupStepState.Blocked, AppText.Phrase("setup.adapters.blocked"),
                        AppText.Get("setup.adapters.blockedLinuxHint"), newCode: LinuxCaptureCommand);
                    break;
                case "macOS":
                    adaptersStep.Set(SetupStepState.Blocked, AppText.Phrase("setup.adapters.blocked"),
                        AppText.Get("setup.adapters.blockedMacHint"));
                    break;
                default:
                    adaptersStep.Set(SetupStepState.Blocked, AppText.Phrase("setup.adapters.blocked"),
                        AppText.Get("setup.adapters.blockedWindowsHint"));
                    break;
            }
        }

        // 3. Game traffic.
        var stuck = !inGame && adaptersReady && gameProcessRunning && quietFor >= HelpDelay;
        var waitingLong = !inGame && !everReceived && quietFor >= HelpDelay;
        var routerAdvice = DescribeTrafficRouters();
        var routerNames = trafficRouters.Count > 0 ? JoinNames(trafficRouters) : null;
        if (!adaptersReady && !inGame)
        {
            trafficStep.Set(SetupStepState.Pending, UiText.None);
        }
        else if (inGame)
        {
            trafficStep.Set(SetupStepState.Done, AppText.Phrase("setup.traffic.receiving"));
        }
        else if (stuck)
        {
            trafficStep.Set(SetupStepState.Warning, AppText.Phrase("setup.traffic.nothingFor", ("time", UiFormat.Clock(quietFor))),
                routerNames is null ? AppText.Get("setup.traffic.stuckSteps") : AppText.Get("setup.traffic.stuckRouter", ("names", routerNames)));
        }
        else if (everReceived)
        {
            trafficStep.Set(SetupStepState.Active, AppText.Phrase("setup.traffic.lastPacket", ("time", UiFormat.Clock(now - lastPacket))),
                AppText.Get("setup.traffic.loginAgain"));
        }
        else if (waitingLong)
        {
            trafficStep.Set(SetupStepState.Warning, AppText.Phrase("setup.traffic.nothingFor", ("time", UiFormat.Clock(quietFor))),
                routerNames is null ? AppText.Get("setup.traffic.waitingSteps") : AppText.Get("setup.traffic.waitingRouter", ("names", routerNames)));
        }
        else
        {
            trafficStep.Set(SetupStepState.Active, AppText.Phrase("setup.traffic.waiting"), AppText.Get("setup.traffic.waitingHint"));
        }

        // 4. Server.
        if (server is not null)
        {
            serverStep.Set(inGame ? SetupStepState.Done : SetupStepState.Stale, new Phrase(AppText.Texts.Server(server.Name), server.Name));
        }
        else if (!inGame)
        {
            serverStep.Set(SetupStepState.Pending, adaptersReady ? AppText.Phrase("setup.server.later") : UiText.None);
        }
        else if (loggingIn)
        {
            serverStep.Set(SetupStepState.Active, AppText.Phrase("setup.reading"));
        }
        else
        {
            serverStep.Set(SetupStepState.Warning, AppText.Phrase("setup.server.unknown"),
                AppText.Get("setup.server.unknownHint"));
        }

        // 5. Character.
        var serverReady = server is not null;
        if (hasCharacter)
        {
            characterStep.Set(inGame ? SetupStepState.Done : SetupStepState.Stale, inGame ? character : AppText.Phrase("setup.lastSession", ("name", character)));
        }
        else if (!inGame || !serverReady)
        {
            characterStep.Set(SetupStepState.Pending, adaptersReady ? AppText.Phrase("setup.onZone") : UiText.None);
        }
        else if (loggingIn)
        {
            characterStep.Set(SetupStepState.Active, AppText.Phrase("setup.reading"));
        }
        else
        {
            characterStep.Set(SetupStepState.Active, AppText.Phrase("setup.notReadYet"),
                AppText.Get("setup.character.hint"));
        }

        // 6. Location.
        if (!locationUnset && !locationUnknown)
        {
            locationStep.Set(inGame ? SetupStepState.Done : SetupStepState.Stale,
                inGame ? location.FriendlyName : AppText.Phrase("setup.lastSession", ("name", location.FriendlyName)));
        }
        else if (!inGame || !serverReady)
        {
            locationStep.Set(SetupStepState.Pending, adaptersReady ? AppText.Phrase("setup.onZone") : UiText.None);
        }
        else if (locationUnknown)
        {
            locationStep.Set(SetupStepState.Warning, AppText.Phrase("setup.location.unknown"), AppText.Get("setup.location.unknownHint"));
        }
        else if (loggingIn)
        {
            locationStep.Set(SetupStepState.Active, AppText.Phrase("setup.reading"));
        }
        else if (!hasCharacter)
        {
            locationStep.Set(SetupStepState.Active, AppText.Phrase("setup.location.sameChange"));
        }
        else
        {
            locationStep.Set(SetupStepState.Active, AppText.Phrase("setup.notReadYet"), AppText.Get("setup.location.hint"));
        }

        setupStage = (macBlocked || captureDriverReady == false) ? SetupStage.DriverBlocked
            : captureDriverReady is null ? SetupStage.CheckingDriver
            : !captureStatus.IsStarted ? SetupStage.StartingCapture
            : !adaptersReady && !inGame ? (captureStatus.AvailableDeviceCount == 0 ? SetupStage.NoAdapters : SetupStage.AdaptersBlocked)
            : stuck ? SetupStage.Stuck
            : !inGame ? (everReceived ? SetupStage.Closed : SetupStage.Waiting)
            : !serverReady ? (loggingIn ? SetupStage.LoggingIn : SetupStage.UnknownServer)
            : !hasCharacter || locationUnset ? (loggingIn ? SetupStage.LoggingIn : SetupStage.ChangeZones)
            : SetupStage.Ready;

        var passed = 0;
        foreach (var step in SetupSteps) if (step.State == SetupStepState.Done) passed++;
        var firstOpen = SetupSteps.Count;
        for (var index = 0; index < SetupSteps.Count; index++)
        {
            if (SetupSteps[index].State != SetupStepState.Done)
            {
                firstOpen = index;
                break;
            }
        }

        AllChecksPassed = passed == SetupSteps.Count;
        ChecksPassedText = AppText.Get("setup.checks", ("passed", passed), ("total", SetupSteps.Count));
        IsLocationUnrecognized = inGame && locationUnknown;
        ShowReadyView = setupStage == SetupStage.Ready;

        UpdateHero(quietFor, now - lastPacket, character, location, routerAdvice);
        UpdateStatusSummary(firstOpen, quietFor);
        UpdateTroubleshooting(waitingLong);
        IsReady = setupStage == SetupStage.Ready;
    }

    /// <summary>Advice naming the VPNs and ping boosters found running, or null when there are none.</summary>
    private string? DescribeTrafficRouters()
    {
        if (trafficRouters.Count == 0) return null;
        var advice = AppText.Get("setup.routers.running", ("count", trafficRouters.Count), ("names", JoinNames(trafficRouters)));
        // The README's ExitLag fix, for players who want to keep it on.
        return trafficRouters.Contains("ExitLag")
            ? AppText.Texts.Sentences(advice, AppText.Get("setup.routers.exitLag"))
            : advice;
    }

    private static string JoinNames(IReadOnlyList<string> names) => names.Count == 1
        ? names[0]
        : AppText.Get("setup.routers.list", ("first", AppText.Texts.List(names.Take(names.Count - 1))), ("last", names[^1]));

    private void UpdateHero(TimeSpan quietFor, TimeSpan sinceLastPacket, string character, AlbionLocation location, string? routerAdvice)
    {
        var listening = AppText.Get("setup.hero.listening", ("time", UiFormat.Clock(quietFor)));
        (HeroKind, HeroTitle, HeroText, HeroMeta) = setupStage switch
        {
            SetupStage.DriverBlocked => (SetupHeroKind.Blocked, OperatingSystemName switch
            {
                "macOS" => AppText.Get("setup.hero.macDriver"),
                "Linux" => AppText.Get("setup.hero.linuxDriver"),
                _ => AppText.Get("setup.hero.windowsDriver")
            }, AppText.Get("setup.hero.driverText"), ""),
            SetupStage.CheckingDriver => (SetupHeroKind.Waiting, AppText.Get("setup.hero.checking"), AppText.Get("setup.hero.checkingText"), ""),
            SetupStage.StartingCapture => (SetupHeroKind.Waiting, AppText.Get("setup.hero.starting"), AppText.Get("setup.hero.startingText"), ""),
            SetupStage.NoAdapters => (SetupHeroKind.Warning, AppText.Get("setup.hero.noAdapter"),
                AppText.Get("setup.hero.noAdapterText"), ""),
            SetupStage.AdaptersBlocked => (SetupHeroKind.Blocked, AppText.Get("setup.hero.adaptersBlocked"),
                AppText.Get("setup.hero.adaptersBlockedText"), ""),
            SetupStage.Stuck => (SetupHeroKind.Warning, AppText.Get("setup.hero.stuck"),
                routerAdvice ?? AppText.Get("setup.hero.stuckText"), listening),
            SetupStage.Closed => (SetupHeroKind.Idle, AppText.Get("setup.hero.closed"),
                !string.IsNullOrWhiteSpace(character) && location != AlbionLocations.Unset && location != AlbionLocations.Unknown
                    ? AppText.Get("setup.hero.closedText", ("character", character), ("location", location.FriendlyName))
                    : AppText.Get("setup.traffic.loginAgain"),
                AppText.Get("setup.traffic.lastPacket", ("time", UiFormat.Clock(sinceLastPacket)))),
            SetupStage.Waiting when quietFor >= HelpDelay => (SetupHeroKind.Waiting, AppText.Get("setup.hero.stillWaiting"),
                routerAdvice ?? AppText.Get("setup.hero.stillWaitingText"), listening),
            SetupStage.Waiting => (SetupHeroKind.Waiting, AppText.Get("setup.hero.waiting"),
                AppText.Get("setup.hero.waitingText"),
                $"{listening}  ·  {AppText.Get("setup.hero.helpSoon")}"),
            SetupStage.LoggingIn => (SetupHeroKind.Waiting, AppText.Get("setup.hero.loggingIn"), AppText.Get("setup.hero.loggingInText"), ""),
            SetupStage.UnknownServer => (SetupHeroKind.Warning, AppText.Get("setup.hero.unknownServer"),
                AppText.Get("setup.hero.unknownServerText"), ""),
            SetupStage.ChangeZones => (SetupHeroKind.Zone, AppText.Get("setup.hero.changeZones"),
                AppText.Get("setup.hero.changeZonesText"), ""),
            _ => (SetupHeroKind.Idle, "", "", "")
        };
    }

    private void UpdateStatusSummary(int firstOpen, TimeSpan quietFor)
    {
        var step = AppText.Get("setup.step", ("number", Math.Min(firstOpen + 1, SetupSteps.Count)), ("total", SetupSteps.Count));
        (StatusSeverity, StatusTitle, StatusSubtitle) = setupStage switch
        {
            SetupStage.DriverBlocked => (SetupSummarySeverity.Blocked, AppText.Get("setup.summary.notSetUp"), step),
            SetupStage.CheckingDriver => (SetupSummarySeverity.Waiting, AppText.Get("setup.summary.checking"), step),
            SetupStage.StartingCapture => (SetupSummarySeverity.Waiting, AppText.Get("setup.summary.starting"), step),
            SetupStage.NoAdapters => (SetupSummarySeverity.Warning, AppText.Get("setup.summary.noAdapter"), step),
            SetupStage.AdaptersBlocked => (SetupSummarySeverity.Blocked, AppText.Get("setup.summary.adaptersBlocked"), step),
            SetupStage.Waiting => (quietFor >= HelpDelay ? SetupSummarySeverity.Warning : SetupSummarySeverity.Waiting, AppText.Get("setup.summary.waiting"), step),
            SetupStage.Stuck => (SetupSummarySeverity.Warning, AppText.Get("setup.summary.noTraffic"), step),
            SetupStage.Closed => (SetupSummarySeverity.Idle, AppText.Get("setup.summary.closed"), AppText.Get("setup.summary.closedText")),
            SetupStage.LoggingIn => (SetupSummarySeverity.Waiting, AppText.Get("setup.summary.loggingIn"), step),
            SetupStage.UnknownServer => (SetupSummarySeverity.Warning, AppText.Get("setup.server.unknown"), step),
            SetupStage.ChangeZones => (SetupSummarySeverity.Warning, AppText.Get("setup.summary.changeZones"), step),
            _ when OrdersEncrypted => (SetupSummarySeverity.Warning, AppText.Get("setup.summary.encrypted"), AppText.Get("setup.summary.encryptedText")),
            _ when IsLocationUnrecognized => (SetupSummarySeverity.Warning, AppText.Get("setup.location.unknown"), ChecksPassedText),
            _ => (SetupSummarySeverity.Ok, AppText.Get("setup.summary.ready"), ChecksPassedText)
        };

        var open = firstOpen < SetupSteps.Count ? SetupSteps[firstOpen] : null;
        StatusTooltip = setupStage == SetupStage.Ready
            ? OrdersEncrypted ? AppText.Get("setup.summary.encryptedHint") : AppText.Get("setup.summary.readyHint")
            : open is { HasHint: true } ? open.Hint : HeroText;
    }

    private void UpdateTroubleshooting(bool waitingLong)
    {
        ShowTroubleshooting = setupStage is SetupStage.Waiting or SetupStage.Stuck or SetupStage.Closed or SetupStage.UnknownServer
            or SetupStage.ChangeZones or SetupStage.NoAdapters or SetupStage.AdaptersBlocked;

        // Opens once per quiet stretch; the user can close it again.
        var needsHelp = setupStage == SetupStage.Stuck || (setupStage == SetupStage.Waiting && waitingLong);
        if (needsHelp && !troubleshootingAutoOpened)
        {
            troubleshootingAutoOpened = true;
            IsTroubleshootingOpen = true;
        }
        else if (setupStage is SetupStage.Ready or SetupStage.LoggingIn)
        {
            troubleshootingAutoOpened = false;
            IsTroubleshootingOpen = false;
        }
    }

    /// <summary>The checks and game state for Copy diagnostics, in English and without the character's name.</summary>
    public void AppendDiagnostics(StringBuilder text, string indent)
    {
        foreach (var step in SetupSteps)
        {
            var value = step.State == SetupStepState.Pending ? "not detected" : step.EnglishValue;
            // Diagnostics get pasted in public channels, so leave the character name out.
            if (step == characterStep && step.IsChecked) value = step.IsStale ? "detected (last session)" : "detected";
            text.AppendLine($"{indent}{step.EnglishLabel}: {value}");
        }

        text.AppendLine($"{indent}Game process: {(playerState.IsInGame ? "sending traffic" : gameProcessRunning ? "running" : "not detected")}");
    }
}
