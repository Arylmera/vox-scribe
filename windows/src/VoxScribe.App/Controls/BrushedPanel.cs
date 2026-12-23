using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using VoxScribe.App.Design;

namespace VoxScribe.App.Controls;

/// <summary>
/// A glass card: flat translucent surface, soft corners, hairline border.
/// </summary>
/// <remarks>
/// The Void Glass building block — depth comes from the layered surface and its border,
/// never from bevels or texture.
/// </remarks>
public sealed class BrushedPanel : Decorator
{
    /// <summary>Corner radius of the card.</summary>
    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<BrushedPanel, double>(nameof(CornerRadius), 0);

    /// <inheritdoc cref="CornerRadiusProperty"/>
    public double CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    static BrushedPanel() => AffectsRender<BrushedPanel>(CornerRadiusProperty);

    /// <summary>Creates a panel at the active theme's card radius.</summary>
    public BrushedPanel() => CornerRadius = Tokens.Radius.Panel;

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        var shape = new RoundedRect(bounds, CornerRadius);
        context.DrawRectangle(Tokens.Brushes.Panel, null, shape);

        var seam = new Pen(new SolidColorBrush(Tokens.Colors.Seam), Tokens.Border.Seam);
        context.DrawRectangle(null, seam, shape);
        if (!Themes.Active.Translucent || GlassPreference.Opaque) return;

        // Glass catches the light along its top edge.
        var lit = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb((byte)(byte.MaxValue * Tokens.Material.GlassEdgeOpacity), byte.MaxValue, byte.MaxValue, byte.MaxValue), 0),
                new GradientStop(Color.FromArgb(0, byte.MaxValue, byte.MaxValue, byte.MaxValue), 1),
            },
        };
        context.DrawRectangle(null, new Pen(lit, Tokens.Border.Hairline), shape);
    }
}
