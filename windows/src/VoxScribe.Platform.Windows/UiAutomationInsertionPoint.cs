using System.Runtime.InteropServices;
using VoxScribe.Abstractions;

namespace VoxScribe.Platform.Windows;

/// <summary>
/// Reads the few characters before the caret through UI Automation, on this PC only.
/// </summary>
/// <remarks>
/// Same direct COM interop as <see cref="UiAutomationFocusAnchor"/>, for the same reason: the
/// interfaces are prefixes of the real vtables, and only the last declared slots are called.
/// Everything runs on a pool thread under a timeout, so a frozen target costs a space, not
/// the dictation.
/// </remarks>
public sealed class UiAutomationInsertionPoint : IInsertionPoint
{
    /// <summary>Longest the reading may take: it sits between the transcript and the typing.</summary>
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(150);

    /// <summary>How many characters before the caret are read.</summary>
    private const int Reach = 8;

    private const int UIA_IsPasswordPropertyId = 30019;
    private const int UIA_TextPatternId = 10014;
    private const int TextPatternRangeEndpoint_Start = 0;
    private const int TextPatternRangeEndpoint_End = 1;
    private const int TextUnit_Character = 0;

    [ComImport]
    [Guid("ff48dba4-60ef-4201-aa87-54103eef594e")]
    private class CUIAutomation;

    [ComImport]
    [Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements();
        void CompareRuntimeIds();
        void GetRootElement();
        void ElementFromHandle();
        void ElementFromPoint();
        IUIAutomationElement? GetFocusedElement();
    }

    [ComImport]
    [Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus();
        void GetRuntimeId();
        void FindFirst();
        void FindAll();
        void FindFirstBuildCache();
        void FindAllBuildCache();
        void BuildUpdatedCache();
        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetCurrentPropertyValue(int propertyId);
        void GetCurrentPropertyValueEx();
        void GetCachedPropertyValue();
        void GetCachedPropertyValueEx();
        void GetCurrentPatternAs();
        void GetCachedPatternAs();
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object? GetCurrentPattern(int patternId);
    }

    [ComImport]
    [Guid("32eba289-3583-42c9-9c59-3b6d9a1e9b6a")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationTextPattern
    {
        void RangeFromPoint();
        void RangeFromChild();
        IUIAutomationTextRangeArray? GetSelection();
    }

    [ComImport]
    [Guid("ce4ae76a-e717-4c98-81ea-47371d028eb6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationTextRangeArray
    {
        int GetLength();
        IUIAutomationTextRange GetElement(int index);
    }

    [ComImport]
    [Guid("a543cc6a-f4ae-494b-8239-c814481187a8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationTextRange
    {
        void Clone();
        void Compare();
        void CompareEndpoints();
        void ExpandToEnclosingUnit();
        void FindAttribute();
        void FindText();
        void GetAttributeValue();
        void GetBoundingRectangles();
        void GetEnclosingElement();
        [return: MarshalAs(UnmanagedType.BStr)]
        string? GetText(int maxLength);
        void Move();
        int MoveEndpointByUnit(int endpoint, int unit, int count);
        void MoveEndpointByRange(int endpoint, IUIAutomationTextRange range, int targetEndpoint);
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint TOKEN_QUERY = 0x0008;
    private const int TokenIntegrityLevel = 25;
    private const int ERROR_ACCESS_DENIED = 5;

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(IntPtr token, int kind, byte[] buffer, int size, out int needed);

    /// <summary>Our own integrity level; it cannot change while we run.</summary>
    private static readonly int OwnLevel = IntegrityOf(GetCurrentProcess()) ?? int.MaxValue;

    /// <summary>
    /// Whether <paramref name="window"/> runs with more rights than we do, which is when Windows
    /// drops our keystrokes without an error (UIPI).
    /// </summary>
    public static bool Outranks(IntPtr window)
    {
        _ = GetWindowThreadProcessId(window, out var id);
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        if (process == IntPtr.Zero) return Marshal.GetLastPInvokeError() == ERROR_ACCESS_DENIED;
        try
        {
            return IntegrityOf(process) > OwnLevel;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>The process's integrity level; the highest when it may not be asked, null when unknown.</summary>
    private static int? IntegrityOf(IntPtr process)
    {
        if (!OpenProcessToken(process, TOKEN_QUERY, out var token))
            return Marshal.GetLastPInvokeError() == ERROR_ACCESS_DENIED ? int.MaxValue : null;
        try
        {
            // The label is a pointer and attributes, then the SID it points to, whose last
            // four bytes are the level.
            var buffer = new byte[128];
            return GetTokenInformation(token, TokenIntegrityLevel, buffer, buffer.Length, out var size)
                ? BitConverter.ToInt32(buffer, size - sizeof(int))
                : null;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    // Built on the pool thread that uses it: UI Automation clients belong in an MTA.
    private readonly Lazy<IUIAutomation?> _automation = new(TryCreateAutomation);

    private static IUIAutomation? TryCreateAutomation()
    {
        try { return (IUIAutomation)new CUIAutomation(); }
        catch (COMException) { return null; }
        catch (InvalidCastException) { return null; }
    }

    /// <inheritdoc />
    public async ValueTask<InsertionTarget?> InspectAsync(bool readText, CancellationToken cancellationToken)
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return null;
        if (!readText) return new InsertionTarget(window, null, Outranks(window));

        var work = Task.Run(TextBefore, cancellationToken);
        var finished = await Task.WhenAny(work, Task.Delay(Timeout, cancellationToken)).ConfigureAwait(false);
        var before = finished == work && work.Status == TaskStatus.RanToCompletion ? work.Result : null;

        return new InsertionTarget(window, before, Outranks(window));
    }

    /// <summary>Empty at the start of a field and in a password field, null when the app does not say.</summary>
    private string? TextBefore()
    {
        try
        {
            if (_automation.Value?.GetFocusedElement() is not { } element) return null;

            // Never read a password, and never put a space in one.
            if (element.GetCurrentPropertyValue(UIA_IsPasswordPropertyId) is true) return string.Empty;

            if (element.GetCurrentPattern(UIA_TextPatternId) is not IUIAutomationTextPattern pattern) return null;
            if (pattern.GetSelection() is not { } selection || selection.GetLength() == 0) return null;

            // The dictation replaces the selection, so what counts is what stands before it.
            // The array hands out a fresh range: moving its ends moves nothing on screen.
            var range = selection.GetElement(0);
            range.MoveEndpointByRange(TextPatternRangeEndpoint_End, range, TextPatternRangeEndpoint_Start);
            _ = range.MoveEndpointByUnit(TextPatternRangeEndpoint_Start, TextUnit_Character, -Reach);
            return range.GetText(Reach) ?? string.Empty;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or NotImplementedException
            or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }
}
