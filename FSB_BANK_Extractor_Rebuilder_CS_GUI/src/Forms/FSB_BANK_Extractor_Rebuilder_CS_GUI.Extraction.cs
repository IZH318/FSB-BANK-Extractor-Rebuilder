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
 *  - Architecture: Any CPU (Tested primarily on x64)
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-06
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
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
                    if (sfd.ShowDialog() == DialogResult.OK)
                    {
                        // Delegate the export task to the ExtractionService.
                        await _extractionService.ExportToCsvAsync(treeViewInfo.Nodes, sfd.FileName);

                        // Show a detailed success message with the standardized format.
                        string successMessage = $"CSV Export Complete!\n\nSaved to: {sfd.FileName}";
                        MessageBox.Show(successMessage, UiConstants.MsgSuccess, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"An unexpected error occurred while exporting to CSV: {ex.Message}", UiConstants.MsgExportError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
        }

        #endregion
        #region Extraction & Exit Menu Handlers
        /// <summary>
        /// Handles the Click event of the extractCheckedToolStripMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void extractCheckedToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                PerformExtractionAsync(onlyChecked: true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"An unexpected error occurred during extraction: {ex.Message}", UiConstants.MsgExtractionError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
        }

        /// <summary>
        /// Handles the Click event of the extractAllToolStripMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void extractAllToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                PerformExtractionAsync(onlyChecked: false);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"An unexpected error occurred during extraction: {ex.Message}", UiConstants.MsgExtractionError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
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
                // Prompt the user to select a custom folder.
                using (var fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "Select a custom folder for all future extractions.";
                    if (!string.IsNullOrEmpty(_customExtractPath) && Directory.Exists(_customExtractPath))
                    {
                        fbd.SelectedPath = _customExtractPath;
                    }

                    if (fbd.ShowDialog() == DialogResult.OK)
                    {
                        // Save the selected path.
                        _customExtractPath = fbd.SelectedPath;
                        lblStatus.Text = $"[INFO] Custom extraction path set to: {_customExtractPath}";
                        cmbExtractLocation.Tag = (int)selectedMode;
                    }
                    else
                    {
                        // If canceled, revert to the previous selection.
                        lblStatus.Text = "[INFO] Custom path selection cancelled.";
                        cmbExtractLocation.SelectedIndex = previousIndex;
                    }
                }
            }
            else
            {
                // For other modes, just save the selection.
                cmbExtractLocation.Tag = (int)selectedMode;
            }
        }

        /// <summary>
        /// Determines the base extraction path based on the user's selected mode.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation. The task result contains the selected base path, a special marker for "Same as Source", or null if the operation was cancelled.</returns>
        private async Task<string> GetBasePathForExtractionAsync()
        {
            var selectedMode = (ExtractLocationMode)cmbExtractLocation.SelectedIndex;
            string basePath = null;

            switch (selectedMode)
            {
                case ExtractLocationMode.AskEveryTime:
                    // Show a folder browser dialog for each extraction.
                    using (var fbd = new FolderBrowserDialog())
                    {
                        fbd.Description = "Select a folder where the extracted files will be saved.";

                        if (fbd.ShowDialog() == DialogResult.OK)
                        {
                            basePath = fbd.SelectedPath;
                        }
                    }
                    break;

                case ExtractLocationMode.CustomPath:
                    // Use the previously saved custom path.
                    if (string.IsNullOrEmpty(_customExtractPath) || !Directory.Exists(_customExtractPath))
                    {
                        // If the path is invalid, re-prompt the user.
                        MessageBox.Show("The previously set custom path is no longer valid. Please select a new one.", "Invalid Path", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        CmbExtractLocation_SelectedIndexChanged(null, null);

                        if (string.IsNullOrEmpty(_customExtractPath) || !Directory.Exists(_customExtractPath))
                        {
                            basePath = null;
                        }
                        else
                        {
                            basePath = _customExtractPath;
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
                lblStatus.Text = UiConstants.StatusExtractionCancelled;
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
        private async void PerformExtractionAsync(bool onlyChecked)
        {
            // Step 1: Collect the list of nodes to be extracted.
            // This filters the selection by checkbox state only: the unchecked branch walks the whole loaded
            // set, the checked branch walks the TreeView nodes, so which view is visible plays no part.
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
                MessageBox.Show("No audio items selected for extraction.", UiConstants.MsgInfo, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // Step 2: Get the user-defined output path.
            // Abort early if the user cancels the directory selection dialog.
            string userSelectedPath = await GetBasePathForExtractionAsync();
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
                    reportRootPath = Path.GetDirectoryName(firstData.CachedAudio.SourcePath);
                }
                else
                {
                    reportRootPath = Directory.GetCurrentDirectory();
                }
            }

            // Step 3: Stop playback and prepare UI for extraction.
            _fmodManager.Stop();
            SetApplicationState(ApplicationState.Extracting);
            _extractionService.SetTotalFilesForSession(extractList.Count);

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
                if (report.Percentage >= 0)
                {
                    // Clamp value against Maximum to prevent crashes if Percentage exceeds 100 or Maximum is incorrect.
                    int safeValue = Math.Min(report.Percentage, progressBar.Maximum);
                    progressBar.Value = safeValue;
                }
            });

            // Step 4: Delegate the extraction task to the ExtractionService.
            var (successCount, failCount, totalBytes) = await _extractionService.ExtractAsync(
                extractList,
                userSelectedPath,
                chkVerboseLog.Checked,
                progressHandler
            );

            // Step 5: Finalize process and report results.
            progressBar.Value = progressBar.Maximum;
            SetApplicationState(ApplicationState.Idle);
            lblStatus.Text = $"[COMPLETE] Extraction finished. Success: {successCount}, Failed: {failCount}";

            // Report the extracted volume in gigabytes once it reaches 1 GB, so the number stays readable.
            string extractedSizeText = (totalBytes >= AppConstants.BytesToGigabytes)
                ? $"{totalBytes / AppConstants.BytesToGigabytes:F2} GB"
                : $"{totalBytes / AppConstants.BytesToMegabytes:F2} MB";

            string reportMessage = $"Process Complete!\n\n" +
                                   $"Total Processed: {extractList.Count}\n" +
                                   $"Success: {successCount}\n" +
                                   $"Failed: {failCount}\n\n" +
                                   $"Extracted Size: {extractedSizeText}\n" +
                                   $"Elapsed Time: {_scanStopwatch.Elapsed:hh\\:mm\\:ss\\.ff}\n\n" +
                                   $"Output Location:\n{reportRootPath}";

            MessageBoxIcon icon = failCount > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information;
            MessageBox.Show(reportMessage, UiConstants.TitleExtractionReport, MessageBoxButtons.OK, icon);

            SetApplicationState(ApplicationState.Idle);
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

        #region 10. Context Menus & Dialogs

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

        /// <summary>
        /// Handles the Click event of the copyNameContextMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void copyNameContextMenuItem_Click(object sender, EventArgs e)
        {
            if (treeViewInfo.SelectedNode != null)
            {
                Clipboard.SetText(treeViewInfo.SelectedNode.Text);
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
                Clipboard.SetText(treeViewInfo.SelectedNode.FullPath);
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
                    Clipboard.SetText(Utilities.GuidToString(id));
                }
                else if (d is BankNode bankNode && bankNode.BankObject.isValid())
                {
                    bankNode.BankObject.getID(out GUID id);
                    Clipboard.SetText(Utilities.GuidToString(id));
                }
            }
        }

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
            // Initialize core variables for the single file extraction session.
            var selectedNode = treeViewInfo.SelectedNode;
            string finalFilePath = string.Empty;
            LogWriter localLogger = null;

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

                        // If the user confirms the save path.
                        if (sfd.ShowDialog() == DialogResult.OK)
                        {
                            finalFilePath = sfd.FileName;
                            string outputDir = Path.GetDirectoryName(finalFilePath);
                            string soundName = data.CachedAudio.Name;

                            // Step 3: Transition the application to the Extracting state and initialize logging.
                            _fmodManager.Stop();
                            SetApplicationState(ApplicationState.Extracting);

                            // Initialize the detailed session logger if enabled.
                            if (chkVerboseLog.Checked)
                            {
                                string logFile = Path.Combine(outputDir, string.Format(FileConstants.NameFormatExtractionLog, DateTime.Now));
                                localLogger = new LogWriter(logFile);

                                // Write the standard log header for session identification.
                                localLogger.WriteRaw(LogConstants.SeparatorLine);
                                localLogger.WriteRaw($"[SESSION] Single File Extraction Log Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
                                localLogger.WriteRaw(LogConstants.SeparatorLine);
                                localLogger.WriteRaw($"[TOOL]    App Version:     {AppVersion} ({AppLastUpdate})");
                                localLogger.WriteRaw($"[TOOL]    Developer:       {AppDeveloper}");
                                localLogger.WriteRaw($"[ENGINE]  FMOD API:        {FmodFullVersion}");
                                localLogger.WriteRaw($"[SOURCE]  File:        {data.CachedAudio.SourcePath}");
                                localLogger.WriteRaw($"[SOURCE]  Sound:       {data.CachedAudio.Name} (Index: {data.CachedAudio.Index})");
                                localLogger.WriteRaw($"[SYSTEM]  OS Version:      {Environment.OSVersion}");
                                localLogger.WriteRaw($"[SYSTEM]  Processor Count: {Environment.ProcessorCount} Cores");
                                localLogger.WriteRaw($"[TARGET]  Output File:     {finalFilePath}");
                                localLogger.WriteRaw(LogConstants.SeparatorLine);
                                localLogger.WriteRaw("");
                                localLogger.WriteRaw(ExtractionService.LOG_TSV_HEADER);
                            }

                            // Define a progress reporter to provide rich real-time feedback on the status bar.
                            var progressHandler = new Progress<ProgressReport>(report =>
                            {
                                // Ensure UI updates are only performed if the form is still alive.
                                if (this.IsDisposed || !this.IsHandleCreated || _isClosing)
                                {
                                    return;
                                }

                                // Construct a detailed status string for clarity.
                                string detailedStatus = $"[EXTRACTING] {soundName} | {report.Status} ({report.Percentage}%)";
                                lblStatus.Text = detailedStatus;

                                // Synchronize the progress bar value with the report, safely clamping to Maximum.
                                if (report.Percentage >= 0)
                                {
                                    int safeValue = Math.Min(report.Percentage, progressBar.Maximum);
                                    progressBar.Value = safeValue;
                                }
                            });

                            // Step 4: Start the extraction process asynchronously on a background thread.
                            Stopwatch sw = Stopwatch.StartNew();
                            long bytesWritten = await _extractionService.ExtractSingleWavAsync(data.CachedAudio, finalFilePath, progressHandler);
                            sw.Stop();

                            // Step 5: Process the result and provide final feedback to the user.
                            if (bytesWritten >= 0)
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
                                        var foundDetail = details.FirstOrDefault(d => d.Key.Equals(group, StringComparison.OrdinalIgnoreCase) && d.Value.StartsWith(propName, StringComparison.OrdinalIgnoreCase));
                                        if (foundDetail.Equals(default(KeyValuePair<string, string>)))
                                        {
                                            return "N/A";
                                        }

                                        var parts = foundDetail.Value.Split(new[] { ':' }, 2);
                                        if (parts.Length > 1)
                                        {
                                            return parts[1].Trim();
                                        }
                                        return "N/A";
                                    }

                                    var audioInfo = data.CachedAudio;

                                    localLogger.LogTSV(LogWriter.LogLevel.INFO,
                                        Path.GetFileName(audioInfo.SourcePath), audioInfo.Name, "OK",
                                        GetDetailValue("Format", "Encoding"), GetDetailValue("Format", "Container"),
                                        GetDetailValue("Format", "Channels"), GetDetailValue("Format", "Bits"),
                                        GetDetailValue("Format", "Frequency").Replace(" Hz", ""), GetDetailValue("Time", "Duration (ms)"),
                                        GetDetailValue("Looping", "Loop Range (ms)"), $"0x{audioInfo.DataOffset:X}",
                                        finalFilePath, sw.ElapsedMilliseconds.ToString());
                                }

                                // Set a final summary status message on the bar.
                                double fileSizeMb = bytesWritten / AppConstants.BytesToMegabytes;
                                lblStatus.Text = $"[COMPLETE] {soundName} | {fileSizeMb:F2} MB saved in {sw.Elapsed.TotalSeconds:F2}s";

                                // Show a modal completion message to the user.
                                MessageBox.Show($"File successfully saved to:\n{finalFilePath}", "Extraction Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }
                            else
                            {
                                // Update status and notify the user on failure.
                                lblStatus.Text = $"[ERROR] Failed to extract: {soundName}";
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
                    localLogger.WriteRaw($"[ERROR] An exception occurred: {ex.Message}\n{ex.StackTrace}");
                }

                string context = $"Single file extraction of '{(selectedNode != null ? selectedNode.FullPath : "Unknown")}' to '{(string.IsNullOrEmpty(finalFilePath) ? "N/A" : finalFilePath)}'";
                string logFilePath = await LogOperationErrorAsync("Single File Extraction", new[] { (context, ex) });

                string userMessage = "An unexpected error occurred during extraction.\n\n" +
                                        $"Technical details have been saved to the log file:\n{Path.GetFileName(logFilePath)}";
                MessageBox.Show(this, userMessage, UiConstants.MsgExtractionError, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                // Reset the application to an Idle state and clean up the logger.
                SetApplicationState(ApplicationState.Idle);
                localLogger?.Dispose();
            }
        }

        /// <summary>
        /// Handles the Click event of the RebuildManagerContextMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void RebuildManagerContextMenuItem_Click(object sender, EventArgs e)
        {
            TreeNode selectedNode = treeViewInfo.SelectedNode;
            if (selectedNode == null)
            {
                return;
            }

            // Check if the required external tool exists.
            if (!File.Exists(AppConstants.FsBankExecutable))
            {
                MessageBox.Show($"Rebuild tool '{AppConstants.FsBankExecutable}' not found in the application directory.\nPlease place it alongside the extractor.", UiConstants.MsgToolNotFound, MessageBoxButtons.OK, MessageBoxIcon.Error);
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
                MessageBox.Show("The selection contains more than one FSB container.\nPlease select a single FSB node before rebuilding.", UiConstants.MsgInvalidSelection, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Rebuilding is only supported for FSB5 format.
            char fsbVersion = Utilities.GetFsbVersion(refNodeData.CachedAudio.SourcePath, refNodeData.FsbChunkOffset);
            if (fsbVersion != '5')
            {
                MessageBox.Show($"Rebuilding is only supported for FSB5 format files.\nThe selected container appears to be FSB version '{fsbVersion}'.", UiConstants.MsgUnsupportedFormat, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Determine the display name for the Rebuild Manager window.
            string bankName = Path.GetFileName(refNodeData.CachedAudio.SourcePath);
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
                    var batchList = mgr.ResultBatchItems;
                    var options = mgr.ResultOptions;

                    if (batchList.Count == 0)
                    {
                        return;
                    }

                    // Prompt for save location and execute the rebuild process.
                    using (SaveFileDialog sfd = new SaveFileDialog { Filter = FileConstants.FilterFmodFiles, FileName = bankName })
                    {
                        string selectedPath = null;

                        // Keep asking until the user picks a destination that is not the loaded source container.
                        while (true)
                        {
                            if (sfd.ShowDialog(this) != DialogResult.OK)
                            {
                                return;
                            }

                            if (!string.Equals(Path.GetFullPath(refNodeData.CachedAudio.SourcePath), Path.GetFullPath(sfd.FileName), StringComparison.OrdinalIgnoreCase))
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

                        ExecuteBatchRebuild(refNodeData, batchList, selectedPath, options);
                    }
                }
            }

            // Force garbage collection to clean up the large amount of UI objects generated by the RebuildManagerForm.
            // This addresses the issue where opening the menu repeatedly causes significant RAM accumulation.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }

        /// <summary>
        /// Asynchronously executes the batch rebuild process using the RebuildService.
        /// </summary>
        /// <remarks>
        /// Processing steps:
        ///  1) Initialize logger and subscribe to service events.
        ///  2) Delegate rebuilding to RebuildService (first attempt).
        ///  3) Handle "Oversize" scenarios by prompting user and retrying if necessary.
        ///  4) Finalize operation, cleanup resources, and update UI.
        /// </remarks>
        /// <param name="refNode">A reference audio node used to get source file information.</param>
        /// <param name="batchList">A list of items to be replaced.</param>
        /// <param name="savePath">The final path to save the rebuilt file.</param>
        /// <param name="options">The rebuilding options (e.g., encoding format).</param>
        private async void ExecuteBatchRebuild(AudioDataNode refNode, List<BatchItem> batchList, string savePath, RebuildOptions options)
        {
            // Step 1: Initialize environment and logging.
            // Stop playback and set state to Rebuilding to block other inputs.
            _fmodManager.Stop();
            SetApplicationState(ApplicationState.Rebuilding);
            lblStatus.Text = "[INITIALIZING] Starting rebuild process...";

            // Drop any reference to a logger left behind by a previous run so that a verbose-off run
            // cannot keep writing through a stale instance. Any live instance was already disposed in
            // the finally block of this method.
            _logger = null;

            // If verbose logging is enabled, initialize the logger with a standard header.
            if (chkVerboseLog.Checked)
            {
                try
                {
                    string outputDir = Path.GetDirectoryName(savePath);
                    string logFileName = string.Format(FileConstants.NameFormatRebuildLog, DateTime.Now);
                    string logPath = Path.Combine(outputDir, logFileName);
                    _logger = new LogWriter(logPath);

                    // Write the standard log header to provide context and maintain a consistent log format.
                    _logger.WriteRaw(LogConstants.SeparatorLine);
                    _logger.WriteRaw($"[SESSION] Rebuild Log Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
                    _logger.WriteRaw(LogConstants.SeparatorLine);
                    _logger.WriteRaw($"[TOOL]    App Version:     {AppVersion} ({AppLastUpdate})");
                    _logger.WriteRaw($"[TOOL]    Developer:       {AppDeveloper}");
                    _logger.WriteRaw($"[ENGINE]  FMOD API:        {FmodFullVersion}");
                    _logger.WriteRaw($"[SYSTEM]  OS Version:      {Environment.OSVersion}");
                    _logger.WriteRaw($"[SYSTEM]  Processor Count: {Environment.ProcessorCount} Cores");
                    _logger.WriteRaw($"[SOURCE]  Base File:       {refNode.CachedAudio.SourcePath}");
                    _logger.WriteRaw($"[SOURCE]  Offset:          0x{refNode.FsbChunkOffset:X}");
                    _logger.WriteRaw($"[TARGET]  Output File:     {savePath}");
                    _logger.WriteRaw($"[CONFIG]  Format:          {options.EncodingFormat}");
                    _logger.WriteRaw($"[CONFIG]  Quality:         {(options.EncodingFormat == SOUND_TYPE.VORBIS ? "Auto-Optimized" : "Fixed")}");
                    _logger.WriteRaw($"[CONFIG]  Replacements:    {batchList.Count} files");
                    _logger.WriteRaw(LogConstants.SeparatorLine);
                    _logger.WriteRaw("");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to initialize logger: {ex.Message}");
                }
            }

            // Define a local handler for the log event to ensure proper subscription and unsubscription.
            Action<string> onLogReceived = (msg) =>
            {
                // This handler is now the single point of responsibility for formatting
                // all log messages with a timestamp before writing them to the file.
                if (_logger != null)
                {
                    string formattedMessage = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} | {msg}";
                    _logger.WriteRawNoTimestamp(formattedMessage);
                }
            };

            // Subscribe to the log event to capture detailed logs from the service.
            if (_logger != null)
            {
                _rebuildService.OnLogReceived += onLogReceived;
            }

            // Initialize variables to track the state and result of the rebuild operation.
            bool success = false;
            RebuildResult result = null;

            try
            {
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
                    if (report.Percentage >= 0)
                    {
                        // Ensure the value does not exceed the current Maximum to avoid exceptions.
                        int safeValue = Math.Min(report.Percentage, progressBar.Maximum);
                        progressBar.Value = safeValue;
                    }
                });

                result = await _rebuildService.RebuildAsync(
                    refNode, batchList, savePath, options,
                    progressHandler,
                    forceOversize: false
                );

                // Step 3: Handle oversized file scenarios.
                // If the rebuilt file is larger than the original, user confirmation is required to avoid corruption.
                if (result.Status == RebuildStatus.OversizedConfirmationNeeded)
                {
                    string warningMessage = "Rebuild Warning: The resulting file is larger than the original.\n\n" +
                                            $" • Original Size: {result.OriginalFsbSize} bytes\n" +
                                            $" • New Size:      {result.NewFsbSize} bytes (+{result.NewFsbSize - result.OriginalFsbSize} bytes)\n\n" +
                                            "Patching this oversized FSB into a .bank file will likely corrupt it.\n" +
                                            "This is only safe if you are saving it as a standalone .fsb file.\n\n" +
                                            "Do you want to proceed and save the oversized file?";

                    // If the user confirms, retry the build with the forceOversize flag.
                    if (MessageBox.Show(this, warningMessage, "Oversized File Warning", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    {
                        lblStatus.Text = "[CONFIRMED] Retrying build with oversized file...";
                        Application.DoEvents();

                        result = await _rebuildService.RebuildAsync(
                            refNode, batchList, savePath, options,
                            progressHandler,
                            forceOversize: true,
                            previousResult: result
                        );
                    }
                    else
                    {
                        // If the user cancels, update the status accordingly.
                        result.Status = RebuildStatus.CancelledByUser;
                        lblStatus.Text = UiConstants.StatusRebuildCancelled;
                    }
                }

                // Update the success flag and log any final failure messages.
                success = result.Success;
                if (!success && result.Status != RebuildStatus.CancelledByUser)
                {
                    _logger?.WriteRaw($"[ERROR] Rebuild failed. Reason: {result.Message}");
                }
            }
            catch (Exception ex)
            {
                // Catch any critical exceptions during the rebuild process and log the error.
                string logFile = await LogOperationErrorAsync("Rebuild Process", new[] { ("Batch Operation", ex) });
                MessageBox.Show($"A critical error occurred during the rebuild process.\n\nDetails have been saved to:\n{logFile}", UiConstants.MsgRebuildError, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                // Step 4: Finalize and cleanup.
                // Unsubscribe from the log event to prevent memory leaks.
                if (_logger != null)
                {
                    _rebuildService.OnLogReceived -= onLogReceived;
                }

                // Clean up the temporary workspace directory.
                if (result != null && result.WorkspacePath != null && Directory.Exists(result.WorkspacePath))
                {
                    try
                    {
                        await Task.Run(() => Directory.Delete(result.WorkspacePath, true));
                    }
                    catch (Exception cleanupEx)
                    {
                        // Silently ignore cleanup errors to prevent issues if a file is locked or permissions are denied.
                        System.Diagnostics.Debug.WriteLine($"Failed to clean up workspace '{result.WorkspacePath}': {cleanupEx.Message}");
                    }
                }

                // Force garbage collection to release memory used by large byte arrays during the build.
                if (_logger != null)
                {
                    _logger.WriteRaw("[INFO] Forcing garbage collection to release memory...");
                }
                GC.Collect();
                GC.WaitForPendingFinalizers();
                if (_logger != null)
                {
                    _logger.WriteRaw("[INFO] Memory released.");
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

                // Update the UI based on the final result of the operation.
                progressBar.Value = success ? progressBar.Maximum : 0;
                SetApplicationState(ApplicationState.Idle);
                lblStatus.Text = success ? "[COMPLETE] Rebuild successful." : "[ERROR] Rebuild failed or was cancelled.";

                // Show the final success message only after all cleanup and UI updates are complete.
                if (success)
                {
                    MessageBox.Show($"Rebuild Complete!\n\nSaved to: {savePath}", UiConstants.MsgSuccess, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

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
                if (form.ShowDialog() == DialogResult.OK)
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
                        HashSet<int> targets = ParseRangeString(input);
                        if (targets == null)
                        {
                            MessageBox.Show(
                                $"The range expands to more than {ControlConstants.MaxIndexSelectionCount:N0} indices.\n\nPlease narrow the range.",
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

    }
}