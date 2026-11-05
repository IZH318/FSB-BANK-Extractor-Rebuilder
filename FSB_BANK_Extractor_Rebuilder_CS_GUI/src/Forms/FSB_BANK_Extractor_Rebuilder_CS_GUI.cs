/**
 * @file FSB_BANK_Extractor_Rebuilder_CS_GUI.cs
 * @brief Main graphical user interface for the FMOD FSB/BANK Extractor and Rebuilder application.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This file defines the primary UI form and its logic. It serves as the central hub, orchestrating user interactions,
 * managing the application's state, and delegating complex tasks like file parsing, audio playback,
 * extraction, and rebuilding to dedicated service classes.
 *
 * Key Features:
 *  - Main Application Window: Implements the primary user interface including menus, playback controls, and data views.
 *  - File and Folder Loading: Handles user input for loading .bank and .fsb files via menus or Drag & Drop.
 *  - UI State Management: Controls the enabled/disabled state of UI elements based on the application's operational state.
 *  - Event Orchestration: Connects UI events to backend services (FmodManager, ExtractionService, RebuildService).
 *  - Data Display: Manages the TreeView for hierarchy, ListView for search results, and details panel.
 *  - User Convenience Tools: Implements keyword search, index-based selection, and CSV export.
 *
 * @acknowledgements
 * This project was originally inspired by 'fsb_aud_extr.exe' from id-daemon (zenhax.com) and was re-implemented in C#.
 * The implementation of the legacy FSB parser was also heavily guided by the logic of 'fsbext' v0.3.5 by Luigi Auriemma.
 *
 *  - Initial Inspiration: id-daemon (https://zenhax.com/viewtopic.php?t=1901)
 *  - Legacy Parser Reference: Luigi Auriemma (http://aluigi.altervista.org/)
 *    - GitHub Mirror: https://github.com/gdawg/fsbext
 *    
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: Any CPU (Tested primarily on x64)
 *  - Key Dependencies: FMOD Core/Studio API
 *  - Primary Test Platform: Windows 10 64-bit
 *  - Last Update: 2026-11-06
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD; // Core API
using FMOD.Studio; // Studio API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Represents the main window and orchestrates the primary logic for the FSB/BANK Extractor and Rebuilder application.
    /// </summary>
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI : Form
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
            public const string StatusPlaybackLoading = "[PLAYBACK] Loading audio stream...";
            public const string StatusExtractionCancelled = "[CANCELLED] Extraction cancelled by user.";
            public const string StatusRebuildCancelled = "[CANCELLED] Rebuild cancelled by user.";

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

        #region 2. Fields & State

        // Service and Controller instances for managing application logic.
        /// <summary>
        /// Manages all FMOD audio engine interactions, including initialization, playback, and resource management.
        /// </summary>
        private readonly FmodManager _fmodManager;
        /// <summary>
        /// Handles the logic for extracting audio data to WAV files and exporting metadata to CSV.
        /// </summary>
        private readonly ExtractionService _extractionService;
        /// <summary>
        /// Manages the complex process of rebuilding FSB containers, including workspace setup and external tool invocation.
        /// </summary>
        private readonly RebuildService _rebuildService;
        /// <summary>
        /// Controls the display of detailed properties for the selected node in the details ListView.
        /// </summary>
        private readonly DetailsViewController _detailsViewController;
        /// <summary>
        /// Manages search functionality, including filtering nodes and updating the search results view.
        /// </summary>
        private readonly SearchController _searchController;

        // UI and data state variables.
        /// <summary>
        /// Stores the data object for the currently selected node in either the TreeView or search results.
        /// </summary>
        private NodeData _currentSelection = null;
        /// <summary>
        /// A complete, unfiltered list of the root-level TreeNodes, serving as the master data source for searching.
        /// </summary>
        private readonly List<TreeNode> _originalNodes = new List<TreeNode>();

        // Child form instances.
        /// <summary>
        /// Holds the instance of the Audio Analyzer form, allowing it to be reused and managed.
        /// </summary>
        private AudioAnalyzerForm _audioAnalyzer;

        // Timers and diagnostics.
        /// <summary>
        /// A UI timer responsible for periodic updates, such as playback status.
        /// </summary>
        private readonly System.Windows.Forms.Timer _mainUpdateTimer;
        /// <summary>
        /// A timer used to delay auto-play, preventing rapid playback triggers during quick selections.
        /// </summary>
        private readonly System.Windows.Forms.Timer _autoPlayDebounceTimer;
        /// <summary>
        /// A stopwatch to measure the duration of long-running operations like loading, extraction, and rebuilding.
        /// </summary>
        private readonly Stopwatch _scanStopwatch = new Stopwatch();

        // Application state management.
        /// <summary>
        /// Tracks the current operational state of the application (e.g., Idle, Loading).
        /// </summary>
        private ApplicationState _currentState = ApplicationState.Idle;
        /// <summary>
        /// A flag that indicates the application is in the process of closing, used to gracefully terminate background tasks.
        /// </summary>
        private volatile bool _isClosing = false;
        /// <summary>
        /// A flag to prevent recursive firing of the TreeView's AfterCheck event during programmatic check state changes.
        /// </summary>
        private bool _isUpdatingChecks = false;
        /// <summary>
        /// A flag that suppresses the search results ListView's ItemCheck write-back while the rows are
        /// populated or bulk-updated programmatically (the backing nodes are written explicitly there).
        /// </summary>
        private bool _isUpdatingSearchChecks = false;
        /// <summary>
        /// A flag indicating that the user is currently dragging the playback seek bar, used to prevent automatic updates.
        /// </summary>
        private bool _isDraggingSeek = false;

        // Logging and path management.
        /// <summary>
        /// The main log writer instance used for detailed session logging during extraction or rebuilding.
        /// </summary>
        private LogWriter _logger;
        /// <summary>
        /// Stores the user-defined custom path for file extractions.
        /// </summary>
        private string _customExtractPath = string.Empty;

        #endregion

        #region 3. Initialization & Cleanup

        #region Constructor & Control Wiring
        /// <summary>
        /// Initializes a new instance of the <see cref="FSB_BANK_Extractor_Rebuilder_CS_GUI"/> class.
        /// </summary>
        public FSB_BANK_Extractor_Rebuilder_CS_GUI()
        {
            InitializeComponent();

            // Perform initial setup on launch.
            CleanupOrphanedTempFiles();
            SetupIcons();
            InitializeUiLogic();

            // Disable the default ContextMenuStrip assigned in the designer to allow
            // the dynamic search results menu (handled in MouseClick) to function correctly.
            lvSearchResults.ContextMenuStrip = null;

            // Initialize core services and controllers to delegate application logic.
            _detailsViewController = new DetailsViewController(listViewDetails);
            _searchController = new SearchController();
            _fmodManager = new FmodManager();
            _fmodManager.Initialize();
            _extractionService = new ExtractionService(_fmodManager.CoreSystem, _fmodManager.SyncLock);
            _rebuildService = new RebuildService(_fmodManager.CoreSystem, _fmodManager.SyncLock, _extractionService);

            // Configure search controller events for MVVM-style interaction.
            _searchController.OnResultsUpdated += UpdateSearchResultsUI;
            _searchController.OnStatusChanged += (msg) => lblStatus.Text = msg;
            _searchController.OnProgressChanged += (isMarquee, max) =>
            {
                progressBar.Style = isMarquee ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
                progressBar.Value = 0;
                if (max > 0)
                {
                    progressBar.Maximum = max;
                }
            };

            // Bind UI events to the search controller.
            txtSearch.TextChanged += (s, e) => _searchController.UpdateSearchText(txtSearch.Text);

            // Set up timers and event handlers for UI updates and interactions.
            treeViewInfo.AfterCheck += TreeViewInfo_AfterCheck;

            // Main UI update timer (approx. 30fps).
            _mainUpdateTimer = new System.Windows.Forms.Timer { Interval = ControlConstants.MainUpdateTimerInterval };
            _mainUpdateTimer.Tick += MainUpdateTimer_Tick;
            _mainUpdateTimer.Start();

            // Auto-play debounce timer (approx. 250ms delay).
            // This prevents rapid playback triggering when scrolling or clicking quickly through the list.
            _autoPlayDebounceTimer = new System.Windows.Forms.Timer { Interval = ControlConstants.AutoPlayDebounceTimerInterval };
            _autoPlayDebounceTimer.Tick += AutoPlayDebounceTimer_Tick;

            // Configure Drag & Drop functionality for the main form.
            this.AllowDrop = true;
            this.DragEnter += MainForm_DragEnter;
            this.DragDrop += MainForm_DragDropAsync;

            // Configure playback controls.
            trackSeek.Minimum = 0;
            trackSeek.Maximum = ControlConstants.SeekBarMax;
            chkLoop.CheckedChanged += chkLoop_CheckedChanged;

            // Enable global key previews for shortcuts like Ctrl+F.
            this.KeyPreview = true;

            // Configure search results list view events.
            lvSearchResults.SelectedIndexChanged += LvSearchResults_SelectedIndexChanged;
            lvSearchResults.DoubleClick += LvSearchResults_DoubleClick;
            lvSearchResults.MouseClick += LvSearchResults_MouseClick;
            lvSearchResults.ColumnClick += LvSearchResults_ColumnClick;
            lvSearchResults.ItemCheck += LvSearchResults_ItemCheck;

            // Configure the extraction location ComboBox using constants.
            cmbExtractLocation.Items.AddRange(new object[] {
                UiConstants.ExtractModeSame,
                UiConstants.ExtractModeCustom,
                UiConstants.ExtractModeAsk
            });
            cmbExtractLocation.SelectedIndex = 0;
            cmbExtractLocation.SelectedIndexChanged += CmbExtractLocation_SelectedIndexChanged;

            // Register the form closing event for resource cleanup.
            this.FormClosing += OnFormClosing;

            // Set the initial application state to Idle.
            SetApplicationState(ApplicationState.Idle);
        }

        #endregion
        #region Shutdown Guard & Close Sequence
        /// <summary>
        /// Handles the FormClosing event of the Form control.
        /// </summary>
        /// <remarks>
        /// This method ensures a clean shutdown by performing the following steps in order:
        ///  1) Kill any running external processes to prevent orphans.
        ///  2) Dispose of FMOD resources to release audio driver locks.
        ///  3) Forcefully terminate the application process to ensure all threads are stopped.
        /// </remarks>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="FormClosingEventArgs"/> instance containing the event data.</param>
        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            // Set a flag to signal background tasks to terminate gracefully.
            _isClosing = true;

            try
            {
                // Step 1: Ensure any running external build tools (fsbankcl.exe) are killed immediately.
                // This prevents orphaned processes if the user force-closes during a rebuild.
                if (_rebuildService != null)
                {
                    _rebuildService.ForceKillChildProcess();
                }

                // Step 2: Dispose of FMOD resources to prevent audio driver locks.
                if (_fmodManager != null)
                {
                    _fmodManager.Dispose();
                }

                // Dispose of other managed resources.
                _searchController?.Dispose();

                // Stop and dispose timers.
                _mainUpdateTimer?.Stop();
                _mainUpdateTimer?.Dispose();

                _autoPlayDebounceTimer?.Stop();
                _autoPlayDebounceTimer?.Dispose();
            }
            catch
            {
                // Ignore errors during final cleanup as the process is about to be killed.
            }
            finally
            {
                // Step 3: Forcefully kill the current process to ensure immediate termination of all threads.
                System.Diagnostics.Process.GetCurrentProcess().Kill();
            }
        }

        #endregion
        #region UI Initialization (Runtime Menus & Cancel Button)
        /// <summary>
        /// Initializes custom UI elements like context menus and menu strip items.
        /// </summary>
        private void InitializeUiLogic()
        {
            SetupAdditionalContextMenu();
            SetupManualBankLoader();
            SetupHelpMenu();
            SetupAnalyzerMenu();
        }

        #endregion
        #region Runtime Menu Wiring
        /// <summary>
        /// Configures additional items for the TreeView's context menu.
        /// </summary>
        private void SetupAdditionalContextMenu()
        {
            if (treeViewContextMenu != null)
            {
                // Hide designer-placed items that are managed dynamically.
                if (playContextMenuItem != null)
                {
                    playContextMenuItem.Visible = false;
                }
                if (stopContextMenuItem != null)
                {
                    stopContextMenuItem.Visible = false;
                }

                // Add "Select All" functionality.
                ToolStripMenuItem selectAllItem = new ToolStripMenuItem(UiConstants.MenuSelectAll);
                selectAllItem.Click += (s, e) => CheckAllInCurrentView();
                treeViewContextMenu.Items.Insert(0, selectAllItem);
                treeViewContextMenu.Items.Insert(1, new ToolStripSeparator());

                // Add "Index Tools" for advanced selection.
                ToolStripMenuItem indexToolItem = new ToolStripMenuItem(UiConstants.MenuIndexTools);
                indexToolItem.Click += IndexToolItem_Click;
                treeViewContextMenu.Items.Insert(2, indexToolItem);
                treeViewContextMenu.Items.Insert(3, new ToolStripSeparator());
            }
        }

        #endregion
        #region Menu Commands & Handlers
        /// <summary>
        /// Adds a menu item for manually loading a strings.bank file.
        /// </summary>
        private void SetupManualBankLoader()
        {
            ToolStripMenuItem manualLoadItem = new ToolStripMenuItem(UiConstants.MenuLoadStrings);
            manualLoadItem.Click += (s, e) => LoadStringsBankManually();

            // Insert the item into the "File" menu.
            if (menuStrip1.Items.Count > 0 && menuStrip1.Items[0] is ToolStripMenuItem fileMenu)
            {
                fileMenu.DropDownItems.Insert(2, manualLoadItem);
            }
        }

        /// <summary>
        /// Adds "Help" and "About" items to the main menu strip.
        /// </summary>
        private void SetupHelpMenu()
        {
            if (menuStrip1 == null || menuStrip1.Items.Count == 0)
            {
                return;
            }

            if (menuStrip1.Items[0] is ToolStripMenuItem fileMenu)
            {
                // Create Help menu item with F1 shortcut.
                ToolStripMenuItem helpItem = new ToolStripMenuItem(UiConstants.MenuHelp);
                helpItem.ShortcutKeys = Keys.F1;
                helpItem.Click += (s, e) => ShowHelpForm();

                // Create About menu item.
                ToolStripMenuItem aboutItem = new ToolStripMenuItem(UiConstants.MenuAbout);
                aboutItem.Click += (s, e) => ShowAboutDialog();

                // Insert the new items before the "Exit" menu item.
                ToolStripSeparator separator = new ToolStripSeparator();
                int exitIndex = fileMenu.DropDownItems.IndexOf(exitToolStripMenuItem);

                if (exitIndex != -1)
                {
                    fileMenu.DropDownItems.Insert(exitIndex, helpItem);
                    fileMenu.DropDownItems.Insert(exitIndex + 1, aboutItem);
                    fileMenu.DropDownItems.Insert(exitIndex + 2, separator);
                }
                else
                {
                    // Fallback if "Exit" is not found.
                    fileMenu.DropDownItems.Add(new ToolStripSeparator());
                    fileMenu.DropDownItems.Add(helpItem);
                    fileMenu.DropDownItems.Add(aboutItem);
                }
            }
        }

        /// <summary>
        /// Adds the "Audio Analyzer" tool to the "Tools" menu.
        /// </summary>
        private void SetupAnalyzerMenu()
        {
            ToolStripMenuItem toolsMenu = null;

            // Find an existing "Tools" menu.
            foreach (ToolStripItem item in menuStrip1.Items)
            {
                if (item.Text == UiConstants.MenuTools)
                {
                    toolsMenu = (ToolStripMenuItem)item;
                    break;
                }
            }

            // If it doesn't exist, create it.
            if (toolsMenu == null)
            {
                toolsMenu = new ToolStripMenuItem(UiConstants.MenuTools);
                menuStrip1.Items.Insert(1, toolsMenu);
            }

            // Add the analyzer menu item.
            ToolStripMenuItem analyzerItem = new ToolStripMenuItem(UiConstants.MenuAudioAnalyzer);
            analyzerItem.Click += (s, e) => ShowAudioAnalyzer();
            toolsMenu.DropDownItems.Add(analyzerItem);
        }

        #endregion
        #region Audio Analyzer Window
        /// <summary>
        /// Shows the Audio Analyzer window, creating a new instance if necessary, or brings it to the front.
        /// </summary>
        private void ShowAudioAnalyzer()
        {
            // If the form is null or disposed, create a new instance.
            if (_audioAnalyzer == null || _audioAnalyzer.IsDisposed)
            {
                _audioAnalyzer = new AudioAnalyzerForm();
                _audioAnalyzer.Show();

                // If audio is currently playing, attach the analyzer to the stream immediately.
                if (_fmodManager.IsPlaying)
                {
                    // Pass the identity of the playing item so the analyzer's vectorscope reader can open
                    // its own handle. Fall back to the 3-argument form when the identity is unavailable.
                    AudioInfo? currentInfo = _fmodManager.CurrentAudioInfo;
                    if (currentInfo != null)
                    {
                        _audioAnalyzer.AttachToAudio(
                            _fmodManager.CoreSystem,
                            _fmodManager.CurrentChannel,
                            _fmodManager.CurrentSound,
                            currentInfo.Value.SourcePath,
                            currentInfo.Value.FileOffset,
                            currentInfo.Value.Index,
                            _fmodManager.SyncLock
                        );
                    }
                    else
                    {
                        _audioAnalyzer.AttachToAudio(
                            _fmodManager.CoreSystem,
                            _fmodManager.CurrentChannel,
                            _fmodManager.CurrentSound
                        );
                    }
                }
            }
            else
            {
                // If the form already exists, bring it to the front.
                _audioAnalyzer.BringToFront();
            }
        }

        #endregion
        #endregion

        #region 4. UI Interaction & Input

        /// <summary>
        /// Processes command keys for application-wide shortcuts.
        /// </summary>
        /// <param name="msg">A <see cref="Message"/>, passed by reference, that represents the window message to process.</param>
        /// <param name="keyData">One of the <see cref="Keys"/> values that represents the key to process.</param>
        /// <returns><c>true</c> if the keystroke was processed and consumed by the control; otherwise, <c>false</c> to allow further processing.</returns>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Handle Ctrl+F shortcut to focus the search box.
            if (keyData == (Keys.Control | Keys.F))
            {
                txtSearch.Focus();
                txtSearch.SelectAll();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>
        /// Sets the application's global state and updates the UI accordingly.
        /// </summary>
        /// <param name="newState">The new state to transition to.</param>
        private void SetApplicationState(ApplicationState newState)
        {
            // Ensure this method is executed on the UI thread.
            if (this.InvokeRequired)
            {
                this.Invoke(new Action(() => SetApplicationState(newState)));
                return;
            }

            _currentState = newState;

            switch (_currentState)
            {
                case ApplicationState.Idle:
                    // Enable all UI controls and reset progress indicators.
                    SetUiState(true);
                    progressBar.Value = 0;
                    if (_scanStopwatch.IsRunning)
                    {
                        _scanStopwatch.Stop();
                        lblElapsedTime.Text = string.Format(UiConstants.LblFormatElapsedShort, _scanStopwatch.Elapsed);
                    }
                    lblStatus.Text = UiConstants.StatusReady;
                    break;

                case ApplicationState.Loading:
                case ApplicationState.Extracting:
                case ApplicationState.Rebuilding:
                    // Disable UI controls, show a wait cursor, and start the timer.
                    SetUiState(false);
                    progressBar.Style = ProgressBarStyle.Blocks;
                    progressBar.Value = 0;

                    // Reset the progress bar scale to ensure standard percentage updates (0-100).
                    // This prevents range exceptions if a previous operation (e.g., Search) altered the maximum value.
                    progressBar.Maximum = 100;

                    _scanStopwatch.Restart();
                    break;
            }
        }

        /// <summary>
        /// Enables or disables UI controls based on the application's busy state.
        /// </summary>
        /// <param name="enabled"><c>true</c> to enable controls; <c>false</c> to disable them.</param>
        private void SetUiState(bool enabled)
        {
            // Prevent updates if the form is closing.
            if (_isClosing || this.IsDisposed)
            {
                return;
            }

            // Toggle the enabled state of all major interactive UI elements.
            menuStrip1.Enabled = enabled;
            panelPlayback.Enabled = enabled;
            treeViewInfo.Enabled = enabled;
            lvSearchResults.Enabled = enabled;
            listViewDetails.Enabled = enabled;
            panelSearch.Enabled = enabled;

            // Disable the drop target itself while busy so a drag cannot start a second load.
            this.AllowDrop = enabled;

            // Change the cursor to indicate the application's state.
            Cursor = enabled ? Cursors.Default : Cursors.WaitCursor;
        }

        /// <summary>
        /// Handles the Tick event of the mainUpdateTimer control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void MainUpdateTimer_Tick(object sender, EventArgs e)
        {
            if (_isClosing || this.IsDisposed)
            {
                return;
            }

            // Update FMOD and playback UI only when idle to prevent conflicts.
            if (_currentState == ApplicationState.Idle)
            {
                _fmodManager.Update();
                UpdatePlaybackStatus();
            }

            // Update the elapsed time label continuously during long operations.
            if (_currentState != ApplicationState.Idle)
            {
                TimeSpan ts = _scanStopwatch.Elapsed;
                lblElapsedTime.Text = string.Format(UiConstants.LblFormatElapsedLong, ts.Hours, ts.Minutes, ts.Seconds, ts.Milliseconds / 10);
            }
        }

        /// <summary>
        /// Handles the Tick event of the _autoPlayDebounceTimer control. Executes playback after the user has stopped changing selection for a short period.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void AutoPlayDebounceTimer_Tick(object sender, EventArgs e)
        {
            _autoPlayDebounceTimer.Stop();

            if (_isClosing || this.IsDisposed)
            {
                return;
            }

            // Force stop any existing playback before starting the new one.
            // This ensures FMOD resources are cleared and prevents "ERR_NOTREADY" during rapid switching.
            _fmodManager.Stop();

            if (_currentState == ApplicationState.Idle && chkAutoPlay.Checked && _currentSelection != null)
            {
                PlaySelection();
            }
        }

        #endregion

    }
}