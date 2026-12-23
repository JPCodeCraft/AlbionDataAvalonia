using AlbionDataAvalonia.Views;
using CommunityToolkit.Mvvm.Input;
using System;

namespace AlbionDataAvalonia.ViewModels;

public partial class ActivityViewModel
{
    private ActivityStreamerWindowService? streamerWindow;

    public bool CanOpenStreamerWindow => streamerWindow is not null;
    public string StreamerWindowButtonText => streamerWindow?.ButtonText ?? "";
    public bool IsStreamerWindowOpen => streamerWindow?.OpenCount > 0;

    private void AttachStreamerWindow(ActivityStreamerWindowService? service)
    {
        if (service is null) return;
        streamerWindow = service;
        service.Changed += OnStreamerWindowsChanged;
    }

    private void OnStreamerWindowsChanged(object? sender, EventArgs args)
    {
        OnPropertyChanged(nameof(StreamerWindowButtonText));
        OnPropertyChanged(nameof(IsStreamerWindowOpen));
    }

    [RelayCommand] private void ToggleStreamerWindow() => streamerWindow?.ToggleAll();

    private void DisposeStreamerWindow()
    {
        if (streamerWindow is not null) streamerWindow.Changed -= OnStreamerWindowsChanged;
    }
}
