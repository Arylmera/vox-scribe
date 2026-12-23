using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Shouldly;
using VoxScribe.Abstractions;
using VoxScribe.App.Design;
using VoxScribe.App.Views;
using VoxScribe.Core;

namespace VoxScribe.App.Tests;

/// <summary>The history list at the size a year of dictating gives it.</summary>
public sealed class HistoryViewTests
{
    private static TranscriptStore Store(int count)
    {
        var store = new TranscriptStore(Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.jsonl"));
        for (var i = 0; i < count; i++) store.Add(new TranscriptRecord { Text = $"dictation {i}" });
        return store;
    }

    private static List<Button> Buttons(Control view, string content) =>
        [.. view.GetVisualDescendants().OfType<Button>().Where(b => Equals(b.Content, content))];

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private sealed class HandClock : TimeProvider
    {
        public TimeSpan Now { get; set; } = TimeSpan.FromHours(1);

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Now.Ticks;
    }

    private sealed class Echo : ITranscriber
    {
        public bool IsReady => true;

        public ValueTask<bool> LoadAsync(CancellationToken cancellationToken) => ValueTask.FromResult(true);

        public ValueTask<string> TranscribeAsync(
            ReadOnlyMemory<float> samples, IReadOnlyList<string> biasPhrases, CancellationToken cancellationToken) =>
            ValueTask.FromResult("recovered");

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [AvaloniaFact]
    public async Task Retry_shows_while_audio_waits_and_puts_the_text_in_the_list()
    {
        var folder = Directory.CreateTempSubdirectory("vox-retry-");
        var failed = new FailedDictations(folder.FullName, new Echo(), () => [], () => false);
        var store = Store(0);
        var view = new TranscriptionsView(store, failed);
        var window = new Window { Width = 800, Height = 600, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Buttons(view, "RETRY").Single().IsEffectivelyVisible.ShouldBeFalse();

            var tone = Enumerable.Range(0, 16000).Select(i => 0.5f * MathF.Sin(i / 6f)).ToArray();
            failed.Add(new FailedDictation(DateTimeOffset.UnixEpoch.AddDays(1), tone));
            Dispatcher.UIThread.RunJobs();
            Buttons(view, "RETRY").Single().IsEffectivelyVisible.ShouldBeTrue();
            view.GetVisualDescendants().OfType<TextBlock>()
                .ShouldContain(t => t.Text != null && t.Text.StartsWith("1 dictation not transcribed") && ((Avalonia.Media.ISolidColorBrush)t.Foreground!).Color == Tokens.Colors.InkSecondary);

            Click(Buttons(view, "RETRY").Single());
            for (var i = 0; i < 500 && failed.Count > 0; i++) await Task.Delay(1);
            Dispatcher.UIThread.RunJobs();
            store.Records.ShouldHaveSingleItem().Text.ShouldBe("recovered");
            Buttons(view, "RETRY").ShouldAllBe(b => !b.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
            folder.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void Tab_walks_past_the_rows_on_screen_and_back()
    {
        var view = new TranscriptionsView(Store(60));
        var window = new Window { Width = 800, Height = 600, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            void Tab(RawInputModifiers with)
            {
                window.KeyPressQwerty(PhysicalKey.Tab, with);
                Dispatcher.UIThread.RunJobs();
            }

            HashSet<string> Walk(RawInputModifiers with)
            {
                var seen = new HashSet<string>();
                for (var i = 0; i < 125; i++)
                {
                    Tab(with);
                    if ((window.FocusManager!.GetFocusedElement() as Button)?.DataContext is TranscriptRecord r) seen.Add(r.Text);
                }

                return seen;
            }

            Buttons(view, "COPY")[0].Focus();
            Walk(RawInputModifiers.None).ShouldContain("dictation 0");
            Buttons(view, "COPY")[^1].Focus();
            Walk(RawInputModifiers.Shift).ShouldContain("dictation 59");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Page_down_keeps_working_from_a_row()
    {
        var view = new TranscriptionsView(Store(100));
        var window = new Window { Width = 800, Height = 600, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var scroller = view.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Extent.Height > s.Viewport.Height);
            Buttons(view, "COPY")[0].Focus();
            var last = 0.0;
            for (var i = 0; i < 3; i++)
            {
                window.KeyPressQwerty(PhysicalKey.PageDown, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                scroller.Offset.Y.ShouldBeGreaterThan(last);
                last = scroller.Offset.Y;
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Only_the_rows_on_screen_are_built()
    {
        var view = new TranscriptionsView(Store(500));
        var window = new Window { Width = 800, Height = 600, Content = view };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            Buttons(view, "COPY").Count.ShouldBeInRange(1, 60);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Search_narrows_the_rows_and_says_when_nothing_matches()
    {
        var view = new TranscriptionsView(Store(30));
        var window = new Window { Width = 800, Height = 600, Content = view };
        try
        {
            window.Show();
            view.SearchText = "dictation 17";
            Dispatcher.UIThread.RunJobs();
            Buttons(view, "COPY").Count.ShouldBe(1);

            view.SearchText = "absent";
            Dispatcher.UIThread.RunJobs();
            Buttons(view, "COPY").Count.ShouldBe(0);
            view.GetVisualDescendants().OfType<TextBlock>().ShouldContain(t => t.IsEffectivelyVisible && t.Text == "NO MATCHES");
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Delete_all_needs_a_second_click()
    {
        var store = Store(3);
        var clock = new HandClock();
        var view = new TranscriptionsView(store, clock: clock);
        var window = new Window { Width = 800, Height = 600, Content = view };
        try
        {
            window.Show();
            Click(Buttons(view, "DELETE ALL").Single());
            store.Records.Count.ShouldBe(3);

            // The second half of a double-click is not a confirmation.
            Click(Buttons(view, "CLICK AGAIN TO DELETE ALL").Single());
            store.Records.Count.ShouldBe(3);

            clock.Now += Tokens.Motion.ConfirmGuard;
            Click(Buttons(view, "CLICK AGAIN TO DELETE ALL").Single());
            store.Records.ShouldBeEmpty();
            Buttons(view, "DELETE ALL").ShouldHaveSingleItem();
        }
        finally
        {
            window.Close();
        }
    }
}
