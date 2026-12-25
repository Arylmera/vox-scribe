using Shouldly;
using VoxScribe.Core;
using VoxScribe.Dictionary;
using Xunit;

namespace VoxScribe.CoreTests;

public sealed class TranscriptRecordTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 1, 9, 30, 0, TimeSpan.FromHours(1));

    [Fact]
    public void A_cleaned_dictation_keeps_every_figure_the_app_shows()
    {
        AppliedCorrection[] corrections = [new("cloud code", "Claude Code", 1)];

        var record = TranscriptRecord.From(new DictationResult(
            At, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(0.5), "clean", corrections,
            RawText: "raw", CleanupTime: TimeSpan.FromSeconds(0.25), CleanupFailed: true, Edited: true));

        record.ShouldSatisfyAllConditions(
            r => r.At.ShouldBe(At),
            r => r.AudioSeconds.ShouldBe(8),
            r => r.ProcessingSeconds.ShouldBe(0.5),
            r => r.Text.ShouldBe("clean"),
            r => r.Corrections.ShouldBe(corrections),
            r => r.RawText.ShouldBe("raw"),
            r => r.CleanupSeconds.ShouldBe(0.25),
            r => r.CleanupFailed.ShouldBe(true),
            r => r.Edited.ShouldBe(true));
    }

    /// <summary>Null, not empty or false: older lines read the same way.</summary>
    [Fact]
    public void What_did_not_happen_is_null()
    {
        var record = TranscriptRecord.From(new DictationResult(At, TimeSpan.Zero, TimeSpan.Zero, "raw", []));

        record.ShouldSatisfyAllConditions(
            r => r.Corrections.ShouldBeNull(),
            r => r.RawText.ShouldBeNull(),
            r => r.CleanupSeconds.ShouldBeNull(),
            r => r.CleanupFailed.ShouldBeNull(),
            r => r.Edited.ShouldBeNull());
    }
}
