using System.Collections.Generic;
using System.Globalization;

namespace WindowsDiagnosticsApp.Services
{
    /// <summary>Symbolic names for common Windows bug check (stop) and live kernel dump codes.</summary>
    public static class BugCheckNames
    {
        private static readonly Dictionary<uint, string> Names = new()
        {
            [0x0A] = "IRQL_NOT_LESS_OR_EQUAL",
            [0x18] = "REFERENCE_BY_POINTER",
            [0x19] = "BAD_POOL_HEADER",
            [0x1A] = "MEMORY_MANAGEMENT",
            [0x1E] = "KMODE_EXCEPTION_NOT_HANDLED",
            [0x24] = "NTFS_FILE_SYSTEM",
            [0x3B] = "SYSTEM_SERVICE_EXCEPTION",
            [0x4E] = "PFN_LIST_CORRUPT",
            [0x50] = "PAGE_FAULT_IN_NONPAGED_AREA",
            [0x77] = "KERNEL_STACK_INPAGE_ERROR",
            [0x7A] = "KERNEL_DATA_INPAGE_ERROR",
            [0x7E] = "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED",
            [0x7F] = "UNEXPECTED_KERNEL_MODE_TRAP",
            [0x9F] = "DRIVER_POWER_STATE_FAILURE",
            [0xA0] = "INTERNAL_POWER_ERROR",
            [0xAB] = "SESSION_HAS_VALID_POOL_ON_EXIT",
            [0xBE] = "ATTEMPTED_WRITE_TO_READONLY_MEMORY",
            [0xC2] = "BAD_POOL_CALLER",
            [0xC4] = "DRIVER_VERIFIER_DETECTED_VIOLATION",
            [0xD1] = "DRIVER_IRQL_NOT_LESS_OR_EQUAL",
            [0xEA] = "THREAD_STUCK_IN_DEVICE_DRIVER",
            [0xEF] = "CRITICAL_PROCESS_DIED",
            [0xF7] = "DRIVER_OVERRAN_STACK_BUFFER",
            [0xFC] = "ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY",
            [0x101] = "CLOCK_WATCHDOG_TIMEOUT",
            [0x109] = "CRITICAL_STRUCTURE_CORRUPTION",
            [0x116] = "VIDEO_TDR_FAILURE",
            [0x117] = "VIDEO_TDR_TIMEOUT_DETECTED",
            [0x119] = "VIDEO_SCHEDULER_INTERNAL_ERROR",
            [0x124] = "WHEA_UNCORRECTABLE_ERROR",
            [0x133] = "DPC_WATCHDOG_VIOLATION",
            [0x139] = "KERNEL_SECURITY_CHECK_FAILURE",
            [0x141] = "VIDEO_ENGINE_TIMEOUT_DETECTED",
            [0x144] = "BUGCODE_USB3_DRIVER",
            [0x154] = "UNEXPECTED_STORE_EXCEPTION",
            [0x15F] = "CONNECTED_STANDBY_WATCHDOG_TIMEOUT_LIVEDUMP",
            [0x193] = "VIDEO_DXGKRNL_LIVEDUMP",
            [0x1A1] = "WIN32K_CALLOUT_WATCHDOG_LIVEDUMP",
            [0x1B0] = "VIDEO_MINIPORT_FAILED_LIVEDUMP",
            [0x1000007E] = "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED_M",
            [0x1000008E] = "KERNEL_MODE_EXCEPTION_NOT_HANDLED_M",
            [0x100000EA] = "THREAD_STUCK_IN_DEVICE_DRIVER_M"
        };

        public static bool TryGetName(uint code, out string name) => Names.TryGetValue(code, out name!);

        /// <summary>Parses "0x1A", "1a" or "0000001A" into a 32-bit code.</summary>
        public static bool TryParse(string? code, out uint value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(code)) return false;

            var hex = code.Trim();
            if (hex.StartsWith("0x", System.StringComparison.OrdinalIgnoreCase)) hex = hex[2..];
            if (!ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var wide) || wide > uint.MaxValue)
                return false;

            value = (uint)wide;
            return true;
        }

        /// <summary>"0x0000001A MEMORY_MANAGEMENT", or the normalized code when the name is unknown.</summary>
        public static string Format(string? code)
        {
            if (!TryParse(code, out var value))
                return string.IsNullOrWhiteSpace(code) ? "Unknown stop code" : code.Trim();

            var normalized = $"0x{value:X8}";
            return TryGetName(value, out var name) ? $"{normalized} {name}" : normalized;
        }
    }
}
