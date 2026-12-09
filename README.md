# FragDrive

Windows desktop utility built with **C# and .NET 8 WPF**, packaged as a native Windows installer executable (`.exe`) via **Inno Setup**.

## Overview

FragDrive (formerly `WinDig`) is a Windows diagnostics and system utility packaged for standard Windows installations with a custom application icon and text-encoding fixes.

## Features

* **Native .NET 8 WPF Interface:** Built on C# and .NET 8 WPF for Windows desktop environments.
* **System & Event Log Diagnostics:** Refactored event log handling (`EventLogEntry` references) as part of the .NET 8 WPF migration.
* **Installer Distribution (`.exe`):** Built with Inno Setup (`6.7.0`) for straightforward setup and installation on Windows.
* **Updated Branding & Text Handling:** Renamed from `WinDig` to **FragDrive**, updated the app icon, and resolved text encoding issues.

## Installation (Windows `.exe`)

1. Download the latest `FragDrive` installer `.exe` from `[Releases / Download Link]`.
2. Run the `.exe` installer and follow the setup wizard prompts.
3. Launch **FragDrive** from the Start menu or installation directory.

## Building from Source

### Prerequisites

* Windows (`x86` / `x64` as targeted by your solution configuration)
* **.NET 8 SDK** (with WPF desktop support)
* **Inno Setup** (`6.7.0` or compatible version) if compiling the installer script

### Build Steps

1. Clone the repository:
   ```bash
   git clone <repository-url>
   cd FragDrive
