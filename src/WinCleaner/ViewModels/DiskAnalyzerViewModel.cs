using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Com.WinCleaner.Helpers;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Com.WinCleaner.ViewModels;

public sealed partial class DiskAnalyzerViewModel : ObservableObject
{
    private readonly IDirectoryAnalyzerService _analyzerService;
    private readonly IExclusionService _exclusionService;
    private readonly IDeletionService _deletionService;
    private readonly ISettingsService _settingsService;
    private readonly ILogger<DiskAnalyzerViewModel> _logger;
    private readonly List<DiskTreeNode> _breadcrumbs = [];
    private CancellationTokenSource? _cts;

    [ObservableProperty]
    private string _targetPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [ObservableProperty]
    private bool _isAnalyzing;

    [ObservableProperty]
    private string _statusText = "選擇磁碟機或資料夾後開始分析空間佔用";

    [ObservableProperty]
    private DiskTreeNode? _currentNode;

    [ObservableProperty]
    private bool _canNavigateUp;

    public DiskAnalyzerViewModel(
        IDirectoryAnalyzerService analyzerService,
        IExclusionService exclusionService,
        IDeletionService deletionService,
        ISettingsService settingsService,
        ILogger<DiskAnalyzerViewModel> logger)
    {
        _analyzerService = analyzerService;
        _exclusionService = exclusionService;
        _deletionService = deletionService;
        _settingsService = settingsService;
        _logger = logger;
        RefreshQuickDrives();
    }

    public ObservableCollection<DiskTreeNode> CurrentChildren { get; } = [];
    public ObservableCollection<DiskTreeNode> Breadcrumbs { get; } = [];
    public ObservableCollection<string> QuickDrives { get; } = [];

    public bool CanAnalyze => !IsAnalyzing;

    partial void OnIsAnalyzingChanged(bool value) => OnPropertyChanged(nameof(CanAnalyze));

    public void RefreshQuickDrives()
    {
        QuickDrives.Clear();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.IsReady && drive.DriveType == DriveType.Fixed)
                {
                    QuickDrives.Add(drive.Name);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "取得快速磁碟按鈕清單失敗");
        }
    }

    public async Task AnalyzePathAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        TargetPath = path;
        await AnalyzeAsync();
    }

    [RelayCommand]
    private async Task SelectQuickDriveAsync(string? driveRoot)
    {
        if (string.IsNullOrWhiteSpace(driveRoot) || IsAnalyzing)
        {
            return;
        }

        TargetPath = driveRoot;
        await AnalyzeAsync();
    }

    [RelayCommand]
    private void BrowseFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "選擇要分析的磁碟機或資料夾"
        };

        if (dialog.ShowDialog() == true)
        {
            TargetPath = dialog.FolderName;
        }
    }

    [RelayCommand]
    private async Task AnalyzeAsync()
    {
        if (IsAnalyzing || string.IsNullOrWhiteSpace(TargetPath))
        {
            return;
        }

        _cts = new CancellationTokenSource();
        IsAnalyzing = true;
        _breadcrumbs.Clear();
        Breadcrumbs.Clear();
        CanNavigateUp = false;
        CurrentChildren.Clear();
        StatusText = "正在計算目錄大小…";

        try
        {
            var progress = new Progress<string>(path => StatusText = $"正在分析：{path}");
            var root = await _analyzerService.AnalyzeAsync(TargetPath, progress, _cts.Token);
            _breadcrumbs.Add(root);
            SyncBreadcrumbs();
            ShowNode(root);
            StatusText = $"分析完成：{root.FullPath}（總計 {root.FormattedSize}，{root.FileCount} 個檔案）";
        }
        catch (OperationCanceledException)
        {
            StatusText = "已取消空間分析。";
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "磁碟空間分析失敗：{Path}", TargetPath);
            StatusText = $"分析失敗：{ex.Message}";
        }
        finally
        {
            IsAnalyzing = false;
            _cts?.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    [RelayCommand]
    private void DrillDown(DiskTreeNode? node)
    {
        if (node is null || !node.IsDirectory || CurrentNode is null)
        {
            return;
        }

        _breadcrumbs.Add(node);
        SyncBreadcrumbs();
        CanNavigateUp = _breadcrumbs.Count > 1;
        ShowNode(node);
        StatusText = $"目前位置：{node.FullPath}（{node.FormattedSize}，{node.FileCount} 個檔案）";
    }

    [RelayCommand]
    private void NavigateToBreadcrumb(DiskTreeNode? target)
    {
        if (target is null)
        {
            return;
        }

        var index = _breadcrumbs.IndexOf(target);
        if (index < 0 || index == _breadcrumbs.Count - 1)
        {
            return;
        }

        _breadcrumbs.RemoveRange(index + 1, _breadcrumbs.Count - index - 1);
        SyncBreadcrumbs();
        CanNavigateUp = _breadcrumbs.Count > 1;
        ShowNode(target);
        StatusText = $"目前位置：{target.FullPath}（{target.FormattedSize}，{target.FileCount} 個檔案）";
    }

    [RelayCommand]
    private void NavigateUp()
    {
        if (_breadcrumbs.Count <= 1)
        {
            return;
        }

        _breadcrumbs.RemoveAt(_breadcrumbs.Count - 1);
        SyncBreadcrumbs();
        var parent = _breadcrumbs[^1];
        CanNavigateUp = _breadcrumbs.Count > 1;
        ShowNode(parent);
        StatusText = $"目前位置：{parent.FullPath}（{parent.FormattedSize}，{parent.FileCount} 個檔案）";
    }

    [RelayCommand]
    private void OpenInExplorer(DiskTreeNode? node)
    {
        if (node is null)
        {
            return;
        }

        try
        {
            if (node.IsDirectory && Directory.Exists(node.FullPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{node.FullPath}\"") { UseShellExecute = true });
            }
            else if (File.Exists(node.FullPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{node.FullPath}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "無法在檔案總管開啟：{Path}", node.FullPath);
        }
    }

    [RelayCommand]
    private async Task AddToWhitelistAsync(DiskTreeNode? node)
    {
        if (node is null)
        {
            return;
        }

        await _exclusionService.AddRuleAsync(node.FullPath, node.IsDirectory, "從空間視覺化加入白名單");
        StatusText = $"已加入白名單：{node.FullPath}";
    }

    [RelayCommand]
    private async Task DeleteNodeAsync(DiskTreeNode? node)
    {
        if (node is null || IsAnalyzing)
        {
            return;
        }

        var strategy = _settingsService.Current.DefaultDeleteStrategy;
        var actionLabel = strategy switch
        {
            DeleteStrategy.Quarantine => "移至隔離區",
            DeleteStrategy.Permanent => "永久刪除（無法復原）",
            _ => "移至資源回收筒"
        };

        var confirm = MessageBox.Show(
            $"確定要將以下項目{actionLabel}？\n\n{node.FullPath}\n大小：{node.FormattedSize}",
            "刪除確認",
            MessageBoxButton.YesNo,
            strategy == DeleteStrategy.Permanent ? MessageBoxImage.Warning : MessageBoxImage.Question,
            MessageBoxResult.No);

        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var scanItem = new ScanItem
        {
            FullPath = node.FullPath,
            DisplayName = node.Name,
            GroupName = "磁碟空間視覺化",
            Category = ScanCategory.Custom,
            RiskLevel = RiskLevel.Review,
            SizeBytes = node.SizeBytes,
            IsDirectory = node.IsDirectory,
            IsSelected = true
        };

        var result = await _deletionService.DeleteAsync([scanItem], strategy);
        if (result.DeletedCount > 0)
        {
            CurrentChildren.Remove(node);
            if (CurrentNode is not null)
            {
                CurrentNode.Children.Remove(node);
            }

            StatusText = $"已{actionLabel}：{node.Name}（釋放 {ByteSizeFormatter.Format(result.FreedBytes)}）";
        }
        else
        {
            var reason = result.Errors.FirstOrDefault() ?? "檔案可能被鎖定或權限不足。";
            StatusText = $"無法刪除 {node.Name}：{reason}";
        }
    }

    private void SyncBreadcrumbs()
    {
        Breadcrumbs.Clear();
        foreach (var node in _breadcrumbs)
        {
            Breadcrumbs.Add(node);
        }
    }

    private void ShowNode(DiskTreeNode node)
    {
        CurrentNode = node;
        CurrentChildren.Clear();
        foreach (var child in node.Children)
        {
            CurrentChildren.Add(child);
        }
    }
}
