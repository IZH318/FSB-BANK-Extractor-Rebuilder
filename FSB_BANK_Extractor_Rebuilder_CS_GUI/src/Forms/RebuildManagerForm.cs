/**
 * @file RebuildManagerForm.cs
 * @brief Provides an integrated GUI for managing FMOD audio replacements in both single and batch modes.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This form serves as a modal dialog for users to specify audio file replacements before rebuilding an FSB container.
 * It validates the duration of replacement files against the originals and provides clear warnings to the user.
 * All file I/O and analysis operations are performed asynchronously to maintain UI responsiveness.
 *
 * Key Features:
 *  - Batch & Single Item Replacement: Manages one or more audio file replacements in a DataGridView.
 *  - Real-time Duration Validation: Asynchronously checks if replacement audio is longer or shorter than the original.
 *  - Auto-Match Functionality: Scans a folder to automatically find and suggest replacement files.
 *  - Robust Error Handling: Uses explicit FMOD.RESULT checking and CancellationTokens for thread safety.
 *  - Resource Management: Implements the IDisposable pattern to correctly release FMOD systems and tasks.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (Studio API minor release, build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Last Update: 2025-12-15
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
using FMOD;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class RebuildManagerForm : Form
    {
        #region 1. Public Properties & Fields

        public List<BatchItem> ResultBatchItems { get; private set; }
        public RebuildOptions ResultOptions { get; private set; }

        private readonly List<AudioInfo> _sourceList;
        private readonly string _containerName;

        private FMOD.System _coreSystem;
        private readonly object _fmodLock;

        private CancellationTokenSource _cts;

        #endregion

        #region 2. Constants

        private const string MSG_LONG_BODY = "Proceeding may cause unexpected behavior with game event timelines or looping, as these often rely on the original audio's duration. Stability is not guaranteed.";
        private const string MSG_SHORT_BODY = "NOTE: The new audio is SHORTER. The remaining time might be filled with silence, which could affect looping behavior.";
        private const string MSG_LOOP_BODY = "This sound has loop points based on the original timeline.\nThe loop may behave unexpectedly if the new audio's length is different.";

        private const string OK_MSG_LONG = "OK: No items exceed their original duration.";
        private const string OK_MSG_SHORT = "OK: No items are shorter than their original.";
        private const string OK_MSG_LOOP = "OK: No potential looping issues detected based on duration changes.";

        #endregion

        #region 3. Initialization & Cleanup

        public RebuildManagerForm(string containerName, List<AudioInfo> audioItems, FMOD.System sharedCoreSystem, object syncLock)
        {
            _containerName = containerName;
            _sourceList = audioItems;
            ResultOptions = new RebuildOptions();
            ResultBatchItems = new List<BatchItem>();

            _cts = new CancellationTokenSource();
            _coreSystem = sharedCoreSystem;
            _fmodLock = syncLock;

            InitializeComponent();

            this.Load += RebuildManagerForm_Load;

            this.Text = "Rebuild Manager";
            lblTarget.Text = $"Target: {_containerName}";

            InitializeGrid();
            PopulateFormatComboBox();
            UpdateWarningPanels();
        }

        private async void RebuildManagerForm_Load(object sender, EventArgs e)
        {
            try
            {
                await PopulateDataAsync(_cts.Token);
            }
            catch (OperationCanceledException)
            {
                // Ignore if the form is closed while loading.
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_cts != null)
                {
                    _cts.Cancel();
                    _cts.Dispose();
                    _cts = null;
                }

                if (components != null)
                {
                    components.Dispose();
                }
            }
            base.Dispose(disposing);
        }

        private void InitializeGrid()
        {
            dgvItems.Columns.Clear();

            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "colIdx",
                HeaderText = "IDX",
                Width = 40,
                ReadOnly = true,
                Frozen = true
            });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "colInternalName",
                HeaderText = "Internal Name",
                Width = 150,
                ReadOnly = true,
                Frozen = true
            });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "colOriginalInfo",
                HeaderText = "Original Info",
                Width = 130,
                ReadOnly = true,
                Frozen = true
            });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "colReplacementPath",
                HeaderText = "Replacement File (Path)",
                ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill
            });
            dgvItems.Columns.Add(new DataGridViewButtonColumn
            {
                Name = "colBtnFind",
                HeaderText = "Edit",
                Text = "...",
                UseColumnTextForButtonValue = true,
                Width = 40
            });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "colState",
                HeaderText = "State",
                Width = 60,
                ReadOnly = true,
                DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter }
            });
            dgvItems.Columns.Add(new DataGridViewButtonColumn
            {
                Name = "colBtnReset",
                HeaderText = "Reset",
                Text = "X",
                UseColumnTextForButtonValue = true,
                Width = 40,
                DefaultCellStyle = { ForeColor = Color.Red }
            });
        }

        private void PopulateFormatComboBox()
        {
            cmbFormat.Items.Add(SOUND_TYPE.VORBIS);
            cmbFormat.Items.Add(SOUND_TYPE.FADPCM);
            cmbFormat.Items.Add(SOUND_TYPE.USER); // Represents PCM.
            cmbFormat.SelectedIndex = 0;
            cmbFormat.DrawMode = DrawMode.OwnerDrawFixed;
            cmbFormat.DrawItem += CmbFormat_DrawItem;
            cmbFormat.SelectedIndexChanged += CmbFormat_SelectedIndexChanged;
            CmbFormat_SelectedIndexChanged(null, null);
        }

        #endregion

        #region 4. Core Logic (Data & State Management)

        private async Task PopulateDataAsync(CancellationToken token)
        {
            SetWorkingState(true, "[LOADING] Loading items...");
            dgvItems.Rows.Clear();
            if (_sourceList.Count > 0)
            {
                dgvItems.RowCount = _sourceList.Count;
            }

            for (int i = 0; i < _sourceList.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                var audio = _sourceList[i];
                DataGridViewRow row = dgvItems.Rows[i];
                row.Cells["colIdx"].Value = audio.Index;
                row.Cells["colInternalName"].Value = audio.Name;
                string fmt = audio.Type == SOUND_TYPE.USER ? "PCM" : audio.Type.ToString();
                row.Cells["colOriginalInfo"].Value = $"{fmt} / {audio.LengthMs}ms";
                row.Tag = audio;
                await SetRowStateAsync(row, null);
            }
            SetWorkingState(false, "[READY] Waiting for user input.");
        }

        private int CheckDuration(string path, uint originalMs)
        {
            if (!File.Exists(path)) return -2;
            Sound sound = new Sound();
            RESULT result;
            lock (_fmodLock)
            {
                result = _coreSystem.createSound(path, MODE.OPENONLY, out sound);
                if (result != RESULT.OK) return -2;
                uint newMs = 0;
                result = sound.getLength(out newMs, TIMEUNIT.MS);
                sound.release();
                if (result != RESULT.OK) return -2;
                if (newMs > originalMs) return 1;
                if (newMs < originalMs) return -1;
                return 0;
            }
        }

        private async Task SetRowStateAsync(DataGridViewRow row, string newPath)
        {
            if (string.IsNullOrEmpty(newPath))
            {
                row.Cells["colReplacementPath"].Value = "(Keep Original)";
                row.Cells["colReplacementPath"].Style.ForeColor = SystemColors.GrayText;
                row.Cells["colState"].Value = "[ORG]";
                row.Cells["colState"].Style.ForeColor = SystemColors.WindowText;
                row.DefaultCellStyle.BackColor = Color.Empty;
                row.Cells["colState"].ToolTipText = "";
            }
            else
            {
                row.Cells["colReplacementPath"].Value = newPath;
                row.Cells["colReplacementPath"].Style.ForeColor = SystemColors.WindowText;
                var originalInfo = (AudioInfo)row.Tag;
                int durationCheck = await Task.Run(() => CheckDuration(newPath, originalInfo.LengthMs));
                StringBuilder tooltipBuilder = new StringBuilder();
                bool hasLoop = (originalInfo.Mode & MODE.LOOP_NORMAL) != 0 || originalInfo.LoopEnd > 0;

                if (durationCheck == 1)
                {
                    row.Cells["colState"].Value = "[LONG]";
                    row.Cells["colState"].Style.ForeColor = Color.Red;
                    row.DefaultCellStyle.BackColor = Color.FromArgb(255, 240, 230);
                    tooltipBuilder.AppendLine(MSG_LONG_BODY);
                }
                else if (durationCheck == -1)
                {
                    row.Cells["colState"].Value = "[SHORT]";
                    row.Cells["colState"].Style.ForeColor = Color.Blue;
                    row.DefaultCellStyle.BackColor = Color.FromArgb(240, 245, 255);
                    tooltipBuilder.AppendLine(MSG_SHORT_BODY);
                }
                else if (durationCheck == -2)
                {
                    row.Cells["colState"].Value = "[ERR]";
                    row.Cells["colState"].Style.ForeColor = Color.Red;
                    row.DefaultCellStyle.BackColor = Color.MistyRose;
                    tooltipBuilder.AppendLine("Error: File not found or invalid format.");
                }
                else
                {
                    row.Cells["colState"].Value = "[NEW]";
                    row.Cells["colState"].Style.ForeColor = Color.Green;
                    row.DefaultCellStyle.BackColor = Color.FromArgb(235, 255, 235);
                }

                if (hasLoop && durationCheck != 0)
                {
                    if (tooltipBuilder.Length > 0) tooltipBuilder.AppendLine();
                    tooltipBuilder.AppendLine(MSG_LOOP_BODY);
                }
                row.Cells["colState"].ToolTipText = tooltipBuilder.ToString();
            }
        }

        #endregion

        #region 5. UI Event Handlers

        private async void dgvItems_CellContentClick(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            string colName = dgvItems.Columns[e.ColumnIndex].Name;

            if (colName == "colBtnFind")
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
            else if (colName == "colBtnReset")
            {
                string state = dgvItems.Rows[e.RowIndex].Cells["colState"].Value.ToString();
                if (state != "[ORG]")
                {
                    await SetRowStateAsync(dgvItems.Rows[e.RowIndex], null);
                    UpdateWarningPanels();
                }
            }
        }

        private void dgvItems_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (dgvItems.Columns[e.ColumnIndex].Name == "colReplacementPath" && e.Value != null)
            {
                dgvItems.Rows[e.RowIndex].Cells[e.ColumnIndex].ToolTipText = e.Value.ToString();
            }
        }

        private async void btnAutoMatch_Click(object sender, EventArgs e)
        {
            string confirmMessage = "This will automatically search for replacement files in a selected folder.\n\n" +
                                    "It supports two modes:\n" +
                                    "1. Exact Match (e.g., Sound_1 -> Sound_1.wav)\n" +
                                    "2. Smart Match (e.g., Sound_1 -> Sound.wav)\n\n" +
                                    "No changes will be applied until you confirm the results.\n" +
                                    "Do you want to start scanning?";
            if (MessageBox.Show(confirmMessage, "Confirm Auto-Match", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.No) return;

            using (var fbd = new FolderBrowserDialog { Description = "Select folder containing replacement audio files." })
            {
                if (fbd.ShowDialog() != DialogResult.OK) return;

                string originalTitle = this.Text;
                SetWorkingState(true, "[SCANNING] Searching for matching files...");

                try
                {
                    var progress = new Progress<int>(percent =>
                    {
                        this.Text = $"{originalTitle} - [SCANNING] {percent}%";
                    });

                    var (exactMatches, smartMatches) = await ScanAndMatchFilesAsync(fbd.SelectedPath, progress, _cts.Token);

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
                    if (smartMatches.Count > 0)
                    {
                        msg.AppendLine("Smart Match allows using a single file (e.g., 'Sound.wav') for multiple variations (e.g., 'Sound_1', 'Sound_2').\n");
                        msg.AppendLine("Do you want to apply ALL matches (including Smart Matches)?");
                        msg.AppendLine("- Yes: Apply Exact + Smart Matches");
                        msg.AppendLine("- No: Apply Exact Matches Only");
                        msg.AppendLine("- Cancel: Do nothing");
                        result = MessageBox.Show(msg.ToString(), "Select Match Strategy", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                        if (result == DialogResult.Cancel) return;
                        finalApplyList.AddRange(exactMatches);
                        if (result == DialogResult.Yes) finalApplyList.AddRange(smartMatches);
                    }
                    else
                    {
                        msg.AppendLine("Do you want to apply these exact matches?");
                        result = MessageBox.Show(msg.ToString(), "Confirm Match", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                        if (result == DialogResult.No) return;
                        finalApplyList.AddRange(exactMatches);
                    }

                    if (finalApplyList.Count > 0)
                    {
                        SetWorkingState(true, $"[APPLYING] Updating {finalApplyList.Count} items...");
                        for (int i = 0; i < finalApplyList.Count; i++)
                        {
                            _cts.Token.ThrowIfCancellationRequested();
                            var item = finalApplyList[i];
                            this.Text = $"{originalTitle} - [APPLYING] {(int)((float)(i + 1) / finalApplyList.Count * 100)}%";
                            await SetRowStateAsync(item.Row, item.Path);
                        }
                        UpdateWarningPanels();
                        MessageBox.Show($"Successfully applied {finalApplyList.Count} replacements.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
                catch (OperationCanceledException)
                {
                    // User closed the form during the operation. Silently exit.
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"An error occurred during auto-match: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally
                {
                    SetWorkingState(false, "[READY] Waiting for user input.");
                    this.Text = originalTitle;
                }
            }
        }

        private Task<(List<(DataGridViewRow Row, string Path)> exactMatches, List<(DataGridViewRow Row, string Path)> smartMatches)> ScanAndMatchFilesAsync(string folder, IProgress<int> progress, CancellationToken token)
        {
            return Task.Run(() =>
            {
                string[] exts = { ".wav", ".ogg", ".mp3", ".flac", ".aif", ".aiff", ".m4a" };
                var exactMatches = new List<(DataGridViewRow Row, string Path)>();
                var smartMatches = new List<(DataGridViewRow Row, string Path)>();
                Regex suffixRegex = new Regex(@"_(\d+)$", RegexOptions.Compiled);

                for (int i = 0; i < dgvItems.Rows.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    DataGridViewRow row = dgvItems.Rows[i];
                    string internalName = row.Cells["colInternalName"].Value.ToString();
                    bool exactFound = false;

                    if (i % 20 == 0 || i == dgvItems.Rows.Count - 1)
                    {
                        int percent = (int)(((float)i + 1) / dgvItems.Rows.Count * 100);
                        progress.Report(percent);
                    }

                    foreach (var ext in exts)
                    {
                        string candidate = Path.Combine(folder, internalName + ext);
                        if (File.Exists(candidate))
                        {
                            exactMatches.Add((row, candidate));
                            exactFound = true;
                            break;
                        }
                    }
                    if (!exactFound && suffixRegex.IsMatch(internalName))
                    {
                        string baseName = suffixRegex.Replace(internalName, "");
                        foreach (var ext in exts)
                        {
                            string baseCandidate = Path.Combine(folder, baseName + ext);
                            if (File.Exists(baseCandidate))
                            {
                                smartMatches.Add((row, baseCandidate));
                                break;
                            }
                        }
                    }
                }

                return (exactMatches, smartMatches);
            }, token);
        }

        private async void btnClearAll_Click(object sender, EventArgs e)
        {
            if (MessageBox.Show("Are you sure you want to reset all replacements?", "Confirm Reset", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            {
                SetWorkingState(true, "[RESETTING] Clearing all replacements...");
                foreach (DataGridViewRow row in dgvItems.Rows)
                {
                    if (_cts.IsCancellationRequested) break;
                    await SetRowStateAsync(row, null);
                }
                SetWorkingState(false, "[READY] Waiting for user input.");
                UpdateWarningPanels();
            }
        }

        private void btnStart_Click(object sender, EventArgs e)
        {
            ResultBatchItems.Clear();
            ResultOptions.EncodingFormat = (SOUND_TYPE)cmbFormat.SelectedItem;
            ResultOptions.Quality = 100;
            int longWarningCount = 0;
            int errorCount = 0;

            foreach (DataGridViewRow row in dgvItems.Rows)
            {
                string state = row.Cells["colState"].Value.ToString();
                if (state != "[ORG]")
                {
                    if (state == "[LONG]") longWarningCount++;
                    if (state == "[ERR]") errorCount++;
                    ResultBatchItems.Add(new BatchItem
                    {
                        TargetIndex = ((AudioInfo)row.Tag).Index,
                        NewFilePath = row.Cells["colReplacementPath"].Value.ToString()
                    });
                }
            }

            if (errorCount > 0)
            {
                MessageBox.Show($"There are {errorCount} file(s) with errors (invalid or not found).\nPlease fix them before starting the build.", "Build Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                this.DialogResult = DialogResult.None;
                return;
            }

            if (longWarningCount > 0)
            {
                string msg = $"{longWarningCount} items exceed original duration.\n\n{MSG_LONG_BODY}\n\nDo you want to continue anyway?";
                if (MessageBox.Show(msg, "Length Exceeded Warning", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.No)
                {
                    this.DialogResult = DialogResult.None;
                    return;
                }
            }

            if (ResultBatchItems.Count == 0)
            {
                if (MessageBox.Show("No items selected for replacement.\n\nThis will rebuild the FSB with original files using the new encoding format. Proceed?", "Confirm Rebuild", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.No)
                {
                    this.DialogResult = DialogResult.None;
                    return;
                }
            }

            string backupMessage = "Rebuilding the FSB file is an irreversible action. It is strongly recommended to back up the original file before proceeding.\n\nHave you backed up your original files and wish to start the build?";
            if (MessageBox.Show(backupMessage, "Final Confirmation: Backup Warning", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.No)
            {
                this.DialogResult = DialogResult.None;
                return;
            }
        }

        private void CmbFormat_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (cmbFormat.SelectedItem == null) return;
            SOUND_TYPE type = (SOUND_TYPE)cmbFormat.SelectedItem;
            if (type == SOUND_TYPE.VORBIS)
                lblFormatInfo.Text = "Quality will be automatically adjusted to fit within the original file size limits. (Recommended)";
            else if (type == SOUND_TYPE.FADPCM)
                lblFormatInfo.Text = "Uses fixed-quality compression (FADPCM). Faster encoding, but may have lower quality than Vorbis.";
            else
                lblFormatInfo.Text = "Uncompressed PCM data. WARNING: File size will be very large. Use only if necessary.";
        }

        private void CmbFormat_DrawItem(object sender, DrawItemEventArgs e)
        {
            e.DrawBackground();
            if (e.Index >= 0)
            {
                SOUND_TYPE type = (SOUND_TYPE)cmbFormat.Items[e.Index];
                string text = type == SOUND_TYPE.USER ? "PCM" : type.ToString();
                using (Brush brush = new SolidBrush(e.ForeColor))
                {
                    e.Graphics.DrawString(text, e.Font, brush, e.Bounds);
                }
            }
            e.DrawFocusRectangle();
        }

        #endregion

        #region 6. UI Helper Methods

        private void UpdateWarningPanels()
        {
            int longCount = 0, shortCount = 0, loopWarningCount = 0;
            foreach (DataGridViewRow row in dgvItems.Rows)
            {
                if (row.Cells["colState"].Value == null) continue;
                string state = row.Cells["colState"].Value.ToString();
                if (state == "[ORG]") continue;
                var originalInfo = (AudioInfo)row.Tag;
                bool hasLoop = (originalInfo.Mode & MODE.LOOP_NORMAL) != 0 || originalInfo.LoopEnd > 0;
                if (state == "[LONG]") { longCount++; if (hasLoop) loopWarningCount++; }
                else if (state == "[SHORT]") { shortCount++; if (hasLoop) loopWarningCount++; }
            }

            grpWarningLong.Text = longCount > 0 ? $"Duration Warning ({longCount} items are longer)" : "Duration Warning";
            grpWarningLong.ForeColor = longCount > 0 ? Color.Red : Color.Green;
            lblWarningLongText.Text = longCount > 0 ? MSG_LONG_BODY : OK_MSG_LONG;

            grpWarningShort.Text = shortCount > 0 ? $"Duration Note ({shortCount} items are shorter)" : "Duration Note";
            grpWarningShort.ForeColor = shortCount > 0 ? Color.Blue : Color.Green;
            lblWarningShortText.Text = shortCount > 0 ? MSG_SHORT_BODY : OK_MSG_SHORT;

            grpWarningLoop.Text = loopWarningCount > 0 ? $"Looping Warning ({loopWarningCount} items)" : "Looping Status";
            grpWarningLoop.ForeColor = loopWarningCount > 0 ? Color.DarkGoldenrod : Color.Green;
            lblWarningLoopText.Text = loopWarningCount > 0 ? MSG_LOOP_BODY : OK_MSG_LOOP;
        }

        private void SetWorkingState(bool isWorking, string status)
        {
            if (this.IsDisposed || this.Disposing) return;
            if (this.InvokeRequired)
            {
                this.Invoke(new Action(() => SetWorkingState(isWorking, status)));
                return;
            }
            this.Cursor = isWorking ? Cursors.WaitCursor : Cursors.Default;
            dgvItems.Enabled = !isWorking;
            pnlBottom.Enabled = !isWorking;
            pnlTop.Enabled = !isWorking; // Also disable top panel during operations
        }

        #endregion
    }
}