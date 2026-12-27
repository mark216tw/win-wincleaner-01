using System.Collections.ObjectModel;
using System.ComponentModel;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Com.WinCleaner.ViewModels;

public sealed partial class CustomScanViewModel : ObservableObject
{
    private readonly ICustomScanRuleService _ruleService;
    private readonly IExclusionService _exclusionService;

    [ObservableProperty]
    private string _newRuleName = string.Empty;

    [ObservableProperty]
    private string _newFolderPath = string.Empty;

    [ObservableProperty]
    private string _newExtensions = "*.tmp;*.log;*.bak";

    [ObservableProperty]
    private long _newMinSizeMb;

    [ObservableProperty]
    private int _newMinDaysSinceAccess;

    [ObservableProperty]
    private bool _newIncludeSubdirectories = true;

    [ObservableProperty]
    private bool _isRuleFormExpanded = true;

    [ObservableProperty]
    private string? _statusMessage;

    public CustomScanViewModel(
        ICustomScanRuleService ruleService,
        IExclusionService exclusionService,
        IScannerService customScanner,
        IDeletionService deletionService,
        ISettingsService settingsService,
        ICleanupHistoryService historyService,
        INotificationService notificationService,
        ILogger<CleanerViewModel> cleanerLogger)
    {
        _ruleService = ruleService;
        _exclusionService = exclusionService;
        Scanner = new CleanerViewModel(
            "自訂掃描結果",
            "依上方啟用的自訂掃描規則搜尋並清理檔案",
            customScanner,
            deletionService,
            exclusionService,
            settingsService,
            cleanerLogger,
            historyService: historyService,
            notificationService: notificationService,
            isEmbedded: true);
    }

    public CleanerViewModel Scanner { get; }
    public ObservableCollection<CustomScanRule> Rules { get; } = [];
    public ObservableCollection<ExclusionRule> Exclusions { get; } = [];

    public void RefreshLists()
    {
        foreach (var oldRule in Rules)
        {
            oldRule.PropertyChanged -= OnRulePropertyChanged;
        }

        Rules.Clear();
        foreach (var rule in _ruleService.Rules)
        {
            rule.PropertyChanged += OnRulePropertyChanged;
            Rules.Add(rule);
        }

        IsRuleFormExpanded = Rules.Count == 0;

        Exclusions.Clear();
        foreach (var ex in _exclusionService.Rules)
        {
            Exclusions.Add(ex);
        }
    }

    private async void OnRulePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CustomScanRule.IsEnabled))
        {
            await _ruleService.SaveAsync();
            StatusMessage = "已自動儲存規則啟用狀態。";
        }
    }

    [RelayCommand]
    private void BrowseFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "選擇要掃描的資料夾"
        };

        if (dialog.ShowDialog() == true)
        {
            NewFolderPath = dialog.FolderName;
            if (string.IsNullOrWhiteSpace(NewRuleName))
            {
                NewRuleName = System.IO.Path.GetFileName(dialog.FolderName.TrimEnd('\\'));
            }
        }
    }

    [RelayCommand]
    private async Task AddRuleAsync()
    {
        if (string.IsNullOrWhiteSpace(NewFolderPath))
        {
            StatusMessage = "請先選擇或輸入資料夾路徑。";
            return;
        }

        var rule = new CustomScanRule
        {
            Name = string.IsNullOrWhiteSpace(NewRuleName)
                ? System.IO.Path.GetFileName(NewFolderPath.TrimEnd('\\'))
                : NewRuleName.Trim(),
            FolderPath = NewFolderPath.Trim(),
            Extensions = NewExtensions.Trim(),
            MinSizeMb = Math.Max(0, NewMinSizeMb),
            MinDaysSinceAccess = Math.Max(0, NewMinDaysSinceAccess),
            IncludeSubdirectories = NewIncludeSubdirectories,
            RiskLevel = RiskLevel.Review
        };

        await _ruleService.AddOrUpdateAsync(rule);
        RefreshLists();
        StatusMessage = $"已新增規則：{rule.Name}";
        NewRuleName = string.Empty;
        NewFolderPath = string.Empty;
    }

    [RelayCommand]
    private async Task RemoveRuleAsync(CustomScanRule? rule)
    {
        if (rule is null)
        {
            return;
        }

        await _ruleService.RemoveAsync(rule.Id);
        RefreshLists();
    }

    [RelayCommand]
    private async Task SaveRulesAsync()
    {
        await _ruleService.SaveAsync();
        StatusMessage = "已儲存規則變更。";
    }

    [RelayCommand]
    private async Task RemoveExclusionAsync(ExclusionRule? rule)
    {
        if (rule is null)
        {
            return;
        }

        await _exclusionService.RemoveRuleAsync(rule.Pattern);
        RefreshLists();
    }
}
