using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace VoxScribe.Platform.Windows;

/// <summary>The Windows accessibility and appearance switches the UI follows.</summary>
public static class SystemPreferences
{
    private const uint SpiGetClientAreaAnimation = 0x1042;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint size, [MarshalAs(UnmanagedType.Bool)] out bool value, uint flags);

    /// <summary>Settings → Accessibility → Visual effects → Animation effects.</summary>
    public static bool AnimationsEnabled() =>
        !SystemParametersInfo(SpiGetClientAreaAnimation, 0, out var enabled, 0) || enabled;

    /// <summary>Settings → Accessibility → Visual effects → Transparency effects.</summary>
    public static bool TransparencyEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("EnableTransparency") is not 0;
    }
}
