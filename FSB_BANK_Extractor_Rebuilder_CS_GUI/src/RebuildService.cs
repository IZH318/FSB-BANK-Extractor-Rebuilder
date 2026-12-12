/**
 * @file RebuildService.cs
 * @brief Provides core logic for rebuilding FMOD Sound Bank (.fsb) containers.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This service class orchestrates the entire FSB rebuilding process. It manages a temporary
 * workspace, extracts original audio data, replaces specified files, and integrates with the
 * external 'fsbankcl.exe' tool to generate a new FSB file.
 *
 * Key Features:
 *  - Comprehensive Logging: Records all operational steps (Prepare, Extract, Build, Patch) to the log file.
 *  - Memory Optimization: Uses stream-based processing to handle large files (GB+) without high RAM usage.
 *  - Multi-FSB Support: Correctly handles .bank files containing multiple concatenated FSB containers.
 *  - Binary Search: Optimizes Vorbis quality by finding the best value that fits within the original file size.
 *  - Parallel Processing: Utilizes multi-threading with oversubscription to maximize CPU and Disk I/O usage.
 *  - Process Management: Tracks and manages the external fsbankcl.exe process lifecycle.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API, Newtonsoft.Json
 *  - Last Update: 2026-12-12
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using FMOD; // Core API
using Newtonsoft.Json; // Required for manifest generation.

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Provides services for rebuilding FSB containers and managing external build tools.
    /// </summary>
    public partial class RebuildService
    {
        #region 1. Constants and Fields

        // File and Directory Names.
        private const string AUDIO_SOURCE_FOLDER_NAME = "AudioSource";
        private const string SOURCE_FSB_FILE_NAME = "source.fsb";
        private const string REBUILT_FSB_FILE_NAME = "rebuilt.fsb";
        private const string MANIFEST_FILE_NAME = "manifest.json";
        private const string BUILD_LIST_FILE_NAME = "buildlist.txt";
        private const string EXTENSION_TEMP = ".tmp";
        private const string EXTENSION_GOOD = ".good";
        private const string EXTENSION_WAV = ".wav";

        // Configuration Constants.
        /// <summary>
        /// Multiplier for thread allocation to allow oversubscription in I/O bound tasks.
        /// </summary>
        private const int THREAD_MULTIPLIER = 4;

        /// <summary>
        /// Maximum number of iterations for the binary search quality optimization.
        /// </summary>
        private const int BINARY_SEARCH_MAX_ATTEMPTS = 8;

        /// <summary>
        /// Minimum interval in milliseconds between UI progress updates to prevent freezing.
        /// </summary>
        private const long UI_THROTTLE_INTERVAL_MS = 33;

        /// <summary>
        /// Maximum time in milliseconds to wait for a killed child process to actually exit, both during shutdown and after a cancellation kill.
        /// </summary>
        private const int KILL_WAIT_TIMEOUT_MS = 1000;

        // Audio Processing Constants.
        private const int MAX_NAME_LENGTH = 256;
        private const int MIN_SAMPLE_RATE = 100;
        private const float DEFAULT_SAMPLE_RATE = 44100f;
        private const int DEFAULT_BIT_DEPTH = 16;

        // Progress Calculation Weights & Offsets.
        private const double PROGRESS_WEIGHT_PREPARE = 0.30;
        private const double PROGRESS_WEIGHT_BUILD = 0.60;
        private const int PROGRESS_OFFSET_BUILD = 30;
        private const int PROGRESS_OFFSET_PATCH = 95;
        private const int PROGRESS_OFFSET_CLEANUP = 99;

        // Fsbankcl.exe argument strings.
        private const string FSBANKCL_FORMAT_VORBIS = "vorbis";
        private const string FSBANKCL_FORMAT_FADPCM = "fadpcm";
        private const string FSBANKCL_FORMAT_PCM = "pcm";
        private const string FSBANKCL_FORMAT_OPUS = "opus";
        private const string FSBANKCL_QUALITY_PREFIX = "-q ";
        private const string FSBANKCL_CACHE_PREFIX = "-cache_dir ";

        // Status and Log Messages.
        private const string LOG_STATUS_PREFIX = "[STATUS] ";
        private const string LOG_KILL_PREFIX = "[KILL] ";
        private const string PHASE_PREPARING = "[1/4 PREPARING]";
        private const string PHASE_BUILDING = "[2/4 BUILDING]";
        private const string PHASE_PATCHING = "[3/4 PATCHING]";
        private const string PHASE_CLEANUP = "[4/4 CLEANUP]";
        private const string MSG_WORKSPACE_INIT = "Creating temporary workspace...";
        private const string MSG_REPLACING_FILES_FORMAT = "Replacing {0} audio files in workspace...";
        private const string MSG_REUSING_FILE = "[SKIPPED] Reusing previously built file.";
        private const string MSG_PATCHING_FILE = "Writing new FSB data into the final file...";
        private const string MSG_FINALIZING = "Finalizing operation...";
        private const string MSG_ERROR_FSB_SIZE = "[ERROR] Could not determine original FSB size.";
        private const string MSG_OPTIMIZING_FORMAT = "Optimizing (Trial #{0} at {1}% Quality): {2}";
        private const string MSG_PADDING_FSB_FORMAT = "Padding FSB with {0} bytes...";
        private const string MSG_OPTIMAL_QUALITY_FORMAT = "Optimal quality found: {0}%. Finalizing...";

        // Binary Signatures.
        /// <summary>
        /// The "FSB5" signature bytes used for scanning stream boundaries.
        /// </summary>
        private static readonly byte[] FSB5_SIGNATURE_BYTES = { 0x46, 0x53, 0x42, 0x35 };

        /// <summary>
        /// The shared FMOD Core System instance for audio operations.
        /// </summary>
        private readonly FMOD.System _coreSystem;

        /// <summary>
        /// A lock object to synchronize access to the non-thread-safe FMOD Core System.
        /// </summary>
        private readonly object _coreSystemLock;

        /// <summary>
        /// The service used to perform audio data extraction into WAV format.
        /// </summary>
        private readonly ExtractionService _extractionService;

        /// <summary>
        /// Tracks the currently running external process (fsbankcl.exe) to allow forced termination.
        /// </summary>
        /// <remarks>
        /// The field is not declared volatile: publishing and releasing the handle use interlocked operations so a
        /// late attempt cannot clear the reference another attempt has already published.
        /// </remarks>
        private Process _activeChildProcess;

        /// <summary>
        /// Occurs when a log line is produced by the rebuild process.
        /// </summary>
        public event Action<string> OnLogReceived;

        #endregion

        #region 2. Initialization

        /// <summary>
        /// Initializes a new instance of the <see cref="RebuildService"/> class.
        /// </summary>
        /// <param name="coreSystem">The FMOD Core System instance. Must not be null.</param>
        /// <param name="syncLock">The synchronization lock for FMOD operations. Must not be null.</param>
        /// <param name="extractionService">The service used for audio extraction. Must not be null.</param>
        public RebuildService(FMOD.System coreSystem, object syncLock, ExtractionService extractionService)
        {
            _coreSystem = coreSystem;
            _coreSystemLock = syncLock;
            _extractionService = extractionService;
        }

        #endregion

    }
}