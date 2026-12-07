using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;

namespace WindowsDiagnosticsApp.Services
{
    public class MinidumpAnalyzerService
    {
        private const string MdmpSignature = "MDMP";

        public string? TryReadStopCode(string filePath)
        {
            try
            {
                var parsed = ParseMinidump(filePath);
                if (!string.IsNullOrWhiteSpace(parsed.StopCode) &&
                    !string.Equals(parsed.StopCode, "Unknown", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(parsed.StopCode, "0x00000000", StringComparison.OrdinalIgnoreCase))
                {
                    return parsed.StopCode;
                }
            }
            catch
            {
            }

            return null;
        }

        public MinidumpAnalysisResult AnalyzeMinidumps(string minidumpDir = @"C:\Windows\Minidump")
        {
            try
            {
                var dmpFiles = new List<string>();

                if (Directory.Exists(minidumpDir))
                {
                    dmpFiles.AddRange(Directory.GetFiles(minidumpDir, "*.dmp", SearchOption.TopDirectoryOnly));
                }

                if (Directory.Exists(@"C:\CrashDumps"))
                {
                    dmpFiles.AddRange(Directory.GetFiles(@"C:\CrashDumps", "*.dmp", SearchOption.TopDirectoryOnly));
                }

                var parsedFileInfos = new List<MinidumpFileInfo>();
                foreach (var filePath in dmpFiles)
                {
                    try
                    {
                        parsedFileInfos.Add(ParseMinidumpHeader(filePath));
                    }
                    catch
                    {
                    }
                }

                var memoryDumpPath = Path.Combine(@"C:\Windows", "MEMORY.DMP");
                var memoryDumpExists = File.Exists(memoryDumpPath);

                MinidumpParseResult? latestParse = null;

                if (parsedFileInfos.Count > 0)
                {
                    var newest = parsedFileInfos.OrderByDescending(f => f.ModifiedAt).First();
                    latestParse = ParseMinidump(newest.FilePath);
                }

                return new MinidumpAnalysisResult
                {
                    MinidumpDir = minidumpDir,
                    MinidumpsFound = parsedFileInfos.Count,
                    FileInfos = parsedFileInfos,
                    HasFullDump = memoryDumpExists,
                    MemoryDumpExists = memoryDumpExists,
                    ResultWithParseDetails = latestParse,
                    UncertaintyNotes = parsedFileInfos.Count == 0
                        ? new List<string> { "No minidump files found to analyze." }
                        : new List<string> { "Local binary header inspection only; full stack unwinding requires symbols." }
                };
            }
            catch (Exception ex)
            {
                return new MinidumpAnalysisResult
                {
                    MinidumpsFound = 0,
                    HasFullDump = false,
                    UncertaintyNotes = new List<string> { $"Error analyzing minidumps: {ex.Message}" }
                };
            }
        }

        private MinidumpFileInfo ParseMinidumpHeader(string filePath)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"Minidump file not found: {filePath}");

            try
            {
                using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                byte[] header = new byte[8];
                int bytesRead = stream.Read(header, 0, header.Length);

                if (bytesRead >= 4 && Encoding.ASCII.GetString(header, 0, 4) == MdmpSignature)
                {
                    return new MinidumpFileInfo
                    {
                        FileName = Path.GetFileName(filePath),
                        FilePath = filePath,
                        SizeBytes = stream.Length,
                        ModifiedAt = File.GetLastWriteTimeUtc(filePath)
                    };
                }

                throw new FormatException("Invalid MDMP signature");
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException)
            {
                return new MinidumpFileInfo
                {
                    FileName = Path.GetFileName(filePath),
                    FilePath = filePath,
                    SizeBytes = 0,
                    ModifiedAt = DateTime.MinValue,
                    HasParseError = true,
                    ParseErrorMessage = $"Access denied or file locked: {ex.Message}"
                };
            }
        }

        private MinidumpParseResult ParseMinidump(string filePath)
        {
            try
            {
                using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                byte[] header = new byte[8];
                int bytesRead = stream.Read(header, 0, header.Length);

                if (bytesRead < 4)
                    throw new EndOfStreamException("Minidump file too small");

                string signature = Encoding.ASCII.GetString(header, 0, 4);
                if (signature != MdmpSignature)
                    throw new FormatException($"Invalid minidump signature: {signature}");

                stream.Seek(0, SeekOrigin.Begin);
                byte[] bugCheckData = new byte[32 * 1024];
                _ = stream.Read(bugCheckData, 0, bugCheckData.Length);

                string? stopCode = ExtractStopCodeFromExceptionStream(bugCheckData);

                return new MinidumpParseResult
                {
                    FilePath = filePath,
                    StopCode = stopCode ?? "Unknown",
                    Parameters = Array.Empty<int>(),
                    ModulesFound = false
                };
            }
            catch (Exception ex)
            {
                return new MinidumpParseResult
                {
                    FilePath = filePath,
                    Error = ex.Message
                };
            }
        }

        private static string? ExtractStopCodeFromExceptionStream(byte[] data)
        {
            try
            {
                if (data.Length < 32) return null;
                uint streamCount = BitConverter.ToUInt32(data, 8);
                uint streamDirRva = BitConverter.ToUInt32(data, 12);

                if (streamCount > 64 || streamDirRva + (streamCount * 12) > data.Length)
                    return null;

                for (uint i = 0; i < streamCount; i++)
                {
                    int entryOffset = (int)(streamDirRva + (i * 12));
                    uint streamType = BitConverter.ToUInt32(data, entryOffset);
                    uint dataSize = BitConverter.ToUInt32(data, entryOffset + 4);
                    uint rva = BitConverter.ToUInt32(data, entryOffset + 8);

                    // ExceptionStream = 6; ExceptionRecord.ExceptionCode is at offset +16 inside MINIDUMP_EXCEPTION_STREAM
                    if (streamType == 6 && dataSize >= 20 && rva + 20 <= data.Length)
                    {
                        uint code = BitConverter.ToUInt32(data, (int)rva + 16);
                        if (code != 0)
                        {
                            return $"0x{code:X8}";
                        }
                    }
                }
            }
            catch
            {
            }

            return null;
        }
    }

    public class MinidumpFileInfo
    {
        public string FileName { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public DateTime ModifiedAt { get; set; }
        public bool HasParseError { get; set; }
        public string? ParseErrorMessage { get; set; }
    }

    public class MinidumpAnalysisResult
    {
        public string MinidumpDir { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public string FileName { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public DateTime ModifiedAt { get; set; }
        public string StopCode { get; set; } = "Unknown";
        public string[] BugCheckParameters { get; set; } = Array.Empty<string>();
        public string ModulesLoaded { get; set; } = string.Empty;
        public int MinidumpsFound { get; set; }
        public List<MinidumpFileInfo> FileInfos { get; set; } = new();
        public MinidumpParseResult? ResultWithParseDetails { get; set; }
        public bool HasSymbols { get; set; }
        public bool HasFullDump { get; set; }
        public bool MemoryDumpExists { get; set; }
        public List<string> UncertaintyNotes { get; set; } = new();
    }

    public class MinidumpParseResult
    {
        public string FilePath { get; set; } = string.Empty;
        public string StopCode { get; set; } = "Unknown";
        public int[]? Parameters { get; set; } = Array.Empty<int>();
        public bool ModulesFound { get; set; }
        public string Error { get; set; } = string.Empty;
    }
}
