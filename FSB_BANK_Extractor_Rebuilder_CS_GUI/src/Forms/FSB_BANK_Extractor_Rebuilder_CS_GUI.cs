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
 *  - Architecture: x64, x86 Multi-Target
 *  - Key Dependencies: FMOD Core API
 *  - Primary Test Platform: Windows 10 64-bit
 *  - Last Update: 2026-12-11
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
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
        /// Drives the FMOD mixer independently of the UI refresh rate.
        /// </summary>
        /// <remarks>
        /// A streamed sound is decoded into the output buffer by <see cref="FmodManager.Update"/> only, so its
        /// cadence is what decides how soon the first audible block reaches the device. Sharing the 33 ms UI timer
        /// starved the mixer and delayed every playback; this one runs several times faster.
        /// </remarks>
        private readonly System.Windows.Forms.Timer _mixerTimer;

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
        /// The re-entry claim of <see cref="OnFormClosing"/>, taken with <see cref="Interlocked.Exchange(ref int, int)"/>
        /// before the confirmation dialog runs. The dialog pumps messages, so a second close request can arrive while it
        /// is up; only the request that sets this field from 0 to 1 may enter the shutdown, which is not restartable.
        /// It is released again while nothing has been torn down (the user answered No, or a failure occurred before the
        /// commit) and stays set once the shutdown has committed, which is signalled by <see cref="_isClosing"/>.
        /// </summary>
        private int _closeGuard = 0;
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

        /// <summary>
        /// Cancels the load, extraction or rebuild that is currently running, so a long job can be stopped without
        /// killing the process. Cancellation is observed between items and inside the long wait loops.
        /// </summary>
        private CancellationTokenSource _jobCancellation;

        /// <summary>
        /// The status-bar button that cancels the running job. It is created at runtime and is only visible while a
        /// cancellable operation is in flight.
        /// </summary>
        private ToolStripButton _cancelButton;

        /// <summary>
        /// The most recent extraction, CSV export or rebuild, so the close path can wait for it before the
        /// FMOD systems are released; cancellation goes through <see cref="_jobCancellation"/>. Null
        /// only until the first job starts: the field is never cleared, and a finished task simply reads IsCompleted.
        /// </summary>
        private Task _jobTask;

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
            Utilities.OwnerForm = this;

            // Perform initial setup on launch.
            CleanupOrphanedTempFiles();
            SetupIcons();
            InitializeUiLogic();

            // Disable the default ContextMenuStrip assigned in the designer to allow
            // the dynamic search results menu (handled in MouseClick) to function correctly.
            lvSearchResults.ContextMenuStrip = null;

            // Initialize core services and controllers to delegate application logic.
            // The manager is created first so its lock can be handed to the details controller: GetDetails reads
            // Studio objects and must be serialised with the background playback thread.
            _fmodManager = new FmodManager();
            _fmodManager.PlaybackStopped += OnFmodPlaybackStopped;

            // The tree menu is shared by every node, so its item state has to be rebuilt from the node that is
            // selected when it opens. Rebuilding only on NodeMouseClick left the previous node's enabled items
            // in place when a node without NodeData (the "Events (n)" group or a "[Not parsed]" placeholder)
            // was right-clicked.
            treeViewContextMenu.Opening += TreeViewContextMenu_Opening;
            _detailsViewController = new DetailsViewController(listViewDetails, _fmodManager.SyncLock);
            _searchController = new SearchController();

            // A failed initialization used to be ignored: the window opened normally and every later operation then
            // failed at an unrelated place. Report why instead, and say which native module is missing when the loader
            // recorded one, because that is the usual cause.
            string initializationFailureStatus = null;
            if (!_fmodManager.Initialize())
            {
                string detail = string.IsNullOrEmpty(NativeFmod.LastLoadError)
                    ? $"FMOD initialisation failed.\n\nCheck fmod.dll and fmodstudio.dll in the runtime\\fmod\\native\\{NativeFmod.ArchFolderName} folder."
                    : $"FMOD initialisation failed.\n\nThe native modules could not be loaded:\n{NativeFmod.LastLoadError}";

                MessageBox.Show(this, detail, UiConstants.MsgCriticalError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                initializationFailureStatus = "[ERROR] FMOD initialization failed.";
                lblStatus.Text = initializationFailureStatus;
            }

            _extractionService = new ExtractionService(_fmodManager.CoreSystem, _fmodManager.SyncLock);
            _rebuildService = new RebuildService(_fmodManager.CoreSystem, _fmodManager.SyncLock, _extractionService);

            // Configure search controller events for MVVM-style interaction.
            // The search reports through the status label only: it used to drive the main progress bar as well, which
            // forced that bar's Maximum to a result count and made the next operation's percentage wrong.
            // Its message is only applied while the application is idle, so a debounced search can no longer overwrite
            // the "[EXTRACTING]" or "[REBUILDING]" line of an operation that owns the status bar.
            _searchController.OnResultsUpdated += UpdateSearchResultsUI;
            _searchController.OnStatusChanged += (msg) =>
            {
                if (_isClosing || this.IsDisposed || _currentState != ApplicationState.Idle)
                {
                    return;
                }

                lblStatus.Text = msg;
            };

            // Bind UI events to the search controller.
            txtSearch.TextChanged += (s, e) => _searchController.UpdateSearchText(txtSearch.Text);

            // Set up timers and event handlers for UI updates and interactions.
            treeViewInfo.AfterCheck += TreeViewInfo_AfterCheck;

            // Main UI update timer (approx. 30fps). It is started from OnShown rather than here: the constructor still
            // has work that can throw, and a MessageBox pumped from the constructor (the startup-error dialog shown by
            // Program.Main) would let this timer tick against a half-built form.
            _mainUpdateTimer = new System.Windows.Forms.Timer { Interval = ControlConstants.MainUpdateTimerInterval };
            _mainUpdateTimer.Tick += MainUpdateTimer_Tick;

            // Mixer timer, driven far faster than the UI tick.
            // A streamed sound is only decoded into the output buffer by System::update, so the mixer starves
            // between UI ticks: with both on the 33 ms timer the first audible block of a playback arrived 35-46 ms
            // after playSound, while at a 5 ms cadence it arrived in 14-15 ms. This timer exists so playback latency
            // no longer depends on the UI refresh rate.
            _mixerTimer = new System.Windows.Forms.Timer { Interval = ControlConstants.MixerTimerInterval };
            _mixerTimer.Tick += MixerTimer_Tick;

            // Auto-play debounce timer; the interval lives in ControlConstants so the delay is defined in one place.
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

            // Restore the saved options before their handlers are attached, so applying the saved state is not
            // mistaken for a user change and persisted again.
            chkAutoPlay.Checked = AppSettings.AutoPlayOnSelect;
            chkLoop.Checked = AppSettings.ForceLoop;
            chkVerboseLog.Checked = AppSettings.VerboseLog;
            chkAutoPlay.CheckedChanged += BehaviorOption_CheckedChanged;
            chkVerboseLog.CheckedChanged += BehaviorOption_CheckedChanged;
            chkLoop.CheckedChanged += chkLoop_CheckedChanged;
            chkLoop.CheckedChanged += BehaviorOption_CheckedChanged;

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
            _customExtractPath = AppSettings.CustomExtractPath ?? string.Empty;
            cmbExtractLocation.SelectedIndex = AppSettings.ExtractModeIndex;
            cmbExtractLocation.Tag = cmbExtractLocation.SelectedIndex;
            cmbExtractLocation.SelectedIndexChanged += CmbExtractLocation_SelectedIndexChanged;

            // Register the form closing event for resource cleanup.
            this.FormClosing += OnFormClosing;

            // Set the initial application state to Idle.
            SetApplicationState(ApplicationState.Idle);

            // The state reset writes the ready text, which used to hide the initialisation failure reported above.
            if (initializationFailureStatus != null)
            {
                lblStatus.Text = initializationFailureStatus;
            }
        }

        #endregion
        #region Startup & Window Sizing Hooks
        /// <summary>
        /// Starts the main update and mixer timers once the window is actually shown.
        /// </summary>
        /// <param name="e">The event data.</param>
        /// <remarks>
        /// Both timers are created in the constructor but started here so a startup failure that shows its dialog from
        /// inside the constructor (see <see cref="Program.Main"/>) cannot tick a half-built form.
        /// </remarks>
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            // MinimumSize is a device-pixel value the font-based auto scaling never touches, so it is converted
            // whenever the window's DPI is known (startup and a move to another monitor).
            ApplyMinimumSize();

            if (_mainUpdateTimer != null && !_mainUpdateTimer.Enabled)
            {
                _mainUpdateTimer.Start();
            }

            if (_mixerTimer != null && !_mixerTimer.Enabled)
            {
                _mixerTimer.Start();
            }
        }

        /// <summary>
        /// Re-applies the minimum window size when the window moves to a monitor with a different DPI.
        /// </summary>
        /// <param name="e">The DPI change event data.</param>
        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            ApplyMinimumSize();
        }

        /// <summary>
        /// Converts the logical minimum window size to device pixels for the current DPI.
        /// </summary>
        private void ApplyMinimumSize()
        {
            MinimumSize = new Size(
                LogicalToDeviceUnits(ControlConstants.MinWindowWidth),
                LogicalToDeviceUnits(ControlConstants.MinWindowHeight));
        }

        #endregion
        #region Shutdown Guard & Close Sequence
        /// <summary>
        /// Handles the FormClosing event of the Form control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="FormClosingEventArgs"/> instance containing the event data.</param>
        /// <remarks>
        /// This method ensures a clean shutdown by performing the following steps in order:
        ///  1) Claim the shutdown atomically, so only one close request can enter it. The claim is taken before the
        ///     confirmation below, because that dialog pumps messages and a second request could otherwise start a
        ///     second, non-restartable teardown beside this one.
        ///  2) If a long-running job (loading, extraction or rebuild) is still active, ask the user to confirm
        ///     before the job is torn down; answering No cancels the close, releases the claim and leaves the
        ///     application running.
        ///  3) Commit the shutdown, cancel the load and job, kill any external build tool, and wait a bounded time
        ///     for the tracked tasks to drain while pumping the message loop.
        ///  4) Release the owned resources in their ordered sequence: stop playback, close the owned analyzer window,
        ///     dispose the FMOD resources when it is safe, and stop the timers.
        ///  5) If every tracked task drained, exit the process directly to skip the slow TreeView teardown;
        ///     otherwise return and let the normal message loop end. Because every worker runs on a thread-pool
        ///     (background) thread, a busy task can no longer keep the process alive and the application still
        ///     terminates within a few seconds.
        /// </remarks>
        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            // Take the shutdown claim before anything else runs. The confirmation dialog below pumps messages, so a
            // second close request (a repeated Alt+F4, a taskbar close, another Close() call) can arrive while it is
            // still up. The shutdown that follows is not restartable, so exactly one request may run it - and the claim
            // has to be taken while the dialog is either not shown yet or still open, not after it closes.
            if (Interlocked.Exchange(ref _closeGuard, 1) != 0)
            {
                // Another request owns the shutdown (it is either asking the question or already tearing down).
                e.Cancel = true;
                return;
            }

            try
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
                        // The user chose to keep working. Nothing has been released, so the claim is given back and a
                        // later close request is accepted again; the window keeps running unchanged.
                        Interlocked.Exchange(ref _closeGuard, 0);
                        e.Cancel = true;
                        return;
                    }
                }

                // Commit point. Everything above only decided whether to close; from here on the shutdown runs and the
                // claim is never released, so every later close request - including the ones the job drain below pumps
                // out of the message queue - is refused instead of starting a second teardown. The flag tells the
                // background paths that the window is on its way out, and it stays true for the rest of the process.
                _isClosing = true;
            }
            catch
            {
                // A failure before the commit has not released, cancelled or cancelled-into anything yet, so the claim is
                // released and the exception propagates: the application stays usable and the next close request starts
                // the shutdown from the beginning.
                Interlocked.Exchange(ref _closeGuard, 0);
                throw;
            }

            // Cancel every running job before any resource is released: the load, and the extraction/rebuild, whose
            // workers would otherwise keep calling into the FMOD system released a few lines below.
            try
            {
                _loadCancellation?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                _jobCancellation?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            // A rebuild only observes the cancellation when fsbankcl.exe exits, so the child is killed before the
            // wait; killing it afterwards would make the wait run for its whole deadline first.
            try
            {
                if (_rebuildService != null)
                {
                    _rebuildService.ForceKillChildProcess();
                }
            }
            catch
            {
                // Killing the tool is best-effort; shutdown must still proceed.
            }

            // Cancellation is cooperative - the workers observe it between files/items - so both jobs are given a
            // bounded moment to stop. The message loop is pumped while waiting because an async job needs this thread
            // to run its own continuation; waiting without it would simply freeze the window for the whole timeout.
            bool jobsDrained = WaitForJobsToFinish(TimeSpan.FromSeconds(5));

            CleanupResources(jobsDrained);

            // Ending the process here is safe once the drain above completed: every tracked task has finished, so no
            // worker can still be writing a file, and the resources this form owns were released above. What remains
            // is the form's own disposal, and WinForms tears a TreeView down node by node on this thread - with a
            // large bank that dominates shutdown and leaves the window frozen for seconds. Terminating skips only
            // that teardown; the OS reclaims the controls, and ProcessExit still runs the temporary-file cleanup. A
            // drain that timed out keeps the normal path below, because an abandoned worker may be mid-write and
            // must not be cut off by the shutdown itself.
            if (jobsDrained)
            {
                Environment.Exit(0);
            }

            // Drain-timeout path only: return so the normal message loop ends. Application.Run returns, Main returns
            // and the process exits on its own; no Process.Kill() is issued, so an in-flight write is never truncated
            // by the shutdown path itself and no orphaned child process is left behind.
        }

        #endregion
        #region Idempotent Resource Cleanup
        private bool _resourcesDisposed = false;
        private bool _fmodDisposed = false;

        /// <summary>
        /// Set when the job drain timed out: the abandoned worker keeps the native handles it is using, and the
        /// FMOD manager's Dispose() in <see cref="CleanupResources"/> is skipped for the rest of the run. The flag
        /// is checked only at that Dispose() call, so <see cref="Dispose(bool)"/> still runs
        /// <see cref="CleanupResources"/> after <see cref="OnFormClosing"/> and repeats the teardown, including the
        /// native stop, before the check is reached.
        /// </summary>
        private bool _fmodReleaseForbidden = false;

        /// <summary>
        /// Releases all managed and unmanaged resources held by the form in an idempotent manner.
        /// Can be called from both OnFormClosing and Dispose(bool).
        /// </summary>
        /// <param name="disposeFmod">Whether to dispose FMOD native resources (only safe when jobs have drained or no jobs are running).</param>
        private void CleanupResources(bool disposeFmod = true)
        {
            if (_resourcesDisposed && _fmodDisposed)
            {
                return;
            }

            // A drain failure is permanent for this process: the abandoned worker keeps the handles it is using,
            // so the FMOD manager's Dispose() is skipped for the rest of the run. The later Dispose(bool) call still
            // runs this method and repeats the teardown up to that point.
            if (!disposeFmod)
            {
                _fmodReleaseForbidden = true;
            }

            try
            {
                // Unsubscribe before the final stop: the analyzer is closed below and its close path drains the
                // readers itself, so the stop notification must not post work to a form that is being disposed.
                if (_fmodManager != null)
                {
                    _fmodManager.PlaybackStopped -= OnFmodPlaybackStopped;
                }

                // Stop playback and cancel pending playback tasks
                _fmodManager?.Stop();

                // Close and dispose analyzer window
                if (_audioAnalyzer != null && !_audioAnalyzer.IsDisposed)
                {
                    try
                    {
                        _audioAnalyzer.Close();
                    }
                    catch
                    {
                    }
                    _audioAnalyzer = null;
                }

                // Dispose FMOD if requested and not already disposed
                if (_fmodManager != null && disposeFmod && !_fmodReleaseForbidden && !_fmodDisposed)
                {
                    _fmodManager.Dispose();
                    _fmodDisposed = true;
                }

                if (!_resourcesDisposed)
                {
                    // Dispose search controller and timers
                    _searchController?.Dispose();

                    _mainUpdateTimer?.Stop();
                    _mainUpdateTimer?.Dispose();

                    _mixerTimer?.Stop();
                    _mixerTimer?.Dispose();

                    _autoPlayDebounceTimer?.Stop();
                    _autoPlayDebounceTimer?.Dispose();

                    try
                    {
                        _jobCancellation?.Dispose();
                    }
                    catch
                    {
                    }
                    _jobCancellation = null;

                    try
                    {
                        _loadCancellation?.Dispose();
                    }
                    catch
                    {
                    }
                    _loadCancellation = null;

                    _resourcesDisposed = true;
                }
            }
            catch
            {
                // Ignore errors during final cleanup; the application is closing either way.
            }
            finally
            {
                if (Utilities.OwnerForm == this)
                {
                    Utilities.OwnerForm = null;
                }
            }
        }

        #endregion
        #region Job Drain Wait Loop
        /// <summary>
        /// Waits, with a bounded deadline, for the running load and job to finish once they have been cancelled.
        /// </summary>
        /// <param name="timeout">How long to keep pumping before giving up on a task that will not stop.</param>
        /// <returns><c>true</c> when every tracked task completed before the deadline.</returns>
        /// <remarks>
        /// The message loop is pumped so an async continuation can run on this thread; without it the wait would
        /// freeze the window. Tasks that do not complete within the deadline are abandoned - the process is already
        /// exiting - but the work items themselves still release their own handles in their finally blocks. The
        /// caller uses the result to decide whether the native systems may be released safely.
        /// </remarks>
        private bool WaitForJobsToFinish(TimeSpan timeout)
        {
            DateTime deadline = DateTime.UtcNow + timeout;

            while (DateTime.UtcNow < deadline)
            {
                Task[] pending = { _loadTask, _jobTask };
                bool allCompleted = true;
                foreach (Task task in pending)
                {
                    if (task != null && !task.IsCompleted)
                    {
                        allCompleted = false;
                        break;
                    }
                }

                if (allCompleted)
                {
                    return true;
                }

                // A re-entrant close request is refused in OnFormClosing, so pumping here cannot start a second
                // shutdown; it only lets the in-flight continuations run.
                try
                {
                    Application.DoEvents();
                }
                catch
                {
                    // Ignore pump errors during teardown
                }

                System.Threading.Thread.Sleep(10);
            }

            return (_loadTask == null || _loadTask.IsCompleted) &&
                   (_jobTask == null || _jobTask.IsCompleted);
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
            SetupSettingsMenu();
            SetupAnalyzerMenu();
            SetupCancelButton();
        }

        #endregion
        #region Behavior Option Persistence
        /// <summary>
        /// Persists the playback and logging options whenever one of their check boxes changes.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void BehaviorOption_CheckedChanged(object sender, EventArgs e)
        {
            AppSettings.SaveBehaviorSettings(chkAutoPlay.Checked, chkLoop.Checked, chkVerboseLog.Checked);
        }

        #endregion
        #region Status Bar Cancel Button
        /// <summary>
        /// Adds the status-bar Cancel button that stops a running load, extraction or rebuild.
        /// </summary>
        /// <remarks>
        /// Every long operation disables the whole menu and playback panel, so before this button there was no way to
        /// stop a mis-started batch - or a scan of an enormous folder - except killing the process, which is exactly
        /// the path that leaves partial output behind. The button is placed before the progress bar and stays hidden
        /// while nothing cancellable runs.
        /// </remarks>
        private void SetupCancelButton()
        {
            _cancelButton = new ToolStripButton(UiConstants.BtnCancel)
            {
                Visible = false,
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                ToolTipText = UiConstants.BtnCancelTooltip
            };
            _cancelButton.Click += (s, e) => CancelCurrentJob();

            // Sit to the left of the progress bar so it does not move as the status text grows.
            int progressIndex = statusStrip1.Items.IndexOf(progressBar);
            if (progressIndex >= 0)
            {
                statusStrip1.Items.Insert(progressIndex, _cancelButton);
            }
            else
            {
                statusStrip1.Items.Add(_cancelButton);
            }
        }

        #endregion
        #region Cancellable Job Lifecycle
        /// <summary>
        /// Creates the cancellation source for a new job and shows the Cancel button.
        /// </summary>
        /// <returns>The token the job must observe.</returns>
        private CancellationToken BeginCancellableJob(bool showCancelButton = true)
        {
            _jobCancellation?.Dispose();
            _jobCancellation = new CancellationTokenSource();

            if (_cancelButton != null)
            {
                _cancelButton.Visible = showCancelButton;
                _cancelButton.Enabled = showCancelButton;
            }

            return _jobCancellation.Token;
        }

        /// <summary>
        /// Hides the Cancel button and releases the source of a finished job.
        /// </summary>
        private void EndCancellableJob()
        {
            if (_cancelButton != null)
            {
                try
                {
                    _cancelButton.Visible = false;
                }
                catch (ObjectDisposedException)
                {
                    // A close path can dispose the status strip before a worker's finally reaches this line.
                }
            }

            CancellationTokenSource source = _jobCancellation;
            _jobCancellation = null;
            source?.Dispose();
        }

        /// <summary>
        /// Requests cancellation of the running job.
        /// </summary>
        /// <remarks>
        /// Cancellation is cooperative for the load, the extraction and the CSV export: those stop at their
        /// next checkpoint and let the item in flight finish, so no output file is left half written. A rebuild
        /// also has its running fsbankcl.exe killed, so a quality trial in flight ends at once. The button is
        /// disabled right away so a second click cannot queue a second request behind it.
        /// </remarks>
        private void CancelCurrentJob()
        {
            // Every job installs its source before the button is shown, so a missing source means there is
            // nothing to cancel (a late ESC, or a click during teardown). Writing the "Stopping..." line then
            // would claim a cancellation that never happened.
            if (_jobCancellation == null)
            {
                return;
            }

            if (_cancelButton != null)
            {
                _cancelButton.Enabled = false;
            }

            try
            {
                _jobCancellation?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The job finished between the click and this call; there is nothing left to cancel.
            }

            // A rebuild can stop a running fsbankcl.exe: the token is bound to the child before it starts, so
            // its registration kills it, and WaitForExitAsync kills it again when it sees the cancel. The
            // tracked child is killed here as well so the Cancel button does not wait for that poll; the
            // kill is a no-op when no build is running.
            if (_currentState == ApplicationState.Rebuilding)
            {
                _rebuildService.ForceKillChildProcess();
            }

            lblStatus.Text = UiConstants.StatusCancelling;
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

            // Insert the item into the "File" menu. The position is derived from a real item instead of a fixed
            // index, so adding or reordering designer entries cannot silently move it somewhere unrelated.
            if (menuStrip1.Items.Count > 0 && menuStrip1.Items[0] is ToolStripMenuItem fileMenu)
            {
                int anchorIndex = fileMenu.DropDownItems.IndexOf(toolStripSeparator2);
                if (anchorIndex != -1)
                {
                    fileMenu.DropDownItems.Insert(anchorIndex, manualLoadItem);
                }
                else
                {
                    fileMenu.DropDownItems.Add(manualLoadItem);
                }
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

        /// <summary>
        /// Adds the Settings item to the File menu.
        /// </summary>
        private void SetupSettingsMenu()
        {
            if (menuStrip1 == null || menuStrip1.Items.Count == 0)
            {
                return;
            }

            if (!(menuStrip1.Items[0] is ToolStripMenuItem fileMenu))
            {
                return;
            }

            ToolStripMenuItem settingsItem = new ToolStripMenuItem(UiConstants.MenuSettings);
            settingsItem.Click += (s, e) => ShowSettingsForm();

            int exitIndex = fileMenu.DropDownItems.IndexOf(exitToolStripMenuItem);
            if (exitIndex != -1)
            {
                fileMenu.DropDownItems.Insert(exitIndex, settingsItem);
                fileMenu.DropDownItems.Insert(exitIndex + 1, new ToolStripSeparator());
            }
            else
            {
                fileMenu.DropDownItems.Add(settingsItem);
            }
        }

        #endregion
        #region Settings Dialog
        /// <summary>
        /// Opens the settings dialog. Confirmed values are saved and used by the next operation.
        /// </summary>
        private void ShowSettingsForm()
        {
            using (var form = new SettingsForm())
            {
                form.ShowDialog(this);
            }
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
                    // Read the two handles once: each property takes the engine lock, and a stop between the two
                    // reads would otherwise hand the analyzer a channel from one session and a sound from another.
                    FMOD.Channel currentChannel = _fmodManager.CurrentChannel;
                    FMOD.Sound currentSound = _fmodManager.CurrentSound;

                    // Pass the identity of the playing item so the analyzer's vectorscope reader can open
                    // its own handle. Fall back to the identity-less form when it is unavailable.
                    AudioInfo? currentInfo = _fmodManager.CurrentAudioInfo;
                    if (currentInfo != null)
                    {
                        _audioAnalyzer.AttachToAudio(
                            _fmodManager.CoreSystem,
                            currentChannel,
                            currentSound,
                            currentInfo.Value.SourcePath,
                            currentInfo.Value.FileOffset,
                            currentInfo.Value.Index,
                            _fmodManager.SyncLock,
                            _fmodManager.CreateSoundLivenessCheck(currentSound, currentChannel)
                        );
                    }
                    else
                    {
                        _audioAnalyzer.AttachToAudio(
                            _fmodManager.CoreSystem,
                            currentChannel,
                            currentSound,
                            null,
                            0,
                            -1,
                            _fmodManager.SyncLock,
                            _fmodManager.CreateSoundLivenessCheck(currentSound, currentChannel)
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
        #region Playback-Stop Detach Hook
        /// <summary>
        /// Detaches the analyzer when the manager reports that its playback session was torn down.
        /// </summary>
        /// <param name="sender">The manager that raised the event.</param>
        /// <param name="e">The event arguments.</param>
        /// <remarks>
        /// The event is raised outside the engine lock, but it can be raised from the playback thread or the UI
        /// tick, so the detach is marshalled to the UI thread. The analyzer only clears stale handles; the actual
        /// lifetime guard is its in-lock liveness check, so a delayed or lost notification cannot cause a native
        /// call on a released sound.
        /// </remarks>
        private void OnFmodPlaybackStopped(object sender, EventArgs e)
        {
            if (this.IsDisposed || _isClosing || !this.IsHandleCreated)
            {
                return;
            }

            try
            {
                this.BeginInvoke(new Action(() =>
                {
                    if (!_isClosing && _audioAnalyzer != null && !_audioAnalyzer.IsDisposed)
                    {
                        _audioAnalyzer.DetachFromAudio();
                    }
                }));
            }
            catch (InvalidOperationException)
            {
                // The window handle disappeared between the guard and the post.
            }
        }

        #endregion
        #endregion

    }
}