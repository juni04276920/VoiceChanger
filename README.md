# VoiceChanger Suite (v4.5.1)

A real-time Windows desktop voice changer, AI voice conversion (RVC/ONNX) engine, and soundboard utility built with C# and .NET 10.

## Key Features

- **Real-Time Voice Engine & Effect Chain:**
  - Low-latency microphone routing to virtual audio cables (`CABLE Input`) for seamless integration with Discord, games, and streaming apps.
  - Toggleable audio effect chain, A/B preset comparison, activation modes, and instant Panic kill-switch.
- **Built-in RVC `.pth` to `.onnx` Converter:**
  - Automatically converts PyTorch RVC voice models (`.pth`) into dynamic-length ONNX models directly inside the app or via drag-and-drop (`RVC_ONNX_변환.bat`) without requiring manual `models_onnx.py` exports.
  - Built-in verification ensures audio parity before saving and avoids common shape/slice runtime errors (`l_sin_gen/Unsqueeze`, `Pad_2`, `Slice_2`).
- **Integrated Soundboard:**
  - Drag-and-drop sound tiles, audio file testing, and direct YouTube clip-to-soundboard extraction.
- **Adaptive UI & Remote Control:**
  - Clean 4-tab layout (**Home**, **Voice**, **Soundboard**, **Audio**) with keyboard shortcuts (`Ctrl+1`–`4`, `Ctrl+K` quick launcher, `F1` help).
  - System-aware Light/Dark themes and responsive resizing down to a compact mini-remote mode.

## Prerequisites

- **OS:** Windows 10 / 11 (x64)
- **SDK:** [.NET 10 SDK](https://dotnet.microsoft.com/download)
- **Virtual Audio:** VB-CABLE (or equivalent virtual audio driver for output routing)
- *(Optional)* Local RVC runtime (`runtime\python.exe`) for converting `.pth` models to `.onnx`

## Quick Start (Build from Source)

1. Clone or extract the repository to a short path without non-ASCII characters (e.g., `C:\VoiceChanger`).
2. Run **`setup.bat`** to verify the .NET 10 SDK, restore NuGet packages, check virtual audio drivers, and configure firewall rules.
3. Run **`build.bat`** to compile the application into `Output\VoiceChanger.exe`.
4. Launch **`Output\VoiceChanger.exe`** and follow the first-run setup checklist (Microphone → Virtual Cable Output → Engine Start → Mic Monitoring).

## Project Structure

- `App.cs`, `MainWindow*.cs`, `GamingWindow.cs`, `VoiceLabWindow.cs` — Core WinForms UI, audio routing, and control logic
- `Modules/`, `Plugins/` — Modular audio processing and plugin loader (`Assembly` memory-safe for single-file builds)
- `Presets/`, `Sounds/` — Voice presets and soundboard assets
- `setup.bat`, `build.bat`, `RVC_ONNX_변환.bat` — Automated environment setup, build, and model conversion scripts