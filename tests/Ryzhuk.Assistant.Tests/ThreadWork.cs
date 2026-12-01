using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Ryzhuk.Assistant.Tests;

/// <summary>
/// FLAKE-LOAD: CPU work done by the calling thread (cycles on Windows, thread CPU nanoseconds on Linux), so the time a thread spends
/// preempted on a loaded machine is not counted. Only the ratio of <see cref="Now"/> readings taken on the same thread is meaningful;
/// <see cref="CpuTime"/> is the same thread's CPU time as a duration (coarser on Windows: one scheduler tick).
/// </summary>
internal static class ThreadWork
{
    private const int ClockThreadCpuTimeId = 3; // CLOCK_THREAD_CPUTIME_ID on Linux

    public static long Now()
    {
        if (OperatingSystem.IsWindows())
        {
            return Kernel32.QueryThreadCycleTime(Kernel32.GetCurrentThread(), out var cycles)
                ? (long)cycles
                : throw new InvalidOperationException("QueryThreadCycleTime failed");
        }

        if (OperatingSystem.IsLinux())
        {
            var spec = default(TimeSpec);
            return LibC.clock_gettime(ClockThreadCpuTimeId, ref spec) == 0
                ? (spec.Seconds * 1_000_000_000L) + spec.Nanoseconds
                : throw new InvalidOperationException("clock_gettime(CLOCK_THREAD_CPUTIME_ID) failed");
        }

        return Stopwatch.GetTimestamp(); // other systems: wall clock (not a CI target)
    }

    public static TimeSpan CpuTime()
    {
        if (OperatingSystem.IsWindows())
        {
            return Kernel32.GetThreadTimes(Kernel32.GetCurrentThread(), out _, out _, out var kernel, out var user)
                ? TimeSpan.FromTicks(kernel + user)
                : throw new InvalidOperationException("GetThreadTimes failed");
        }

        return OperatingSystem.IsLinux() ? TimeSpan.FromTicks(Now() / 100) : Stopwatch.GetElapsedTime(0, Now());
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TimeSpec
    {
        public long Seconds;
        public long Nanoseconds;
    }

    private static class Kernel32
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll")]
        internal static extern IntPtr GetCurrentThread();

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool QueryThreadCycleTime(IntPtr threadHandle, out ulong cycleTime);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetThreadTimes(IntPtr threadHandle, out long creationTime, out long exitTime, out long kernelTime, out long userTime);
    }

    private static class LibC
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        [DllImport("libc", EntryPoint = "clock_gettime", SetLastError = true)]
        internal static extern int clock_gettime(int clockId, ref TimeSpec spec);
    }
}
