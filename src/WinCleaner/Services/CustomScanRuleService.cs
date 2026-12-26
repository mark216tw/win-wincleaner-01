using System.IO;
using System.Text.Json;
using Com.WinCleaner.Helpers;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.Services;

public sealed class CustomScanRuleService : ICustomScanRuleService
{
    private readonly string _filePath;
    private readonly ILogger<CustomScanRuleService> _logger;
    private readonly List<CustomScanRule> _rules = [];
    private readonly object _lock = new();

    public CustomScanRuleService(ILogger<CustomScanRuleService> logger, string? storageDirectory = null)
    {
        _logger = logger;
        var appDataDir = string.IsNullOrWhiteSpace(storageDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinCleaner")
            : storageDirectory;
        _filePath = Path.Combine(appDataDir, "custom_rules.json");
    }

    public IReadOnlyList<CustomScanRule> Rules
    {
        get
        {
            lock (_lock)
            {
                return _rules.ToList();
            }
        }
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            await using var stream = File.OpenRead(_filePath);
            var loaded = await JsonSerializer.DeserializeAsync(
                stream,
                WinCleanerJsonContext.Default.ListCustomScanRule,
                cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                _rules.Clear();
                if (loaded is not null)
                {
                    _rules.AddRange(loaded);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "讀取自訂掃描規則失敗：{Path}", _filePath);
        }
    }

    public async Task AddOrUpdateAsync(CustomScanRule rule, CancellationToken cancellationToken = default)
    {
        lock (_lock)
        {
            var index = _rules.FindIndex(r => string.Equals(r.Id, rule.Id, StringComparison.Ordinal));
            if (index >= 0)
            {
                _rules[index] = rule;
            }
            else
            {
                _rules.Add(rule);
            }
        }

        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveAsync(string ruleId, CancellationToken cancellationToken = default)
    {
        var removed = false;
        lock (_lock)
        {
            removed = _rules.RemoveAll(r => string.Equals(r.Id, ruleId, StringComparison.Ordinal)) > 0;
        }

        if (removed)
        {
            await SaveAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            List<CustomScanRule> snapshot;
            lock (_lock)
            {
                snapshot = _rules.ToList();
            }

            await AtomicFileWriter.WriteJsonAsync(
                _filePath,
                snapshot,
                WinCleanerJsonContext.Default.ListCustomScanRule,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "儲存自訂掃描規則失敗：{Path}", _filePath);
        }
    }
}
