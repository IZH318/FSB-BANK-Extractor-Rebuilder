/**
 * @file RebuildManagerForm.Helpers.cs
 * @brief Partial of the rebuild manager form: UI helper methods.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>RebuildManagerForm</c> class (the modal dialog for managing
 * single or batch audio file replacements before an FSB rebuild).
 * It holds the warning-panel refresh and the working/idle state switching helpers.
 * The code is a verbatim move from the former single-file RebuildManagerForm.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-06
 */

using System;
using System.Windows.Forms;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class RebuildManagerForm
    {
        #region 6. UI Helper Methods

        /// <summary>
        /// Updates the warning panels at the top of the form based on the current state of the grid.
        /// </summary>
        private void UpdateWarningPanels()
        {
            int longCount = 0, shortCount = 0, loopWarningCount = 0;
            foreach (DataGridViewRow row in dgvItems.Rows)
            {
                if (row.Cells[COL_STATE].Value == null)
                {
                    continue;
                }

                string state = row.Cells[COL_STATE].Value.ToString();
                if (state == "[ORG]")
                {
                    continue;
                }

                var originalInfo = (AudioInfo)row.Tag;
                bool hasLoop = (originalInfo.Mode & MODE.LOOP_NORMAL) != 0 || originalInfo.LoopEnd > 0;

                if (state == "[LONG]")
                {
                    longCount++;
                    if (hasLoop)
                    {
                        loopWarningCount++;
                    }
                }
                else if (state == "[SHORT]")
                {
                    shortCount++;
                    if (hasLoop)
                    {
                        loopWarningCount++;
                    }
                }
            }

            // Update the "Long Duration" warning panel.
            grpWarningLong.Text = longCount > 0 ? $"Duration Warning ({longCount} items are longer)" : "Duration Warning";
            grpWarningLong.ForeColor = longCount > 0 ? ColorTextLong : ColorTextNew;
            lblWarningLongText.Text = longCount > 0 ? MSG_LONG_BODY : OK_MSG_LONG;

            // Update the "Short Duration" note panel.
            grpWarningShort.Text = shortCount > 0 ? $"Duration Note ({shortCount} items are shorter)" : "Duration Note";
            grpWarningShort.ForeColor = shortCount > 0 ? ColorTextShort : ColorTextNew;
            lblWarningShortText.Text = shortCount > 0 ? MSG_SHORT_BODY : OK_MSG_SHORT;

            // Update the "Looping" status panel.
            grpWarningLoop.Text = loopWarningCount > 0 ? $"Looping Warning ({loopWarningCount} items)" : "Looping Status";
            grpWarningLoop.ForeColor = loopWarningCount > 0 ? ColorTextWarningLoop : ColorTextNew;
            lblWarningLoopText.Text = loopWarningCount > 0 ? MSG_LOOP_BODY : OK_MSG_LOOP;
        }

        /// <summary>
        /// Sets the UI to a working or idle state to provide feedback and prevent user interaction during long operations.
        /// </summary>
        /// <param name="isWorking">A value indicating whether to enter the working state.</param>
        /// <param name="status">The status message to display.</param>
        private void SetWorkingState(bool isWorking, string status)
        {
            // Ensure UI updates are performed on the UI thread.
            if (this.IsDisposed || this.Disposing)
            {
                return;
            }

            if (this.InvokeRequired)
            {
                this.Invoke(new Action(() => SetWorkingState(isWorking, status)));
                return;
            }

            this.Cursor = isWorking ? Cursors.WaitCursor : Cursors.Default;
            dgvItems.Enabled = !isWorking;
            pnlBottom.Enabled = !isWorking;
            pnlTop.Enabled = !isWorking; // Also disable top panel during operations.
        }

        #endregion
    }
}