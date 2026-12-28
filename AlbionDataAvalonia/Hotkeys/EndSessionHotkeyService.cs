using AlbionDataAvalonia.Settings;
using AlbionDataAvalonia.Ui;
using AlbionDataAvalonia.ViewModels;
using Serilog;
using System;

namespace AlbionDataAvalonia.Hotkeys;

/// <summary>Ends the session with the hotkey chosen in Settings › Trackers, from inside the game, and plays a short sound.</summary>
public sealed class EndSessionHotkeyService
{
    private readonly UserSettings settings;
    private readonly ActivityViewModel activity;
    private SystemHotkey? registered;
    private bool started;
    private bool paused;

    public EndSessionHotkeyService(SettingsManager settings, ActivityViewModel activity)
    {
        this.settings = settings.UserSettings;
        this.activity = activity;
    }

    /// <summary>The system refused the chosen hotkey.</summary>
    public bool IsUnavailable { get; private set; }

    public event Action? Changed;

    public void Start()
    {
        started = true;
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(UserSettings.EndSessionHotkey)) Register();
        };
        Register();
    }

    /// <summary>Lets go of the hotkey while the player chooses another, so pressing the same keys again doesn't end the session.</summary>
    public void Pause(bool pause)
    {
        if (paused == pause) return;
        paused = pause;
        Register();
    }

    private void Register()
    {
        if (!started) return;
        registered?.Dispose();
        registered = null;
        var hotkey = paused ? null : settings.EndSessionHotkey;
        if (hotkey is not null) registered = SystemHotkey.TryRegister(hotkey, OnPressed);
        IsUnavailable = hotkey is not null && registered is null;
        if (IsUnavailable) Log.Warning("The End session hotkey {Hotkey} is not available. Another program may already use it.", hotkey);
        Changed?.Invoke();
    }

    private void OnPressed()
    {
        if (UiDispatch.Repost(OnPressed) || App.IsShuttingDown || !activity.EndSessionWithoutAsking()) return;
        Log.Information("Session ended with the hotkey");
        SessionEndedSound.Play();
    }
}
