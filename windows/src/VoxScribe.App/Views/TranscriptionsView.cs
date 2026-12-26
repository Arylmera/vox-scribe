using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VoxScribe.App.Controls;
using VoxScribe.App.Design;
using VoxScribe.Core;

namespace VoxScribe.App.Views;

/// <summary>
/// Past transcriptions: searchable, each copyable and deletable.
/// </summary>
/// <remarks>
/// Rows show which dictionary corrections fired. Without that the dictionary is invisible and
/// there is no way to tell a rule that works from one that never matches.
/// <para>The list is virtualised: a year of dictating is thousands of rows.</para>
/// </remarks>
public sealed class TranscriptionsView : UserControl
{
    private readonly TranscriptStore _store;
    private readonly TextBox _search;
    private readonly FailedDictations? _failed;
    private readonly DictionaryFile? _dictionary;
    private readonly TimeProvider _clock;
    private readonly ItemsControl _list;
    private readonly ContentControl _empty = new();
    private readonly Border _failedRow;
    private readonly TextBlock _failedCount;
    private readonly Button _retry;
    private readonly Silkscreen _count;
    private readonly TextBlock _problem = Panels.Problem();
    private bool _retrying;

    /// <summary>The search box's text, so a theme rebuild can carry it over.</summary>
    public string SearchText
    {
        get => _search.Text ?? string.Empty;
        set => _search.Text = value;
    }

    /// <summary>
    /// Builds the view over <paramref name="store"/> and the dictations still waiting for a retry.
    /// </summary>
    public TranscriptionsView(TranscriptStore store, FailedDictations? failed = null, TimeProvider? clock = null,
        DictionaryFile? dictionary = null, Func<string, Task<string?>>? import = null)
    {
        _clock = clock ?? TimeProvider.System;
        _store = store;
        _failed = failed;
        _dictionary = dictionary;

        _search = Panels.SearchBox("Search transcriptions");
        _search.TextChanged += (_, _) => Refresh();

        _list = new ItemsControl
        {
            Margin = new Thickness(Tokens.Space.Base),
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<TranscriptRecord>((record, _) => record is null ? null : BuildRow(record)),
        };
        _count = Panels.Counter();

        _list.AddHandler(KeyDownEvent, OnListKey, RoutingStrategies.Tunnel);

        var clear = Confirming("DELETE ALL", "CLICK AGAIN TO DELETE ALL", () =>
        {
            Panels.TrySave(_problem, () =>
            {
                _store.Clear();
                _failed?.Clear();
            });
            Refresh();
        });

        _failedCount = Panels.Note(string.Empty);
        _failedCount.VerticalAlignment = VerticalAlignment.Center;
        _retry = Panels.DeckButton("RETRY");
        _retry.Click += async (_, _) => await RetryAsync();
        var discard = Confirming("DISCARD", "CLICK AGAIN TO DISCARD", () => _failed?.Clear());
        _failedRow = Panels.SearchRow(_failedCount, Panels.Row(Tokens.Space.Tight, _retry, discard));

        _problem.Margin = new Thickness(Tokens.Space.Base);
        Content = Panels.ListShell(
            new StackPanel { Children = { Panels.SearchRow(_search), _failedRow, _problem } },
            Panels.Footer(_count, import is null ? clear : Panels.Row(Tokens.Space.Tight, ImportButton(import), clear)),
            new Panel { Children = { _list, _empty } });

        Refresh();
    }

    // Changed fires from the dictation engine's worker thread (its pipeline runs
    // ConfigureAwait(false) throughout); touching Avalonia controls there throws and the
    // view silently stops refreshing. Always marshal to the UI thread.
    private void OnStoreChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(Refresh);

    /// <inheritdoc />
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        // A theme switch rebuilds the window from fresh instances and discards this one — a
        // subscription held past that point would keep refreshing a control with no parent.
        _store.Changed += OnStoreChanged;
        if (_failed is not null) _failed.Changed += OnStoreChanged;

        // The store may have changed while this view was detached (e.g. History → Home →
        // dictate → back to History): catch up now rather than show whatever was last drawn.
        Refresh();
    }

    /// <inheritdoc />
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _store.Changed -= OnStoreChanged;
        if (_failed is not null) _failed.Changed -= OnStoreChanged;
        base.OnDetachedFromVisualTree(e);
    }

    private void Refresh()
    {
        var records = _store.Search(_search.Text ?? string.Empty);

        var total = _store.Records.Count;

        _list.ItemsSource = records;
        _count.Text = $"{total} RECORDING{(total == 1 ? "" : "S")}";
        _empty.Content = records.Count > 0 ? null : Panels.EmptyState(
            total == 0 ? "NO RECORDINGS" : "NO MATCHES",
            total == 0 ? "Use your shortcut anywhere and speak." : "Try a different search.");

        var waiting = _failed?.Count ?? 0;
        _failedRow.IsVisible = waiting > 0;
        _failedCount.Text = $"{waiting} dictation{(waiting == 1 ? "" : "s")} not transcribed — the audio is kept on this PC.";
        _retry.IsEnabled = !_retrying;
        _retry.Content = _retrying ? "RETRYING…" : "RETRY";
    }

    /// <summary>
    /// A button that acts on its second click: there is no undo. The second half of a
    /// double-click does not count, and the button disarms by itself.
    /// </summary>
    private Button Confirming(string label, string armedLabel, Action act)
    {
        var button = Panels.DeckButton(label);
        long? armedAt = null;
        button.Click += (_, _) =>
        {
            if (armedAt is not { } since)
            {
                var stamp = _clock.GetTimestamp();
                armedAt = stamp;
                button.Content = armedLabel;
                DispatcherTimer.RunOnce(() => { if (armedAt == stamp) Disarm(); }, Tokens.Motion.ConfirmHold);
                return;
            }

            if (_clock.GetElapsedTime(since) < Tokens.Motion.ConfirmGuard) return;
            Disarm();
            act();
        };
        return button;

        void Disarm()
        {
            armedAt = null;
            button.Content = label;
        }
    }

    /// <summary>
    /// Only the rows on screen exist. Tab would leave the list at the last of them, and paging
    /// would recycle the focused row and drop the focus with it.
    /// </summary>
    private void OnListKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab)
        {
            e.Handled = TabToUnbuiltRow(e.Source as Visual, e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1);
        }
        else if (e.Key is Key.PageUp or Key.PageDown && _list.FindAncestorOfType<ScrollViewer>() is { } scroller)
        {
            scroller.Focusable = true;
            scroller.Focus();
            if (e.Key == Key.PageDown) scroller.PageDown();
            else scroller.PageUp();
            e.Handled = true;
        }
    }

    /// <summary>Moves to the row after (or before) this one when it is not built yet.</summary>
    private bool TabToUnbuiltRow(Visual? focused, int step)
    {
        static List<Button> ButtonsOf(Control row) => [.. row.GetVisualDescendants().OfType<Button>()];

        var row = focused?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c => _list.IndexFromContainer(c) >= 0);
        if (row is null) return false;

        var buttons = ButtonsOf(row);
        var next = _list.IndexFromContainer(row) + step;
        if (!ReferenceEquals(focused, step > 0 ? buttons[^1] : buttons[0])
            || next < 0 || next >= _list.ItemCount || _list.ContainerFromIndex(next) is not null)
        {
            return false;
        }

        _list.ScrollIntoView(next);
        if (_list.ContainerFromIndex(next) is not { } built) return false;

        var targets = ButtonsOf(built);
        return (step > 0 ? targets[0] : targets[^1]).Focus(NavigationMethod.Tab);
    }

    private Button ImportButton(Func<string, Task<string?>> import)
    {
        const string label = "IMPORT AUDIO";
        var button = Panels.DeckButton(label);
        button.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
            var picked = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Transcribe an audio file",
                FileTypeFilter =
                [
                    new FilePickerFileType("Audio and video")
                    {
                        Patterns = ["*.wav", "*.mp3", "*.m4a", "*.aac", "*.wma", "*.flac", "*.mp4"],
                    },
                ],
            }).ConfigureAwait(true);
            if (picked is not [var file] || file.TryGetLocalPath() is not { } path) return;

            button.IsEnabled = false;
            button.Content = "TRANSCRIBING…";
            var problem = await import(path).ConfigureAwait(true);
            button.IsEnabled = true;
            button.Content = problem ?? label;
            if (problem is null) return;

            await Task.Delay(Tokens.Motion.ConfirmHold).ConfigureAwait(true);
            button.Content = label;
        };
        return button;
    }

    private async Task RetryAsync()
    {
        if (_failed is null || _retrying) return;

        // The audio goes once its text is saved, and a history still held by another program saves nothing.
        _store.Recover();
        if (!Panels.TrySave(_problem, () => { if (!_store.WasRead) throw new IOException("the history is held by another program"); })) return;

        _retrying = true;
        Refresh();
        try
        {
            await _failed.RetryAsync(_store.Add, CancellationToken.None).ConfigureAwait(true);
        }
        finally
        {
            _retrying = false;
            Refresh();
        }
    }

    private Border BuildRow(TranscriptRecord record)
    {
        var copy = Panels.DeckButton("COPY");
        copy.Click += async (_, _) =>
        {
            await Panels.CopyAsync(TopLevel.GetTopLevel(this)?.Clipboard, record.Text);

            copy.Content = "COPIED";
            await Task.Delay(Tokens.Motion.CopyHold).ConfigureAwait(true);
            copy.Content = "COPY";
        };

        var delete = Panels.DeckButton("DELETE");
        delete.Click += (_, _) => Panels.TrySave(_problem, () => _store.Remove(record.Id));
        var actions = Panels.Row(Tokens.Space.Tight, copy, delete);

        // A screen reader otherwise says "COPY, DELETE, COPY, DELETE" with no way to tell rows apart.
        var when = record.At.ToLocalTime().ToString("G", CultureInfo.CurrentCulture);
        AutomationProperties.SetName(copy, $"Copy dictation of {when}");
        AutomationProperties.SetName(delete, $"Delete dictation of {when}");

        if (_dictionary is { } dictionary)
        {
            var fix = Panels.DeckButton("FIX");
            AutomationProperties.SetName(fix, $"Fix dictation of {when}");
            fix.Click += (_, _) =>
            {
                if (TopLevel.GetTopLevel(this) is not Window owner) return;
                var editor = new FixWindow(record, dictionary);
                editor.Saved += (_, saved) => _store.Update(saved);
                _ = editor.ShowDialog(owner);
            };
            actions.Children.Insert(1, fix);
        }

        var text = new TextBlock
        {
            Text = record.Text,
            FontFamily = Tokens.Fonts.Prose,
            FontSize = Tokens.Fonts.Body,
            Foreground = Tokens.Brushes.InkOnDeck,
            TextWrapping = TextWrapping.Wrap,
        };

        return BuildBareRow(record, text, actions);
    }

    /// <summary>A bare hairline row, Deep Field style: words left, meta right.</summary>
    private static Border BuildBareRow(TranscriptRecord record, TextBlock text, Control actions)
    {
        var body = new StackPanel { Spacing = Tokens.Space.Snug, Children = { text } };
        AddCorrections(body, record);

        var meta = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = Tokens.Space.Base,
            VerticalAlignment = VerticalAlignment.Top,
            Children = { MetaBlock(record), actions },
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = Tokens.Space.Roomy };
        Grid.SetColumn(body, 0);
        Grid.SetColumn(meta, 1);
        grid.Children.Add(body);
        grid.Children.Add(meta);

        return HairlineRow(grid);
    }

    /// <summary>Time, felt latency and — when cleanup ran — its time or its failure, on one mono line.</summary>
    private static TextBlock MetaBlock(TranscriptRecord record)
    {
        var block = new TextBlock
        {
            FontFamily = Tokens.Fonts.Mono,
            FontSize = Tokens.Fonts.Caption,
            Foreground = Tokens.Brushes.InkSecondary,
            VerticalAlignment = VerticalAlignment.Center,
            Inlines = new InlineCollection
            {
                new Run(record.At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture)
                    + " · " + record.ProcessingSeconds.ToString("0.0", CultureInfo.CurrentCulture) + "s"),
            },
        };

        var label = record.Edited == true ? "edit" : "cleanup";
        if (record.CleanupFailed == true)
            block.Inlines.Add(new Run($" · {label} failed") { Foreground = Tokens.Brushes.Caution });
        else if (record.CleanupSeconds is { } seconds)
            block.Inlines.Add(new Run($" · {label} " + seconds.ToString("0.0", CultureInfo.CurrentCulture) + "s"));

        return block;
    }

    /// <summary>Wraps a row in the hairline framing the card-less styles use.</summary>
    private static Border HairlineRow(Control content) => new()
    {
        BorderBrush = new SolidColorBrush(Tokens.Colors.Seam),
        BorderThickness = new Thickness(0, 0, 0, Tokens.Border.Hairline),
        Padding = new Thickness(0, Tokens.Space.Snug, 0, Tokens.Space.Base),
        Margin = new Thickness(0, 0, 0, Tokens.Space.Snug),
        Child = content,
    };

    private static void AddCorrections(StackPanel body, TranscriptRecord record)
    {
        if (record.Corrections is { Count: > 0 } corrections)
        {
            body.Children.Add(BuildCorrectionBadges(corrections));
        }
    }

    /// <summary>Shows that the dictionary fired, and on what.</summary>
    private static WrapPanel BuildCorrectionBadges(IReadOnlyList<Dictionary.AppliedCorrection> corrections)
    {
        var row = new WrapPanel { ItemSpacing = Tokens.Space.Snug, LineSpacing = Tokens.Space.Tight };

        row.Children.Add(new Silkscreen
        {
            Text = "CORRECTED",
            Foreground = new SolidColorBrush(Tokens.Colors.Caution),
            VerticalAlignment = VerticalAlignment.Center,
        });

        foreach (var correction in corrections)
        {
            var label = correction.Count > 1
                ? $"{correction.From} → {correction.To} ×{correction.Count}"
                : $"{correction.From} → {correction.To}";

            row.Children.Add(new Border
            {
                BorderBrush = new SolidColorBrush(
                    Tokens.Colors.Caution, Tokens.Material.NoticeEdgeOpacity),
                BorderThickness = new Thickness(Tokens.Border.Hairline),
                CornerRadius = new CornerRadius(Tokens.Radius.Chip),
                Padding = new Thickness(Tokens.Space.Snug, Tokens.Space.Hair),
                Child = new TextBlock
                {
                    Text = label,
                    FontFamily = Tokens.Fonts.Grotesque,
                    FontSize = Tokens.Fonts.Caption,
                    Foreground = Tokens.Brushes.InkOnDeck,
                },
            });
        }

        return row;
    }
}
