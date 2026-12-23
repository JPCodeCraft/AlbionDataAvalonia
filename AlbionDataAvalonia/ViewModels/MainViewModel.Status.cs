using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Ui;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using System;
using System.Threading.Tasks;

namespace AlbionDataAvalonia.ViewModels;

// The upload line under the setup checklist and Copy diagnostics, which reports the checklist with the uploads.
public partial class MainViewModel
{
    public SetupStatusViewModel Setup { get; } = new();

    [ObservableProperty] private string uploadStatusText = AppText.Get("dashboard.startLater");
    [ObservableProperty] private bool isUploading;
    [ObservableProperty] private string copyDiagnosticsLabel = AppText.Get("dashboard.copyDiagnostics");
    [ObservableProperty] private bool isDiagnosticsEnabled;

    [RelayCommand]
    private void OpenDiscord() => SystemLauncher.TryOpenUrl(SystemLauncher.AfmDiscordUrl);

    private void UpdateUploadStatus()
    {
        IsUploading = UploadQueueSize > 0 || RunningTasksCount > 0;
        UploadStatusText = IsUploading
            ? AppText.Get("dashboard.uploading", ("running", RunningTasksCount), ("waiting", UploadQueueSize))
            : Setup.IsReady ? AppText.Get("dashboard.idle") : AppText.Get("dashboard.startLater");
    }

    [RelayCommand]
    private async Task CopyDiagnostics()
    {
        var copied = false;
        if (_clipboard is not null && _diagnosticsReport is not null)
        {
            CopyDiagnosticsLabel = AppText.Get("dashboard.copying");
            try
            {
                copied = await _clipboard.SetTextAsync(await _diagnosticsReport.BuildAsync(Setup));
            }
            catch (Exception error)
            {
                Log.Error(error, "Could not build the diagnostics report.");
            }
        }

        CopyDiagnosticsLabel = copied ? AppText.Get("dashboard.copied") : AppText.Get("dashboard.copyFailed");
        await Task.Delay(TimeSpan.FromSeconds(2));
        CopyDiagnosticsLabel = AppText.Get("dashboard.copyDiagnostics");
    }
}
