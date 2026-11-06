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
 *  - Key Dependencies: none
 *  - Primary Test Platform: Windows 10 64-bit
 *  - Last Update: 2026-11-06
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Represents the main window and orchestrates the primary logic for the FSB/BANK Extractor and Rebuilder application.
    /// </summary>
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI : Form
    {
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
        ///  1) If a long-running job (loading, extraction or rebuild) is still active, ask the user to confirm
        ///     before the job is torn down; answering No cancels the close and leaves the application running.
        ///  2) Request cancellation of the running job (stop playback and terminate fsbankcl.exe) so an
        ///     in-flight write is not cut off mid-way.
        ///  3) Release the owned resources in their ordered sequence: kill any external build tool, close the
        ///     owned analyzer window, dispose the FMOD resources and stop the timers.
        /// The message loop is then allowed to end normally. Because every worker runs on a thread-pool
        /// (background) thread, a busy task can no longer keep the process alive and the application still
        /// terminates within a few seconds.
        /// </remarks>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="FormClosingEventArgs"/> instance containing the event data.</param>
        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            // Step 1: Ask for confirmation while a long-running job is still in flight, so the user can back out
            // instead of leaving a partially written rebuild patch or WAV extraction behind. An Idle state means
            // nothing is running, so the application is safe to close immediately.
            if (_currentState != ApplicationState.Idle)
            {
                string warningMessage = "A file operation is still in progress.\n\n" +
                                        "Closing now can leave a rebuilt bank or an extracted WAV file incomplete.\n\n" +
                                        "Do you want to close anyway?";

                if (MessageBox.Show(this, warningMessage, UiConstants.MsgWarning, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                {
                    // The user chose to keep working; abort the close without releasing any resource.
                    e.Cancel = true;
                    return;
                }
            }

            // Set a flag to signal background tasks to terminate gracefully.
            _isClosing = true;

            try
            {
                // Step 2: Request cancellation of the running job before any resource is released.
                // Stop playback and cancel its pending tasks.
                _fmodManager?.Stop();

                // Step 3: Ensure any running external build tools (fsbankcl.exe) are killed immediately.
                // This prevents orphaned processes if the user force-closes during a rebuild.
                if (_rebuildService != null)
                {
                    _rebuildService.ForceKillChildProcess();
                }

                // Step 4: Close and dispose the owned analyzer window while the shared FMOD systems are still
                // alive, so its render timer and background reader stop before their FMOD handles are released.
                if (_audioAnalyzer != null && !_audioAnalyzer.IsDisposed)
                {
                    try
                    {
                        _audioAnalyzer.Close();
                    }
                    catch
                    {
                        // Ignore errors while closing the child window; shutdown must still proceed.
                    }
                }

                // Step 5: Dispose of FMOD resources to prevent audio driver locks.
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
                // Ignore errors during final cleanup; the application is closing either way.
            }

            // Drain-timeout path only: return so the normal message loop ends. Application.Run returns, Main returns
            // and the process exits on its own; no Process.Kill() is issued, so an in-flight write is never truncated
            // by the shutdown path itself and no orphaned child process is left behind.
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

    }
}