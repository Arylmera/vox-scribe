using Avalonia;
using Avalonia.Media;

namespace VoxScribe.App.Views.Chibi;

/// <summary>
/// Slime, Rimuru-style: an almost spherical light-blue drop with a small peak and a big shine.
/// Squashes with the voice. Its body stays blue; the accent is its glow and sparkles.
/// </summary>
internal sealed class SlimeChibi(Color accent) : ChibiFace(accent)
{
    private const uint Gel = 0x7CCBF4;
    private const uint Edge = 0x4FA8DC;
    private const uint Shine = 0xFFFFFF;
    private const uint Ink = 0x1F4E6E;
    private const double UnderOpacity = 0.25;
    private const double ShineOpacity = 0.85;
    private const double CoreOpacity = 0.75;
    private const double ShineTilt = -30;
    private const double LetterSize = 10;

    /// <inheritdoc />
    protected override void Draw(Sketch s, ChibiPose pose)
    {
        var ink = Rgb(Ink);

        var body = s.Begin();
        if (pose == ChibiPose.Listen) s.Move(body, ChibiMove.Squish, origin: new Point(60, 130));

        var gel = s.Path("M60 50 q4 0 8 6 q32 8 34 44 q1 30 -42 30 q-43 0 -42 -30 q2 -36 34 -44 q4 -6 8 -6z", Rgb(Gel), Rgb(Edge), 2);
        if (pose == ChibiPose.Listen) Glow(gel);
        s.Ellipse(60, 122, 34, 7, Rgb(Edge)).Opacity = UnderOpacity;
        // A core that wears the accent, afloat in the jelly; it breaks into bubbles while it thinks.
        if (pose == ChibiPose.Think)
        {
            s.Move(s.Circle(46, 112, 5, Accent), ChibiMove.Rise, 0);
            s.Move(s.Circle(60, 108, 7, Accent), ChibiMove.Rise, 1);
            s.Move(s.Circle(75, 113, 4, Accent), ChibiMove.Rise, 2);
        }
        else
        {
            var gem = s.Path("M60 110 l8 6 -8 8 -8 -8z", Accent);
            gem.Opacity = CoreOpacity;
            if (pose == ChibiPose.Listen) s.Move(gem, ChibiMove.Pulse);
        }

        var shine = s.Ellipse(40, 76, 9, 6, Rgb(Shine));
        shine.Opacity = ShineOpacity;
        shine.RenderTransform = new RotateTransform(ShineTilt);
        s.Circle(52, 66, 2.5, Rgb(Shine)).Opacity = ShineOpacity;

        switch (pose)
        {
            case ChibiPose.Idle:
                SleepyEyes(s, 48, 72, 92, ink, 2.6);
                break;
            case ChibiPose.Done:
                HappyEyes(s, 48, 72, 94, ink, 3);
                s.Path("M55 102 q5 5 10 0", null, ink, 2.4);
                break;
            default:
                var ey = pose is ChibiPose.Think or ChibiPose.Worried ? 88 : 92;
                s.Ellipse(48, ey, 3.4, 5.5, ink);
                s.Ellipse(72, ey, 3.4, 5.5, ink);
                if (pose == ChibiPose.Listen) s.Move(s.Ellipse(60, 102, 4, 3, ink), ChibiMove.Talk);
                if (pose == ChibiPose.Worried) { WorriedBrows(s, 48, 72, 79, ink); WorriedMouth(s, 60, 99, ink); }
                break;
        }

        // It swallows your words: letters fall into the jelly and fade.
        if (pose == ChibiPose.Listen)
        {
            string[] letters = ["b", "o", "n", "j"];
            for (var i = 0; i < letters.Length; i++)
            {
                s.Move(s.Text(letters[i], 44 + (i * 8), 34, 10, LetterSize, ink), ChibiMove.Fall, i);
            }
        }

        s.End();
    }
}
