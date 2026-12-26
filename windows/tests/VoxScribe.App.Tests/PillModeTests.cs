using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Shouldly;
using VoxScribe.App.Design;
using VoxScribe.App.Views.Chibi;
using VoxScribe.App.Views.Pill;

namespace VoxScribe.AppTests;

/// <summary>The words each face shows for each mode: recording, then working, then done, then done after a cleanup.</summary>
public sealed class PillModeTests
{
    private const string Expected = """
        paper RAW: 0:02 · raw / listening | 0:02 · raw / transcribing… | 2.0s · raw / done | 2.0s · clean 1.0s / done
        paper CLEAN: 0:02 · clean / listening | 0:02 · clean / tidying… | 2.0s · clean / done | 2.0s · clean 1.0s / done
        paper CMD: 0:02 · cmd / listening | 0:02 · cmd / transcribing… | 2.0s · cmd / done | 2.0s · clean 1.0s / done
        paper EDIT: 0:02 · edit / listening | 0:02 · edit / editing… | 2.0s · edit / done | 2.0s · edit 1.0s / done
        paper ORCA: 0:02 · orca / listening | 0:02 · orca / transcribing… | 2.0s · orca / done | 2.0s · clean 1.0s / done
        orb RAW: 0:02 · RAW | WORKING · RAW | 2.0s · RAW | 2.0s · 1.0s
        orb CLEAN: 0:02 · CLEAN | POLISHING · CLEAN | 2.0s · CLEAN | 2.0s · 1.0s
        orb CMD: 0:02 · CMD | WORKING · CMD | 2.0s · CMD | 2.0s · 1.0s
        orb EDIT: 0:02 · EDIT | WORKING · EDIT | 2.0s · EDIT | 2.0s · 1.0s
        orb ORCA: 0:02 · ORCA | WORKING · ORCA | 2.0s · ORCA | 2.0s · 1.0s
        tide RAW: 0:02 / Raw | Transcribing… / 0:02 / Raw | 2.0s / Raw | 2.0s · 1.0s / Raw
        tide CLEAN: 0:02 / Clean | Smoothing it out / 0:02 / Clean | 2.0s / Clean | 2.0s · 1.0s / Clean
        tide CMD: 0:02 / Command | Transcribing… / 0:02 / Command | 2.0s / Command | 2.0s · 1.0s / Command
        tide EDIT: 0:02 / Edit | Rewriting / 0:02 / Edit | 2.0s / Edit | 2.0s · 1.0s / Edit
        tide ORCA: 0:02 / Orca | Transcribing… / 0:02 / Orca | 2.0s / Orca | 2.0s · 1.0s / Orca
        mono RAW: REC / 00:02 / [RAW] | RAW / 00:02 / [RAW] | DONE / 2.0s / [RAW] | DONE / 2.0s · clean 1.0s / [RAW]
        mono CLEAN: REC / 00:02 / [CLEAN] | CLEAN / 00:02 / [CLEAN] | DONE / 2.0s / [CLEAN] | DONE / 2.0s · clean 1.0s / [CLEAN]
        mono CMD: REC / 00:02 / [CMD] | CMD / 00:02 / [CMD] | DONE / 2.0s / [CMD] | DONE / 2.0s · clean 1.0s / [CMD]
        mono EDIT: REC / 00:02 / [EDIT] | EDIT / 00:02 / [EDIT] | DONE / 2.0s / [EDIT] | DONE / 2.0s · edit 1.0s / [EDIT]
        mono ORCA: REC / 00:02 / [ORCA] | ORCA / 00:02 / [ORCA] | DONE / 2.0s / [ORCA] | DONE / 2.0s · clean 1.0s / [ORCA]
        fluent RAW: 0:02 · Raw / Listening… / Speak now — release to type | 0:02 · Raw / Transcribing… / Transcribing… | 2.0s · Raw / Done / Text typed | 2.0s · clean 1.0s / Done / Text typed
        fluent CLEAN: 0:02 · Cleaned / Listening… / Speak now — release to type | 0:02 · Cleaned / Cleaning up… / Polishing the transcript | 2.0s · Cleaned / Done / Text typed | 2.0s · clean 1.0s / Done / Text typed
        fluent CMD: 0:02 · Command / Listening… / Speak now — release to type | 0:02 · Command / Transcribing… / Transcribing… | 2.0s · Command / Done / Text typed | 2.0s · clean 1.0s / Done / Text typed
        fluent EDIT: 0:02 · Edit / Listening… / Speak now — release to type | 0:02 · Edit / Editing… / Rewriting the selection | 2.0s · Edit / Done / Text typed | 2.0s · edit 1.0s / Done / Text typed
        fluent ORCA: 0:02 · Orca / Listening… / Speak now — release to type | 0:02 · Orca / Transcribing… / Transcribing… | 2.0s · Orca / Done / Text typed | 2.0s · clean 1.0s / Done / Text typed
        glass RAW: Listening / 0:02 · raw | Transcribing / 0:02 · raw | Done / 2.0s · raw | Done / 2.0s · 1.0s
        glass CLEAN: Listening / 0:02 · clean | Polishing / 0:02 · clean | Done / 2.0s · clean | Done / 2.0s · 1.0s
        glass CMD: Listening / 0:02 · cmd | Transcribing / 0:02 · cmd | Done / 2.0s · cmd | Done / 2.0s · 1.0s
        glass EDIT: Listening / 0:02 · edit | Editing / 0:02 · edit | Done / 2.0s · edit | Done / 2.0s · 1.0s
        glass ORCA: Listening / 0:02 · orca | Transcribing / 0:02 · orca | Done / 2.0s · orca | Done / 2.0s · 1.0s
        mascot RAW: 0:02 · raw | transcribing… · raw | 2.0s · raw | 2.0s · clean 1.0s
        mascot CLEAN: 0:02 · clean | tidying… · clean | 2.0s · clean | 2.0s · clean 1.0s
        mascot CMD: 0:02 · cmd | transcribing… · cmd | 2.0s · cmd | 2.0s · clean 1.0s
        mascot EDIT: 0:02 · edit | editing… · edit | 2.0s · edit | 2.0s · edit 1.0s
        mascot ORCA: 0:02 · orca | transcribing… · orca | 2.0s · orca | 2.0s · clean 1.0s
        """;

    [AvaloniaFact]
    public void Every_face_has_its_words_for_every_mode()
    {
        var shown = new List<string>();
        try
        {
            foreach (var theme in Themes.All)
            {
                Themes.Apply(theme.Id, null, dark: false);
                shown.AddRange(Words(theme.Id, () => PillFace.Create(theme.Pill)));
            }
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }

        shown.AddRange(Words("mascot", () => Mascots.All[0].Create(Tokens.Colors.Accent)));
        string.Join('\n', shown).ShouldBe(Expected.ReplaceLineEndings("\n"));
    }

    [AvaloniaTheory]
    [Xunit.InlineData(false, "Speak now — release to type")]
    [Xunit.InlineData(true, "Speak now — press again to type")]
    public void Fluent_says_how_the_dictation_ends(bool toggle, string expected)
    {
        var face = new FluentPill();
        var window = new Window { Content = face };
        window.Show();

        face.Update(new PillState(PillPhase.Recording, 0.3, TimeSpan.FromSeconds(2), PillMode.Raw, string.Empty, Toggle: toggle));

        face.GetVisualDescendants().OfType<TextBlock>().ShouldContain(t => t.Text == expected);
        window.Close();
    }

    private static IEnumerable<string> Words(string name, Func<PillFace> create)
    {
        foreach (var mode in Enum.GetValues<PillMode>())
        {
            var face = create();
            var window = new Window { Content = face };
            window.Show();
            var elapsed = TimeSpan.FromSeconds(2);
            PillState[] states =
            [
                new(PillPhase.Recording, 0.3, elapsed, mode, string.Empty),
                new(PillPhase.Working, 0.3, elapsed, mode, string.Empty),
                new(PillPhase.Latency, 0, elapsed, mode, string.Empty),
                new(PillPhase.Latency, 0, elapsed, mode, string.Empty, TimeSpan.FromSeconds(1)),
            ];
            yield return $"{name} {mode.ToString().ToUpperInvariant()}: " + string.Join(" | ", states.Select(state =>
            {
                face.Update(state);
                return string.Join(" / ", face.GetVisualDescendants().OfType<TextBlock>()
                    .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text));
            }));
            window.Close();
        }
    }
}
