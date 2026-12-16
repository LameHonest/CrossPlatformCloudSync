using Avalonia.Threading;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace CrossPlatformCloudSync.Desktop;

internal enum LaunchStatus { Open, Forwarded, Busy, Unavailable }

internal static class SingleInstance
{
    // Keep the old wire format so an upgrade can still activate a running copy.
    static string PipeName(string directory) =>
        "gamesync-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(directory)))[..24];

    static FileStream? TryAcquire(string directory)
    {
        try
        {
            return new FileStream(Path.Join(directory, "instance.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException e) when (!OperatingSystem.IsWindows() || (e.HResult & 0xffff) is 32 or 33)
        {
            return null;
        }
    }

    public static LaunchStatus Enter(string directory, out FileStream? lease, Action<string>? notify = null)
    {
        lease = null;
        try
        {
            Directory.CreateDirectory(directory);
            lease = TryAcquire(directory);
            if (lease != null) return LaunchStatus.Open;

            try
            {
                (notify ?? Notify)(PipeName(directory));
                return LaunchStatus.Forwarded;
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or TimeoutException)
            {
                // The owner may have exited while we connected. Only a new exclusive lock permits startup.
                lease = TryAcquire(directory);
                return lease == null ? LaunchStatus.Busy : LaunchStatus.Open;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return LaunchStatus.Unavailable;
        }
    }

    static void Notify(string pipe)
    {
        using var client = new NamedPipeClientStream(".", pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        client.Connect(5000);
        client.WriteByte(1);
    }

    public static async Task Listen(string directory, Action activate, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(PipeName(directory), PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(ct);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(2000);
                var signal = new byte[1];
                if (await server.ReadAsync(signal, timeout.Token) == 1 && signal[0] == 1) Dispatcher.UIThread.Post(activate);
            }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { await Task.Delay(500); }
        }
    }
}
