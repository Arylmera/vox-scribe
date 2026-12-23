using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using VoxScribe.App.Design;

namespace VoxScribe.App.Views.Pill;

/// <summary>Glass: a clear capsule with a lit rim, over whatever is behind it.</summary>
/// <remarks>
/// Drawn, not refracted: a window on Windows can blur only its whole rectangle, never a capsule.
/// The tint is dense enough for the text to pass AA over pure black and pure white, and turns
/// opaque when Windows transparency is off or high contrast is on.
/// </remarks>
internal sealed class GlassPill : PillFace
{
    private const double CompactWidth = 280;
    private const double PreviewWidth = 440;
    private const double DotSize = 9;
    private const double TextSize = 14;
    private const double MetaSize = 11;
    private const int PreviewChars = 44;
    private const uint DropShadow = 0x38000000;
    private const double DropY = 10;
    private const double DropBlur = 24;
    private const uint InnerGlow = 0x30FFFFFF;
    private const double InnerY = 1;
    private const double InnerBlur = 3;
    private const byte RimBright = 0xD0;
    private const byte RimFaint = 0x28;
    private const byte RimReturn = 0x70;
    private const double RimFaintAt = 0.45;

    private readonly GlassMeter _meter = new();
    private readonly Ellipse _dot = Dot(DotSize);
    private readonly TextBlock _line;
    private readonly TailClip _lineHost;
    private readonly TextBlock _meta;

    /// <summary>Builds the pill in the active theme's colours.</summary>
    public GlassPill()
    {
        Width = CompactWidth;
        Background = new SolidColorBrush(GlassPreference.Fill(Tokens.Colors.PillFill));
        BorderBrush = GlassPreference.Opaque ? new SolidColorBrush(Tokens.Colors.Ink) : Rim();
        BorderThickness = new Thickness(Tokens.Border.Hairline);
        CornerRadius = new CornerRadius(Tokens.Radius.Pill);
        BoxShadow = new BoxShadows(
            new BoxShadow { OffsetY = DropY, Blur = DropBlur, Color = Color.FromUInt32(DropShadow) },
            [new BoxShadow { IsInset = true, OffsetY = InnerY, Blur = InnerBlur, Color = Color.FromUInt32(InnerGlow) }]);
        Padding = new Thickness(Tokens.Space.Base, Tokens.Space.Snug);

        _line = Text(Tokens.Fonts.Grotesque, TextSize, Tokens.Brushes.Ink);
        _line.FontWeight = FontWeight.Medium;
        _lineHost = TailHost(_line);
        _meta = Text(Tokens.Fonts.Mono, MetaSize, Tokens.Brushes.InkSecondary);

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = Tokens.Space.Snug };
        Grid.SetColumn(_meter, 1);
        Grid.SetColumn(_lineHost, 2);
        Grid.SetColumn(_meta, 3);
        row.Children.AddRange([_dot, _meter, _lineHost, _meta]);
        Child = row;
    }

    /// <inheritdoc />
    public override Control RecordDot => _dot;

    /// <inheritdoc />
    public override void Update(PillState state)
    {
        var recording = state.Phase == PillPhase.Recording;
        var working = state.Phase == PillPhase.Working;
        _dot.IsVisible = recording;
        _meter.IsVisible = recording || working;
        _meter.Push(recording ? state.Level : 0, working);
        _meta.Text = ShortTimerLine(state, state.Mode.ToLowerInvariant());

        var open = HasPreview(state);
        if (open)
        {
            ShowPreview(_lineHost, _line, state, PreviewChars);
        }
        else
        {
            _lineHost.Tail = false;
            _line.TextTrimming = TextTrimming.CharacterEllipsis;
            _line.Text = state.Phase switch
            {
                PillPhase.Recording => "Listening",
                PillPhase.Working => state.Mode switch { "CLEAN" => "Polishing", "EDIT" => "Editing", _ => "Transcribing" },
                _ => "Done",
            };
        }

        Width = open ? PreviewWidth : CompactWidth;
    }

    // Lit from the top left; the far edge catches a little of it back.
    private static LinearGradientBrush Rim() => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Color.FromArgb(RimBright, byte.MaxValue, byte.MaxValue, byte.MaxValue), 0),
            new GradientStop(Color.FromArgb(RimFaint, byte.MaxValue, byte.MaxValue, byte.MaxValue), RimFaintAt),
            new GradientStop(Color.FromArgb(RimReturn, byte.MaxValue, byte.MaxValue, byte.MaxValue), 1),
        },
    };
}

/// <summary>Five rounded bars that rise with the voice, and ripple while the text is on its way.</summary>
internal sealed class GlassMeter : Control
{
    private const int Bars = 5;
    private const double BarWidth = 3;
    private const double BarGap = 3;
    private const double BoxHeight = 20;
    private const double Resting = 4;
    private const double Smoothing = 0.4;
    private const double RippleStep = 0.35;
    private const double RippleSpread = 0.9;
    private const double RippleHeight = 0.5;
    private static readonly double[] Shape = [0.45, 0.8, 1, 0.7, 0.4];

    private readonly IBrush _brush = Tokens.Brushes.Accent;
    private double _level;
    private double _ripple;
    private bool _working;

    /// <summary>Builds the meter at rest.</summary>
    public GlassMeter()
    {
        Width = (Bars * BarWidth) + ((Bars - 1) * BarGap);
        Height = BoxHeight;
        VerticalAlignment = VerticalAlignment.Center;
    }

    /// <summary>Feeds one frame.</summary>
    public void Push(double level, bool working)
    {
        _level += (level - _level) * Smoothing;
        _working = working;
        if (working && !MotionPreference.Reduced) _ripple += RippleStep;
        InvalidateVisual();
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        for (var i = 0; i < Bars; i++)
        {
            var lift = _working ? RippleHeight * (1 + Math.Sin(_ripple - (i * RippleSpread))) / 2 : _level * Shape[i];
            var height = Resting + ((BoxHeight - Resting) * Math.Clamp(lift, 0, 1));
            var bar = new Rect(i * (BarWidth + BarGap), (BoxHeight - height) / 2, BarWidth, height);
            context.DrawRectangle(_brush, null, new RoundedRect(bar, BarWidth / 2));
        }
    }
}
