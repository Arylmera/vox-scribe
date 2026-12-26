using VoxScribe.Abstractions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace VoxScribe.Core;

/// <summary>User preferences.</summary>
public sealed record SettingsData
{
    /// <summary>
    /// Virtual-key code of the push-to-talk key. Defaults to Right Ctrl (0xA3).
    /// </summary>
    /// <remarks>
    /// <b>Not Right Alt.</b> On German, Polish, UK, Nordic and most Latin-American layouts
    /// Right Alt is AltGr — it is how those users type <c>@</c>, <c>€</c>, <c>\</c> and
    /// <c>|</c>. Right Ctrl produces no character on any layout.
    /// </remarks>
    public int PushToTalkKey { get; set; } = 0xA3;

    /// <summary>
    /// The full push-to-talk chord as virtual-key codes, or null for pre-chord settings
    /// files. Read through <see cref="ResolvedPushToTalkKeys"/>, which falls back to
    /// <see cref="PushToTalkKey"/> so old settings keep working untouched.
    /// </summary>
    public int[]? PushToTalkKeys { get; init; }

    /// <summary>The chord to arm, whichever era this settings file is from.</summary>
    [JsonIgnore]
    public int[] ResolvedPushToTalkKeys =>
        PushToTalkKeys is { Length: > 0 } keys ? keys : [PushToTalkKey];

    /// <summary>
    /// Shortcut behaviour: false = hold to talk (default), true = press once to start and
    /// again to stop.
    /// </summary>
    public bool PushToTalkToggle { get; init; }

    /// <summary>
    /// Toggle mode only: seconds of silence, once speech was heard, that end a dictation.
    /// 0 turns it off. Default 3. A setter for the reason given on <see cref="DictationSoundVolume"/>.
    /// </summary>
    public int AutoStopSilenceSeconds { get; set; } = 3;

    /// <summary>
    /// Holds <see cref="VoiceChatMuter.Key"/> down while recording, for a voice chat with a
    /// Push to Mute keybind on it. Off by default.
    /// </summary>
    public bool MuteVoiceChat { get; init; }

    /// <summary>Plays <see cref="DictationCues"/> when recording starts and stops. Off by default.</summary>
    public bool DictationSounds { get; init; }

    /// <summary>The quietest <see cref="DictationSoundVolume"/> in effect.</summary>
    public const int MinDictationSoundVolume = 10;

    /// <summary>The loudest <see cref="DictationSoundVolume"/> in effect.</summary>
    public const int MaxDictationSoundVolume = 100;

    /// <summary>
    /// Percent. Read through <see cref="ResolvedDictationSoundVolume"/>, which keeps a
    /// hand-edited file in range. A setter, not init: the source-generated reader writes 0 to
    /// an init property the file does not mention, which would skip this default.
    /// </summary>
    public int DictationSoundVolume { get; set; } = 50;

    /// <summary>The volume to play at, whatever the file says.</summary>
    [JsonIgnore]
    public int ResolvedDictationSoundVolume =>
        Math.Clamp(DictationSoundVolume, MinDictationSoundVolume, MaxDictationSoundVolume);

    /// <summary>Where the speech model lives, or null to search the default locations.</summary>
    public string? ModelDirectory { get; init; }

    /// <summary>
    /// Whether each phrase is typed as soon as it is transcribed, rather than the whole
    /// utterance at the end.
    /// </summary>
    /// <remarks>
    /// Off by default: incremental typing follows the caret, so moving it mid-sentence sends
    /// the rest of the dictation to the new spot. The HUD's live preview shows the text as it
    /// arrives either way — this only chooses where it lands while you are still speaking.
    /// <para>
    /// A cleaned dictation is typed one sentence at a time, once the sentence is settled, because
    /// text already in the target window cannot be repaired.
    /// </para>
    /// </remarks>
    public bool IncrementalInjection { get; init; }

    /// <summary>
    /// Whether spoken punctuation ("virgule", "point", "new line"…) becomes the mark itself.
    /// Off by default: "point" is an ordinary French word, and a dictation that goes through
    /// the cleanup model is punctuated there anyway.
    /// </summary>
    public bool SpokenPunctuation { get; init; }

    /// <summary>
    /// Whether text goes to the field that had focus when the shortcut was pressed, rather
    /// than wherever focus is at release.
    /// </summary>
    /// <remarks>
    /// On by default: it lets the user switch windows or click elsewhere while speaking.
    /// While on, it overrides <see cref="IncrementalInjection"/> — phrases are held and typed
    /// together at release, because typing them as they land would send them to whatever the
    /// user is clicking on at that moment.
    /// </remarks>
    public bool AnchorFocus { get; set; } = true;

    /// <summary>
    /// Whether the raw shortcut also cleans up, only when a fixed rule finds a filler, a stutter, a
    /// spoken correction or a number in words. Off: raw means as heard.
    /// </summary>
    public bool AutoCleanup { get; init; }

    /// <summary>
    /// Whether a dictation continues the text in front of the caret, with a space where one belongs.
    /// The few characters read for it stay on this PC.
    /// </summary>
    public bool SmartJoin { get; set; } = true;

    /// <summary>Phrases that type a stored block when dictated alone.</summary>
    public IReadOnlyList<Snippet>? Snippets { get; init; }

    /// <summary>Per-window styles for the cleanup pass, first match wins.</summary>
    public IReadOnlyList<AppTone>? Tones { get; init; }

    /// <summary>Names of the shortcuts that need a double tap; see <see cref="DoubleTapHotkey"/>.</summary>
    public IReadOnlyList<string>? DoubleTapShortcuts { get; init; }

    /// <summary>Whether to look for a newer release at start-up. It only ever offers.</summary>
    public bool CheckUpdatesAtStartup { get; set; } = true;

    /// <summary>Whether to keep a transcript history.</summary>
    public bool KeepHistory { get; set; } = true;

    /// <summary>
    /// OpenAI-compatible API base for remote transcription (e.g. a LiteLLM gateway,
    /// <c>http://192.168.1.100:4000/v1</c>), or null to transcribe locally.
    /// </summary>
    public string? SttEndpoint { get; init; }

    /// <summary><see cref="SttEndpoint"/> as it can be called, or null: a file edited by hand must never stop the app.</summary>
    [JsonIgnore]
    public string? ResolvedSttEndpoint => EndpointAddress.Complete(SttEndpoint);

    /// <summary>Model name the remote gateway routes on.</summary>
    public string SttModel { get; set; } = "stt-mac";

    /// <summary>Bearer key for the remote endpoint, or null when unauthenticated.</summary>
    public string? SttApiKey { get; init; }

    /// <summary>
    /// Second push-to-talk chord, whose utterances go through the cleanup pass. Null or empty
    /// leaves a single shortcut, and then nothing is ever cleaned.
    /// </summary>
    /// <remarks>
    /// The two shortcuts are the whole cleanup switch: the main one types what was heard, this
    /// one types what was tidied. That is a choice made per utterance, at the moment of
    /// speaking, which is when you actually know whether you want the round trip.
    /// </remarks>
    public int[]? CleanupPushToTalkKeys { get; init; }

    /// <summary>
    /// Chord that deletes the last dictation's text from wherever it landed, without opening
    /// the window. Null or empty leaves undo on the UNDO key only.
    /// </summary>
    public int[]? UndoKeys { get; init; }

    /// <summary>
    /// Command-mode chord: the dictation (tidied when a cleanup endpoint is set) is typed into
    /// the first window whose title contains <see cref="CommandWindowTitle"/>, then submitted
    /// with Return — a Claude Code session, wherever it is. Null or empty disables it.
    /// </summary>
    public int[]? CommandKeys { get; init; }

    /// <summary>The Edit chord: rewrites the selection as the spoken instruction says. Null = unbound.</summary>
    public int[]? EditKeys { get; init; }

    /// <summary>
    /// The Orca chord: the dictation (tidied when a cleanup endpoint is set) is sent to the last
    /// Orca chat you wrote in, without typing or changing window. Null or empty = unbound.
    /// </summary>
    public int[]? OrcaKeys { get; init; }

    /// <summary>Title fragment that identifies the command-mode target window.</summary>
    public string CommandWindowTitle { get; set; } = "Claude";

    /// <summary>
    /// OpenAI-compatible chat API base used to tidy the transcript before it is typed, or
    /// null to type it as transcribed.
    /// </summary>
    /// <remarks>
    /// Off by default. Most phrases are cleaned while the user still speaks; the last one costs a
    /// LAN round trip between the key release and the text appearing. With
    /// <see cref="IncrementalInjection"/> a sentence is typed once it is settled, or a raw phrase once
    /// it is repaired, because typed text is never taken back.
    /// </remarks>
    public string? CleanupEndpoint { get; init; }

    /// <summary><see cref="CleanupEndpoint"/> as it can be called, or null.</summary>
    [JsonIgnore]
    public string? ResolvedCleanupEndpoint => EndpointAddress.Complete(CleanupEndpoint);

    /// <summary>Alias the gateway routes the cleanup call on.</summary>
    /// <remarks>
    /// <c>local-light</c> deliberately: non-thinking, and with no <c>free-*</c> fallback
    /// chain, so dictated text never leaves the LAN when the Mac is asleep.
    /// </remarks>
    public string CleanupModel { get; set; } = "local-light";

    /// <summary>Bearer key for the cleanup endpoint, or null when unauthenticated.</summary>
    public string? CleanupApiKey { get; init; }

    /// <summary>Gateway alias for edits; null or empty uses <see cref="CleanupModel"/>.</summary>
    public string? EditModel { get; init; }

    /// <summary>
    /// Whether a <c>/parle</c> or <c>/say</c> request from Claude Code is read aloud, or null for a file
    /// from before read-aloud existed. Read through <see cref="ReadAloudEnabled"/>.
    /// </summary>
    /// <remarks>
    /// Nullable, and the strings below fall back in their getters, because the source-generated
    /// reader sets every init-only property — one missing from an older file arrives as
    /// false or null, not as its initializer.
    /// </remarks>
    public bool? ReadAloud { get; init; }

    /// <summary>On unless explicitly turned off. Uses the cleanup endpoint and key (the STT
    /// ones when cleanup is unset).</summary>
    [JsonIgnore]
    public bool ReadAloudEnabled => ReadAloud ?? true;

    /// <summary>
    /// Conversation mode: every finished turn of the armed Claude Code session is read aloud, and
    /// its code shown on screen. Off in a file from before it existed.
    /// </summary>
    public bool Conversation { get; init; }

    /// <summary>Whether conversation mode also speaks progress notes; null for a file from before it existed.</summary>
    public bool? ProgressVoice { get; init; }

    /// <summary>On unless explicitly turned off.</summary>
    [JsonIgnore]
    public bool ProgressVoiceEnabled => ProgressVoice ?? true;

    /// <summary>How fast replies are read, 1 being as synthesised; null for a file from before it existed.</summary>
    public double? ReadingSpeed { get; init; }

    /// <summary>A touch faster by default: the resident voice is gentle but slow.</summary>
    [JsonIgnore]
    public double ReadingRate => ReadingSpeed ?? 1.05;

    /// <summary>Alias that rewrites a reply for speech, streamed.</summary>
    public string OralModel { get => Or(_oralModel, "oral"); init => _oralModel = value; }

    /// <summary>Alias that synthesises speech (<c>/audio/speech</c>).</summary>
    public string TtsModel { get => Or(_ttsModel, "tts"); init => _ttsModel = value; }

    /// <summary>Voice passed to the TTS alias; its prefix picks the language.</summary>
    public string TtsVoice { get => Or(_ttsVoice, "ff_siwis"); init => _ttsVoice = value; }

    /// <summary>System prompt of the oral rewrite.</summary>
    public string OralPrompt { get => Or(_oralPrompt, DefaultOralPrompt); init => _oralPrompt = value; }

    /// <summary>Voice <c>/say</c> speaks with; its prefix picks the language.</summary>
    public string EnglishVoice { get => Or(_englishVoice, "af_heart"); init => _englishVoice = value; }

    /// <summary>System prompt of the <c>/say</c> rewrite, which also translates.</summary>
    public string EnglishOralPrompt { get => Or(_englishOralPrompt, DefaultEnglishOralPrompt); init => _englishOralPrompt = value; }

    private readonly string? _oralModel;
    private readonly string? _ttsModel;
    private readonly string? _ttsVoice;
    private readonly string? _oralPrompt;
    private readonly string? _englishVoice;
    private readonly string? _englishOralPrompt;

    private static string Or(string? value, string fallback) => value is { Length: > 0 } ? value : fallback;

    /// <summary>The oral prompt: faithful to the reply, changing only what cannot be read aloud.</summary>
    public const string DefaultOralPrompt = """
        Tu prépares la réponse écrite d'un assistant de code pour qu'elle soit lue à voix haute. Tu ne la résumes pas et tu ne la reformules pas : tu la recopies en changeant seulement ce qui ne se lit pas à l'oral.

        Règles strictes :
        - Garde ses phrases, ses mots, leur ordre et toutes ses informations. Ne raccourcis rien et n'ajoute rien.
        - Une liste se lit à la suite, une phrase après l'autre, sans puce ni numéro.
        - Un tableau devient des phrases qui donnent chacune de ses lignes.
        - Aucun titre, symbole, emoji ou mise en forme.
        - Un nom de fichier, un chemin, une URL, une commande ou un identifiant de commit se remplace par ce qu'il désigne : « la spec », « le hook », « la config ». Garde les numéros de version et les chiffres.
        - Ne réponds pas aux questions du texte, recopie-les.
        - Réponds uniquement avec le texte à lire.
        """;

    /// <summary>The <c>/say</c> counterpart of <see cref="DefaultOralPrompt"/>.</summary>
    public const string DefaultEnglishOralPrompt = """
        You prepare a coding assistant's written reply to be read aloud. You do not summarise or rephrase it: you copy it, changing only what cannot be read aloud.

        Strict rules:
        - Keep its sentences, its words, their order and all its information. Shorten nothing and add nothing.
        - A list is read through, one sentence after another, with no bullets or numbers.
        - A table becomes sentences giving each of its rows.
        - No headings, symbols, emoji or formatting.
        - A file name, path, URL, command or commit id is replaced by what it refers to: "the spec", "the hook", "the config". Keep version numbers and figures.
        - Do not answer questions in the text, copy them.
        - Reply only with the text to read.
        """;

    /// <summary>
    /// WASAPI capture device ID (<c>MMDevice.ID</c>), or null for the system default.
    /// Applied at the next dictation.
    /// </summary>
    public string? AudioDeviceId { get; init; }

    /// <summary>
    /// Visual theme id: "paper" (the default), "orb", "tide", "mono", "fluent" or "glass". Unknown
    /// values — including the retired "deep-field", "signal-house" and "manuscript" — fall back
    /// to Paper, so old or hand-edited files keep working.
    /// </summary>
    public string Theme { get; set; } = "paper";

    /// <summary>
    /// Accent variant id within the theme ("plum", "moss", …), or null for the theme's first.
    /// An id the theme does not offer falls back the same way.
    /// </summary>
    public string? AccentVariant { get; init; }

    /// <summary>
    /// Desktop mascot id ("servo-skull", "netrunner", "wizard", "clawd", "owl", "mic", "cat",
    /// "slime", "dragon"), or null for the dictation pill. An unknown id falls back to the pill.
    /// </summary>
    public string? Mascot { get; init; }

    /// <summary>
    /// The mascot is put away (tray or right-click "hide"). Dictation then shows the pill, so
    /// feedback is never lost.
    /// </summary>
    public bool MascotHidden { get; init; }

    /// <summary>Accent variant id from any theme to pin on the mascot, or null to follow the theme.</summary>
    public string? MascotAccent { get; init; }

    /// <summary>Mascot window's bottom-left corner, in screen pixels, or null for the default corner.</summary>
    public int? MascotX { get; init; }

    /// <summary>See <see cref="MascotX"/>.</summary>
    public int? MascotY { get; init; }
}

/// <summary>Settings, persisted as JSON.</summary>
public sealed class AppSettings
{
    private readonly string _path;
    private readonly Lock _gate = new();

    /// <summary>The keys Windows could not decrypt, as the file holds them: kept until another one is typed.</summary>
    private string? _sealedStt, _sealedCleanup;

    /// <summary>The file as last read or written, to notice a hand edit and to know what the app changed since.</summary>
    private string? _onDisk;
    private SettingsData _saved = new();

    /// <summary>Loads settings from <paramref name="path"/>, or defaults if absent.</summary>
    /// <param name="path">The settings file.</param>
    /// <param name="wait">Waits between two tries at a held file; null sleeps.</param>
    public AppSettings(string path, Action<TimeSpan>? wait = null)
    {
        _path = path;
        var clearKey = false;
        for (var attempt = 0; attempt < ReadAttempts; attempt++)
        {
            // An antivirus or a backup holds the file for a moment.
            if (attempt > 0) (wait ?? Thread.Sleep)(ReadPause);
            WasRead = TryLoad(path, out var data, out clearKey, out var damaged);
            Data = data;
            if (WasRead || damaged) break;
        }

        // A settings file written before keys were protected, or edited by hand, carries one in
        // the clear. Rewriting once here is the whole migration — no subscriber exists yet, so
        // the Changed event fires into nothing.
        if (OperatingSystem.IsWindows() && clearKey) TryUpdate(Data);
    }

    /// <summary>The default location.</summary>
    public static string DefaultPath => DataDirectory.File("settings.json");

    /// <summary>Current values.</summary>
    public SettingsData Data { get; private set; } = new();

    /// <summary>
    /// False while the file exists and could not be read: <see cref="Data"/> then started from the
    /// defaults, which must never replace what the file holds. See <see cref="Recover"/>.
    /// </summary>
    public bool WasRead { get; private set; }

    private const int ReadAttempts = 10;
    private static readonly TimeSpan ReadPause = TimeSpan.FromMilliseconds(50);

    /// <summary>Raised when <see cref="Data"/> was replaced.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// Raised when values came from the file after launch: it was held then, or was edited by hand
    /// since. Every value may be new.
    /// </summary>
    public event EventHandler? ReadFromFile;

    /// <summary>Replaces and persists the settings.</summary>
    /// <remarks>
    /// <see cref="Data"/> keeps the keys in the clear; only the file is protected. After a failed read
    /// at launch, <paramref name="data"/> was built on the defaults and never reaches the file: it
    /// lasts until the file can be read, and what the file holds then wins. A hand edit made while the
    /// app runs is taken in first; only a value changed on both sides is the app's.
    /// A disk that refuses the save throws, after the change has taken effect here: the next save writes
    /// it too. From a click, use <see cref="TryUpdate"/>.
    /// </remarks>
    public void Update(SettingsData data)
    {
        var fromFile = false;
        try
        {
            // The pages save from the UI thread, the Claude Code band from a pool thread.
            lock (_gate)
            {
                // Before the file is touched: a disk that refuses must not undo the change here.
                Data = data;
                fromFile = ReadAgain();
                if (!fromFile && WasRead)
                {
                    fromFile = TakeHandEdits(ref data);
                    Data = data;
                    Save(data);
                }

                Refusal = null;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Refusal = e.Message;
            throw;
        }
        finally
        {
            if (fromFile) ReadFromFile?.Invoke(this, EventArgs.Empty);
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Why the last save was refused, or null when it was written.</summary>
    public string? Refusal { get; private set; }

    /// <summary>
    /// <see cref="Update"/> for an event handler, where anything that escapes ends the app. False when
    /// the disk refused the save, or another program holds the file: <see cref="Refusal"/> says why.
    /// True while a file held since launch waits: nothing is saved then, and the tray says so.
    /// </summary>
    public bool TryUpdate(SettingsData data)
    {
        try
        {
            Update(data);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Tries again to read a file that was held at launch. Does nothing once it was read.</summary>
    public void Recover()
    {
        lock (_gate)
        {
            try
            {
                if (!ReadAgain()) return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The damaged file could not be copied. It stays as it is, and the next try is a second away.
                return;
            }
        }

        ReadFromFile?.Invoke(this, EventArgs.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <returns>True when the file was read just now, and <see cref="Data"/> is what it holds.</returns>
    private bool ReadAgain()
    {
        if (WasRead) return false;

        if (TryLoad(_path, out var stored, out _, out var damaged))
        {
            Data = stored;
            WasRead = true;
            return true;
        }

        if (damaged)
        {
            KeepDamaged();
            WasRead = true;
        }

        return false;
    }

    /// <summary>Copies a file nobody can read beside, so that it is free to be replaced. An earlier copy is not overwritten.</summary>
    private void KeepDamaged()
    {
        var text = File.ReadAllText(_path);
        var copy = _path + ".damaged";
        for (var n = 2; File.Exists(copy); n++) copy = $"{_path}.damaged-{n}";
        File.Copy(_path, copy);
        _onDisk = text;
    }

    /// <summary>Puts what the app changed in <paramref name="data"/> on top of a file edited by hand since the last save.</summary>
    /// <returns>True when the file had something new.</returns>
    private bool TakeHandEdits(ref SettingsData data)
    {
        // Gone altogether: the save brings it back.
        if (!File.Exists(_path) || AtomicFile.Read(_path) == _onDisk) return false;

        var before = _saved;
        if (TryLoad(_path, out var stored, out _, out var damaged))
        {
            data = Merge(stored, before, data);
            return true;
        }

        if (!damaged) throw new IOException("settings.json is held by another program");
        KeepDamaged();
        return false;
    }

    /// <summary><paramref name="stored"/> with every value that differs between <paramref name="before"/> and <paramref name="after"/>.</summary>
    private static SettingsData Merge(SettingsData stored, SettingsData before, SettingsData after)
    {
        static JsonObject Json(SettingsData data) =>
            JsonSerializer.SerializeToNode(data, SettingsJsonContext.Default.SettingsData)!.AsObject();

        var (merged, old) = (Json(stored), Json(before));
        foreach (var (name, value) in Json(after))
        {
            if (JsonNode.DeepEquals(value, old[name])) continue;
            merged[name] = IsRows(merged[name]) && IsRows(old[name]) && IsRows(value)
                ? MergeRows(merged[name], old[name], value)
                : value?.DeepClone();
        }

        return merged.Deserialize(SettingsJsonContext.Default.SettingsData)!;
    }

    /// <summary>Snippets and tones, or none of them. A shortcut is a list too, but means nothing in pieces.</summary>
    private static bool IsRows(JsonNode? node) => node is null || (node is JsonArray rows && rows.All(r => r is JsonObject));

    /// <summary>
    /// The rows added on either side are kept, and the ones removed on either side are gone. The app's
    /// row replaces one of the same phrase: the first of two would hide the other.
    /// </summary>
    private static JsonArray MergeRows(JsonNode? stored, JsonNode? before, JsonNode? after)
    {
        static List<JsonNode?> Rows(JsonNode? node) => node is JsonArray rows ? [.. rows] : [];
        static List<JsonNode?> Except(List<JsonNode?> rows, List<JsonNode?> others) =>
            [.. rows.Where(r => !others.Any(o => JsonNode.DeepEquals(o, r)))];

        // A snippet as it is looked up: "e-mail" and "e mail" are one phrase.
        static string? Phrase(JsonNode? row) => row!.AsObject().First() is var (name, value) && name == nameof(Snippet.Say)
            ? Snippets.Key(value?.GetValue<string>() ?? "")
            : value?.GetValue<string>();

        var removed = Except(Rows(before), Rows(after));
        var added = Except(Rows(after), Rows(before));
        var kept = Except(Rows(stored), removed)
            .Where(r => !added.Any(a => string.Equals(Phrase(a), Phrase(r), StringComparison.OrdinalIgnoreCase)));
        return [.. kept.Concat(added).Select(r => r?.DeepClone())];
    }

    private void Save(SettingsData data)
    {
        if (!string.IsNullOrEmpty(data.SttApiKey)) _sealedStt = null;
        if (!string.IsNullOrEmpty(data.CleanupApiKey)) _sealedCleanup = null;
        var stored = data with
        {
            SttApiKey = _sealedStt ?? Protect(data.SttApiKey),
            CleanupApiKey = _sealedCleanup ?? Protect(data.CleanupApiKey),
        };

        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var text = JsonSerializer.Serialize(stored, SettingsJsonContext.Default.SettingsData);
        AtomicFile.Write(_path, text);
        (_onDisk, _saved) = (text, data);
    }

    /// <summary>Reads the file; false, with the defaults, when it is there and cannot be read or understood.</summary>
    private bool TryLoad(string path, out SettingsData data, out bool clearKey, out bool damaged)
    {
        data = new SettingsData();
        clearKey = damaged = false;

        // Corrupt or unreadable settings must never stop the app launching — defaults are
        // always a working configuration.
        try
        {
            if (!File.Exists(path)) return true;

            var text = File.ReadAllText(path);
            data = JsonSerializer.Deserialize(text, SettingsJsonContext.Default.SettingsData)
                   ?? new SettingsData();
            clearKey = IsClear(data.SttApiKey) || IsClear(data.CleanupApiKey);

            var stored = data;
            data = data with
            {
                SttApiKey = Unprotect(data.SttApiKey),
                CleanupApiKey = Unprotect(data.CleanupApiKey),
            };
            _sealedStt = data.SttApiKey is null ? stored.SttApiKey : null;
            _sealedCleanup = data.CleanupApiKey is null ? stored.CleanupApiKey : null;
            (_onDisk, _saved) = (text, data);
            return true;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            damaged = e is JsonException;
            return false;
        }
    }

    /// <summary>Marks a DPAPI-protected value in the settings file.</summary>
    private const string ProtectedPrefix = "dpapi:";

    private static bool IsClear(string? stored) =>
        !string.IsNullOrEmpty(stored) && !stored.StartsWith(ProtectedPrefix, StringComparison.Ordinal);

    /// <summary>
    /// Encrypts an API key for the file, per Windows user. Elsewhere — macOS dev machines,
    /// the cross-platform tests — the value passes through in the clear, which is what those
    /// environments had all along.
    /// </summary>
    private static string? Protect(string? secret)
    {
        if (string.IsNullOrEmpty(secret) || !OperatingSystem.IsWindows()) return secret;

        return ProtectedPrefix + Convert.ToBase64String(
            ProtectedData.Protect(Encoding.UTF8.GetBytes(secret), null, DataProtectionScope.CurrentUser));
    }

    /// <summary>
    /// Decrypts a stored key. A value that cannot be decrypted — another user's profile, a
    /// copied settings file, a non-Windows machine — becomes null: an unauthenticated
    /// endpoint is a readable failure, a garbled bearer header is not. The file keeps it.
    /// </summary>
    private static string? Unprotect(string? stored)
    {
        if (stored is null || !stored.StartsWith(ProtectedPrefix, StringComparison.Ordinal)) return stored;
        if (!OperatingSystem.IsWindows()) return null;

        try
        {
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(
                Convert.FromBase64String(stored[ProtectedPrefix.Length..]),
                null, DataProtectionScope.CurrentUser));
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null;
        }
    }
}

/// <summary>Source-generated JSON for settings.</summary>
[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(SettingsData))]
public sealed partial class SettingsJsonContext : JsonSerializerContext;
