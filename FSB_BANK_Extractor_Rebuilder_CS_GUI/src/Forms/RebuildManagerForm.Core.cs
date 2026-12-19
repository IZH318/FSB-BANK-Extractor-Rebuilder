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
 *  - Last Update: 2026-12-03
 */

using System;
using System.Collections.Generic;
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
            // The working state is entered inside the guarded region: the grid calls between here and the loop
            // (Rows.Clear, RowCount, SuspendLayout) can throw on a very large item list, and leaving without the
            // matching exit would keep _workingDepth above zero for the dialog's whole lifetime, which makes
            // IsFormWorking true and disables every control that starts an operation.
            try
            {
                SetWorkingState(true, "[LOADING] Loading items...");
                dgvItems.Rows.Clear();
                if (_sourceList.Count > 0)
                {
                    dgvItems.RowCount = _sourceList.Count;
                }

                // Layout is suspended while the rows are filled and resumed again in the finally block below, so the
                // per-row cell writes do not run layout passes. SuspendLayout does not suppress painting, so the
                // grid still repaints while the loop below writes the rows.
                dgvItems.SuspendLayout();

                // Build the grid rows based on the source audio list.
                // The initial state is set to 'Original' until the user supplies a replacement.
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

                // Also released when the fill was cancelled: the working state is reference-counted now, and an exit
                // that is skipped here would leave the dialog refusing every later operation.
                SetWorkingState(false, "[READY] Waiting for user input.");
            }
        }

        /// <summary>
        /// Baseline length difference, in milliseconds, that still counts as the same duration.
        /// </summary>
        /// <remarks>
        /// A re-encoded replacement moves by a few milliseconds on its own (encoder frames, delay/padding and
        /// millisecond rounding), so an exact comparison made every normal replacement look wrong. The check uses the
        /// larger of this value and 0.5 % of the original, which keeps short and long sounds both meaningful.
        /// </remarks>
        private const uint DurationToleranceMs = 5;

        /// <summary>
        /// Upper bound on that tolerance, so a long sound cannot accept a large difference.
        /// </summary>
        private const uint MaxDurationToleranceMs = 50;

        /// <summary>
        /// Checks the duration of a specified audio file against an original duration.
        /// </summary>
        /// <param name="path">The path to the audio file to check.</param>
        /// <param name="originalMs">The original duration in milliseconds to compare against.</param>
        /// <returns>
        /// Returns 1 if the new audio is longer, -1 if shorter, 0 if the difference is within the tolerance, and -2 on
        /// error (file not found or invalid format).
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

                // A re-encoded replacement is never bit-exact: encoder frame boundaries (1152 samples per MPEG
                // frame), delay/padding and the millisecond rounding FMOD applies all move the length by a few ms.
                // Requiring an exact match flagged every normal replacement as [LONG]/[SHORT] and raised the
                // blocking warning for it, so the state column carried no signal. The tolerance is capped: at 0.5 %
                // alone a ten-minute track would accept a three-second difference.
                uint toleranceMs = Math.Min(
                    Math.Max(DurationToleranceMs, originalMs / 200),
                    MaxDurationToleranceMs);
                uint differenceMs = newMs > originalMs ? newMs - originalMs : originalMs - newMs;
                if (differenceMs <= toleranceMs)
                {
                    return 0;
                }

                return newMs > originalMs ? 1 : -1;
            }
        }

        /// <summary>
        /// The version of the state update that currently owns each row. A second update of the same row takes the
        /// next version, so the completion of the older one can tell that it is superseded. An entry only exists
        /// while an update is in flight and is removed when it ends, so no row is kept alive by this map. Only
        /// touched on the UI thread.
        /// </summary>
        private readonly Dictionary<DataGridViewRow, int> _rowStateVersions = new Dictionary<DataGridViewRow, int>();

        /// <summary>
        /// Takes the next state update version of a row and makes it the owning one.
        /// </summary>
        /// <param name="row">The row whose state is about to be updated.</param>
        /// <returns>The version the caller passes back to <see cref="EndRowStateUpdate"/>.</returns>
        private int BeginRowStateUpdate(DataGridViewRow row)
        {
            int version;
            _rowStateVersions.TryGetValue(row, out version);
            version++;
            _rowStateVersions[row] = version;
            return version;
        }

        /// <summary>
        /// Ends a state update and reports whether it was still the newest one for the row.
        /// </summary>
        /// <param name="row">The row the update belongs to.</param>
        /// <param name="version">The version the update took when it began.</param>
        /// <returns><c>true</c> while the update still owns the row; <c>false</c> once a newer one took over.</returns>
        private bool EndRowStateUpdate(DataGridViewRow row, int version)
        {
            int current;
            if (!_rowStateVersions.TryGetValue(row, out current) || current != version)
            {
                // An older update ends without releasing the entry: it belongs to the newer update that is still
                // running, and dropping it here would let the older one look current again.
                return false;
            }

            _rowStateVersions.Remove(row);
            return true;
        }

        /// <summary>
        /// Returns whether a row can still be written: the form and grid are alive, the row still belongs to the
        /// grid, and the dialog was not cancelled while the update was awaiting.
        /// </summary>
        /// <param name="row">The row that is about to be updated.</param>
        /// <returns><c>true</c> when writing the row is safe.</returns>
        /// <remarks>
        /// Closing the dialog cancels <see cref="_cts"/> and clears the grid. Continuations posted before that run
        /// afterwards on the UI thread, and writing <c>row.Cells[...]</c> of a detached row or a cleared column
        /// throws (NullReferenceException or ArgumentException) out of an <c>async void</c> handler.
        /// </remarks>
        private bool CanWriteRowState(DataGridViewRow row)
        {
            if (IsDisposed || Disposing || row == null || dgvItems == null || dgvItems.IsDisposed)
            {
                return false;
            }

            if (row.DataGridView == null)
            {
                return false;
            }

            return _cts == null || !_cts.IsCancellationRequested;
        }

        /// <summary>
        /// Asynchronously updates the state and visual appearance of a DataGridView row based on a replacement file.
        /// </summary>
        /// <param name="row">The <see cref="DataGridViewRow"/> to update.</param>
        /// <param name="newPath">The path to the new replacement file, or null to reset to original.</param>
        private async Task SetRowStateAsync(DataGridViewRow row, string newPath)
        {
            // A second update of the row takes the next version, so the completion of an older one cannot overwrite
            // the state the newer one has already written.
            int version = BeginRowStateUpdate(row);

            if (!CanWriteRowState(row))
            {
                EndRowStateUpdate(row, version);
                return;
            }

            // Handle the case where the replacement is reset to the original.
            if (string.IsNullOrEmpty(newPath))
            {
                row.Cells[COL_REPLACEMENT_PATH].Value = "(Keep Original)";
                row.Cells[COL_REPLACEMENT_PATH].Style.ForeColor = SystemColors.GrayText;
                row.Cells[COL_STATE].Value = "[ORG]";
                row.Cells[COL_STATE].Style.ForeColor = SystemColors.WindowText;
                row.DefaultCellStyle.BackColor = Color.Empty;
                row.Cells[COL_STATE].ToolTipText = "";
                EndRowStateUpdate(row, version);
                return;
            }

            // The tag is filled in when the population loop reaches the row, so a row that carries no audio info yet
            // must not receive a replacement: the duration check below used to throw on it, after the path cell had
            // already been written, which dropped the replacement without a trace.
            if (!(row.Tag is AudioInfo originalInfo))
            {
                EndRowStateUpdate(row, version);
                return;
            }

            // The state cell is cleared with the path it belongs to and only receives its marker once the duration
            // check returned, so a "configured" marker can never lead the data it stands for and an aborted update
            // leaves the row looking unconfigured.
            row.Cells[COL_STATE].Value = null;
            row.Cells[COL_STATE].ToolTipText = "";
            row.DefaultCellStyle.BackColor = Color.Empty;
            row.Cells[COL_REPLACEMENT_PATH].Value = newPath;
            row.Cells[COL_REPLACEMENT_PATH].Style.ForeColor = SystemColors.WindowText;

            // Asynchronously check the duration of the new file against the original.
            int durationCheck;
            try
            {
                durationCheck = await Task.Run(() => CheckDuration(newPath, originalInfo.LengthMs));
            }
            catch (Exception)
            {
                // An unexpected exception here is swallowed: the state cell keeps the empty value it was given above
                // while the replacement path stays in its cell, so nothing on the row reports the failure, and the
                // update is released so a later attempt for this row is not blocked by this one.
                EndRowStateUpdate(row, version);
                return;
            }

            // A newer update of the same row may have started while this check was awaiting; it owns the row now, so
            // this older completion must not write its result over the newer one. The row may also have been
            // detached when the dialog was closed, so it is rechecked before any cell is touched.
            if (!CanWriteRowState(row))
            {
                EndRowStateUpdate(row, version);
                return;
            }

            if (!EndRowStateUpdate(row, version))
            {
                return;
            }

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

        #endregion
    }
}