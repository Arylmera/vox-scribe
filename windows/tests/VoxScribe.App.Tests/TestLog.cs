using System.Runtime.CompilerServices;

namespace VoxScribe.App.Tests;

/// <summary>Sends everything the app logs under test to a throwaway file.</summary>
internal static class TestLog
{
    public static string Path { get; } =
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"vox-test-{Guid.NewGuid():N}.log");

#pragma warning disable CA2255 // the point: before any test, whichever runs first
    [ModuleInitializer]
    internal static void Redirect() => Program.LogOverride = Path;
#pragma warning restore CA2255
}
