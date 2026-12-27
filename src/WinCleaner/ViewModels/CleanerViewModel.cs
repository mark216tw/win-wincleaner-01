using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Data;
using Com.WinCleaner.Helpers;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Com.WinCleaner.Strings;
using Com.WinCleaner.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.ViewModels;

public sealed partial class CleanerViewModel : ObservableObject
{
    private readonly IScannerService _scannerService;
    private readonly IDeletionService _deletionService;
    private readonly IExclusionService _exclusionService;
    private readonly ISettingsService _settingsService;
    private readonly IElevationService? _elevationService;
    private readonly ICleanupHistoryService? _historyService;
    private readonly INotificationService? _notificationService;
    private readonly ILogger<CleanerViewModel> _logger;
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _searchDebounceCts;
    private bool _suppressSelectionSummary;
    private bool _suppressElevationPrompt;
    private int _selectedCount;
    private long _selectedBytes;
    private int _visibleItemCount;
    private ICollectionView? _itemsView;

    [ObservableProperty]
    private ObservableCollection<ScanItem> _items = [];

    [ObservableProperty]
    private bool _isScanning;

    [ObservableProperty]
    private bool _isCleaning;

    [ObservableProperty]
    private bool _hasScanned;

    [ObservableProperty]
    private string _statusText = "尚未掃描";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressPercentText))]
    private double _progressPercent;

    [ObservableProperty]
    private bool _isProgressIndeterminate;

    [ObservableProperty]
    private string? _warningBanner;

    [ObservableProperty]
    private string? _resultBanner;

    [ObservableProperty]
    private ObservableCollection<string> _errorDetails = [];

    [ObservableProperty]
    private bool _hasResults;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private RiskLevel? _selectedRiskFilter;

    [ObservableProperty]
    private DeleteStrategy _selectedStrategy;

    [ObservableProperty]
    private bool _showElevationButton;

    [ObservableProperty]
    private bool _showRescanButton;

    [ObservableProperty]
    private IReadOnlyList<ScanGroup> _groups = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSummaryView))]
    private bool _isDetailView;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupFilterText))]
    private ScanGroup? _groupFilter;

    public CleanerViewModel(
        string title,
        string subtitle,
        IScannerService scannerService,
        IDeletionService deletionService,
        IExclusionService exclusionService,
        ISettingsService settingsService,
        ILogger<CleanerViewModel> logger,
        IElevationService? elevationService = null,
        ICleanupHistoryService? historyService = null,
        INotificationService? notificationService = null,
        bool isEmbedded = false)
    {
        Title = title;
        Subtitle = subtitle;
        _scannerService = scannerService;
        _deletionService = deletionService;
        _exclusionService = exclusionService;
        _settingsService = settingsService;
        _elevationService = elevationService;
        _historyService = historyService;
        _notificationService = notificationService;
        _logger = logger;
        IsEmbedded = isEmbedded;
        _selectedStrategy = _settingsService.Current.DefaultDeleteStrategy;

        DeleteStrategies =
        [
            new(DeleteStrategy.RecycleBin, Resources.DeleteRecycleBin),
            new(DeleteStrategy.Quarantine, Resources.DeleteQuarantine),
            new(DeleteStrategy.Permanent, Resources.DeletePermanent)
        ];

        RiskFilters =
        [
            new(null, "全部風險"),
            new(RiskLevel.Safe, "安全可刪"),
            new(RiskLevel.Review, "建議確認"),
            new(RiskLevel.Caution, "謹慎保留")
        ];

        SetupCollectionView();
    }

    public string Title { get; }
    public string Subtitle { get; }
    public bool IsEmbedded { get; }
    public IReadOnlyList<OptionItem<DeleteStrategy>> DeleteStrategies { get; }
    public IReadOnlyList<OptionItem<RiskLevel?>> RiskFilters { get; }

    public ICollectionView? ItemsView => _itemsView;

    public bool IsSummaryView => !IsDetailView;
    public string? GroupFilterText => GroupFilter is null ? null : $"只顯示分類：{GroupFilter.Name}（{GroupFilter.RiskLabel}）";

    /// <summary>最近一次掃描是否完整結束（未取消、未失敗）。</summary>
    public bool LastScanSucceeded { get; private set; }

    public bool IsBusy => IsScanning || IsCleaning;
    public bool CanExecuteAction => !IsBusy;
    public string ProgressPercentText => $"{Math.Clamp((int)Math.Round(ProgressPercent), 0, 100)}%";
    public bool HasErrorDetails => ErrorDetails.Count > 0;
    public bool ShowEmptyState => !IsBusy && (!HasResults || (VisibleItemCount == 0 && HasResults));

    public int VisibleItemCount => _visibleItemCount;

    public bool IsFilterActive =>
        SelectedRiskFilter.HasValue || !string.IsNullOrWhiteSpace(SearchText) ||
        (IsDetailView && GroupFilter is not null);

    public string EmptyStateText
    {
        get
        {
            if (!HasScanned)
            {
                return "點擊右上角「開始掃描」或按 F5 搜尋可清理項目。";
            }

            if (Items.Count == 0)
            {
                return "目前沒有找到可清理的項目，系統相當整潔！";
            }

            return "沒有符合目前搜尋或風險篩選條件的項目。";
        }
    }

    public string SelectionSummary =>
        IsFilterActive
            ? $"已勾選 {_selectedCount} / {Items.Count} 項（顯示 {_visibleItemCount} 項），合計 {ByteSizeFormatter.Format(_selectedBytes)}"
            : $"已勾選 {_selectedCount} / {Items.Count} 項，合計 {ByteSizeFormatter.Format(_selectedBytes)}";

    partial void OnIsScanningChanged(bool value)
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanExecuteAction));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    partial void OnIsCleaningChanged(bool value)
    {
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanExecuteAction));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    partial void OnHasResultsChanged(bool value)
    {
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(EmptyStateText));
    }

    partial void OnHasScannedChanged(bool value)
    {
        OnPropertyChanged(nameof(EmptyStateText));
    }

    partial void OnSearchTextChanged(string value)
    {
        _searchDebounceCts?.Cancel();
        _searchDebounceCts?.Dispose();
        var cts = new CancellationTokenSource();
        _searchDebounceCts = cts;
        _ = DebounceRefreshFilterAsync(cts.Token);
    }

    private async Task DebounceRefreshFilterAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(180, token);
            RefreshFilter();
        }
        catch (OperationCanceledException)
        {
            // 使用者持續輸入時取消前一次延遲更新
        }
    }

    partial void OnSelectedRiskFilterChanged(RiskLevel? value)
    {
        RefreshFilter();
    }

    partial void OnItemsChanged(ObservableCollection<ScanItem> value)
    {
        SetupCollectionView();
    }

    private void SetupCollectionView()
    {
        _itemsView = CollectionViewSource.GetDefaultView(Items);
        if (_itemsView is not null)
        {
            _itemsView.Filter = FilterItem;
        }

        UpdateVisibleItemCount();
        RebuildGroups();
        OnPropertyChanged(nameof(ItemsView));
        OnPropertyChanged(nameof(VisibleItemCount));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(EmptyStateText));
        OnPropertyChanged(nameof(SelectionSummary));
    }

    private void RefreshFilter()
    {
        _itemsView?.Refresh();
        UpdateVisibleItemCount();
        RebuildGroups();
        OnPropertyChanged(nameof(VisibleItemCount));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(EmptyStateText));
        OnPropertyChanged(nameof(SelectionSummary));
    }

    private void UpdateVisibleItemCount()
    {
        if (_itemsView is null)
        {
            _visibleItemCount = Items.Count;
            return;
        }

        var count = 0;
        foreach (var _ in _itemsView)
        {
            count++;
        }

        _visibleItemCount = count;
    }

    private bool FilterItem(object obj)
    {
        if (obj is not ScanItem item)
        {
            return false;
        }

        if (IsDetailView && GroupFilter is not null &&
            (item.GroupName != GroupFilter.Name || item.RiskLevel != GroupFilter.RiskLevel))
        {
            return false;
        }

        return MatchesSearchAndRisk(item);
    }

    private bool MatchesSearchAndRisk(ScanItem item)
    {
        if (SelectedRiskFilter.HasValue && item.RiskLevel != SelectedRiskFilter.Value)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            var query = SearchText.Trim();
            return item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   item.FullPath.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   item.GroupName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   item.Reason.Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private void RebuildGroups()
    {
        Groups = ScanGroup.Build(Items.Where(MatchesSearchAndRisk), SetGroupSelection);
    }

    private void RefreshGroupSelection()
    {
        foreach (var group in Groups)
        {
            group.RefreshSelection();
        }
    }

    private void SetGroupSelection(ScanGroup group, bool select)
    {
        if (IsBusy)
        {
            group.RefreshSelection();
            return;
        }

        _suppressSelectionSummary = true;
        try
        {
            foreach (var item in group.Items)
            {
                item.IsSelected = select;
            }
        }
        finally
        {
            _suppressSelectionSummary = false;
        }

        RecalculateSelection();
    }

    [RelayCommand]
    private void ShowGroupDetails(ScanGroup? group)
    {
        GroupFilter = group;
        IsDetailView = true;
        RefreshFilter();
    }

    [RelayCommand]
    private void ShowAllDetails() => ShowGroupDetails(null);

    [RelayCommand]
    private void ShowSummary()
    {
        GroupFilter = null;
        IsDetailView = false;
        RefreshFilter();
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_suppressSelectionSummary ||
            e.PropertyName != nameof(ScanItem.IsSelected) ||
            sender is not ScanItem item)
        {
            return;
        }

        if (item.IsSelected)
        {
            _selectedCount++;
            _selectedBytes += item.SizeBytes;
        }
        else
        {
            _selectedCount = Math.Max(0, _selectedCount - 1);
            _selectedBytes = Math.Max(0, _selectedBytes - item.SizeBytes);
        }

        Groups.FirstOrDefault(g => g.Name == item.GroupName && g.RiskLevel == item.RiskLevel)?.RefreshSelection();
        OnPropertyChanged(nameof(SelectionSummary));
    }

    private void DetachItemHandlers()
    {
        foreach (var item in Items)
        {
            item.PropertyChanged -= OnItemPropertyChanged;
        }
    }

    private void RecalculateSelection()
    {
        var count = 0;
        long bytes = 0;
        foreach (var item in Items)
        {
            if (item.IsSelected)
            {
                count++;
                bytes += item.SizeBytes;
            }
        }

        _selectedCount = count;
        _selectedBytes = bytes;
        RefreshGroupSelection();
        OnPropertyChanged(nameof(SelectionSummary));
    }

    [RelayCommand]
    private async Task ScanAsync()
    {
        if (IsBusy)
        {
            return;
        }

        if (_elevationService is not null &&
            !_elevationService.IsRunningAsAdministrator &&
            !_suppressElevationPrompt)
        {
            var dialog = new ElevationPromptDialog
            {
                Owner = Application.Current?.MainWindow
            };
            dialog.ShowDialog();

            if (dialog.DontAskAgain)
            {
                _suppressElevationPrompt = true;
            }

            if (dialog.ShouldElevate && _elevationService.TryRestartAsAdministrator())
            {
                Application.Current?.Shutdown();
                return;
            }
        }

        _cts = new CancellationTokenSource();
        IsScanning = true;
        WarningBanner = null;
        ResultBanner = null;
        ErrorDetails = [];
        OnPropertyChanged(nameof(HasErrorDetails));
        ShowElevationButton = false;
        ShowRescanButton = false;
        LastScanSucceeded = false;
        GroupFilter = null;
        IsDetailView = false;
        DetachItemHandlers();
        Items = [];
        HasResults = false;
        RecalculateSelection();
        ProgressPercent = 0;
        IsProgressIndeterminate = false;
        StatusText = "準備掃描…";

        try
        {
            var progress = new Progress<ScanProgress>(p =>
            {
                if (p.Percent.HasValue)
                {
                    IsProgressIndeterminate = false;
                    ProgressPercent = Math.Clamp(p.Percent.Value, 0, 100);
                    StatusText = $"正在掃描（{ProgressPercentText}）：{p.CurrentPath}（已找到 {p.ItemsFound} 項，{ByteSizeFormatter.Format(p.BytesFound)}）";
                }
                else
                {
                    IsProgressIndeterminate = true;
                    StatusText = $"正在掃描：{p.CurrentPath}（已找到 {p.ItemsFound} 項，{ByteSizeFormatter.Format(p.BytesFound)}）";
                }
            });

            var result = await _scannerService.ScanAsync(progress, _cts.Token);
            foreach (var item in result.Items)
            {
                item.PropertyChanged += OnItemPropertyChanged;
            }

            Items = new ObservableCollection<ScanItem>(result.Items);
            HasScanned = true;
            HasResults = Items.Count > 0;
            WarningBanner = result.Warnings.Count > 0 ? string.Join(Environment.NewLine, result.Warnings) : null;
            ShowElevationButton =
                _elevationService is not null &&
                !_elevationService.IsRunningAsAdministrator &&
                result.Items.Any(i => i.RequiresAdmin);
            ShowRescanButton = result.HasRunningBrowsers;
            LastScanSucceeded = true;
            StatusText = Items.Count > 0
                ? $"掃描完成：共 {Items.Count} 項（{ByteSizeFormatter.Format(result.TotalBytes)}），略過 {result.SkippedCount} 個無法存取項目。"
                : "太棒了！沒有找到可清理的項目。";

            var safeCount = result.Items.Count(i => i.RiskLevel == RiskLevel.Safe);
            _historyService?.RecordScanSummary(Title, result.Items.Count, safeCount, result.TotalBytes);

            RecalculateSelection();
        }
        catch (OperationCanceledException)
        {
            StatusText = "已取消掃描。";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "掃描失敗：{Title}", Title);
            WarningBanner = $"掃描過程發生錯誤：{ex.Message}";
            StatusText = "掃描失敗。";
        }
        finally
        {
            IsScanning = false;
            IsProgressIndeterminate = false;
            ProgressPercent = 0;
            _cts?.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private void RestartAsAdmin()
    {
        if (_elevationService?.TryRestartAsAdministrator() == true)
        {
            Application.Current?.Shutdown();
        }
    }

    [RelayCommand]
    private void SelectAll()
    {
        ApplySelectionToVisible(_ => true);
    }

    [RelayCommand]
    private void SelectSafeOnly()
    {
        ApplySelectionToVisible(item => item.RiskLevel == RiskLevel.Safe);
    }

    [RelayCommand]
    private void ClearSelection()
    {
        ApplySelectionToVisible(_ => false);
    }

    private void ApplySelectionToVisible(Func<ScanItem, bool> predicate)
    {
        _suppressSelectionSummary = true;
        try
        {
            IEnumerable<ScanItem> target = _itemsView is null
                ? Items
                : _itemsView.Cast<ScanItem>();
            foreach (var item in target)
            {
                item.IsSelected = predicate(item);
            }
        }
        finally
        {
            _suppressSelectionSummary = false;
        }

        RecalculateSelection();
    }

    [RelayCommand]
    private void OpenInExplorer(ScanItem? item)
    {
        if (item is null || item.Category == ScanCategory.RecycleBin)
        {
            return;
        }

        try
        {
            if (item.IsDirectory && Directory.Exists(item.FullPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{item.FullPath}\"") { UseShellExecute = true });
            }
            else if (File.Exists(item.FullPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.FullPath}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "無法在檔案總管開啟：{Path}", item.FullPath);
        }
    }

    [RelayCommand]
    private void CopyPath(ScanItem? item)
    {
        if (item is null || string.IsNullOrEmpty(item.FullPath))
        {
            return;
        }

        try
        {
            Clipboard.SetText(item.FullPath);
            ResultBanner = $"已複製路徑：{item.DisplayName}";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "複製路徑失敗");
        }
    }

    [RelayCommand]
    private async Task AddToWhitelistAsync(ScanItem? item)
    {
        if (item is null || item.Category == ScanCategory.RecycleBin)
        {
            return;
        }

        await _exclusionService.AddRuleAsync(item.FullPath, item.IsDirectory, "從清理清單加入白名單");
        item.PropertyChanged -= OnItemPropertyChanged;
        Items.Remove(item);
        HasResults = Items.Count > 0;
        RecalculateSelection();
        ResultBanner = $"已加入白名單：{item.DisplayName}";
    }

    [RelayCommand]
    private async Task AddParentToWhitelistAsync(ScanItem? item)
    {
        if (item is null || item.Category == ScanCategory.RecycleBin)
        {
            return;
        }

        var parentDir = Path.GetDirectoryName(item.FullPath);
        if (string.IsNullOrWhiteSpace(parentDir))
        {
            return;
        }

        await _exclusionService.AddRuleAsync(parentDir, isDirectory: true, "從清理清單排除父資料夾");
        var normalizedPrefix = parentDir.TrimEnd('\\') + "\\";
        var remaining = new List<ScanItem>();
        var removedCount = 0;
        foreach (var existing in Items)
        {
            if (existing.Category != ScanCategory.RecycleBin &&
                (string.Equals(existing.FullPath, parentDir, StringComparison.OrdinalIgnoreCase) ||
                 existing.FullPath.StartsWith(normalizedPrefix, StringComparison.OrdinalIgnoreCase)))
            {
                existing.PropertyChanged -= OnItemPropertyChanged;
                removedCount++;
            }
            else
            {
                remaining.Add(existing);
            }
        }

        Items = new ObservableCollection<ScanItem>(remaining);
        HasResults = Items.Count > 0;
        RecalculateSelection();
        ResultBanner = $"已排除資料夾 {parentDir}（移除 {removedCount} 項）";
    }

    [RelayCommand]
    private void CopyResultReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"WinCleaner 清理報告 — {Title}（{DateTime.Now:yyyy-MM-dd HH:mm:ss}）");
        if (!string.IsNullOrWhiteSpace(ResultBanner))
        {
            sb.AppendLine(ResultBanner);
        }

        if (ErrorDetails.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("略過／失敗明細：");
            foreach (var err in ErrorDetails)
            {
                sb.AppendLine($"- {err}");
            }
        }

        try
        {
            Clipboard.SetText(sb.ToString());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "複製清理報告失敗");
        }
    }

    [RelayCommand]
    private async Task CleanSelectedAsync()
    {
        if (IsBusy)
        {
            return;
        }

        var selected = Items.Where(i => i.IsSelected).ToList();
        if (selected.Count == 0)
        {
            ResultBanner = "請先勾選要清理的項目。";
            return;
        }

        var totalBytes = selected.Sum(i => i.SizeBytes);
        var emptiesRecycleBin = selected.Any(i => i.Category == ScanCategory.RecycleBin);
        if (SelectedStrategy == DeleteStrategy.Permanent || emptiesRecycleBin)
        {
            var message = SelectedStrategy == DeleteStrategy.Permanent
                ? $"即將永久刪除 {selected.Count} 個項目（約 {ByteSizeFormatter.Format(totalBytes)}），此操作無法復原。"
                : "所選項目包含「資源回收筒」：所有磁碟機回收筒內的檔案都會永久刪除，無法復原。";
            var confirm = MessageBox.Show(
                $"{message}\n\n確定要繼續嗎？",
                "永久刪除確認",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (confirm != MessageBoxResult.Yes)
            {
                return;
            }
        }

        _cts = new CancellationTokenSource();
        IsCleaning = true;
        ResultBanner = null;
        ErrorDetails = [];
        OnPropertyChanged(nameof(HasErrorDetails));
        ProgressPercent = 0;
        IsProgressIndeterminate = false;
        StatusText = "正在清理所選項目…";

        try
        {
            var progress = new Progress<CleanProgress>(p =>
            {
                if (p.IsIndeterminate)
                {
                    IsProgressIndeterminate = true;
                    StatusText = p.TotalCount > 0
                        ? $"正在處理（{p.ProcessedCount}/{p.TotalCount}）：{p.CurrentPath}"
                        : $"正在處理：{p.CurrentPath}";
                }
                else
                {
                    IsProgressIndeterminate = false;
                    ProgressPercent = Math.Clamp(p.Percent, 0, 100);
                    StatusText = p.TotalCount > 0
                        ? $"正在處理（{ProgressPercentText}，{p.ProcessedCount}/{p.TotalCount}）：{p.CurrentPath}"
                        : $"正在處理（{ProgressPercentText}）：{p.CurrentPath}";
                }
            });
            var result = await _deletionService.DeleteAsync(selected, SelectedStrategy, progress, _cts.Token);

            // 批次替換集合，避免逐項 Items.Remove 觸發 N 次 CollectionChanged 重排 UI
            var remaining = new List<ScanItem>(Math.Max(0, Items.Count - result.DeletedPaths.Count));
            foreach (var item in Items)
            {
                if (result.DeletedPaths.Contains(item.FullPath))
                {
                    item.PropertyChanged -= OnItemPropertyChanged;
                }
                else
                {
                    remaining.Add(item);
                }
            }

            Items = new ObservableCollection<ScanItem>(remaining);
            HasResults = Items.Count > 0;
            RecalculateSelection();

            ErrorDetails = new ObservableCollection<string>(result.Errors);
            OnPropertyChanged(nameof(HasErrorDetails));

            if (_historyService is not null && (result.DeletedCount > 0 || result.PartialCount > 0))
            {
                await _historyService.RecordAsync(new CleanupHistoryEntry
                {
                    Timestamp = DateTime.Now,
                    ModuleName = Title,
                    DeletedCount = result.DeletedCount,
                    SkippedCount = result.SkippedCount,
                    FailedCount = result.FailedCount,
                    FreedBytes = result.FreedBytes,
                    Strategy = SelectedStrategy
                });
            }

            var sizeSummary = DeleteResultFormatter.DescribeSize(result);
            var strategyName = SelectedStrategy switch
            {
                DeleteStrategy.Quarantine => "移至隔離區",
                DeleteStrategy.Permanent => "永久刪除",
                _ => "移至資源回收筒"
            };

            var partialSummary = result.PartialCount > 0 ? $"部分刪除 {result.PartialCount} 項（請重新掃描以更新大小）、" : string.Empty;

            ResultBanner =
                $"{(result.IsCancelled ? "已取消" : "清理完成")}（{strategyName}）：成功 {result.DeletedCount} 項、{partialSummary}略過 {result.SkippedCount} 項、失敗 {result.FailedCount} 項，" +
                $"{sizeSummary}。";
            StatusText = Items.Count > 0
                ? $"已更新清單，目前剩餘 {Items.Count} 項。"
                : "目前沒有剩餘可清理項目。";

            _notificationService?.ShowCleanupCompleted(
                result.IsCancelled ? $"{Title} 已取消清理" : $"{Title} 清理完成",
                $"成功 {result.DeletedCount} 項、{partialSummary}略過 {result.SkippedCount} 項、失敗 {result.FailedCount} 項，{sizeSummary}。");
        }
        catch (OperationCanceledException)
        {
            StatusText = "已取消清理作業。";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "清理作業失敗：{Title}", Title);
            WarningBanner = $"清理失敗：{ex.Message}";
        }
        finally
        {
            IsCleaning = false;
            IsProgressIndeterminate = false;
            ProgressPercent = 0;
            _cts?.Dispose();
            _cts = null;
        }
    }
}
