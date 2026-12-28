namespace AlbionDataAvalonia.Settings;

using AlbionDataAvalonia.Hotkeys;
using Serilog;
using Serilog.Events;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

public enum StartupWindowMode
{
    ShowMainWindow,
    MinimizedToTaskbar,
    HiddenToTray
}

public class UserSettings : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    private bool _startHidden = true;
    public bool StartHidden
    {
        get => _startHidden;
        set
        {
            if (_startHidden != value)
            {
                _startHidden = value;
                if (value)
                {
                    StartupWindowMode = StartupWindowMode.HiddenToTray;
                }
                else if (StartupWindowMode == StartupWindowMode.HiddenToTray)
                {
                    StartupWindowMode = StartupWindowMode.ShowMainWindow;
                }

                OnPropertyChanged(nameof(StartHidden));
                Log.Information("Start hidden set to {StartHidden}", _startHidden);
            }
        }
    }

    private bool startWithWindows = true;
    public bool StartWithWindows
    {
        get => startWithWindows;
        set
        {
            if (startWithWindows != value)
            {
                startWithWindows = value;
                OnPropertyChanged(nameof(StartWithWindows));
                Log.Information("Start with Windows set to {StartWithWindows}", startWithWindows);
            }
        }
    }

    private bool minimizeButtonMinimizesToTray = false;
    public bool MinimizeButtonMinimizesToTray
    {
        get => minimizeButtonMinimizesToTray;
        set
        {
            if (minimizeButtonMinimizesToTray != value)
            {
                minimizeButtonMinimizesToTray = value;
                OnPropertyChanged(nameof(MinimizeButtonMinimizesToTray));
                Log.Information("Minimize button minimizes to tray set to {MinimizeButtonMinimizesToTray}", minimizeButtonMinimizesToTray);
            }
        }
    }

    private StartupWindowMode startupWindowMode = StartupWindowMode.ShowMainWindow;
    public StartupWindowMode StartupWindowMode
    {
        get => startupWindowMode;
        set
        {
            if (startupWindowMode != value)
            {
                startupWindowMode = value;
                var nextStartHidden = startupWindowMode == StartupWindowMode.HiddenToTray;
                if (_startHidden != nextStartHidden)
                {
                    _startHidden = nextStartHidden;
                    OnPropertyChanged(nameof(StartHidden));
                }

                OnPropertyChanged(nameof(StartupWindowMode));
                Log.Information("Startup window mode set to {StartupWindowMode}", startupWindowMode);
            }
        }
    }

    private bool shutDownOnClose = false;
    public bool ShutDownOnClose
    {
        get => shutDownOnClose;
        set
        {
            if (shutDownOnClose != value)
            {
                shutDownOnClose = value;
                OnPropertyChanged(nameof(ShutDownOnClose));
                Log.Information("Shut down on close set to {ShutDownOnClose}", shutDownOnClose);
            }
        }
    }

    private bool joinBetaProgram = false;
    public bool JoinBetaProgram
    {
        get => joinBetaProgram;
        set
        {
            if (joinBetaProgram != value)
            {
                joinBetaProgram = value;
                OnPropertyChanged(nameof(JoinBetaProgram));
                Log.Information("Join beta program set to {JoinBetaProgram}", joinBetaProgram);
            }
        }
    }

    private int _desiredThreadCount = 1;
    public int DesiredThreadCount
    {
        get => _desiredThreadCount;
        set
        {
            if (_desiredThreadCount != value)
            {
                _desiredThreadCount = value;
                if (_desiredThreadCount > MaxThreadCount)
                {
                    _desiredThreadCount = MaxThreadCount;
                }
                else if (_desiredThreadCount < 1)
                {
                    _desiredThreadCount = 1;
                }
                OnPropertyChanged(nameof(DesiredThreadCount));
                Log.Information("Desired thread count set to {DesiredThreadCount}", _desiredThreadCount);
            }
        }
    }

    public int MaxThreadCount => Environment.ProcessorCount;

    private int maxLogCount = 1000;
    public int MaxLogCount
    {
        get => maxLogCount;
        set
        {
            if (maxLogCount != value)
            {
                maxLogCount = value;
                OnPropertyChanged(nameof(MaxLogCount));
                Log.Information("Max log count set to {MaxLogCount}", maxLogCount);
            }
        }
    }

    private int tradesToShow = 1000;
    public int TradesToShow
    {
        get => tradesToShow;
        set
        {
            if (tradesToShow != value)
            {
                tradesToShow = value;
                OnPropertyChanged(nameof(TradesToShow));
                Log.Information("Trades to show set to {TradesToShow}", tradesToShow);
            }
        }
    }

    private bool uploadToAfmOnly;
    public bool UploadToAfmOnly
    {
        get => uploadToAfmOnly;
        set
        {
            if (uploadToAfmOnly == value) return;
            uploadToAfmOnly = value;
            OnPropertyChanged(nameof(UploadToAfmOnly));
            Log.Information("Private Mode set to {Enabled}", value);
        }
    }

    private bool contributeToPublic;
    public bool ContributeToPublic
    {
        get => contributeToPublic;
        set
        {
            if (contributeToPublic == value) return;
            contributeToPublic = value;
            OnPropertyChanged(nameof(ContributeToPublic));
            Log.Information("Share with Other AFM Users set to {Enabled}", value);
        }
    }

    private bool shareWithFriends;
    public bool ShareWithFriends
    {
        get => shareWithFriends;
        set
        {
            if (shareWithFriends == value) return;
            shareWithFriends = value;
            OnPropertyChanged(nameof(ShareWithFriends));
            Log.Information("Share with Friends set to {Enabled}", value);
        }
    }

    private bool uploadSpecsToAfm = true;
    public bool UploadSpecsToAfm
    {
        get => uploadSpecsToAfm;
        set
        {
            if (uploadSpecsToAfm != value)
            {
                uploadSpecsToAfm = value;
                OnPropertyChanged(nameof(UploadSpecsToAfm));
                Log.Information("Upload specs to AFM set to {UploadSpecsToAfm}", uploadSpecsToAfm);
            }
        }
    }

    private bool afmIslandTrackerEnabled = true;
    public bool AfmIslandTrackerEnabled
    {
        get => afmIslandTrackerEnabled;
        set
        {
            if (afmIslandTrackerEnabled != value)
            {
                afmIslandTrackerEnabled = value;
                OnPropertyChanged(nameof(AfmIslandTrackerEnabled));
                Log.Information("AFM island tracker enabled set to {AfmIslandTrackerEnabled}", afmIslandTrackerEnabled);
            }
        }
    }

    private bool activityRecordingEnabled = true;
    public bool ActivityRecordingEnabled
    {
        get => activityRecordingEnabled;
        set
        {
            if (activityRecordingEnabled == value) return;
            activityRecordingEnabled = value;
            OnPropertyChanged(nameof(ActivityRecordingEnabled));
            Log.Information("Activity recording enabled set to {ActivityRecordingEnabled}", activityRecordingEnabled);
        }
    }

    // Ends the session from inside the game; none until the player chooses one.
    private Hotkey? endSessionHotkey;
    public Hotkey? EndSessionHotkey
    {
        get => endSessionHotkey;
        set
        {
            if (endSessionHotkey == value) return;
            endSessionHotkey = value;
            OnPropertyChanged(nameof(EndSessionHotkey));
            Log.Information("End session hotkey set to {Hotkey}", value?.ToString() ?? "none");
        }
    }

    // Loot is valued at the Black Market EMV when there is one (0), or at the Royal EMV that in-game chests show (1).
    private int lootEmvIndex;
    public int LootEmvIndex
    {
        get => lootEmvIndex;
        set
        {
            value = Math.Clamp(value, 0, 1);
            if (lootEmvIndex == value) return;
            lootEmvIndex = value;
            OnPropertyChanged(nameof(LootEmvIndex));
            Log.Information("Loot value set to {LootEmv}", value == 1 ? "Royal EMV" : "Black Market EMV");
        }
    }

    // The language of the app's texts by its code; empty follows the computer. Shows after a restart.
    private string language = "";
    public string Language
    {
        get => language;
        set
        {
            value ??= "";
            if (language == value) return;
            language = value;
            OnPropertyChanged(nameof(Language));
            Log.Information("Language set to {Language}", value.Length == 0 ? "the computer's" : value);
        }
    }

    // The language of item, mob and spell names by its code; empty follows the app's. Shows after a restart.
    private string itemNamesLanguage = "";
    public string ItemNamesLanguage
    {
        get => itemNamesLanguage;
        set
        {
            value ??= "";
            if (itemNamesLanguage == value) return;
            itemNamesLanguage = value;
            OnPropertyChanged(nameof(ItemNamesLanguage));
            Log.Information("Item names language set to {Language}", value.Length == 0 ? "the app's" : value);
        }
    }

    // The player has seen that the app follows the computer's language and where to change it.
    private bool languageNoteSeen;
    public bool LanguageNoteSeen
    {
        get => languageNoteSeen;
        set
        {
            if (languageNoteSeen == value) return;
            languageNoteSeen = value;
            OnPropertyChanged(nameof(LanguageNoteSeen));
        }
    }

    // The player chose Not now on the Main tab's sign-in card. It comes back after they have signed in and out again.
    private bool signInCardHidden;
    public bool SignInCardHidden
    {
        get => signInCardHidden;
        set
        {
            if (signInCardHidden == value) return;
            signInCardHidden = value;
            OnPropertyChanged(nameof(SignInCardHidden));
        }
    }

    // The language the streamer views' own labels are saved in. Empty is English, from before there were others.
    private string streamerLabelLanguage = "";
    public string StreamerLabelLanguage
    {
        get => streamerLabelLanguage;
        set
        {
            value ??= "";
            if (streamerLabelLanguage == value) return;
            streamerLabelLanguage = value;
            OnPropertyChanged(nameof(StreamerLabelLanguage));
        }
    }

    // Decimals of short numbers such as silver, fame and damage: 11.3M with one, 11.25M with two, 11.254M with three.
    private int numberDecimals = 1;
    public int NumberDecimals
    {
        get => numberDecimals;
        set
        {
            var clamped = Math.Clamp(value, 1, 3);
            if (numberDecimals == clamped) return;
            numberDecimals = clamped;
            OnPropertyChanged(nameof(NumberDecimals));
            Log.Information("Decimals in short numbers set to {NumberDecimals}", numberDecimals);
        }
    }

    // The streamer windows, by number: one at first, up to three. A change inside a view counts as a change here, so it is saved.
    private IReadOnlyList<StreamerViewSettings> streamerViews;
    public IReadOnlyList<StreamerViewSettings> StreamerViews
    {
        get => streamerViews;
        [MemberNotNull(nameof(streamerViews))]
        set
        {
            foreach (var view in streamerViews ?? []) view.PropertyChanged -= OnStreamerViewChanged;
            streamerViews = StreamerViewSettings.Normalize(value);
            foreach (var view in streamerViews) view.PropertyChanged += OnStreamerViewChanged;
            OnPropertyChanged(nameof(StreamerViews));
        }
    }

    public UserSettings() => StreamerViews = [new()];

    private void OnStreamerViewChanged(object? sender, PropertyChangedEventArgs args)
    {
        OnPropertyChanged(nameof(StreamerViews));
        if (args.PropertyName is not (nameof(StreamerViewSettings.WindowPlacement) or nameof(StreamerViewSettings.Label)))
            Log.Information("Streamer view {View}: {Setting} changed", (sender as StreamerViewSettings)?.Id, args.PropertyName);
    }

    // Where the main window was last closed; none opens it at the default spot.
    private WindowPlacement? mainWindowPlacement;
    public WindowPlacement? MainWindowPlacement
    {
        get => mainWindowPlacement;
        set
        {
            if (mainWindowPlacement == value) return;
            mainWindowPlacement = value;
            OnPropertyChanged(nameof(MainWindowPlacement));
        }
    }

    private bool meterWindowOpen;
    // Remembered so the damage meter window reopens on the next start; quitting the app keeps it set.
    public bool MeterWindowOpen
    {
        get => meterWindowOpen;
        set
        {
            if (meterWindowOpen == value) return;
            meterWindowOpen = value;
            OnPropertyChanged(nameof(MeterWindowOpen));
        }
    }

    private WindowPlacement? meterWindowPlacement;
    public WindowPlacement? MeterWindowPlacement
    {
        get => meterWindowPlacement;
        set
        {
            if (meterWindowPlacement == value) return;
            meterWindowPlacement = value;
            OnPropertyChanged(nameof(MeterWindowPlacement));
        }
    }

    // The damage meter window lists everyone (large) or the top five and you (compact).
    private bool meterWindowCompact;
    public bool MeterWindowCompact
    {
        get => meterWindowCompact;
        set
        {
            if (meterWindowCompact == value) return;
            meterWindowCompact = value;
            OnPropertyChanged(nameof(MeterWindowCompact));
        }
    }

    private bool mapWindowOpen;
    // Remembered so the map window reopens on the next start; quitting the app keeps it set.
    public bool MapWindowOpen
    {
        get => mapWindowOpen;
        set
        {
            if (mapWindowOpen == value) return;
            mapWindowOpen = value;
            OnPropertyChanged(nameof(MapWindowOpen));
        }
    }

    private WindowPlacement? mapWindowPlacement;
    public WindowPlacement? MapWindowPlacement
    {
        get => mapWindowPlacement;
        set
        {
            if (mapWindowPlacement == value) return;
            mapWindowPlacement = value;
            OnPropertyChanged(nameof(MapWindowPlacement));
        }
    }

    // The map shows the party's events too, not only the character's own; the path is always the character's.
    private bool mapPartyEvents;
    public bool MapPartyEvents
    {
        get => mapPartyEvents;
        set
        {
            if (mapPartyEvents == value) return;
            mapPartyEvents = value;
            OnPropertyChanged(nameof(MapPartyEvents));
            Log.Information("Map party events set to {MapPartyEvents}", mapPartyEvents);
        }
    }

    // How long the live map keeps showing your path and events; 0 keeps them for the whole visit.
    private int mapFadeMinutes = 5;
    public int MapFadeMinutes
    {
        get => mapFadeMinutes;
        set
        {
            var clamped = Math.Clamp(value, 0, 120);
            if (mapFadeMinutes == clamped) return;
            mapFadeMinutes = clamped;
            OnPropertyChanged(nameof(MapFadeMinutes));
            Log.Information("Map fade set to {MapFadeMinutes} minutes", mapFadeMinutes);
        }
    }

    // How many times faster than in game the history map replays a visit.
    private int mapReplaySpeed = 2;
    public int MapReplaySpeed
    {
        get => mapReplaySpeed;
        set
        {
            var clamped = Math.Clamp(value, 1, 64);
            if (mapReplaySpeed == clamped) return;
            mapReplaySpeed = clamped;
            OnPropertyChanged(nameof(MapReplaySpeed));
            Log.Information("Map replay speed set to {MapReplaySpeed}x", mapReplaySpeed);
        }
    }

    private bool disableAwakeningItemsTracker;
    public bool DisableAwakeningItemsTracker
    {
        get => disableAwakeningItemsTracker;
        set
        {
            if (disableAwakeningItemsTracker != value)
            {
                disableAwakeningItemsTracker = value;
                OnPropertyChanged(nameof(DisableAwakeningItemsTracker));
                Log.Information(
                    "Disable awakening items tracker set to {DisableAwakeningItemsTracker}",
                    disableAwakeningItemsTracker);
            }
        }
    }

    private LogEventLevel logLevel = LogEventLevel.Information;
    public LogEventLevel LogLevel
    {
        get => logLevel;
        set
        {
            if (logLevel != value)
            {
                logLevel = value;
                Log.Information("Log level set to {LogLevel}", logLevel);
                OnPropertyChanged(nameof(LogLevel));
                OnPropertyChanged(nameof(LogLevelIndex));
            }
        }
    }

    public int LogLevelIndex
    {
        get => (int)logLevel;
        set
        {
            var clamped = Math.Clamp(value, 0, 5);
            var nextLevel = (LogEventLevel)clamped;
            if (logLevel != nextLevel)
            {
                LogLevel = nextLevel;
            }
        }
    }

    protected virtual void OnPropertyChanged(string propertyName)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public void UpdateFrom(UserSettings newSettings)
    {
        var properties = typeof(UserSettings).GetProperties();
        foreach (var property in properties)
        {
            if (property.CanWrite)
            {
                var value = property.GetValue(newSettings);
                property.SetValue(this, value);
            }
        }
    }
}
