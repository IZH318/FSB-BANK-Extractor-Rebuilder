/**
 * @file FSB_BANK_Extractor_Rebuilder_CS_GUI.ContextMenus.cs
 * @brief Partial of the main form: Context Menus & Dialogs.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>FSB_BANK_Extractor_Rebuilder_CS_GUI</c> class (the main window).
 * It holds the context menus for the hierarchy tree, the single-file extraction, the rebuild
 * manager and the index-tool dialogs together with their click handlers.
 * The code is a verbatim move from the former single-file FSB_BANK_Extractor_Rebuilder_CS_GUI.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: x64, x86 Multi-Target
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-11
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI
    {
        #region 10. Context Menus & Dialogs

        #region Tree Expand & Collapse Commands
        /// <summary>
        /// Handles the Click event of the expandAllToolStripMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void expandAllToolStripMenuItem_Click(object sender, EventArgs e)
        {
            treeViewInfo.ExpandAll();
        }

        /// <summary>
        /// Handles the Click event of the collapseAllToolStripMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void collapseAllToolStripMenuItem_Click(object sender, EventArgs e)
        {
            treeViewInfo.CollapseAll();
        }

        #endregion
        #region Copy Commands
        /// <summary>
        /// Handles the Click event of the copyNameContextMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void copyNameContextMenuItem_Click(object sender, EventArgs e)
        {
            if (treeViewInfo.SelectedNode != null)
            {
                CopyToClipboard(treeViewInfo.SelectedNode.Text);
            }
        }

        /// <summary>
        /// Handles the Click event of the copyPathContextMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void copyPathContextMenuItem_Click(object sender, EventArgs e)
        {
            if (treeViewInfo.SelectedNode != null)
            {
                // The node's own source path, not the TreeView breadcrumb: pasting FullPath into Explorer never
                // resolved to a file.
                string path = treeViewInfo.SelectedNode.Tag is AudioDataNode audio
                    ? Utilities.GetDisplaySourcePath(audio.CachedAudio)
                    : treeViewInfo.SelectedNode.FullPath;
                CopyToClipboard(path);
            }
        }

        /// <summary>
        /// Handles the Click event of the copyGuidContextMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void copyGuidContextMenuItem_Click(object sender, EventArgs e)
        {
            if (treeViewInfo.SelectedNode?.Tag is NodeData d)
            {
                if (d is EventNode eventNode && eventNode.EventObject.isValid())
                {
                    eventNode.EventObject.getID(out GUID id);
                    CopyToClipboard(Utilities.GuidToString(id));
                }
                else if (d is BankNode bankNode && bankNode.BankObject.isValid())
                {
                    bankNode.BankObject.getID(out GUID id);
                    CopyToClipboard(Utilities.GuidToString(id));
                }
            }
        }

        #endregion
        #region Playback Commands
        /// <summary>
        /// Handles the Click event of the playContextMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void playContextMenuItem_Click(object sender, EventArgs e)
        {
            TogglePause();
        }

        /// <summary>
        /// Handles the Click event of the stopContextMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void stopContextMenuItem_Click(object sender, EventArgs e)
        {
            _fmodManager.Stop();
        }

        #endregion
        #region Single-File Extraction
        /// <summary>
        /// Handles the Click event of the extractContextMenuItem control.
        /// </summary>
        /// <remarks>
        /// Processing steps for single file extraction:
        ///  1) Verify that a valid audio node is selected.
        ///  2) Prompt the user for a save file path.
        ///  3) Initialize the UI state and a verbose logger if enabled.
        ///  4) Execute the asynchronous extraction via ExtractionService.
        ///  5) Process the result, log details, and provide user feedback.
        ///  6) Handle any exceptions and ensure final cleanup.
        /// </remarks>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private async void extractContextMenuItem_Click(object sender, EventArgs e)
        {
            if (!CanTouchUi || _currentState != ApplicationState.Idle)
            {
                return;
            }

            if (!AppSettings.EnsureUsable(this))
            {
                return;
            }

            // Initialize core variables for the single file extraction session.
            var selectedNode = treeViewInfo.SelectedNode;
            string finalFilePath = string.Empty;
            LogWriter localLogger = null;
            bool cancellableJobStarted = false;
            bool stateClaimed = false;
            string finalStatus = null;

            try
            {
                // Step 1: Verify that the selection is valid and contains audio data before proceeding.
                if (selectedNode?.Tag is AudioDataNode data)
                {
                    // Step 2: Open a Save File Dialog to define the output path for the WAV file.
                    using (var sfd = new SaveFileDialog())
                    {
                        // Set default file name and filters for the dialog.
                        sfd.Title = "Save Audio File";
                        sfd.Filter = FileConstants.FilterWav;
                        sfd.FileName = Utilities.SanitizeFileName(selectedNode.Text) + FileConstants.ExtWav;

                        // Open next to the container the sound came from rather than the OS's last-used folder.
                        sfd.InitialDirectory = GetInitialSaveDirectory(data);

                        // If the user confirms the save path.
                        if (sfd.ShowDialog(this) == DialogResult.OK && CanTouchUi)
                        {
                            finalFilePath = sfd.FileName;
                            string soundName = data.CachedAudio.Name;

                            // Step 3: Claim the Extracting state atomically, then initialize logging.
                            if (!TryBeginOperation(ApplicationState.Extracting))
                            {
                                return;
                            }
                            stateClaimed = true;
                            _fmodManager.Stop();

                            // A single decode can still take minutes on a large stream, so it is routed through the same
                            // cancellable-job pair the batch runs use: the status bar gains its Cancel button and the
                            // click is honoured below.
                            CancellationToken cancellationToken = BeginCancellableJob();
                            cancellableJobStarted = true;

                            // Initialize the detailed session logger if enabled. It is written to the shared "logs"
                            // folder beside the executable, like every other log, not next to the saved file.
                            if (chkVerboseLog.Checked)
                            {
                                string logFileName = string.Format(FileConstants.NameFormatExtractionLog, DateTime.Now);
                                localLogger = Utilities.CreateLogWriter(logFileName, out _);

                                // Write the standard log header for session identification.
                                localLogger.WriteTimestamped(LogConstants.SeparatorLine);
                                localLogger.WriteTimestamped($"[SESSION] Single File Extraction Log Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
                                localLogger.WriteTimestamped(LogConstants.SeparatorLine);
                                localLogger.WriteTimestamped($"[TOOL]    App Version:     {AppVersion} ({AppLastUpdate})");
                                localLogger.WriteTimestamped($"[TOOL]    Developer:       {AppDeveloper}");
                                localLogger.WriteTimestamped($"[ENGINE]  FMOD API:        {FmodFullVersion}");
                                localLogger.WriteTimestamped($"[SOURCE]  File:        {Utilities.GetDisplaySourcePath(data.CachedAudio)}");
                                localLogger.WriteTimestamped($"[SOURCE]  Sound:       {data.CachedAudio.Name} (Index: {data.CachedAudio.Index})");
                                localLogger.WriteTimestamped($"[SYSTEM]  OS Version:      {Environment.OSVersion}");
                                localLogger.WriteTimestamped($"[SYSTEM]  Processor Count: {Environment.ProcessorCount} Cores");
                                localLogger.WriteTimestamped($"[TARGET]  Output File:     {finalFilePath}");
                                localLogger.WriteTimestamped(LogConstants.SeparatorLine);
                                localLogger.WriteTimestamped("");
                                // The header is written without a timestamp so it lines up with the fifteen columns
                                // LogTSV emits; WriteTimestamped would prepend "timestamp | " and add a bogus first column.
                                localLogger.WriteVerbatim(ExtractionService.LOG_TSV_HEADER);
                            }

                            // Define a progress reporter to provide rich real-time feedback on the status bar.
                            var progressHandler = new Progress<ProgressReport>(report =>
                            {
                                // Ensure UI updates are only performed if the form is still alive.
                                if (this.IsDisposed || !this.IsHandleCreated || _isClosing)
                                {
                                    return;
                                }

                                // Construct a detailed status string for clarity. A negative percentage is the
                                // "status only" sentinel, which means the message carries no progress figure; it
                                // must not be printed as a number, and ReportProgress below leaves the bar alone.
                                string detailedStatus = report.Percentage < 0
                                    ? $"[EXTRACTING] {soundName} | {report.Status}"
                                    : $"[EXTRACTING] {soundName} | {report.Status} ({report.Percentage}%)";
                                lblStatus.Text = detailedStatus;

                                // Synchronize the progress bar value with the report, safely clamping to Maximum.
                                ReportProgress(report.Percentage);
                            });

                            // Step 4: Start the extraction process asynchronously on a background thread.
                            // The decode is tracked in _jobTask so the close path waits for it before the FMOD system is
                            // released, and the token is handed to the service, which decodes nothing for a request that
                            // is already cancelled and publishes nothing for one cancelled while it decodes.
                            if (cancellationToken.IsCancellationRequested)
                            {
                                finalStatus = UiConstants.StatusExtractionCancelled;
                                lblStatus.Text = finalStatus;
                                return;
                            }

                            Stopwatch sw = Stopwatch.StartNew();

                            if (_isClosing || IsDisposed)
                            {
                                return;
                            }

                            // The typed reference keeps the byte count the await below needs, while the field - declared
                            // as a plain Task - is what the close path waits on.
                            Task<long> singleExtractionTask = _extractionService.ExtractSingleWavAsync(data.CachedAudio, finalFilePath, progressHandler, true, cancellationToken);
                            _jobTask = singleExtractionTask;
                            long bytesWritten = await singleExtractionTask;
                            sw.Stop();

                            // Step 5: Process the result and provide final feedback to the user.
                            if (cancellationToken.IsCancellationRequested)
                            {
                                // The request was cancelled while it ran: the service publishes nothing, so the run is
                                // reported as cancelled instead of claiming success or failure.
                                finalStatus = UiConstants.StatusExtractionCancelled;
                                lblStatus.Text = finalStatus;
                            }
                            else if (bytesWritten >= 0)
                            {
                                // Log technical metadata if verbose logging is active.
                                if (localLogger != null)
                                {
                                    var details = data.GetDetails();

                                    // This local function safely extracts a specific detail value from a list.
                                    // It prevents repetitive code and handles cases where a detail might be missing.
                                    // - group: The category of the detail (e.g., "Format").
                                    // - propName: The name of the property to find (e.g., "Encoding").
                                    // - Returns: The found value as a string, or "N/A" if not found.
                                    string GetDetailValue(string group, string propName)
                                    {
                                        // The shared helper returns an empty string for a missing row; this log wants an
                                        // explicit marker, so the fallback stays here.
                                        string value = Utilities.GetDetailValue(details, group, propName);
                                        return string.IsNullOrEmpty(value) ? "N/A" : value;
                                    }

                                    var audioInfo = data.CachedAudio;

                                    localLogger.LogTSV(LogWriter.LogLevel.INFO,
                                        ExtractionService.SanitizeLogValue(Path.GetFileName(audioInfo.SourcePath)),
                                        ExtractionService.SanitizeLogValue(audioInfo.Name),
                                        "OK",
                                        ExtractionService.SanitizeLogValue(GetDetailValue("Format", "Encoding")),
                                        ExtractionService.SanitizeLogValue(GetDetailValue("Format", "Container")),
                                        ExtractionService.SanitizeLogValue(GetDetailValue("Format", "Channels")),
                                        ExtractionService.SanitizeLogValue(GetDetailValue("Format", "Bits")),
                                        ExtractionService.SanitizeLogValue(GetDetailValue("Format", "Frequency").Replace(" Hz", "")),
                                        ExtractionService.SanitizeLogValue(GetDetailValue("Time", "Duration (ms)")),
                                        ExtractionService.SanitizeLogValue(GetDetailValue("Looping", "Loop Range (ms)")),
                                        $"0x{audioInfo.DataOffset:X}",
                                        ExtractionService.SanitizeLogValue(finalFilePath),
                                        sw.ElapsedMilliseconds.ToString());
                                }

                                // Set a final summary status message on the bar.
                                double fileSizeMb = bytesWritten / AppConstants.BytesToMegabytes;
                                finalStatus = $"[COMPLETE] {soundName} | {fileSizeMb:F2} MB saved in {sw.Elapsed.TotalSeconds:F2}s";
                                lblStatus.Text = finalStatus;

                                if (_isClosing || IsDisposed)
                                {
                                    return;
                                }

                                // Show a modal completion message to the user.
                                MessageBox.Show($"File successfully saved to:\n{finalFilePath}", "Extraction Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }
                            else
                            {
                                if (_isClosing || IsDisposed)
                                {
                                    return;
                                }

                                // Update status and notify the user on failure.
                                finalStatus = $"[ERROR] Failed to extract: {soundName}";
                                lblStatus.Text = finalStatus;
                                MessageBox.Show("Failed to extract audio file.", UiConstants.MsgError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // Step 6: Capture and log any unexpected errors during the process.
                if (localLogger != null)
                {
                    localLogger.WriteTimestamped($"[ERROR] An exception occurred: {ex.Message}\n{ex.StackTrace}");
                }

                if (_isClosing || IsDisposed)
                {
                    return;
                }

                string context = $"Single file extraction of '{(selectedNode != null ? selectedNode.FullPath : "Unknown")}' to '{(string.IsNullOrEmpty(finalFilePath) ? "N/A" : finalFilePath)}'";
                string logFilePath = await LogOperationErrorAsync("Single File Extraction", new[] { (context, ex) });

                string userMessage = "An unexpected error occurred during extraction.\n\n"
                    + (string.IsNullOrEmpty(logFilePath)
                        ? "The technical details could not be saved to a log file."
                        : $"Technical details have been saved to the log file:\n{Path.GetFileName(logFilePath)}");
                MessageBox.Show(this, userMessage, UiConstants.MsgExtractionError, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                // The Cancel button is only meaningful while the job runs, so it is hidden on every exit path.
                if (cancellableJobStarted)
                {
                    EndCancellableJob();
                }

                // Reset the application to an Idle state and clean up the logger. The ready text is only restored when
                // no terminal message was produced, so a "[COMPLETE]", "[ERROR]" or "[CANCELLED]" line set above is not
                // erased by the reset. A claim that never succeeded leaves the previous state untouched.
                if (stateClaimed && CanTouchUi)
                {
                    SetApplicationState(ApplicationState.Idle, finalStatus == null);
                    if (finalStatus != null)
                    {
                        lblStatus.Text = finalStatus;
                    }
                }
                localLogger?.Dispose();
            }
        }

        #endregion
        #region Rebuild Manager Launch
        /// <summary>
        /// Handles the Click event of the RebuildManagerContextMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private async void RebuildManagerContextMenuItem_Click(object sender, EventArgs e)
        {
            if (!CanTouchUi || _currentState != ApplicationState.Idle)
            {
                return;
            }

            if (!AppSettings.EnsureUsable(this))
            {
                return;
            }

            try
            {
                TreeNode selectedNode = treeViewInfo.SelectedNode;
                if (selectedNode == null)
                {
                    return;
                }

                // Collect all audio items from the selected node and its children.
                List<AudioInfo> audioList = new List<AudioInfo>();
                AudioDataNode refNodeData = null;

                if (selectedNode.Tag is AudioDataNode singleAudio)
                {
                    audioList.Add(singleAudio.CachedAudio);
                    refNodeData = singleAudio;
                }
                else if (selectedNode.Tag is NodeData)
                {
                    // Recursive function to find all audio nodes under the selected container.
                    void CollectAudio(TreeNode parent)
                    {
                        foreach (TreeNode child in parent.Nodes)
                        {
                            if (child.Tag is AudioDataNode aNode)
                            {
                                audioList.Add(aNode.CachedAudio);
                                if (refNodeData == null)
                                {
                                    refNodeData = aNode;
                                }
                            }
                            if (child.Nodes.Count > 0)
                            {
                                CollectAudio(child);
                            }
                        }
                    }
                    CollectAudio(selectedNode);
                }

                if (audioList.Count == 0 || refNodeData == null)
                {
                    MessageBox.Show("No audio files found in selection to rebuild.", UiConstants.MsgInfo, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                // A rebuild patches exactly one FSB container. When the selection spans multiple containers, the
                // index-keyed replacement list would be applied to the wrong sounds, so such selections are rejected.
                var containerKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (AudioInfo collectedAudio in audioList)
                {
                    containerKeys.Add($"{collectedAudio.SourcePath}|{collectedAudio.FileOffset}");
                }

                if (containerKeys.Count > 1)
                {
                    MessageBox.Show("The selection contains more than one FSB container.\n\nPlease select a single FSB node before rebuilding.", UiConstants.MsgInvalidSelection, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // The capability profile is the single authority on which containers and codecs can be rebuilt: it
                // marks FSB1-4 as an in-place legacy patch, FSB5 CELT, GC-ADPCM and IMA ADPCM as codec-specific
                // splice paths, and the remaining rebuildable FSB5 codecs as fsbankcl targets (others are marked
                // unsupported). A separate hard-coded version gate used to sit here and refused FSB1/FSB2 even
                // though both the profile and the legacy service handle them.
                RebuildFormatProfile formatProfile = RebuildFormatProfile.Create(audioList);
                if (!formatProfile.CanRebuild)
                {
                    // The profile always carries a reason; Unsupported() is its only failing construction path.
                    MessageBox.Show(
                        string.IsNullOrEmpty(formatProfile.Reason)
                            ? "Rebuilding is not supported for this container."
                            : formatProfile.Reason,
                        UiConstants.MsgUnsupportedFormat,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return;
                }

                if (formatProfile.RequiresFsBank && !Utilities.IsFsBankAvailable())
                {
                    MessageBox.Show(
                        $"Rebuild tool '{AppConstants.FsBankExecutable}' not found.\n\nExpected path:\n{Utilities.GetFsBankToolPath()}",
                        UiConstants.MsgToolNotFound,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return;
                }

                // Determine the display name for the Rebuild Manager window.
                string bankName = Path.GetFileName(Utilities.GetDisplaySourcePath(refNodeData.CachedAudio));
                string fsbName = "";
                TreeNode parentNode = selectedNode.Tag is AudioDataNode ? selectedNode.Parent : selectedNode;

                if (parentNode != null && parentNode.Tag is FsbFileNode)
                {
                    fsbName = parentNode.Text;
                }
                else if (selectedNode.Tag is FsbFileNode)
                {
                    fsbName = selectedNode.Text;
                }

                string displayTargetName = string.IsNullOrEmpty(fsbName) ? bankName : $"{bankName} / {fsbName}";

                // Open the Rebuild Manager form.
                using (var mgr = new RebuildManagerForm(displayTargetName, audioList, _fmodManager.CoreSystem, _fmodManager.SyncLock))
                {
                    if (mgr.ShowDialog(this) == DialogResult.OK)
                    {
                        if (!CanTouchUi)
                        {
                            return;
                        }

                        var batchList = mgr.ResultBatchItems;
                        var options = mgr.ResultOptions;

                        // An empty batch is a deliberate "re-encode the originals with the selected format" request;
                        // the manager already confirmed it. The service handles it: the generic FSB5 path re-encodes
                        // the extracted originals in the selected format, while the legacy, CELT, IMA ADPCM, GC-ADPCM
                        // and MPEG paths deliver an unchanged copy; an unsupported codec returns a concrete reason.

                        // Prompt for save location and execute the rebuild process.
                        using (SaveFileDialog sfd = new SaveFileDialog { Filter = FileConstants.FilterFmodFiles, FileName = bankName })
                        {
                            // Start next to the source container instead of the OS's last-used folder.
                            sfd.InitialDirectory = GetInitialSaveDirectory(refNodeData);

                            string selectedPath = null;

                            // Keep asking until the user picks a destination that is not the loaded source container.
                            while (true)
                            {
                                if (sfd.ShowDialog(this) != DialogResult.OK)
                                {
                                    return;
                                }

                                // Compare against the container the user loaded. For an encrypted source the read
                                // path is a decrypted temporary copy, so comparing that would let the original
                                // container be overwritten.
                                if (!string.Equals(
                                    Path.GetFullPath(Utilities.GetDisplaySourcePath(refNodeData.CachedAudio)),
                                    Path.GetFullPath(sfd.FileName),
                                    StringComparison.OrdinalIgnoreCase))
                                {
                                    selectedPath = sfd.FileName;
                                    break;
                                }

                                MessageBox.Show(
                                    this,
                                    "The rebuilt file cannot overwrite the source container.\n\nPlease choose a different output path.",
                                    UiConstants.MsgInvalidSelection,
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Warning);
                            }

                            if (!CanTouchUi)
                            {
                                return;
                            }

                            _jobTask = ExecuteBatchRebuild(refNodeData, batchList, selectedPath, options);
                            await _jobTask;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                string context = $"Rebuild manager invocation for node '{(treeViewInfo.SelectedNode != null ? treeViewInfo.SelectedNode.Text : "Unknown")}'";
                string logFile = await LogOperationErrorAsync("Rebuild Manager", new[] { (context, ex) });
                string userMessage = "An unexpected error occurred while preparing or launching the rebuild manager.\n\n"
                    + (string.IsNullOrEmpty(logFile)
                        ? "The technical details could not be saved to a log file."
                        : $"Technical details have been saved to:\n{Path.GetFileName(logFile)}");
                if (CanTouchUi)
                {
                    MessageBox.Show(this, userMessage, UiConstants.MsgRebuildError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }

                // The rebuild releases its own cancellable job in its finally, so this only covers a setup failure
                // that happened before it was entered. The call is idempotent and never throws for a status strip the
                // close path already disposed.
                try
                {
                    EndCancellableJob();
                }
                catch (ObjectDisposedException)
                {
                }
                RestoreUiAfterError();
            }
        }

        #endregion
        #region Batch Rebuild Execution
        /// <summary>
        /// Asynchronously executes the batch rebuild process using the RebuildService.
        /// </summary>
        /// <remarks>
        /// Processing steps:
        ///  1) Initialize logger and subscribe to service events.
        ///  2) Delegate rebuilding to RebuildService (first attempt).
        ///  3) Handle "Oversize" scenarios by prompting user and retrying if necessary.
        ///  4) Finalize operation, cleanup resources, and update UI.
        /// The claim taken in step 1 is released by the single finally of this method, so a failure while the logger
        /// or the cancellable job is set up leaves neither the Cancel button nor the Rebuilding state behind. Every UI
        /// write is guarded by <c>CanTouchUi</c>, because a close that lands while the build is awaited disposes the
        /// status strip under this method.
        /// </remarks>
        /// <param name="refNode">A reference audio node used to get source file information.</param>
        /// <param name="batchList">A list of items to be replaced.</param>
        /// <param name="savePath">The final path to save the rebuilt file.</param>
        /// <param name="options">The rebuilding options (e.g., encoding format).</param>
        /// <returns>A task that completes when the rebuild finished, so the close path can wait for it.</returns>
        private async Task ExecuteBatchRebuild(AudioDataNode refNode, List<BatchItem> batchList, string savePath, RebuildOptions options)
        {
            // Step 1: Initialize environment and logging. The claim is atomic, so a second rebuild launched
            // behind the manager/save dialogs cannot take the UI while this one runs.
            if (!TryBeginOperation(ApplicationState.Rebuilding))
            {
                return;
            }

            // Everything below runs under the claim, so the claim is released by the finally of this method on every
            // exit path and not only by the ones that reach the build. A control the close path already disposed, or a
            // logger that could not be created, used to leave the Cancel button, its cancellation source and the
            // Rebuilding state behind.
            Action<string> onLogReceived = null;
            bool logHandlerSubscribed = false;
            CancellationToken cancellationToken = default(CancellationToken);

            // Initialize variables to track the state and result of the rebuild operation.
            bool success = false;
            RebuildResult result = null;

            try
            {
                _fmodManager.Stop();
                if (CanTouchUi)
                {
                    lblStatus.Text = "[INITIALIZING] Starting rebuild process...";
                }

                // Drop any reference to a logger left behind by a previous run so that a verbose-off run
                // cannot keep writing through a stale instance. Any live instance was already disposed in
                // the finally block of this method.
                _logger = null;

                // If verbose logging is enabled, initialize the logger with a standard header. The flag belongs to a
                // control, so it is only read while the form can still be touched. The log goes to the shared "logs"
                // folder beside the executable, not next to the rebuilt file, so every run's report is in one place.
                if (CanTouchUi && chkVerboseLog.Checked)
                {
                    try
                    {
                        string logFileName = string.Format(FileConstants.NameFormatRebuildLog, DateTime.Now);
                        _logger = Utilities.CreateLogWriter(logFileName, out _);

                        // Write the standard log header to provide context and maintain a consistent log format.
                        _logger.WriteTimestamped(LogConstants.SeparatorLine);
                        _logger.WriteTimestamped($"[SESSION] Rebuild Log Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
                        _logger.WriteTimestamped(LogConstants.SeparatorLine);
                        _logger.WriteTimestamped($"[TOOL]    App Version:     {AppVersion} ({AppLastUpdate})");
                        _logger.WriteTimestamped($"[TOOL]    Developer:       {AppDeveloper}");
                        _logger.WriteTimestamped($"[ENGINE]  FMOD API:        {FmodFullVersion}");
                        _logger.WriteTimestamped($"[SYSTEM]  OS Version:      {Environment.OSVersion}");
                        _logger.WriteTimestamped($"[SYSTEM]  Processor Count: {Environment.ProcessorCount} Cores");
                        _logger.WriteTimestamped($"[SOURCE]  Base File:       {Utilities.GetDisplaySourcePath(refNode.CachedAudio)}");
                        _logger.WriteTimestamped($"[SOURCE]  Offset:          0x{refNode.FsbChunkOffset:X}");
                        _logger.WriteTimestamped($"[TARGET]  Output File:     {savePath}");
                        _logger.WriteTimestamped($"[CONFIG]  Format:          {options.EncodingFormat}");
                        _logger.WriteTimestamped($"[CONFIG]  Quality:         {(options.EncodingFormat == SOUND_TYPE.VORBIS ? "Auto-Optimized" : "Fixed")}");
                        _logger.WriteTimestamped($"[CONFIG]  Replacements:    {batchList.Count} files");
                        _logger.WriteTimestamped(LogConstants.SeparatorLine);
                        _logger.WriteTimestamped("");
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed to initialize logger: {ex.Message}");
                    }
                }

                // Define a local handler for the log event to ensure proper subscription and unsubscription.
                onLogReceived = (msg) =>
                {
                    // This handler is now the single point of responsibility for formatting
                    // all log messages with a timestamp before writing them to the file.
                    if (_logger != null)
                    {
                        string formattedMessage = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} | {msg}";
                        _logger.WriteVerbatim(formattedMessage);
                    }

                    // Interactive GUI builds surface the duplicate warning to the user. Automated probes call
                    // RebuildService without this form, so they continue to receive the same message as a log only.
                    if (msg.IndexOf("FSOUND_DUPLICATE", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        try
                        {
                            if (!IsDisposed && IsHandleCreated)
                            {
                                BeginInvoke(new Action(() =>
                                {
                                    if (!IsDisposed)
                                    {
                                        MessageBox.Show(this, msg, "Duplicate Sub-sound",
                                            MessageBoxButtons.OK, MessageBoxIcon.Information);
                                    }
                                }));
                            }
                        }
                        catch (InvalidOperationException)
                        {
                        }
                    }
                };

                // Subscribe to the log event to capture detailed logs from the service.
                if (_logger != null)
                {
                    _rebuildService.OnLogReceived += onLogReceived;
                    logHandlerSubscribed = true;
                }

                // The token of the status-bar Cancel button is handed straight to the rebuild: the workflow
                // checks it between phases and between quality trials, and it is also bound to fsbankcl.exe, so
                // a build already running is killed and the trial in flight does not have to finish first.
                cancellationToken = BeginCancellableJob();

                // Step 2: Delegate the primary rebuild task to the RebuildService.
                // This includes setting up the progress reporting callback.
                var progressHandler = new Progress<ProgressReport>(report =>
                {
                    if (this.IsDisposed || !this.IsHandleCreated || _isClosing)
                    {
                        return;
                    }

                    if (_currentState != ApplicationState.Rebuilding)
                    {
                        return;
                    }

                    lblStatus.Text = report.Status;
                    ReportProgress(report.Percentage);
                });

                result = await _rebuildService.RebuildAsync(
                    refNode, batchList, savePath, options,
                    progressHandler,
                    forceOversize: false,
                    previousResult: null,
                    cancellationToken: cancellationToken
                );

                // Step 3: Handle oversized file scenarios.
                // If the rebuilt file is larger than the original, user confirmation is required to avoid corruption.
                if (result.Status == RebuildStatus.OversizedConfirmationNeeded)
                {
                    string warningMessage = "Rebuild Warning:\nThe resulting file is larger than the original.\n\n" +
                                            $" • Original Size: {result.OriginalFsbSize} bytes\n" +
                                            $" • New Size:      {result.NewFsbSize} bytes (+{result.NewFsbSize - result.OriginalFsbSize} bytes)\n\n" +
                                            "Patching this oversized FSB into a .bank file will likely corrupt it.\n\n" +
                                            "This is only safe if you are saving it as a standalone .fsb file.\n\n" +
                                            "Do you want to proceed and save the oversized file?";

                    // If the user confirms, retry the build with the forceOversize flag. A close that landed during the
                    // awaited rebuild leaves no window to ask in, so the run is then treated as a declined
                    // confirmation instead of touching a disposed form.
                    bool oversizeConfirmed = CanTouchUi
                        && MessageBox.Show(this, warningMessage, "Oversized File Warning", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;

                    if (oversizeConfirmed)
                    {
                        if (CanTouchUi)
                        {
                            lblStatus.Text = "[CONFIRMED] Retrying build with oversized file...";
                        }

                        result = await _rebuildService.RebuildAsync(
                            refNode, batchList, savePath, options,
                            progressHandler,
                            forceOversize: true,
                            previousResult: result,
                            cancellationToken: cancellationToken
                        );
                    }
                    else
                    {
                        // If the user cancels, update the status accordingly.
                        result.Status = RebuildStatus.CancelledByUser;
                        if (CanTouchUi)
                        {
                            lblStatus.Text = UiConstants.StatusRebuildCancelled;
                        }
                    }
                }

                // Update the success flag and log any final failure messages.
                success = result.Success;
                if (!success && result.Status != RebuildStatus.CancelledByUser)
                {
                    _logger?.WriteTimestamped($"[ERROR] Rebuild failed. Reason: {result.Message}");
                    if (CanTouchUi)
                    {
                        lblStatus.Text = "[FAILED] " + result.Message;
                    }
                }
            }
            catch (Exception ex)
            {
                if (_isClosing || IsDisposed)
                {
                    return;
                }

                // Catch any critical exceptions during the rebuild process and log the error.
                string logFile = await LogOperationErrorAsync("Rebuild Process", new[] { ("Batch Operation", ex) });
                if (CanTouchUi)
                {
                    string detailLine = string.IsNullOrEmpty(logFile)
                        ? "The details could not be saved to a log file."
                        : $"Details have been saved to:\n{logFile}";

                    MessageBox.Show(this, $"A critical error occurred during the rebuild process.\n\n{detailLine}", UiConstants.MsgRebuildError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                // The Cancel button is only meaningful while the job runs, so it is hidden on every exit path. A close
                // that landed during the awaited rebuild may already have disposed the status strip. The release runs
                // even when nothing was started, because the cancellation source is created before the first await
                // and a claim that is left behind keeps the next rebuild out.
                try
                {
                    EndCancellableJob();
                }
                catch (ObjectDisposedException)
                {
                }

                // Step 4: Finalize and cleanup.
                // Release the temporary workspace of this run before the log handler is dropped, so the service's
                // own report about a folder it could not remove still reaches the log file. A failed or cancelled
                // rebuild is released by the service, which also resolves a result that names no folder of its own
                // through the workspace the service tracked for the run, so cleanup no longer depends on
                // result.WorkspacePath being set. The oversize confirmation keeps its folder for the retry that reuses
                // previousResult.TemporaryFsbPath, and a successful build is released here because this form is the
                // last owner of its files.
                try
                {
                    await _rebuildService.ReleaseWorkspaceAsync(result, releaseSuccessful: true);
                }
                catch (Exception cleanupEx)
                {
                    // Cleanup never masks the outcome of the rebuild.
                    System.Diagnostics.Debug.WriteLine($"Failed to clean up the rebuild workspace: {cleanupEx.Message}");
                }

                // Unsubscribe by the handler reference that was actually added: a run without a verbose log never
                // subscribed, and a run whose logger was already cleared still has to drop the handler, otherwise the
                // service keeps calling it for every log line of the next rebuild.
                if (logHandlerSubscribed)
                {
                    _rebuildService.OnLogReceived -= onLogReceived;
                    logHandlerSubscribed = false;
                }

                // Record the end of the rebuild in the log before the logger is released below.
                if (_logger != null)
                {
                    _logger.WriteTimestamped("[INFO] Rebuild finished.");
                }

                // Release the log file handle once all writes above are done, so the log is flushed and
                // closed and a later run can never keep writing through this instance.
                if (_logger != null)
                {
                    try
                    {
                        _logger.Dispose();
                    }
                    catch (Exception logDisposeEx)
                    {
                        System.Diagnostics.Debug.WriteLine($"Failed to dispose logger: {logDisposeEx.Message}");
                    }
                    _logger = null;
                }

                // Update the UI based on the final result of the operation. A closing form must not be touched.
                if (CanTouchUi)
                {
                    progressBar.Value = success ? progressBar.Maximum : 0;
                    SetApplicationState(ApplicationState.Idle);

                    // A cancelled run is reported as cancelled, not as a failure, so the message matches what happened.
                    bool cancelled = cancellationToken.IsCancellationRequested
                        || (result != null && result.Status == RebuildStatus.CancelledByUser);
                    lblStatus.Text = cancelled
                        ? UiConstants.StatusRebuildCancelled
                        : (success ? "[COMPLETE] Rebuild successful." : "[ERROR] Rebuild failed or was cancelled.");
                }

                // The workspace is deleted above, so the large temporary WAVs are already unreachable. A collection
                // is issued here because the build allocated multi-megabyte byte arrays that are otherwise kept alive
                // until the next Gen2 pass. It runs off the UI thread: a full blocking collection plus a finalizer
                // drain on the UI thread froze the window right before the completion dialog, and the collection
                // does not need the message loop to be running. The body is guarded so an exception that used to be
                // caught by this method's outer catch cannot escape as an unobserved thread-pool exception.
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }
                    catch (Exception)
                    {
                        // A failed collection is only a missed memory-reclaim hint; it must not fail the rebuild.
                    }
                });

                // Show the final success message only after all cleanup and UI updates are complete.
                if (success && CanTouchUi)
                {
                    // A rebuild can succeed while reporting something the user has to know about - a rejected loop
                    // patch, a skipped sub-sound, or how many sub-sounds a same-codec splice replaced. An oversized
                    // container is not reported in the result: the user accepted it in the warning dialog above. The
                    // message used to be dropped, so a partial success was presented as a plain "Complete".
                    string detail = result != null && !string.IsNullOrWhiteSpace(result.Message)
                        ? "\n\n" + result.Message
                        : string.Empty;
                    MessageBox.Show($"Rebuild Complete!\n\nSaved to:\n{savePath}{detail}", UiConstants.MsgSuccess, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        #endregion
        #region Index Tool Dialog
        /// <summary>
        /// Handles the Click event of the IndexToolItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void IndexToolItem_Click(object sender, EventArgs e)
        {
            TreeNode targetNode = treeViewInfo.SelectedNode;
            if (targetNode == null)
            {
                return;
            }

            // If an audio node is selected, use its parent container.
            if (targetNode.Tag is AudioDataNode)
            {
                // A root-level audio node has no parent, so the index tools have no container to work on.
                if (targetNode.Parent == null)
                {
                    MessageBox.Show("Please select a file/folder that directly contains audio files.\n(e.g., an FSB node or a Bank node with audio)",
                        UiConstants.MsgInvalidSelection, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                targetNode = targetNode.Parent;
            }

            // Validate that the selected node is a valid container of audio files.
            bool isValidContainer = false;
            if (targetNode.Tag is BankNode || targetNode.Tag is FsbFileNode)
            {
                foreach (TreeNode child in targetNode.Nodes)
                {
                    if (child.Tag is AudioDataNode)
                    {
                        isValidContainer = true;
                        break;
                    }
                }
            }

            if (!isValidContainer)
            {
                MessageBox.Show("Please select a file/folder that directly contains audio files.\n(e.g., an FSB node or a Bank node with audio)",
                    UiConstants.MsgInvalidSelection, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Open the Index Tool form to get user input.
            using (var form = new IndexToolForm())
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    string input = form.InputString;
                    if (form.IsJumpMode)
                    {
                        // Jump to a specific index.
                        int target = ExtractFirstNumber(input);
                        if (target != -1)
                        {
                            PerformJumpToIndex(targetNode, target);
                        }
                        else
                        {
                            MessageBox.Show("Invalid number format for Jump.", UiConstants.MsgError, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }
                    else
                    {
                        // Select multiple items based on a range string.
                        bool tooLarge;
                        HashSet<int> targets = ParseRangeString(input, out tooLarge);
                        if (targets == null)
                        {
                            string message = tooLarge
                                ? $"The range expands to more than {ControlConstants.MaxIndexSelectionCount:N0} indices.\n\nPlease narrow the range."
                                : "Invalid range format. Use numbers and ranges such as: 1, 3, 5-10";
                            MessageBox.Show(
                                message,
                                UiConstants.MsgInvalidSelection,
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Warning);
                            return;
                        }
                        PerformSmartSelect(targetNode, targets);
                    }
                }
            }
        }

        #endregion
        #endregion

    }
}