/**
 * @file RebuildManagerForm.Events.cs
 * @brief Partial of the rebuild manager form: UI event handlers.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>RebuildManagerForm</c> class (the modal dialog for managing
 * single or batch audio file replacements before an FSB rebuild).
 * It holds the event handlers of the grid, the buttons and the format combo box, together
 * with the asynchronous folder scan used by the auto-match feature.
 * The code is a verbatim move from the former single-file RebuildManagerForm.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-17
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class RebuildManagerForm
    {
        #region 5. UI Event Handlers

        #region Grid Cell Interaction
        /// <summary>
        /// Handles the CellContentClick event of the dgvItems control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="DataGridViewCellEventArgs"/> instance containing the event data.</param>
        private async void dgvItems_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            // Ensure the click is on a valid row.
            if (e.RowIndex < 0)
            {
                return;
            }

            // A batch operation owns the form while it populates the grid or applies its matches. A row action
            // started in the middle of it used to leave a nested idle state behind, in which Start looked usable
            // while the apply loop was still writing rows.
            if (IsFormWorking)
            {
                return;
            }

            // The token source is read once into a local so the null check and the cancellation check below test the
            // same instance. Dispose only cancels the source and leaves the field pointing at it, so the instance is
            // never torn down and the null check cannot fire.
            CancellationTokenSource cts = _cts;
            if (cts == null || cts.IsCancellationRequested)
            {
                return;
            }

            try
            {
                string colName = dgvItems.Columns[e.ColumnIndex].Name;

                // Handle the click on the "Find" button to select a replacement file.
                if (colName == COL_BTN_FIND)
                {
                    using (OpenFileDialog ofd = new OpenFileDialog { Filter = "Audio Files|*.wav;*.ogg;*.mp3;*.flac" })
                    {
                        if (ofd.ShowDialog() == DialogResult.OK)
                        {
                            SetWorkingState(true, "[ANALYZING] Processing selected file...");
                            await SetRowStateAsync(dgvItems.Rows[e.RowIndex], ofd.FileName);
                            SetWorkingState(false, "[READY] Waiting for user input.");
                            UpdateWarningPanels();
                        }
                    }
                }
                // Handle the click on the "Reset" button to clear a replacement.
                else if (colName == COL_BTN_RESET)
                {
                    // A row that has not been initialised yet has no state cell value, so reading it as a string
                    // threw a NullReferenceException out of this async void handler.
                    string state = dgvItems.Rows[e.RowIndex].Cells[COL_STATE].Value?.ToString();
                    if (state != "[ORG]")
                    {
                        await SetRowStateAsync(dgvItems.Rows[e.RowIndex], null);
                        UpdateWarningPanels();
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // The form closed while the row was being updated; there is nothing left to report.
            }
            catch (Exception ex)
            {
                // An exception escaping an async void handler reaches the application-level handler, which reports a
                // fatal shutdown for what is a single failed row action.
                SetWorkingState(false, "[ERROR] " + ex.Message);
                UpdateWarningPanels();
            }
        }

        /// <summary>
        /// Handles the CellFormatting event of the dgvItems control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="DataGridViewCellFormattingEventArgs"/> instance containing the event data.</param>
        private void dgvItems_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            // Set a tooltip for the replacement path column to show the full path on hover.
            if (dgvItems.Columns[e.ColumnIndex].Name == COL_REPLACEMENT_PATH && e.Value != null)
            {
                dgvItems.Rows[e.RowIndex].Cells[e.ColumnIndex].ToolTipText = e.Value.ToString();
            }
        }

        #endregion
        #region Auto-Match Scan Workflow
        /// <summary>
        /// Handles the Click event of the btnAutoMatch control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        /// <remarks>
        /// Execution Flow:
        /// 1) Confirm the scan intent with the user.
        /// 2) Select the source directory via a FolderBrowserDialog.
        /// 3) Scan the folder asynchronously for exact and smart matches.
        /// 4) Present the results and determine the application strategy.
        /// 5) Apply the selected matches to the grid items.
        /// </remarks>
        private async void btnAutoMatch_Click(object sender, EventArgs e)
        {
            // The confirmation and the folder picker pump messages, so a second click could reach this handler while
            // the first one is still sitting in its dialog. The flag is taken before anything modal is shown.
            if (IsFormWorking)
            {
                return;
            }

            _busy = true;
            try
            {
                // Step 1: Confirm the scan intent with the user.
                // This prevents accidental starts of the potentially long-running scan process.
                if (MessageBox.Show(MSG_AUTO_MATCH_CONFIRM, "Confirm Auto-Match", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.No)
                {
                    return;
                }

                // Step 2: Select the source directory via a FolderBrowserDialog.
                using (var fbd = new FolderBrowserDialog { Description = "Select folder containing replacement audio files." })
                {
                    if (fbd.ShowDialog() != DialogResult.OK)
                    {
                        return;
                    }

                    // Dispose cancels the source, so it is read once here and every continuation below uses the local.
                    CancellationTokenSource cts = _cts;
                    if (cts == null)
                    {
                        return;
                    }

                    string originalTitle = this.Text;
                    SetWorkingState(true, "[SCANNING] Searching for matching files...");

                    try
                    {
                        // Step 3: Scan the folder asynchronously for exact and smart matches.
                        // Progress is reported to the visible status line, and to the window title for a foreground window.
                        var progress = new Progress<int>(percent =>
                        {
                            lblStatus.Text = $"[SCANNING] Searching for matching files... {percent}%";
                            this.Text = $"{originalTitle} - [SCANNING] {percent}%";
                        });

                        // Snapshot the grid on the UI thread: the scan runs on a worker and must not touch
                        // controls. The matches are mapped back to rows once the await returns.
                        var rowSnapshot = new List<(int Index, string InternalName)>(dgvItems.Rows.Count);
                        for (int i = 0; i < dgvItems.Rows.Count; i++)
                        {
                            rowSnapshot.Add((i, dgvItems.Rows[i].Cells[COL_INTERNAL_NAME].Value?.ToString() ?? string.Empty));
                        }

                        var (exactMatchesRaw, smartMatchesRaw) = await ScanAndMatchFilesAsync(fbd.SelectedPath, rowSnapshot, progress, cts.Token);

                        var exactMatches = new List<(DataGridViewRow Row, string Path)>();
                        foreach (var match in exactMatchesRaw)
                        {
                            if (match.RowIndex >= 0 && match.RowIndex < dgvItems.Rows.Count)
                            {
                                exactMatches.Add((dgvItems.Rows[match.RowIndex], match.Path));
                            }
                        }

                        var smartMatches = new List<(DataGridViewRow Row, string Path)>();
                        foreach (var match in smartMatchesRaw)
                        {
                            if (match.RowIndex >= 0 && match.RowIndex < dgvItems.Rows.Count)
                            {
                                smartMatches.Add((dgvItems.Rows[match.RowIndex], match.Path));
                            }
                        }

                        // Step 4: Present the results and determine the application strategy.
                        // If no matches are found, inform the user and exit early.
                        if (exactMatches.Count == 0 && smartMatches.Count == 0)
                        {
                            MessageBox.Show("No matching files found in the selected folder.", "Result", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            return;
                        }

                        var finalApplyList = new List<(DataGridViewRow Row, string Path)>();
                        StringBuilder msg = new StringBuilder("Scan Complete.\n\n");
                        msg.AppendLine($"• Exact Matches Found: {exactMatches.Count}");
                        msg.AppendLine($"• Smart Matches Found: {smartMatches.Count} (Suffix Ignored)\n");

                        DialogResult result;

                        // Differentiate between simple exact matches and mixed matches requiring user decision.
                        if (smartMatches.Count > 0)
                        {
                            msg.AppendLine("Smart Match allows using a single file (e.g., 'Sound.wav') for multiple variations (e.g., 'Sound_1', 'Sound_2').\n");
                            msg.AppendLine("Do you want to apply ALL matches (including Smart Matches)?");
                            msg.AppendLine("- Yes: Apply Exact + Smart Matches");
                            msg.AppendLine("- No: Apply Exact Matches Only");
                            msg.AppendLine("- Cancel: Do nothing");
                            result = MessageBox.Show(msg.ToString(), "Select Match Strategy", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);

                            if (result == DialogResult.Cancel)
                            {
                                return;
                            }

                            finalApplyList.AddRange(exactMatches);
                            if (result == DialogResult.Yes)
                            {
                                finalApplyList.AddRange(smartMatches);
                            }
                        }
                        else
                        {
                            msg.AppendLine("Do you want to apply these exact matches?");
                            result = MessageBox.Show(msg.ToString(), "Confirm Match", MessageBoxButtons.YesNo, MessageBoxIcon.Question);

                            if (result == DialogResult.No)
                            {
                                return;
                            }
                            finalApplyList.AddRange(exactMatches);
                        }

                        // Step 5: Apply the selected matches to the grid items.
                        if (finalApplyList.Count > 0)
                        {
                            // The working state is already held by this handler, so only the message changes here;
                            // entering it a second time would need a second exit that no path guarantees.
                            lblStatus.Text = $"[APPLYING] Updating {finalApplyList.Count} items...";

                            for (int i = 0; i < finalApplyList.Count; i++)
                            {
                                cts.Token.ThrowIfCancellationRequested();
                                var item = finalApplyList[i];
                                this.Text = $"{originalTitle} - [APPLYING] {(int)((float)(i + 1) / finalApplyList.Count * 100)}%";
                                lblStatus.Text = $"[APPLYING] Updating {i + 1} / {finalApplyList.Count}...";
                                await SetRowStateAsync(item.Row, item.Path);
                            }

                            UpdateWarningPanels();

                            // A matched file is only a suggestion until it has been analysed: a replacement that is
                            // missing or cannot be opened is marked [ERR] by SetRowStateAsync, so the count of the
                            // applied matches alone would claim success for rows the build will later reject.
                            int errorCount = 0;
                            int longCount = 0;
                            foreach (var item in finalApplyList)
                            {
                                string state = item.Row.Cells[COL_STATE].Value?.ToString();
                                if (state == "[ERR]")
                                {
                                    errorCount++;
                                }
                                else if (state == "[LONG]")
                                {
                                    longCount++;
                                }
                            }

                            if (errorCount > 0 || longCount > 0)
                            {
                                StringBuilder report = new StringBuilder(
                                    $"Applied {finalApplyList.Count - errorCount} of {finalApplyList.Count} replacements.");
                                if (errorCount > 0)
                                {
                                    report.Append($"\n\n{errorCount} file(s) could not be used and are marked [ERR]. Fix them before starting the build.");
                                }

                                if (longCount > 0)
                                {
                                    report.Append($"\n\n{longCount} file(s) are longer than the original. {MSG_LONG_BODY}");
                                }

                                MessageBox.Show(report.ToString(), "Result", MessageBoxButtons.OK,
                                    errorCount > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                            }
                            else
                            {
                                MessageBox.Show($"Successfully applied {finalApplyList.Count} replacements.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        // This exception is expected if the form is closed during the operation. Silently exit.
                    }
                    catch (Exception ex)
                    {
                        SetWorkingState(false, "[ERROR] " + ex.Message);
                        MessageBox.Show($"An error occurred during auto-match: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                    finally
                    {
                        SetWorkingState(false, "[READY] Waiting for user input.");
                        this.Text = originalTitle;
                    }
                }
            }
            finally
            {
                _busy = false;
            }
        }

        /// <summary>
        /// Asynchronously scans a folder for audio files that match the names of items in the grid.
        /// </summary>
        /// <param name="folder">The directory path to scan.</param>
        /// <param name="rows">A UI-thread snapshot of the grid contents (row index and internal name).</param>
        /// <param name="progress">An object to report progress back to the UI.</param>
        /// <param name="token">A cancellation token to observe.</param>
        /// <returns>A tuple containing lists of exact and smart matches found, addressed by row index.</returns>
        private Task<(List<(int RowIndex, string Path)> exactMatches, List<(int RowIndex, string Path)> smartMatches)> ScanAndMatchFilesAsync(string folder, IReadOnlyList<(int Index, string InternalName)> rows, IProgress<int> progress, CancellationToken token)
        {
            // Controls may only be read on the UI thread, so the caller passes a snapshot of the grid
            // and the scan works purely on managed strings. Results are addressed by row index and the
            // caller maps them back to rows after the await.
            return Task.Run(() =>
            {
                var exactMatches = new List<(int RowIndex, string Path)>();
                var smartMatches = new List<(int RowIndex, string Path)>();
                Regex suffixRegex = new Regex(REGEX_SUFFIX_PATTERN, RegexOptions.Compiled);

                // The folder is listed once and matched in memory. Probing every candidate with File.Exists cost seven
                // round trips per row and, worse, reported a present file as missing as soon as the combined path ran
                // past MAX_PATH. A name that differs only in case is the same file on Windows, so the lookup is
                // case-insensitive.
                var folderIndex = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in Directory.EnumerateFiles(folder))
                {
                    token.ThrowIfCancellationRequested();

                    string fileName = Path.GetFileName(file);
                    if (!folderIndex.ContainsKey(fileName))
                    {
                        folderIndex[fileName] = file;
                    }
                }

                for (int i = 0; i < rows.Count; i++)
                {
                    token.ThrowIfCancellationRequested();

                    int rowIndex = rows[i].Index;
                    string internalName = rows[i].InternalName;
                    if (string.IsNullOrWhiteSpace(internalName))
                    {
                        continue;
                    }
                    bool exactFound = false;

                    // Report progress periodically to update the UI.
                    if (i % 20 == 0 || i == rows.Count - 1)
                    {
                        int percent = (int)(((float)i + 1) / rows.Count * 100);
                        progress.Report(percent);
                    }

                    // Check for an exact name match (e.g., "Sound_01.wav"). The internal name is sanitised first: an
                    // FSB may carry characters that are illegal in a file name, which made Path.Combine throw.
                    string safeName = Utilities.SanitizeFileName(internalName);
                    foreach (var ext in SupportedExtensions)
                    {
                        if (folderIndex.TryGetValue(safeName + ext, out string candidate))
                        {
                            exactMatches.Add((rowIndex, candidate));
                            exactFound = true;
                            break;
                        }
                    }

                    // If no exact match, check for a smart match (e.g., "Sound_01" matches "Sound.wav").
                    if (!exactFound && suffixRegex.IsMatch(safeName))
                    {
                        string baseName = suffixRegex.Replace(safeName, "");
                        foreach (var ext in SupportedExtensions)
                        {
                            if (folderIndex.TryGetValue(baseName + ext, out string baseCandidate))
                            {
                                smartMatches.Add((rowIndex, baseCandidate));
                                break;
                            }
                        }
                    }
                }

                return (exactMatches, smartMatches);
            }, token);
        }

        #endregion
        #region Clear Actions
        /// <summary>
        /// Handles the Click event of the btnClearAll control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private async void btnClearAll_Click(object sender, EventArgs e)
        {
            // The confirmation pumps messages, so a second click would re-enter this handler and run a nested reset.
            if (IsFormWorking)
            {
                return;
            }

            _busy = true;
            try
            {
                // Confirm the reset action with the user.
                if (MessageBox.Show("Are you sure you want to reset all replacements?", "Confirm Reset", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                {
                    return;
                }

                // Read once: Dispose cancels the source while a continuation below may still be pending.
                CancellationTokenSource cts = _cts;
                if (cts == null)
                {
                    return;
                }

                SetWorkingState(true, "[RESETTING] Clearing all replacements...");
                try
                {
                    foreach (DataGridViewRow row in dgvItems.Rows)
                    {
                        if (cts.IsCancellationRequested)
                        {
                            break;
                        }
                        await SetRowStateAsync(row, null);
                    }
                }
                finally
                {
                    // Released on the cancel path too: the working state is reference-counted, and an exit that is
                    // skipped here leaves the dialog refusing every later operation.
                    SetWorkingState(false, "[READY] Waiting for user input.");
                }

                UpdateWarningPanels();
            }
            catch (OperationCanceledException)
            {
                // The form closed during the reset; the row loop already stopped and nothing is left to report.
            }
            finally
            {
                _busy = false;
            }
        }

        #endregion
        #region Cancel Action
        /// <summary>
        /// Handles the Click event of the btnCancel control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void BtnCancel_Click(object sender, EventArgs e)
        {
            // Cancel and Esc are the answer to "discard the configuration?", so the close guard must stay silent.
            _cancelRequested = true;
        }

        #endregion
        #region Build Start
        /// <summary>
        /// Handles the Click event of the btnStart control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void btnStart_Click(object sender, EventArgs e)
        {
            // The grid is still being populated or applied, so its state cells would be read half written and the
            // build would run without the replacements that are about to be set on it.
            if (IsFormWorking)
            {
                this.DialogResult = DialogResult.None;
                return;
            }

            ResultOptions.ForcedCeltLibVersion = 0;
            if (_isCeltVersionInconclusive)
            {
                DialogResult choice = MessageBox.Show(
                    "The libcelt revision (0.6.1 vs 0.11.0) could not be confirmed.\n\n" +
                    "Yes = force 0.6.1\nNo = force 0.11.0\nCancel = abort the rebuild",
                    "CELT revision", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);

                if (choice == DialogResult.Cancel)
                {
                    DialogResult = DialogResult.None;
                    return;
                }

                ResultOptions.ForcedCeltLibVersion = choice == DialogResult.Yes ? 0x80000009u : 0x80000010u;
            }

            ResultBatchItems.Clear();
            // FSB5 CELT sources keep their source codec; RebuildService.Fsb5Celt ignores this value for them.
            ResultOptions.EncodingFormat = (SOUND_TYPE)cmbFormat.SelectedItem;
            ResultOptions.Quality = 100; // Quality is determined by the binary search later.
            int longWarningCount = 0;
            int errorCount = 0;

            // Collect all modified items from the grid and perform validation.
            foreach (DataGridViewRow row in dgvItems.Rows)
            {
                // PopulateDataAsync yields every 256 rows, so a row the population has not reached yet has no state
                // value at all. Pressing Enter (the accept button) while the grid was still filling threw a
                // NullReferenceException out of this handler.
                string state = row.Cells[COL_STATE].Value?.ToString();

                // A row without a state carries no replacement either, so it is skipped instead of being treated as one.
                if (string.IsNullOrEmpty(state) || state == "[ORG]")
                {
                    continue;
                }

                if (state == "[LONG]")
                {
                    longWarningCount++;
                }

                if (state == "[ERR]")
                {
                    errorCount++;
                }

                // Add the item to the batch list if it has been modified.
                ResultBatchItems.Add(new BatchItem
                {
                    TargetIndex = ((AudioInfo)row.Tag).Index,
                    NewFilePath = row.Cells[COL_REPLACEMENT_PATH].Value?.ToString() ?? string.Empty
                });
            }

            // Prevent the build from starting if there are validation errors.
            if (errorCount > 0)
            {
                MessageBox.Show($"There are {errorCount} file(s) with errors (invalid or not found).\nPlease fix them before starting the build.", "Build Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                this.DialogResult = DialogResult.None;
                return;
            }

            // Show a final warning if any replacement files are longer than the originals.
            if (longWarningCount > 0)
            {
                string msg = $"{longWarningCount} items exceed original duration.\n\n{MSG_LONG_BODY}\n\nDo you want to continue anyway?";
                if (MessageBox.Show(msg, "Length Exceeded Warning", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.No)
                {
                    this.DialogResult = DialogResult.None;
                    return;
                }
            }

            // Confirm with the user if no replacements are selected, as this will only re-encode the original files.
            if (ResultBatchItems.Count == 0)
            {
                if (MessageBox.Show("No items selected for replacement.\n\nThis will rebuild the FSB with original files using the new encoding format. Proceed?", "Confirm Rebuild", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.No)
                {
                    this.DialogResult = DialogResult.None;
                    return;
                }
            }

            // Provide the final confirmation that carries the backup reminder. The rebuild writes a separate output
            // file and RebuildService refuses an output path that equals the loaded source container, so the original
            // file is not overwritten; only the file at the chosen output path can be.
            if (MessageBox.Show(MSG_BACKUP_WARNING, "Final Confirmation: Backup Warning", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.No)
            {
                this.DialogResult = DialogResult.None;
                return;
            }

            // Every check passed, so the dialog is closing to build: the configuration is being consumed, not discarded.
            _buildStarted = true;
        }

        #endregion
        #region Format Combo Selection & Drawing
        /// <summary>
        /// Handles the SelectedIndexChanged event of the cmbFormat control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void CmbFormat_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (cmbFormat.SelectedItem == null)
            {
                return;
            }

            // A locked CELT source keeps the source codec; never let a selection event replace the explanation.
            if (_isFsb5CeltSource)
            {
                lblFormatInfo.Text = GetCeltFormatText();
                return;
            }

            SOUND_TYPE type = (SOUND_TYPE)cmbFormat.SelectedItem;

            if (type == SOUND_TYPE.VORBIS)
            {
                lblFormatInfo.Text = "Quality will be automatically adjusted to fit within the original file size limits. (Recommended)";
            }
            else if (type == SOUND_TYPE.FADPCM)
            {
                lblFormatInfo.Text = "Uses fixed-quality compression (FADPCM). Faster encoding, but may have lower quality than Vorbis.";
            }
            else
            {
                lblFormatInfo.Text = "Uncompressed PCM data. WARNING: File size will be very large. Use only if necessary.";
            }
        }

        /// <summary>
        /// Handles the DrawItem event of the cmbFormat control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="DrawItemEventArgs"/> instance containing the event data.</param>
        private void CmbFormat_DrawItem(object sender, DrawItemEventArgs e)
        {
            // Custom drawing is required to display "PCM" instead of the internal FMOD enum name "USER".
            e.DrawBackground();
            if (e.Index >= 0)
            {
                SOUND_TYPE type = (SOUND_TYPE)cmbFormat.Items[e.Index];
                string text = _isFsb5CeltSource && e.Index == cmbFormat.SelectedIndex
                    ? "CELT (source)"
                    : type == SOUND_TYPE.USER ? "PCM" : type.ToString();
                using (Brush brush = new SolidBrush(e.ForeColor))
                {
                    e.Graphics.DrawString(text, e.Font, brush, e.Bounds);
                }
            }
            e.DrawFocusRectangle();
        }

        #endregion
        #endregion
    }
}