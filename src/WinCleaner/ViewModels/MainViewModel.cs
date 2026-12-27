using System.Collections.ObjectModel;
using System.Windows;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Com.WinCleaner.Services.Scanners;
using Com.WinCleaner.Strings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IElevationService _elevationService;
    private readonly Dictionary<string, object> _pageCache = [];
    private readonly QuarantineViewModel _quarantineViewModel;
    private readonly CustomScanViewModel _customScanViewModel;
    private readonly DiskAnalyzerViewModel _diskAnalyzerViewModel;
    private readonly OverviewViewModel _overviewViewModel;

    [ObservableProperty]
    private NavItem? _selectedNavItem;

    [ObservableProperty]
    private object? _currentPage;

    public MainViewModel(
        IDiskInfoService diskInfoService,
        ISettingsService settingsService,
        IThemeService themeService,
        IElevationService elevationService,
        IExclusionService exclusionService,
        IQuarantineService quarantineService,
        IDeletionService deletionService,
        INotificationService notificationService,
        ICustomScanRuleService customScanRuleService,
        ICleanupHistoryService historyService,
        SystemCleanerScanner systemCleanerScanner,
        BrowserCacheScanner browserCacheScanner,
        DeveloperCacheScanner developerCacheScanner,
        SmartAnalyzerScanner smartAnalyzerScanner,
        CustomScanScanner customScanScanner,
        IDirectoryAnalyzerService directoryAnalyzerService,
        ILogger<OverviewViewModel> overviewLogger,
        ILogger<CleanerViewModel> cleanerLogger,
        ILogger<DiskAnalyzerViewModel> diskAnalyzerLogger)
    {
        _elevationService = elevationService;

        NavItems =
        [
            new() { Key = "Overview", Title = Resources.NavOverview, IconGlyph = "\uE80F" },
            new() { Key = "SystemCleaner", Title = Resources.NavSystemCleaner, IconGlyph = "\uE74D" },
            new() { Key = "BrowserCleaner", Title = Resources.NavBrowserCleaner, IconGlyph = "\uE774" },
            new() { Key = "DeveloperCleaner", Title = "開發者快取", IconGlyph = "\uE943" },
            new() { Key = "SmartAnalyzer", Title = Resources.NavSmartAnalyzer, IconGlyph = "\uE9D9" },
            new() { Key = "CustomScan", Title = Resources.NavCustomScan, IconGlyph = "\uE8B7" },
            new() { Key = "DiskAnalyzer", Title = Resources.NavDiskAnalyzer, IconGlyph = "\uE9D2" },
            new() { Key = "Quarantine", Title = Resources.NavQuarantine, IconGlyph = "\uE777" },
            new() { Key = "Settings", Title = Resources.NavSettings, IconGlyph = "\uE713" },
            new() { Key = "About", Title = Resources.NavAbout, IconGlyph = "\uE946" }
        ];

        _diskAnalyzerViewModel = new DiskAnalyzerViewModel(
            directoryAnalyzerService, exclusionService, deletionService, settingsService, diskAnalyzerLogger);
        _overviewViewModel = new OverviewViewModel(
            diskInfoService,
            quarantineService,
            settingsService,
            historyService,
            overviewLogger,
            NavigateTo,
            AnalyzeDriveFromOverview,
            QuickScanFromOverview);
        _quarantineViewModel = new QuarantineViewModel(quarantineService, settingsService);
        _customScanViewModel = new CustomScanViewModel(
            customScanRuleService,
            exclusionService,
            customScanScanner,
            deletionService,
            settingsService,
            historyService,
            notificationService,
            cleanerLogger);

        _pageCache["Overview"] = _overviewViewModel;
        _pageCache["SystemCleaner"] = new CleanerViewModel(
            Resources.NavSystemCleaner,
            "掃描與清理使用者/系統 Temp、資源回收筒、縮圖快取、Windows 更新殘留與錯誤報告傾印檔。",
            systemCleanerScanner,
            deletionService,
            exclusionService,
            settingsService,
            cleanerLogger,
            elevationService,
            historyService,
            notificationService);
        _pageCache["BrowserCleaner"] = new CleanerViewModel(
            Resources.NavBrowserCleaner,
            "清理 Edge / Chrome / Firefox / Brave 快取與暫存，嚴格保留書籤、密碼與 Cookie。",
            browserCacheScanner,
            deletionService,
            exclusionService,
            settingsService,
            cleanerLogger,
            historyService: historyService,
            notificationService: notificationService);
        _pageCache["DeveloperCleaner"] = new CleanerViewModel(
            "開發者快取",
            "掃描 NuGet、npm、pip、Yarn、pnpm、Cargo 等本機套件快取，並提示大型 Docker WSL 磁碟檔。",
            developerCacheScanner,
            deletionService,
            exclusionService,
            settingsService,
            cleanerLogger,
            historyService: historyService,
            notificationService: notificationService);
        _pageCache["SmartAnalyzer"] = new CleanerViewModel(
            Resources.NavSmartAnalyzer,
            "本地啟發式規則分析大檔案、重複檔案（三階段雜湊）、久未存取檔案、空資料夾與舊安裝檔。",
            smartAnalyzerScanner,
            deletionService,
            exclusionService,
            settingsService,
            cleanerLogger,
            historyService: historyService,
            notificationService: notificationService);
        _pageCache["CustomScan"] = _customScanViewModel;
        _pageCache["DiskAnalyzer"] = _diskAnalyzerViewModel;
        _pageCache["Quarantine"] = _quarantineViewModel;
        _pageCache["Settings"] = new SettingsViewModel(settingsService, themeService);
        _pageCache["About"] = new AboutViewModel();

        SelectedNavItem = NavItems[0];
        _ = _overviewViewModel.RefreshDrivesAsync();
    }

    public ObservableCollection<NavItem> NavItems { get; }

    public bool IsAdministrator => _elevationService.IsRunningAsAdministrator;

    public string ElevationStatusText =>
        IsAdministrator ? Resources.ElevationBadgeAdmin : Resources.ElevationBadge;

    public bool ShowRestartAsAdminButton => !IsAdministrator;

    partial void OnSelectedNavItemChanged(NavItem? value)
    {
        if (value is not null && _pageCache.TryGetValue(value.Key, out var page))
        {
            CurrentPage = page;
            if (string.Equals(value.Key, "Quarantine", StringComparison.Ordinal))
            {
                _ = _quarantineViewModel.RefreshAsync();
            }
            else if (string.Equals(value.Key, "CustomScan", StringComparison.Ordinal))
            {
                _customScanViewModel.RefreshLists();
            }
            else if (string.Equals(value.Key, "DiskAnalyzer", StringComparison.Ordinal))
            {
                _diskAnalyzerViewModel.RefreshQuickDrives();
            }
            else if (string.Equals(value.Key, "Overview", StringComparison.Ordinal))
            {
                _overviewViewModel.RefreshHistorySummary();
            }
        }
    }

    public void NavigateTo(string key)
    {
        var item = NavItems.FirstOrDefault(n => string.Equals(n.Key, key, StringComparison.Ordinal));
        if (item is not null)
        {
            SelectedNavItem = item;
        }
    }

    private void AnalyzeDriveFromOverview(string driveRoot)
    {
        NavigateTo("DiskAnalyzer");
        _ = _diskAnalyzerViewModel.AnalyzePathAsync(driveRoot);
    }

    private void QuickScanFromOverview()
    {
        NavigateTo("SystemCleaner");
        if (_pageCache["SystemCleaner"] is CleanerViewModel cleaner && cleaner.CanExecuteAction)
        {
            cleaner.ScanCommand.Execute(null);
        }
    }

    public void ExecuteRefreshShortcut()
    {
        switch (CurrentPage)
        {
            case OverviewViewModel overview when !overview.IsLoading:
                overview.RefreshDrivesCommand.Execute(null);
                break;
            case CleanerViewModel cleaner when cleaner.CanExecuteAction:
                cleaner.ScanCommand.Execute(null);
                break;
            case CustomScanViewModel custom when custom.Scanner.CanExecuteAction:
                custom.Scanner.ScanCommand.Execute(null);
                break;
            case DiskAnalyzerViewModel analyzer when analyzer.CanAnalyze:
                analyzer.AnalyzeCommand.Execute(null);
                break;
            case QuarantineViewModel quarantine when !quarantine.IsLoading:
                quarantine.RefreshCommand.Execute(null);
                break;
        }
    }

    public void ExecuteBackShortcut()
    {
        if (CurrentPage is DiskAnalyzerViewModel analyzer && analyzer.CanNavigateUp)
        {
            analyzer.NavigateUpCommand.Execute(null);
        }
    }

    [RelayCommand]
    private void RestartAsAdministrator()
    {
        if (_elevationService.TryRestartAsAdministrator())
        {
            Application.Current?.Shutdown();
        }
    }
}
