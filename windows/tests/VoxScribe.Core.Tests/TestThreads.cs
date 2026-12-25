using System.Runtime.CompilerServices;

namespace VoxScribe.CoreTests;

/// <summary>Enough pool threads that a test blocking one never starves the test beside it.</summary>
/// <remarks>
/// The pool starts with one thread per processor and adds more slowly. On a two-core CI runner,
/// tests that sleep held them all, and work queued by another test ran seconds late.
/// </remarks>
internal static class TestThreads
{
    private const int Minimum = 32;

    [ModuleInitializer]
    internal static void Reserve()
    {
        ThreadPool.GetMinThreads(out var workers, out var io);
        ThreadPool.SetMinThreads(Math.Max(workers, Minimum), Math.Max(io, Minimum));
    }
}
