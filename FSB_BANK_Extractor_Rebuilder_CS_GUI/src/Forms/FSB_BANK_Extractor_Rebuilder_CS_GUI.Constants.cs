/**
 * @file FSB_BANK_Extractor_Rebuilder_CS_GUI.Constants.cs
 * @brief Partial of the main form: Constants & Configuration.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>FSB_BANK_Extractor_Rebuilder_CS_GUI</c> class (the main window).
 * It holds the compile-time constants and the nested configuration types: the icon index map,
 * the UI/file/control/log constant classes, and the extraction-location and application-state enums.
 * The code is a verbatim move from the former single-file FSB_BANK_Extractor_Rebuilder_CS_GUI.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: x64, x86 Multi-Target
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-04
 */

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI
    {
        #region 1. Constants & Configuration

        /// <summary>
        /// Defines image list indices for TreeView and ListView icons.
        /// </summary>
        public static class ImageIndex
        {
            /// <summary>
            /// Icon index for a generic file.
            /// </summary>
            public const int File = 0;
            /// <summary>
            /// Icon index for a folder or container.
            /// </summary>
            public const int Folder = 1;
            /// <summary>
            /// Icon index for an FMOD Event.
            /// </summary>
            public const int Event = 2;
            /// <summary>
            /// Icon index for a playable audio asset.
            /// </summary>
            public const int Audio = 3;
        }

        /// <summary>
        /// Defines UI string constants to prevent magic strings in code.
        /// </summary>
        internal static class UiConstants
        {
            // Dialog Titles and Messages
            public const string MsgCriticalError = "Critical Error";
            public const string MsgError = "Error";
            public const string MsgSuccess = "Success";
            public const string MsgInfo = "Info";
            public const string MsgWarning = "Warning";
            public const string MsgExtractionError = "Extraction Error";
            public const string MsgExportError = "Export Error";
            public const string MsgRebuildError = "Rebuild Error";
            public const string MsgToolNotFound = "Tool Not Found";
            public const string MsgInvalidSelection = "Invalid Selection";
            public const string MsgUnsupportedFormat = "Unsupported Format";
            public const string TitleProgramInfo = "Program Information";
            public const string TitleExtractionReport = "Extraction Report";

            // Status Bar Messages
            public const string StatusReady = "[READY] Waiting for next operation.";
            public const string StatusInitializing = "[INITIALIZING] Preparing to load files...";

            /// <summary>
            /// Status shown while a previous result tree is being cleared in chunks before a new load starts.
            /// </summary>
            public const string StatusClearingResults = "[INITIALIZING] Clearing previous results...";
            public const string StatusNoCompatibleFiles = "[READY] Nothing to load: drop a .bank or .fsb file, or a folder that contains one.";
            public const string StatusPlaybackLoading = "[PLAYBACK] Loading audio stream...";

            /// <summary>
            /// Status shown while loaded nodes are inserted into the TreeView in batches. The arguments are the
            /// number of nodes inserted so far and the total.
            /// </summary>
            public const string StatusInsertingNodesFormat = "[FINALIZING] {0:N0} / {1:N0} nodes";

            /// <summary>
            /// Status shown when the selection carries nothing the engine can start.
            /// </summary>
            /// <remarks>
            /// An event that the runtime refused (an incompatible Studio version, or an FSB-only container) and a
            /// bank or bus node have no playable object. Loading such a node used to leave the status line on
            /// "Loading audio stream..." or, after the unbox threw, report a failed playback; neither says the
            /// selection simply has no audio.
            /// </remarks>
            public const string StatusNoPlayableAudio = "[PLAYBACK] This item has no playable audio.";
            public const string StatusExtractionCancelled = "[CANCELLED] Extraction cancelled by user.";
            public const string StatusRebuildCancelled = "[CANCELLED] Rebuild cancelled by user.";
            public const string StatusLoadCancelled = "[CANCELLED] File loading cancelled by user.";
            public const string StatusCancelling = "[CANCELLED] Stopping after the current item finishes...";

            // Status Bar Controls
            public const string BtnCancel = "Cancel";
            public const string BtnCancelTooltip = "Stop the running load, extraction or rebuild after the current item finishes.";

            // Menu Item Texts
            public const string MenuSelectAll = "Select All";
            public const string MenuIndexTools = "Index Tools (Select/Jump)...";
            public const string MenuLoadStrings = "Load Strings Bank (Manual)...";
            public const string MenuRebuildManager = "Rebuild Manager...";
            public const string MenuTools = "Tools";
            public const string MenuAudioAnalyzer = "Audio Analyzer...";
            public const string MenuHelp = "Help";
            public const string MenuAbout = "About";

            // Context Menu (Search Results) Texts
            public const string CtxMenuOpenFileLocation = "Open File Location";
            public const string CtxMenuExtractItem = "Extract This Item...";
            public const string CtxMenuRebuildItem = "Rebuild This Item...";
            public const string CtxMenuCopyName = "Copy Name";
            public const string CtxMenuCopyPath = "Copy Path";
            public const string CtxMenuCopyGuid = "Copy GUID";

            // Extraction Location ComboBox Items
            public const string ExtractModeSame = "Same as source file";
            public const string ExtractModeCustom = "Custom path";
            public const string ExtractModeAsk = "Ask every time";

            // Playback Button Texts
            public const string BtnTextPause = "Pause (||)";
            public const string BtnTextPlay = "Play (▶)";

            // Label Text Formats
            public const string LblFormatVolume = "Volume: {0}%";
            public const string LblFormatElapsedShort = "Elapsed: {0:hh\\:mm\\:ss\\.ff}";
            public const string LblFormatElapsedLong = "Elapsed: {0:D2}:{1:D2}:{2:D2}.{3:D2}";
            public const string LblFormatTime = "{0:mm\\:ss\\.fff} / {1:mm\\:ss\\.fff}";
            public const string LblFormatTimeZero = "00:00.000 / 00:00.000";
        }

        /// <summary>
        /// Defines file and path related constants.
        /// </summary>
        private static class FileConstants
        {
            // File Dialog Filters
            public const string FilterFmodFiles = "FMOD Files|*.bank;*.fsb";
            public const string FilterStringsBank = "FMOD Strings Bank|*.strings.bank";
            public const string FilterCsv = "CSV|*.csv";
            public const string FilterWav = "WAV File|*.wav";

            // File Extensions
            public const string ExtWav = ".wav";

            // Default File Name Formats
            public const string NameFormatCsvExport = "FmodExport_{0:yyyy-MM-dd_HH-mm-ss-fff}.csv";
            public const string NameFormatExtractionLog = "ExtractionLog_Single_{0:yyyy-MM-dd_HH-mm-ss-fff}.log";
            public const string NameFormatErrorLog = "ErrorLog_{0:yyyy-MM-dd_HH-mm-ss-fff}.log";
            public const string NameFormatRebuildLog = "RebuildLog_{0:yyyy-MM-dd_HH-mm-ss-fff}.log";

            // Special Path Markers
            public const string PathMarkerSameAsSource = ExtractionService.PATH_FLAG_SAME_AS_SOURCE;

            // Temporary Directory Names
            public const string TempCleanupDirPrefix = "FsbRebuildTool_Trash_";
            public const string TempDirName = "FsbRebuildTool";
        }

        /// <summary>
        /// Defines constants for timers and UI controls.
        /// </summary>
        private static class ControlConstants
        {
            /// <summary>
            /// The interval in milliseconds for the main UI update timer (approx. 30 FPS).
            /// </summary>
            public const int MainUpdateTimerInterval = 33;
            /// <summary>
            /// The interval in milliseconds for the FMOD mixer timer.
            /// </summary>
            /// <remarks>
            /// The mixer decodes a streamed sound into the output buffer only when it is ticked, and the buffer covers
            /// about 16 ms, so this has to be well below that. Measured on the reference machine, the first audible
            /// block arrived 35-46 ms after playSound at the 33 ms UI cadence and 14-15 ms at 5 ms.
            /// </remarks>
            public const int MixerTimerInterval = 5;
            /// <summary>
            /// The delay in milliseconds for the auto-play debounce timer.
            /// </summary>
            /// <remarks>
            /// The timer coalesces rapid selection changes (holding an arrow key, dragging through the list) so a
            /// scrolling user does not start and abandon a playback per item. A single deliberate selection is played
            /// immediately: the timer is only armed when the previous change was less than this interval ago (see
            /// IsRapidSelectionChange), so it is no longer pure latency in front of the first sound. The 120 ms value
            /// sits above the keyboard repeat interval (about 31 ms), so a held key stays on the rapid path; 250 ms
            /// delayed the start of every selection by a quarter of a second.
            /// </remarks>
            public const int AutoPlayDebounceTimerInterval = 120;
            /// <summary>
            /// The maximum value for the playback seek bar, providing a consistent range for position calculation.
            /// </summary>
            public const int SeekBarMax = 1000;

            /// <summary>
            /// Number of tree nodes added per AddRange call while a load is spliced into the TreeView.
            /// </summary>
            /// <remarks>
            /// Kept small so the elapsed-time check below can stop inside a slice; one call is only a fraction
            /// of <see cref="LoadProgressSliceMs"/> at the measured insertion rate.
            /// </remarks>
            public const int LoadInsertChunkSize = 100;

            /// <summary>
            /// Work budget in milliseconds between progress updates while a load is spliced into the TreeView.
            /// </summary>
            /// <remarks>
            /// When the budget expires, the status line is updated with the real number of inserted nodes and the
            /// message loop is given a turn. A 50 ms budget produces counters that advance by a few hundred nodes
            /// instead of steps of 1,000 while the window stays responsive.
            /// </remarks>
            public const int LoadProgressSliceMs = 50;

            /// <summary>
            /// Percentage of the load progress bar completed by the background analysis; the tree splice fills
            /// the rest.
            /// </summary>
            /// <remarks>
            /// AssetLoader reports its own progress up to 98 while it builds the logical structure, but the tree splice
            /// that follows is the larger visible part of the load. Mapping the analysis into the first half leaves the
            /// bar room to advance while the nodes are inserted instead of sitting at 98 until the splice ends.
            /// </remarks>
            public const int LoadAnalysisProgressPercent = 50;

            /// <summary>
            /// Number of tree nodes removed per batch while a previous result tree is cleared.
            /// </summary>
            /// <remarks>
            /// WinForms deletes tree nodes on the UI thread. The old tree is therefore removed in bounded batches
            /// with a yield between them; 1,000 nodes keeps one slice far below the roughly five seconds after
            /// which Windows marks the window as not responding.
            /// </remarks>
            public const int TreeClearBatchSize = 1000;

            /// <summary>
            /// Logical minimum width of the main window, converted to device pixels once the DPI is known.
            /// </summary>
            public const int MinWindowWidth = 750;

            /// <summary>
            /// Logical minimum height of the main window, converted to device pixels once the DPI is known.
            /// </summary>
            public const int MinWindowHeight = 480;
            /// <summary>
            /// The maximum number of indices that a single index-range input may expand to.
            /// </summary>
            public const int MaxIndexSelectionCount = 100000;
        }

        /// <summary>
        /// Defines formatting constants for log files.
        /// </summary>
        private static class LogConstants
        {
            /// <summary>
            /// A standard separator line used to structure log file headers and sections.
            /// </summary>
            public const string SeparatorLine = ExtractionService.LOG_HEADER_SEPARATOR;

            /// <summary>
            /// The rule drawn after a single log entry. It is as wide as <see cref="SeparatorLine"/>, so the
            /// per-entry dividers line up with the section headers around them.
            /// </summary>
            public static readonly string ItemSeparatorLine = new string('-', SeparatorLine.Length);
        }

        /// <summary>
        /// Defines the available modes for specifying the extraction location.
        /// </summary>
        private enum ExtractLocationMode
        {
            /// <summary>
            /// Extracts files to the same directory as the source .bank/.fsb file.
            /// </summary>
            SameAsSource,
            /// <summary>
            /// Extracts files to a user-specified custom directory.
            /// </summary>
            CustomPath,
            /// <summary>
            /// Prompts the user to select a directory for each extraction operation.
            /// </summary>
            AskEveryTime
        }

        /// <summary>
        /// Defines the possible operational states of the application.
        /// </summary>
        private enum ApplicationState
        {
            /// <summary>
            /// The application is idle and ready for user input.
            /// </summary>
            Idle,
            /// <summary>
            /// The application is busy loading and analyzing asset files.
            /// </summary>
            Loading,
            /// <summary>
            /// The application is actively extracting audio data to files.
            /// </summary>
            Extracting,
            /// <summary>
            /// The application is actively rebuilding an FSB container.
            /// </summary>
            Rebuilding
        }

        /// <summary>
        /// The public version number of the application.
        /// </summary>
        public const string AppVersion = "3.3.1";
        /// <summary>
        /// The date of the last significant update to the application.
        /// </summary>
        public const string AppLastUpdate = "2025-12-30";
        /// <summary>
        /// The name or alias of the application's developer.
        /// </summary>
        public const string AppDeveloper = "(GitHub) IZH318";
        /// <summary>
        /// The primary website or repository for the application.
        /// </summary>
        public const string AppWebsite = "https://github.com/IZH318";

        /// <summary>
        /// The version of the FMOD Core and Studio API used by the application.
        /// </summary>
        public const string FmodApiVersion = "v2.03.11";
        /// <summary>
        /// The specific build number of the FMOD API library.
        /// </summary>
        public const string FmodBuildNumber = "158528";

        /// <summary>
        /// Gets the full formatted FMOD version string, including the build number.
        /// </summary>
        public static string FmodFullVersion => $"{FmodApiVersion} (Build {FmodBuildNumber})";

        #endregion

    }
}