using System;
using System.Runtime.InteropServices;

namespace Company.EplanProjectBackup.Core
{
    // Time of the machine, not of the EPLAN process. On some workstations EPLAN runs with a
    // frozen process clock (time functions are intercepted), so DateTime.Now never reaches a
    // scheduled time. The kernel keeps the real system time in KUSER_SHARED_DATA, a page mapped
    // read-only into every process; intercepting time functions does not change it.
    public sealed class SystemClock
    {
        // KUSER_SHARED_DATA.SystemTime (KSYSTEM_TIME: LowPart, High1Time, High2Time), FILETIME UTC.
        private static readonly IntPtr SystemTimeLow = new IntPtr(0x7FFE0014);
        private static readonly IntPtr SystemTimeHigh1 = new IntPtr(0x7FFE0018);
        private static readonly IntPtr SystemTimeHigh2 = new IntPtr(0x7FFE001C);

        private readonly Func<long> _readFileTimeUtc;
        private readonly TimeZoneInfo _zone;

        public SystemClock(Func<long> readFileTimeUtc, TimeZoneInfo zone)
        {
            _readFileTimeUtc = readFileTimeUtc;
            _zone = zone;
            KernelAvailable = true;
        }

        // False after the last read fell back to the process clock.
        public bool KernelAvailable { get; private set; }

        public DateTime UtcNow
        {
            get
            {
                try
                {
                    var fileTime = _readFileTimeUtc();
                    if (fileTime > 0)
                    {
                        KernelAvailable = true;
                        return DateTime.FromFileTimeUtc(fileTime);
                    }
                }
                catch (Exception)
                {
                    // Fall through to the process clock.
                }

                KernelAvailable = false;
                return DateTime.UtcNow;
            }
        }

        public DateTime LocalNow
        {
            get { return TimeZoneInfo.ConvertTimeFromUtc(UtcNow, _zone); }
        }

        public DateTime Today
        {
            get { return LocalNow.Date; }
        }

        public static SystemClock Kernel()
        {
            return new SystemClock(ReadKernelSystemTime, TimeZoneInfo.Local);
        }

        // High1Time and High2Time are written around LowPart; equal values mean a consistent read.
        private static long ReadKernelSystemTime()
        {
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var high1 = Marshal.ReadInt32(SystemTimeHigh1);
                var low = (uint)Marshal.ReadInt32(SystemTimeLow);
                var high2 = Marshal.ReadInt32(SystemTimeHigh2);
                if (high1 == high2)
                {
                    return ((long)high1 << 32) | low;
                }
            }

            throw new InvalidOperationException("KUSER_SHARED_DATA.SystemTime was not read consistently.");
        }
    }
}
