using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace VoxScribe.Core;

/// <summary>
/// The real Orca client: the <c>orca</c> CLI. <c>orca agent send</c> puts the message in the
/// chat itself, so no window comes forward and no key is typed.
/// </summary>
/// <remarks>
/// <c>orca.exe</c> from PATH (the Orca installer adds its folder), else its default install
/// folder. Never <c>orca.cmd</c>: a batch file would route the dictated text through cmd.exe's
/// parsing.
/// </remarks>
public sealed class OrcaCli : IOrcaClient
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>Longest chat title shown in Settings.</summary>
    private const int MaxTitle = 60;

    private static IEnumerable<string> Candidates()
    {
        yield return "orca.exe";
        if (Environment.GetEnvironmentVariable("LOCALAPPDATA") is { Length: > 0 } local)
            yield return Path.Combine(local, "Programs", "orca", "resources", "bin", "orca.exe");
    }

    /// <inheritdoc />
    public async Task<string?> SendAsync(string sessionId, string text, CancellationToken cancellationToken)
    {
        var (code, output, error) = await RunAsync(SendArguments(sessionId, text), cancellationToken).ConfigureAwait(false);
        if (code == 0) return null;
        var why = error.Length > 0 ? error : output;
        return why.Length > 0 ? FirstLine(why) : $"orca exited with {code}";
    }

    /// <summary>
    /// The <c>orca agent send</c> arguments. Values are joined to their flag with <c>=</c>: a
    /// dictation that starts with <c>--</c> (say "--now") would otherwise be read as a flag.
    /// </summary>
    public static IReadOnlyList<string> SendArguments(string sessionId, string text) =>
        ["agent", "send", $"--id=orca_session_id:{sessionId}", $"--text={text}"];

    /// <inheritdoc />
    public async Task<string?> DescribeAsync(string sessionId, CancellationToken cancellationToken)
    {
        var (code, output, _) = await RunAsync(["agent", "list", "--json"], cancellationToken).ConfigureAwait(false);
        return code == 0 ? Describe(output, sessionId) : null;
    }

    /// <summary>
    /// "repo · title" for <paramref name="sessionId"/> in an <c>orca agent list --json</c>
    /// answer, or null when it is not there or the answer is not readable.
    /// </summary>
    public static string? Describe(string json, string sessionId)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("result", out var result)
                || !result.TryGetProperty("agents", out var agents)
                || agents.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var agent in agents.EnumerateArray())
            {
                if (agent.ValueKind != JsonValueKind.Object) continue;
                if (!agent.TryGetProperty("orcaSessionId", out var id) || id.ValueKind != JsonValueKind.String) continue;
                if (!string.Equals(id.GetString(), sessionId, StringComparison.Ordinal)) continue;

                var repo = Text(agent, "repo");
                var title = Text(agent, "title").ReplaceLineEndings(" ").Trim();
                if (title.Length > MaxTitle) title = title[..MaxTitle].TrimEnd() + "…";
                return repo.Length > 0 && title.Length > 0 ? $"{repo} · {title}" : repo + title;
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    private static async Task<(int Code, string Output, string Error)> RunAsync(
        IReadOnlyList<string> args, CancellationToken cancellationToken)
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
            foreach (var a in args) info.ArgumentList.Add(a);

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
                    return (1, string.Empty, "Orca did not answer");
                }

                return (process.ExitCode, (await stdout.ConfigureAwait(false)).Trim(), (await stderr.ConfigureAwait(false)).Trim());
            }
        }

        return (1, string.Empty, "orca was not found");
    }

    private static string FirstLine(string text)
    {
        var end = text.IndexOfAny(['\r', '\n']);
        return end < 0 ? text : text[..end];
    }
}
