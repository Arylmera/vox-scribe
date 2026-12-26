using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VoxScribe.App.Controls;
using VoxScribe.App.Design;
using VoxScribe.Core;
using VoxScribe.Dictionary;

namespace VoxScribe.App.Views;

/// <summary>Corrects one dictation by hand, and offers each corrected word as a dictionary rule.</summary>
public sealed class FixWindow : Window
{
    private const double RulesMaxHeight = 240;

    private readonly TranscriptRecord _record;
    private readonly DictionaryFile _dictionary;
    private readonly TextBox _text;
    private readonly StackPanel _rules = new() { Spacing = Tokens.Space.Snug };

    private readonly TextBlock _problem = Panels.Problem();

    // A rule the user unticked stays unticked while they go on typing.
    private readonly Dictionary<(string Hear, string Write), bool> _chosen = [];

    /// <summary>Raised with the corrected record. A handler that throws for the disk keeps the window open.</summary>
    public event EventHandler<TranscriptRecord>? Saved;

    /// <summary>Builds the dialog for <paramref name="record"/>.</summary>
    public FixWindow(TranscriptRecord record, DictionaryFile dictionary)
    {
        ArgumentNullException.ThrowIfNull(record);
        _record = record;
        _dictionary = dictionary;

        Title = "Fix a dictation";
        Width = Tokens.Size.EditorWidth;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        Background = Tokens.Brushes.Chassis;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _text = new TextBox
        {
            Text = record.Text,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = Tokens.Size.EditorWidth,
            FontFamily = Tokens.Fonts.Prose,
            FontSize = Tokens.Fonts.Body,
        };
        AutomationProperties.SetName(_text, "Corrected text");
        _text.TextChanged += (_, _) => Propose();

        var cancel = new TransportKey { Content = "CANCEL" };
        cancel.Click += (_, _) => Close();
        var save = new TransportKey { Content = "SAVE", IsEngaged = true };
        save.Click += (_, _) =>
        {
            // A second try adds no rule twice: one that is in the dictionary is no longer proposed.
            if (Panels.TrySave(_problem, Save)) Close();
        };

        Content = new StackPanel
        {
            Margin = new Thickness(Tokens.Space.Panel),
            Spacing = Tokens.Space.Roomy,
            Children =
            {
                Panels.Labelled("WHAT YOU SAID", _text),
                new ScrollViewer { Content = _rules, MaxHeight = RulesMaxHeight },
                _problem,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = Tokens.Space.Snug,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { cancel, save },
                },
            },
        };
        Propose();
    }

    /// <summary>The rules the current text implies and the dictionary does not have yet.</summary>
    private List<DictionaryEntry> Proposed() =>
        [.. CorrectionProposals.From(_record.Text, _text.Text ?? string.Empty)
            .Where(r => !_dictionary.Entries.Any(e => e.Kind == EntryKind.Correction
                && string.Equals(e.Hear, r.Hear, StringComparison.OrdinalIgnoreCase)))
            .Select(r => DictionaryEntry.Correction(r.Hear, r.Write))];

    // Every rule starts unticked: it would rewrite each later use, and no word list can tell
    // "cette" fixed to "cet" from a name the recogniser always gets wrong.
    private bool IsChosen(DictionaryEntry rule) => _chosen.GetValueOrDefault((rule.Hear, rule.Write));

    private void Propose()
    {
        _rules.Children.Clear();
        var proposed = Proposed();
        _rules.Children.Add(Panels.Note(proposed.Count == 0
            ? "Replace a misheard word, and it can become a dictionary rule."
            : "Tick a word the recogniser always gets wrong. Ticked fixes are added to the dictionary and applied to every dictation from now on."));
        foreach (var rule in proposed)
        {
            var warning = DictionaryWarning.Check(rule);
            _rules.Children.Add(Panels.Toggle($"{rule.Hear}  →  {rule.Write}", IsChosen(rule),
                on => _chosen[(rule.Hear, rule.Write)] = on, warning.Count > 0 ? warning[0].Message : null));
        }
    }

    private void Save()
    {
        foreach (var rule in Proposed().Where(IsChosen)) _dictionary.Add(rule);

        var text = (_text.Text ?? string.Empty).Trim();
        if (text.Length > 0 && text != _record.Text) Saved?.Invoke(this, _record with { Text = text });
    }
}
