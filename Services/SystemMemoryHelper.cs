using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;

namespace WindowsDiagnosticsApp.Services
{
    public static class SystemMemoryHelper
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        public static (long Total, long Available) GetMemoryBytes()
        {
            var mem = new MEMORYSTATUSEX
            {
                dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>()
            };

            if (!GlobalMemoryStatusEx(ref mem))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "GlobalMemoryStatusEx failed.");
            }

            return (checked((long)mem.ullTotalPhys), checked((long)mem.ullAvailPhys));
        }

        public static (string Total, string Available) GetMemoryMb()
        {
            try
            {
                var (totalBytes, availBytes) = GetMemoryBytes();
                const long mb = 1024L * 1024L;

                string total = totalBytes >= mb
                    ? string.Format(CultureInfo.InvariantCulture, "{0:N0} MB", totalBytes / mb)
                    : "N/A";
                string avail = availBytes >= mb
                    ? string.Format(CultureInfo.InvariantCulture, "{0:N0} MB", availBytes / mb)
                    : "N/A";

                return (total, avail);
            }
            catch
            {
                return ("N/A", "N/A");
            }
        }

        public static double GetMemoryUsagePct()
        {
            try
            {
                var (totalBytes, availBytes) = GetMemoryBytes();
                if (totalBytes <= 0) return 0;
                long usedBytes = Math.Max(0, totalBytes - availBytes);
                return usedBytes * 100.0 / totalBytes;
            }
            catch
            {
                return 0;
            }
        }
    }
}
