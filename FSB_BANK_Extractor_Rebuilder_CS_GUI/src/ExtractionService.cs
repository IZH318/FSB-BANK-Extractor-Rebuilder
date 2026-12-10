/**
 * @file ExtractionService.cs
 * @brief Encapsulates the logic for extracting audio data from FMOD containers to standard file formats.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This service class is responsible for all audio extraction operations. It handles both batch processing
 * of multiple selected audio nodes and single-file extractions. The service is designed to be run on a
 * background thread, providing progress reports to the UI. It also includes functionality for verbose
 * logging and exporting the file structure to a CSV report.
 *
 * Key Features:
 *  - Batch Extraction: Processes a list of audio nodes and saves them as .wav files.
 *  - Single File Extraction: Provides a method to save a single audio stream to a specified path.
 *  - Container Reuse Strategy: Optimizes batch extraction by opening the parent FSB container once per shard
 *    and retrieving sub-sounds, significantly reducing overhead for formats like Vorbis.
 *  - Dynamic Path Generation: Automatically creates a logical folder structure for extracted files.
 *  - Fallback Decoding: Uses a robust in-memory decoding strategy for legacy or problematic audio formats.
 *  - Verbose Logging: Generates detailed TSV log files for each extraction session if enabled.
 *  - CSV Export: Dumps the entire hierarchical structure of loaded banks into a CSV file for analysis.
 *
 * @acknowledgements
 * The legacy FSB1-FSB4 header and sample-header layout is parsed in AssetLoader.Parsing.cs and follows
 * fsbext v0.3.5 by Luigi Auriemma (GPL-2.0-or-later). This service only coordinates extraction;
 * decoding is handled by FMOD or the in-house Utilities decoders.
 *
 *  - fsbext: https://github.com/gdawg/fsbext
 *    - License: LICENSES\FSBEXT_LICENSE.txt
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-11
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Provides services for extracting audio data and generating reports.
    /// </summary>
    public partial class ExtractionService
    {
        #region 1. Constants

        /// <summary>
        /// A flag indicating that the user selected to save files in the source directory.
        /// </summary>
        /// <remarks>
        /// The single source of truth for this path marker, shared with the main form's extraction
        /// location logic, which re-exposes it as <c>FileConstants.PathMarkerSameAsSource</c>.
        /// </remarks>
        internal const string PATH_FLAG_SAME_AS_SOURCE = "##SAME_AS_SOURCE##";

        /// <summary>
        /// The minimum valid sample rate (Hz) to accept from FMOD defaults. 
        /// Values below this usually indicate invalid metadata.
        /// </summary>
        private const float MIN_VALID_SAMPLE_RATE = 100.0f;

        /// <summary>
        /// The file extension for extracted Waveform Audio files.
        /// </summary>
        private const string WAV_EXTENSION = ".wav";

        /// <summary>
        /// The suffix of the scratch file an extraction writes before it is moved into place. Keeping the
        /// partial data in a sibling file means a failed decode never truncates an existing output.
        /// </summary>
        private const string PARTIAL_FILE_SUFFIX = ".partial";

        /// <summary>
        /// Number of parallel shards one container group is split into. Each shard opens its own parent
        /// Sound, so a sub-sound is never read through a handle another shard is using at the same time.
        /// </summary>
        private const int MaxParallelContainerShards = 32;

        /// <summary>
        /// The prefix for the extraction log file name.
        /// </summary>
        private const string LOG_FILE_PREFIX = "ExtractionLog_";

        /// <summary>
        /// The file extension for log files.
        /// </summary>
        private const string LOG_FILE_EXTENSION = ".log";

        /// <summary>
        /// A separator line used in log file headers for visual distinction.
        /// </summary>
        /// <remarks>
        /// The single source of truth for this separator, shared with the main form's log writers,
        /// which re-expose it as <c>LogConstants.SeparatorLine</c>.
        /// </remarks>
        internal const string LOG_HEADER_SEPARATOR = "================================================================";

        /// <summary>
        /// The header row for the CSV export file.
        /// </summary>
        private const string CSV_HEADER = "Type,Path,Name,Index,Source,Duration(ms),Length(pcm),Encoding,Container,Channels,Bits,Frequency(Hz),Priority,Mode,LoopStart,LoopEnd,3D_MinDistance,3D_MaxDistance,3D_ConeInsideAngle,3D_ConeOutsideAngle,3D_ConeOutsideVolume,Music_Channels,Music_Speed,Tags,SyncPoints,GUID";

        /// <summary>
        /// The header row for the extraction log TSV file.
        /// </summary>
        /// <remarks>
        /// The single source of truth for this header row, reused by the main form's single-file
        /// extraction log so the column layout cannot drift between the batch and single paths.
        /// </remarks>
        internal const string LOG_TSV_HEADER = "Timestamp\tLevel\tSourceFile\tSoundName\tResult\tEncoding\tContainer\tChannels\tBits\tFrequency(Hz)\tDuration(ms)\tLoopRange(ms)\tDataOffset\tOutputPath\tTimeTaken(ms)";

        #endregion

        #region 2. Fields

        /// <summary>
        /// The FMOD Core System instance used for audio processing.
        /// </summary>
        private readonly FMOD.System _coreSystem;

        /// <summary>
        /// A lock object to ensure thread-safe access to the FMOD Core System from background tasks.
        /// </summary>
        private readonly object _coreSystemLock;

        /// <summary>
        /// A thread-safe dictionary that holds the log writer of the current extraction session, keyed by the log
        /// folder so every item of one run appends to the same file.
        /// </summary>
        private ConcurrentDictionary<string, LogWriter> _loggers;

        /// <summary>
        /// The total number of files to be processed in the current batch session.
        /// </summary>
        private int _totalFilesForSession;

        /// <summary>
        /// A lock object guarding access to the per-session set of reserved output paths.
        /// </summary>
        private readonly object _outputPathsLock = new object();

        /// <summary>
        /// Serializes the first creation of the session log writer so parallel shards cannot each open
        /// a writer for the same log folder and leave the losing writer undisposed.
        /// </summary>
        private readonly object _loggerCreationLock = new object();

        /// <summary>
        /// Serializes the in-memory fallback decoder. Its native libraries are not safe to drive from
        /// several shards at once, and the fallback is rare enough that this does not cost throughput.
        /// </summary>
        private readonly SemaphoreSlim _inMemoryFallbackGate = new SemaphoreSlim(1, 1);

        /// <summary>
        /// One independently processed slice of a container group. A container with many sub-sounds is
        /// split into several shards, each with its own parent FMOD Sound handle.
        /// </summary>
        private sealed class ContainerShard
        {
            public string SourcePath { get; }
            public long Offset { get; }
            public List<AudioNodeInfo> Items { get; }

            public ContainerShard(string sourcePath, long offset, List<AudioNodeInfo> items)
            {
                SourcePath = sourcePath;
                Offset = offset;
                Items = items;
            }
        }

        /// <summary>
        /// Tracks the output paths already assigned during the current extraction session so that
        /// sub-sounds sharing a name never overwrite each other's Waveform Audio file.
        /// </summary>
        private readonly HashSet<string> _reservedOutputPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The handler subscribed to <see cref="Utilities.DiagnosticReported"/> for the current extraction session, or
        /// <c>null</c> when no session is running.
        /// </summary>
        /// <remarks>
        /// Kept so the subscription is removed on every exit path; the event is static, so a lost handler would keep
        /// this service alive and would report into a session that has already finished.
        /// </remarks>
        private Action<string> _diagnosticHandler;

        #endregion

        #region 3. Initialization

        /// <summary>
        /// Initializes a new instance of the <see cref="ExtractionService"/> class.
        /// </summary>
        /// <param name="coreSystem">The shared FMOD Core System instance. Must not be null.</param>
        /// <param name="syncLock">The lock object for synchronizing FMOD API calls. Must not be null.</param>
        public ExtractionService(FMOD.System coreSystem, object syncLock)
        {
            _coreSystem = coreSystem;
            _coreSystemLock = syncLock;
            _loggers = new ConcurrentDictionary<string, LogWriter>();
        }

        #endregion
    }
}