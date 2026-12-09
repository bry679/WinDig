# FragDrive

**FragDrive** (`WindowsDiagnosticsApp`) is a native Windows desktop utility built with **C# and .NET 8 (WPF)** for diagnosing system crashes, correlating event logs, trimming idle memory working sets, and monitoring live hardware and gaming performance.

> **100% local · No telemetry.** All scans, log reads, memory trims, and performance checks run locally on your machine.

---

## Features

- **Causes & Fixes**
  - Ranks detected issues by severity (**Critical**, **High**, **Medium**, **Low / info**) and confidence.
  - Breaks down each finding with a clear description, prioritized remediation steps, and raw evidence.
- **Crash Timeline**
  - Aligns crash dump timestamps against `System`, `Kernel-Power`, `WHEA`, and `BugCheck` entries within a **±15-minute** window.
  - Highlights matched stop codes and chronological nearby events.
- **Dumps & Events**
  - Lists `.dmp` files found across `C:\Windows\Minidump`, `C:\CrashDumps`, and `MEMORY.DMP` with file sizes and timestamps.
  - Surfaces recent **Critical** and **Error** entries from Windows event logs.
- **Memory (Working-Set Trim)**
  - Displays real-time RAM usage (`In use`, `Available`, `Installed`) with a radial gauge and top memory-consuming processes.
  - Safely trims working sets of eligible background processes while skipping core system processes, anti-cheat software (`EasyAntiCheat`, `BattlEye`, `Vanguard`, `FACEIT`), game launchers, and GPU driver services.
- **Performance & Power**
  - Tracks live CPU load, memory load, active power scheme (`powercfg`), Windows **Game Mode** status, and GPU details (with live GPU load/temperature when `nvidia-smi` is available).
  - Lets you switch quickly between **High performance** and **Balanced** power plans.
- **Report Export**
  - Exports findings, crash timeline correlations, and logs to JSON (`Ctrl+E`).

---

## Keyboard Shortcuts

| Shortcut | Action |
| :--- | :--- |
| `F5` | Run diagnostic scan |
| `Ctrl+1` | Causes & fixes |
| `Ctrl+2` | Crash timeline |
| `Ctrl+3` | Dumps & events |
| `Ctrl+4` | Memory |
| `Ctrl+5` | Performance |
| `Ctrl+E` | Export report (JSON) |

---

## Release & Installer (`.exe`)

1. Download the latest `FragDrive` release `.exe` installer from `[Releases / Download Link]`.
2. Run the `.exe` installer and follow the setup wizard prompts.
3. Launch **FragDrive** from the Start menu or installation directory.

---

## Building from Source

### Prerequisites
- Windows 10 / Windows 11
- [.NET 8 SDK](https://dotnet.microsoft.com/) (Windows desktop / WPF support)
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) *(optional, if compiling the installer executable)*

### Publish Release Build
Run from the project directory containing `WindowsDiagnosticsApp.csproj`:

```powershell
dotnet publish -c Release --no-incremental
