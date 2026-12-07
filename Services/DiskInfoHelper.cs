using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace WindowsDiagnosticsApp.Services
{
    public static class DiskInfoHelper
    {
        private const long BytesPerGb = 1024L * 1024L * 1024L;

        public static (long TotalBytes, long FreeBytes) GetDiskUsage()
        {
            var systemDriveRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var drive = DriveInfo.GetDrives()
                .FirstOrDefault(d => string.Equals(d.Name, systemDriveRoot, StringComparison.OrdinalIgnoreCase))
                ?? DriveInfo.GetDrives().FirstOrDefault(d => d.Name.StartsWith("C", StringComparison.OrdinalIgnoreCase));

            if (drive == null || !drive.IsReady)
            {
                return (0, 0);
            }

            return (drive.TotalSize, drive.AvailableFreeSpace);
        }

        public static string GetFormattedDiskUsage()
        {
            try
            {
                var (totalBytes, freeBytes) = GetDiskUsage();
                if (totalBytes <= 0)
                {
                    return "C: Unavailable";
                }

                double totalGb = (double)totalBytes / BytesPerGb;
                double freeGb = (double)freeBytes / BytesPerGb;
                double percentFree = (double)freeBytes / totalBytes * 100.0;

                return string.Format(
                    CultureInfo.InvariantCulture,
                    "C: {0:F0} GB free / {1:F0} GB ({2:F0}%)",
                    freeGb,
                    totalGb,
                    percentFree);
            }
            catch (Exception ex)
            {
                return $"C: Error ({ex.Message})";
            }
        }

        public static DriveInfo[] GetAllDrives() => DriveInfo.GetDrives();
    }
}
