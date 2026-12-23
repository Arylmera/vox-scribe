namespace VoxScribe.App.Design;

/// <summary>Whether Windows asks apps to hold still ("Animation effects" off).</summary>
/// <remarks>Decorative motion stops; the level meter stays, because it says the microphone hears.</remarks>
internal static class MotionPreference
{
    /// <summary>True when decorative motion must stop.</summary>
    public static bool Reduced { get; set; }

    /// <summary>Reads the switch again. Cheap: called each time the pill appears.</summary>
    public static void Refresh() => Reduced = !PlatformFactory.AnimationsEnabled();
}
