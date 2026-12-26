using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using VoxScribe.Abstractions;

namespace VoxScribe.Core;

/// <summary>What became of a dictation sent to an Orca chat.</summary>
public enum OrcaDelivery
{
    /// <summary>Orca took the message.</summary>
    Delivered,

    /// <summary>No chat to send to: you have not written in an Orca chat yet.</summary>
    NoTarget,

    /// <summary>The CLI refused or could not be run. Nothing was typed anywhere.</summary>
    Failed,
}

/// <summary>Talks to Orca. The app's is <see cref="OrcaCli"/>.</summary>
public interface IOrcaClient
{
    /// <summary>Sends <paramref name="text"/> to the chat <paramref name="sessionId"/>.</summary>
    /// <returns>Null when Orca took it, else why not, in a few words.</returns>
    Task<string?> SendAsync(string sessionId, string text, CancellationToken cancellationToken);

    /// <summary>The chat's repo and title, for Settings, or null when Orca does not know it.</summary>
    Task<string?> DescribeAsync(string sessionId, CancellationToken cancellationToken);
}

/// <summary>
/// The Orca chord's target: the last Orca chat you wrote in, never a worker.
/// </summary>
/// <remarks>
/// <para>
/// The voxscribe plugin's <c>UserPromptSubmit</c> hook appends one line to
/// <c>prompts.jsonl</c> for every prompt in an Orca chat: the chat's Orca session id, the time,
/// and the first characters of the prompt. It decides nothing. Every rule is here.
/// </para>
/// <para>
/// Orca's own messages also reach a chat as prompts: a worker's dispatch preamble and the
/// orchestration mail a coordinator receives. Those lines are skipped, so a worker started
/// after your last message never becomes the target.
/// </para>
/// </remarks>
public sealed partial class OrcaChat
{
    /// <summary>How much of the log's end is read. Far more than one line.</summary>
    private const int TailBytes = 64 * 1024;

    /// <summary>Past this size the log is cut down to its tail.</summary>
    private const int TrimAbove = 1024 * 1024;

    private readonly string _directory;
    private readonly IOrcaClient _orca;

    /// <param name="directory">Where the hook writes; <see cref="DefaultDirectory"/> in the app.</param>
    /// <param name="orca">Sends the message; <see cref="OrcaCli"/> in the app.</param>
    public OrcaChat(string directory, IOrcaClient orca)
    {
        _directory = directory;
        _orca = orca;
    }

    /// <summary>The folder the plugin hook writes.</summary>
    public static string DefaultDirectory => DataDirectory.File("orca");

    private string Log => Path.Combine(_directory, "prompts.jsonl");

    /// <summary>An Orca session id becomes a CLI argument: only a plain id, never one that reads as a flag.</summary>
    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex SessionId();

    /// <summary>
    /// Whether a prompt was written by Orca, not by you: a worker's dispatch preamble, or
    /// orchestration mail delivered to a chat, or the resume prompt Orca sends to every chat it
    /// cut off when it restarts. Orca's own copy of this rule lives in its <c>app.asar</c>.
    /// </summary>
    public static bool IsFromOrca(string head) =>
        head.StartsWith("──── From:", StringComparison.Ordinal)
        || head.StartsWith("Orca restarted", StringComparison.Ordinal)
        || head.StartsWith("You are working inside Orca", StringComparison.Ordinal)
        || head.Contains("You are a dispatched worker", StringComparison.Ordinal);

    /// <summary>
    /// The chat of the newest line in <paramref name="lines"/> that you wrote, or null.
    /// Malformed lines are skipped.
    /// </summary>
    public static string? LastChat(IEnumerable<string> lines)
    {
        string? best = null;
        long bestTs = long.MinValue;
        foreach (var line in lines)
        {
            if (Parse(line) is not { } entry) continue;
            if (IsFromOrca(entry.Head)) continue;
            if (entry.Ts < bestTs) continue;
            best = entry.Session;
            bestTs = entry.Ts;
        }

        return best;
    }

    private static (string Session, long Ts, string Head)? Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("orca_session_id", out var s) || s.ValueKind != JsonValueKind.String) return null;
            var session = s.GetString()!;
            if (!SessionId().IsMatch(session)) return null;
            if (!root.TryGetProperty("ts", out var t) || t.ValueKind != JsonValueKind.Number || !t.TryGetInt64(out var ts)) return null;
            var head = root.TryGetProperty("head", out var h) && h.ValueKind == JsonValueKind.String
                ? h.GetString()!
                : string.Empty;
            return (session, ts, head);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // Not JSON, or a text cut in the middle of an emoji, which GetString refuses.
            return null;
        }
    }

    /// <summary>The chat the Orca chord sends to now, or null.</summary>
    public string? Target()
    {
        try
        {
            if (!File.Exists(Log)) return null;
            return LastChat(ReadTail());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The log's last lines. A first line cut in half is malformed and skipped.</summary>
    private string[] ReadTail()
    {
        string text;
        long length;
        using (var stream = new FileStream(Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            length = stream.Length;
            var start = Math.Max(0, length - TailBytes);
            stream.Seek(start, SeekOrigin.Begin);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            text = reader.ReadToEnd();
        }

        var lines = text.Split('\n');
        if (length > TrimAbove) Trim(text);
        return lines;
    }

    /// <summary>
    /// Cuts the log down to its tail. A prompt the hook appends during the rewrite can be lost;
    /// that costs at most one stale target, until your next prompt. A failed trim changes
    /// nothing: the tail is already read, and the next read tries again.
    /// </summary>
    private void Trim(string tail)
    {
        var firstBreak = tail.IndexOf('\n', StringComparison.Ordinal);
        try
        {
            File.WriteAllText(Log, firstBreak < 0 ? string.Empty : tail[(firstBreak + 1)..]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// What Settings shows under the Orca chord: the chat it would send to now, in words. Never
    /// throws.
    /// </summary>
    public async Task<string> DescribeTargetAsync(CancellationToken cancellationToken)
    {
        if (Target() is not { } session) return "Target: none yet — write in an Orca chat first.";

        string? name;
#pragma warning disable CA1031 // any failure of the CLI must stay inside Vox-Scribe
        try
        {
            name = await _orca.DescribeAsync(session, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            name = null;
        }
#pragma warning restore CA1031

        return name is null
            ? $"Target: chat {session} (Orca does not list it now — is Orca running?)"
            : $"Target: {name}";
    }

    /// <summary>Sends <paramref name="text"/> to <see cref="Target"/>. Never throws.</summary>
    public async Task<(OrcaDelivery Outcome, string? Error)> TryDeliverAsync(string text, CancellationToken cancellationToken)
    {
        if (Target() is not { } session) return (OrcaDelivery.NoTarget, null);

        string? error;
#pragma warning disable CA1031 // any failure of the CLI must stay inside Vox-Scribe
        try
        {
            error = await _orca.SendAsync(session, text, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            error = e.Message;
        }
#pragma warning restore CA1031

        return error is null ? (OrcaDelivery.Delivered, null) : (OrcaDelivery.Failed, error);
    }
}
