/**
 * @file FSB_BANK_Extractor_Rebuilder_CS_GUI.Extraction.cs
 * @brief Partial of the main form: Extraction & CSV Export.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>FSB_BANK_Extractor_Rebuilder_CS_GUI</c> class (the main window).
 * It holds the CSV export and the batch extraction operations, together with the save dialog and
 * extraction-location prompt they use.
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
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI
    {
        #region 9. Extraction & Rebuilding

        #region CSV Export
        /// <summary>
        /// Handles the Click event of the exportCsvToolStripMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private async void exportCsvToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!CanTouchUi || _currentState != ApplicationState.Idle)
            {
                return;
            }

            bool stateClaimed = false;
            try
            {
                if (treeViewInfo.Nodes.Count == 0)
                {
                    MessageBox.Show("Nothing to export.", UiConstants.MsgInfo, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                // Prompt the user for a save location.
                string defaultName = string.Format(FileConstants.NameFormatCsvExport, DateTime.Now);
                using (SaveFileDialog sfd = new SaveFileDialog { Filter = FileConstants.FilterCsv, FileName = defaultName })
                {
                    // Start next to the loaded bank instead of the folder the last dialog happened to use.
                    sfd.InitialDirectory = GetInitialSaveDirectory();

                    if (sfd.ShowDialog(this) == DialogResult.OK && CanTouchUi)
                    {
                        if (!TryBeginOperation(ApplicationState.Extracting))
                        {
                            return;
                        }
                        stateClaimed = true;
                        CancellationToken token = BeginCancellableJob();

                        try
                        {
                            // Delegate the export task to the ExtractionService.
                            // The CSV is written as UTF-8 with a byte order mark so Excel detects the encoding and
                            // shows Korean or Japanese names correctly instead of mojibake.
                            _jobTask = _extractionService.ExportToCsvAsync(treeViewInfo.Nodes, sfd.FileName, Encoding.UTF8, token);
                            await _jobTask;

                            // Show a detailed success message with the standardized format.
                            if (!_isClosing && !IsDisposed)
                            {
                                string successMessage = $"CSV Export Complete!\n\nSaved to:\n{sfd.FileName}";
                                MessageBox.Show(successMessage, UiConstants.MsgSuccess, MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }
                        }
                        finally
                        {
                            EndCancellableJob();
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                if (!_isClosing && !IsDisposed)
                {
                    MessageBox.Show(this, $"An unexpected error occurred while exporting to CSV:\n{ex.Message}", UiConstants.MsgExportError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                RestoreUiAfterError();
            }
            finally
            {
                if (stateClaimed && CanTouchUi && _currentState == ApplicationState.Extracting)
                {
                    SetApplicationState(ApplicationState.Idle);
                }
            }
        }

        #endregion
        #region Extraction & Exit Menu Handlers
        /// <summary>
        /// Handles the Click event of the extractCheckedToolStripMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private async void extractCheckedToolStripMenuItem_Click(object sender, EventArgs e)
        {
            // The task is tracked so the window close path can wait for it before releasing the FMOD systems.
            _jobTask = PerformExtractionAsync(onlyChecked: true);
            await _jobTask;
        }

        /// <summary>
        /// Handles the Click event of the extractAllToolStripMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private async void extractAllToolStripMenuItem_Click(object sender, EventArgs e)
        {
            // The task is tracked so the window close path can wait for it before releasing the FMOD systems.
            _jobTask = PerformExtractionAsync(onlyChecked: false);
            await _jobTask;
        }

        /// <summary>
        /// Handles the Click event of the exitToolStripMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void exitToolStripMenuItem_Click(object sender, EventArgs e)
        {
            this.Close();
        }

        #endregion
        #region Extraction Location Mode
        /// <summary>
        /// Handles the SelectedIndexChanged event of the cmbExtractLocation control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void CmbExtractLocation_SelectedIndexChanged(object sender, EventArgs e)
        {
            // Store the previous selection to revert if the user cancels.
            int previousIndex = (cmbExtractLocation.Tag is int idx) ? idx : 0;
            var selectedMode = (ExtractLocationMode)cmbExtractLocation.SelectedIndex;

            if (selectedMode == ExtractLocationMode.CustomPath)
            {
                if (!PromptForCustomExtractPath())
                {
                    if (!CanTouchUi)
                    {
                        return;
                    }

                    // If canceled, revert to the previous selection.
                    lblStatus.Text = "[INFO] Custom path selection cancelled.";
                    cmbExtractLocation.SelectedIndex = previousIndex;
                    return;
                }

                if (!CanTouchUi)
                {
                    return;
                }

                lblStatus.Text = $"[INFO] Custom extraction path set to: {_customExtractPath}";
            }

            // For other modes, just save the selection.
            cmbExtractLocation.Tag = (int)selectedMode;
            AppSettings.SaveExtractSettings(GetExtractModeName(selectedMode), _customExtractPath);
        }

        /// <summary>
        /// Maps the combo box mode to the name stored in the settings file.
        /// </summary>
        /// <param name="mode">The selected mode.</param>
        /// <returns>The canonical mode name.</returns>
        private static string GetExtractModeName(ExtractLocationMode mode)
        {
            switch (mode)
            {
                case ExtractLocationMode.CustomPath:
                    return "customPath";
                case ExtractLocationMode.AskEveryTime:
                    return "askEveryTime";
                default:
                    return "sameAsSource";
            }
        }

        /// <summary>
        /// Asks for a custom extraction folder and stores the answer.
        /// </summary>
        /// <returns><c>true</c> when a folder was chosen; <c>false</c> when the user cancelled.</returns>
        /// <remarks>
        /// This is a separate method because it is also called from the extraction start path when the saved folder
        /// disappeared. Re-entering the SelectedIndexChanged handler from there re-raised the same event, which could
        /// run the dialog a second time on top of itself.
        /// </remarks>
        private bool PromptForCustomExtractPath()
        {
            if (!CanTouchUi)
            {
                return false;
            }

            string picked = FolderPicker.ShowDialog(Handle, "Select a custom folder for all future extractions.");
            if (picked == null)
            {
                return false;
            }

            // The picker's own message loop can dispatch a close; do not touch the setting or the form after it.
            if (!CanTouchUi)
            {
                return false;
            }

            _customExtractPath = picked;
            // Remember the folder while the mode already points at a custom target.
            AppSettings.SaveExtractSettings(
                GetExtractModeName((ExtractLocationMode)cmbExtractLocation.SelectedIndex),
                _customExtractPath);
            return true;
        }

        /// <summary>
        /// Determines the base extraction path based on the user's selected mode.
        /// </summary>
        /// <returns>The selected base path, a special marker for "Same as Source", or null if the operation was cancelled.</returns>
        /// <remarks>
        /// Synchronous on purpose: the only work is showing a folder dialog, which runs its own modal message loop and
        /// has to happen on the UI thread anyway, so an asynchronous wrapper around it could not yield anything.
        /// </remarks>
        private string GetBasePathForExtraction()
        {
            var selectedMode = (ExtractLocationMode)cmbExtractLocation.SelectedIndex;
            string basePath = null;

            switch (selectedMode)
            {
                case ExtractLocationMode.AskEveryTime:
                {
                    // Show the explorer-style folder picker for each extraction.
                    string pickedPath = FolderPicker.ShowDialog(Handle, "Select a folder where the extracted files will be saved.");
                    if (pickedPath != null)
                    {
                        if (!CanTouchUi)
                        {
                            return null;
                        }

                        basePath = pickedPath;
                    }

                    break;
                }

                case ExtractLocationMode.CustomPath:
                    // Use the previously saved custom path.
                    if (string.IsNullOrEmpty(_customExtractPath) || !Directory.Exists(_customExtractPath))
                    {
                        // If the path is invalid, re-prompt the user through the helper rather than by re-raising the
                        // combo-box event, which used to re-enter this same handler.
                        MessageBox.Show(this, "The previously set custom path is no longer valid.\n\nPlease select a new one.", "Invalid Path", MessageBoxButtons.OK, MessageBoxIcon.Warning);

                        if (PromptForCustomExtractPath() && !string.IsNullOrEmpty(_customExtractPath))
                        {
                            if (!CanTouchUi)
                            {
                                return null;
                            }
                            basePath = _customExtractPath;
                        }
                        else
                        {
                            basePath = null;
                        }
                    }
                    else
                    {
                        basePath = _customExtractPath;
                    }
                    break;

                case ExtractLocationMode.SameAsSource:
                    // Return a special marker to indicate this mode.
                    return FileConstants.PathMarkerSameAsSource;
            }

            // If the user canceled the folder selection, return null.
            if ((selectedMode == ExtractLocationMode.AskEveryTime || selectedMode == ExtractLocationMode.CustomPath) && string.IsNullOrEmpty(basePath))
            {
                if (CanTouchUi)
                {
                    lblStatus.Text = UiConstants.StatusExtractionCancelled;
                }
                return null;
            }

            return basePath;
        }

        #endregion
        #region Batch Extraction Workflow
        /// <summary>
        /// Asynchronously performs the extraction process for selected or all audio items.
        /// </summary>
        /// <remarks>
        /// Processing steps:
        ///  1) Identify and collect all valid audio nodes for extraction.
        ///  2) Resolve the destination path based on user settings.
        ///  3) Initialize extraction state and progress monitoring.
        ///  4) Execute the batch extraction logic.
        ///  5) Report results and cleanup.
        /// </remarks>
        /// <param name="onlyChecked"><c>true</c> to extract only checked items; <c>false</c> to extract all.</param>
        /// <returns>A task that completes when the run finished, so the close path can wait for it.</returns>
        private async Task PerformExtractionAsync(bool onlyChecked)
        {
            // The whole body sits inside the try: it runs from an async void handler, so anything thrown before the
            // job started - collecting the nodes, resolving the destination folder - would otherwise reach the
            // application-level handler instead of the report shown below.
            bool stateClaimed = false;
            try
            {
                // A configured temporary folder is re-checked here: when it is gone the user is told with a
                // dialog and either continues in the default temp folder or stops this extraction.
                if (!AppSettings.EnsureUsable(this))
                {
                    return;
                }

                // Step 1: Collect the list of nodes to be extracted.
                // This filters the selection by checkbox state; checked extraction reads the backing
                // TreeNodes regardless of which view is currently visible.
                List<TreeNode> extractList = new List<TreeNode>();
                if (onlyChecked == false)
                {
                    FindCheckedAudioNodesRecursive(_originalNodes, extractList, false);
                }
                else
                {
                    // Collect from a single source of truth: the search results ListView now writes its
                    // check state back to the backing TreeNodes, so both views agree and the nodes can
                    // be used regardless of which view is currently visible.
                    if (treeViewInfo.Nodes.Count == 0)
                    {
                        return;
                    }
                    FindCheckedAudioNodesRecursive(treeViewInfo.Nodes, extractList, true);
                }

                if (extractList.Count == 0)
                {
                    if (_isClosing || IsDisposed) return;
                    MessageBox.Show("No audio items selected for extraction.", UiConstants.MsgInfo, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                // Step 2: Get the user-defined output path.
                // Abort early if the user cancels the directory selection dialog.
                string userSelectedPath = GetBasePathForExtraction();
                if (userSelectedPath == null)
                {
                    return;
                }

                // Determine the root path for the final report message.
                string reportRootPath = userSelectedPath;
                if (reportRootPath == FileConstants.PathMarkerSameAsSource)
                {
                    if (extractList.Count > 0 && extractList[0].Tag is AudioDataNode firstData)
                    {
                        reportRootPath = Path.GetDirectoryName(Utilities.GetDisplaySourcePath(firstData.CachedAudio));
                    }
                    else
                    {
                        reportRootPath = Directory.GetCurrentDirectory();
                    }
                }

                // Step 3: Claim the UI and prepare for extraction. The claim is atomic on the UI thread, so a click
                // that arrived while the folder picker was open cannot start a second run.
                if (!TryBeginOperation(ApplicationState.Extracting))
                {
                    return;
                }
                stateClaimed = true;

                _fmodManager.Stop();
                _extractionService.SetTotalFilesForSession(extractList.Count);

                // The status-bar Cancel button stops the run at the next item boundary.
                CancellationToken cancellationToken = BeginCancellableJob();

                try
                {
                    // Set up a progress handler for UI updates.
                    var progressHandler = new Progress<ProgressReport>(report =>
                    {
                        if (this.IsDisposed || !this.IsHandleCreated || _isClosing)
                        {
                            return;
                        }
                        if (_currentState != ApplicationState.Extracting)
                        {
                            return;
                        }

                        lblStatus.Text = report.Status;
                        ReportProgress(report.Percentage);
                    });

                    // Step 4: Delegate the extraction task to the ExtractionService.
                    // Captured before the await so the summary can tell the user whether a log was requested at all.
                    bool verboseLogRequested = chkVerboseLog.Checked;

                    var (successCount, failCount, skippedCount, totalBytes, failures) = await _extractionService.ExtractAsync(
                        extractList,
                        userSelectedPath,
                        verboseLogRequested,
                        progressHandler,
                        cancellationToken
                    );

                    // Step 5: Finalize process and report results.
                    if (_isClosing || IsDisposed)
                    {
                        return;
                    }

                    progressBar.Value = progressBar.Maximum;
                    SetApplicationState(ApplicationState.Idle);

                    // A cancelled run reports how much of it completed rather than pretending the whole set ran.
                    bool cancelled = cancellationToken.IsCancellationRequested;
                    string skippedStatusSuffix = skippedCount > 0 ? $", Skipped: {skippedCount}" : "";
                    lblStatus.Text = cancelled
                        ? $"{UiConstants.StatusExtractionCancelled} Success: {successCount}, Failed: {failCount}{skippedStatusSuffix}"
                        : $"[COMPLETE] Extraction finished. Success: {successCount}, Failed: {failCount}{skippedStatusSuffix}";

                    // Report the extracted volume in gigabytes once it reaches 1 GB, so the number stays readable.
                    string extractedSizeText = (totalBytes >= AppConstants.BytesToGigabytes)
                        ? $"{totalBytes / AppConstants.BytesToGigabytes:F2} GB"
                        : $"{totalBytes / AppConstants.BytesToMegabytes:F2} MB";

                    string reportMessage = (cancelled ? "Extraction Cancelled.\n\n" : "Process Complete!\n\n") +
                                           $"Total Processed: {extractList.Count}\n" +
                                           $"Success: {successCount}\n" +
                                           $"Failed: {failCount}\n" +
                                           (skippedCount > 0 ? $"Skipped: {skippedCount}\n" : "") +
                                           $"\nExtracted Size: {extractedSizeText}\n" +
                                           $"Elapsed Time: {_scanStopwatch.Elapsed:hh\\:mm\\:ss\\.ff}\n\n" +
                                           $"Output Location:\n{reportRootPath}";

                    // List the causes so a failure can be acted on; the full list is capped so the dialog stays readable.
                    if (failures != null && failures.Count > 0)
                    {
                        const int MaxListedFailures = 10;
                        reportMessage += "\n\nFailed items:";
                        for (int i = 0; i < failures.Count && i < MaxListedFailures; i++)
                        {
                            reportMessage += $"\n  - {failures[i]}";
                        }

                        if (failures.Count > MaxListedFailures)
                        {
                            // The pointer is only honest when a log was actually requested: with the checkbox off
                            // nothing was written, and the dialog used to send the user to a file that never existed.
                            reportMessage += verboseLogRequested
                                ? $"\n  ... and {failures.Count - MaxListedFailures} more (see the extraction log)."
                                : $"\n  ... and {failures.Count - MaxListedFailures} more.";
                        }
                    }

                    if (_isClosing || IsDisposed)
                    {
                        return;
                    }

                    MessageBoxIcon icon = failCount > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information;
                    MessageBox.Show(this, reportMessage, UiConstants.TitleExtractionReport, MessageBoxButtons.OK, icon);
                }
                finally
                {
                    EndCancellableJob();
                }
            }
            catch (Exception ex)
            {
                if (_isClosing || IsDisposed)
                {
                    return;
                }

                // An exception here used to escape an async void call and reached the application-level handler, which
                // announced that the program would close although it keeps running.
                lblStatus.Text = $"[ERROR] {ex.Message}";
                MessageBox.Show(this, $"An unexpected error occurred during extraction:\n{ex.Message}",
                    UiConstants.MsgExtractionError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
            finally
            {
                // Every exit (success, cancel, closing, exception) releases the claim. A closing form is left alone.
                if (stateClaimed && CanTouchUi && _currentState == ApplicationState.Extracting)
                {
                    SetApplicationState(ApplicationState.Idle, resetStatus: false);
                }
            }
        }

        #endregion
        #region Checked Node Collection
        /// <summary>
        /// Recursively finds all audio nodes, optionally filtering by their checked state.
        /// </summary>
        /// <param name="nodes">The collection of nodes to search through.</param>
        /// <param name="foundNodes">A list to store the found audio nodes.</param>
        /// <param name="onlyChecked"><c>true</c> to only add checked nodes; <c>false</c> to add all audio nodes.</param>
        private void FindCheckedAudioNodesRecursive(System.Collections.IEnumerable nodes, List<TreeNode> foundNodes, bool onlyChecked)
        {
            foreach (TreeNode n in nodes)
            {
                if (n.Tag is AudioDataNode && (!onlyChecked || n.Checked))
                {
                    foundNodes.Add(n);
                }
                if (n.Nodes.Count > 0)
                {
                    FindCheckedAudioNodesRecursive(n.Nodes, foundNodes, onlyChecked);
                }
            }
        }

        #endregion
        #endregion

    }
}