using AFMDataClient.Core.Localization;
using AlbionDataAvalonia.DB;
using AlbionDataAvalonia.Localization;
using AlbionDataAvalonia.Ui;
using AlbionDataAvalonia.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AlbionDataAvalonia.ViewModels;

/// <param name="label">The name on its own line.</param>
/// <param name="nameInSentence">The name inside "Removes all records from trades, mail records."</param>
public sealed partial class DataCleanupRowViewModel(DataCleanupType type, string label, string nameInSentence) : ObservableObject
{
    public DataCleanupType Type { get; } = type;
    public string Label { get; } = label;
    public string NameInSentence { get; } = nameInSentence;
    public bool IsActivity => Type == DataCleanupType.Activity;
    public long Bytes { get; set; }
    public long Rows { get; set; }

    [ObservableProperty] private bool isSelected;
    [ObservableProperty] private string sizeText = UiText.None;
    [ObservableProperty] private string countText = "";
}

/// <summary>A legend entry; a null kind is the rest of the database.</summary>
public sealed record StorageLegendItem(string Label, string SizeText, DataCleanupType? Kind);

public partial class SettingsViewModel
{
    public const int DataTabIndex = 4;

    private readonly DataCleanupService? dataCleanup;
    private CancellationTokenSource cleanupPreviewCancellation = new();
    private DataStorageSummary? storage;

    public IReadOnlyList<DataCleanupRowViewModel> CleanupRows { get; } =
    [
        new(DataCleanupType.Activity, AppText.Get("settings.data.types.activity"), AppText.Get("settings.data.typesInSentence.activity")),
        new(DataCleanupType.Trades, AppText.Get("settings.data.types.trades"), AppText.Get("settings.data.typesInSentence.trades")),
        new(DataCleanupType.Mails, AppText.Get("settings.data.types.mails"), AppText.Get("settings.data.typesInSentence.mails")),
        new(DataCleanupType.AwakenedItems, AppText.Get("settings.data.types.awakenedItems"), AppText.Get("settings.data.typesInSentence.awakenedItems"))
    ];

    // Zero days means everything; the open activity session is still kept.
    public IReadOnlyList<Option<int>> CleanupAgeOptions { get; } =
        [new(30, AppText.Get("settings.data.ages.days30")), new(90, AppText.Get("settings.data.ages.days90")),
         new(180, AppText.Get("settings.data.ages.months6")), new(365, AppText.Get("settings.data.ages.year1")),
         new(0, AppText.Get("settings.data.ages.everything"))];

    [ObservableProperty] private int selectedCleanupAgeIndex = 1;
    [ObservableProperty] private bool removeOutsidePartyLoot;
    [ObservableProperty] private bool compactAfterCleanup = true;
    [ObservableProperty] private bool isMeasuringStorage;
    [ObservableProperty] private string databaseSizeText = AppText.Get("settings.data.storage.measuring");
    [ObservableProperty] private string storageNoteText = "";
    [ObservableProperty] private IReadOnlyList<StorageSegment> storageSegments = [];
    [ObservableProperty] private IReadOnlyList<StorageLegendItem> storageLegend = [];
    [ObservableProperty] private string cleanupPreviewText = AppText.Get("settings.data.cleanup.select");
    [ObservableProperty] private string cleanupStatusText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeleteData))]
    private DataCleanupPreview? cleanupPreview;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanDeleteData))]
    private bool isCleanupBusy;

    public bool CanDeleteData => CleanupPreview?.HasData == true && !IsCleanupBusy;
    public bool ShowPartyLootOption => CleanupRows[0].IsSelected;

    private void InitializeCleanup()
    {
        foreach (var row in CleanupRows)
        {
            row.PropertyChanged += OnCleanupRowPropertyChanged;
        }
    }

    private void OnCleanupRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DataCleanupRowViewModel.IsSelected)) return;
        OnPropertyChanged(nameof(ShowPartyLootOption));
        _ = UpdateCleanupPreviewAsync();
    }

    partial void OnSelectedCleanupAgeIndexChanged(int value) => _ = UpdateCleanupPreviewAsync();
    partial void OnRemoveOutsidePartyLootChanged(bool value) => _ = UpdateCleanupPreviewAsync();
    partial void OnCompactAfterCleanupChanged(bool value) => UpdateCleanupPreviewText();

    [RelayCommand]
    private Task RefreshStorage() => RefreshStorageAsync();

    public async Task RefreshStorageAsync()
    {
        if (dataCleanup is null || IsMeasuringStorage) return;
        IsMeasuringStorage = true;
        try
        {
            storage = await dataCleanup.GetStorageAsync();
            foreach (var row in CleanupRows)
            {
                var measured = storage.Rows.First(item => item.Type == row.Type);
                row.Bytes = measured.Bytes;
                row.Rows = measured.Rows;
                row.SizeText = UiFormat.Bytes(measured.Bytes);
                row.CountText = measured.Type switch
                {
                    DataCleanupType.Activity => AppText.Get("settings.data.counts.activity", ("sessions", measured.Sessions ?? 0), ("events", measured.Rows)),
                    DataCleanupType.Trades => AppText.Get("settings.data.counts.trades", ("count", measured.Rows)),
                    DataCleanupType.Mails => AppText.Get("settings.data.counts.mails", ("count", measured.Rows)),
                    _ => AppText.Get("settings.data.counts.awakenedItems", ("count", measured.Rows))
                };
            }

            DatabaseSizeText = AppText.Get("settings.data.storage.database", ("size", UiFormat.Bytes(storage.DatabaseBytes)));
            var backupSize = UiFormat.Bytes(storage.BackupBytes);
            StorageNoteText = storage.IsEstimated
                ? AppText.Get("settings.data.storage.backupsEstimated", ("size", backupSize))
                : AppText.Get("settings.data.storage.backups", ("size", backupSize));
            StorageSegments = CleanupRows.Select(row => new StorageSegment(row.Bytes, row.Type))
                .Append(new StorageSegment(storage.OtherBytes, null)).ToArray();
            StorageLegend = CleanupRows.Select(row => new StorageLegendItem(row.Label, row.SizeText, row.Type))
                .Append(new StorageLegendItem(AppText.Get("settings.data.storage.other"), UiFormat.Bytes(storage.OtherBytes), null)).ToArray();
        }
        catch (Exception error)
        {
            Log.Warning(error, "Could not measure stored data.");
            DatabaseSizeText = AppText.Get("settings.data.storage.failed");
        }
        finally
        {
            IsMeasuringStorage = false;
        }

        await UpdateCleanupPreviewAsync();
    }

    private async Task UpdateCleanupPreviewAsync()
    {
        cleanupPreviewCancellation.Cancel();
        cleanupPreviewCancellation = new CancellationTokenSource();
        var token = cleanupPreviewCancellation.Token;
        CleanupPreview = null;
        CleanupStatusText = "";

        var types = CleanupRows.Where(row => row.IsSelected).Select(row => row.Type).ToHashSet();
        if (dataCleanup is null || types.Count == 0)
        {
            CleanupPreviewText = AppText.Get("settings.data.cleanup.select");
            return;
        }

        CleanupPreviewText = AppText.Get("settings.data.cleanup.checking");
        var days = CleanupAgeOptions[Math.Clamp(SelectedCleanupAgeIndex, 0, CleanupAgeOptions.Count - 1)].Value;
        var cutoff = days == 0 ? DateTime.UtcNow : DateTime.UtcNow.AddDays(-days);
        try
        {
            var preview = await dataCleanup.PreviewAsync(new DataCleanupRequest(cutoff, types, RemoveOutsidePartyLoot), token);
            if (token.IsCancellationRequested) return;
            CleanupPreview = preview;
            UpdateCleanupPreviewText();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Warning(error, "Could not preview data cleanup.");
            CleanupPreviewText = AppText.Get("settings.data.cleanup.checkFailed");
        }
    }

    private void UpdateCleanupPreviewText()
    {
        if (CleanupPreview is not { } preview) return;
        // Null for everything, which has no age to name.
        var age = CleanupAgeOptions[Math.Clamp(SelectedCleanupAgeIndex, 0, CleanupAgeOptions.Count - 1)].Value switch
        {
            30 => AppText.Get("settings.data.agesInSentence.days30"),
            90 => AppText.Get("settings.data.agesInSentence.days90"),
            180 => AppText.Get("settings.data.agesInSentence.months6"),
            365 => AppText.Get("settings.data.agesInSentence.year1"),
            _ => null
        };
        if (!preview.HasData)
        {
            CleanupPreviewText = age is null
                ? AppText.Get("settings.data.cleanup.nothing")
                : AppText.Get("settings.data.cleanup.nothingOlder", ("age", age));
            return;
        }

        var types = AppText.Texts.List(CleanupRows.Where(row => row.IsSelected).Select(row => row.NameInSentence));
        var removes = age is null
            ? AppText.Get("settings.data.cleanup.removesAll", ("types", types))
            : AppText.Get("settings.data.cleanup.removesOlder", ("age", age), ("types", types));
        var freed = EstimateFreedBytes(preview);
        if (freed <= 0)
        {
            CleanupPreviewText = removes;
            return;
        }

        var size = UiFormat.Bytes(freed);
        CleanupPreviewText = AppText.Texts.Sentences(removes, CompactAfterCleanup
            ? AppText.Get("settings.data.cleanup.frees", ("size", size))
            : AppText.Get("settings.data.cleanup.freesCompacted", ("size", size)));
    }

    private long EstimateFreedBytes(DataCleanupPreview preview)
    {
        double Share(DataCleanupType type, long removed)
        {
            var row = CleanupRows.First(item => item.Type == type);
            return row.Rows > 0 ? row.Bytes * Math.Min(1d, removed / (double)row.Rows) : 0;
        }

        return (long)(Share(DataCleanupType.Activity, preview.Activity?.Events ?? 0)
            + Share(DataCleanupType.Trades, preview.Trades)
            + Share(DataCleanupType.Mails, preview.Mails)
            + Share(DataCleanupType.AwakenedItems, preview.AwakenedItems));
    }

    public string CleanupConfirmationText()
    {
        if (CleanupPreview is not { } preview) return "";
        var parts = new List<string>();
        if (preview.Activity?.HasData == true)
            parts.Add(AppText.Get("settings.data.cleanup.confirmActivity", ("sessions", preview.Activity.Sessions), ("events", preview.Activity.Events)));
        if (preview.Trades > 0) parts.Add(AppText.Get("settings.data.cleanup.confirmTrades", ("count", preview.Trades)));
        if (preview.Mails > 0) parts.Add(AppText.Get("settings.data.cleanup.confirmMails", ("count", preview.Mails)));
        if (preview.AwakenedItems > 0) parts.Add(AppText.Get("settings.data.cleanup.confirmAwakenedItems", ("count", preview.AwakenedItems)));
        var list = parts.Count > 1
            ? AppText.Get("settings.data.cleanup.confirmAnd", ("list", AppText.Texts.List(parts[..^1])), ("last", parts[^1]))
            : parts.FirstOrDefault() ?? "";
        return preview.Activity is null
            ? AppText.Get("settings.data.cleanup.confirm", ("list", list))
            : AppText.Get("settings.data.cleanup.confirmKeepsSession", ("list", list));
    }

    [RelayCommand]
    private async Task DeleteData()
    {
        try
        {
            if (dialogs is null || !CanDeleteData) return;
            if (await dialogs.ConfirmAsync(AppText.Get("settings.data.cleanup.confirmTitle"), CleanupConfirmationText(), AppText.Get("shared.actions.delete"))) await ApplyCleanupAsync();
        }
        catch (Exception error)
        {
            Log.Error(error, "Could not delete the selected stored data.");
        }
    }

    public async Task ApplyCleanupAsync()
    {
        if (dataCleanup is null || CleanupPreview is not { HasData: true } preview || IsCleanupBusy) return;
        IsCleanupBusy = true;
        CleanupStatusText = CompactAfterCleanup ? AppText.Get("settings.data.cleanup.deletingCompacting") : AppText.Get("settings.data.cleanup.deleting");
        try
        {
            var deleted = await dataCleanup.CleanupAsync(preview, CompactAfterCleanup);
            var removed = (deleted.Activity?.Events ?? 0) + deleted.Trades + deleted.Mails + deleted.AwakenedItems;
            CleanupStatusText = CompactAfterCleanup
                ? AppText.Get("settings.data.cleanup.deletedCompacted", ("count", removed))
                : AppText.Get("settings.data.cleanup.deleted", ("count", removed));
        }
        catch (Exception error)
        {
            Log.Error(error, "Data cleanup failed.");
            CleanupStatusText = AppText.Get("settings.data.cleanup.failed");
        }
        finally
        {
            IsCleanupBusy = false;
        }

        var status = CleanupStatusText;
        foreach (var row in CleanupRows) row.IsSelected = false;
        await RefreshStorageAsync();
        CleanupStatusText = status;
    }

}
