using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Com.WinCleaner.Helpers;
using Com.WinCleaner.Models;
using Com.WinCleaner.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.Services;

public sealed class ExclusionService : IExclusionService
{
    private const string QuarantineFolderSegment = @"\.WinCleanerQuarantine\";
    private const string QuarantineFolderSuffix = @"\.WinCleanerQuarantine";
    private static readonly TimeSpan RegexMatchTimeout = TimeSpan.FromMilliseconds(100);

    private static readonly string[] HardProtectedPrefixesWithSep = BuildHardProtectedPrefixesWithSep();

    private readonly string _filePath;
    private readonly ILogger<ExclusionService> _logger;
    private readonly List<ExclusionRule> _rules = [];
    private readonly object _lock = new();
    private volatile CompiledRules _compiled = CompiledRules.Empty;

    public ExclusionService(ILogger<ExclusionService> logger, string? storageDirectory = null)
    {
        _logger = logger;
        var appDataDir = string.IsNullOrWhiteSpace(storageDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinCleaner")
            : storageDirectory;
        _filePath = Path.Combine(appDataDir, "exclusions.json");
    }

    private static string[] BuildHardProtectedPrefixesWithSep()
    {
        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(windowsDir))
        {
            windowsDir = @"C:\Windows";
        }

        var selfDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "WinCleaner");

        return
        [
            EnsureTrailingSeparator(Path.Combine(windowsDir, "System32")),
            EnsureTrailingSeparator(Path.Combine(windowsDir, "SysWOW64")),
            EnsureTrailingSeparator(Path.Combine(windowsDir, "WinSxS")),
            EnsureTrailingSeparator(Path.Combine(windowsDir, "SystemApps")),
            EnsureTrailingSeparator(selfDataDir)
        ];
    }

    public IReadOnlyList<ExclusionRule> Rules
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
                WinCleanerJsonContext.Default.ListExclusionRule,
                cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                _rules.Clear();
                if (loaded is not null)
                {
                    _rules.AddRange(loaded);
                }

                _compiled = CompileSnapshot(_rules);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "讀取白名單失敗：{Path}", _filePath);
        }
    }

    public async Task AddRuleAsync(
        string pattern,
        bool isDirectory,
        string description = "",
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return;
        }

        var normalized = NormalizePath(pattern);
        lock (_lock)
        {
            if (_rules.Any(r => string.Equals(r.Pattern, normalized, StringComparison.OrdinalIgnoreCase)))
            {
                return;
            }

            _rules.Add(new ExclusionRule
            {
                Pattern = normalized,
                IsDirectory = isDirectory,
                Description = string.IsNullOrWhiteSpace(description) ? "使用者自訂排除" : description,
                AddedAtUtc = DateTime.UtcNow
            });
            _compiled = CompileSnapshot(_rules);
        }

        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task RemoveRuleAsync(string pattern, CancellationToken cancellationToken = default)
    {
        var normalized = NormalizePath(pattern);
        var removed = false;
        lock (_lock)
        {
            removed = _rules.RemoveAll(r =>
                string.Equals(r.Pattern, normalized, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                _compiled = CompileSnapshot(_rules);
            }
        }

        if (removed)
        {
            await SaveAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public bool IsExcluded(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        var normalized = NormalizePath(path);
        return IsExcludedNormalized(normalized.AsSpan());
    }

    public bool IsExcludedNormalized(ReadOnlySpan<char> normalizedPath)
    {
        var trimmed = normalizedPath.TrimEnd('\\');
        if (trimmed.IsWhiteSpace())
        {
            return true;
        }

        // 硬保護：磁碟機根目錄（例如 C:）永遠排除
        if (trimmed.Length == 2 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':')
        {
            return true;
        }

        // 硬保護：隔離區目錄本身永遠排除
        if (trimmed.Contains(QuarantineFolderSegment, StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(QuarantineFolderSuffix, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var prefixWithSep in HardProtectedPrefixesWithSep)
        {
            if (IsUnderPrefix(trimmed, prefixWithSep))
            {
                return true;
            }
        }

        var snapshot = _compiled;
        if (snapshot.ExactPaths.Count > 0 && snapshot.ExactPathsLookup.Contains(trimmed))
        {
            return true;
        }

        foreach (var dirPrefixWithSep in snapshot.DirectoryPrefixesWithSep)
        {
            if (IsUnderPrefix(trimmed, dirPrefixWithSep))
            {
                return true;
            }
        }

        if (snapshot.WildcardRegexes.Length > 0)
        {
            var fileName = Path.GetFileName(trimmed);
            foreach (var regex in snapshot.WildcardRegexes)
            {
                try
                {
                    if (regex.IsMatch(trimmed) || regex.IsMatch(fileName))
                    {
                        return true;
                    }
                }
                catch (RegexMatchTimeoutException)
                {
                    // 比對逾時時採取保守保護，視為排除避免誤刪
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsUnderPrefix(ReadOnlySpan<char> path, string prefixWithSep)
    {
        var prefix = prefixWithSep.AsSpan(0, prefixWithSep.Length - 1);
        return path.Equals(prefix, StringComparison.OrdinalIgnoreCase) ||
               path.StartsWith(prefixWithSep, StringComparison.OrdinalIgnoreCase);
    }

    private static string EnsureTrailingSeparator(string path)
    {
        var trimmed = path.TrimEnd('\\');
        return trimmed + @"\";
    }

    private static CompiledRules CompileSnapshot(List<ExclusionRule> rules)
    {
        if (rules.Count == 0)
        {
            return CompiledRules.Empty;
        }

        var exactPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dirPrefixes = new List<string>();
        var wildcards = new List<Regex>();

        foreach (var rule in rules)
        {
            var pattern = rule.Pattern;
            if (string.IsNullOrWhiteSpace(pattern))
            {
                continue;
            }

            if (pattern.Contains('*') || pattern.Contains('?'))
            {
                var regexPattern = "^" + Regex.Escape(pattern)
                    .Replace(@"\*", ".*")
                    .Replace(@"\?", ".") + "$";
                wildcards.Add(new Regex(
                    regexPattern,
                    RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant,
                    RegexMatchTimeout));
            }
            else if (rule.IsDirectory)
            {
                dirPrefixes.Add(EnsureTrailingSeparator(pattern));
            }
            else
            {
                exactPaths.Add(pattern.TrimEnd('\\'));
            }
        }

        return new CompiledRules(exactPaths, [.. dirPrefixes], [.. wildcards]);
    }

    private sealed class CompiledRules
    {
        public CompiledRules(
            HashSet<string> exactPaths,
            string[] directoryPrefixesWithSep,
            Regex[] wildcardRegexes)
        {
            ExactPaths = exactPaths;
            ExactPathsLookup = exactPaths.GetAlternateLookup<ReadOnlySpan<char>>();
            DirectoryPrefixesWithSep = directoryPrefixesWithSep;
            WildcardRegexes = wildcardRegexes;
        }

        public static CompiledRules Empty { get; } = new(
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            [],
            []);

        public HashSet<string> ExactPaths { get; }
        public HashSet<string>.AlternateLookup<ReadOnlySpan<char>> ExactPathsLookup { get; }
        public string[] DirectoryPrefixesWithSep { get; }
        public Regex[] WildcardRegexes { get; }
    }

    private static string NormalizePath(string path)
    {
        try
        {
            if (path.Contains('*') || path.Contains('?'))
            {
                return path.Trim();
            }

            return Path.GetFullPath(path.Trim()).TrimEnd('\\');
        }
        catch
        {
            return path.Trim();
        }
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            List<ExclusionRule> snapshot;
            lock (_lock)
            {
                snapshot = _rules.ToList();
            }

            await AtomicFileWriter.WriteJsonAsync(
                _filePath,
                snapshot,
                WinCleanerJsonContext.Default.ListExclusionRule,
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "儲存白名單失敗：{Path}", _filePath);
        }
    }
}
