using AlbionDataAvalonia.Hotkeys;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;

namespace AlbionDataAvalonia.ViewModels;

/// <summary>The End session hotkey in Settings › Trackers: the chosen keys, and what the player needs to know about them.</summary>
public sealed partial class EndSessionHotkeyViewModel : ViewModelBase
{
    private readonly UserSettings settings;
    private readonly EndSessionHotkeyService? service;

    // The button waits for the player to press the new keys.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Text), nameof(CanRemove))]
    private bool isRecording;

    public EndSessionHotkeyViewModel(UserSettings settings, EndSessionHotkeyService? service)
    {
        this.settings = settings;
        this.service = service;
        settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(UserSettings.EndSessionHotkey)) return;
            OnPropertyChanged(nameof(Hotkey));
            OnPropertyChanged(nameof(CanRemove));
        };
        if (service is not null) service.Changed += () => OnPropertyChanged(nameof(Text));
    }

    public Hotkey? Hotkey
    {
        get => settings.EndSessionHotkey;
        set => settings.EndSessionHotkey = value;
    }

    public bool CanRemove => Hotkey is not null && !IsRecording;

    public string Text => this switch
    {
        { IsRecording: true } => AppText.Get(OperatingSystem.IsMacOS() ? "settings.trackers.activity.hotkeyKeysMac" : "settings.trackers.activity.hotkeyKeys"),
        { service.IsUnavailable: true } => AppText.Get("settings.trackers.activity.hotkeyUnavailable", ("keys", $"{Hotkey}")),
        _ when X11Hotkey.IsWayland => $"{AppText.Get("settings.trackers.activity.hotkeyHint")}\n{AppText.Get("settings.trackers.activity.hotkeyWayland")}",
        _ => AppText.Get("settings.trackers.activity.hotkeyHint")
    };

    partial void OnIsRecordingChanged(bool value) => service?.Pause(value);

    [RelayCommand]
    private void Remove() => Hotkey = null;
}
