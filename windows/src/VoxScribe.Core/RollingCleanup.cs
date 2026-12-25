using System.Diagnostics;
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
/// <param name="giveUpAfter">
/// A repair that fails after this long means nobody answers: the rest stays as heard, or every
/// phrase would wait for its own timeout. 4 seconds when null.
/// </param>
public sealed class RollingCleanup(
    Func<string, CancellationToken, Task<CleanupOutcome>> clean, Func<Task>? changed = null, TimeSpan? giveUpAfter = null)
{
    private readonly TimeSpan _giveUpAfter = giveUpAfter ?? TimeSpan.FromSeconds(4);
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _gaveUp;

    // The end of a sentence that is not the end of the text.
    private static readonly Regex SentenceEnd = new(
        @"[.!?…][""»”)]*\s+(?=\S)|\n(?=\S)", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private readonly Lock _lock = new();
    private string _settled = string.Empty;
    private string _open = string.Empty;

    // The open sentence as heard. The next repair starts from it: the repair of an unfinished
    // sentence closes it, and loses the "with" that announced the rest.
    private string _heard = string.Empty;
    private string _waiting = string.Empty;
    private Task _work = Task.CompletedTask;
    private bool _working;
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
        get { lock (_lock) return _settledRaw || _openRaw; }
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

            var startedAt = Stopwatch.GetTimestamp();
            var repair = _gaveUp
                ? Task.FromResult(new CleanupOutcome(input, Succeeded: false))
                : clean(input, CancellationToken.None);
            await Task.WhenAny(repair, _stopped.Task).ConfigureAwait(false);
            if (_stopped.Task.IsCompleted) continue;

            var outcome = await repair.ConfigureAwait(false);
            _gaveUp |= !outcome.Succeeded && Stopwatch.GetElapsedTime(startedAt) >= _giveUpAfter;

            lock (_lock)
            {
                _waiting = _waiting[phrase.Length..].TrimStart(' ');
                _open = outcome.Succeeded ? outcome.Text : Join(_open, phrase);
                _openRaw = !outcome.Succeeded;

                var cut = 0;
                foreach (Match end in SentenceEnd.Matches(_open)) cut = end.Index + end.Length;
                _settledRaw |= _openRaw && cut > 0;
                _settled += _open[..cut];
                _open = _open[cut..];
                _heard = cut == 0 ? input : Heard(input, _open);
            }

            if (changed is not null) await changed().ConfigureAwait(false);
        }
    }

    /// <summary>The end of <paramref name="input"/> that became <paramref name="open"/>, or that text itself when it is not clear.</summary>
    private static string Heard(string input, string open)
    {
        foreach (var end in SentenceEnd.Matches(input).Reverse())
        {
            var heard = input[(end.Index + end.Length)..];
            if (TextCleaner.Vet(heard, open) is not null && TextCleaner.Vet(open, heard) is not null) return heard;
        }

        return open;
    }

    private static string Join(string before, string after) =>
        before.Length == 0 || after.Length == 0 || char.IsWhiteSpace(before[^1]) ? before + after : before + " " + after;
}
