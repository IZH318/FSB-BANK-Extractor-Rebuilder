# FSB/BANK Extractor & Rebuilder

<p align="center">
  <img src="https://img.shields.io/badge/Windows-7%2B-0078D6.svg?style=flat-square&logo=windows&logoColor=white" alt="OS: Windows 7+">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4.svg?style=flat-square&logo=dotnet&logoColor=white" alt=".NET Framework 4.8">
  <img src="https://img.shields.io/badge/License-GPL%20v3-blue.svg?style=flat-square" alt="License: GPL v3">
  <img src="https://img.shields.io/badge/Powered%20by-FMOD-000000.svg?style=flat-square&logo=fmod&logoColor=white" alt="Powered by FMOD">
</p> <BR>

<div align="center">

| CLI Version (v1.x) | GUI Version (v3.x) |
| :---: | :---: |
| <img width="400" alt="CLI Screenshot" src="https://github.com/user-attachments/assets/a6eca308-23af-4068-ac3a-75543cc6411f"> | <img width="400" alt="GUI Screenshot" src="https://github.com/user-attachments/assets/9c59c5de-16d5-4200-8225-c0706417b5e3"> |

</div>

<BR>

This program analyzes audio streams from FMOD Sound Bank (`.fsb`) and Bank (`.bank`) files, allows navigation of their contents, and extracts them as Waveform Audio (`.wav`) files. It offers both a Command Line Interface (CLI) version and a Graphical User Interface (GUI) version. <BR> <BR>

**Starting with GUI v3.0.0**, the project has evolved beyond simple extraction to include a **'Rebuild' feature**, allowing users to replace specific audio files and repackage them. Accordingly, the project name has been changed to **FSB/BANK Extractor & Rebuilder**. <BR> <BR>

⚠️ **Note:** This program is a project re-implemented in C++ and C#, inspired by the `fsb_aud_extr.exe` program written by id-daemon on the zenhax.com forum ([Post Link](https://zenhax.com/viewtopic.php@t=1901.html)). <BR> <BR>

---

📢 **Development Status Notice** <BR>
Development of the **C++ (CLI)** and **C# (CLI)** versions is currently **paused**. <BR>
If you require usage in a CLI environment, please use the latest stable release **[v1.1.0](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/releases/tag/v1.1.0)**. <BR>
We will provide an update via this README if development on the CLI versions resumes in the future. <BR>

---

<BR>

## 🔍 Key Features and Improvements

- **Common Improvements**

   - **Extended File Handling:**
       - **Bank File Support (.bank):** Directly analyzes and processes internal FSB data included in `.bank` files, in addition to standalone FSB files. (The original program only supported FSB files) <BR> <BR>

   - **Enhanced Output Control:**
       - **Various Output Directory Options:** Flexibly select WAV save locations via command line arguments or GUI options (`-res`, `-exe`, `-o` options).
       - **Auto Sub-folder Generation:** Automatically creates sub-folders based on original filenames to classify and save extracted files systematically.
       - **Improved WAV Filename Generation:** Uses internal Sub-Sound names from the FSB to improve file identification after extraction.
       - **Supports customized output, organized file structure, and efficient workflow.** <BR> <BR>

   - **Robust Error Handling and Verification:**
       - **Verbose Logging:** Detailed logs (via `-v` argument or GUI checkbox) support in-depth analysis and debugging.
       - **Log Levels:** Logs are classified into INFO, WARNING, and ERROR levels for efficient issue identification.
       - **Progress Indicators (CLI & GUI):** Clear status updates via text in CLI and visual progress bars in GUI.
       - **Enhanced debugging, error tracking, and user feedback.** <BR> <BR>

   - **Internationalization Support:**
       - **Full Unicode Support:** Perfect compatibility with multi-language file paths and internal sound names using UTF-8 encoding.
       - **Enhanced Filename Compatibility:** Automatically converts special characters unusable in filenames into compatible forms to prevent file system errors.
       - **Global compatibility, data loss prevention, and broad user support.** <BR> <BR>

   - **Improved Code Quality and Maintainability:**
       - **Modern Languages (C++, C#) & OOP Design:** Designed with Object-Oriented Programming for extensibility.
       - **Automatic Resource Management (RAII/using):** Prevents memory leaks and improves stability.
       - **Latest FMOD Engine:** Utilizes the latest FMOD Engine (CLI: v2.03.06, GUI: v2.03.11) to leverage the newest features and improvements.
       - **Enhanced code quality, easy maintenance, increased program stability, and utilization of modern FMOD engine features.** <BR> <BR>

- **CLI Version Improvements**

   - **Output Control via Command Line Options:** Flexible output directory selection via `-res`, `-exe`, and `-o` arguments.
   - **Text-based Progress Indicator:** Provides text-based progress updates when processing large files.
   - **Enhanced command line control, improved CLI feedback, and optimization for CLI workflows and automation.** <BR> <BR>

- **GUI Version Improvements**

   - **Complete Overhaul of the Rebuild System (Introduction of Rebuild Manager):**
       -   Added a feature to **replace** specific audio within `.bank` or `.fsb` files with other user-provided audio files (WAV, MP3, OGG, etc.).
       -   Integrates with the official FMOD command-line tool `fsbankcl.exe` to stably generate FSB files that are perfectly compatible with the original.
       -   **Batch Rebuild:** Allows replacing multiple sounds at once through a data grid view.
       -   **Intelligent Auto-Matching (Auto-Match):**
           -   **Exact Match:** Prioritizes finding and matching files within a specified folder where the filename exactly matches the internal sound name (e.g., `sound_01` -> `sound_01.wav`).
           -   **Smart Match:** If no exact match is found, it performs a new search using the base name (excluding numeric suffixes) to suggest alternative files (e.g., matching `sound.wav` for `sound_01`, `sound_02`).
           -   **User Confirmation Step:** After the search is complete, it presents a summary of the matched results, allowing the user to make a final selection on the scope of application, enhancing stability.
       -   **Real-time Validation:** **Compares the duration** of the replacement audio file with the original in real-time, displaying immediate warnings ([LONG], [SHORT]) in the UI if it's too long or short. It also warns about the potential for broken loops, enhancing stability.
       -   Introduces a **Binary Search algorithm** to automatically find the optimal compression quality that does not exceed the original file's data size.
       -   **Process Lifecycle Management:** Strengthened management logic to strictly track the execution status of external build tools, ensuring no **zombie processes** are left in the background upon task interruption or forced termination.
   - **Real-time Audio Analyzer (Tools Menu):**
       - **Comprehensive Visualization:** Renders Waveform, Spectrum, Spectrogram, Vectorscope, and Oscilloscope in real-time. Applied **Double Buffering** technology to eliminate screen flickering.
       - **Precision Metering:** Provides channel-specific RMS/Peak metering, Clipping counters, and DC Offset.
       - **Loudness Analysis:** Measures LUFS and True Peak (dBTP) based on broadcasting standards like EBU R 128, with measurements automatically resetting upon volume changes to ensure data integrity.
   - **Mass File Management and Index Tools (Index Tools):** 
       - Supports **Jump to Index** to instantly move to a specific audio file by its index number among thousands, and **Select Indices** to select a large number of files at once by entering a range (`100-200`), maximizing workflow efficiency.
   - **Audio Preview System:** 
       - Instantly Play, Pause, and Stop audio within the program without needing to extract.
       - Features a **Seek Bar**, **Volume Control**, and **Force Loop** playback options for precise audio data verification.
   - **Strings Bank Integration:** 
       - Automatically detects or allows **manual loading** of `.strings.bank` files to convert encrypted GUIDs (e.g., `{a1b2...}`) into developer-assigned **real event names**.
   - **Real-time Search and Advanced Navigation:** 
       - Equipped with an optimized search engine to quickly filter and display only matching items from thousands of audio nodes in a list format.
       - Applies **Debouncing technology** to perform searches only when the user stops typing, reducing unnecessary computations and ensuring a smooth response speed even with large amounts of data.
       - **Open File Location** in search results instantly navigates to the original location within the tree structure to identify the file's context.
   - **Integrated Details Panel:** 
       - Displays detailed audio metadata in the right panel upon selection, eliminating the need for popup windows.
       - **Expanded Information Display:** In addition to basic format, channel, and bitrate information, it now analyzes and displays in-depth FMOD internal data such as **3D Sound settings (Min/Max distance, cone angle), Music Channel properties, Metadata Tags, and Sync Points**.
   - **Data Management and Export:** 
       - **CSV Export:** Export the structure and detailed properties of all currently loaded files to a CSV file (including extended metadata like 3D settings, tags, etc.).
       - **Checkbox-based Extraction:** Select specific items via checkboxes for batch extraction.
       - **User-centric Extraction Methods:** While batch extraction preserves the folder structure, **single-file extraction now uses a 'Save As' dialog**, allowing users to specify the path and filename directly.
       - Flexible extraction path options: 'Same as original file', 'Custom fixed path', or 'Ask every time'.
       - **Improved Log Files:** The headers of extraction and rebuild log files have been improved to record detailed system and work environment information.
   - **User Convenience & Workflow:**
       - **Drag & Drop Support:** Easily load files and folders by dragging them from Explorer into the program window.
       - **Shortcut Support:** Full support for shortcuts like Open File (`Ctrl+O`), Search (`Ctrl+F`), and Extract (`Ctrl+E`).
       - **High DPI Support:** Improved the UI to render sharply without blurring on high-resolution monitors.
   - **Performance Optimization & Stability Enhancement:** 
       -   **Large File Streaming:** To resolve Out-Of-Memory (OOM) issues when processing multi-gigabyte `.bank` files, the I/O engine has been completely replaced to read and write using a **streaming** method instead of loading the entire file into memory.
       -   **Improved File Access Structure (Caching):** By keeping file handles open in memory after analysis, the program skips the redundant process of re-reading files for subsequent operations like playback or extraction. This enables instant playback without stuttering, even in large `.bank` files containing thousands of audio assets, and reduces unnecessary disk I/O.
       -   **Improved Batch Extraction Method:** The previous method of opening and closing a container for each extracted file has been replaced. Now, files belonging to the same container are processed in a single batch. Since the container is opened only once to extract all internal sounds consecutively, the extraction speed for a large number of files has been significantly increased.
       -   **Large File Streaming:** To resolve Out-Of-Memory (OOM) issues when processing multi-gigabyte `.bank` files, the I/O engine has been completely replaced to read and write using a **streaming** method instead of loading the entire file into memory.
       -   **Legacy Format (FSB3/4) Support:** For older files (FSB3, FSB4) that are not properly recognized by the latest FMOD API, a **hybrid parsing engine** that directly analyzes the binary header has been implemented. This enables not only proper structure analysis but also playback and extraction.
       -   **Enhanced FMOD Thread Safety:** Advanced the synchronization locking (Lock) mechanism for FMOD API calls to prevent conflicts between the UI thread and background tasks.
       -   **Advanced Temporary File Cleanup (Non-blocking Cleanup):** When cleaning up leftover temp files at startup, an asynchronous deletion method using a background process is now applied. This prevents execution delays or errors caused by file lock issues.
       -   **Memory Leak Prevention:** Strengthened garbage collection (GC) optimization and resource release logic to prevent memory accumulation during repetitive tasks.
       -   **Parallel Scanning & Async Processing:** Fully adopted `Parallel.ForEach` and `async/await` to analyze large quantities of files/folders at high speed without UI freezing.
       -   **Granular Progress Display:** Improved from showing only overall progress to displaying **detailed progress for each file** (e.g., `Parsing FSB chunk 3/5`), enhancing responsiveness during large tasks.
       -   **Enhanced FSB Analysis Logic:** Filters out 'ghost' FSB chunks (often padding data in FADPCM) that are technically valid but have no content during the analysis phase, improving stability by preventing unnecessary items from appearing in the UI.
       -   **Low-level Binary Parsing:** Directly analyzes FSB headers to obtain more accurate audio data information for certain compression formats and reduce parsing errors.
       -   **Flexible Architecture Support (AnyCPU):** Changed from the previous x86 build to **AnyCPU**, allowing native execution on both 32-bit and 64-bit operating systems. The program's operating mode (32-bit/64-bit) is automatically determined by the architecture of the FMOD libraries (e.g., fmod.dll) copied by the user into the application folder.

<BR>

## 🔄 Update History

### v3.4.0 (2026-11-10) - GUI Only
This update expands **native parsing/decoding without external CLI tools**. FSB1/2/3/4 are parsed directly, and codecs Windows FMOD cannot decode (**Xbox IMA, FSB5 CELT, ATRAC9, IMA, GC-ADPCM, Opus**) are decoded by in-app decoders for playback and extraction. **Xbox IMA additionally has a built-in encoder, and FSB5 CELT now has a same-codec splice rebuild path that detects 0.6.1/0.11.0 and handles 44.1k/48k container output rates.** The XMA decoding path is included, but a real XMA bitstream has not yet been verified; that remains in the temporary notes. **(No changes to CLI versions)**

-   #### **🎧 Codec support**
    | Codec | Playback | Extract | Decoder |
    | :--- | :---: | :---: | :--- |
    | XBOX IMA | 1 | 1 | in-app (decoder + encoder) |
    | FSB5 AT9 | 2 | 2 | in-app decoder (LibAtrac9 port) |
    | FSB5 CELT | 2 | 2 | in-app reader + libcelt 0.11.0 |
    | FSB5 IMA | 2 | 2 | in-app decoder |
    | FSB5 GC-ADPCM | 2 | 2 | in-app decoder (type-7 coefficient table) |
    | FSB5 Opus | 2 | 2 | in-app decoder (libopus) |

    Numbers: 1 = verified with real game/SDK files, 2 = verified with self-made fixtures only.

-   #### **🩺 Full code review fixes**
    A full code review of the GUI project found and fixed defects in four areas: **crashes** (missing `Cdecl` on the Opus delegates; an out-of-bounds native read in the audio analyzer's FFT block), **data corruption** (an extraction that truncated the destination before decoding; non-atomic loop injection; a VAG end flag that silenced the last 28 samples; a missing `ogg_stream_flush`; GC-ADPCM interleave mismatch; lost FSB5 loop points), **correctness** (`AudioInfo.ModeIsFsbSample` to stop `MODE.IGNORETAGS` / `FsbModeFlags.GcAdpcm` bit collisions from mis-detecting codecs; O(n²) FSB5 re-parsing; ASCII-only name/password decoding; legacy header size cap), and **concurrency** (a tool-batch pipe deadlock; cancellation tokens for extract/rebuild; a lock-ordering violation in `GetPlaybackStatus`; streaming decryption to remove the x86 OOM path).

-   #### **🔧 Rebuild stability additions**
    -   **RIFF/SND size patch:** when an embedded FSB changes size in a `.bank`, both the RIFF size at offset 4 and the `SND ` chunk size are updated before the final publish. Verified with `ui_pcm.bank` → Vorbis: RIFF 40,109,432 / SND 39,989,788, 150/150 extraction.
    -   **Wrong-key validation (FSB1–4):** the FSB1 64-byte entry table is checked against `dataSize` (excluding duplicate entries); FSB2–4 reuse the legacy parser's sample-table/sample-window validation; FSB5 walks its sample table. Correct keys pass and wrong keys are rejected.
    -   **FSB5 in-house sample index:** FSB5 fallback nodes now carry their real sample-table index, so multi-sample CELT/IMA/GC-ADPCM/Opus banks map rebuild targets to the correct sub-sound.
    -   **CELT damaged frames:** a truncated or zero-length CELT frame now returns `null` instead of a normal-looking partial WAV; trailing zero padding is still accepted.
    -   **CELT revision auto-correction:** when the stored revision is missing or non-conclusive, the bounded 0.6.1/0.11.0 probe selects the matching decoder before decoding. A 0.11.0 fixture decoded with stale 0.6.1 metadata now produces byte-identical output to the correctly labelled decode.
    -   **Unsupported FSB5 codecs:** AT9/XMA/GC-ADPCM/Opus are rejected before the build with a codec-specific reason and no artifact.
    -   **Automatic key search stages:** container bytes are tried first. If that fails, the container's own folder and every subfolder are scanned as a second stage. When the user loaded a whole game folder, that explicit game root and its subtree become the fallback scope. If no container opens even after that, the dialog points the user to loading the whole game folder.

-   #### **🛠️ Rebuild policy**
    -   **Decode-only for codecs without an encoder:** XMA and ATRAC9 have no public encoder or require a separate SDK, so only playback and extraction are supported. On rebuild, the app reports "no encoder: … decode-only" and leaves the original unchanged.
    -   **FSB5 CELT same-codec splice:** The CELT mode is created from the container `Frequency` (libcelt supports 32–96 kHz). A 44.1k file stays 44.1k and a 48k file stays 48k, with no resampling. (32/96 kHz mode creation is accepted, but only 44.1/48 kHz have real fixtures.) FSB5 stores no libcelt revision, so the app probes both 0.6.1 and 0.11.0 with a bounded decode and compares frame errors/RMS; extraction falls back to 0.11.0 when inconclusive, but a rebuild is refused rather than mixing revisions. The original sample count is preserved by padding/trimming PCM, and the sample table and loop flags are left untouched. If the encoded payload is larger than the original window, the rebuild fails without an artifact. The UI disables the target-format combo for a CELT source and explains that the source codec is kept. If the revision probe is inconclusive, Start asks the user to force 0.6.1, force 0.11.0, or cancel.
    -   **FSB5 AT9 / XMA / GC-ADPCM / Opus:** the bundled `fsbankcl` has no matching encoder and FMOD cannot enumerate these banks. They are **not rebuild targets** in the current build; the rebuild is rejected before the build with a codec-specific reason and no artifact. FSB5 IMA is the exception: FMOD can open it, so Vorbis/PCM/FADPCM transcode rebuild works.

-   #### **📊 FSB5 CELT rebuild verification (2026-11-13)**
    | Test | Result |
    | :--- | :--- |
    | Single-sample `synthetic_fsb5_celt.fsb` | 15,224 B preserved, codec 12, extract 1/1, RMS **11,243.9** |
    | Two-sample fixture | 30,404 B preserved, sample table/name byte-identical, extract 2/2, RMS 11,243.9 |
    | 0.6.1 / 0.11.0 probes | 0.6.1 and 0.11.0 fixtures each parsed and rebuilt with the correct revision |
    | 48 kHz internal | 0.11 mono 14,304 B→14,304 B (WAV 41,004 B), 0.11 stereo 20,904 B→20,904 B (WAV 81,964 B), 0.6.1 mono 20,278 B→20,278 B (WAV 41,004 B); RMS 11,240–11,275 |
    | Loop fixture | 1000/5000 loop survived rebuild (`looped=1`, table byte-identical, points 0x3E8/0x1388) |
    | x86 build | 0.6.1 20,257 B, 48k 0.11 14,304 B (WAV 41,004 B), loop 15,512 B; all extracted; decoded results match x64 |
    | Legacy FSB4 CELT regression | 42,912 B preserved, 6/6 extraction |
    | Corrupt sample count / duplicate target / pre-cancel | rejected (`Failed` or `CancelledByUser`) with no output |

    The version probe is heuristic: extraction defaults to 0.11.0 on an inconclusive result; a rebuild requires the user to force 0.6.1 or 0.11.0 (or it is refused). A real-game FSB5 CELT 0.6.1 sample and a real game looped CELT sample are still not available; the current evidence is synthetic 0.6.1/0.11.0 and loop fixtures.

-   #### **📦 Build**
    -   **x86/x64 split:** `..._x86.exe` / `..._x64.exe` are provided separately. Each build prefers `runtime\fmod\native\<arch>`, `celt\<arch>`, `mp2\<arch>`, `mp3\<arch>`, `vorbis\<arch>` and falls back to `runtime\<lib>` or `<lib>` next to the exe. FSBank tools are shared from `runtime\fmod\fsbank`.
    -   **External CLI dependency removed:** Major codecs work without the `vgmstream\` CLI distribution. Placing `vgmstream\vgmstream-cli.exe` next to the exe re-enables the CLI fallback, and `runtime\vgmstream` with libcelt enables the CELT fallback.
    -   **FFmpeg:** The `ffmpeg\` folder is kept for a standalone backend and is not called in the main path. `ffmpeg.exe` is used only for path detection and diagnostics.

### v3.3.1 (2025-12-30) - GUI Only
This update focuses on improving **perceived performance** and **responsiveness**. A **caching system** has been introduced to the internal engine to eliminate delays when handling large files. **(No changes to CLI versions)**

-   #### **⚡ Performance Optimization**
    -   **Improved File Access Structure (Caching):**
        -   By keeping the connection handle open in memory after analyzing a file, the program **skips the re-reading process** for subsequent playback or extraction requests.
        -   This allows for **instant playback** without stuttering, even in large `.bank` files with thousands of audio tracks, and reduces unnecessary disk read operations.
    -   **Improved Batch Extraction Method:**
        -   The previous method of opening and closing the container for each file extraction has been replaced. Now, **files belonging to the same container are processed in a single batch**.
        -   Since the container is opened only once to extract all internal sounds consecutively, the extraction speed for a large number of files has been significantly increased.

-   #### **🖱️ User Experience & Stability**
    -   **Enhanced Auto-Play and Engine Stability:**
        -   Fixed an issue where audio would not play correctly when rapidly clicking items with the `Auto-Play` option enabled.
        -   **Debounce handling** has been implemented to filter unnecessary playback requests, and internal resource cleanup timing has been optimized to fundamentally prevent errors during consecutive playback.

-   #### **🛠️ Code Quality Enhancement**
    -   **Comprehensive Refactoring of Constants:** Scattered messages and configuration values throughout the program have been centralized into separate internal classes, improving management efficiency.
    -   **Applied Defensive Coding:** Strengthened exception handling for potential issues during the execution and termination phases of key features, making the program more robust.

<BR>

<details>
<summary>📜 Previous Updates - Click to Expand</summary>
<BR>

<details>
<summary>v3.3.0 (2025-12-24) - GUI Only</summary>
  
This update focuses on pushing **system stability** and **large-file processing performance** to their limits. The internal architecture has been completely redesigned to ensure stable operation without out-of-memory errors, even when working with multi-gigabyte files. **(No changes to CLI versions)**

-   #### **🏗️ Core Architecture Improvements (Major Refactoring)**
    -   **Introduction of Service-Oriented Architecture (SOA):** The previous monolithic code structure has been modularized by role—such as FMOD control, file loading, extraction services, and rebuild services—dramatically improving code stability and maintainability.
    -   **Complete Overhaul of the Streaming I/O Engine:** To fundamentally prevent Out-Of-Memory (OOM) issues when processing large `.bank` files, the method of loading entire files into memory has been replaced with a **streaming** approach for reading and writing.
    -   **Enhanced Process Lifecycle Management:** When executing external build tools (`fsbankcl.exe`), the process state is now strictly tracked, and a forced cleanup logic has been added to ensure no **zombie processes** are left in the background upon task interruption or forced termination.

-   #### **📊 Performance Benchmark (v3.2.0 vs v3.3.0)**
    -   In a test processing a large container with 38,736 files, **memory usage was reduced by over 95%**, and **task speed nearly doubled**. (Note: Results are based on the test environment and may vary depending on the user's PC specifications and environment.)

        | Category | Item | v3.2.0 | v3.3.0 | Improvement & Analysis |
        | :--- | :--- | :---: | :---: | :--- |
        | **System Resources** | **RAM Usage (Peak)** | 6.2 GB | **278 MB** | **95.5% Reduction in Memory Usage** |
        | **Preparation** | Extraction (38,736 files) | 46m 58s | **18m 36s** | **2.52x Faster Processing Speed** |
        | **Build Phase** | Avg. Time per Build | 2m 30s | **2m 12s** | 12.0% Reduction in Build Time |
        | **Optimization** | Total Optimization Time | 20m 03s | **17m 53s** | 10.8% Reduction due to Process Efficiency |
        | **Overall** | **Total Time** | 1h 07m 10s | **37m 10s** | **44.7% Reduction in Total Work Time** |

-   #### **🚀 Feature Enhancements & Optimizations**
    -   **Legacy Format (FSB3/4) Support:** For older files (FSB3, FSB4) that are not properly recognized by the latest FMOD API, a **hybrid parsing engine** that directly analyzes the binary header has been implemented. It automatically switches to manual analysis mode if API loading fails, recovering data and enabling **not only structure analysis but also proper playback and extraction for FSB3/4 files**.
    -   **Enhanced Details Panel (Metadata):** Improved to display not only basic audio properties but also in-depth FMOD internal metadata, such as **3D Sound settings (Min/Max distance, cone angle), Music Channel properties, Metadata Tags, and Sync Points**.
    -   **Expanded Data Export:**
        -   **Revamped Log File Header:** The header of extraction and rebuild log files now automatically records system information (OS, CPU cores) and work environment details, improving ease of troubleshooting.
        -   **Added CSV Data Fields:** When exporting to CSV, columns for the extended metadata mentioned above (3D settings, tags, etc.), as well as **PCM data length and frequency (Hz)**, are now included, enabling more precise data analysis.
    -   **Improved Optimization Search Logic:** The logic was improved to reuse successfully built files from the binary search process as the final output, eliminating unnecessary rebuild steps.
    -   **Memory Leak Prevention and Optimization:** Addressed an issue where memory would accumulate when repeatedly opening and closing the Rebuild Manager window. The logic was modified to explicitly release resources and trigger garbage collection (GC) when the window is closed.
    -   **Resolved Real-time Analyzer Screen Flickering:** To eliminate the screen flickering that occurred when drawing real-time analysis graphs (waveform, spectrum, etc.), **Double Buffering** was forcibly enabled on the panel.
    -   **High DPI Display Support:** Improved UI rendering to be sharp and clear on high-resolution displays, adapting to Windows display scaling settings.
    -   **Implemented Intelligent Audio Extraction Method:** By default, a high-speed streaming method is used for extraction. However, if a special format incompatible with streaming is detected, it automatically switches to a memory-based decoding method, ensuring both speed and compatibility.
    -   **Asynchronous Temporary File Deletion:** Instead of a simple deletion method, the program now uses a background command to clean up leftover temporary files at startup. This completely prevents program launch delays or errors caused by file lock issues.
    -   **Enhanced Multithreading Stability:** Significantly improved the internal engine's synchronization logic to prevent potential conflicts when background tasks (extraction, rebuild) run concurrently while maintaining UI responsiveness.
    -   **Icon Renewal:** The program's icon has been newly created using Google AI Studio's Gemini 2.5 Flash Image model.
</details>

<details>
<summary>v3.2.0 (2025-12-13) - GUI Only</summary>
This update focuses on significantly enhancing the <b>convenience of the rebuild system</b> and the <b>stability of the analysis logic</b>. <b>(No changes to CLI versions)</b>

-   #### **✨ New Features & Major Improvements**
    -   **Intelligent Auto-Match Feature Added:**
        -   The `Auto-Match` function in the Rebuild Manager has been completely redesigned to perform a **two-stage intelligent search**, going beyond simple name comparison.
        -   **Stage 1 (Exact Match):** Prioritizes matching cases where the internal sound name and the filename are an exact match (e.g., `sound_01` -> `sound_01.wav`).
        -   **Stage 2 (Smart Match):** If no match is found in stage 1, it performs a new search using the base name (excluding numeric suffixes) to suggest alternative files (e.g., attempts to match `sound.wav` for `sound_01`, `sound_02`).
        -   **User Confirmation Step:** After the search is complete, it presents a summary of the matched results, allowing the user to make a final selection on the scope of application, preventing unintentional file replacements.
    -   **User-centric Single-File Extraction Method Introduced:**
        -   The process has been changed from selecting a folder and having files automatically generated to using a **'Save As' dialog (SaveFileDialog)**.
        -   This allows the user to **directly specify the name and save location** for the extracted file, making the workflow much more intuitive and flexible.

-   #### **🚀 Performance & User Experience (UX) Improvements**
    -   **Enhanced FSB Analysis Logic:**
        -   **Automatically filters out 'ghost' FSB chunks** (often padding data in the FADPCM format) that have a technically valid header but no actual audio data during the analysis phase.
        -   This prevents empty or unnecessary items from appearing in the UI, reducing user confusion and improving analysis accuracy.
    -   **Rebuild Manager Progress Feedback:** When using the `Auto-Match` feature, the progress of the file search and application process is now displayed in real-time on the form's title bar (`Scanning... (X%)`), improving responsiveness during large-scale tasks.
    -   **Help Content Overhaul:** The help documentation (F1) has been completely rewritten to include descriptions and examples for the latest features, such as the detailed logic of `Auto-Match`, the `Force Loop` option, and the changes to the single-file extraction method.
</details>

<details>
<summary>v3.1.0 (2025-12-12) - GUI Only</summary>
   
This update focuses on overhauling the existing rebuild system to support **batch processing** and improving the user experience (UX) during long tasks. **(No changes to CLI versions)**

-   #### **✨ New Features & Major Improvements**
    -   **Comprehensive Rebuild Manager Introduced:**
        -   Added a new manager window that replaces the previous single-file replacement popup.
        -   **Batch Rebuild Support:** You can now replace multiple sounds with different files at once using a data grid view.
        -   **Auto-Matching Feature:** Added a function that greatly speeds up work by allowing you to specify a folder, after which the program automatically finds and matches files that correspond to the internal sound names.
        -   **Real-time Validation:** Compares the duration of the replacement audio file with the original in real-time and immediately displays the status if it is too long ([LONG]), too short ([SHORT]), or has an error ([ERR]).
        -   **Dynamic Warning System:** Dynamically displays potential issues (event timeline errors, broken loops, etc.) and their solutions in a warning panel based on file length, helping users prevent mistakes.

-   #### **🚀 Performance & User Experience (UX) Improvements**
    -   **Granular Progress Display:** Beyond a simple percentage, the progress display has been improved to show **detailed processing steps for each file in real-time** (e.g., `Parsing FSB chunk 3/5`), significantly enhancing responsiveness during large-scale operations.
    -   **Automatic Temp File Cleanup:** The program now automatically cleans up temporary files left from abnormally terminated sessions upon startup, improving system stability.
    -   **Flexible Architecture Support (AnyCPU):** The build has been changed from x86 to **AnyCPU** to support both 32-bit and 64-bit environments. The program's actual operating mode is automatically determined by the architecture (x86/x64) of the accompanying FMOD libraries (e.g., `fmod.dll`).

-   #### **🛠️ Internal Structure & Stability Enhancements**
    -   **Simplified Timer Logic:** Consolidated the timers for UI updates and FMOD engine processing into one, reducing complex inter-thread calls and improving code stability.
    -   **Code Refactoring:** Refactored the internal code of several classes, including `AudioAnalyzerForm` and `IndexToolForm`, to improve readability and maintainability.
    -   **Improved Log System Flexibility:** Enhanced the internal structure of the `LogWriter` class to make it easier to record logs in various formats.
</details>

<details>
<summary>v3.0.0 (2025-12-09) - GUI Only</summary>
   
The v3.0.0 update focuses on adding key new features and significantly improving the internal code structure. **(No changes to CLI versions)**

-   #### **✨ New Features**
    -   **Audio Rebuild & Repacking System:**
        -   Added functionality to replace specific audio in `.bank` or `.fsb` files with user-provided audio files (WAV, MP3, etc.).
        -   Uses the official FMOD tool `fsbankcl.exe` to generate FSB files compatible with the original.
        -   **Binary Search Algorithm:** Automatically finds the optimal compression quality (Vorbis) that fits within the original data size limit, preventing file corruption.
        -   (Note) Applies **Zero-Padding** automatically if the new file is smaller, perfectly maintaining the original file structure.
    -   **Real-time Audio Analyzer:**
        -   Added a tool to analyze playing sounds in detail. (Tools menu)
        -   **Visualizations:** Displays Waveform, Spectrum, Spectrogram, Vectorscope, and Oscilloscope in real-time.
        -   **Channel Metering:** Provides detailed statistics per channel, including RMS/Peak levels, Clipping counter, and DC Offset.
        -   **Loudness Analysis:** Measures Integrated/Short-term/Momentary LUFS and True Peak (dBTP) based on major broadcast standards (e.g., EBU R 128).

-   #### **🚀 Convenience Improvements**
    -   **Extraction Path Options:** Added options to choose extraction location: 'Same as original file', 'Custom fixed path', or 'Ask every time'.
    -   **Audio Length Validation:** Added a warning feature during rebuild if the replacement audio is longer than the original, which could cause playback errors (cutting off, loop breaking) in-game. Provides an option to **force save as a standalone file (.fsb)** if size is exceeded.
    -   **Context Menu Improvements:** Reorganized the right-click menu to show only relevant options (Extract, Rebuild, Copy GUID, etc.) based on the selected item type.

-   #### **🛠️ Internal Structure Improvements**
    -   **Async/Await Implementation:** Converted time-consuming I/O operations like file loading, extraction, and rebuilding to asynchronous methods, preventing UI freezes during large tasks.
    -   **Code Modularity:** Separated related UI logic into distinct forms (`IndexToolForm`, etc.) and applied polymorphism to the `NodeData` class to improve code structure for future feature additions and maintenance.
    -   **Timer Logic Update:** Switched to a high-precision background timer (`System.Threading.Timer`) to optimize FMOD engine updates and UI refreshing, reducing system load.

-   #### **⚡ Performance & Stability**
    -   **Low-level Binary Parsing Introduction:** Modified to read FSB headers directly instead of relying solely on the FMOD API, ensuring more accurate audio data offsets and lengths for certain compression formats.
    -   **Error Handling & Logging Improvements:** Improved exception handling to automatically generate detailed error logs with stack traces. The logging for extraction and rebuild processes is now more systematic. (Upon error, a **detailed error log file is automatically created, regardless of the Verbose option**.)
</details>

<details>
<summary>v2.1.0 (2025-11-26) - GUI Only</summary>
   
Reflecting user requests and feedback, features have been added to **maximize the efficiency of managing large numbers of audio files**. **(No changes to CLI versions)**

-   #### **🔧 Index Tools**
    -   **Sub-Sound Index Support:** You can now see the internal index number of each audio file in the file list.
    -   **Range Selection:** Without needing to check manually one by one, you can select (Check) hundreds of files at once using range input like `100-200` or comma separation like `10, 20`.
    -   **Jump to Index:** Entering a specific number (Sub-Sound Index) will scroll to and focus on that audio file immediately.
    -   **Smart Input Detection:** If the input contains symbols like `,` or `-`, it automatically switches to **Select Range** mode; if only numbers are entered, it switches to **Jump to Index** mode, reducing unnecessary clicks.

-   #### **🔎 Search Enhancements**
    -   **Open File Location:** Right-clicking an item in the search result list and selecting `Open File Location` switches to the Tree View, expands the path to the actual file, and highlights it.
    -   **Consistent Menu UI:** The context menu in search results has been reorganized to match the main Tree View (Extract, Copy, etc.) for a unified User Experience (UX).

-   #### **🛠 Other Improvements**
    -   **Improved Safety:** Enhanced exception handling to display guidance messages when attempting invalid operations on empty containers or parent nodes without audio files.
    -   **Help Updated:** Descriptions for new features (Index Tools, Context Menu) have been added to the Help (F1).
</details>

<details>
<summary>v2.0.0 (2025-11-25) - GUI Only</summary>
The GUI version has been revamped from a simple 'extractor' to a comprehensive <b>'FMOD Audio Analysis Tool'</b>. <b>(No changes to CLI versions)</b><BR><BR>

-   #### **🖥️ Interface and Experience**
    -   **Structure Explorer Introduced**: Replaced the flat list view with a tree view interface that perfectly visualizes the internal hierarchy of FMOD Banks.
    -   **Integrated Main Window**: Integrated detailed information (formerly separate Details Form) into the right panel of the main window for simultaneous navigation and information viewing.
    -   **Icon System**: Applied specific icons for files, folders, events, parameters, and audio nodes to improve visibility.
    -   **Enhanced Status Bar**: Displays the currently processing filename, overall progress, elapsed time, and volume status in real-time.

-   #### **🔊 Audio Playback and Control**
    -   **In-App Player**: Preview sounds directly via the FMOD engine without extraction.
    -   **Playback Control**: Supports Play/Pause/Stop buttons and seeking via a Seek Bar.
    -   **Loop Support**: Test loop behavior using the `Force Loop` option if loop points exist in the source file.
    -   **Auto-Play**: Automatically plays audio upon clicking an item when `Auto-Play on Select` is enabled.

-   #### **💾 Data Processing and Extraction**
    -   **Strings Bank Support**: Added mapping logic to restore obfuscated GUIDs to actual event names by loading `.strings.bank` files. (Supports manual load menu).
    -   **CSV Export**: Added functionality to save detailed info (file list, path, format, length, GUID, etc.) as Excel-compatible CSV files.
    -   **Enhanced Selective Extraction**: Extract only files selected via checkboxes or extract only search results.

-   #### **⚡ Performance and Optimization**
    -   **Parallel Loading System**: Applied `Parallel.ForEach` multi-threading for folder loading to drastically reduce analysis time for thousands of files.
    -   **Search Optimization**: Improved response speed for search input.
    -   **Memory Leak Prevention**: Strengthened the cleanup process to forcibly release FMOD system resources and clear temporary resources upon program exit (`OnFormClosing`).
    -   **FMOD Studio API Integration**: Upgraded the engine to use Studio API alongside the Core API to analyze event structures in Bank files.

-   #### **⌨️ Convenience Features**
    -   **Shortcuts Added**: `Ctrl+O`(Open File), `Ctrl+Shift+O`(Open Folder), `Ctrl+E`(Extract Checked), `Ctrl+Shift+E`(Extract All), `Ctrl+Shift+C`(Export CSV), `Ctrl+F`(Search), `F1`(Help).
    -   **Context Menu**: Right-click tree nodes to access Play, Stop, Extract, and Copy Name/Path/GUID options.

</details>

<details>
<summary>v1.1.0 (2025-11-18)</summary>
This update focused on preventing data loss during file extraction and significantly improving the organization of extracted files.

-   #### **✨ New Features**
    -   **FMOD Tag-based Auto Folder Generation**: Reads "language" tags included in FMOD sound files to automatically create sub-folders matching language codes (e.g., 'EN', 'JP') and saves files there. This allows for more systematic management of multi-language audio.
-   #### **🛠️ Improvements and Fixes**
    -   **File Overwrite Prevention**: Previously, if multiple sub-sounds had the same name within a single FSB/BANK file, files would be overwritten, causing data loss. Now, numeric suffixes like `_1`, `2` are automatically appended to ensure all sounds are safely extracted with unique filenames.
    -   **Extraction Logic Refactoring**: Refactored filename generation and path handling logic to increase stability and robustly support new features (tag-based folder creation, overwrite prevention).
</details>

<details>
<summary>v1.0.0 (2025-02-19)</summary>
   
-   #### **Misc**
    -   Initial release of `FSB/BANK Extractor`.

</details>
</details>

<BR>

## 💾 Download <BR>
**⚠️ To comply with copyright and licensing policies, this repository and distribution files do not contain FMOD API source code or binary files.** <BR> <BR>
To **Develop (Dev)** or **Use (Build)** the program, you must manually copy the necessary files to the appropriate folders by referring to the table below. <BR>

| Program                                | URL                                                | Requirement | Note                                                                                           |
|----------------------------------------|----------------------------------------------------|----------|------------------------------------------------------------------------------------------------|
| `.NET Framework 4.8`             | [Download](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48)   | Optional | ◼ (Install on error) GUI Usage |
| `Visual Studio 2022 (v143)`            | [Download](https://visualstudio.microsoft.com/)   | Optional | ◼ (For Developers) Solution/Project Build |
| `FMOD Engine API`             | [Download](https://www.fmod.com/download#fmodengine)   | **Required** | ◼ (Common) FMOD SDK 'api' folder and library files ('fmod.dll', etc.) are required for source build and program execution. |

<BR>

**[ FMOD File Placement Table ]**
- **FMOD API Download Path:** `C:\Program Files (x86)\FMOD SoundSystem\FMOD Studio API Windows` (Default)
- **O Mark:** Indicates that the user must manually copy the file for the environment to work properly.
- **Architecture Selection (GUI v3.1.0 and later):** `CS_GUI` v3.1.0 and later is built for **AnyCPU**, supporting both 32-bit and 64-bit environments.
  - The program's operating mode is automatically determined by the architecture of the FMOD libraries (`.dll`) that the user copies.
  - **The table below is based on x64 (64-bit)**, and **to run in 32-bit mode, you must use the `.dll` files from the `api\...\lib\x86` folder**.

| Filename | Source Path (Based on FMOD Install Folder) | `CS` | `CS_GUI` | `CS_GUI (Build / Release)` |
|---|---|:---:|:---:|:---:|
| **fmod.cs** | `api\core\inc` | O | O | |
| **fmod_dsp.cs** | `api\core\inc` | O | O | |
| **fmod_errors.cs** | `api\core\inc` | O | O | |
| **fmod_studio.cs** | `api\studio\inc` | | O | |
| **fmod.dll** | `api\core\lib\x64` | O | O | O |
| **fmodL.dll** | `api\core\lib\x64` | O | | |
| **fmodstudio.dll** | `api\studio\lib\x64` | | O | O |
| **fsbankcl.exe** | `bin` | | O | O |
| **libfsbvorbis64.dll** | `bin` | | O | O |
| **opus.dll** | `bin` | | O | O |
| **Qt6Core.dll** | `bin` | | O | O |
| **Qt6Gui.dll** | `bin` | | O | O |
| **Qt6Network.dll** | `bin` | | O | O |
| **Qt6Widgets.dll** | `bin` | | O | O |

<BR>

**[ 1. Development Environment Folder Structure Example (Project) ]** <BR>
This is the folder structure when configuring the `FSB_BANK_Extractor_Rebuilder_CS_GUI` project folder for modifying source code or building.

```text
FSB_BANK_Extractor_Rebuilder_CS_GUI/
│
├─ App.config
├─ packages.config
│
├─ # Project Code Folder
├─ src/
│   └─ fmod_cs/
│       ├─ fmod.cs
│       ├─ fmod_dsp.cs
│       ├─ fmod_errors.cs
│       └─ fmod_studio.cs
│
├─ 02fb9213-26ba-4ab3-83ed-a31c0ca34a49 (Edit).ico
│
├─ LICENSES/
│   ├─ FMOD_LICENSE.TXT
│   ├─ LIBATRAC9_LICENSE.txt
│   ├─ LIBCELT-0061_LICENSE.txt
│   ├─ LIBCELT-0110_LICENSE.txt
│   ├─ TWOLAME_LICENSE.txt
│   ├─ LAME_LICENSE.txt
│   ├─ LIBVORBIS_LICENSE.txt
│   ├─ LIBOGG_LICENSE.txt
│   ├─ OPUS_LICENSE.txt
│   ├─ NEWTONSOFT_JSON_LICENSE.txt
│   ├─ FFMPEG_XMA_LICENSE.txt
│   ├─ FSBEXT_LICENSE.txt
│   ├─ FFMPEG_EXE_LICENSE.txt
│   ├─ FMOD5SHARP_LICENSE.txt
│   ├─ QT_LICENSE.txt
│   ├─ VGAUDIO_LICENSE.txt
│   ├─ VGMSTREAM_LICENSE.txt
│   └─ XMA2_RS_LICENSE.txt
│
└─ runtime/
    ├─ celt/
    │   ├─ x86/
    │   └─ x64/
    ├─ fmod/
    │   ├─ native/
    │   │   ├─ x86/
    │   │   └─ x64/
    │   └─ fsbank/
    ├─ mp2/
    │   ├─ x86/
    │   └─ x64/
    ├─ mp3/
    │   ├─ x86/
    │   └─ x64/
    └─ vorbis/
        ├─ x86/
        └─ x64/
```

<BR>

**[ 2. Execution Environment Folder Structure Example (Build / Release) ]** <BR>
This is the folder structure when downloading and actually using the program (after unzipping).
Users must manually obtain and place the `dll` and `exe` files listed below.

```text
(User Defined Folder)/
│
├─ FSB_BANK_Extractor_Rebuilder_CS_GUI.exe
├─ README.txt
├─ Newtonsoft.Json.dll
│
├─ LICENSES/
│   ├─ FMOD_LICENSE.TXT
│   ├─ LIBATRAC9_LICENSE.txt
│   ├─ LIBCELT-0061_LICENSE.txt
│   ├─ LIBCELT-0110_LICENSE.txt
│   ├─ TWOLAME_LICENSE.txt
│   ├─ LAME_LICENSE.txt
│   ├─ LIBVORBIS_LICENSE.txt
│   ├─ LIBOGG_LICENSE.txt
│   ├─ OPUS_LICENSE.txt
│   ├─ NEWTONSOFT_JSON_LICENSE.txt
│   ├─ FFMPEG_XMA_LICENSE.txt
│   ├─ FSBEXT_LICENSE.txt
│   ├─ FFMPEG_EXE_LICENSE.txt
│   ├─ FMOD5SHARP_LICENSE.txt
│   ├─ QT_LICENSE.txt
│   ├─ VGAUDIO_LICENSE.txt
│   ├─ VGMSTREAM_LICENSE.txt
│   └─ XMA2_RS_LICENSE.txt
│
└─ runtime/
    ├─ celt/
    │   ├─ x86/
    │   └─ x64/
    ├─ fmod/
    │   ├─ native/
    │   │   ├─ x86/    <-- (Copy from FMOD Engine Install Folder)
    │   │   └─ x64/    <-- (Copy from FMOD Engine Install Folder)
    │   └─ fsbank/     <-- (Copy from the 'bin' folder of FMOD Engine)
    ├─ mp2/
    │   ├─ x86/
    │   └─ x64/
    ├─ mp3/
    │   ├─ x86/
    │   └─ x64/
    └─ vorbis/
        ├─ x86/
        └─ x64/
```

<BR>

## 🛠️ Development Environment

**[ Common ]**
1. **OS: Windows 10 Pro 22H2 (x64)** <BR>
2. **IDE: Visual Studio 2022 (v143)** <BR> <BR>

**[ C++ CLI and C# CLI Versions ]**
- **API: FMOD Engine (v2.03.06)** <BR>
- Desktop development with C++ workload required <BR>
- C++ Compiler set to ISO C++17 Standard <BR>
- .NET desktop development workload required <BR>
- Windows SDK Version 10.0 (Latest installed version) <BR> <BR>

**[ C# GUI Version ]**
- **API: FMOD Engine (v2.03.11)**
- **Required NuGet Packages:**
  - **Newtonsoft.Json:** This project uses the Newtonsoft.Json package. It is **automatically installed** when building the solution for the first time in Visual Studio.
  - If a build error occurs, right-click the solution in **Solution Explorer** and select **'Restore NuGet Packages'**, or use `Update-Package -reinstall` in the **Package Manager Console**.
- .NET desktop development workload required
- C# Compiler targeted for .NET Framework 4.8

<BR>

## ⏩ Usage

**[ ===== FSB_BANK_Extractor_CLI (C++ and C# CLI Versions) ===== ]**

![Capture_2025_02_19_13_50_51_945](https://github.com/user-attachments/assets/a6eca308-23af-4068-ac3a-75543cc6411f) <BR> <BR>

**1. Run Command Prompt (cmd.exe) or PowerShell.** <BR> <BR>

**2. Navigate to the directory where the program is located.** <BR>  Use the `cd <program_file_path>` command (e.g., `cd D:\tools\FSB_BANK_Extractor`) <BR> <BR>

**3. Execute the program by entering the following command**: <BR>

   - **Basic Usage**: `program.exe <audio_file_path>` <BR>
   
   - **Usage with Options**: `program.exe <audio_file_path> [Options]` <BR>
   
       - **※ `program.exe` refers to the C++ CLI exe file or C# CLI exe file.** <BR>
           - C++ Version: `FSB_BANK_Extractor_CPP_CLI.exe` <BR>
           - C# Version: `FSB_BANK_Extractor_CS_CLI.exe` <BR> <BR>

   - `<audio_file_path>`: **Required**, Enter the path of the FSB or Bank file to process. <BR>
     You must enter the **path to the FSB or Bank file**. <BR>
     (Example: `C:\sounds\music.fsb` or `audio.bank`) <BR> <BR>

   - `[Options]`: **Optional**, You can selectively use the following options as needed. Each option is added after `<audio_file_path>`, separated by spaces. <BR>
     - `-res`: **Saves WAV files in the same folder as the FSB/Bank file.** (Default option; behaves like `-res` if omitted) <BR>
       **Usage Example**: `program.exe audio.fsb -res` (`-res` can be omitted, same as `program.exe audio.fsb`) <BR>

     - `-exe`: **Saves WAV files in the same folder as the program executable.** <BR>
       **Usage Example**: `program.exe sounds.fsb -exe` <BR>

     - `-o <output_directory>`: **Saves WAV files in a user-specified folder.** You must enter the path for the folder to save WAV files in `<output_directory>`. <BR>
       **Usage Example (Absolute Path)**: `program.exe voices.bank -o "C:\output\audio"` <BR>
       **Usage Example (Relative Path)**: `program.exe effects.fsb -o "output_wav"` <BR>

     - `-v`: **Enables Verbose Logging.** <BR>
       **Usage Example**: `program.exe music.bank -v` <BR> <BR>

   - **[ 💡 Tips ]**
     - **Default Option**: If you run `program.exe <audio_file_path>` without options, the `-res` option is applied. <BR>
     - **Select Only One Output Folder Option**: The `-res`, `-exe`, and `-o <output_directory>` options **cannot be used simultaneously**. <BR>
     - **Combine with Verbose Logging**: The `-v` option **can be used together** with output folder options. <BR>
     - **-h or -help Option**: Enter `program.exe -h` or `program.exe -help` to view help. <BR> <BR> <BR>



**[ ===== FSB_BANK_Extractor_CS_GUI (C# GUI Version) ===== ]**

<img width="786" height="593" src="https://github.com/user-attachments/assets/9c59c5de-16d5-4200-8225-c0706417b5e3" /> <BR> <BR>

**1. Run the `FSB_BANK_Extractor_CS_GUI.exe` file.** <BR> <BR>

**2. GUI Operation**:

   - **Loading Files and Folders**:
      - Click **`File` > `Open File...`** or **`Open Folder...`** in the top menu to load files.
      - Alternatively, **Drag and Drop** FSB/Bank files from Windows Explorer onto the program window.
      - **[ 💡 Note ]** If filenames appear as encrypted GUIDs, load a `.strings.bank` file along with them, or use the **`File` > `Load Strings Bank (Manual)...`** menu. <BR> <BR>

   - **Navigation and Preview**:
      - **Structure Explorer**: Check the internal actual hierarchy (Events, Buses, Audio) of the Bank in the left Tree View.
      - **Search Filter**: Enter text in the top **`Search`** bar to filter the list and show only matching items. Right-clicking an item in the search results and selecting **`Open File Location`** moves to the original location in the Tree View, and allows for **immediate extraction or rebuilding**.
      - **Index Tools**: Right-click an FSB/Bank node and run **`Index Tools...`** to jump to a specific index number (`Jump to Index`) or check multiple items at once by specifying a range (`Select Indices`, e.g., `100-200, 305`).
      - **Details**: Click an item to view real-time information such as format, channels, and loop points in the right **Details** panel.
      - **Audio Playback**: Use the `Play(▶)`, `Stop(■)` buttons, seek bar, volume slider, and `Force Loop` checkbox in the bottom panel to verify sounds before extraction. If `Auto-Play` is checked, audio plays automatically upon selection.
      - **Data Copy**: **Right-click** items in the Tree View or Search Results to easily copy the Name (`Copy Name`), Full Path (`Copy Path`), or GUID (`Copy GUID`) to the clipboard.
      - **Tree View Control**: Right-click anywhere and use **`Expand All`** or **`Collapse All`** to open or close all folders at once. <BR> <BR>
   
   - **Audio Rebuild (Replace)**:
      - <img width="706" height="513" alt="image" src="https://github.com/user-attachments/assets/8dc12705-edf4-422e-9481-8fde6862e22b" />
      - **Open Rebuild Manager**: **Right-click** the audio file you want to replace, or the FSB/Bank container holding multiple audio files, and select the **`Rebuild Manager...`** menu.
      - **Replace Files and Specify Options**:
         - **Manual Replacement:** Click the `Edit` button for each item to individually select the replacement audio file (WAV, MP3, etc.).
         - **Intelligent Auto-Matching:** Click the **`Auto-Match from Folder`** button in `Batch Tools`. When you specify a folder, the program performs a **two-stage search (Exact Matches, Smart Matches)** to find and suggest matching files for replacement all at once.
         - Select the **compression format** (Vorbis, FADPCM, PCM) and press the **`START BUILD`** button.
      - **Auto-Optimization (Vorbis Only)**: The program **automatically optimizes** the compression quality to fit within the original file's data size, ensuring the audio is replaced safely without corrupting the file structure, and saves it as a new file.
      - **Real-time Validation**: If the length of a replacement file differs from the original, the Status column ([LONG], [SHORT]) and the top warning panel will immediately notify you of potential issues. <BR> <BR>

   - **File Extraction**:
      - **Batch Extraction**:
        - **Set Extraction Path**: In the combo box at the bottom right of the main screen, select the default save location for extracted files: 'Same as source file', 'Custom path', or 'Ask every time'.
        - **Selective Extraction**: Check the **checkboxes** for the desired items in the **Structure Explorer** (Tree View) or the **Search Result List**. Then click **`File` > `Extract Checked...`** and specify a folder to save to. (Shortcut: `Ctrl + E`)
        - **Extract All**: Click **`File` > `Extract All...`** to extract all currently loaded items at once. (Shortcut: `Ctrl + Shift + E`)
      - **Single Extraction**:
        - **Right-click** the specific audio item you want to extract and select the **`Extract This Item...`** menu.
        - When the **'Save As'** dialog appears, you can specify your desired location and filename to save the file. <BR> <BR>

   - **Analysis Tools & Other Options**:
      - **Real-time Audio Analyzer**:
         - <img width="706" height="513" alt="image" src="https://github.com/user-attachments/assets/4babe119-b563-41a8-a603-2657c9d3eeef" />
         - Click **`Tools` > `Audio Analyzer...`** in the top menu to open the analysis window. You can check professional data such as Waveform, FFT Spectrum, **LUFS**, and **True Peak (dBTP)** in real-time during playback.
      - **CSV Export**: Save the file list as an Excel-compatible file via **`File` > `Export List to CSV...`**. (Shortcut: `Ctrl + Shift + C`)
      - **Verbose Logging**: Enable the **`Verbose Log`** checkbox at the bottom to save detailed logs of the extraction or rebuild process to a file.
      - **Help & Info**: Check the full feature description and version information via the **`Help`** (F1) or **`About`** menus. <BR>

<BR>

## ⚖️ License

### 1. This Project

- **Project code (GPL-3.0):**
  - Unless otherwise noted, the C#/C++ code, build scripts, and documentation are licensed under the **GNU General Public License v3.0** (root `LICENSE`).
  - Third-party code and libraries are listed in **3. Third-Party Libraries and Tools** below.

- **Icon:**
  - Generated with **Gemini 2.5 Flash Image** (Google AI Studio); this provenance is documented and cannot be re-verified from the repository files alone.
  - Included in the project UI and distribution; no third-party icon assets are used.
  - The icon is treated separately from the GPL-3.0 project code license.

### 2. FMOD

- **Scope:** This project includes **FMOD Engine** from Firelight Technologies Pty Ltd. and is subject to the **FMOD EULA**. Full text: `LICENSES/FMOD_LICENSE.TXT`.
  - `runtime/fmod/native/x86/fmod.dll`, `fmodstudio.dll`
  - `runtime/fmod/native/x64/fmod.dll`, `fmodstudio.dll`
  - `runtime/fmod/fsbank/fsbankcl.exe` and FMOD-provided FSBank files
  - `src/fmod_cs/fmod.cs`, `fmod_dsp.cs`, `fmod_errors.cs`, `fmod_studio.cs` (FMOD C# wrappers)

- **Key terms:**
  - **Distributions that include FMOD components** are distributed for **non-commercial use**. The project code itself is GPL-3.0; with FMOD removed, the GPL-3.0 terms apply except where third-party licenses are noted. The FMOD EULA also contains a **limited commercial use** option subject to development budget/revenue thresholds; review the EULA before any commercial use.
  - Attribution to "FMOD" and "Firelight Technologies Pty Ltd." is required.
  - Redistribution of FMOD binaries is limited to the scope permitted by the FMOD EULA.
  - The C# wrappers in `src/fmod_cs/` are FMOD SDK source. FMOD EULA 1.3(iii) restricts distribution of SDK files except runtime libraries. Review this before redistributing the source tree. Release archives exclude them via `.gitattributes` `export-ignore`.

- **FSBank third-party components:** The FSBank bundle includes Qt 6.5.3 (LGPLv3), Ogg Vorbis (BSD 3-Clause), and Opus (BSD 3-Clause). These are governed by their own licenses, not the FMOD EULA. See **3. Third-Party Libraries and Tools** and the files under `LICENSES/` for details.

### 3. Third-Party Libraries and Tools

- **Third-party code included in the project**

    | Component | License | License file |
    | :--- | :--- | :--- |
    | LibAtrac9 | MIT | `LICENSES/LIBATRAC9_LICENSE.txt` |
    | FFmpeg XMA code | LGPL-2.1-or-later | `LICENSES/FFMPEG_XMA_LICENSE.txt` |
    | fsbext ported files | GPL-2.0-or-later | `LICENSES/FSBEXT_LICENSE.txt` |

- **Included at runtime**

    | Component | License | License file |
    | :--- | :--- | :--- |
    | libcelt 0.6.1 | BSD 3-Clause | `LICENSES/LIBCELT-0061_LICENSE.txt` |
    | libcelt 0.11.0 | BSD 2-Clause | `LICENSES/LIBCELT-0110_LICENSE.txt` |
    | TwoLAME | LGPL-2.1 | `LICENSES/TWOLAME_LICENSE.txt` |
    | LAME 3.100 | LGPL (distributed file is the LGPL-2.0 text) | `LICENSES/LAME_LICENSE.txt` |
    | libvorbis | BSD 3-Clause | `LICENSES/LIBVORBIS_LICENSE.txt` |
    | libogg | BSD 3-Clause | `LICENSES/LIBOGG_LICENSE.txt` |
    | Opus (FSBank) | BSD 3-Clause | `LICENSES/OPUS_LICENSE.txt` |
    | Qt 6.5.3 (FSBank) | LGPLv3 | `LICENSES/QT_LICENSE.txt` (Qt notice also in `LICENSES/FMOD_LICENSE.TXT`) |
    | Newtonsoft.Json 13.0.4 | MIT | `LICENSES/NEWTONSOFT_JSON_LICENSE.txt` |
    | FFmpeg `ffmpeg.exe` (optional) | GPLv3 (gyan.dev 7.1.1 essentials build) | `LICENSES/FFMPEG_EXE_LICENSE.txt`, source URL in `ffmpeg/README.txt` |

- **Source/reference only**

    - **xma2-rs** — **LGPL-2.1-or-later**. Used only as a translation reference; source is not included. `LICENSES/XMA2_RS_LICENSE.txt`.
    - **vgmstream** — **ISC**. Used as a reference for FSB/FSB5, DSP, VAG, CELT, IMA, AT9, and XMA decoding; source is not included. `LICENSES/VGMSTREAM_LICENSE.txt`.
    - **VGAudio, Fmod5Sharp** — **MIT**. Used only for validation/cross-checking; code is not included. `LICENSES/VGAUDIO_LICENSE.txt`, `LICENSES/FMOD5SHARP_LICENSE.txt`.
    - **FMOD Ex 4.44.64 legacy tools** — **FMOD EULA**. Used only as format references; not included in the distribution. `LICENSES/FMOD_LICENSE.TXT`.
    - **QuickBMS, FMODSoundBankEditor, Sound Modding** — rebuild methodology references only; code is not included.

- **Distribution notes**

    - Include the `LICENSES/` folder with the distribution.
    - **LGPL components (TwoLAME, LAME, Qt):** include the license text and the corresponding source/source-offer information.
    - **BSD/MIT components:** retain the copyright notice and license text.
    - **FMOD:** comply with the non-commercial distribution terms and the "FMOD" / "Firelight Technologies Pty Ltd." attribution.
    - **FFmpeg `ffmpeg.exe`:** if distributed, include the GPLv3 terms and the source information in `ffmpeg/README.txt`.
    - **x86/x64 layout:** each build uses the matching architecture DLLs under `runtime/`.

<BR>

## 👏 Special Thanks To & References

-   **[FMOD FSB files extractor (through their API)](https://zenhax.com/viewtopic.php@t=1901.html)**
    -   The `fsb_aud_extr.exe` created by **id-daemon** on the zenhax.com forum was a crucial reference that provided the core idea for this tool.
-   **[fsbext by Luigi Auriemma](https://aluigi.altervista.org/)** ([GitHub Mirror](https://github.com/gdawg/fsbext))
    -   The Legacy FSB format (FSB3/4) parsing and fallback decoding logic used in this project was re-implemented in C# by referencing the source code of `fsbext` v0.3.5 by **Luigi Auriemma**.
-   **[Redelax](https://github.com/Redelax)**
    -   Reported the issue where data was overwritten and lost when filenames were duplicated. Thanks to this, we were able to improve the program to be more stable.
-   **[TigerShota](https://github.com/TigerShota)**
    -   Suggested range selection based on Sub-Sound Index, the ability to jump directly to an index, and the feature to open file locations from search results.
-   **[immortalx74](https://github.com/immortalx74)**
    -   Suggested the necessity of multi-selection for bulk file processing. We referred to this feedback to implement the Sub-Sound Index range selection feature.
    -   Suggested the core principle of the Rebuild feature for replacing audio data. The idea that "the replacement sound must be the same size or smaller than the original, and replaced at the binary level while maintaining the original index" provided the decisive basis for implementing the current stable Rebuild system.
-   **[ValtteriB77](https://github.com/ValtteriB77)**
    -   Shared a real-world modding case requiring the replacement of hundreds of files at once, highlighting the inefficiency of the single-file replacement method and suggesting the need for a batch rebuild feature. This feedback was a key motivation for implementing the current `Rebuild Manager`.
    -   Provided in-depth feedback on the completed `Auto-Match` feature based on a modding case for 'AC Rally'. They suggested the need for more advanced matching logic beyond simple name comparison, such as the ability to replace multiple versions of a sound (`_1`, `_2`, etc.) with a single file or to flexibly find files by matching only part of a name. This proposal has become a crucial roadmap for intelligently enhancing the `Auto-Match` feature in the future.
-   **[BekinTech](https://github.com/BekinTech)**
    -   They reported an extraction slowdown issue with a large FSB file containing 19,597 audio tracks, providing a specific case study and a crucial sample file for analysis. Thanks to their contribution, I was able to pinpoint the exact bottleneck where repeated application of WAV header standardization logic was causing severe performance degradation. This workflow has since been optimized, ensuring stable extraction speeds even for very large files.
