using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using VoxScribe.App.Design;
using VoxScribe.Core;

namespace VoxScribe.App.Views;

/// <summary>
/// Conversation mode's panel: the code of the last reply, in the corner of the screen.
/// </summary>
/// <remarks>
/// Like the dictation indicator it must never take focus, or the next dictation would land in
/// nothing. It takes clicks and the wheel, not the keyboard: Escape reaches it through the
/// cancel shortcut, as every other shortcut does, by way of <see cref="ReadAloud.Stop"/>.
/// </remarks>
internal sealed class TurnPanelWindow : Window
{
    private const double PanelWidth = 640;
    private const double PanelHeight = 460;
    private const double ScreenGap = 24;

    // Monokai Pro on the dark deck; on the light one its tints do not read, so deeper ones.
    private const uint AddedOnDark = 0xFFA9DC76;
    private const uint AddedOnLight = 0xFF2E7D32;
    private const uint RemovedOnDark = 0xFFAB9DF2; // its purple, not its red: red means recording
    private const uint RemovedOnLight = 0xFF6A3FB5;
    private const uint HunkOnDark = 0xFF78DCE8;
    private const uint HunkOnLight = 0xFF007C8A;

    private readonly EventHandler _onThemeChanged;
    private StackPanel _blocks = new();
    private IReadOnlyList<PanelBlock> _shown = [];

    /// <summary>Raised by a click on the panel, its close button aside.</summary>
    public event EventHandler? Clicked;

    /// <summary>Builds the panel, hidden.</summary>
    public TurnPanelWindow()
    {
        // A button handles its own press, so the close button never reaches this.
        PointerPressed += (_, _) => Clicked?.Invoke(this, EventArgs.Empty);

        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        Focusable = false;
        Width = PanelWidth;
        Height = PanelHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _onThemeChanged = (_, _) => Dress();
        Themes.Changed += _onThemeChanged;
        Dress();
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        Themes.Changed -= _onThemeChanged;
        base.OnClosed(e);
    }

    /// <summary>Builds the panel in the current theme, around the blocks it already shows.</summary>
    private void Dress()
    {
        Background = Tokens.Brushes.Deck;
        _blocks = new StackPanel { Spacing = Tokens.Space.Base };
        Fill();

        var close = Panels.LinkButton("✕ close");
        close.Focusable = false;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Click += (_, _) => Hide();

        Content = new Border
        {
            BorderBrush = new SolidColorBrush(Tokens.Colors.Seam),
            BorderThickness = new Thickness(Tokens.Border.Hairline),
            Padding = new Thickness(Tokens.Space.Base),
            Child = new DockPanel
            {
                Children =
                {
                    Panels.Docked(close, Dock.Top),
                    new ScrollViewer { Content = _blocks, Focusable = false },
                },
            },
        };
    }

    /// <summary>The colour of one line of a diff, or null for the plain ink of a context line.</summary>
    internal static Color? DiffColour(string line, bool dark)
    {
        if (line.StartsWith("+++", StringComparison.Ordinal) || line.StartsWith("---", StringComparison.Ordinal)) return null;
        if (line.StartsWith('+')) return Color.FromUInt32(dark ? AddedOnDark : AddedOnLight);
        if (line.StartsWith('-')) return Color.FromUInt32(dark ? RemovedOnDark : RemovedOnLight);
        if (line.StartsWith("@@", StringComparison.Ordinal)) return Color.FromUInt32(dark ? HunkOnDark : HunkOnLight);
        return null;
    }

    private static TextBlock Body(PanelBlock block)
    {
        var text = new TextBlock
        {
            FontFamily = Tokens.Fonts.Mono,
            Foreground = Tokens.Brushes.InkOnDeck,
            TextWrapping = TextWrapping.Wrap,
        };

        if (!string.Equals(block.Title, "diff", StringComparison.OrdinalIgnoreCase))
        {
            text.Text = block.Body;
            return text;
        }

        text.Inlines = [];
        foreach (var line in block.Body.Split('\n'))
        {
            var run = new Run(line + "\n");
            if (DiffColour(line, Themes.IsDark) is { } colour) run.Foreground = new SolidColorBrush(colour);
            text.Inlines.Add(run);
        }

        return text;
    }

    private void Fill()
    {
        _blocks.Children.Clear();
        foreach (var block in _shown)
        {
            _blocks.Children.Add(new TextBlock
            {
                Text = block.Title,
                FontFamily = Tokens.Fonts.Mono,
                Foreground = Tokens.Brushes.InkSecondary,
            });
            _blocks.Children.Add(Body(block));
        }
    }

    /// <summary>Shows <paramref name="blocks"/>, or hides the panel when there are none.</summary>
    public void Present(IReadOnlyList<PanelBlock> blocks)
    {
        if (blocks.Count == 0)
        {
            Hide();
            return;
        }

        _shown = blocks;
        Fill();

        if (Screens.Primary is { } screen)
        {
            var area = screen.WorkingArea;
            var scale = screen.Scaling;
            Position = new PixelPoint(
                area.Right - (int)((PanelWidth + ScreenGap) * scale),
                area.Bottom - (int)((PanelHeight + ScreenGap) * scale));
        }

        Show();
        Overlay.MakeOverlay(this, clickThrough: false);
    }
}
