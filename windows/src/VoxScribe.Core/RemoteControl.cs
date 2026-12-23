using System.Diagnostics;
using System.IO.Pipes;

namespace VoxScribe.Core;

/// <summary>What another launch of the app can ask the running copy to do.</summary>
public enum RemoteAction
{
    /// <summary>Start a dictation, or finish the one in progress.</summary>
    Dictate,

    /// <summary>The same for a command.</summary>
    Command,

    /// <summary>Finish the recording.</summary>
    Stop,

    /// <summary>Throw the recording away.</summary>
    Cancel,
}

/// <summary>
/// Lets <c>VoxScribe.App.exe --dictate</c> drive the running copy: a Stream Deck key, a script.
/// </summary>
/// <remarks>
/// A pipe only this Windows account can open, and arguments rather than a <c>voxscribe://</c>
/// link: any web page can open a link, and this starts a microphone.
/// </remarks>
public sealed class RemoteControl : IDisposable
{
    /// <summary>The pipe of the running copy.</summary>
    /// <remarks>Per Windows session: two signed-in users each reach their own copy.</remarks>
    public static string DefaultPipe { get; } = $"VoxScribe.Control.{Process.GetCurrentProcess().SessionId}";

    private static readonly TimeSpan ReadLimit = TimeSpan.FromSeconds(1);
    private const int ConnectMilliseconds = 1000;

    private readonly CancellationTokenSource _stopping = new();

    /// <summary>Listens until disposed.</summary>
    public RemoteControl(Action<RemoteAction> act, string? pipe = null) =>
        _ = Task.Run(() => ListenAsync(act, pipe ?? DefaultPipe, _stopping.Token));

    /// <summary>The action named by <paramref name="args"/>, or null.</summary>
    public static RemoteAction? Parse(IEnumerable<string> args)
    {
        foreach (var arg in args)
        {
            foreach (var action in Enum.GetValues<RemoteAction>())
                if (string.Equals(arg, $"--{action}", StringComparison.OrdinalIgnoreCase)) return action;
        }

        return null;
    }

    /// <summary>Asks the running copy; false when there is none.</summary>
    public static bool Send(RemoteAction action, string? pipe = null)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipe ?? DefaultPipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(ConnectMilliseconds);
            client.WriteByte((byte)action);
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static async Task ListenAsync(Action<RemoteAction> act, string pipe, CancellationToken stopping)
    {
        var one = new byte[1];
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                using var server = new NamedPipeServerStream(
                    pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(stopping).ConfigureAwait(false);

                // A client that connects and says nothing must not hold the pipe.
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                limit.CancelAfter(ReadLimit);
                if (await server.ReadAsync(one, limit.Token).ConfigureAwait(false) == 1 && Enum.IsDefined((RemoteAction)one[0]))
                    act((RemoteAction)one[0]);
            }
            catch (OperationCanceledException)
            {
                // Stopping, or a silent client: the loop condition tells which.
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The name is taken or the client vanished. Not a tight loop, whichever it is.
                try { await Task.Delay(ReadLimit, stopping).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stopping.Cancel();
        _stopping.Dispose();
    }
}
