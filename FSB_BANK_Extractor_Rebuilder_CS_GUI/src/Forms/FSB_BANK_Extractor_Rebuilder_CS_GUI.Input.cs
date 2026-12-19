/**
 * @file FSB_BANK_Extractor_Rebuilder_CS_GUI.Input.cs
 * @brief Partial of the main form: UI Interaction & Input.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>FSB_BANK_Extractor_Rebuilder_CS_GUI</c> class (the main window).
 * It holds the application-wide input handling and UI interaction: the command-key shortcuts
 * (ProcessCmdKey), the global application-state transitions and the UI enable/disable helper,
 * and the main update, mixer, and auto-play debounce timer ticks.
 * The code is a verbatim move from the former single-file FSB_BANK_Extractor_Rebuilder_CS_GUI.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: x64, x86 Multi-Target
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-03
 */

using System;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI
    {
        #region 4. UI Interaction & Input

        /// <summary>
        /// Processes command keys for application-wide shortcuts.
        /// </summary>
        /// <param name="msg">A <see cref="Message"/>, passed by reference, that represents the window message to process.</param>
        /// <param name="keyData">One of the <see cref="Keys"/> values that represents the key to process.</param>
        /// <returns><c>true</c> if the keystroke was processed and consumed by the control; otherwise, <c>false</c> to allow further processing.</returns>
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Handle Ctrl+F shortcut to focus the search box.
            if (keyData == (Keys.Control | Keys.F))
            {
                txtSearch.Focus();
                txtSearch.SelectAll();
                return true;
            }

            // ESC stops the job in flight (load, extraction or rebuild). It is consumed only while a cancellable job
            // actually shows its Cancel button; every other case falls through so ESC keeps its usual meaning.
            if (keyData == Keys.Escape)
            {
                if (_isClosing || this.IsDisposed || !this.IsHandleCreated || _currentState == ApplicationState.Idle)
                {
                    return base.ProcessCmdKey(ref msg, keyData);
                }

                if (_cancelButton == null || !_cancelButton.Visible)
                {
                    return base.ProcessCmdKey(ref msg, keyData);
                }

                // Key auto-repeat: the button is disabled after the first click. Swallow the repeat instead of
                // letting it produce the system beep.
                if (_cancelButton.Enabled)
                {
                    CancelCurrentJob();
                }

                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>
        /// Sets the application's global state and updates the UI accordingly.
        /// </summary>
        /// <param name="newState">The new state to transition to.</param>
        /// <param name="resetStatus">
        /// <c>true</c> to reset the status line to the ready text when the new state is
        /// <see cref="ApplicationState.Idle"/>; <c>false</c> to keep the message that was written just before, such as
        /// a terminal "[COMPLETE]", "[ERROR]" or "[CANCELLED]" line.
        /// </param>
        private void SetApplicationState(ApplicationState newState, bool resetStatus = true)
        {
            // Ensure this method is executed on the UI thread.
            if (this.InvokeRequired)
            {
                this.Invoke(new Action(() => SetApplicationState(newState, resetStatus)));
                return;
            }

            // A state change pumped through DoEvents during shutdown could otherwise start a new operation against
            // the FMOD system that is about to be released.
            if (_isClosing || this.IsDisposed)
            {
                return;
            }

            _currentState = newState;

            switch (_currentState)
            {
                case ApplicationState.Idle:
                    // Enable all UI controls and reset progress indicators.
                    SetUiState(true);
                    progressBar.Value = 0;
                    if (_scanStopwatch.IsRunning)
                    {
                        _scanStopwatch.Stop();
                        lblElapsedTime.Text = string.Format(UiConstants.LblFormatElapsedShort, _scanStopwatch.Elapsed);
                    }
                    if (resetStatus)
                    {
                        lblStatus.Text = UiConstants.StatusReady;
                    }
                    break;

                case ApplicationState.Loading:
                case ApplicationState.Extracting:
                case ApplicationState.Rebuilding:
                    // Disable UI controls, show a wait cursor, and start the timer.
                    SetUiState(false);
                    progressBar.Style = ProgressBarStyle.Blocks;
                    progressBar.Value = 0;

                    // Reset the progress bar scale to ensure standard percentage updates (0-100). Every writer of the
                    // bar - including the search, which no longer touches it - uses that scale.
                    progressBar.Maximum = 100;

                    _scanStopwatch.Restart();
                    break;
            }
        }

        /// <summary>
        /// True while the form can still take UI writes: alive, handle up, shutdown not started.
        /// </summary>
        private bool CanTouchUi
        {
            get { return !_isClosing && !IsDisposed && IsHandleCreated; }
        }

        /// <summary>
        /// Claims the UI for a new operation in one step, so a click that arrives behind a modal picker cannot
        /// start a second run.
        /// </summary>
        /// <param name="busyState">The state the caller is about to run in.</param>
        /// <returns><c>true</c> when the state was taken; the caller must release it in its finally.</returns>
        /// <remarks>
        /// UI-thread only: there is no message pump between the check and the transition, so two clicks cannot both
        /// observe Idle. <see cref="SetApplicationState"/> returns silently when the form is closing, so the field is
        /// the success test.
        /// </remarks>
        private bool TryBeginOperation(ApplicationState busyState)
        {
            if (!CanTouchUi || _currentState != ApplicationState.Idle)
            {
                return false;
            }

            SetApplicationState(busyState);
            return _currentState == busyState;
        }

        /// <summary>
        /// Enables or disables UI controls based on the application's busy state.
        /// </summary>
        /// <param name="enabled"><c>true</c> to enable controls; <c>false</c> to disable them.</param>
        private void SetUiState(bool enabled)
        {
            // Prevent updates if the form is closing.
            if (_isClosing || this.IsDisposed)
            {
                return;
            }

            // Toggle the enabled state of all major interactive UI elements.
            menuStrip1.Enabled = enabled;
            panelPlayback.Enabled = enabled;
            treeViewInfo.Enabled = enabled;
            lvSearchResults.Enabled = enabled;
            listViewDetails.Enabled = enabled;
            panelSearch.Enabled = enabled;

            // Disable the drop target itself while busy so a drag cannot start a second load.
            this.AllowDrop = enabled;

            // Change the cursor to indicate the application's state.
            Cursor = enabled ? Cursors.Default : Cursors.WaitCursor;
        }

        /// <summary>
        /// Handles the Tick event of the mainUpdateTimer control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void MainUpdateTimer_Tick(object sender, EventArgs e)
        {
            if (_isClosing || this.IsDisposed)
            {
                return;
            }

            // The mixer has its own faster timer; only the playback UI is refreshed here.
            if (_currentState == ApplicationState.Idle)
            {
                UpdatePlaybackStatus();
            }

            // Update the elapsed time label continuously during long operations.
            if (_currentState != ApplicationState.Idle)
            {
                TimeSpan ts = _scanStopwatch.Elapsed;
                lblElapsedTime.Text = string.Format(UiConstants.LblFormatElapsedLong, ts.Hours, ts.Minutes, ts.Seconds, ts.Milliseconds / 10);
            }
        }

        /// <summary>
        /// Drives the FMOD mixer on its own, faster cadence.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        /// <remarks>
        /// Kept separate from <see cref="MainUpdateTimer_Tick"/>: the mixer has to run faster than the output buffer
        /// it fills, while the UI only needs about 30 fps. It runs regardless of the application state, because a
        /// sound started right after a long load must not wait for the mixer to resume.
        /// </remarks>
        private void MixerTimer_Tick(object sender, EventArgs e)
        {
            if (_isClosing || this.IsDisposed)
            {
                return;
            }

            _fmodManager?.Update();
        }

        /// <summary>
        /// Handles the Tick event of the _autoPlayDebounceTimer control. Executes playback after the user has stopped changing selection for a short period.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void AutoPlayDebounceTimer_Tick(object sender, EventArgs e)
        {
            _autoPlayDebounceTimer.Stop();

            if (_isClosing || this.IsDisposed)
            {
                return;
            }

            // Force stop any existing playback before starting the new one.
            // This ensures FMOD resources are cleared and prevents "ERR_NOTREADY" during rapid switching.
            _fmodManager.Stop();

            if (_currentState == ApplicationState.Idle && chkAutoPlay.Checked && _currentSelection != null)
            {
                PlaySelection();
            }
        }

        #endregion

    }
}