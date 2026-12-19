# FSB/BANK Extractor & Rebuilder

<p align="center">
  🌐 <b>Select Documentation Language:</b><br>
  <a href="README.md"><img src="https://img.shields.io/badge/🌐_Korean_README-(Switch_to_Korean)-lightgrey?style=for-the-badge" alt="Switch to Korean README"></a>
  <a href="README_EN.md"><img src="https://img.shields.io/badge/📖_English_README-(Current_Document)-blue?style=for-the-badge" alt="English README (Current Document)"></a>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Windows-10%2B-0078D6.svg?style=flat-square&logo=windows&logoColor=white" alt="OS: Windows 10+">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4.svg?style=flat-square&logo=dotnet&logoColor=white" alt=".NET Framework 4.8">
  <img src="https://img.shields.io/badge/License-GPL%20v3-blue.svg?style=flat-square" alt="License: GPL v3">
  <img src="https://img.shields.io/badge/Powered%20by-FMOD-000000.svg?style=flat-square&logo=fmod&logoColor=white" alt="Powered by FMOD">
</p>

<div align="center">

|                                       CLI Version (v1.x)                                       |                                       GUI Version (v3.x)                                       |
| :------------------------------------------------------------------------------------------: | :-----------------------------------------------------------------------------------------: |
| <img width="400" alt="CLI Screenshot" src="readme-images/캡처_2025_02_19_13_50_51_945.png"> | <img width="400" alt="GUI Screenshot" src="readme-images/캡처_2026_12_16_03_33_16_577.png"> |

</div>

This tool inspects and browses audio streams inside FMOD Sound Bank (`.fsb`) and Bank (`.bank`) files, extracts them as `.wav` files, and lets you replace audio tracks and repackage (**rebuild**) the containers.

> Inspired by `fsb_aud_extr.exe` ([FMOD FSB Files Extractor](https://zenhax.com/viewtopic.php@t=1901.html)) written by id-daemon on the zenhax.com forum, and re-implemented with expanded features in C++ and C#.

- **Key Notices**
  - **Rebuild Support**: Available starting in GUI v3.0.0+. (Not supported in CLI or GUI v2.x)
  - **CLI Development Status**: Development on the C++ and C# CLI versions has stopped. If you need a CLI tool, use the final release **[v1.1.0](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/releases/tag/v1.1.0)**.

- **Table of Contents**
  - [🔍 Key Features and Improvements](#-key-features-and-improvements)
  - [🎧 Codec Support Status](#-codec-support-status)
  - [🔄 Update History](#-update-history)
  - [💾 Download](#-download)
    - [FMOD File Preparation](#fmod-file-preparation)
  - [🛠️ Development Environment](#️-development-environment)
  - [⏩ Usage](#-usage)
  - [❓ Troubleshooting (FAQ)](#-troubleshooting-faq)
  - [⚖️ License](#️-license)
  - [👏 Special Thanks & References](#-special-thanks--references)

<BR>

## 🔍 Key Features and Improvements

### Common Core Features (CLI & GUI)

- **File Container Support (`.fsb` / `.bank`)**: Open `.fsb` files directly or automatically detect FSB containers inside `.bank` (RIFF) files.
- **Output Path & Naming Rules**: Creates subfolders based on source paths, names WAV files using Sub-Sound names, replaces invalid filename characters, and supports UTF-8 paths. (CLI: `-res` · `-exe` · `-o` / GUI: 3 save location modes)
- **Detailed Logging & Progress Display**: CLI shows error/warning messages on the console, writes `[INFO]` · `[WARNING]` · `[ERROR]` tags to its verbose log, and reports sub-sound progress; GUI separates TSV logs from error logs and shows progress bars and processed sizes.
- **Languages & FMOD Versions**: Written in C++17 and C#. Uses FMOD Engine v2.03.06 for CLI and GUI up to v2.1.0, and v2.03.11 for GUI v3.0.0+.

### CLI Version Features (v1.1.0 · New Development Paused)

- **Command-Line Batch Extraction**: Set output folders with `-res`, `-exe`, `-o`, `-v`, and `-h` options for use in batch scripts.
- **Multilingual Sorting & Overwrite Protection**: Creates subfolders per FMOD `language` tag and prevents overwrites by adding `_1`, `_2` suffixes to duplicate filenames.

### GUI Version Features (v3.4.0)

- **Native Parsing & 17-Codec Decoding (No External CLI Required)**
  - Reads FSB1-4 headers and FSB5 sample tables directly with built-in parsers. (Includes single-stream FSB5 inside `.bank`, files whose trailing padding is up to 32 bytes short, and up to 4,096 chunks per container scan.)
  - Decodes 17 codecs directly in memory without external tools (PCM 8/16/24/32/Float, FSB/Xbox IMA, MP2/MP3 with NLayer fallback, CELT 0.6.1/0.11.0, Ogg Vorbis/Vorbis/FADPCM, VAG, GC-ADPCM, ATRAC9, XMA1/2, Opus).
  - Playback and extraction use the same in-memory decode path wherever possible, with `vgmstream-cli.exe` available as a fallback for legacy FSB3-4 Ogg/CELT files that the built-in decoder cannot handle.

- **Audio Rebuild (Rebuild Manager · FSB1-4 & FSB5)**
  - **General FSB5 & Opus**: Uses `fsbankcl.exe` to rebuild into **Vorbis, FADPCM, PCM (16-bit), or Opus**. `Opus` sources are decoded with `libopus` and rebuilt into any of those four formats; when Vorbis is selected, compression quality is tuned automatically so the output fits within the original data window.
  - **FSB5 Direct Same-Codec Patching**: Re-encodes **CELT (libcelt), IMA ADPCM, GC-ADPCM (DSP), and MPEG (LAME)** with built-in/bundled encoders without `fsbankcl.exe` and writes directly into the original sample data slots. (FSB5 MPEG still needs `fsbankcl.exe` to enter Rebuild Manager.)
  - **Legacy FSB1-4**: Replaces sample payloads in place with 10 encoders while keeping the original container layout and size. Supports sample-rate conversion, mono↔stereo conversion, loop metadata preservation, and stepped low-bitrate encoding (down to 24 and 16 kbps) for 16/22.05/24 kHz MPEG-2.
  - **Multi-Format Input & Auto-Matching**: Supports 7 input formats (`.wav`, `.ogg`, `.mp3`, `.flac`, `.aif`, `.aiff`, `.m4a`) with Exact Match and suffix-stripped Smart Match.
  - **Pre-Validation & File Protection**: Flags length differences (5ms or 0.5%, max 50ms) as `[LONG]`, `[SHORT]`, and `[ERR]`; blocks Rebuild Manager entry for decode-only/unsupported FSB5 codecs (XMA, ATRAC9, VAG); and fails legacy XMA builds with `No encoder: XMA is decode-only.`. Automatically strips unintended `smpl` loop chunks from replacements for non-looped sources, updates `.bank` chunk sizes, verifies temporary files before replacing targets, protects original paths of encrypted files, and cleans up external tools on cancel.

- **Encrypted File Auto Key Search & Batch Decryption**
  - The batch decryption window (with UI virtualization, visible password fields, and High DPI scaling) provides per-row **Search**, manual **Check**, and batch **Search All Automatically**.
  - Finds keys without a built-in key DB by checking the shared key pool first, then running Stage 1 (64KB streaming scan of same-folder Unity `*.assets` up to 1 GiB + in-container strings and 4+ repeated zero bytes) → Stage 2 (folder, subfolders, and game root), validating candidates via header and sample-table checks.
  - Streams decryption for FSB1-5 and `.bank` into an isolated temp subfolder (`FSBExtractorDecrypted`) accessible only to the current user, reuses confirmed keys in the same session, and separates storage I/O and out-of-memory errors from wrong keys. Whole FSB containers are decrypted in 1MiB chunks, and `.bank` embedded payloads in 64KB chunks.
  - Passwords are encoded as Windows-1252; characters outside Windows-1252 may turn into `?` and fail. Inconclusive 64-byte pre-checks fall back to full structure checks, unless both probes return `-1` (definitive failure).
  - Search limits: 4,096 folders, 32 markers and 64 candidates per Unity asset, 4,096 candidates per folder, 1/2-minute per-folder cache (up to 32 folders), and a shared key pool storing 256 keys (testing up to 16 first).

- **Settings & Duplicate Filename Handling (`File > Settings...`)**
  - Saves preferences in `settings.json` next to the executable (falling back to `%LOCALAPPDATA%\FSB_BANK_Extractor\settings.json` if read-only).
  - **Temporary Folder**: Lets you pick and validate one folder on any drive for rebuild workspaces, decrypted copies, external decoder temp files, and `fsbankcl -cache_dir`. Rejects drive roots, Windows/Program Files, user profile root, app install folder, file paths, unwritable paths, and paths over 260 characters including the workspace name. With default `%TEMP%`, `fsbankcl` uses `Documents\FMOD SoundBank Generator\Cache`.
  - **Duplicate File Names Policy**: Choose `Rename automatically` (`_1`, `_2`), `Overwrite the existing file`, or `Skip the item` (counted separately as `Skipped`).
  - Automatically saves and restores extraction path settings, behavior options (`Auto-Play on Select`, `Loop Playback`, `Save Detailed Logs`), and `Audio Analyzer` tool/panel states.

- **Real-Time Audio Analyzer & Preview**
  - Renders double-buffered Waveform, Spectrum, Spectrogram, and Oscilloscope views (the Vectorscope is triple-buffered) while measuring per-channel RMS/Peak, Clip Events (clip LED stays lit for at least 500ms), and DC Offset (`n/a` when unmeasurable).
  - Measures LUFS and True Peak (dBTP) using broadcast presets such as EBU R 128, and calibrates Vectorscope delay and frequency axes (FFT, Spectrum, Spectrogram) to the active output sample rate.
  - Uses a 5ms mixer timer, 16ms output buffer, and 16ms analyzer render timer for responsiveness; plays immediately on first selection and uses a 120ms debounce plus a 50ms session-cleanup delay on rapid consecutive selections. Supports FMOD Studio `Sustaining` playback state and accurate playback error reporting.

- **Navigation · Metadata · Export · Unified Logs**
  - Restores GUID names via auto or manual `.strings.bank` loading and provides fast search filtering, **Open File Location**, and Index Tools (**Jump to Index**, **Select Range**).
  - Shows 3D Sound, Music Channel, Metadata Tags, and Sync Points properties, and supports CSV export (with formula-injection protection and original display paths for encrypted files), checked batch extraction, and single-item extraction.
  - Saves all detailed TSV logs, error logs (`ErrorLog_*.log`), and crash logs (`crash_*.log`) under `logs\` next to the executable, with Explorer-style folder pickers, drag-and-drop, shortcuts, High DPI, and Windows long-path support.

- **Split Architecture & Large-File Optimization**
  - Built separately as 64-bit (`_x64.exe`) and 32-bit (`_x86.exe`), checking architecture-specific folders first (`runtime\<lib>\<arch>\`; `runtime\fmod\native\<arch>\` and `runtime\fmod\fsbank\` for FMOD). Checks DLL bitness before loading and allows x64 emulation on ARM64 Windows.
  - Greatly speeds up bulk extraction using file handle caching, multi-threaded per-container extraction (up to 32 workers), and skipping unnecessary forced disk flushes (while keeping temporary-file checks before replacing targets).
  - Uses 64-bit offsets for >4 GiB containers and falls back to in-memory decoding/loading whenever playback or extraction passes FMOD's 32-bit offset limit.
  - Loads large trees in batches of 100 nodes and clears them in batches of 1,000 (showing 0-50% for analysis and 50-100% for loading the tree), and cleans up active tasks before exiting immediately to avoid UI freezes and shutdown hangs.

<BR>

## 🎧 Codec Support Status

| Codec | Playback | Extraction | Rebuild | Key Behavior |
| :--- | :---: | :---: | :---: | :--- |
| **PCM&nbsp;8-bit** | FSB1-5 | FSB1-5 | FSB1-4&nbsp;(Keep)<br>FSB5&nbsp;(Convert) | Direct in-memory WAV wrapping (`^ 0x80` sign flip) · FSB5 converts to Vorbis/FADPCM/PCM/Opus |
| **PCM&nbsp;16-bit** | FSB1-5 | FSB1-5 | FSB1-4&nbsp;(Keep)<br>FSB5&nbsp;(Choice) | Uncompressed direct WAV wrapping or FMOD API decode · FSB5 chooses Vorbis/FADPCM/PCM/Opus |
| **PCM&nbsp;24/32-bit&nbsp;·&nbsp;Float** | FSB5 | FSB5 | FSB5&nbsp;(Convert) | FSB5-only formats · Converts to Vorbis/FADPCM/PCM/Opus on rebuild (untested on real files) |
| **IMA&nbsp;ADPCM&nbsp;(FSB&nbsp;IMA)** | FSB1-5 | FSB1-5 | FSB1-5&nbsp;(Keep) | Built-in C# decoder/encoder · Direct in-place patching for both legacy and FSB5 |
| **Xbox&nbsp;IMA** | FSB1-4 | FSB1-4 | FSB1-4&nbsp;(Keep) | Built-in C# decoder/encoder (1-2ch only) · Byte-exact re-encoding match |
| **MPEG&nbsp;Layer&nbsp;2&nbsp;(MP2)** | FSB1-4 | FSB1-4 | FSB1-4&nbsp;(Keep) | FMOD API + `NLayer` fallback · Multichannel supports 4+ even channels |
| **MPEG&nbsp;Layer&nbsp;3&nbsp;(MP3)** | FSB1-5 | FSB1-5 | FSB1-5&nbsp;(Keep)<br>FSB5&nbsp;(Convert) | FMOD API + `NLayer` fallback · FSB5 defaults to direct MPEG (LAME) or converts via Target |
| **CELT&nbsp;(libcelt&nbsp;0.6.1)** | FSB1-5 | FSB1-5 | FSB3-5&nbsp;(Keep) | Built-in parser + `libcelt` DLL · FSB5 patches directly without `fsbankcl` |
| **CELT&nbsp;(libcelt&nbsp;0.11.0)** | FSB1-5 | FSB1-5 | FSB3-5&nbsp;(Keep) | Built-in parser + `libcelt` DLL · Auto-detects 0.6.1/0.11.0 · Keeps 44.1/48kHz mono/stereo |
| **Ogg&nbsp;Vorbis** | FSB3-4 | FSB3-4 | FSB3-4&nbsp;(Keep) | FMOD API decoding · Keeps `OggS` payload and size · Optional `vgmstream-cli.exe` fallback |
| **Vorbis&nbsp;(FSB5)** | FSB5 | FSB5 | FSB5&nbsp;(Choice) | FMOD API + built-in sample table · `fsbankcl.exe` (Vorbis/FADPCM/PCM/Opus) with quality tuning |
| **FADPCM** | FSB5 | FSB5 | FSB5&nbsp;(Choice) | FMOD API (Codec ID 16) + built-in sample table · Selectable build via `fsbankcl.exe` |
| **VAG&nbsp;(PS-ADPCM)** | FSB1-4 | FSB1-4 | FSB1-4&nbsp;(Keep) | Built-in C# decoder/encoder · Supports both stereo interleaved and planar layouts |
| **GC-ADPCM** | FSB1-5 | FSB1-5 | FSB1-5&nbsp;(Keep) | Built-in C# decoder/encoder · Needs coefficient tables · Direct patching for legacy and FSB5 |
| **ATRAC9&nbsp;(AT9)** | FSB5 | FSB5 | No | Built-in C# decoder (`LibAtrac9`) · 256-sample delay compensation · Decode-only |
| **XMA&nbsp;(XMA1/XMA2)** | FSB3-5 | FSB3-5 | No | Built-in C# decoder (excludes `BASICHEADERS`) · Decode-only |
| **Opus** | FSB5 | FSB5 | FSB5&nbsp;(Choice) | Built-in parser + `libopus` DLL (`opus.dll`) · Builds Opus/Vorbis/FADPCM/PCM via `fsbankcl.exe` (44.1kHz sources convert to 48kHz) |

- <details>
  <summary><b>Codec-by-Codec Verification Files & Notes - Click to Expand</b></summary>

  > **⚠️ Note**
  > - Tested with game-extracted files, community-submitted files, and synthetic test fixtures. (Codecs without real files were tested using synthetic fixtures.)
  > - Not every rebuilt file has been tested inside its game, so live game behavior may vary.
  > - If you run into a bug, please open a GitHub Issue with the file and reproduction steps.

  - **PCM 8-bit**
    - **Decoding**: Verified extraction on test file `pcm8.fsb` (1/1 sub-sound)
    - **Encoding**: Verified size preservation on FSB3-4 test fixture (supports FSB1-4) / FSB5 converts to Vorbis, FADPCM, PCM, or Opus

  - **PCM 16-bit**
    - **Decoding**
      - Inversion: Verified playback and extraction of 6,488/6,488 PCM16 sub-sounds across 47 FSB files
      - Assetto Corsa Rally: Verified playback and extraction of PCM16 sub-sounds across 105/105 bank files
      - Hot Wheels World Race: Verified playback and extraction of 102/102 PCM16 sub-sounds across 17 FSB files
      - `pl_FSB1-PCM16.fsb` (synthetic fixture): Verified 2/2 sub-sounds extraction
    - **Encoding**
      - Inversion: Verified rebuild of 6,488/6,488 PCM16 sub-sounds across 47 FSB files
      - Assetto Corsa Rally: Verified rebuild of PCM16 sub-sounds across 105/105 bank files
      - `pl_FSB1-PCM16.fsb` (5,144 B, 2/2 sub-sounds): Verified FSB1 size preservation / FSB5 chooses Vorbis, FADPCM, PCM, or Opus under `Target`

  - **PCM 24/32-bit · Float**
    - **Decoding**: FSB5-only support implemented (untested on real game or test fixtures)
    - **Encoding**: Cannot keep original codec; converts to Vorbis, FADPCM, PCM (16-bit), or Opus

  - **IMA ADPCM (FSB IMA)**
    - **Decoding**
      - The Witcher 2: Verified extraction of 122/122 IMA sub-sounds across 283 FSB files
      - Manhunt 2: Verified playback and extraction of 32,675/32,675 IMA sub-sounds across 74 FSB files
      - BioShock: Verified playback and extraction of 2,091/2,091 IMA sub-sounds across 21 FSB files
      - Hard Reset Redux: Verified extraction of FSB5 `data_sound_character_human.fsb` (71/71 sub-sounds) and `data_sound_gui_sfx.fsb` (10/10 sub-sounds)
    - **Encoding**
      - FSB1-4 (Manhunt 2): Verified rebuild of 32,675/32,675 IMA sub-sounds across 74 FSB files
      - FSB5: Direct patching via built-in encoder verified on Fmod5Sharp real samples (`imaadpcm_short.fsb`, `imaadpcm_long.fsb`, `xbox_imaad.fsb`) plus `data_sound_gui_sfx.fsb` (10/10 sub-sounds) and `data_sound_character_human.fsb` (70/71 sub-sounds replaced, 1 kept original due to overflow); 1-2ch verified on real files, 3ch+ and non-interleaved layouts unverified on real files

  - **Xbox IMA**
    - **Decoding**: Verified extraction on The Witcher 2 `cs306_debate.fsb` (12/12 sub-sounds)
    - **Encoding**: Built-in C# encoder (byte-identical output verified when re-encoding the same audio)

  - **MPEG Layer 2 (MP2)**
    - **Decoding**
      - `airrider_113`: Verified extraction of 1,676/1,676 sub-sounds across 5 FSB files
      - Uses the `NLayer` managed decoder when FMOD fails, outputs silence, or handles multichannel streams
    - **Encoding**
      - Verified size preservation on Inversion MP2 files and `airrider_113` `signal.fsb` (34/34 sub-sounds) and `music.fsb` (31/31 sub-sounds)
      - Multichannel supports 4+ even channels such as Strike Suit Zero

  - **MPEG Layer 3 (MP3)**
    - **Decoding**
      - Shantae: Risky's Revenge - Director's Cut: Verified extraction of 263/263 MPEG sub-sounds across 4 FSB files
      - Strike Suit Zero: Verified extraction and playback of `StreamBank.fsb` (2,029/2,029 MPEG sub-sounds, including one 4ch and six 6ch tracks)
      - Kingdoms of Amalur Reckoning: Verified extraction of 54,266/54,266 MPEG sub-sounds across 737 FSB files
      - The Walking Dead: Verified extraction of 34,103/34,103 MPEG sub-sounds across 34,103 FSB files
      - Hard Reset Redux: Verified extraction of `data_sound_gui_sfx_comp.fsb` (32/32 sub-sounds, including a file 4 bytes short at the tail)
      - Uses the `NLayer` managed decoder when FMOD fails or outputs silence
    - **Encoding**
      - FSB1-4: Verified on 737 Kingdoms of Amalur files (including 4 16kHz 32kbps files stepped down to 24kbps to fit) and Strike Suit Zero `StreamBank.fsb` 2,029/2,029 sub-sounds (keeping 4/6ch)
      - FSB5: Direct `MPEG` patching (`Shantae` `effects.fsb` 8/8 sub-sounds, `Hard Reset` `data_sound_gui_sfx_comp.fsb` 32/32 sub-sounds) or conversion to Vorbis, FADPCM, PCM, or Opus via `fsbankcl.exe`

  - **CELT (libcelt 0.6.1)**
    - **Decoding**: The Witcher 2: Verified extraction of 7,207/7,207 sub-sounds across 283 FSB files (7,397 total sub-sounds: 7,275 CELT, 122 IMA), excluding 3 files over 60 MB
    - **Encoding**
      - Direct in-place patching without `fsbankcl`
      - Verified FSB4 rebuild on test fixture `pl_FSB4-CELT-real.fsb` (6/6 sub-sounds)

  - **CELT (libcelt 0.11.0)**
    - **Decoding**: Verified extraction on synthetic fixture `_FSB5_CELT_Synthetic` (41,004 B, 20,480 frames = 0.46s) and fixed output cap unit bug; the >5.9s stereo limit was checked by calculation
    - **Encoding**: Auto-detects 0.6.1 vs 0.11.0; verified size preservation for 44.1/48kHz mono and stereo test fixtures

  - **Ogg Vorbis**
    - **Decoding**: Verified extraction and `OggS` magic on test fixture `synthetic_fsb3_ogg.fsb` (1/1 sub-sound)
    - **Encoding**: Verified size and `OggS` payload preservation on FSB3 test fixture

  - **Vorbis (FSB5)**
    - **Decoding**
      - FMOD SDK official sample `wave_vorbis.fsb`: Verified 1/1 sub-sound extraction
      - WRC Generations: Verified playback and extraction of 91/91 bank files (57,632/57,632 sub-sounds)
      - Assetto Corsa Rally: Verified playback and extraction of Vorbis sub-sounds across 105/105 bank files
      - War Thunder: Verified playback and extraction of Vorbis sub-sounds across 133/279 bank files (133 FSBs)
      - Verified extraction on BekinTech `VO.fsb` (19,597 sub-sounds), Celeste (4,968 sub-sounds), and Creaks (4,486 sub-sounds, key applied)
    - **Encoding**
      - Shantae: Risky's Revenge - Director's Cut `effects.fsb` (8/8 sub-sounds): Verified size preservation and quality tuning
      - Celeste64 `sfx.bank` → Opus conversion rebuild verified
      - WRC Generations (45/91 total bank files), Assetto Corsa Rally (105/105 bank files), War Thunder (133/279 bank files, 133 FSBs), and Creaks (876/876 sub-sounds) rebuilds verified

  - **FADPCM**
    - **Decoding**: Verified extraction on `effects_fadpcm.fsb` (8/8 sub-sounds) and `ui_fadpcm.bank` (150/150 sub-sounds)
    - **Encoding**
      - Selectable build via `fsbankcl.exe` `Target` format
      - Verified FADPCM generation on Shantae: Risky's Revenge - Director's Cut `effects.fsb` (8/8 sub-sounds)

  - **VAG (PS-ADPCM)**
    - **Decoding**: Built-in C# decoder (supports both stereo interleaved and planar layouts)
    - **Encoding**: Verified size preservation and tail-block silence handling on `pl_FSB3-VAG.fsb` (1/1 sub-sound)

  - **GC-ADPCM**
    - **Decoding**: Verified extraction on real file `gcadpcm.fsb` (FSB5, 1ch / 11.025kHz, 8,064 samples)
    - **Encoding**
      - Only samples with coefficient tables can be rebuilt (verified size preservation and 16,172 B re-extraction on FSB4 `pl_FSB4-DSP.fsb` 1/1 sub-sound and FSB5 `gcadpcm.fsb` 1/1 sub-sound)
      - FSB5 verified on a 1ch real file only (multichannel unverified on real files; same-codec only)

  - **ATRAC9 (AT9)**
    - **Decoding**: Verified extraction on reference `sample.at9` and `synthetic_fsb5_at9.fsb` (256-sample encoder delay compensated)
    - **Encoding**: Confirmed non-rebuildable due to no integrated official encoder and platform limits (decode-only, blocked before build)

  - **XMA (XMA1/XMA2)**
    - **Decoding**
      - Supports FSB3 XMA1 and FSB4/5 XMA2 (excludes legacy `BASICHEADERS` compact headers)
      - **Real-game verification**: Decoded and extracted 399 real bitstream sub-sounds across Forza Horizon XBOX 360 FSB4 XMA (`UIInGame.fsb` 207/207 and `UIInGame_Streams.fsb` 192/192 out of 977 files)
      - Verified silent fixtures `zero.xma` and `synthetic_fsb5_xma.fsb` (FSB5)
    - **Encoding**: Non-rebuildable due to no integrated official encoder (decode-only, blocked before build)

  - **Opus**
    - **Decoding**: Verified extraction and 32-byte alignment padding trimming on `opus_rep1s.fsb`, `opus_rep44k.fsb`, and `opus_loop.fsb`
    - **Encoding**: Selectable rebuild to Opus (default), Vorbis, FADPCM, or PCM via `fsbankcl.exe` (verified `opus_rep1s.fsb` and `opus_loop.fsb` keeping loop 1000-40000 and `smpl`; 44.1kHz-labeled sources convert to 48kHz; valid Opus rates are 8/12/16/24/48kHz; multichannel or non-48kHz-1ch real files unverified). Opus-source rebuilding creates a new FSB5 container, regenerating GUIDs, header flags, and container metadata.

  </details>

<BR>

## 🔄 Update History

### v3.4.0 (2026-12-19) - GUI Only

v3.4.0 removes external CLI tool dependencies, **expands built-in parsing and codec decoding**, and adds **broader legacy/FSB5 rebuild support, batch decryption for encrypted files, persistent `Settings`, and large-file optimizations**. (No changes to CLI versions)

- <details>
  <summary><b>Native Parsing & Unified Decode Path - Click to Expand</b></summary>

  - **Direct FSB1-4 Parsing**
    - Reads binary headers directly to handle PCM8/16, IMA, VAG, GC-ADPCM, CELT, and MP2/MP3 internally. Ogg Vorbis detects `OggS` payloads and routes them to FMOD in-memory decoding.
    - Lists concatenated FSB containers (≤64MiB) inside a single `.fsb` file as child nodes, and lists FSB1/2 chunks inside `.bank` files that FMOD fails to open.
    - Fixed FSB4 multichannel MPEG demuxing to retry from the current byte instead of skipping ahead when frame alignment checks fail, preventing 4/6ch channel drift.
  - **FSB5 Parser Improvements & Expanded Enumeration**
    - Rewrote FSB5 sample-entry traversal to step 8 bytes at a time, auto-detect 8+4-byte v1 bank variants, and read `NonInterleaved` flags from the `0x20` word.
    - Allows trailing file padding up to 32 bytes shorter than the declared `dataSize` (e.g., Hard Reset files 4 bytes short at the tail) to enumerate, extract, and rebuild normally.
    - Lists single-stream FSB5 inside `.bank` (`numSubSounds == 0`), zero-length chunks (`dataSize == 0`), and FSB5 CELT, ATRAC9, XMA, IMA, GC-ADPCM, and Opus files that FMOD cannot open directly.
    - Scans MPEG frames to fix zero or mismatched sample lengths in FSB5 MPEG. Free-format payloads ≤64MiB decode in memory until EOF; payloads >64MiB without length info fail instead of writing empty WAVs, while payloads >64MiB with a valid declared sample count stream with a warning. Zero-byte entries in valid sample tables stay listed as nodes.
  - **Unified In-Memory Decode Path**
    - Built-in decoders (ATRAC9, XMA, Opus, etc.) decode to WAV in memory so playback and extraction produce the same output.
    - Keeps source loop points as `smpl` chunks in streaming, CELT, VAG, IMA, and DSP WAV exports, with unified 8-bit PCM sign flipping and direct PCM16/24/32/Float WAV wrapping.
    - Truncated or corrupt MPEG/CELT/Opus packets fail cleanly without writing partial WAVs, and short-reads during streaming rewrite the WAV header to match the actual bytes written.

  </details>

- <details>
  <summary><b>New Codecs & Special Binary Implementations - Click to Expand</b></summary>

  - **Xbox IMA (Built-in Decoder + Encoder)**
    - Decodes 0x24-byte/channel frames (header sample + 63 nibbles) directly and routes 3ch+ or multichannel flags to the multichannel FSB IMA layout.
    - Added an Xbox IMA encoder for same-codec repackaging, reusing original nibbles and step seeds for byte-identical re-encoding of unchanged audio.
  - **ATRAC9 (FSB5)**
    - Added LibAtrac9 (MIT) C# sources under `src\Atrac9\` with guards for truncated superframes and out-of-range quantization indices.
    - Reads the 4-byte ATRAC9 config from FSB5 extra data (type 9) and strips the 256-sample encoder delay for exact PCM alignment.
  - **CELT (libcelt 0.6.1 / 0.11.0)**
    - Parses `0x17C30DF3` magic frames (512 samples/frame) directly and fixed the output-cap unit bug (128MiB cap; measured sample is 0.46s / 20,480 frames, with the >5.9s cap checked by calculation).
    - Legacy FSB chooses the decoder from the container bitstream version; FSB5 probes 0.6.1 and 0.11.0 in order before calling the matching libcelt DLL.
  - **FSB5 GC-ADPCM & Opus**
    - **GC-ADPCM**: Parses type-7 coefficient tables (0x2E block/channel, 16 coefficients) and decodes up to 8 channels to PCM16 WAV using the vgmstream-equivalent formula.
    - **Opus**: Decodes 2-byte length-prefixed packets via libopus DLL, separates 32-byte trailing `0x00` padding so audio heads are not clipped, and strips encoder delay based on declared vs. decoded sample counts.
  - **XMA (XMA1/XMA2)**
    - Implemented a C# decoder ported from FFmpeg `wmaprodec.c` (FSB3 XMA1, FSB4/5 XMA2, excluding `BASICHEADERS`), verified against 399 real-game Forza Horizon FSB4 XMA sub-sounds.
  - **Legacy VAG / IMA / Ogg / FSB1·2 Binaries**
    - Parses FSB1 fixed 64-byte entries without size fields and FSB2 sample-header offsets directly.
    - Decodes 16-byte VAG blocks (both interleaved and planar stereo, resetting invalid predictors) and planar (non-interleaved) IMA ADPCM layouts.

  </details>

- <details>
  <summary><b>Legacy FSB & FSB5 Rebuild Engine - Click to Expand</b></summary>

  - **Rebuild Architecture & Supported Encoders**
    - Legacy **FSB1-4** patches target sample payloads in place and pads leftover space with `0x00` so other sample offsets do not shift.
    - **FSB5 Direct Patching Path**: Re-encodes **CELT, IMA ADPCM, GC-ADPCM, and MPEG (LAME)** directly into original sample slots without `fsbankcl.exe`. (FSB5 MPEG requires `fsbankcl.exe` to open Rebuild Manager.)
    - **General FSB5 & Opus Build Path**: Uses `fsbankcl.exe` to build **Vorbis, FADPCM, PCM (16-bit), and Opus**; `Opus` sources are decoded via `libopus` before building.
    - Supported legacy/direct encoders: PCM8, PCM16, IMA, Xbox IMA, VAG, GC-ADPCM, MP2, MP3, CELT 0.6.1/0.11.0, Ogg Vorbis.
    - Helper transforms: embedded `.bank` FSBs (offset ≠ 0), Catmull-Rom resampling, mono↔stereo conversion, `NOTINTERLEAVED` layout, and stepped bitrate reduction down to 24/16 kbps for 16/22.05/24 kHz MPEG-2.
  - **Container & Codec Rebuild Policies**
    - **Decode-Only / Unsupported Blocking**: FSB5 **AT9, XMA, and VAG** block Rebuild Manager entry with a clear reason. Legacy **XMA** (FSB3 XMA1, FSB4 XMA2) opens in Rebuild Manager but fails with `No encoder: XMA is decode-only.` without touching the original file.
    - **FSB5 MPEG Policy**: Defaults to in-place LAME re-encoding (keeping MPEG), needs `fsbankcl.exe` to open Rebuild Manager, and allows converting to Vorbis/FADPCM/PCM/Opus via `fsbankcl.exe`. Converting non-MPEG sources to MPEG is blocked since there is no standalone container packer.
    - **FSB5 CELT Direct Patching Policy**: Uses the container's sample rate (32-96kHz) with no resampling at 44.1kHz or 48kHz. Prompts for **Force 0.6.1 / Force 0.11.0 / Cancel** if version detection is inconclusive, pads/trims PCM to match original sample counts, and keeps sample tables and loop flags.
    - **FSB5 IMA / GC-ADPCM Direct Patching Policy**: Re-encodes in place while keeping sample tables and loops; if a result overflows its original slot, that item keeps the original audio and shows a warning.
  - **Rebuild Stability Fixes**
    - Fixed 0x20 padding alignment offsets in global mode-0x40 MPEG-aligned containers, always validates temporary files before replacing the target, added >8ch WAV `fmt` parsing, and switched 8-byte compact headers to sample-index lookup.
    - Stopped `OggS` inputs from being mis-encoded as CELT (adding `libogg64.dll`), and fixed the IMA encoder bug where odd nibbles overwrote via `|=` instead of masking with `& 0x0F`.
    - Updates RIFF and all contained chunk (`SND `, etc.) sizes on `.bank` resize and reports `Failed` on error; allows 32-byte tail padding shortfalls; strips unintended `smpl` chunks from non-looped targets; reports `Failed` when requested replacements yield 0 replaced items; protects original encrypted file paths from overwrites; and cleans up temp files right away on cancel.

  </details>

- <details>
  <summary><b>Encrypted File Decryption & Auto Key Search - Click to Expand</b></summary>

  - **Batch Decryption Dialog & UI Virtualization**
    - Collects encrypted containers into one dialog with file index, name, folder path, visible key input, **Search**, and **Check** buttons.
    - Uses UI virtualization and High DPI scaling so hundreds of rows render smoothly without clipped text.
  - **Multi-Stage Automatic Key Search**
    - **Stage 1 (Container & Adjacent Assets)**: Scans same-folder Unity `*.assets` (up to 1 GiB) in 64KB streaming chunks around `FMODStudioSettings` markers, along with 4+ repeated zero-byte backtracking and in-container string scanning (up to 8MiB, excluding filenames).
    - **Stage 2 (Folder & Subdirectories)**: If Stage 1 fails, scans executables, configs, and scripts in the container's folder (or loaded game root) and subfolders while reusing per-folder caches (up to 32 folders).
    - **Search Limits & Caching**: Caps each search root at 15 seconds, 60,000 candidates, 2MiB per file, 64MiB total, and depth 12; reuses partial caches (1 min) on cancel and full caches (2 min) on completion.
    - **Shared Key Pool & Parallel Search**: Checks the session shared key pool first (up to 256 stored, 16 tested first) and searches in parallel using up to 8 threads.
  - **Structural Verification · Isolated Storage · Session Caching**
    - Encodes passwords as **Windows-1252** and checks `FSB` magic, version, sample count, header/data sizes, and codec IDs, falling back to full checks when 64-byte pre-checks are inconclusive.
    - Stores decrypted copies in `%TEMP%\FSBExtractorDecrypted` (or configured Temporary Folder) with current-user-only permissions, separating storage I/O and `OutOfMemoryException` errors from invalid keys.

  </details>

- <details>
  <summary><b>Settings · UI Responsiveness · Large-File Performance · Unified Logs - Click to Expand</b></summary>

  - **Settings (`File > Settings...`) & `settings.json`**
    - Saves Temporary Folder (shared across rebuild workspace, decrypted copies, external decoders, and `fsbankcl -cache_dir`), duplicate filename policy (`Rename automatically` / `Overwrite` / `Skip`), extraction paths, behavior checkboxes, and `Audio Analyzer` tool/panel states.
  - **Parallel Extraction & Large-UI Responsiveness**
    - Runs in-container sub-sound extraction in parallel up to 32 tasks and skips unnecessary per-file disk flushes (while keeping `.partial` verification), yielding \~5-6x faster bulk extraction on test workloads (actual results vary by PC and files).
    - Loads large trees asynchronously in chunks of 100 nodes and clears them in chunks of 1,000 (0-50% analysis / 50-100% UI population) to stop "Not Responding" freezes, and cleans up active tasks before exiting right away to remove WinForms TreeView teardown delays (17.5s → 0.18s at 38,748 nodes).
  - **Unified Logs · Menu Cleanup · Explorer Folder Picker**
    - Saves all TSV, error, and crash logs under `logs\` next to the executable.
    - Organizes `File` into 4 fixed groups, orders the top bar `File → View → Tools`, and uses Explorer-style pickers for all folder dialogs.
  - **Behavior Option Label Cleanup**
    - Renamed `Force Loop` to `Loop Playback` to clarify loop-range/full-sound repeat behavior.
    - Renamed `Verbose Log Save` to `Save Detailed Logs` to clarify detailed logging behavior.
  - **Playback & Analyzer Calibration**
    - Added 16ms output buffer and 16ms render timer, instant playback on first selection, FMOD Studio `Sustaining` state and stream error reporting, output sample-rate calibration for Vectorscope delay and frequency axes (FFT, Spectrum, Spectrogram), 500ms minimum clip LED hold, `n/a` when unmeasurable, and full statistic reset.
  - **Help (`F1`) Window Overhaul**
    - Reorganized the previous two-tab layout into a single window (`Help & License Information`) with **Korean / English (`English`) language switching**, section tree navigation, **Expand All / Collapse All**, and a **GitHub Feedback** button.
    - Overhauled the FMOD EULA notices, credits, and FAQ based on the latest features and runtime paths.

  </details>

- <details>
  <summary><b>Code Quality & Bug Fixes - Click to Expand</b></summary>

  - **Crashes & Abnormal Termination**
    - Fixed x86 Opus decoding calling-convention stack corruption, Audio Analyzer FFT out-of-bounds native reads, null references in Studio Bank/Event/Bus lookups, 1-frame Vectorscope exceptions, ignored startup exceptions, and ATRAC9 quantization index bounds errors.
  - **Data Corruption Prevention & Encoder Fixes**
    - Changed single-file extraction to write `.partial` files before verification and swap, fixed extra minus signs in CSV Excel-formula escaping, fixed VAG tail-block END-flag silencing, Vorbis last-page flushing, non-deterministic MP3 (LAME) mono outputs/memory leaks, and GC-ADPCM/VAG integer overflows.
  - **Parsing Accuracy**
    - Fixed `IGNORETAGS` vs. `GcAdpcm` flag collisions, protected original FSB5 containers when stripping temporary Name Tables via temp-file replacement, checked FMOD API errors on sub-sound counts while protecting zero-length/corrupt entries, expanded legacy header caps (128 → 4,096 B), and improved Korean/special-character filename handling.
  - **Concurrency & Resource Leaks**
    - Fixed external tool pipe deadlocks, wired `CancellationToken` across all paths, fixed playback lock ordering and static waveform/handle cache lifecycles, added 1MiB chunked streaming decryption, and eliminated full-list rebuild freezes when checking search result rows.
  - **Fixed 0th Sub-Sound Silence & Start-Offset Shift**
    - Removed `MODE.OPENONLY` from the playback container cache and playback handles to fix an issue where the `OPENONLY | CREATESTREAM` combination in FMOD 2.03 caused the 0th sub-sound of some containers to play as silence on first playback or start at a shifted offset after playing another item.
    - Opening cached containers as regular streams introduces a small pre-buffer on load, while extraction, metadata lookup, Vectorscope, and other `readData` / one-shot lookup paths keep `OPENONLY` as before.

  </details>

- <details>
  <summary><b>Build Architecture & Runtime Deployment - Click to Expand</b></summary>

  - **Separate x86 / x64 Native Binaries**: Builds separate 32-bit (`..._x86.exe`) and 64-bit (`..._x64.exe`) executables, checking architecture-specific folders first (`runtime\...\<arch>`).
  - **Native Library Fallback Search Paths**:
    - `libcelt`: also checks `runtime\vgmstream\<arch>` and executable subdirectories
    - `opus.dll`: checks `runtime\opus\<arch>` → `runtime\fmod\fsbank\opus.dll` → `runtime\fsbank\opus.dll` → executable folder
    - `twolame`, `libmp3lame`, `libogg` / `libvorbis`: checks only `runtime\<lib>` and executable subdirectories
    - `vgmstream-cli.exe`: checks `vgmstream\vgmstream-cli.exe` only
    - FSBank tool (`fsbankcl.exe`): both x86 and x64 builds share `runtime\fmod\fsbank`

  </details>

<br>

<details>
<summary>📜 Previous Updates - Click to Expand</summary>

> <details>
> <summary>v3.3.1 (2025-12-30) - GUI Only</summary>
> This update focuses on improving **perceived performance** and **responsiveness**. A **caching system** has been introduced to the internal engine to eliminate delays when handling large files. **(No changes to CLI versions)**
>
> -   #### **⚡ Performance Optimization**
>     -   **Improved File Access Structure (Caching):**
>         -   By keeping the connection handle open in memory after analyzing a file, the program **skips the re-reading process** for subsequent playback or extraction requests.
>         -   This allows for **instant playback** without stuttering, even in large `.bank` files with thousands of audio tracks, and reduces unnecessary disk read operations.
>     -   **Improved Batch Extraction Method:**
>         -   The previous method of opening and closing the container for each file extraction has been replaced. Now, **files belonging to the same container are processed in a single batch**.
>         -   Since the container is opened only once to extract all internal sounds consecutively, the extraction speed for a large number of files has been significantly increased.
>
> -   #### **🖱️ User Experience & Stability**
>     -   **Enhanced Auto-Play and Engine Stability:**
>         -   Fixed an issue where audio would not play correctly when rapidly clicking items with the `Auto-Play` option enabled.
>         -   **Debounce handling** has been implemented to filter unnecessary playback requests, and internal resource cleanup timing has been optimized to fundamentally prevent errors during consecutive playback.
>
> -   #### **🛠️ Code Quality Enhancement**
>     -   **Comprehensive Refactoring of Constants:** Scattered messages and configuration values throughout the program have been centralized into separate internal classes, improving management efficiency.
>     -   **Applied Defensive Coding:** Strengthened exception handling for potential issues during the execution and termination phases of key features, making the program more robust.
> </details>
>
> <details>
> <summary>v3.3.0 (2025-12-24) - GUI Only</summary>
>
> This update focuses on pushing **system stability** and **large-file processing performance** to their limits. The internal architecture has been completely redesigned to ensure stable operation without out-of-memory errors, even when working with multi-gigabyte files. **(No changes to CLI versions)**
>
> -   #### **🏗️ Core Architecture Improvements (Major Refactoring)**
>     -   **Introduction of Service-Oriented Architecture (SOA):** The previous monolithic code structure has been modularized by role—such as FMOD control, file loading, extraction services, and rebuild services—dramatically improving code stability and maintainability.
>     -   **Complete Overhaul of the Streaming I/O Engine:** To fundamentally prevent Out-Of-Memory (OOM) issues when processing large `.bank` files, the method of loading entire files into memory has been replaced with a **streaming** approach for reading and writing.
>     -   **Enhanced Process Lifecycle Management:** When executing external build tools (`fsbankcl.exe`), the process state is now strictly tracked, and a forced cleanup logic has been added to ensure no **zombie processes** are left in the background upon task interruption or forced termination.
>
> -   #### **📊 Performance Benchmark (v3.2.0 vs v3.3.0)**
>     -   In a test processing a large container with 38,736 files, **memory usage was reduced by over 95%**, and **task speed nearly doubled**. (Note: Results are based on the test environment and may vary depending on the user's PC specifications and environment.)
>
>         | Category | Item | v3.2.0 | v3.3.0 | Improvement & Analysis |
>         | :--- | :--- | :---: | :---: | :--- |
>         | **System Resources** | **RAM Usage (Peak)** | 6.2 GB | **278 MB** | **95.5% Reduction in Memory Usage** |
>         | **Preparation** | Extraction (38,736 files) | 46m 58s | **18m 36s** | **2.52x Faster Processing Speed** |
>         | **Build Phase** | Avg. Time per Build | 2m 30s | **2m 12s** | 12.0% Reduction in Build Time |
>         | **Optimization** | Total Optimization Time | 20m 03s | **17m 53s** | 10.8% Reduction due to Process Efficiency |
>         | **Overall** | **Total Time** | 1h 07m 10s | **37m 10s** | **44.7% Reduction in Total Work Time** |
>
> -   #### **🚀 Feature Enhancements & Optimizations**
>     -   **Legacy Format (FSB3/4) Support:** For older files (FSB3, FSB4) that are not properly recognized by the latest FMOD API, a **hybrid parsing engine** that directly analyzes the binary header has been implemented. It automatically switches to manual analysis mode if API loading fails, recovering data and enabling **not only structure analysis but also proper playback and extraction for FSB3/4 files**.
>     -   **Enhanced Details Panel (Metadata):** Improved to display not only basic audio properties but also in-depth FMOD internal metadata, such as **3D Sound settings (Min/Max distance, cone angle), Music Channel properties, Metadata Tags, and Sync Points**.
>     -   **Expanded Data Export:**
>         -   **Revamped Log File Header:** The header of extraction and rebuild log files now automatically records system information (OS, CPU cores) and work environment details, improving ease of troubleshooting.
>         -   **Added CSV Data Fields:** When exporting to CSV, columns for the extended metadata mentioned above (3D settings, tags, etc.), as well as **PCM data length and frequency (Hz)**, are now included, enabling more precise data analysis.
>     -   **Improved Optimization Search Logic:** The logic was improved to reuse successfully built files from the binary search process as the final output, eliminating unnecessary rebuild steps.
>     -   **Memory Leak Prevention and Optimization:** Addressed an issue where memory would accumulate when repeatedly opening and closing the Rebuild Manager window. The logic was modified to explicitly release resources and trigger garbage collection (GC) when the window is closed.
>     -   **Resolved Real-time Analyzer Screen Flickering:** To eliminate the screen flickering that occurred when drawing real-time analysis graphs (waveform, spectrum, etc.), **Double Buffering** was forcibly enabled on the panel.
>     -   **High DPI Display Support:** Improved UI rendering to be sharp and clear on high-resolution displays, adapting to Windows display scaling settings.
>     -   **Implemented Intelligent Audio Extraction Method:** By default, a high-speed streaming method is used for extraction. However, if a special format incompatible with streaming is detected, it automatically switches to a memory-based decoding method, ensuring both speed and compatibility.
>     -   **Asynchronous Temporary File Deletion:** Instead of a simple deletion method, the program now uses a background command to clean up leftover temporary files at startup. This completely prevents program launch delays or errors caused by file lock issues.
>     -   **Enhanced Multithreading Stability:** Significantly improved the internal engine's synchronization logic to prevent potential conflicts when background tasks (extraction, rebuild) run concurrently while maintaining UI responsiveness.
>     -   **Icon Renewal:** The program's icon has been newly created using Google AI Studio's Gemini 2.5 Flash Image model.
> </details>
>
> <details>
> <summary>v3.2.0 (2025-12-13) - GUI Only</summary>
> This update focuses on significantly enhancing the <b>convenience of the rebuild system</b> and the <b>stability of the analysis logic</b>. <b>(No changes to CLI versions)</b>
>
> -   #### **✨ New Features & Major Improvements**
>     -   **Intelligent Auto-Match Feature Added:**
>         -   The `Auto-Match` function in the Rebuild Manager has been completely redesigned to perform a **two-stage intelligent search**, going beyond simple name comparison.
>         -   **Stage 1 (Exact Match):** Prioritizes matching cases where the internal sound name and the filename are an exact match (e.g., `sound_01` -> `sound_01.wav`).
>         -   **Stage 2 (Smart Match):** If no match is found in stage 1, it performs a new search using the base name (excluding numeric suffixes) to suggest alternative files (e.g., attempts to match `sound.wav` for `sound_01`, `sound_02`).
>         -   **User Confirmation Step:** After the search is complete, it presents a summary of the matched results, allowing the user to make a final selection on the scope of application, preventing unintentional file replacements.
>     -   **User-centric Single-File Extraction Method Introduced:**
>         -   The process has been changed from selecting a folder and having files automatically generated to using a **'Save As' dialog (SaveFileDialog)**.
>         -   This allows the user to **directly specify the name and save location** for the extracted file, making the workflow much more intuitive and flexible.
>
> -   #### **🚀 Performance & User Experience (UX) Improvements**
>     -   **Enhanced FSB Analysis Logic:**
>         -   **Automatically filters out 'ghost' FSB chunks** (often padding data in the FADPCM format) that have a technically valid header but no actual audio data during the analysis phase.
>         -   This prevents empty or unnecessary items from appearing in the UI, reducing user confusion and improving analysis accuracy.
>     -   **Rebuild Manager Progress Feedback:** When using the `Auto-Match` feature, the progress of the file search and application process is now displayed in real-time on the form's title bar (`Scanning... (X%)`), improving responsiveness during large-scale tasks.
>     -   **Help Content Overhaul:** The help documentation (F1) has been completely rewritten to include descriptions and examples for the latest features, such as the detailed logic of `Auto-Match`, the `Force Loop` option, and the changes to the single-file extraction method.
> </details>
>
> <details>
> <summary>v3.1.0 (2025-12-12) - GUI Only</summary>
>
> This update focuses on overhauling the existing rebuild system to support **batch processing** and improving the user experience (UX) during long tasks. **(No changes to CLI versions)**
>
> -   #### **✨ New Features & Major Improvements**
>     -   **Comprehensive Rebuild Manager Introduced:**
>         -   Added a new manager window that replaces the previous single-file replacement popup.
>         -   **Batch Rebuild Support:** You can now replace multiple sounds with different files at once using a data grid view.
>         -   **Auto-Matching Feature:** Added a function that greatly speeds up work by allowing you to specify a folder, after which the program automatically finds and matches files that correspond to the internal sound names.
>         -   **Real-time Validation:** Compares the duration of the replacement audio file with the original in real-time and immediately displays the status if it is too long ([LONG]), too short ([SHORT]), or has an error ([ERR]).
>         -   **Dynamic Warning System:** Dynamically displays potential issues (event timeline errors, broken loops, etc.) and their solutions in a warning panel based on file length, helping users prevent mistakes.
>
> -   #### **🚀 Performance & User Experience (UX) Improvements**
>     -   **Granular Progress Display:** Beyond a simple percentage, the progress display has been improved to show **detailed processing steps for each file in real-time** (e.g., `Parsing FSB chunk 3/5`), significantly enhancing responsiveness during large-scale operations.
>     -   **Automatic Temp File Cleanup:** The program now automatically cleans up temporary files left from abnormally terminated sessions upon startup, improving system stability.
>     -   **Flexible Architecture Support (AnyCPU):** The build has been changed from x86 to **AnyCPU** to support both 32-bit and 64-bit environments. The program's actual operating mode is automatically determined by the architecture (x86/x64) of the accompanying FMOD libraries (e.g., `fmod.dll`).
>
> -   #### **🛠️ Internal Structure & Stability Enhancements**
>     -   **Simplified Timer Logic:** Consolidated the timers for UI updates and FMOD engine processing into one, reducing complex inter-thread calls and improving code stability.
>     -   **Code Refactoring:** Refactored the internal code of several classes, including `AudioAnalyzerForm` and `IndexToolForm`, to improve readability and maintainability.
>     -   **Improved Log System Flexibility:** Enhanced the internal structure of the `LogWriter` class to make it easier to record logs in various formats.
> </details>
>
> <details>
> <summary>v3.0.0 (2025-12-09) - GUI Only</summary>
>
> The v3.0.0 update focuses on adding key new features and significantly improving the internal code structure. **(No changes to CLI versions)**
>
> -   #### **✨ New Features**
>     -   **Audio Rebuild & Repacking System:**
>         -   Added functionality to replace specific audio in `.bank` or `.fsb` files with user-provided audio files (WAV, MP3, etc.).
>         -   Uses the official FMOD tool `fsbankcl.exe` to generate FSB files compatible with the original.
>         -   **Binary Search Algorithm:** Automatically finds the optimal compression quality (Vorbis) that fits within the original data size limit, preventing file corruption.
>         -   (Note) Applies **Zero-Padding** automatically if the new file is smaller, perfectly maintaining the original file structure.
>     -   **Real-time Audio Analyzer:**
>         -   Added a tool to analyze playing sounds in detail. (Tools menu)
>         -   **Visualizations:** Displays Waveform, Spectrum, Spectrogram, Vectorscope, and Oscilloscope in real-time.
>         -   **Channel Metering:** Provides detailed statistics per channel, including RMS/Peak levels, Clipping counter, and DC Offset.
>         -   **Loudness Analysis:** Measures Integrated/Short-term/Momentary LUFS and True Peak (dBTP) based on major broadcast standards (e.g., EBU R 128).
>
> -   #### **🚀 Convenience Improvements**
>     -   **Extraction Path Options:** Added options to choose extraction location: 'Same as original file', 'Custom fixed path', or 'Ask every time'.
>     -   **Audio Length Validation:** Added a warning feature during rebuild if the replacement audio is longer than the original, which could cause playback errors (cutting off, loop breaking) in-game. Provides an option to **force save as a standalone file (.fsb)** if size is exceeded.
>     -   **Context Menu Improvements:** Reorganized the right-click menu to show only relevant options (Extract, Rebuild, Copy GUID, etc.) based on the selected item type.
>
> -   #### **🛠️ Internal Structure Improvements**
>     -   **Async/Await Implementation:** Converted time-consuming I/O operations like file loading, extraction, and rebuilding to asynchronous methods, preventing UI freezes during large tasks.
>     -   **Code Modularity:** Separated related UI logic into distinct forms (`IndexToolForm`, etc.) and applied polymorphism to the `NodeData` class to improve code structure for future feature additions and maintenance.
>     -   **Timer Logic Update:** Switched to a high-precision background timer (`System.Threading.Timer`) to optimize FMOD engine updates and UI refreshing, reducing system load.
>
> -   #### **⚡ Performance & Stability**
>     -   **Low-level Binary Parsing Introduction:** Modified to read FSB headers directly instead of relying solely on the FMOD API, ensuring more accurate audio data offsets and lengths for certain compression formats.
>     -   **Error Handling & Logging Improvements:** Improved exception handling to automatically generate detailed error logs with stack traces. The logging for extraction and rebuild processes is now more systematic. (Upon error, a **detailed error log file is automatically created, regardless of the Verbose option**.)
> </details>
>
> <details>
> <summary>v2.1.0 (2025-11-26) - GUI Only</summary>
>
> Reflecting user requests and feedback, features have been added to **maximize the efficiency of managing large numbers of audio files**. **(No changes to CLI versions)**
>
> -   #### **🔧 Index Tools**
>     -   **Sub-Sound Index Support:** You can now see the internal index number of each audio file in the file list.
>     -   **Range Selection:** Without needing to check manually one by one, you can select (Check) hundreds of files at once using range input like `100-200` or comma separation like `10, 20`.
>     -   **Jump to Index:** Entering a specific number (Sub-Sound Index) will scroll to and focus on that audio file immediately.
>     -   **Smart Input Detection:** If the input contains symbols like `,` or `-`, it automatically switches to **Select Range** mode; if only numbers are entered, it switches to **Jump to Index** mode, reducing unnecessary clicks.
>
> -   #### **🔎 Search Enhancements**
>     -   **Open File Location:** Right-clicking an item in the search result list and selecting `Open File Location` switches to the Tree View, expands the path to the actual file, and highlights it.
>     -   **Consistent Menu UI:** The context menu in search results has been reorganized to match the main Tree View (Extract, Copy, etc.) for a unified User Experience (UX).
>
> -   #### **🛠 Other Improvements**
>     -   **Improved Safety:** Enhanced exception handling to display guidance messages when attempting invalid operations on empty containers or parent nodes without audio files.
>     -   **Help Updated:** Descriptions for new features (Index Tools, Context Menu) have been added to the Help (F1).
> </details>
>
> <details>
> <summary>v2.0.0 (2025-11-25) - GUI Only</summary>
> The GUI version has been revamped from a simple 'extractor' to a comprehensive <b>'FMOD Audio Analysis Tool'</b>. <b>(No changes to CLI versions)</b><BR><BR>
>
> -   #### **🖥️ Interface and Experience**
>     -   **Structure Explorer Introduced**: Replaced the flat list view with a tree view interface that perfectly visualizes the internal hierarchy of FMOD Banks.
>     -   **Integrated Main Window**: Integrated detailed information (formerly separate Details Form) into the right panel of the main window for simultaneous navigation and information viewing.
>     -   **Icon System**: Applied specific icons for files, folders, events, parameters, and audio nodes to improve visibility.
>     -   **Enhanced Status Bar**: Displays the currently processing filename, overall progress, elapsed time, and volume status in real-time.
>
> -   #### **🔊 Audio Playback and Control**
>     -   **In-App Player**: Preview sounds directly via the FMOD engine without extraction.
>     -   **Playback Control**: Supports Play/Pause/Stop buttons and seeking via a Seek Bar.
>     -   **Loop Support**: Test loop behavior using the `Force Loop` option if loop points exist in the source file.
>     -   **Auto-Play**: Automatically plays audio upon clicking an item when `Auto-Play on Select` is enabled.
>
> -   #### **💾 Data Processing and Extraction**
>     -   **Strings Bank Support**: Added mapping logic to restore obfuscated GUIDs to actual event names by loading `.strings.bank` files. (Supports manual load menu).
>     -   **CSV Export**: Added functionality to save detailed info (file list, path, format, length, GUID, etc.) as Excel-compatible CSV files.
>     -   **Enhanced Selective Extraction**: Extract only files selected via checkboxes or extract only search results.
>
> -   #### **⚡ Performance and Optimization**
>     -   **Parallel Loading System**: Applied `Parallel.ForEach` multi-threading for folder loading to drastically reduce analysis time for thousands of files.
>     -   **Search Optimization**: Improved response speed for search input.
>     -   **Memory Leak Prevention**: Strengthened the cleanup process to forcibly release FMOD system resources and clear temporary resources upon program exit (`OnFormClosing`).
>     -   **FMOD Studio API Integration**: Upgraded the engine to use Studio API alongside the Core API to analyze event structures in Bank files.
>
> -   #### **⌨️ Convenience Features**
>     -   **Shortcuts Added**: `Ctrl+O`(Open File), `Ctrl+Shift+O`(Open Folder), `Ctrl+E`(Extract Checked), `Ctrl+Shift+E`(Extract All), `Ctrl+Shift+C`(Export CSV), `Ctrl+F`(Search), `F1`(Help).
>     -   **Context Menu**: Right-click tree nodes to access Play, Stop, Extract, and Copy Name/Path/GUID options.
>
> </details>
>
> <details>
> <summary>v1.1.0 (2025-11-18)</summary>
> This update focused on preventing data loss during file extraction and significantly improving the organization of extracted files.
>
> -   #### **✨ New Features**
>     -   **FMOD Tag-based Auto Folder Generation**: Reads "language" tags included in FMOD sound files to automatically create sub-folders matching language codes (e.g., 'EN', 'JP') and saves files there. This allows for more systematic management of multi-language audio.
> -   #### **🛠️ Improvements and Fixes**
>     -   **File Overwrite Prevention**: Previously, if multiple sub-sounds had the same name within a single FSB/BANK file, files would be overwritten, causing data loss. Now, numeric suffixes like `_1`, `_2` are automatically appended to ensure all sounds are safely extracted with unique filenames.
>     -   **Extraction Logic Refactoring**: Refactored filename generation and path handling logic to increase stability and robustly support new features (tag-based folder creation, overwrite prevention).
> </details>
>
> <details>
> <summary>v1.0.0 (2025-02-19)</summary>
>
> -   #### **Misc**
>     -   Initial release of `FSB/BANK Extractor`.
>
> </details>

</details>

<BR>

## 💾 Download

> **⚠️ Notice**: Due to licensing rules, GitHub release archives do not include FMOD API source code or binaries. After downloading the executable, copy the required FMOD files by following [FMOD File Preparation](#fmod-file-preparation) below.

| Program | URL | Required | Notes |
| :--- | :--- | :---: | :--- |
| **FSB/BANK Extractor & Rebuilder** | [GitHub&nbsp;Releases](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/releases) | **Required** | Latest GUI release (Final CLI release: [v1.1.0](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/releases/tag/v1.1.0)) |
| .NET Framework 4.8 | [Download](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48) | Required | Needed to run C# CLI and GUI (preinstalled on most Windows 10/11 systems) |
| FMOD Engine API | [Download](https://www.fmod.com/download#fmodengine) | **Required** | FMOD account required · Select under FMOD Engine (see version notes below) |
| Visual Studio 2022 (v143) | [Download](https://visualstudio.microsoft.com/) | Optional | Only needed to build from source (for developers) |

- **CLI Support Scope**: Development of the C++ and C# CLI versions stopped at v1.1.0. From v2.0.0 onward, only the GUI version is distributed and maintained.

### FMOD File Preparation

- **FMOD Engine Installation Guide**
  - Log in at the official FMOD download page ([fmod.com/download](https://www.fmod.com/download#fmodengine)) and download the **FMOD Engine** installer matching your version:
    - **GUI v3.0.0+ (Latest)**: v2.03.11
    - **GUI \~v2.1.0 / CLI (v1.1.0)**: v2.03.06
  - Default installation paths:
    - 32-bit Windows: `C:\Program Files\FMOD SoundSystem\FMOD Studio API Windows`
    - 64-bit Windows: `C:\Program Files (x86)\FMOD SoundSystem\FMOD Studio API Windows`
- **Placement Notes**
  - Always match the architecture (x86/x64) between the executable and FMOD DLLs.
  - CLI uses the FMOD SDK `api` folder; CS_GUI uses both `api` and `bin` folders.
- **Runtime Folder Structure (General Users / Release)**

  - <details>
    <summary><b>CPP (C++ CLI) - Click to Expand</b></summary>

    - Links against the FMOD Core API under Win32 (x86); copy `api\core\lib\x86\fmod.dll` next to the executable. (If you built x64 yourself, use `api\core\lib\x64\fmod.dll`.)
    - `fmodL.dll` is not needed for normal runs; add the matching architecture copy only when troubleshooting errors.
    - `fmodstudio.dll` is not used by C++ CLI.

    ```text
    (User Defined Folder)/
    ├─ FSB_BANK_Extractor_CPP.exe
    ├─ fmod.dll    <-- (Copy FMOD `api\core\lib\x86\fmod.dll`)
    └─ fmodL.dll   <-- (Copy FMOD `api\core\lib\x86\fmodL.dll`; add only when errors occur)
    ```

    </details>

  - <details>
    <summary><b>CS (C# CLI) - Click to Expand</b></summary>

    - Under Release (AnyCPU), copy `api\core\lib\x64\fmod.dll` when running as a 64-bit process, or `api\core\lib\x86\fmod.dll` for 32-bit processes / Debug (x86).
    - Add `fmodL.dll` only when troubleshooting errors.
    - `fmodstudio.dll` is not used by C# CLI. (Example below assumes 64-bit execution.)

    ```text
    (User Defined Folder)/
    ├─ FSB_BANK_Extractor_CS.exe
    ├─ FSB_BANK_Extractor_CS.exe.config
    ├─ fmod.dll    <-- (Copy FMOD `api\core\lib\x64\fmod.dll`; x86 for 32-bit process)
    └─ fmodL.dll   <-- (Copy FMOD `api\core\lib\x64\fmodL.dll`; add only when errors occur)
    ```

    </details>

  - <details>
    <summary><b>CS_GUI (C# GUI) - Click to Expand</b></summary>

    - The x64 executable (`_x64.exe`) uses DLLs in `runtime\fmod\native\x64`; the x86 executable (`_x86.exe`) uses DLLs in `runtime\fmod\native\x86`.
    - Copy the x64 FSBank tools (`fsbankcl.exe`, `Qt6*.dll`, `libfsbvorbis64.dll`, `opus.dll`) into `runtime\fmod\fsbank`.
    - `runtime\celt`, `runtime\mp2`, `runtime\mp3`, and `runtime\vorbis` binaries are included in the release ZIP and local working tree, and excluded from the public GitHub source tree.
    - The x64 build falls back to `runtime\fmod\fsbank\opus.dll` even if `runtime\opus\x64\opus.dll` is not copied separately.

    ```text
    (User Defined Folder)/
    │
    ├─ FSB_BANK_Extractor_Rebuilder_CS_GUI_x64.exe
    ├─ FSB_BANK_Extractor_Rebuilder_CS_GUI_x64.exe.config
    ├─ FSB_BANK_Extractor_Rebuilder_CS_GUI_x86.exe
    ├─ FSB_BANK_Extractor_Rebuilder_CS_GUI_x86.exe.config
    ├─ README.txt
    ├─ Newtonsoft.Json.dll
    │
    ├─ LICENSES/    <-- (19 license files; see '⚖️ License' for details)
    │
    └─ runtime/
        ├─ celt/
        │   ├─ x86/
        │   │   ├─ libcelt-0061.dll
        │   │   └─ libcelt-0110.dll
        │   └─ x64/
        │       ├─ libcelt-0061.dll
        │       └─ libcelt-0110.dll
        ├─ fmod/
        │   ├─ native/
        │   │   ├─ x86/
        │   │   │   ├─ fmod.dll    <-- (Copy FMOD `api\core\lib\x86\fmod.dll`)
        │   │   │   └─ fmodstudio.dll    <-- (Copy FMOD `api\studio\lib\x86\fmodstudio.dll`)
        │   │   └─ x64/
        │   │       ├─ fmod.dll    <-- (Copy FMOD `api\core\lib\x64\fmod.dll`)
        │   │       └─ fmodstudio.dll    <-- (Copy FMOD `api\studio\lib\x64\fmodstudio.dll`)
        │   └─ fsbank/
        │       ├─ fsbankcl.exe    <-- (Copy FMOD `bin\fsbankcl.exe`)
        │       ├─ libfsbvorbis64.dll    <-- (Copy FMOD `bin\libfsbvorbis64.dll`)
        │       ├─ opus.dll    <-- (Copy FMOD `bin\opus.dll`)
        │       ├─ Qt6Core.dll    <-- (Copy FMOD `bin\Qt6Core.dll`)
        │       ├─ Qt6Gui.dll    <-- (Copy FMOD `bin\Qt6Gui.dll`)
        │       ├─ Qt6Network.dll    <-- (Copy FMOD `bin\Qt6Network.dll`)
        │       └─ Qt6Widgets.dll    <-- (Copy FMOD `bin\Qt6Widgets.dll`)
        ├─ mp2/
        │   ├─ x86/
        │   │   └─ twolame.dll
        │   ├─ x64/
        │   │   └─ twolame.dll
        │   └─ SOURCE/
        │       ├─ twolame/
        │       │   └─ win32/
        │       │       ├─ libtwolame_dll.sln
        │       │       ├─ libtwolame_dll.vcproj
        │       │       └─ libtwolame_dll.vcxproj
        │       └─ twolame-0.4.0-source.zip
        ├─ mp3/
        │   ├─ x86/
        │   │   └─ libmp3lame.dll
        │   ├─ x64/
        │   │   └─ libmp3lame.dll
        │   └─ SOURCE/
        │       ├─ lame/
        │       │   └─ SMP/
        │       │       ├─ libmp3lame.sln
        │       │       └─ libmp3lame.vcxproj
        │       └─ lame-3.100-source.zip
        ├─ opus/
        │   ├─ x86/
        │   │   └─ opus.dll    <-- (Copy FMOD `api\fsbank\lib\x86\opus.dll`)
        │   └─ x64/
        │       └─ opus.dll    <-- (Copy FMOD `api\fsbank\lib\x64\opus.dll`)
        └─ vorbis/
            ├─ x86/
            │   ├─ libogg.dll
            │   └─ libvorbis.dll
            └─ x64/
                ├─ libogg.dll
                ├─ libogg64.dll
                └─ libvorbis.dll
    ```

    </details>

<BR>

## 🛠️ Development Environment

> **⚠️ Notice**: The details below are only needed when building from source code. Visual Studio is not required if you are only running the release executables.

| Target | FMOD Engine | Framework · SDK · Packages | Build Config · Workload | Notes |
| :--- | :--- | :--- | :--- | :--- |
| **Common** | — | Verified on Windows 10 Pro 22H2 (x64)<br>Windows SDK 10.0 | Visual Studio 2022 (v143) | — |
| **C++&nbsp;CLI** | v2.03.06&nbsp;(Core&nbsp;API) | ISO C++17 (`/std:c++17`) | Win32 (x86) default<br>Desktop development with C++ | Discontinued (v1.1.0) |
| **C#&nbsp;CLI** | v2.03.06&nbsp;(Core&nbsp;API) | .NET Framework 4.8 | Release AnyCPU / Debug x86<br>.NET desktop development | Discontinued (v1.1.0) |
| **C#&nbsp;GUI** | v2.03.11&nbsp;(Core&nbsp;+&nbsp;Studio) | .NET Framework 4.8<br>Newtonsoft.Json 13.0.4 (`packages.config`) | Split x64 / x86 builds<br>.NET desktop development | GUI v2.1.0 and earlier:<br>FMOD v2.03.06 (Core API) |

- **OS Requirements**
  - The GUI `app.manifest` targets Windows 10; High DPI, Windows long paths, and `fsbankcl.exe` (Qt 6.5.3) require Windows 10 or later.
  - .NET Framework 4.8 supports Windows 7 SP1+, but the features above are limited on older OS versions.

- **Building the C# GUI Solution**
  - Open `FSB_BANK_Extractor.sln` and select **Release | x64** or **Release | x86**.
  - Output files go to `FSB_BANK_Extractor_Rebuilder_CS_GUI\bin\Release\`.
  - The solution's `Any CPU` configuration maps C++ CLI and C# GUI to x64; `AnyCPU` in the GUI `.csproj` is kept for cleanup only (v3.1.0 used AnyCPU, while v3.4.0 distributes separate x64/x86 builds).

- **C++ CLI x64 Build Notes**
  - The default `.vcxproj` only defines Win32 (x86). To build `Debug|x64` or `Release|x64`, manually add:
  - Language standard: ISO C++17 (`/std:c++17`) · Additional dependency: `fmod_vc.lib`
  - Paths: Include `api\core\inc` · Library `api\core\lib\x64`

### Development Folder Structure (Project / Source Build)

- <details>
  <summary><b>CPP (C++ CLI) - Click to Expand</b></summary>

  - FMOD SDK headers and libraries are not copied into the project folder; `.vcxproj` points to `api\core\inc` and `api\core\lib\x86`.
  - If the FMOD SDK is not found automatically, set the paths in Project Properties.

  ```text
  FSB_BANK_Extractor_CPP/
  ├─ FSB_BANK_Extractor_CPP.cpp
  ├─ FSB_BANK_Extractor_CPP.vcxproj
  ├─ FSB_BANK_Extractor_CPP.vcxproj.filters
  ├─ Info.rc
  ├─ resource.h
  └─ unboxing_Edit.ico
  ```

  </details>

- <details>
  <summary><b>CS (C# CLI) - Click to Expand</b></summary>

  - Copy `api\core\inc\fmod.cs`, `fmod_dsp.cs`, and `fmod_errors.cs` from the FMOD SDK into `FSB_BANK_Extractor_CS`.
  - Copy the native DLL (`fmod.dll`) into the build output folder.

  ```text
  FSB_BANK_Extractor_CS/
  ├─ FSB_BANK_Extractor_CS.cs
  ├─ FSB_BANK_Extractor_CS.csproj
  ├─ fmod.cs                           <-- (Copy FMOD `api\core\inc\fmod.cs`)
  ├─ fmod_dsp.cs                       <-- (Copy FMOD `api\core\inc\fmod_dsp.cs`)
  ├─ fmod_errors.cs                    <-- (Copy FMOD `api\core\inc\fmod_errors.cs`)
  ├─ App.config
  ├─ Properties/
  │  └─ AssemblyInfo.cs
  └─ unboxing_Edit.ico
  ```

  </details>

- <details>
  <summary><b>CS_GUI (C# GUI) - Click to Expand</b></summary>

  - Copy `api\core\inc\fmod.cs`, `fmod_dsp.cs`, `fmod_errors.cs`, and `api\studio\inc\fmod_studio.cs` from the FMOD SDK into `src\fmod_cs\`.
  - Put FMOD native DLLs and FSBank tools under `runtime\fmod\` in architecture-specific folders.
  - `runtime\celt`, `runtime\mp2`, `runtime\mp3`, and `runtime\vorbis` binaries are included in the local working tree and release ZIP, and excluded from the public GitHub source tree.

  ```text
  FSB_BANK_Extractor_Rebuilder_CS_GUI/
  │
  ├─ App.config
  ├─ packages.config
  ├─ Program.cs
  ├─ FSB_BANK_Extractor_Rebuilder_CS_GUI.csproj
  ├─ README.txt
  │
  ├─ src/
  │   └─ fmod_cs/
  │       ├─ fmod.cs    <-- (Copy FMOD `api\core\inc\fmod.cs`)
  │       ├─ fmod_dsp.cs    <-- (Copy FMOD `api\core\inc\fmod_dsp.cs`)
  │       ├─ fmod_errors.cs    <-- (Copy FMOD `api\core\inc\fmod_errors.cs`)
  │       └─ fmod_studio.cs    <-- (Copy FMOD `api\studio\inc\fmod_studio.cs`)
  │
  ├─ 02fb9213-26ba-4ab3-83ed-a31c0ca34a49 (Edit).ico
  │
  ├─ LICENSES/    <-- (Same 19 license files as the execution environment)
  │
  └─ runtime/     <-- (Same layout as execution environment; add the FMOD files below)
      ├─ fmod/
      │   ├─ native/
      │   │   ├─ x86/
      │   │   │   ├─ fmod.dll    <-- (Copy FMOD `api\core\lib\x86\fmod.dll`)
      │   │   │   └─ fmodstudio.dll    <-- (Copy FMOD `api\studio\lib\x86\fmodstudio.dll`)
      │   │   └─ x64/
      │   │       ├─ fmod.dll    <-- (Copy FMOD `api\core\lib\x64\fmod.dll`)
      │   │       └─ fmodstudio.dll    <-- (Copy FMOD `api\studio\lib\x64\fmodstudio.dll`)
      │   └─ fsbank/
      │       ├─ fsbankcl.exe    <-- (Copy FMOD `bin\fsbankcl.exe`)
      │       ├─ libfsbvorbis64.dll    <-- (Copy FMOD `bin\libfsbvorbis64.dll`)
      │       ├─ opus.dll    <-- (Copy FMOD `bin\opus.dll`)
      │       ├─ Qt6Core.dll    <-- (Copy FMOD `bin\Qt6Core.dll`)
      │       ├─ Qt6Gui.dll    <-- (Copy FMOD `bin\Qt6Gui.dll`)
      │       ├─ Qt6Network.dll    <-- (Copy FMOD `bin\Qt6Network.dll`)
      │       └─ Qt6Widgets.dll    <-- (Copy FMOD `bin\Qt6Widgets.dll`)
      └─ opus/
          ├─ x86/
          │   └─ opus.dll    <-- (Copy FMOD `api\fsbank\lib\x86\opus.dll`)
          └─ x64/
              └─ opus.dll    <-- (Copy FMOD `api\fsbank\lib\x64\opus.dll`)
  ```

  </details>

<BR>

## ⏩ Usage

### FSB_BANK_Extractor CLI (C++ & C# CLI · v1.1.0 · New Development Paused)

![CLI Screenshot](readme-images/캡처_2025_02_19_13_50_51_945.png)

> **Before Running**: Place FMOD DLLs matching the executable architecture as shown in [FMOD File Preparation](#fmod-file-preparation).

<details>
<summary><b>CLI Usage - Click to Expand</b></summary>

1. **Open Command Prompt (`cmd.exe`) or PowerShell** and change to the program directory.
   - `cd <program_folder_path>` (e.g., `cd D:\tools\FSB_BANK_Extractor`)
2. **Run the program with**:
   - Basic usage: `program.exe <audio_file_path>`
   - With options: `program.exe <audio_file_path> [Options]`
   - `program.exe` means `FSB_BANK_Extractor_CPP.exe` or `FSB_BANK_Extractor_CS.exe`.
   - **Input file path (`<audio_file_path>`): Required** — path to the FSB or Bank file (e.g., `C:\sounds\music.fsb`, `audio.bank`)
   - **Options (`[Options]`): Optional** (space-separated after `<audio_file_path>`)
     - `-res`: Saves WAV files in the same folder as the FSB/Bank file. (Default when omitted)
     - `-exe`: Saves WAV files in the same folder as the program executable. (e.g., `program.exe sounds.fsb -exe`)
     - `-o <output_directory>`: Saves WAV files to a specific folder. (e.g., `program.exe voices.bank -o "C:\output\audio"`, `program.exe effects.fsb -o "output_wav"`)
     - `-v`: Enables verbose logging. (e.g., `program.exe music.bank -v`)
   - **Tips**
     - **Pick only one output directory option**: `-res`, `-exe`, and `-o <output_directory>` cannot be combined.
     - **Combine with verbose logging**: `-v` can be used with any output directory option.
     - **Help (`-h` / `-help`)**: Run standalone without other options (`program.exe -h` or `program.exe -help`).

</details>

<BR>

### FSB_BANK_Extractor_Rebuilder_CS_GUI (C# GUI Version)

<img width="786" height="593" alt="GUI Main Window" src="readme-images/캡처_2026_12_16_03_33_16_577.png" />

> **Before Running**: Place FMOD DLLs matching the executable architecture as shown in [FMOD File Preparation](#fmod-file-preparation).

#### 1. Launch and File Loading
- Run `FSB_BANK_Extractor_Rebuilder_CS_GUI_x64.exe` or `..._x86.exe` matching your system.
- Open multiple files with **File > Open File...** (`Ctrl + O`) or open a folder with **File > Open Folder...** (`Ctrl + Shift + O`). You can also **drag and drop** `.fsb`, `.bank` files, or folders onto the window.
  - Open Folder and all folder dialogs use the Windows Explorer-style folder picker, scanning subfolders recursively while skipping junctions and symlinks.
- **Encrypted files dialog (`Encrypted files`)**

  - <img width="782" height="532" alt="Encrypted files Window" src="readme-images/캡처_2026_12_16_03_58_41_785_Edit.png" />

  - If encrypted files are found, the **Encrypted files** key dialog opens (with visible password fields).
  - **Per-row Search**: Searches for the key of that single file only.
  - **Per-row Check**: Tests a manually entered key.
  - **Bottom Search All Automatically**: Searches all unresolved files (skipping manually entered rows) and applies found keys to other rows.
  - **After checking keys, OK** (`Ctrl + Enter`): You get up to 3 retries on wrong keys, and confirmed keys are reused within the same session.
- During loading, the status bar shows `[SCANNING] -> [PRE-PROCESSING] -> [ANALYZING] -> [FINALIZING]`. (The progress bar shows 0-50% for analysis and 50-100% for loading the tree.) Press **Cancel** or `ESC` to stop.
- > **Note**: Opening a folder or multiple files automatically loads matching `*.strings.bank` files first to restore event and bus names. If names still show as GUIDs, load the strings bank manually via **File > Load Strings Bank (Manual)...**.

#### 2. Navigation and Preview
- **Structure Explorer**: Inspect the Bank hierarchy (Events, Buses, Audio, Parameters) in the left Tree View. Checking a parent node checks/unchecks all child audio items; right-click for **Select All**, **Play / Pause**, and **Stop**.
  - Use **View > Expand All** / **Collapse All** to expand or collapse the tree.
- **Search Filter**: Type in the top **Search** box (`Ctrl + F`) to filter up to 5,000 matching items case-insensitively (500ms debounce).
  - Clicking the checkbox column header checks/unchecks all search results.
  - Checking regular audio rows does not rebuild the search list, keeping scroll position and selection intact. (Container rows may refresh the list due to child check propagation.)
  - Right-click results for **Open File Location** (jumps to and expands the item in the tree), **Extract This Item...**, **Rebuild This Item...**, **Select All**, and clipboard copy options.
- **Index Tools**: Right-click an audio or parent container node and select **Index Tools (Select/Jump)...**.
  - **Jump to Index**: Scrolls to and focuses the given sub-sound index.
  - **Select Range**: Checks up to 100,000 items at once using ranges like `100-200, 305`. (Switches to Select Range when `,` or `-` is typed, or Jump to Index for a single number.)
- **Details Panel**: Shows format, channels, sample rate, duration, bit depth, loop range, 3D Sound settings, metadata tags, Sync Points, data offset/size, Bank/Event/Bus paths, and GUIDs in the right panel.
- **Audio Playback**: Use **Play (▶)** / **Pause (||)**, **Stop (■)**, the seek bar, time display (`00:00.000 / 00:00.000`), and volume slider (0-100%, default 70%) in the bottom panel.
  - **Loop Playback**: Repeats the loop range (or the whole sound if no loop exists). When unchecked, even looped sounds play once and stop.
  - **Auto-Play on Select** (on by default): Plays right away on first selection; rapid consecutive selections use a 120ms debounce before stopping the previous session and a 50ms delay before playing the next sound. Double-clicking an item also plays it right away.
- **Clipboard Copy**: Supports **Copy Name** (all nodes), **Copy Path** (source file path for tree/search audio nodes, hierarchy path for other nodes), and **Copy GUID** (Event / Bank nodes).

#### 3. File Extraction
- **Batch Extraction**: Pick the output mode in the bottom-right **Extract To** dropdown (`Same as source file` default / `Custom path` / `Ask every time`). Choosing **File > Extract Checked...** (`Ctrl + E`) or **File > Extract All...** (`Ctrl + Shift + E`) saves WAVs into `BankName\FSBName` or `FSBName` subfolders. (Selected mode and custom path are saved in `settings.json`.)
- **Naming & Collision Rules**: Unnamed sounds save as `Sub_{Index}.wav`; Windows reserved names (`CON`, `NUL`, `PRN`, `AUX`, etc.) are wrapped as `_CON_`; long names are shortened within 120 UTF-16 code units with an `_hXXXXXXXX` hash tag while keeping the file extension.
  - When a file already exists on disk, the **Duplicate File Names** option in **File > Settings...** applies (`Rename automatically` default `_1`, `_2` / `Overwrite the existing file` / `Skip the item`). (Collisions within the same extraction session always get numeric suffixes regardless of policy, and skipped items are counted separately as `Skipped: N`.)
- **Progress & Cancellation**: Shows `[EXTRACTING] [1/5] audio.wav | 0.50 MB / 1.00 MB` in the status bar; press **Cancel** or `ESC` to stop.
- **Single-Item Extraction**: Right-click an audio item and select **Extract This Item...** to pick the exact output filename and folder in the **Save Audio File** dialog.

#### 4. Audio Rebuild (Replacement)

- <img width="706" height="513" alt="Rebuild Manager Screen" src="readme-images/캡처_2026_12_16_03_56_05_823.png" />

- <details>
  <summary><b>Audio Rebuild (Replacement) Details - Click to Expand</b></summary>

  - **Opening Rebuild Manager**
    - Right-click an audio item or **one FSB container** and choose **Rebuild Manager...**. If a `.bank` contains multiple FSBs, select one of the child FSB nodes; Rebuild Manager handles one FSB at a time.
    - **Backup & Verification Notice**: Always back up original `.bank`/`.fsb` files first. Some game engines check file sizes or hashes and may reject modified assets.
  - **File Replacement & Management**
    - **Manual Replacement**: Use the `...` button in the Edit column to choose a replacement (`.wav`, `.ogg`, `.mp3`, `.flac`, `.aif`, `.aiff`, `.m4a`). Use `X` in the Reset column to clear one entry or **Batch Tools > Clear All Replacements** to clear all.
    - **Auto-Match from Folder**: Matches files inside a chosen folder (excluding subfolders). Finds Exact Matches (identical internal name) first, then Smart Matches (base name without trailing `_01`, `_02`, etc.), and shows a confirmation dialog to choose what to apply.
  - **Real-Time Validation & Status Indicators**
    - Shows `[ORG]` for unchanged entries and `[NEW]` for replaced entries.
    - Differences over the tolerance (5ms or 0.5%, capped at 50ms) are marked `[LONG]` or `[SHORT]`; unusable files are marked `[ERR]` alongside the top warning banner. (`[LONG]` asks for confirmation at build start, `[SHORT]` is advisory, `[ERR]` blocks building.)
    - Changing the duration of a looped original triggers an extra loop warning. Closing the window with pending replacements asks before discarding changes.
  - **Compression Formats & Encoding Options**
    - The Encoding Options header and Target list change based on the source FSB version and codec. Legacy containers and FSB5 preserved codecs (`CELT`, `IMA ADPCM`, `GC-ADPCM`) show fixed formats; general FSB5, Opus, and MPEG auto-select the matching source codec as default.

      | Source Codec | FSB1-4 (Legacy) | FSB5 |
      | :--- | :---: | :---: |
      | PCM8 | O (Keep) | △ (Convert) |
      | PCM16 | O (Keep) | O (Choice) |
      | PCM24 · PCM32 · Float | X | △ (Convert) |
      | IMA (FSB IMA / Xbox IMA) | O (Keep) | O (Keep) |
      | VAG | O (Keep) | X |
      | GC-ADPCM | O (Keep) | O (Keep) |
      | MPEG (MP2/MP3) | O (Keep) | O (Keep) · △ (Convert) |
      | Vorbis | O (Keep) | O (Choice) |
      | CELT (0.6.1/0.11.0) | O (Keep, FSB3-4) | O (Keep) |
      | FADPCM | — | O (Choice) |
      | Opus | — | O (Choice) |
      | XMA | X | X |
      | AT9 | — | X |

    - **Legend**: `O (Keep)` keeps source codec (no `fsbankcl.exe` needed) · `O (Choice)` chooses Vorbis/FADPCM/PCM/Opus via `Target` (needs `fsbankcl.exe`) · `△ (Convert)` converts to Vorbis/FADPCM/PCM(16-bit)/Opus · `X` cannot rebuild · `—` codec not in that FSB version
    - **FSB1-4 (Legacy)**: Target format is fixed, keeping the original codec and container layout (including `Xbox IMA`). Channels support keeping the original layout or mono↔stereo conversion only. Vorbis/CELT allow 1-2ch (CELT 32-96 kHz); multichannel MPEG requires 4+ even channels; GC-ADPCM needs coefficient tables; and 16/22.05/24 kHz MPEG-2 steps down to 24 or 16 kbps when needed to fit slots.
    - **General FSB5 & Opus**: Pick `Vorbis`, `FADPCM`, `PCM`, or `Opus` in Target and build with `fsbankcl.exe`. `Vorbis` tunes quality (0-100) to fit within the original window; `Opus` sources are decoded via `libopus` first (44.1kHz-labeled sources convert to 48kHz with loop points adjusted by time). `PCM8/24/32/Float` are conversion-only; converting non-MPEG sources to MPEG is blocked.
    - **FSB5 Direct Same-Codec Patching (`CELT` · `IMA ADPCM` · `GC-ADPCM` · `MPEG`)**: Re-encodes with built-in/bundled encoders and patches directly into original slots without `fsbankcl.exe` (FSB5 MPEG still needs `fsbankcl.exe` to enter Rebuild Manager).
      - **CELT**: Supports 1-2ch and 32-96 kHz only; prompts for 0.6.1/0.11.0 selection when detection is inconclusive (cancel stops the build).
      - **MPEG**: Defaults to `MPEG (same codec)` via LAME, or choose Vorbis/FADPCM/PCM/Opus to convert.
      - **IMA / GC-ADPCM**: Re-encodes while keeping sample tables and loops; overflowing entries keep original audio and warn.
    - **Unsupported Rebuild Details**
      - **Legacy PCM24/PCM32/Float**: Legacy parser only enumerates PCM8/PCM16, so these cannot be rebuilt.
      - **Legacy XMA**: Decode-only; opens in the list but fails on build with `No encoder: XMA is decode-only.` without touching the source file.
      - **FSB5 XMA · AT9 · VAG**: Blocked before opening Rebuild Manager due to missing encoder or FSB5 parser (`ATRAC9` is confirmed decode-only).
  - **Building & Saving**
    - Click **START BUILD** and choose a new output path. Progress shows `[1/4 PREPARING] -> [2/4 BUILDING] -> [3/4 PATCHING] -> [4/4 CLEANUP]`.
    - Writes and checks a temporary file before replacing the target to prevent partial outputs, and blocks overwriting the original file path (including original paths of encrypted files).
    - **Size Limits & Patching Rules**
      - **Legacy / FSB5 Direct Patching (CELT · IMA · GC-ADPCM · MPEG)**: Expansion is not possible. On overflow, Legacy, IMA, and GC-ADPCM skip the overflowing item to keep the original (or report `Failed` if replacements were requested and 0 items succeeded), while FSB5 CELT and FSB5 MPEG fail right away. Smaller payloads are padded with `0x00`.
      - **General FSB5 & Opus**: If output exceeds the original window, standalone `.fsb` or the last `.bank` chunk can be saved larger after a `.bank` corruption warning and user confirmation. Middle `.bank` chunks followed by other chunks fail right away without prompting.
      - **Multi-FSB `.bank` Containers (2 or more)**: Rebuilds only the single selected FSB container at a time, leaving other FSB containers in the same `.bank` untouched. If a batch includes sub-sound indices belonging to another container, those indices are skipped with a warning.
      - **Non-Interleaved (Planar) Length Constraint (Legacy IMA · VAG · GC-ADPCM)**: Channels split the total size evenly, so replacements with a different block count than the original are rejected.
      - **Loop `smpl` Cleanup**: Strips `smpl` loop chunks from replacement WAVs when the original sub-sound is not looped to prevent unintended looping.
      - **Duplicate Entries Excluded (Legacy)**: Shared sub-sounds (`FSOUND_DUPLICATE`) are skipped untouched with guidance to replace the shared source entry instead.
      - **Building Without Replacements**: Proceeds after confirmation—general FSB5/Opus re-encode to the chosen target format, while Legacy/FSB5 direct paths copy the original or inform the user.
      - **Encrypted File Notice**: Works on decrypted temporary copies without re-encrypting, so outputs are saved unencrypted (while still blocking overwrites to the original encrypted path).
    - **Preserving Output Structure**: Updates the RIFF header and all chunk sizes (`SND `, etc.) when `.bank` sizes change and reports `Failed` on error. Strips temporary Name Tables added by build tools if the original FSB5 had none.

  </details>

#### 5. Analysis Tools · Settings · Other Options

- **Real-Time Audio Analyzer**

  - <img width="706" height="513" alt="Audio Analyzer Screen" src="readme-images/캡처_2026_12_16_03_56_39_205.png" />

  - <details>
    <summary><b>Real-Time Audio Analyzer (Tools > Audio Analyzer...) - Click to Expand</b></summary>

    - Updates live during playback. (Top menu order is `File → View → Tools`; selected views, tools, and loudness standard settings are saved to `settings.json` on close.)
    - Shows the top timeline waveform and playhead. Stereo/2ch+ audio renders Lissajous phase correlation on the right Vectorscope (shows `Stereo Required` below 2ch; 1ch mono supports `Oscilloscope`).
    - Two center panels switch between Spectrum, Spectrogram, and Oscilloscope with an adjustable split slider.
    - Top sliders adjust Meter Response (0-99%, default 70%) and Peak Hold (0-3000ms, default 2000ms).
    - Bottom-right metrics show per-channel live RMS, Sample Peak Max, Clip Events (events at the 32767/32768 threshold near 0 dBFS, clip LED stays lit for at least 500ms), DC Offset (`n/a` when unmeasurable), **LUFS**, and **True Peak (dBTP)** (`n/a` when unmeasurable).
    - Calibrates Vectorscope delay and frequency axes (FFT, Spectrum, Spectrogram) to the active output sample rate.
    - Supports broadcast standards (EBU R 128, ATSC A/85, ARIB TR-B32, OP-59, ITU-R BS.1770) and full statistic reset via **Reset** (also resets automatically when main-window volume changes to avoid skewed readings).

    </details>

- **Settings (`File > Settings...`)**

  - <img width="602" height="308" alt="Settings Window" src="readme-images/캡처_2026_12_16_03_57_04_430.png" />

  - **Temporary Folder**: Sets the shared path for rebuild workspaces, decrypted copies, external decoder temp files, and `fsbankcl -cache_dir`.
  - **Duplicate File Names**: Chooses how extraction handles duplicate names: `Rename automatically` / `Overwrite` / `Skip`.
  - Settings are saved to `settings.json` next to the executable (or `%LOCALAPPDATA%\FSB_BANK_Extractor\`).
- **CSV Export (`Ctrl + Shift + C`)**: **File > Export List to CSV...** exports the loaded list and detailed attributes as UTF-8 (BOM) CSV with Excel formula-injection protection and original display paths for encrypted files.
- **Detailed Logging**: When **Save Detailed Logs** is checked, writes TSV logs for batch extraction (`ExtractionLog_*.log`), single extraction (`ExtractionLog_Single_*.log`), and rebuilds (`RebuildLog_*.log`) into `logs\` next to the executable (falling back to `%LOCALAPPDATA%\FSB_BANK_Extractor\logs\`).
- **Help & Exit**

  - <img width="642" height="392" alt="Help Window (English)" src="readme-images/캡처_2026_12_16_03_59_45_649.png" />

  - **File > Help** (`F1`): Opens the shortcuts and feature guide.
  - **About**: Shows version and build information.
  - **Exit** (`Alt + F4`): Exits the program and prompts if tasks are running.
  - The Help window title is **Help & License Information**, and the header **GitHub Feedback** button opens `https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues`.

<BR>

## ❓ Troubleshooting (FAQ)

- **`fmod.dll` / `fmodstudio.dll` fails to load or fails with a bitness mismatch (`BadImageFormatException` / Win32 error 193).**
  - Check that `runtime\fmod\native\x64\` (for `_x64.exe`) or `runtime\fmod\native\x86\` (for `_x86.exe`) contains FMOD DLLs matching the executable's architecture. Mixing x86 and x64 DLLs fails to load.
- **Windows blocks the executable or DLLs after extracting a downloaded ZIP.**
  - Check **Unblock** in Properties on the ZIP archive or extracted executables/DLLs before launching. If still blocked, check your antivirus quarantine/logs and add an exclusion only after confirming the file is safe.
- **The program fails to start or reports a .NET Framework 4.8 error.**
  - Make sure you are running Windows 10/11, or install [.NET Framework 4.8](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48). (High DPI, Windows long paths, and Qt 6.5.3 used by `fsbankcl.exe` require Windows 10 or later.)
- **FSB5 rebuild fails at startup with missing `fsbankcl.exe` or `Qt6Core.dll` errors.**
  - Make sure all 7 files from the FMOD Engine `bin\` folder (`fsbankcl.exe`, `libfsbvorbis64.dll`, `opus.dll`, `Qt6Core.dll`, `Qt6Gui.dll`, `Qt6Network.dll`, `Qt6Widgets.dll`) are copied into `runtime\fmod\fsbank\`. (`fsbankcl.exe` requires Windows 10 or later.)
- **Opus playback, extraction, or Opus-source rebuilding fails.**
  - Check that `opus.dll` matches the executable's architecture. The program searches `runtime\opus\<arch>\opus.dll` → `runtime\fmod\fsbank\opus.dll` → `runtime\fsbank\opus.dll` → the executable folder in that order.
  - In particular, the 32-bit build (`_x86.exe`) cannot load the x64 `runtime\fmod\fsbank\opus.dll`, so copy `api\fsbank\lib\x86\opus.dll` from the FMOD SDK to `runtime\opus\x86\opus.dll`.
- **Out-of-disk-space (`Not enough disk space`) error occurs during large rebuilds or decryption.**
  - The default `%TEMP%` drive (usually `C:`) may be low on free space. Set **Temporary Folder** in **File > Settings...** to a working folder on a drive with plenty of space (e.g., on `D:`). (Drive roots, Windows/Program Files, user profile root, and the app install folder are rejected for safety.)
- **Automatic key search fails for encrypted files.**
  - Instead of opening a single `.bank`/`.fsb` file, open the game root folder (or the parent folder containing executables, `*.assets`, and config files) via **File > Open Folder...** or drag-and-drop to widen the search scope.
  - Opening the specific subfolder with audio, executables, and `*.assets`—or checking a known key directly via **Check**—is faster for very large game folders; large folders are partially scanned and cached for responsiveness.
- **Only specific Opus/CELT/MPEG items fail to extract.**
  - Corrupt or truncated packets, or >64MiB MPEG streams without sample-length metadata, fail cleanly rather than saving incomplete WAV files. Check `logs\ErrorLog_*.log` for details.
- **Where can I find detailed error or crash logs?**
  - **Runtime errors (`ErrorLog_*.log`) · Unhandled crashes (`crash_*.log`) · Detailed logs (`ExtractionLog_*.log` / `RebuildLog_*.log`)**: All are saved under `logs\` next to the executable.
  - When the application folder is read-only, logs fall back to `%LOCALAPPDATA%\FSB_BANK_Extractor\logs\`, and crash logs can fall back further to `%TEMP%\FSB_BANK_Extractor\logs\`.
- **What should I include when opening a GitHub Issue?**
  - Attach the executable architecture used (`_x64.exe` or `_x86.exe`), FMOD Engine version, and the generated `ErrorLog_*.log` or `crash_*.log`.
  - If possible, also include the `.fsb`/`.bank` filename, codec info, and exact steps to reproduce the issue.

<BR>

## ⚖️ License

> Paths such as `LICENSES\`, `src\`, and `runtime\` below refer to `FSB_BANK_Extractor_Rebuilder_CS_GUI\`.

### 1. Project Code (GPL-3.0)

- **Project code**: Unless noted otherwise, this project's C#/C++ source code, build scripts, and documentation are licensed under the GNU General Public License v3.0 in the root `LICENSE`. (See Section 3 below for third-party code and libraries.)
- **Release executables**: `FSB_BANK_Extractor_Rebuilder_CS_GUI_x64.exe` and `FSB_BANK_Extractor_Rebuilder_CS_GUI_x86.exe` are built from this GPL-3.0 codebase and included in releases.
- **Application icon**: Made with Google AI Studio's Gemini 2.5 Flash Image model. No separate third-party icon assets are used, and it is distributed under the same GPL-3.0 license as the project code.

### 2. FMOD

- **Scope**: You may use Firelight Technologies Pty Ltd.'s FMOD Engine supplied by yourself (CLI v2.03.06; GUI v2.03.06 up to v2.1.0 and v2.03.11 from v3.0.0+), subject to the FMOD EULA (`LICENSES\FMOD_LICENSE.TXT`). Project code excluding FMOD and third-party components stays under GPL-3.0.
- **Excluded files** (omitted from both the GitHub repository and release archives due to licensing):
  - `FSB_BANK_Extractor_CS`: `fmod.cs`, `fmod_dsp.cs`, `fmod_errors.cs`
  - `FSB_BANK_Extractor_Rebuilder_CS_GUI`:
    - `runtime\fmod\fsbank\`: `fsbankcl.exe`, `libfsbvorbis64.dll`, `opus.dll`, `Qt6Core.dll`, `Qt6Gui.dll`, `Qt6Network.dll`, `Qt6Widgets.dll`
    - `runtime\fmod\native\x64\` · `x86\`: `fmod.dll`, `fmodstudio.dll`, `fmodL.dll`
    - `runtime\opus\x64\` · `x86\`: `opus.dll`
    - `src\fmod_cs\`: `fmod.cs`, `fmod_dsp.cs`, `fmod_errors.cs`, `fmod_studio.cs`
- **Key Terms**
  - **Distribution & Integration**
    - Release archives do not include FMOD binaries; users must supply them separately.
    - When distributing FMOD Engine, it may only be included as part of a finished software product or game application, not as part of a game engine or development toolset (EULA 1.2 i, ii).
    - Products using FMOD must show in-product credit mentioning "FMOD" and "Firelight Technologies Pty Ltd." (EULA 3).
  - **Commercial / Non-Commercial Use**
    - Non-commercial use excludes monetization, sponsorship, and promotion (EULA 1.2 iv).
    - Limited commercial use requires a development budget under $600k USD, annual gross revenue/funding under $200k USD, game-application-only scope, and project registration on an fmod.com profile (EULA 1.2 i, ii, iii, vi).
    - Products built for commercial use by other businesses/organizations do not qualify for limited commercial use (EULA 1.2 v), and commercial usage beyond free tiers requires a separate commercial license (EULA 2).
  - **SDK Source & Wrappers**: C# wrappers in `FSB_BANK_Extractor_CS\` and `FSB_BANK_Extractor_Rebuilder_CS_GUI\src\fmod_cs\` come from the FMOD SDK and are kept separate from GPL-3.0 code. Under FMOD EULA 1.3 iii, SDK source files are not redistributed; only compiled runtime libraries may be distributed.
- **Third-Party Components in FSBank**: Qt 6.5.3 (LGPLv3), Ogg Vorbis (BSD 3-Clause), and Opus (BSD 3-Clause) also follow their own respective licenses alongside the FMOD EULA.

### 3. Third-Party Libraries and Tools

- **Code Included in the Project**

  | Component | License | License File |
  | :--- | :--- | :--- |
  | LibAtrac9 | MIT | `LICENSES\LIBATRAC9_LICENSE.txt` |
  | NLayer (`src\NLayer\`, C# MPEG decoder) | MIT | `LICENSES\NLAYER_LICENSE.txt` |
  | FFmpeg XMA code | LGPL-2.1-or-later | `LICENSES\FFMPEG_XMA_LICENSE.txt` |
  | fsbext-derived implementation (GPL-3.0 compatible) | GPL-2.0-or-later | `LICENSES\FSBEXT_LICENSE.txt` |

- **Runtime Components**

  | Component | License | License File |
  | :--- | :--- | :--- |
  | libcelt 0.6.1 | BSD 3-Clause | `LICENSES\LIBCELT-0061_LICENSE.txt` |
  | libcelt 0.11.0 | BSD 2-Clause | `LICENSES\LIBCELT-0110_LICENSE.txt` |
  | TwoLAME | LGPL-2.1-or-later | `LICENSES\TWOLAME_LICENSE.txt` |
  | LAME 3.100 | LGPL-2.0-or-later | `LICENSES\LAME_LICENSE.txt` |
  | libvorbis | BSD 3-Clause | `LICENSES\LIBVORBIS_LICENSE.txt` |
  | libogg | BSD 3-Clause | `LICENSES\LIBOGG_LICENSE.txt` |
  | Opus (user-supplied, excluded from releases) | BSD 3-Clause | `LICENSES\OPUS_LICENSE.txt` |
  | Qt 6.5.3 (FSBank, Windows 10+) | LGPLv3 | `LICENSES\QT_LICENSE.txt` (also in `FMOD_LICENSE.TXT`) |
  | Newtonsoft.Json 13.0.4 | MIT | `LICENSES\NEWTONSOFT_JSON_LICENSE.txt` |

- **Source / Verification References**

  | Tool / Material | License | License File · Notes |
  | :--- | :--- | :--- |
  | xma2-rs | LGPL-2.1 | `LICENSES\XMA2_RS_LICENSE.txt` |
  | guessfsb | MIT | `LICENSES\GUESSFSB_LICENSE.txt` |
  | vgmstream (r2168) | ISC | `LICENSES\VGMSTREAM_LICENSE.txt` |
  | VGAudio | MIT | `LICENSES\VGAUDIO_LICENSE.txt` |
  | Fmod5Sharp | MIT | `LICENSES\FMOD5SHARP_LICENSE.txt` |
  | FMOD Ex 4.44.64 legacy tools | FMOD EULA | `LICENSES\FMOD_LICENSE.TXT` (FMOD Ex/FMOD 3 cannot be used commercially without a separate license) |
  | QuickBMS | GPL-2.0-or-later | Reference only; source and binaries not included |
  | FMODSoundBankEditor | Unspecified | Unspecified license (no code/assets used; referenced public rebuild method only) |
  | Sound Modding | — | Referenced as rebuild methodology documentation only |

- **Distribution Checklist**
  - Include the license files above along with the root `LICENSE` (GPL-3.0).
  - **LGPL Components (TwoLAME, LAME, Qt)**: Source code and build projects for TwoLAME and LAME are included under `runtime\mp2\SOURCE\twolame`, `runtime\mp3\SOURCE\lame`, and the source archives in those folders. Distributing Qt DLLs requires supplying Qt source or a written source offer separately.
  - **BSD/MIT Components**: Keep copyright notices and full license texts.
  - **FMOD**: Only when distributing FMOD components, follow FMOD EULA non-commercial distribution terms and "FMOD" / "Firelight Technologies Pty Ltd." credit/logo rules.

<BR>

## 👏 Special Thanks & References

> Paths such as `LICENSES\`, `src\`, and `runtime\` below refer to `FSB_BANK_Extractor_Rebuilder_CS_GUI\`.

- **🙏 Contributors & Acknowledgments**

  - **Original Idea · Core References**

    | Name · Source | Contribution | Link |
    | :--- | :--- | :--- |
    | **id-daemon** | Introduced FMOD API-based FSB extraction via `fsb_aud_extr.exe`, inspiring this project's expansion into direct parsing and built-in decoding. | [Thread](https://zenhax.com/viewtopic.php@t=1901.html) |
    | **Luigi Auriemma** | Noted that parts of the original password appear in encrypted FSBs, inspiring automatic key search and confirming the 8-bit `PermuteFsbByte` permutation and key exposure offsets on real files. | [Website](https://aluigi.altervista.org/) · [Mirror 1](https://github.com/gdawg/fsbext) · [Mirror 2](https://github.com/HanabishiRecca/fsbext) |
    | **hcs64** | Referenced `guessfsb` for checking candidate keys using FSB container structure. | [Source](https://github.com/hcs64/vgm_ripping/tree/master/decryption/guessfsb) |
    | **Invo** | Original author of the 8-bit `SwapByteBits` permutation in Guitar Hero III FSB Decryptor v1.0, cited in hcs64's `guessfsb.c`; `PermuteFsbByte` here uses the same bit-reversal (unspecified license). | [guessfsb.c](https://github.com/hcs64/vgm_ripping/blob/master/decryption/guessfsb/guessfsb.c#L419) |

  - **Issue Reporters · Feature Contributors**

    | Contributor | Report · Suggestion | Reference Issue |
    | :--- | :--- | :--- |
    | **Redelax** ([GitHub](https://github.com/Redelax)) | Reported data loss from duplicate sound names overwriting extracted files, leading to the `_1`, `_2` suffix rule. | [Issue #3](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/3) |
    | **immortalx74** ([GitHub](https://github.com/immortalx74)) | Suggested the core rebuild rule ("replacements must be <= original size while keeping original index and binary structure") and multi-selection support. | [Issue #4 Comment](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/4#issuecomment-3545519361) · [Issue #5 Comment](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/5#issuecomment-3576031973) |
    | **TigerShota** ([GitHub](https://github.com/TigerShota)) | Requested duplicate-name handling in large banks, list views, index range selection/jump, and opening source locations from search results, leading to Index Tools and Open File Location. | [Issue #5](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/5) · [Issue #6 Comment](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/6#issuecomment-3580688603) |
    | **rayman3003** ([GitHub](https://github.com/rayman3003)) | Requested extracting directly into the same folder as the source `.bank`/`.fsb`, resulting in the `Same as source file` path option. | [Issue #7](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/7) |
    | **ValtteriB77** ([GitHub](https://github.com/ValtteriB77)) | Shared bulk modding cases motivating batch rebuilds and suggested partial/base-name matching from Assetto Corsa Rally modding, implemented in Auto-Match. | [Issue #4 Comment 1](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/4#issuecomment-3638101076) · [Comment 2](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/4#issuecomment-3647086107) |
    | **BekinTech** ([GitHub](https://github.com/BekinTech)) | Reported extraction slowdowns on an FSB containing \~19,000 tracks and shared a sample file for optimization analysis. | [Issue #8](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/8) |
    | **Hayal11** ([GitHub](https://github.com/Hayal11)) | Reported tail truncation on `Shift2VO.bank` and provided Fmod5Sharp comparison results matching full `.ogg` lengths. | [Issue #9](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/9) · [Issue #9 Comment](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/9#issuecomment-3772148728) |
    | **ELKENXVI** ([GitHub](https://github.com/ELKENXVI)) | Reported WRC Generations tail truncation and duplicate male/female co-driver voices in `Pacenotes_EN.bank` colliding during extraction. | [Issue #9 Comment](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/9#issuecomment-3783054776) |
    | **FomkaWyverno** ([GitHub](https://github.com/FomkaWyverno)) | Reported head-clipping extraction (7,262ms vs. 7,680ms original) and shared a link to a sample FSB to reproduce the issue. | [Issue #9 Comment](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/9#issuecomment-5568704484) |

- **📚 Code · Libraries**

  | Library / Tool | Primary Role | License |
  | :--- | :--- | :--- |
  | **fsbext** ([Source ZIP](https://aluigi.altervista.org/papers/fsbext.zip) · [Mirror 1](https://github.com/gdawg/fsbext) · [Mirror 2](https://github.com/HanabishiRecca/fsbext)) | FSB1-4 header layout reference, decryption permutation port, and key-recovery concept | GPL-2.0-or-later |
  | **guessfsb** ([Source](https://github.com/hcs64/vgm_ripping/tree/master/decryption/guessfsb)) | 64-byte pre-check and full-structure candidate key validation reference | MIT |
  | **vgmstream r2168** ([Repository](https://github.com/vgmstream/vgmstream) · [DSP Decoder](https://github.com/vgmstream/vgmstream/blob/master/src/coding/ngc_dsp_decoder.c)) | Reference for FSB/FSB5 container parsing and DSP, VAG, CELT, and IMA specifications | ISC |
  | **libcelt 0.6.1 / 0.11.0** ([Repository](https://gitlab.xiph.org/xiph/celt) · [0.11.0](https://github.com/mumble-voip/celt-0.11.0) · [0.6.1](https://downloads.xiph.org/releases/celt/celt-0.6.1.tar.gz)) | CELT decode/re-encode runtime DLL reference source and ABI | BSD 3-Clause / 2-Clause |
  | **TwoLAME** ([Repository](https://github.com/njh/twolame) · [DLL Project](https://github.com/njh/twolame/blob/main/win32/libtwolame_dll.vcproj)) | Direct build of x86/x64 MP2 encoder DLLs | LGPL-2.1-or-later |
  | **LAME 3.100** ([Repository](https://github.com/ShiftMediaProject/lame)) | Direct build of x86/x64 MP3 encoder DLLs | LGPL-2.0-or-later |
  | **libvorbis / libogg** ([Vorbis](https://github.com/xiph/vorbis) · [Ogg](https://github.com/xiph/ogg)) | Dynamic loading of Ogg Vorbis encoder DLLs | BSD 3-Clause |
  | **libopus** ([Repository](https://github.com/xiph/opus)) | In-memory decoding of FSB5 Opus (Codec ID 17) (`opus.dll` user-supplied) | BSD 3-Clause |
  | **Newtonsoft.Json 13.0.4** ([Repository](https://github.com/JamesNK/Newtonsoft.Json)) | Reading/writing FSB/BANK rebuild JSON manifests | MIT |
  | **LibAtrac9** ([Repository](https://github.com/Thealexbarney/LibAtrac9)) | Included C# source for FSB5 ATRAC9 decoding with added bounds/truncation guards | MIT |
  | **NLayer** ([Repository](https://github.com/naudio/NLayer)) | Managed MPEG decoding for sub-sounds FMOD fails to open (e.g., FSB3 mono Layer II) | MIT |
  | **FFmpeg libavcodec / XMA** ([Website](https://ffmpeg.org/) · [xma_parser.c](https://github.com/FFmpeg/FFmpeg/blob/master/libavcodec/xma_parser.c)) | Porting reference for C# XMA1/XMA2 decoder | LGPL-2.1-or-later |
  | **xma2-rs** ([Repository](https://github.com/echo000/xma2-rs)) | Cross-check reference for C# XMA decoder structure and behavior | LGPL-2.1 |
  | **FMOD SDK / Engine · FSBank** ([Download](https://www.fmod.com/download#fmodengine) · [FSBank API](https://fmod.com/docs/2.03/api/fsbank-api.html)) | Playback/decoding runtime, FSB5 rebuilding (`fsbankcl.exe`), and C# wrappers | FMOD EULA / Qt LGPLv3 |
  | **FMOD Ex 4.44.64 legacy tools** ([Thread](https://qa.fmod.com/t/fmod-designer-fsbankex-has-been-made-public-fmod-ex-api-access-requests-here-only/23724)) | Reference for `fsbankexcl` format list and FSB4 API definitions | FMOD EULA (non-commercial) |
  | **QuickBMS** ([Website](https://aluigi.altervista.org/quickbms.htm) · [Mirror](https://github.com/LittleBigBug/QuickBMS)) | Rebuild method reference | GPL-2.0-or-later |
  | **FMODSoundBankEditor** ([Repository](https://github.com/TheAdmiester/FMODSoundBankEditor)) | Referenced public rebuild method only (no code or assets copied) | Unspecified (reference only) |

  - <details>
    <summary><b>Implementation & Source Mapping Details - Click to Expand</b></summary>

    | Component | Derived Files · Implementation Details |
    | :--- | :--- |
    | **fsbext** | FSB1-4 header and sample-header layouts follow v0.3.5 and were cross-checked against the 0.3.8 mirror. Derived files are `src\Utilities.FsbCrypt.cs` (`PermuteFsbByte` ported from fsbdec) and `src\AssetLoader.Parsing.cs`, plus inspiration for repeated-pattern automatic key recovery. |
    | **guessfsb** | Referenced the 64-byte header check followed by full decryption and sample-table validation to confirm candidate keys (no source code copied or ported). |
    | **vgmstream (r2168)** | Verified GC-ADPCM formulas, VAG flags/nibble order, CELT frames (`0x17C30DF3`, 512 samples), `XBOX_IMA`/`FSB_IMA` branching in `src\meta\fsb.c`, `src\coding\ima_decoder.c`, and FSB5 codec/sample-table/metadata chunks (`0x01`/`0x02`/`0x07`) in `src\meta\fsb5.c` under [Source Directory](https://github.com/vgmstream/vgmstream/tree/master/src/coding). |
    | **libcelt 0.6.1 / 0.11.0** | Dynamically loads DLLs via `LoadLibraryW` + `GetProcAddress` per [celt.h](https://github.com/mumble-voip/celt-0.11.0/blob/master/libcelt/celt.h) (`celt_encoder_create`, `celt_encode`, `CELT_SET_BITRATE(6)`, `MAX_PACKET`, and 0.6.1's `optional_synthesis` parameter). Uses vgmstream-bundled DLLs exporting `celt_decode_0061` / `celt_mode_create_0110`. Legacy FSB3-4 detects revision from extra data (`0x40`/`0x50`) bitstream version (`0x80000009` = 0.6.1, `0x80000010` = 0.11.0); FSB5 probes the payload. |
    | **TwoLAME** | Built x86/x64 DLLs from upstream 0.4.0 (`runtime\mp2\SOURCE\twolame-0.4.0-source.zip`) and `win32\` project files ([COPYING](https://github.com/njh/twolame/blob/main/COPYING)), calling `twolame_init`, `twolame_set_*`, `twolame_encode_buffer_interleaved`, and `twolame_encode_flush`. |
    | **LAME 3.100** | Built x86/x64 DLLs using the SMP Visual Studio project. |
    | **libvorbis / libogg** | Dynamically loads `runtime\vorbis\x86`·`x64` DLLs via `LoadLibraryExW` + `GetProcAddress`. |
    | **libopus** | `src\Utilities.Opus.cs` dynamically loads `runtime\opus\x86`·`x64\opus.dll` via `LoadLibraryW` + `GetProcAddress`. The x64 `opus.dll` matches the FMOD FSBank bundle and must be supplied by the user. |
    | **LibAtrac9** | Includes `CSharp\LibAtrac9` source under `src\Atrac9\` with expanded XML doc comments and truncated-superframe exception guards, used by `src\Utilities.At9.cs`. |
    | **NLayer** | Includes upstream 3.0.1 (`82f7a92`) source under `src\NLayer\` with relaxed Layer II bitrate/channel limits in `Decoder\MpegFrame.cs` (`src\NLayer\LICENSE.txt`). |
    | **FFmpeg libavcodec / XMA** | Implemented `src\Utilities.Xma.cs` and `src\Utilities.XmaTables.cs` based on `libavcodec\wmaprodec.c`, `wmaprodata.h`, and `xma_parser.c` (2048-byte packets). Ported only XMA-specific features (512 samples/frame, decode flags `0x10d6`, 1-2ch/stream, XMA packet headers) without altering table constants. |
    | **FMOD SDK · FSBank** | `runtime\fmod\native\x86`·`x64\fmod.dll` and `fmodstudio.dll` provide runtime playback/decoding, and `src\fmod_cs\` holds FMOD SDK wrappers. Uses `fsbankcl` for FSB5 rebuilds (using `Qt6Core.dll`, `opus.dll`, `libfsbvorbis64.dll`; `Qt6Gui/Network/Widgets.dll` are bundled alongside). Also referenced unofficial API docs ([FSBank_Init](https://bobthenameless.github.io/fmod-studio-docs/generated/FSBank_Init.html), [BUILDFLAGS](https://bobthenameless.github.io/fmod-studio-docs/generated/FSBANK_BUILDFLAGS.html)). |
    | **FMOD Ex 4.44.64** | Referenced only to verify `fsbankexcl` format lists and `fsbank.h` FSB4 API definitions. |

    </details>

- **🧪 Verification Tools**

  | Tool | Verification Scope | License · File |
  | :--- | :--- | :--- |
  | **VGAudio** ([Repository](https://github.com/Thealexbarney/VGAudio)) | Previously cross-checked VGAudio decoded output against this project's ATRAC9 decoder output with zero mismatched frames. | MIT (`LICENSES\VGAUDIO_LICENSE.txt`) |
  | **Fmod5Sharp** ([Repository](https://github.com/SamboyCoding/Fmod5Sharp)) | Checked FSB5 IMA (Codec ID 7) Xbox IMA / FSB IMA layouts and cross-checked decoding and re-encoding on test banks (`xbox_imaad.fsb`, `imaadpcm_short.fsb`, `imaadpcm_long.fsb`). | MIT (`LICENSES\FMOD5SHARP_LICENSE.txt`) |
  | **vgmstream-cli r2168** ([Releases](https://github.com/vgmstream/vgmstream/releases)) | Cross-checked CELT 0.6.1 and FSB3-4 Ogg decoding outputs. Placing `vgmstream\vgmstream-cli.exe` next to the executable also enables runtime fallback for legacy FSB3-4 Ogg/CELT. | ISC (`LICENSES\VGMSTREAM_LICENSE.txt`) |

- **📖 Documentation · References**

  | Material | Reference Topic | Link |
  | :--- | :--- | :--- |
  | **FMOD / Existing FSB4 → FSB5** | Understanding generational differences between FSB4 and FSB5 | [Thread](https://qa.fmod.com/t/existing-fsb4-fsb5/22972) |
  | **RE Wiki / FMOD Audio FSB** | Reference for FSB container layout | [Wiki](https://rewiki.miraheze.org/wiki/FMOD_Audio_FSB) |
  | **Imagisphere / Filetype:FMOD Soundbank** | Why container structure must be preserved during rebuilds | [Wiki](https://wiki.imagisphere.me/Filetype:FMOD_Soundbank) |
  | **Sound Modding Guide** | Reference for same-format, size <= original, and index-preserving rebuild methodology | [Guide](https://unofficial-modding-guide.com/posts/soundmodding/) |