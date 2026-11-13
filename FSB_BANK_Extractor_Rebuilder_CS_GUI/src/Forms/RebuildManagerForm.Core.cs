/**
 * @file RebuildManagerForm.Core.cs
 * @brief Partial of the rebuild manager form: core logic and state management.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>RebuildManagerForm</c> class (the modal dialog for managing
 * single or batch audio file replacements before an FSB rebuild).
 * It holds the asynchronous grid population, the duration comparison of a replacement file
 * against the original and the per-row state/visual refresh logic.
 * The code is a verbatim move from the former single-file RebuildManagerForm.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-13
 */

using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class RebuildManagerForm
    {
        #region 4. Core Logic & State Management

        /// <summary>
        /// Asynchronously populates the DataGridView with the initial list of audio items.
        /// </summary>
        /// <param name="token">A cancellation token to observe while performing the operation.</param>
        private async Task PopulateDataAsync(CancellationToken token)
        {
            SetWorkingState(true, "[LOADING] Loading items...");
            dgvItems.Rows.Clear();
            if (_sourceList.Count > 0)
            {
                dgvItems.RowCount = _sourceList.Count;
            }

            // Layout is suspended while the rows are filled and resumed again in the finally block below, so the
            // per-row cell writes do not run layout passes. SuspendLayout does not suppress painting, so the grid
            // still repaints while the loop below writes the rows.
            dgvItems.SuspendLayout();

            // Build the grid rows based on the source audio list.
            // The initial state is set to 'Original' until the user supplies a replacement.
            try
            {
                for (int i = 0; i < _sourceList.Count; i++)
                {
                    token.ThrowIfCancellationRequested();

                    var audio = _sourceList[i];
                    DataGridViewRow row = dgvItems.Rows[i];
                    row.Cells[COL_IDX].Value = audio.Index;
                    row.Cells[COL_INTERNAL_NAME].Value = audio.Name;

                    // Display "PCM" for USER type for better readability.
                    string fmt = audio.Type == SOUND_TYPE.USER ? "PCM" : audio.Type.ToString();
                    row.Cells[COL_ORIGINAL_INFO].Value = $"{fmt} / {audio.LengthMs}ms";
                    row.Tag = audio;

                    // Set the initial state of the row to "Original". That path does no I/O, so awaiting it never
                    // yields; without an explicit yield the whole grid was built before the window could paint, which
                    // made the dialog appear frozen for its first seconds on a large container.
                    await SetRowStateAsync(row, null);

                    if ((i & 0xFF) == 0xFF)
                    {
                        await Task.Yield();
                    }
                }
            }
            finally
            {
                dgvItems.ResumeLayout();
            }

            SetWorkingState(false, "[READY] Waiting for user input.");
        }

        /// <summary>
        /// Checks the duration of a specified audio file against an original duration.
        /// </summary>
        /// <param name="path">The path to the audio file to check.</param>
        /// <param name="originalMs">The original duration in milliseconds to compare against.</param>
        /// <returns>
        /// Returns 1 if the new audio is longer, -1 if shorter, 0 if the same length, and -2 on error (file not found or invalid format).
        /// </returns>
        private int CheckDuration(string path, uint originalMs)
        {
            if (!File.Exists(path))
            {
                return -2;
            }

            Sound sound = new Sound();
            RESULT result;

            // Lock the FMOD system to ensure thread-safe API calls.
            lock (_fmodLock)
            {
                // Create a sound object just to read its metadata without decoding the entire file.
                // Using MODE.OPENONLY is crucial for performance when only querying info.
                result = _coreSystem.createSound(path, MODE.OPENONLY, out sound);
                if (result != RESULT.OK)
                {
                    return -2;
                }

                uint newMs = 0;
                result = sound.getLength(out newMs, TIMEUNIT.MS);

                // Always release the FMOD handle after use to prevent memory leaks.
                sound.release();

                if (result != RESULT.OK)
                {
                    return -2;
                }

                if (newMs > originalMs)
                {
                    return 1;
                }

                if (newMs < originalMs)
                {
                    return -1;
                }

                return 0;
            }
        }

        /// <summary>
        /// Asynchronously updates the state and visual appearance of a DataGridView row based on a replacement file.
        /// </summary>
        /// <param name="row">The <see cref="DataGridViewRow"/> to update.</param>
        /// <param name="newPath">The path to the new replacement file, or null to reset to original.</param>
        private async Task SetRowStateAsync(DataGridViewRow row, string newPath)
        {
            // Handle the case where the replacement is reset to the original.
            if (string.IsNullOrEmpty(newPath))
            {
                row.Cells[COL_REPLACEMENT_PATH].Value = "(Keep Original)";
                row.Cells[COL_REPLACEMENT_PATH].Style.ForeColor = SystemColors.GrayText;
                row.Cells[COL_STATE].Value = "[ORG]";
                row.Cells[COL_STATE].Style.ForeColor = SystemColors.WindowText;
                row.DefaultCellStyle.BackColor = Color.Empty;
                row.Cells[COL_STATE].ToolTipText = "";
            }
            // Handle the case where a new replacement file is specified.
            else
            {
                row.Cells[COL_REPLACEMENT_PATH].Value = newPath;
                row.Cells[COL_REPLACEMENT_PATH].Style.ForeColor = SystemColors.WindowText;

                var originalInfo = (AudioInfo)row.Tag;

                // Asynchronously check the duration of the new file against the original.
                int durationCheck = await Task.Run(() => CheckDuration(newPath, originalInfo.LengthMs));

                StringBuilder tooltipBuilder = new StringBuilder();
                bool hasLoop = (originalInfo.Mode & MODE.LOOP_NORMAL) != 0 || originalInfo.LoopEnd > 0;

                // Update the row's appearance and tooltip based on the duration check result.
                if (durationCheck == 1)
                {
                    row.Cells[COL_STATE].Value = "[LONG]";
                    row.Cells[COL_STATE].Style.ForeColor = ColorTextLong;
                    row.DefaultCellStyle.BackColor = ColorBgLong;
                    tooltipBuilder.AppendLine(MSG_LONG_BODY);
                }
                else if (durationCheck == -1)
                {
                    row.Cells[COL_STATE].Value = "[SHORT]";
                    row.Cells[COL_STATE].Style.ForeColor = ColorTextShort;
                    row.DefaultCellStyle.BackColor = ColorBgShort;
                    tooltipBuilder.AppendLine(MSG_SHORT_BODY);
                }
                else if (durationCheck == -2)
                {
                    row.Cells[COL_STATE].Value = "[ERR]";
                    row.Cells[COL_STATE].Style.ForeColor = ColorTextError;
                    row.DefaultCellStyle.BackColor = ColorBgError;
                    tooltipBuilder.AppendLine("Error: File not found or invalid audio format.");
                }
                else
                {
                    row.Cells[COL_STATE].Value = "[NEW]";
                    row.Cells[COL_STATE].Style.ForeColor = ColorTextNew;
                    row.DefaultCellStyle.BackColor = ColorBgNew;
                }

                // Append a specific warning if the audio has loop points and the duration check did not confirm the
            // original length ([LONG], [SHORT] or [ERR]).
                if (hasLoop && durationCheck != 0)
                {
                    if (tooltipBuilder.Length > 0)
                    {
                        tooltipBuilder.AppendLine();
                    }
                    tooltipBuilder.AppendLine(MSG_LOOP_BODY);
                }

                row.Cells[COL_STATE].ToolTipText = tooltipBuilder.ToString();
            }
        }

        #endregion
    }
}