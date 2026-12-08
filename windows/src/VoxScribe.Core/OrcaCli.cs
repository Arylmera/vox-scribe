using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace VoxScribe.Core;

/// <summary>
/// The real sender: <c>orca agent send</c>. Orca puts the message in the chat itself, so no
/// window comes forward and no key is typed.
/// </summary>
/// <remarks>
/// <c>orca.exe</c> from PATH (the Orca installer adds its folder), else its default install
/// folder. Never <c>orca.cmd</c>: a batch file would route the dictated text through cmd.exe's
/// parsing.
/// </remarks>
public sealed class OrcaCli : IOrcaSender
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private static IEnumerable<string> Candidates()
    {
        yield return "orca.exe";
        if (Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } local)
            yield return Path.Combine(local, "Programs", "orca", "resources", "bin", "orca.exe");
    }

    /// <inheritdoc />
    public async Task<string?> SendAsync(string sessionId, string text, CancellationToken cancellationToken)
    {
        foreach (var exe in Candidates())
        {
            var info = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var a in new[] { "agent", "send", "--id", $"orca_session_id:{sessionId}", "--text", text })
                info.ArgumentList.Add(a);

            Process? process;
            try
            {
                process = Process.Start(info);
            }
            catch (Win32Exception)
            {
                continue;
            }

            if (process is null) continue;

            using (process)
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(Timeout);
                var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
                try
                {
                    await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    process.Kill(entireProcessTree: true);
                    cancellationToken.ThrowIfCancellationRequested();
                    return "Orca did not answer";
                }

                var output = (await stdout.ConfigureAwait(false)).Trim();
                var error = (await stderr.ConfigureAwait(false)).Trim();
                if (process.ExitCode == 0) return null;
                var why = error.Length > 0 ? error : output;
                return why.Length > 0 ? FirstLine(why) : $"orca exited with {process.ExitCode}";
            }
        }

        return "orca was not found";
    }

    private static string FirstLine(string text)
    {
        var end = text.IndexOfAny(['\r', '\n']);
        return end < 0 ? text : text[..end];
    }
}
