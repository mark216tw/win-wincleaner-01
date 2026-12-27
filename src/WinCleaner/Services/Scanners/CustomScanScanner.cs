using System.IO;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;

namespace Com.WinCleaner.Services.Scanners;

public sealed class CustomScanScanner : IScannerService
{
    private readonly ICustomScanRuleService _ruleService;
    private readonly IExclusionService _exclusionService;

    public CustomScanScanner(ICustomScanRuleService ruleService, IExclusionService exclusionService)
    {
        _ruleService = ruleService;
        _exclusionService = exclusionService;
    }

    public Task<ScanResult> ScanAsync(
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var items = new List<ScanItem>();
            var warnings = new List<string>();
            long totalBytes = 0;
            var skipped = 0;

            var enabledRules = _ruleService.Rules.Where(r => r.IsEnabled).ToList();
            if (enabledRules.Count == 0)
            {
                warnings.Add("尚未啟用任何自訂掃描規則，請先新增或勾選啟用規則。");
                return new ScanResult { Warnings = warnings };
            }

            for (var rIdx = 0; rIdx < enabledRules.Count; rIdx++)
            {
                var rule = enabledRules[rIdx];
                var ruleStart = 100.0 * rIdx / enabledRules.Count;
                var ruleEnd = 100.0 * (rIdx + 1) / enabledRules.Count;
                var ruleProgress = DirectoryScanHelper.CreateStageProgress(progress, ruleStart, ruleEnd);
                cancellationToken.ThrowIfCancellationRequested();
                if (!Directory.Exists(rule.FolderPath))
                {
                    warnings.Add($"找不到資料夾：{rule.FolderPath}（規則：{rule.Name}）");
                    progress?.Report(new ScanProgress($"略過規則：{rule.Name}", items.Count, totalBytes, Math.Round(ruleEnd, 1)));
                    continue;
                }

                var extensions = ParseExtensions(rule.Extensions);
                var minBytes = rule.MinSizeMb * 1024L * 1024L;
                var cutoff = rule.MinDaysSinceAccess > 0
                    ? DateTime.Now.AddDays(-rule.MinDaysSinceAccess)
                    : (DateTime?)null;

                var option = rule.IncludeSubdirectories
                    ? SearchOption.AllDirectories
                    : SearchOption.TopDirectoryOnly;

                var stack = new Stack<DirectoryInfo>();
                stack.Push(new DirectoryInfo(rule.FolderPath));

                while (stack.Count > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var dirInfo = stack.Pop();
                    var dir = dirInfo.FullName;
                    if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0 ||
                        _exclusionService.IsExcluded(dir))
                    {
                        skipped++;
                        continue;
                    }

                    try
                    {
                        foreach (var entry in dirInfo.EnumerateFileSystemInfos())
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (entry is DirectoryInfo subDir)
                            {
                                if (option == SearchOption.AllDirectories &&
                                    (subDir.Attributes & FileAttributes.ReparsePoint) == 0)
                                {
                                    stack.Push(subDir);
                                }

                                continue;
                            }

                            if (entry is not FileInfo info)
                            {
                                continue;
                            }

                            if (_exclusionService.IsExcluded(info.FullName))
                            {
                                skipped++;
                                continue;
                            }

                            try
                            {
                                if (extensions.Count > 0 && !extensions.Contains(info.Extension))
                                {
                                    continue;
                                }

                                if (info.Length < minBytes)
                                {
                                    continue;
                                }

                                if (cutoff.HasValue && info.LastAccessTime > cutoff.Value)
                                {
                                    continue;
                                }

                                items.Add(new ScanItem
                                {
                                    IsSelected = rule.RiskLevel == RiskLevel.Safe,
                                    FullPath = info.FullName,
                                    DisplayName = info.Name,
                                    GroupName = rule.Name,
                                    Category = ScanCategory.Custom,
                                    RiskLevel = rule.RiskLevel,
                                    SizeBytes = info.Length,
                                    LastAccessTime = info.LastAccessTime,
                                    Reason = $"符合自訂規則「{rule.Name}」"
                                });
                                totalBytes += info.Length;
                                if (items.Count % 40 == 0)
                                {
                                    ruleProgress?.Report(new ScanProgress(dir, items.Count, totalBytes));
                                }
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                                skipped++;
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        skipped++;
                    }
                }
            }

            progress?.Report(new ScanProgress("自訂掃描完成", items.Count, totalBytes, 100));
            return new ScanResult
            {
                Items = items.OrderByDescending(i => i.SizeBytes).ToList(),
                Warnings = warnings,
                SkippedCount = skipped
            };
        }, cancellationToken);
    }

    private static HashSet<string> ParseExtensions(string raw)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return result;
        }

        foreach (var part in raw.Split([';', ',', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            var cleaned = part.Trim().TrimStart('*');
            if (!string.IsNullOrWhiteSpace(cleaned))
            {
                result.Add(cleaned.StartsWith('.') ? cleaned : "." + cleaned);
            }
        }

        return result;
    }
}
