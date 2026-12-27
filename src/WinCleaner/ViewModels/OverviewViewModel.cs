using System.Collections.ObjectModel;
using Com.WinCleaner.Helpers;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.ViewModels;

public sealed partial class OverviewViewModel : ObservableObject
{
    private readonly IDiskInfoService _diskInfoService;
    private readonly IQuarantineService _quarantineService;
    private readonly ISettingsService _settingsService;
    private readonly ICleanupHistoryService _historyService;
    private readonly ILogger<OverviewViewModel> _logger;
    private readonly Action<string> _navigate;
    private readonly Action<string> _analyzeDrive;
    private readonly Func<Task> _startQuickScan;
    private readonly Action _cancelQuickScan;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string? _quarantineReminder;

    [ObservableProperty]
    private bool _isEmpty;

    [ObservableProperty]
    private string _totalFreedText = "0 B";

    [ObservableProperty]
    private int _totalDeletedCount;

    [ObservableProperty]
    private string _lastScanSummaryText = "尚未執行掃描";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanQuickScan))]
    private bool _isQuickScanning;

    [ObservableProperty]
    private string? _quickScanStatus;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasQuickScanResult))]
    private IReadOnlyList<QuickScanModule> _quickScanModules = [];

    [ObservableProperty]
    private string? _quickScanSummary;

    public OverviewViewModel(
        IDiskInfoService diskInfoService,
        IQuarantineService quarantineService,
        ISettingsService settingsService,
        ICleanupHistoryService historyService,
        ILogger<OverviewViewModel> logger,
        Action<string> navigate,
        Action<string> analyzeDrive,
        Func<Task> startQuickScan,
        Action cancelQuickScan)
    {
        _diskInfoService = diskInfoService;
        _quarantineService = quarantineService;
        _settingsService = settingsService;
        _historyService = historyService;
        _logger = logger;
        _navigate = navigate;
        _analyzeDrive = analyzeDrive;
        _startQuickScan = startQuickScan;
        _cancelQuickScan = cancelQuickScan;

        _historyService.HistoryChanged += (_, _) => RefreshHistorySummary();
        RefreshHistorySummary();
    }

    public ObservableCollection<DiskDriveInfo> Drives { get; } = [];

    public bool CanQuickScan => !IsQuickScanning;
    public bool HasQuickScanResult => QuickScanModules.Count > 0;

    public void ShowQuickScanResult(IReadOnlyList<QuickScanModule> modules)
    {
        QuickScanModules = modules;
        QuickScanSummary = modules.Count == 0
            ? null
            : $"可安全釋放 {ByteSizeFormatter.Format(modules.Sum(m => m.SafeBytes))}";
    }

    public void RefreshHistorySummary()
    {
        var state = _historyService.State;
        TotalFreedText = ByteSizeFormatter.Format(state.TotalFreedBytes);
        TotalDeletedCount = state.TotalDeletedCount;
        LastScanSummaryText = state.LastScanTimestamp.HasValue
            ? $"{state.LastScanModuleName}：{state.LastScanItemCount} 項（安全 {state.LastScanSafeCount} 項，{ByteSizeFormatter.Format(state.LastScanBytes)}）"
            : "尚未執行掃描";
    }

    [RelayCommand]
    public async Task RefreshDrivesAsync()
    {
        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        ErrorMessage = null;
        QuarantineReminder = null;
        RefreshHistorySummary();
        try
        {
            var drives = await _diskInfoService.GetDrivesAsync();
            Drives.Clear();
            foreach (var drive in drives)
            {
                Drives.Add(drive);
            }

            IsEmpty = Drives.Count == 0;

            var days = _settingsService.Current.QuarantineReminderDays;
            var expiredCount = await _quarantineService.GetExpiredCountAsync(days);
            if (expiredCount > 0)
            {
                QuarantineReminder = $"隔離區有 {expiredCount} 個項目已超過 {days} 天尚未處理，請前往「隔離區」檢視。";
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "載入磁碟清單失敗");
            ErrorMessage = "無法取得磁碟資訊，請稍後重試。";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task StartQuickScanAsync()
    {
        if (IsQuickScanning)
        {
            return;
        }

        IsQuickScanning = true;
        try
        {
            await _startQuickScan();
        }
        finally
        {
            IsQuickScanning = false;
            QuickScanStatus = null;
        }
    }

    [RelayCommand]
    private void CancelQuickScan() => _cancelQuickScan();

    [RelayCommand]
    private void OpenModule(QuickScanModule? module)
    {
        if (module is not null)
        {
            _navigate(module.Key);
        }
    }

    [RelayCommand]
    private void OpenQuarantine() => _navigate("Quarantine");

    [RelayCommand]
    private void OpenDriveAnalyzer(DiskDriveInfo? drive)
    {
        if (drive is null)
        {
            return;
        }

        var root = drive.DriveLetter.EndsWith('\\') ? drive.DriveLetter : drive.DriveLetter + "\\";
        _analyzeDrive(root);
    }
}
