using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Views;
using CommunityToolkit.Mvvm.Input;
using System;

namespace AlbionDataAvalonia.ViewModels;

public partial class ActivityViewModel
{
    private ActivityMeterWindowService? meterWindow;

    public bool CanOpenMeterWindow => meterWindow is not null;
    public string MeterWindowButtonText => meterWindow?.ButtonText ?? "";
    public bool IsMeterWindowOpen => meterWindow?.IsOpen == true;
    // The meter card's own button: it pops the meter out, or closes the window it is in.
    public string MeterPopOutText => meterWindow?.IsOpen == true ? AppText.Get("activity.windows.close") : AppText.Get("activity.windows.popOut");

    private void AttachMeterWindow(ActivityMeterWindowService? service)
    {
        if (service is null) return;
        meterWindow = service;
        service.IsOpenChanged += OnMeterWindowOpenChanged;
    }

    private void OnMeterWindowOpenChanged(object? sender, EventArgs args)
    {
        OnPropertyChanged(nameof(MeterWindowButtonText));
        OnPropertyChanged(nameof(IsMeterWindowOpen));
        OnPropertyChanged(nameof(MeterPopOutText));
    }

    [RelayCommand] private void ToggleMeterWindow() => meterWindow?.Toggle();

    private void DisposeMeterWindow()
    {
        if (meterWindow is not null) meterWindow.IsOpenChanged -= OnMeterWindowOpenChanged;
    }
}
