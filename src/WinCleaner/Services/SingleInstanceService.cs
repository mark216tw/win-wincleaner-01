using System.IO;
using System.IO.Pipes;

namespace Com.WinCleaner.Services;

public sealed class SingleInstanceService : IDisposable
{
    private const string MutexName = @"Global\Com.WinCleaner.SingleInstance";
    private const string PipeName = "Com.WinCleaner.ActivatePipe";

    private Mutex? _mutex;
    private CancellationTokenSource? _cts;
    private bool _ownsMutex;

    public bool IsOwner => _ownsMutex;

    public bool TryAcquire()
    {
        try
        {
            _mutex = new Mutex(true, MutexName, out var createdNew);
            _ownsMutex = createdNew;
            return createdNew;
        }
        catch (UnauthorizedAccessException)
        {
            _ownsMutex = false;
            return false;
        }
    }

    public void StartListening(Action onActivateRequested)
    {
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(
                        PipeName,
                        PipeDirection.In,
                        1,
                        PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);

                    await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                    using var reader = new StreamReader(server);
                    var message = await reader.ReadLineAsync(token).ConfigureAwait(false);
                    if (string.Equals(message, "ACTIVATE", StringComparison.Ordinal))
                    {
                        onActivateRequested();
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // 忽略單次管道錯誤，持續等待下一個喚醒請求
                }
            }
        }, token);
    }

    public static void SignalExistingInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1000);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine("ACTIVATE");
        }
        catch
        {
            // 若既有實例正關閉中，安全忽略
        }
    }

    public void Release()
    {
        if (_ownsMutex && _mutex is not null)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch
            {
                // 忽略跨執行緒釋放例外
            }

            _ownsMutex = false;
        }

        _mutex?.Dispose();
        _mutex = null;
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;

        Release();
    }
}
