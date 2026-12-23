using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VoxScribe.App.Design;

namespace VoxScribe.App.Views.Settings;

/// <summary>A short list of "this → that" rows with an add form: snippets and window tones.</summary>
internal static class PairList
{
    /// <summary>Builds the editor.</summary>
    /// <param name="read">The saved pairs.</param>
    /// <param name="write">Saves the whole list.</param>
    /// <param name="keyHint">Placeholder and accessible name of the first field.</param>
    /// <param name="valueHint">Placeholder and accessible name of the second field.</param>
    /// <param name="multiline">Whether the second field takes several lines.</param>
    public static StackPanel Build(
        Func<IReadOnlyList<(string Key, string Value)>> read, Action<IReadOnlyList<(string Key, string Value)>> write,
        string keyHint, string valueHint, bool multiline)
    {
        var rows = new StackPanel { Spacing = Tokens.Space.Tight };
        var key = Box(keyHint);
        var value = Box(valueHint);
        value.AcceptsReturn = multiline;
        value.TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap;

        var add = Panels.DeckButton("ADD");
        add.HorizontalAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(add, $"Add: {keyHint}");
        add.Click += (_, _) =>
        {
            var (k, v) = ((key.Text ?? string.Empty).Trim(), (value.Text ?? string.Empty).Trim());
            if (k.Length == 0 || v.Length == 0) return;

            // The same key again replaces its row: two rows for one phrase would hide the second.
            write([.. read().Where(p => !string.Equals(p.Key, k, StringComparison.OrdinalIgnoreCase)), (k, v)]);
            key.Text = value.Text = string.Empty;
            Refresh();
            key.Focus();
        };

        Refresh();
        return new StackPanel { Spacing = Tokens.Space.Snug, Children = { rows, key, value, add } };

        void Refresh()
        {
            rows.Children.Clear();
            foreach (var (k, v) in read()) rows.Children.Add(Row(k, v));
        }

        Control Row(string k, string v)
        {
            var delete = Panels.DeckButton("DELETE");
            AutomationProperties.SetName(delete, $"Delete {k}");
            delete.Click += (_, _) =>
            {
                write([.. read().Where(p => p != (k, v))]);
                Refresh();
            };

            var text = new TextBlock
            {
                Text = $"{k}  →  {v.ReplaceLineEndings(" ⏎ ")}",
                FontFamily = Tokens.Fonts.Grotesque,
                FontSize = Tokens.Fonts.Body,
                Foreground = Tokens.Brushes.Ink,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            return new DockPanel { Children = { Panels.Docked(delete, Dock.Right), text } };
        }
    }

    private static TextBox Box(string hint)
    {
        var box = new TextBox { Watermark = hint, FontFamily = Tokens.Fonts.Grotesque, FontSize = Tokens.Fonts.Body };
        AutomationProperties.SetName(box, hint);
        return box;
    }
}
