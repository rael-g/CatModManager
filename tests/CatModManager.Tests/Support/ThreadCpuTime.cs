using System;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace CatModManager.Tests.Support;

/// <summary>
/// Processor time the calling thread has used. A limit on it holds on a busy machine, where the
/// same work takes several times longer by the clock.
/// </summary>
internal static class ThreadCpuTime
{
    public static TimeSpan Now
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                if (!GetThreadTimes(GetCurrentThread(), out _, out _, out var kernel, out var user))
                    throw new Win32Exception();
                return TimeSpan.FromTicks(kernel + user);
            }

            var clock = OperatingSystem.IsMacOS() ? MacThreadClock : LinuxThreadClock;
            if (clock_gettime(clock, out var time) != 0) throw new Win32Exception();
            return TimeSpan.FromSeconds(time.Seconds) + TimeSpan.FromTicks(time.Nanoseconds / TimeSpan.NanosecondsPerTick);
        }
    }

    private const int LinuxThreadClock = 3;
    private const int MacThreadClock = 16;

    [StructLayout(LayoutKind.Sequential)]
    private struct TimeSpec
    {
        public nint Seconds;
        public nint Nanoseconds;
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int clock_gettime(int clock, out TimeSpec time);

    [DllImport("kernel32")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool GetThreadTimes(
        IntPtr thread, out long creation, out long exit, out long kernel, out long user);
}
