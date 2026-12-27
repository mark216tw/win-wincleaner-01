using System.Collections.ObjectModel;
using System.Windows;
using Com.WinCleaner.Helpers;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Com.WinCleaner.ViewModels;

public sealed partial class QuarantineViewModel : ObservableObject
{
    private readonly IQuarantineService _quarantineService;
    private readonly ISettingsService _settingsService;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string? _statusMessage;

    [ObservableProperty]
    private string? _reminderMessage;

    [ObservableProperty]
    private bool _isEmpty = true;

    [ObservableProperty]
    private bool _hasExpired;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailures))]
    private IReadOnlyList<string> _failures = [];

    public QuarantineViewModel(IQuarantineService quarantineService, ISettingsService settingsService)
    {
        _quarantineService = quarantineService;
        _settingsService = settingsService;
    }

    public ObservableCollection<QuarantineEntry> Entries { get; } = [];
    public bool HasFailures => Failures.Count > 0;

    [RelayCommand]
    public async Task RefreshAsync()
    {
        IsLoading = true;
        ReminderMessage = null;
        try
        {
            var list = await _quarantineService.GetEntriesAsync();
            Entries.Clear();
            foreach (var entry in list)
            {
                Entries.Add(entry);
            }

            IsEmpty = list.Count == 0;
            var reminderDays = _settingsService.Current.QuarantineReminderDays;
            var expired = list.Count(e => e.AgeDays >= reminderDays);
            HasExpired = expired > 0;
            if (expired > 0)
            {
                ReminderMessage = $"有 {expired} 個隔離項目已超過 {reminderDays} 天，建議檢視是否還原或永久刪除。";
            }

            StatusMessage = list.Count == 0
                ? "目前隔離區為空。"
                : $"共 {list.Count} 個隔離項目（總計 {ByteSizeFormatter.Format(list.Sum(e => e.SizeBytes))}）。";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void SelectAll()
    {
        foreach (var entry in Entries)
        {
            entry.IsSelected = true;
        }
    }

    [RelayCommand]
    private void ClearSelection()
    {
        foreach (var entry in Entries)
        {
            entry.IsSelected = false;
        }
    }

    [RelayCommand]
    private async Task RestoreSelectedAsync()
    {
        var selected = Entries.Where(e => e.IsSelected).ToList();
        if (selected.Count == 0)
        {
            StatusMessage = "請先勾選要還原的項目。";
            return;
        }

        var restored = 0;
        var failures = new List<string>();
        foreach (var entry in selected)
        {
            var reason = "原因不明，請查看應用程式日誌";
            if (await _quarantineService.RestoreAsync(entry, onFailure: message => reason = message))
            {
                restored++;
            }
            else
            {
                failures.Add($"{entry.OriginalPath}：{reason}");
            }
        }

        Failures = failures;

        await RefreshAsync();
        StatusMessage = $"已還原 {restored} / {selected.Count} 個項目至原路徑。";
    }

    [RelayCommand]
    private async Task DeleteExpiredAsync()
    {
        var reminderDays = _settingsService.Current.QuarantineReminderDays;
        var expired = Entries.Where(e => e.AgeDays >= reminderDays).ToList();
        if (expired.Count == 0)
        {
            StatusMessage = "目前沒有已到期的隔離項目。";
            return;
        }

        var confirm = MessageBox.Show(
            $"即將永久刪除 {expired.Count} 個超過 {reminderDays} 天的隔離項目（約 {ByteSizeFormatter.Format(expired.Sum(e => e.SizeBytes))}），無法復原。\n\n確定繼續嗎？",
            "清理已到期項目確認",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var deleted = 0;
        foreach (var entry in expired)
        {
            if (await _quarantineService.DeletePermanentlyAsync(entry))
            {
                deleted++;
            }
        }

        await RefreshAsync();
        StatusMessage = $"已永久刪除 {deleted} / {expired.Count} 個已到期項目。";
    }

    [RelayCommand]
    private async Task DeleteSelectedPermanentlyAsync()
    {
        var selected = Entries.Where(e => e.IsSelected).ToList();
        if (selected.Count == 0)
        {
            StatusMessage = "請先勾選要永久刪除的項目。";
            return;
        }

        var confirm = MessageBox.Show(
            $"即將永久刪除 {selected.Count} 個隔離項目（約 {ByteSizeFormatter.Format(selected.Sum(e => e.SizeBytes))}），無法復原。\n\n確定繼續嗎？",
            "永久刪除確認",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning,
            MessageBoxResult.No);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var deleted = 0;
        foreach (var entry in selected)
        {
            if (await _quarantineService.DeletePermanentlyAsync(entry))
            {
                deleted++;
            }
        }

        await RefreshAsync();
        StatusMessage = $"已永久刪除 {deleted} / {selected.Count} 個隔離項目。";
    }
}
