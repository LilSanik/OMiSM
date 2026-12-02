# BilliumMoto's OM to SM Converter (LilSanik Offset Fix)

A modern, enhanced fork of [BilliumMoto/OMiSM](https://github.com/BilliumMoto/OMiSM) with **bidirectional conversion between osu!mania and StepMania / Etterna** (`.osu`/`.osz` ↔ `.sm`/`.ssc`), featuring automatic audio offset compensation, `.osz` pack bundling, intelligent multi-difficulty packaging, scroll velocity normalization, and Etterna-accurate background extraction.

[![Latest Release](https://img.shields.io/github/v/release/LilSanik/OMiSM?include_prereleases&label=Latest%20Release)](https://github.com/LilSanik/OMiSM/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%20x64%20%7C%20Linux%20x64-blue.svg)](https://github.com/LilSanik/OMiSM/releases)
[![License](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)

---

## Download

Get the portable standalone binaries from the Releases page:

* **Windows (x64)**: **[`OMtoSMConverter.exe`](https://github.com/LilSanik/OMiSM/releases/latest)**
* **Linux (x64 GUI)**: **[`OMtoSMConverter-linux-x64`](https://github.com/LilSanik/OMiSM/releases/latest)** (`chmod +x OMtoSMConverter-linux-x64 && ./OMtoSMConverter-linux-x64`)

*No installation required. Zero external dependencies (self-contained single-file executables).*

---

## Key Features & Fixes in this Fork

### 1. Dynamic Audio Offset Correction
In the original converter, a hardcoded fudge factor was used, which caused charts converted between osu! and StepMania / Etterna to have an off-sync desync (~20 ms to ~76 ms). This fork introduces native, per-file audio lag detection and exact mathematical inversion:
* **MP3 (with Xing/LAME frame)**:
  * At 48,000 Hz: compensates for **+76 ms** (encoder padding + osu! engine latency).
  * At 44,100 Hz: compensates for **+69 ms**.
* **MP3 (without Xing frame / direct DAW exports)**: compensates for **+19 ms**.
* **OGG / Vorbis, WAV & FLAC**: compensates for osu!'s BASS engine baseline playback buffer latency (**+19 ms**), perfectly aligning notes with audio transients.

### 2. Bidirectional Etterna / StepMania (`.sm` / `.ssc`) → osu!mania (`.osz`)
* **Single Chart Folder / `.sm` / `.ssc`**: Dragging a chart folder converts it into an individual `.osz` package with exact inverse offset compensation.
* **Full Pack Folder**: Dragging an Etterna/StepMania pack folder packages all charts into a single `<PackName>.osz`, naming each difficulty as `ChartTitle (Credit)` and disambiguating audio/background assets automatically (stray `.osu` files inside Etterna packs are ignored).
* **BPM Scroll Normalization (SV)**: Charts with BPM changes automatically receive inherited green timing points (`uninherited = 0`) calibrated to the dominant BPM so scroll speed remains constant like Etterna CMod.
* **Etterna-Accurate Background Detection**: If `#BACKGROUND` is empty or unspecified, it checks filename hints (`bg`, `background`, ends with `bg`) or classifies images by dimensions (`>= 320x240`, skipping banners/CDTitles) matching Etterna's exact `Song::TidyUpData` algorithm.

### 3. Compressed `.osz` Package Support (osu! → SM)
* Directly drag and drop `.osz` beatmap files into the window. The application automatically unpacks and processes them.

### 4. Multi-Difficulty & Song Pack Handling (osu! → SM)
* **Shared Audio**: When a beatmap set contains multiple `.osu` files that share the same song audio, they are merged into a single StepMania chart (`.sm`) under distinct difficulty slots (`Beginner`, `Easy`, `Medium`, `Hard`, `Challenge`), preserving their original difficulty names in the `#NOTES` description.
* **Song Packs (Different Audio per Difficulty)**: When a mapset contains multiple `.osu` files with different audio tracks (typical of community song packs), the converter outputs separate `.sm` files for each song:
  * `#TITLE`: set to the specific difficulty/song name.
  * `#SUBTITLE`: set to the overarching pack title.

### 5. Smart Background Selection
* When difficulties within an osu! mapset use different background images, the converter selects the background from the difficulty with the highest note count.

### 6. 100% Self-Contained Portable Executable
* `bass.dll` is embedded as an embedded resource and extracted dynamically at runtime to temporary storage, allowing the executable to run standalone anywhere without loose DLLs.

---

## Usage

1. Open `OMtoSMConverter.exe`.
2. Drag and drop any `.osu`/`.osz` files/folders (for osu! → SM conversion) or Etterna `.sm`/`.ssc` chart/pack folders (for Etterna → osu! conversion) directly into the converter window.
3. Converted files will be generated next to `OMtoSMConverter.exe`:
   * StepMania folders containing `.sm`, audio, and background.
   * Single `.osz` packages ready to be opened directly in osu!.
4. Press `e` in the window to clear the status log at any time.

You can also run it via command line:
```bat
REM Convert osu! mapset to StepMania
OMtoSMConverter.exe "C:\Path\To\Osu\Songs\MapsetFolder"
OMtoSMConverter.exe "C:\Path\To\Song.osz"

REM Convert Etterna chart or pack to .osz
OMtoSMConverter.exe "D:\Games\Etterna\Songs\MyPack\MyChart"
OMtoSMConverter.exe "D:\Games\Etterna\Songs\MyPack"
```

---

## Building from Source

### Windows (WinForms, .NET Framework 4.5.2+)
```bat
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe OMtoSMConverter.sln /p:Configuration=Release
```

### Linux (Avalonia UI, .NET 8 SDK)
```bash
dotnet publish OMtoSMConverter.Linux/OMtoSMConverter.Linux.csproj \
  -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish-linux
```

---

## Credits

* Original OMtoSMConverter by [BilliumMoto](https://github.com/BilliumMoto/OMiSM).
* Bidirectional conversion, offset detection, `.osz` packaging, SV normalization, and multi-difficulty handling by [LilSanik](https://github.com/LilSanik).
