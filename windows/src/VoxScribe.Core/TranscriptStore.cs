using VoxScribe.Abstractions;
using System.Text.Json;
using System.Text.Json.Serialization;
using VoxScribe.Dictionary;

namespace VoxScribe.Core;

/// <summary>One saved dictation.</summary>
public sealed record TranscriptRecord
{
    /// <summary>Stable identity, so one entry can be deleted without matching on its text.</summary>
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>When the key was released.</summary>
    public DateTimeOffset At { get; init; }

    /// <summary>How long the key was held.</summary>
    public double AudioSeconds { get; init; }

    /// <summary>Release to finished text — the wait actually felt.</summary>
    public double ProcessingSeconds { get; init; }

    /// <summary>The final text, after corrections.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Corrections that fired, if any.</summary>
    public IReadOnlyList<AppliedCorrection>? Corrections { get; init; }

    /// <summary>
    /// Dictionary-corrected text before the cleanup model rewrote it; null when no cleanup
    /// rewrote anything. Old lines deserialize with null, which is the same thing.
    /// </summary>
    public string? RawText { get; init; }

    /// <summary>How long cleanup took; null when no cleanup ran (and on lines written before it was recorded).</summary>
    public double? CleanupSeconds { get; init; }

    /// <summary>True when cleanup fell back to the raw text; null when no cleanup ran.</summary>
    public bool? CleanupFailed { get; init; }

    /// <summary>
    /// True for an Edit-chord rewrite rather than a dictation; null (not false) on every
    /// older line, which read exactly the same before this existed.
    /// </summary>
    public bool? Edited { get; init; }

    /// <summary>The line the history keeps for a finished dictation.</summary>
    public static TranscriptRecord From(DictationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new TranscriptRecord
        {
            At = result.At,
            AudioSeconds = result.AudioDuration.TotalSeconds,
            ProcessingSeconds = result.ProcessingTime.TotalSeconds,
            Text = result.Text,
            Corrections = result.Corrections.Count > 0 ? result.Corrections : null,
            RawText = result.RawText,
            CleanupSeconds = result.CleanupTime?.TotalSeconds,
            CleanupFailed = result.CleanupFailed,
            Edited = result.Edited ? true : null,
        };
    }
}

/// <summary>
/// Transcript history, appended to a JSONL file.
/// </summary>
/// <remarks>
/// <para>
/// One JSON object per line rather than one big array: appending a line is cheap and a
/// truncated write costs one record rather than the whole file. Deleting requires a rewrite,
/// which is fine — it is rare and the file is small.
/// </para>
/// <para>
/// Serialization is source-generated (<see cref="TranscriptJsonContext"/>) so this survives
/// trimming and single-file publishing, where reflection-based JSON quietly stops working.
/// </para>
/// </remarks>
public sealed class TranscriptStore
{
    private readonly string _path;
    private readonly Lock _writing = new();

    // Replaced, never mutated: the engine adds from a worker thread while a view enumerates.
    private volatile TranscriptRecord[] _records = [];

    /// <summary>Opens the history at <paramref name="path"/>, empty for now when another program holds it.</summary>
    public TranscriptStore(string path)
    {
        _path = path;
        try
        {
            Reload();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Read later by Recover, or by the first change: nothing is written before that.
        }
    }

    /// <summary>False while the file is there and has never been read. What is dictated meanwhile waits in memory.</summary>
    public bool WasRead { get; private set; }

    /// <summary>Tries once more to read a file that was held at launch. Does nothing once it was read.</summary>
    public void Recover()
    {
        lock (_writing)
        {
            if (WasRead || !TryLoad()) return;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>One try, under <see cref="_writing"/>.</summary>
    private bool TryLoad()
    {
        try
        {
            Load(File.ReadAllText);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The default location.</summary>
    public static string DefaultPath => DataDirectory.File("transcripts.jsonl");

    /// <summary>Every record, newest first. A snapshot: later changes do not touch it.</summary>
    public IReadOnlyList<TranscriptRecord> Records => _records;

    /// <summary>Raised whenever the history changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Re-reads the file.</summary>
    public void Reload()
    {
        lock (_writing) Load(path => AtomicFile.Read(path));
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Load(Func<string, string> read)
    {
        var records = new List<TranscriptRecord>();

        if (File.Exists(_path))
        {
            using var lines = new StringReader(read(_path));
            while (lines.ReadLine() is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;

                // A single corrupt line must not destroy the whole history — skip it and
                // keep everything else.
                try
                {
                    var record = JsonSerializer.Deserialize(line, TranscriptJsonContext.Default.TranscriptRecord);
                    if (record is not null) records.Add(record);
                }
                catch (JsonException)
                {
                    // Skip.
                }
            }
        }

        records.Reverse();   // newest first, which is how the list reads

        // Dictated while the file was held: it goes after what the file has.
        var waiting = WasRead ? [] : _records;
        if (waiting.Length > 0) File.AppendAllText(_path, Lines(waiting));

        _records = [.. waiting, .. records];
        WasRead = true;
    }

    /// <summary>Oldest first, as on disk, so a plain append stays correct next time.</summary>
    private static string Lines(TranscriptRecord[] records) => string.Concat(records
        .AsEnumerable()
        .Reverse()
        .Select(r => JsonSerializer.Serialize(r, TranscriptJsonContext.Default.TranscriptRecord) + Environment.NewLine));

    /// <summary>Appends a record.</summary>
    public void Add(TranscriptRecord record)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        lock (_writing)
        {
            if (WasRead || TryLoad()) File.AppendAllText(_path, Lines([record]));
            _records = [record, .. _records];
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Deletes one record.</summary>
    public void Remove(Guid id) => Rewrite(records => [.. records.Where(r => r.Id != id)]);

    /// <summary>Replaces the record with the same id; a record deleted meanwhile stays deleted.</summary>
    public void Update(TranscriptRecord record) =>
        Rewrite(records => [.. records.Select(r => r.Id == record.Id ? record : r)]);

    /// <summary>Deletes everything.</summary>
    public void Clear() => Rewrite(_ => []);

    /// <summary>Case-insensitive search over transcript text.</summary>
    public IReadOnlyList<TranscriptRecord> Search(string query)
    {
        var trimmed = query.Trim();
        if (trimmed.Length == 0) return _records;

        return _records
            .Where(r => r.Text.Contains(trimmed, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private void Rewrite(Func<TranscriptRecord[], TranscriptRecord[]> change)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        // Held at launch: shown even if the save that follows is refused.
        if (!WasRead) Reload();

        lock (_writing)
        {
            // The file first: when it is refused, the list still shows what is saved.
            var changed = change(_records);
            AtomicFile.Write(_path, Lines(changed));
            _records = changed;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// Source-generated JSON for the transcript store.
/// </summary>
/// <remarks>
/// Reflection-based serialization breaks under trimming and is flagged by the single-file
/// analyzer. Generating it keeps the published binary honest.
/// </remarks>
[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(TranscriptRecord))]
[JsonSerializable(typeof(AppliedCorrection))]
public sealed partial class TranscriptJsonContext : JsonSerializerContext;
