using System.Text.RegularExpressions;

namespace VoxScribe.Core;

/// <summary>
/// Cleans a dictation while it is being spoken. Each new phrase is repaired together with the last
/// clean sentence; everything before that sentence is settled and never changes again.
/// </summary>
/// <remarks>
/// The transcriber ends every pause with a full stop and a capital, in mid-sentence too, and a
/// speaker corrects what was just said ("non, plutôt jeudi"). A phrase repaired alone would keep
/// both faults. The model's time grows with the text it writes back, so a short input at a time,
/// while the user still speaks, leaves only the last phrase to wait for.
/// </remarks>
/// <param name="clean">The repair pass. It never throws.</param>
/// <param name="changed">Called after each repair, one at a time. The next repair waits for it.</param>
/// <param name="limit">The longest wait for one repair; null leaves it to <paramref name="clean"/>.</param>
/// <param name="afterSilence">The longest wait once the model missed an answer, until it gives one. 5 seconds by default.</param>
/// <param name="time">Measures both waits; the system's by default.</param>
public sealed class RollingCleanup(
    Func<string, CancellationToken, Task<CleanupOutcome>> clean, Func<Task>? changed = null,
    TimeSpan? limit = null, TimeSpan? afterSilence = null, TimeProvider? time = null)
{
    // Each attempt sends every phrase still in line, so its own timeout would grow with the dictation.
    private readonly TimeSpan _afterSilence = afterSilence ?? TimeSpan.FromSeconds(5);
    private TimeSpan _limit = limit ?? Timeout.InfiniteTimeSpan;

    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The end of a sentence that is not the end of the text. The point of "2. " in a list is not one.
    private static readonly Regex SentenceEnd = new(
        @"(?<!^[ \t]*\d+)[.!?…][""»”)]*\s+(?=\S)|\n(?=\S)", RegexOptions.CultureInvariant | RegexOptions.Multiline, TimeSpan.FromMilliseconds(100));

    private readonly Lock _lock = new();
    private string _settled = string.Empty;
    private string _open = string.Empty;

    // The open sentence as heard. The next repair starts from it: the repair of an unfinished
    // sentence closes it, and loses the "with" that announced the rest.
    private string _heard = string.Empty;
    private string _waiting = string.Empty;
    private Task _work = Task.CompletedTask;
    private bool _working;
    private bool _silent;
    private bool _settledRaw;
    private bool _openRaw;

    /// <summary>The sentences no later phrase can change, with the space that follows them.</summary>
    public string Settled
    {
        get { lock (_lock) return _settled; }
    }

    /// <summary>Everything so far: clean where a repair has finished, as heard after that.</summary>
    public string Text
    {
        get { lock (_lock) return Join(_settled + _open, _waiting); }
    }

    /// <summary>
    /// Whether part of the text is as heard, because a repair failed or was refused. A later repair
    /// of the same sentence makes up for it.
    /// </summary>
    public bool Failed
    {
        get { lock (_lock) return _settledRaw || _openRaw || _waiting.Length > 0; }
    }

    /// <summary>Whether the model did not answer the last time it was asked. The next phrase asks again.</summary>
    public bool Unanswered
    {
        get { lock (_lock) return _silent; }
    }

    /// <summary>Adds a phrase. Phrases that arrive during a repair go together into the next one.</summary>
    public void Add(string phrase)
    {
        lock (_lock)
        {
            _waiting = Join(_waiting, phrase);
            if (_working) return;
            _working = true;
            _work = Task.Run(WorkAsync);
        }
    }

    /// <summary>Waits until every phrase added so far has been through the repair.</summary>
    public Task FinishAsync()
    {
        lock (_lock) return _work;
    }

    /// <summary>Abandons the repair under way: its answer is ignored, and <see cref="FinishAsync"/> no longer waits for it.</summary>
    public void Stop() => _stopped.TrySetResult();

    private async Task WorkAsync()
    {
        while (true)
        {
            string phrase, input;
            lock (_lock)
            {
                if (_waiting.Length == 0 || _stopped.Task.IsCompleted)
                {
                    _working = false;
                    return;
                }

                phrase = _waiting;
                input = Join(_heard, phrase);
            }

            var outcome = await AskAsync(input).ConfigureAwait(false);
            _limit = outcome.Answered ? limit ?? Timeout.InfiniteTimeSpan : _afterSilence;
            lock (_lock)
            {
                // Without an answer the phrases stay in line for the next attempt. Not now: after
                // release, each attempt would be one more timeout to wait for.
                if (!outcome.Answered || _stopped.Task.IsCompleted)
                {
                    // A second miss in a row: the text in line may be too long for the short limit, so it
                    // stays as heard and the next attempt asks for the new phrase only.
                    if (_silent && !_stopped.Task.IsCompleted) Take(phrase, input, outcome);
                    _silent = !outcome.Answered;
                    _working = false;
                    return;
                }

                _silent = false;
                Take(phrase, input, outcome);
            }

            try
            {
                if (changed is not null) await changed().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Showing the text must not stop the cleanup, nor lose the dictation.
            }
        }
    }

    private async Task<CleanupOutcome> AskAsync(string input)
    {
        try
        {
            using var timeout = new CancellationTokenSource(_limit, time ?? TimeProvider.System);
            var repair = clean(input, timeout.Token);
            await Task.WhenAny(repair, _stopped.Task, Task.Delay(Timeout.InfiniteTimeSpan, timeout.Token)).ConfigureAwait(false);
            if (repair.IsCompleted && !_stopped.Task.IsCompleted) return await repair.ConfigureAwait(false);
            await timeout.CancelAsync().ConfigureAwait(false);
        }
        catch (Exception)
        {
            // It promises not to throw. If it does, the words are worth more than the reason.
        }

        return new CleanupOutcome(input, Succeeded: false, Answered: false);
    }

    /// <summary>Replaces the open sentence with the answer, and settles all but its last sentence.</summary>
    private void Take(string phrase, string input, CleanupOutcome outcome)
    {
        var open = outcome.Succeeded ? outcome.Text : Join(_open, phrase);

        // The repair trims a spoken line break, which the next phrase must still find.
        if (input.EndsWith('\n') && !open.EndsWith('\n')) open += "\n";

        var cut = 0;
        foreach (Match end in SentenceEnd.Matches(open)) cut = end.Index + end.Length;

        _heard = cut == 0 ? input : Heard(input, open[..cut], open[cut..]);
        _waiting = _waiting[phrase.Length..].TrimStart(' ');
        _openRaw = !outcome.Succeeded;
        _settledRaw |= _openRaw && cut > 0;
        _settled += open[..cut];
        _open = open[cut..];
    }

    /// <summary>
    /// What was heard after <paramref name="settled"/>, or <paramref name="open"/> itself when the
    /// repair moved the sentence ends or changed the settled words.
    /// </summary>
    /// <remarks>
    /// The settled words must be exactly the ones heard before the cut. Anything looser loses words
    /// or says them twice, because the next repair replaces the open sentence.
    /// </remarks>
    private static string Heard(string input, string settled, string open)
    {
        var words = Words(settled);

        // From the end: a filler alone between two marks has no words, and it is settled already.
        foreach (var end in SentenceEnd.Matches(input).Reverse())
        {
            var at = end.Index + end.Length;
            if (Words(input[..at]).SequenceEqual(words)) return input[at..];
        }

        return open;
    }

    private static IEnumerable<string> Words(string text) => SpokenText.Read(text).Select(t => t.Text);

    private static string Join(string before, string after) =>
        before.Length == 0 || after.Length == 0 || char.IsWhiteSpace(before[^1]) ? before + after : before + " " + after;
}
