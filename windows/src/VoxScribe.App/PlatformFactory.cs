using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;
using VoxScribe.Abstractions;
using VoxScribe.Core;

namespace VoxScribe.App;

/// <summary>
/// Loads the Windows platform layer, if it is present.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why reflection rather than a project reference:</b> <c>VoxScribe.Platform.Windows</c>
/// targets <c>net10.0-windows</c>. Referencing it directly would force this project onto that
/// TFM too, and the app could then no longer be built or headless-tested on macOS — losing
/// the fast local loop that is the whole reason for choosing Avalonia.
/// </para>
/// <para>
/// The assembly is shipped alongside the app on Windows and simply absent elsewhere, so the
/// lookup failing is the normal, expected case on a developer's Mac.
/// </para>
/// </remarks>
internal static class PlatformFactory
{
    private const string AssemblyName = "VoxScribe.Platform.Windows";
    private const string Namespace = "VoxScribe.Platform.Windows";

    private static Assembly? _assembly;
    private static bool _attempted;

    /// <summary>Whether the Windows platform assembly could be loaded.</summary>
    public static bool IsAvailable => Load() is not null;

    /// <summary>
    /// Teaches the default load context to find the platform assembly beside the executable.
    /// </summary>
    /// <remarks>
    /// <c>PublishSingleFile</c> only bundles assemblies the compiler knows about, and this
    /// one is deliberately invisible to it — that is what keeps <c>VoxScribe.App</c> on plain
    /// <c>net10.0</c>. It therefore ships as a loose file next to the exe. Default probing
    /// normally finds it, but a single-file host resolves differently enough that relying on
    /// that alone is a bet — and losing it means the app starts fine and then does nothing
    /// when the user presses the key. Explicit is cheaper than that failure.
    /// </remarks>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "VoxScribe.Platform.Windows ships whole beside the executable and is "
                      + "never trimmed; nothing it depends on can have been removed.")]
    public static void InstallResolver()
    {
        if (_resolverInstalled) return;
        _resolverInstalled = true;

        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            // Not just the platform assembly: its dependencies (NAudio.Wasapi, NAudio.Core…)
            // are equally invisible to the compiler, so they are not in deps.json either and
            // default probing refuses them even when the file sits right beside the exe.
            if (name.Name is null) return null;

            var candidate = System.IO.Path.Combine(AppContext.BaseDirectory, name.Name + ".dll");
            return File.Exists(candidate) ? context.LoadFromAssemblyPath(candidate) : null;
        };
    }

    private static bool _resolverInstalled;

    /// <summary>Creates the WASAPI capture, or null off Windows.</summary>
    /// <param name="deviceId">Asked at each recording: an <c>MMDevice.ID</c>, or null for the system default.</param>
    public static IAudioCapture? CreateAudioCapture(Func<string?> deviceId) =>
        Create<IAudioCapture>("WasapiAudioCapture", [deviceId]);

    /// <summary>Active capture devices as (ID, friendly name) pairs; empty off Windows.</summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    public static KeyValuePair<string, string>[] ListCaptureDevices()
    {
        var method = Load()?.GetType($"{Namespace}.AudioDeviceCatalog")?.GetMethod("ListCapture");
        try
        {
            return method?.Invoke(null, null) as KeyValuePair<string, string>[] ?? [];
        }
        catch (TargetInvocationException)
        {
            return []; // no audio service — settings shows only "system default"
        }
    }

    /// <summary>The device catalog resolved out of the bundle: what an empty device list cannot show.</summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    public static bool CaptureCatalogLoads() =>
        Load()?.GetType($"{Namespace}.AudioDeviceCatalog")?.GetMethod("ListCapture") is not null;

    /// <summary>Creates the speech playback device, or null off Windows.</summary>
    public static IAudioPlayer? CreateAudioPlayer() =>
        Create<IAudioPlayer>("WaveOutPlayer", []);

    /// <summary>Creates the low-level keyboard hook, or null off Windows.</summary>
    public static IHotkeySource? CreateHotkeySource(int virtualKey) =>
        CreateHotkeySource([virtualKey]);

    /// <summary>Creates the hook armed with a chord, or null off Windows.</summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    public static IHotkeySource? CreateHotkeySource(int[] virtualKeys)
    {
        var hook = Create<IHotkeySource>("PushToTalkHook", []);

        // Keys is int[] on the concrete type; set by name to avoid referencing it.
        hook?.GetType().GetProperty("Keys")?.SetValue(hook, virtualKeys);
        return hook;
    }

    /// <summary>Re-arms a live hook with a new chord, so a recorded shortcut works
    /// immediately instead of after a restart.</summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    public static void UpdateHotkeyChord(IHotkeySource hotkey, int[] virtualKeys) =>
        Hook(hotkey).GetType().GetProperty("Keys")?.SetValue(Hook(hotkey), virtualKeys);

    /// <summary>The platform hook itself, under any double-tap wrapper.</summary>
    private static IHotkeySource Hook(IHotkeySource hotkey) => hotkey is DoubleTapHotkey wrapper ? wrapper.Inner : hotkey;

    /// <summary>
    /// Names the keys that suppress <paramref name="hotkey"/> while held, so a longer chord
    /// sharing its keys wins instead of both firing.
    /// </summary>
    /// <returns>False if the hook has no such property: the self-test's proof that a rename did not silently end this.</returns>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    public static bool UpdateHotkeyBlockers(IHotkeySource hotkey, int[] virtualKeys)
    {
        var hook = Hook(hotkey);
        var property = hook.GetType().GetProperty("Blockers");
        property?.SetValue(hook, virtualKeys);
        return property is not null;
    }

    /// <summary>
    /// Starts the global key recorder, or returns null off Windows. Dispose to stop.
    /// </summary>
    /// <param name="onKey">(normalized virtual key, isDown) — called on the hook thread.</param>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    public static IDisposable? StartKeyCapture(Action<int, bool> onKey)
    {
        if (Create<IDisposable>("KeyCaptureHook", [onKey]) is not { } hook) return null;

        var started = hook.GetType().GetMethod("Start")?.Invoke(hook, null) as bool? ?? false;
        if (started) return hook;

        hook.Dispose();
        return null;
    }

    /// <summary>The layout-local display name of a virtual key, e.g. "RIGHT CTRL".</summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    public static string KeyDisplayName(int virtualKey)
    {
        var method = Load()?.GetType($"{Namespace}.KeyCaptureHook")?.GetMethod("NameOf");
        try
        {
            return method?.Invoke(null, [virtualKey]) as string ?? $"VK 0x{virtualKey:X2}";
        }
        catch (TargetInvocationException)
        {
            return $"VK 0x{virtualKey:X2}";
        }
    }

    /// <summary>Whether Vox-Scribe is registered to start at login; false off Windows.</summary>
    public static bool IsLaunchAtLoginEnabled() => StartupCall("IsEnabled", null) as bool? ?? false;

    /// <summary>Registers or unregisters the login entry. No-op off Windows.</summary>
    public static void SetLaunchAtLogin(bool enabled) => StartupCall("Set", [enabled]);

    /// <summary>Re-points an existing login entry at the current executable path.</summary>
    public static void RepairLaunchAtLogin() => StartupCall("Repair", null);

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    private static object? StartupCall(string method, object?[]? arguments)
    {
        var target = Load()?.GetType($"{Namespace}.StartupRegistration")?.GetMethod(method);
        try
        {
            return target?.Invoke(null, arguments);
        }
        catch (TargetInvocationException)
        {
            // A locked-down machine can deny the Run key. Reporting "off" and doing nothing
            // is better than a crash from a settings checkbox.
            return null;
        }
    }

    /// <summary>Creates the SendInput injector, or null off Windows.</summary>
    public static ITextInjector? CreateTextInjector() =>
        Create<ITextInjector>("SendInputTextInjector", []);

    /// <summary>
    /// Taps a key as a finger would — untagged, so the app's own hook reacts. Self-test only.
    /// </summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    public static bool TapKeyForSelfTest(int virtualKey)
    {
        var method = Load()?.GetType($"{Namespace}.SendInputTextInjector")?.GetMethod("TapUntagged");
        try
        {
            return method?.Invoke(null, [virtualKey]) as bool? ?? false;
        }
        catch (TargetInvocationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether a picture on the clipboard survives a paste. Self-test only.
    /// </summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    public static bool ClipboardKeepsPictures()
    {
        var method = Load()?.GetType($"{Namespace}.SendInputTextInjector")?.GetMethod("ClipboardKeepsPictures");
        try
        {
            return method?.Invoke(null, []) as bool? ?? false;
        }
        catch (TargetInvocationException)
        {
            return false;
        }
    }

    /// <summary>Creates the reader of the text before the caret, or null off Windows.</summary>
    public static IInsertionPoint? CreateInsertionPoint() =>
        Create<IInsertionPoint>("UiAutomationInsertionPoint", []);

    /// <summary>Creates the UI Automation focus anchor, or null off Windows.</summary>
    public static IFocusAnchor? CreateFocusAnchor() =>
        Create<IFocusAnchor>("UiAutomationFocusAnchor", []);

    /// <summary>The audio file decoder, or null without a platform layer.</summary>
    public static IAudioFileReader? CreateAudioFileReader() =>
        Create<IAudioFileReader>("MediaFoundationFileReader", []);

    /// <summary>Whether Windows allows decorative animation.</summary>
    public static bool AnimationsEnabled() => SystemPreference("AnimationsEnabled");

    /// <summary>Whether Windows allows see-through surfaces.</summary>
    public static bool TransparencyEnabled() => SystemPreference("TransparencyEnabled");

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    private static bool SystemPreference(string name) =>
        Load()?.GetType($"{Namespace}.SystemPreferences")?.GetMethod(name)?.Invoke(null, null) as bool? ?? true;

    /// <summary>The focused window's title, or null without a platform layer.</summary>
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    public static string? ForegroundTitle() =>
        Load()?.GetType($"{Namespace}.UiAutomationFocusAnchor")?.GetMethod("ForegroundTitle")?.Invoke(null, null) as string;

    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2026:RequiresUnreferencedCode",
        Justification = "The platform assembly is published whole alongside the app and is "
                      + "never trimmed; its types are resolved by name at startup.")]
    [UnconditionalSuppressMessage(
        "SingleFile",
        "IL3000:AssemblyLocation",
        Justification = "Assembly.Load resolves from the bundle, not from a file path.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2072:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    [UnconditionalSuppressMessage(
        "Trimming",
        "IL2075:DynamicallyAccessedMembers",
        Justification = "VoxScribe.Platform.Windows is published whole and never trimmed.")]
    private static T? Create<T>(string typeName, object?[] arguments) where T : class
    {
        var assembly = Load();
        var type = assembly?.GetType($"{Namespace}.{typeName}");
        if (type is null) return null;

        try
        {
            return Activator.CreateInstance(type, arguments) as T;
        }
        catch (Exception e) when (e is MissingMethodException or TargetInvocationException)
        {
            return null;
        }
    }

    private static Assembly? Load()
    {
        if (_attempted) return _assembly;
        _attempted = true;

        // Absent on macOS and Linux, which is expected and must stay silent — this runs on
        // every launch of the headless test host.
        try
        {
            _assembly = Assembly.Load(AssemblyName);
        }
        catch (Exception e) when (e is FileNotFoundException or BadImageFormatException)
        {
            _assembly = null;
        }

        return _assembly;
    }
}
