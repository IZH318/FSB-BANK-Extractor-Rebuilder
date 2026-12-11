/**
 * @file AudioAnalyzerForm.UiEvents.cs
 * @brief Partial of the audio analyzer form: UI events and layout.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>AudioAnalyzerForm</c> class (the real-time audio visualization window).
 * It holds the event handlers of the analysis window (form closing, resize, visibility, the view combo
 * boxes, the smoothing and peak-hold track bars, the split slider and the reset button) together
 * with the layout recalculation members.
 * The code is a verbatim move from the former single-file AudioAnalyzerForm.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-11
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class AudioAnalyzerForm
    {
        #region 5. UI Events & Layout

        /// <summary>
        /// Handles the FormClosing event of the AudioAnalyzerForm control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="FormClosingEventArgs"/> instance containing the event data.</param>
        private void AudioAnalyzerForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            // Remember the display settings for the next time the analyzer opens.
            string standard = _selectedStandard.Name;
            if (string.IsNullOrEmpty(standard) && comboBoxStandards.SelectedItem is LoudnessStandard selected)
            {
                standard = selected.Name;
            }

            AppSettings.SaveAnalyzerSettings(
                _panel1Tool.ToString(),
                _panel2Tool.ToString(),
                _smoothingFactor,
                _peakHoldTimeMs,
                _splitRatio,
                standard);

            // Ensure all resources are cleaned up when the form closes. The GDI+ objects themselves are released by
            // Dispose(bool), which always runs after this handler. The reader is drained here because the FMOD systems
            // are released right after this window closes, and the reader no longer shares the lock that used to
            // serialise it against that release.
            ResetAnalysis(drainReader: true, drainWaveform: true);
        }

        /// <summary>
        /// Handles the Resize event of the AudioAnalyzerForm control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void AudioAnalyzerForm_Resize(object sender, EventArgs e)
        {
            // Update the layout and repaint the surface when the form is resized.
            UpdateControlLayout();
            panelDrawingSurface.Invalidate();
        }

        /// <summary>
        /// Tracks the visibility of the form so the vectorscope reader can idle while the window is hidden.
        /// </summary>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);

            // The reader reads this flag instead of touching the control from its background task.
            _isFormVisible = this.Visible;

            // This handler only stops the timer when this.Visible turns false, i.e. when the form is actually hidden. A
            // minimized or covered window keeps Visible true, so its 60 fps FFT read and repaint keep running and keep
            // competing for the FMOD lock while the user works elsewhere.
            // A detached analyzer keeps its last waveform but has no live channel: restoring the window must not
            // restart a timer that would repaint a dead session forever.
            if (!_isInitialized || !IsAttachedSessionLive())
            {
                return;
            }

            if (this.Visible)
            {
                if (!renderTimer.Enabled)
                {
                    renderTimer.Start();
                }
            }
            else
            {
                renderTimer.Stop();
            }
        }

        /// <summary>
        /// Handles the Scroll event of the trackSmoothing control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void trackSmoothing_Scroll(object sender, EventArgs e)
        {
            // Update the smoothing factor based on the slider's value.
            _smoothingFactor = trackSmoothing.Value / 100.0f;
            UpdateSettingsLabels();
        }

        /// <summary>
        /// Handles the Scroll event of the trackPeakHold control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void trackPeakHold_Scroll(object sender, EventArgs e)
        {
            // Update the peak hold time from the slider.
            _peakHoldTimeMs = trackPeakHold.Value;
            UpdateSettingsLabels();
        }

        /// <summary>
        /// Handles the Scroll event of the trackViewSplit control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void trackViewSplit_Scroll(object sender, EventArgs e)
        {
            // Update the split ratio for the dynamic analysis panel.
            _splitRatio = trackViewSplit.Value / 100.0f;
            UpdateSplitLabels();
            panelDrawingSurface.Invalidate();
        }

        /// <summary>
        /// Handles the SelectedIndexChanged event for the view selection ComboBoxes.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void CmbView_SelectedIndexChanged(object sender, EventArgs e)
        {
            // Update the tool selection based on which combo box was changed.
            if (sender == cmbView1)
            {
                _panel1Tool = (AnalysisTool)cmbView1.SelectedItem;
            }
            if (sender == cmbView2)
            {
                _panel2Tool = (AnalysisTool)cmbView2.SelectedItem;
            }

            // Ensure the selections are valid and consistent.
            UpdateComboBoxes();
            panelDrawingSurface.Invalidate();
        }

        /// <summary>
        /// Handles the SelectedIndexChanged event of the comboBoxStandards control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void ComboBoxStandards_SelectedIndexChanged(object sender, EventArgs e)
        {
            // The combo box can be reset to a null selection while the data source is rebuilt, so the item is read
            // as a nullable value instead of being unboxed blindly.
            _selectedStandard = comboBoxStandards.SelectedItem is LoudnessStandard standard
                ? standard
                : (_loudnessStandards != null && _loudnessStandards.Count > 0 ? _loudnessStandards[0] : default);

            // Reset loudness analysis when the standard changes to start a fresh measurement.
            ResetLoudnessAnalysis();
        }

        /// <summary>
        /// Handles the Click event of the btnResetLoudness control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void btnResetLoudness_Click(object sender, EventArgs e)
        {
            ResetLoudnessAnalysis();
        }

        /// <summary>
        /// Recalculates the positions of all controls dynamically based on the form size.
        /// </summary>
        private void UpdateControlLayout()
        {
            this.SuspendLayout();

            // Every fixed pixel distance below is converted from logical (96 DPI) units with the same conversion the
            // paint code uses, so the controls and the painted rectangles always agree. PerMonitorV2 keeps the form's
            // scaling up to date, but a bare "x + 150" is a device-pixel offset and therefore collapsed at 150-200%.
            int padding = ScaleMetrics(LayoutConstants.PADDING);

            // Calculate available drawing area dimensions.
            int topOffset = panelSettings.Height;
            int w = this.ClientSize.Width;
            int h = this.ClientSize.Height - topOffset;

            int availH = h - (padding * 4);
            int hWave = (int)(availH * LayoutConstants.RATIO_WAVEFORM);
            int hAnalysis = (int)(availH * LayoutConstants.RATIO_ANALYSIS);
            int hStats = availH - hWave - hAnalysis;

            // Define the rectangles for the main drawing areas.
            Rectangle rectAnalysis = new Rectangle(padding, padding + hWave + padding, w - (padding * 2), hAnalysis);
            Rectangle rectStats = new Rectangle(padding, rectAnalysis.Bottom + padding, w - (padding * 2), hStats);

            // Position dynamic controls inside the analysis panel's control bar area.
            int controlBarHeight = ScaleMetrics(30);
            Rectangle rectAnalysisControls = new Rectangle(rectAnalysis.X, panelDrawingSurface.Top + rectAnalysis.Y, rectAnalysis.Width, controlBarHeight);

            cmbView1.Location = new Point(rectAnalysisControls.X + ScaleMetrics(150), rectAnalysisControls.Y + ScaleMetrics(5));
            cmbView2.Location = new Point(rectAnalysisControls.Right - cmbView2.Width - ScaleMetrics(5), rectAnalysisControls.Y + ScaleMetrics(5));

            int labelPadding = ScaleMetrics(8);
            lblSplitLeft.Location = new Point(cmbView1.Right + labelPadding, rectAnalysisControls.Y + ScaleMetrics(7));

            int sliderX = lblSplitLeft.Right + labelPadding;
            lblSplitRight.Location = new Point(cmbView2.Left - lblSplitRight.Width - labelPadding, rectAnalysisControls.Y + ScaleMetrics(7));

            int sliderWidth = lblSplitRight.Left - sliderX - labelPadding;
            trackViewSplit.Location = new Point(sliderX, rectAnalysisControls.Y + ScaleMetrics(3));
            trackViewSplit.Width = sliderWidth > 0 ? sliderWidth : 1;

            // Position loudness controls inside the stats panel. The column width is the scaled one, so the controls
            // stay inside the rectangle the loudness panel is painted into.
            int loudnessPanelWidth = ScaleMetrics(LayoutConstants.LOUDNESS_PANEL_WIDTH);
            Rectangle rRight = new Rectangle(rectStats.Right - loudnessPanelWidth, panelDrawingSurface.Top + rectStats.Y, loudnessPanelWidth, rectStats.Height);

            // Ensure the panel is large enough to contain the controls before positioning them.
            if (rRight.Width > ScaleMetrics(20) && rRight.Height > ScaleMetrics(60))
            {
                comboBoxStandards.Location = new Point(rRight.X + ScaleMetrics(10), rRight.Y + ScaleMetrics(25));
                comboBoxStandards.Width = rRight.Width - ScaleMetrics(20);
                btnResetLoudness.Location = new Point(rRight.X + ScaleMetrics(10), rRight.Bottom - ScaleMetrics(30));
                btnResetLoudness.Width = rRight.Width - ScaleMetrics(20);
            }

            this.ResumeLayout(true);
        }

        /// <summary>
        /// Updates the text labels for the meter ballistics setting sliders.
        /// </summary>
        private void UpdateSettingsLabels()
        {
            // The slider value is the smoothing coefficient itself: a higher value means the meter reacts more slowly.
            // Labelling it "Meter Response" told the user the opposite of what the control does.
            lblSmoothing.Text = $"Smoothing: {Math.Round(_smoothingFactor * 100)}%";
            lblPeakHold.Text = $"Peak Hold: {_peakHoldTimeMs}ms";
        }

        /// <summary>
        /// Updates the percentage labels for the view split slider.
        /// </summary>
        private void UpdateSplitLabels()
        {
            lblSplitLeft.Text = $"{trackViewSplit.Value}%";
            lblSplitRight.Text = $"{100 - trackViewSplit.Value}%";
        }

        /// <summary>
        /// Ensures that the same tool cannot be selected in both ComboBoxes, preventing logical conflicts.
        /// </summary>
        private void UpdateComboBoxes()
        {
            // Temporarily detach event handlers to prevent circular updates.
            cmbView1.SelectedIndexChanged -= CmbView_SelectedIndexChanged;
            cmbView2.SelectedIndexChanged -= CmbView_SelectedIndexChanged;

            var allTools = (AnalysisTool[])Enum.GetValues(typeof(AnalysisTool));

            // Update the available items for the second view based on the first view's selection.
            var availableForView2 = new List<AnalysisTool>();
            foreach (var tool in allTools)
            {
                if (tool != _panel1Tool)
                {
                    availableForView2.Add(tool);
                }
            }
            cmbView2.DataSource = availableForView2;

            // If the current selection for view 2 is no longer valid, select the first available item.
            if (cmbView2.Items.Contains(_panel2Tool))
            {
                cmbView2.SelectedItem = _panel2Tool;
            }
            else
            {
                _panel2Tool = availableForView2.Count > 0 ? availableForView2[0] : _panel1Tool;
                cmbView2.SelectedItem = _panel2Tool;
            }

            // Update the available items for the first view based on the second view's selection.
            var availableForView1 = new List<AnalysisTool>();
            foreach (var tool in allTools)
            {
                if (tool != _panel2Tool)
                {
                    availableForView1.Add(tool);
                }
            }
            cmbView1.DataSource = availableForView1;

            // If the current selection for view 1 is no longer valid, select the first available item.
            if (cmbView1.Items.Contains(_panel1Tool))
            {
                cmbView1.SelectedItem = _panel1Tool;
            }
            else
            {
                _panel1Tool = availableForView1.Count > 0 ? availableForView1[0] : _panel2Tool;
                cmbView1.SelectedItem = _panel1Tool;
            }

            // Re-attach event handlers.
            cmbView1.SelectedIndexChanged += CmbView_SelectedIndexChanged;
            cmbView2.SelectedIndexChanged += CmbView_SelectedIndexChanged;
        }

        #endregion

    }
}