using System.IO;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace Com.WinCleaner.Services;

public sealed class FileLoggerProvider : ILoggerProvider
{
    private const int RetentionDays = 14;
    private const long MaxFileSizeBytes = 10L * 1024 * 1024;

    private readonly string _logDir;
    private readonly Channel<string> _channel;
    private readonly Task _writerTask;
    private int _disposed;

    public FileLoggerProvider(string? logDirectory = null)
    {
        _logDir = string.IsNullOrWhiteSpace(logDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WinCleaner",
                "logs")
            : logDirectory;
        Directory.CreateDirectory(_logDir);
        CleanupOldLogs(_logDir, RetentionDays);

        _channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
        _writerTask = Task.Run(ProcessQueueAsync);
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(categoryName, _channel.Writer);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _channel.Writer.TryComplete();
        try
        {
            _writerTask.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // 結束階段忽略寫入逾時
        }
    }

    private async Task ProcessQueueAsync()
    {
        StreamWriter? writer = null;
        string? activeDateStamp = null;
        var activePartIndex = 0;
        long activeFileLength = 0;

        try
        {
            while (await _channel.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (_channel.Reader.TryRead(out var line))
                {
                    var todayStamp = DateTime.Now.ToString("yyyyMMdd");
                    if (writer is null ||
                        !string.Equals(activeDateStamp, todayStamp, StringComparison.Ordinal) ||
                        activeFileLength >= MaxFileSizeBytes)
                    {
                        if (writer is not null)
                        {
                            await writer.FlushAsync().ConfigureAwait(false);
                            await writer.DisposeAsync().ConfigureAwait(false);
                        }

                        if (!string.Equals(activeDateStamp, todayStamp, StringComparison.Ordinal))
                        {
                            activeDateStamp = todayStamp;
                            activePartIndex = 0;
                            CleanupOldLogs(_logDir, RetentionDays);
                        }
                        else
                        {
                            activePartIndex++;
                        }

                        var logPath = GetLogFilePath(_logDir, todayStamp, activePartIndex);
                        var stream = new FileStream(
                            logPath,
                            FileMode.Append,
                            FileAccess.Write,
                            FileShare.ReadWrite,
                            bufferSize: 16 * 1024,
                            useAsync: true);
                        activeFileLength = stream.Length;
                        writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                    }

                    await writer.WriteLineAsync(line).ConfigureAwait(false);
                    activeFileLength += Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;
                }

                if (writer is not null)
                {
                    await writer.FlushAsync().ConfigureAwait(false);
                }
            }
        }
        catch
        {
            // 記錄失敗不影響主流程
        }
        finally
        {
            if (writer is not null)
            {
                try
                {
                    await writer.FlushAsync().ConfigureAwait(false);
                    await writer.DisposeAsync().ConfigureAwait(false);
                }
                catch
                {
                    // 結束階段忽略釋放例外
                }
            }
        }
    }

    private static string GetLogFilePath(string logDir, string dateStamp, int partIndex)
    {
        return partIndex == 0
            ? Path.Combine(logDir, $"wincleaner-{dateStamp}.log")
            : Path.Combine(logDir, $"wincleaner-{dateStamp}.{partIndex}.log");
    }

    private static void CleanupOldLogs(string logDir, int retentionDays)
    {
        try
        {
            var cutoffUtc = DateTime.UtcNow.AddDays(-retentionDays);
            foreach (var file in Directory.EnumerateFiles(logDir, "wincleaner-*.log"))
            {
                if (File.GetLastWriteTimeUtc(file) < cutoffUtc)
                {
                    File.Delete(file);
                }
            }
        }
        catch
        {
            // 清除舊日誌失敗不影響啟動
        }
    }

    private sealed class FileLogger(string categoryName, ChannelWriter<string> writer) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var message = formatter(state, exception);
            var line = exception is null
                ? $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{logLevel}] {categoryName}: {message}"
                : $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{logLevel}] {categoryName}: {message}{Environment.NewLine}{exception}";

            writer.TryWrite(line);
        }
    }
}
