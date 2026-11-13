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
 *  - Architecture: Any CPU (Tested primarily on x64)
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-13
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
            /// Icon index for an FMOD Parameter.
            /// </summary>
            public const int Param = 3;
            /// <summary>
            /// Icon index for an FMOD Bus.
            /// </summary>
            public const int Bus = 4;
            /// <summary>
            /// Icon index for an FMOD VCA.
            /// </summary>
            public const int Vca = 5;
            /// <summary>
            /// Icon index for a playable audio asset.
            /// </summary>
            public const int Audio = 6;
        }

        /// <summary>
        /// Defines UI string constants to prevent magic strings in code.
        /// </summary>
        private static class UiConstants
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
            public const string StatusNoCompatibleFiles = "[READY] Nothing to load: drop a .bank or .fsb file, or a folder that contains one.";
            public const string StatusPlaybackLoading = "[PLAYBACK] Loading audio stream...";
            public const string StatusExtractionCancelled = "[CANCELLED] Extraction cancelled by user.";
            public const string StatusRebuildCancelled = "[CANCELLED] Rebuild cancelled by user.";
            public const string StatusCancelling = "[CANCELLED] Stopping after the current item finishes...";

            // Status Bar Controls
            public const string BtnCancel = "Cancel";
            public const string BtnCancelTooltip = "Stop the running extraction or rebuild after the current item finishes.";

            // Menu Item Texts
            public const string MenuSelectAll = "Select All";
            public const string MenuIndexTools = "Index Tools (Select/Jump)...";
            public const string MenuLoadStrings = "Load Strings Bank (Manual)...";
            public const string MenuRebuildManager = "Rebuild Manager...";
            public const string MenuRebuildLegacy = "Rebuild Sound with fsbankcl...";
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
            public const string NameFormatExtractionLog = "ExtractionLog_Single_{0:yyyy-MM-dd_HH-mm-ss}.log";
            public const string NameFormatErrorLog = "ErrorLog_{0:yyyy-MM-dd_HH-mm-ss-fff}.log";
            public const string NameFormatRebuildLog = "RebuildLog_{0:yyyy-MM-dd_HH-mm-ss}.log";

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
            /// The delay in milliseconds for the auto-play debounce timer.
            /// </summary>
            public const int AutoPlayDebounceTimerInterval = 250;
            /// <summary>
            /// The maximum value for the playback seek bar, providing a consistent range for position calculation.
            /// </summary>
            public const int SeekBarMax = 1000;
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