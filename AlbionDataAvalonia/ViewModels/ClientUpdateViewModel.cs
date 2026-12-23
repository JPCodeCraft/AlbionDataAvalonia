using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Ui;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Threading.Tasks;

namespace AlbionDataAvalonia.ViewModels;

/// <summary>
/// The Update now notice above the page, in the tray menu and in Settings › About. Updates download in the background and
/// never install while the client runs: the player clicks Update now, or the update installs on the next start.
/// </summary>
public partial class ClientUpdateViewModel : ViewModelBase
{
    [ObservableProperty]
    private bool isReady;

    [ObservableProperty]
    private string readyMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InstallButtonText))]
    private bool isInstalling;

    public string InstallButtonText => IsInstalling ? AppText.Get("app.update.updating") : AppText.Get("app.update.updateNow");

    public ClientUpdateViewModel()
    {
        ClientUpdater.ReadyUpdateChanged += OnReadyUpdateChanged;
        Refresh();
    }

    private void OnReadyUpdateChanged()
    {
        if (UiDispatch.Repost(OnReadyUpdateChanged)) return;
        Refresh();
    }

    private void Refresh()
    {
        var ready = ClientUpdater.ReadyUpdate;
        IsReady = ready is not null;
        ReadyMessage = ready is null
            ? string.Empty
            : AppText.Get("app.update.readyMessage", ("version", ready.Version));
    }

    [RelayCommand]
    private async Task InstallAsync()
    {
        IsInstalling = true;
        try
        {
            // Returns only when nothing was installed; otherwise the client closes and the installer opens the new version.
            await ClientUpdater.InstallReadyUpdateAsync();
        }
        finally
        {
            IsInstalling = false;
        }
    }
}
