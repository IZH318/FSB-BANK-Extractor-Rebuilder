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
                        // The CSV is written as UTF-8 with a byte order mark so Excel detects the encoding and
                        // shows Korean or Japanese names correctly instead of mojibake.
                        await _extractionService.ExportToCsvAsync(treeViewInfo.Nodes, sfd.FileName, Encoding.UTF8);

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

    }
}