using VoxScribe.Abstractions;
using VoxScribe.Dictionary;

namespace VoxScribe.Core;

/// <summary>
/// The dictionary, persisted as a plain text file you can edit by hand.
/// </summary>
/// <remarks>
/// <para>
/// A text file rather than JSON, because the point is that it's editable outside the UI and
/// JSON is only nominally that — quoting, escaping, and a trailing-comma trap for anyone
/// adding a line in a hurry. One entry per line:
/// </para>
/// <code>
/// Anthropic
/// Vercel
/// cloud code -> Claude Code
/// # off: whisper flow -> Wispr Flow
/// </code>
/// <para>
/// A bare line is a term, <c>X -> Y</c> is a correction, <c>#</c> starts a comment, and a
/// disabled entry is written as <c># off:</c> so it survives a round trip rather than
/// silently disappearing.
/// </para>
/// <para>
/// Byte-compatible with the macOS build's <c>dictionary.txt</c>: the same file works on both.
/// </para>
/// </remarks>
public sealed class DictionaryFile
{
    private const string DisabledPrefix = "off:";
    private const string Arrow = "->";

    private static readonly string[] LineEnds = ["\r\n", "\n", "\r"];

    /// <summary>One line of the file, with the entry it holds. The rest is the user's and is kept.</summary>
    private sealed record Line(string Text, DictionaryEntry? Entry);

    private readonly string _path;
    /// <summary>Never changed in place: the engine reads it on its own thread. An edit puts a new list here.</summary>
    private volatile IReadOnlyList<DictionaryEntry> _entries = [];
    private List<Line> _lines = [];
    private string? _onDisk;

    /// <summary>Opens the dictionary at <paramref name="path"/>, empty for now when another program holds it.</summary>
    public DictionaryFile(string path)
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

    /// <summary>False while the file is there and has never been read.</summary>
    public bool WasRead { get; private set; }

    /// <summary>Tries once more to read a file that was held at launch. Does nothing once it was read.</summary>
    public void Recover()
    {
        if (WasRead) return;
        try
        {
            Reload(File.ReadAllText);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Still held.
        }
    }

    /// <summary>The default location, alongside the transcript history.</summary>
    public static string DefaultPath => DataDirectory.File("dictionary.txt");

    /// <summary>
    /// Where this dictionary lives on disk.
    /// </summary>
    /// <remarks>
    /// Not named <c>Path</c>: that would shadow <see cref="System.IO.Path"/> inside this
    /// class, breaking every static call to it.
    /// </remarks>
    public string FilePath => _path;

    /// <summary>Every entry, in file order.</summary>
    public IReadOnlyList<DictionaryEntry> Entries => _entries;

    /// <summary>Raised whenever the entries change.</summary>
    public event EventHandler? Changed;

    /// <summary>Re-reads the file, discarding in-memory state.</summary>
    public void Reload() => Reload(path => AtomicFile.Read(path));

    private void Reload(Func<string, string> read)
    {
        _onDisk = File.Exists(_path) ? read(_path) : null;
        WasRead = true;
        Show(Lines(_onDisk ?? string.Empty));
    }

    /// <summary>
    /// Takes in what was edited by hand since the last read or save, before the app changes the file.
    /// An entry that is still there keeps its identity, so the change under way still finds it.
    /// </summary>
    private void TakeHandEdits()
    {
        // Held at launch: shown even if the save that follows is refused.
        if (!WasRead) Reload();

        // Gone altogether: the next save brings it back.
        if (!File.Exists(_path)) return;
        var text = AtomicFile.Read(_path);
        if (text == _onDisk) return;

        var known = _entries.ToList();
        _lines = Lines(text).ConvertAll(line =>
        {
            if (line.Entry is not { } read) return line;

            // The same rule turned on or off by hand is still that rule.
            var same = known.FindIndex(e => (e.Kind, e.Hear, e.Write) == (read.Kind, read.Hear, read.Write));
            if (same < 0) return line;

            var id = known[same].Id;
            known.RemoveAt(same);
            return line with { Entry = read with { Id = id } };
        });
        _onDisk = text;
    }

    private void Show(List<Line> lines)
    {
        _lines = lines;
        _entries = [.. lines.Select(l => l.Entry).OfType<DictionaryEntry>()];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Parses the file format.</summary>
    public static List<DictionaryEntry> Parse(string text) => [.. Lines(text).Select(l => l.Entry).OfType<DictionaryEntry>()];

    private static List<Line> Lines(string text)
    {
        if (text.Length == 0) return [];
        var lines = text.Split(LineEnds, StringSplitOptions.None);
        return [.. (lines[^1].Length == 0 ? lines[..^1] : lines).Select(l => new Line(l, ParseLine(l)))];
    }

    /// <summary>The entry of one line, or null for a comment, a blank or a mistake.</summary>
    private static DictionaryEntry? ParseLine(string raw)
    {
        var line = raw.Trim();
        if (line.Length == 0) return null;

        var enabled = true;
        if (line.StartsWith('#'))
        {
            var stripped = line[1..].Trim();
            if (!stripped.StartsWith(DisabledPrefix, StringComparison.OrdinalIgnoreCase)) return null;

            line = stripped[DisabledPrefix.Length..].Trim();
            enabled = false;
            if (line.Length == 0) return null;
        }

        var arrow = line.IndexOf(Arrow, StringComparison.Ordinal);
        if (arrow < 0) return new DictionaryEntry { Kind = EntryKind.Term, Write = line, IsEnabled = enabled };

        var hear = line[..arrow].Trim();
        var write = line[(arrow + Arrow.Length)..].Trim();
        if (hear.Length == 0 || write.Length == 0) return null;

        return new DictionaryEntry { Kind = EntryKind.Correction, Hear = hear, Write = write, IsEnabled = enabled };
    }

    /// <summary>Adds an entry and saves.</summary>
    public void Add(DictionaryEntry entry)
    {
        TakeHandEdits();
        Save([.. _lines, LineOf(entry)]);
    }

    /// <summary>Replaces an entry by id and saves. One whose line was edited by hand meanwhile is added: neither text is lost.</summary>
    public void Update(DictionaryEntry entry)
    {
        if (!_entries.Any(e => e.Id == entry.Id)) return;

        TakeHandEdits();
        var index = _lines.FindIndex(l => l.Entry?.Id == entry.Id);
        Save(index < 0 ? [.. _lines, LineOf(entry)] : [.. _lines[..index], LineOf(entry), .. _lines[(index + 1)..]]);
    }

    /// <summary>Removes an entry and saves.</summary>
    public void Remove(Guid id)
    {
        TakeHandEdits();
        Save([.. _lines.Where(l => l.Entry?.Id != id)]);
    }

    private static Line LineOf(DictionaryEntry entry) => new(entry.ToFileLine(), entry);

    /// <summary>Case-insensitive search across both sides of an entry.</summary>
    public IReadOnlyList<DictionaryEntry> Search(string query)
    {
        var trimmed = query.Trim();
        if (trimmed.Length == 0) return _entries;

        return _entries.Where(e =>
            e.Write.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
            e.Hear.Contains(trimmed, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private void Save(List<Line> lines)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);

        // A new or empty file gets the explanation; an existing one keeps the lines it has, comments included.
        if (string.IsNullOrWhiteSpace(_onDisk)) lines = [.. Lines(Header), .. lines];
        var text = string.Concat(lines.Select(l => l.Text + Environment.NewLine));
        AtomicFile.Write(_path, text, System.Text.Encoding.UTF8);

        _onDisk = text;
        Show(lines);
    }

    private static readonly string Header = string.Join(Environment.NewLine,
    [
        "# VoxScribe dictionary",
        "#",
        "#   Anthropic                 a term — the engine is told this word exists",
        "#   cloud code -> Claude Code a correction — when you hear X, write Y",
        "#   # off: some rule -> Rule  a disabled entry",
        "#",
        "# Edit this file directly if you like.",
        "",
        "",
    ]);
}
