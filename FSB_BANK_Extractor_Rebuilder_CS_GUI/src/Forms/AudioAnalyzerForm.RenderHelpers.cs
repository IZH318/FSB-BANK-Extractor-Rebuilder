/**
 * @file AudioAnalyzerForm.RenderHelpers.cs
 * @brief Partial of the audio analyzer form: rendering helpers and utilities.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>AudioAnalyzerForm</c> class (the real-time audio visualization window).
 * It holds the small GDI+ drawing helpers, the dB/linear formatting helpers, the channel
 * labelling helpers and the meter/magnitude colour mapping utilities.
 * The code is a verbatim move from the former single-file AudioAnalyzerForm.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-03
 */

using System;
using System.Drawing;
using System.Globalization;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class AudioAnalyzerForm
    {
        #region 9. Rendering Helpers & Utilities

        #region Center Text & Meter Width Helpers
        /// <summary>
        /// Draws centered text on the canvas.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="msg">The message string to display.</param>
        /// <param name="offset">The vertical offset to start drawing from.</param>
        /// <param name="height">The height of the drawing area.</param>
        private void DrawCenterText(Graphics g, string msg, int offset, int height)
        {
            using (Font font = new Font("Segoe UI", 10f))
            using (Brush textBrush = new SolidBrush(AppTheme.LABEL))
            {
                SizeF size = g.MeasureString(msg, font);
                g.DrawString(msg, font, textBrush, (this.panelDrawingSurface.Width - size.Width) / 2, offset + (height - size.Height) / 2);
            }
        }

        /// <summary>
        /// Calculates the required width for the Meters panel based on channel count.
        /// </summary>
        /// <param name="channels">The number of audio channels.</param>
        /// <returns>The calculated width in pixels.</returns>
        private int CalculateMetersPanelWidth(int channels)
        {
            int channelsToCalc = Math.Max(2, channels);

            // The ruler, meter, spacing and padding distances are logical units, so they are converted like the rest
            // of the painted and laid out metrics.
            int rulerAreaWidth = ScaleMetrics(35);
            int meterWidth = ScaleMetrics(20);
            int meterSpacing = ScaleMetrics(15);
            int panelHorizontalPadding = ScaleMetrics(25);
            int totalMetersWidth = (channelsToCalc * meterWidth) + Math.Max(0, channelsToCalc - 1) * meterSpacing;
            return rulerAreaWidth + totalMetersWidth + panelHorizontalPadding;
        }

        #endregion
        #region Vertical Channel Meters
        /// <summary>
        /// Draws vertical volume meters for each audio channel.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the meters will be drawn.</param>
        /// <param name="channels">The number of channels to draw.</param>
        private void DrawVerticalMeters(Graphics g, Rectangle bounds, int channels)
        {
            // Draw panel title.
            g.DrawString("METERS", _fontTitle, _palette.AxisText, bounds.X + 5, bounds.Y + 5);

            if (channels == 0)
            {
                return;
            }

            // Define meter geometry.
            int meterAreaH = bounds.Height - 50;
            int meterAreaY = bounds.Y + 35;
            int meterW = 20;
            int meterSpacing = 15;
            int totalMeterW = (channels * meterW) + ((channels - 1) * meterSpacing);
            int startX = bounds.X + (bounds.Width - totalMeterW - 35) / 2 + 25;

            // Draw the decibel ruler and grid lines.
            float[] dbTicks = { 0, -6, -12, -24, -36, -48, -60 };
            int rulerX = startX - 25;
            foreach (float db in dbTicks)
            {
                float ratio = Math.Max(0, Math.Min(1, (db - AnalysisSettings.METER_MIN_DB) / (0 - AnalysisSettings.METER_MIN_DB)));
                int yPos = meterAreaY + meterAreaH - (int)(ratio * meterAreaH);
                g.DrawString($"{db}", _fontAxis, _palette.AxisText, rulerX + 20, yPos, _palette.RightMiddle);
                g.DrawLine(_palette.Border, rulerX + 22, yPos, startX + totalMeterW, yPos);
            }

            // Draw each channel's meter.
            for (int i = 0; i < channels; i++)
            {
                int xPos = startX + (i * (meterW + meterSpacing));
                Rectangle meterRect = new Rectangle(xPos, meterAreaY, meterW, meterAreaH);

                // Draw meter background.
                g.FillRectangle(_palette.MeterBackground, meterRect);

                // Get smoothed RMS and the held peak value.
                float rms = (_smoothedRMS != null && i < _smoothedRMS.Length) ? _smoothedRMS[i] : 0;
                float peak = (_heldPeak != null && i < _heldPeak.Length) ? _heldPeak[i] : 0;

                // Convert linear values to decibels and then to a height ratio.
                float rmsDb = 20.0f * (float)Math.Log10(rms + 1e-5);
                float peakDb = 20.0f * (float)Math.Log10(peak + 1e-5);
                float rmsRatio = Math.Max(0, Math.Min(1, (rmsDb - AnalysisSettings.METER_MIN_DB) / (0 - AnalysisSettings.METER_MIN_DB)));
                float peakRatio = Math.Max(0, Math.Min(1, (peakDb - AnalysisSettings.METER_MIN_DB) / (0 - AnalysisSettings.METER_MIN_DB)));
                int rmsH = (int)(rmsRatio * meterAreaH);
                int rmsY = meterAreaY + meterAreaH - rmsH;

                // Determine the color of the RMS bar based on its level.
                Brush barBrush = _palette.MeterLow;
                if (rmsDb > -6)
                {
                    barBrush = _palette.MeterMid;
                }
                if (rmsDb > 0)
                {
                    barBrush = _palette.MeterHigh;
                }

                // Draw the RMS bar.
                if (rmsH > 0)
                {
                    g.FillRectangle(barBrush, xPos, rmsY, meterW, rmsH);
                }

                // Draw the peak level indicator line, which holds for the configured peak hold time.
                int peakY = meterAreaY + meterAreaH - (int)(peakRatio * meterAreaH);
                g.DrawLine(_palette.PeakMarker, xPos, peakY, xPos + meterW, peakY);

                // Draw the clip indicator box.
                int clipH = 4;
                Rectangle clipBox = new Rectangle(xPos, meterAreaY - clipH - 2, meterW, clipH);
                bool showClip = (_clipResetTime != null && i < _clipResetTime.Length
                    && _spectrogramClock.ElapsedMilliseconds < _clipResetTime[i]);
                g.FillRectangle(showClip ? _palette.ClipOn : _palette.ClipOff, clipBox);

                // Draw the channel label below the meter.
                g.DrawString($"Ch{i + 1}", _fontAxis, _palette.Label, xPos, meterAreaY + meterAreaH + 2);
            }
        }

        #endregion
        #region Statistics Table Rendering
        /// <summary>
        /// Draws the table of channel statistics.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the table will be drawn.</param>
        private void DrawStatsTable(Graphics g, Rectangle bounds)
        {
            if (bounds.Width < 150)
            {
                return;
            }

            // Draw panel title.
            g.DrawString("CHANNEL STATISTICS", _fontTitle, _palette.AxisText, bounds.X + 10, bounds.Y + 5);

            int startY = bounds.Y + 45;
            int rowH = 18;
            int startX = bounds.X + 10;
            int totalW = bounds.Width - 20;

            int channelsToDisplay = Math.Min(_lastChannelCount, 8);
            if (channelsToDisplay == 0)
            {
                return;
            }

            // Draw the header row.
            DrawStatHeader(g, startX, startY - rowH, totalW, channelsToDisplay);

            // Prepare data arrays for each row.
            string[] peakVals = new string[channelsToDisplay];
            string[] maxRmsVals = new string[channelsToDisplay];
            string[] minRmsVals = new string[channelsToDisplay];
            string[] currentRmsVals = new string[channelsToDisplay];
            string[] clipVals = new string[channelsToDisplay];

            for (int i = 0; i < channelsToDisplay; i++)
            {
                peakVals[i] = FormatDb((_statMaxPeak != null && i < _statMaxPeak.Length) ? _statMaxPeak[i] : 0);
                maxRmsVals[i] = FormatDb((_statMaxRMS != null && i < _statMaxRMS.Length) ? _statMaxRMS[i] : 0);
                minRmsVals[i] = FormatDb((_statMinRMS != null && i < _statMinRMS.Length) ? _statMinRMS[i] : 0);
                currentRmsVals[i] = FormatDb((_smoothedRMS != null && i < _smoothedRMS.Length) ? _smoothedRMS[i] : 0);
                clipVals[i] = (_statClipCount != null && i < _statClipCount.Length) ? _statClipCount[i].ToString() : "0";
            }

            // Draw each data row. The rows that colour their value are given the numeric source, so no formatted
            // string is parsed back to decide a colour.
            DrawStatDataRow(g, startX, startY + (rowH * 0), totalW, "Sample Peak Max", peakVals, _statMaxPeak);
            DrawStatDataRow(g, startX, startY + (rowH * 1), totalW, "Max RMS", maxRmsVals);
            DrawStatDataRow(g, startX, startY + (rowH * 2), totalW, "Min RMS", minRmsVals);
            DrawStatDataRow(g, startX, startY + (rowH * 3), totalW, "Current RMS", currentRmsVals);
            DrawStatDataRow(g, startX, startY + (rowH * 4), totalW, "Clip Events", clipVals, clipCounts: _statClipCount);
            // A DC offset can only be measured when the vectorscope reader published a PCM window; an FMOD event,
            // an item without a source identity or a container FMOD cannot open leaves it unmeasured. Printing
            // 0.0000% in that case was a correct-looking measurement of nothing, so an unavailable value is
            // reported as such.
            string dcText = _statDcOffsetMeasured ? $"{_statDcOffset * 100:F4}%" : "n/a";
            DrawStatRowDynamic(g, y: startY + (rowH * 5),
                cols: new[] { startX, startX + (int)(totalW * 0.45f) },
                vals: new[] { "DC Offset", dcText });
        }

        /// <summary>
        /// Draws the header row for the statistics table.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="x">The starting X coordinate.</param>
        /// <param name="y">The starting Y coordinate.</param>
        /// <param name="width">The total width of the table.</param>
        /// <param name="numChannels">The number of channels to display.</param>
        private void DrawStatHeader(Graphics g, int x, int y, int width, int numChannels)
        {
            int metricWidth = (int)(width * 0.45f);
            if (numChannels > 4)
            {
                metricWidth = (int)(width * 0.35f);
            }
            int valueWidth = (width - metricWidth) / numChannels;

            g.DrawString("METRIC", _fontTitle, _palette.ValueNormal, x, y);

            for (int i = 0; i < numChannels; i++)
            {
                int colX = x + metricWidth + (i * valueWidth);
                string chLabel = GetChannelLabel(i, numChannels);
                g.DrawString(chLabel, _fontTitle, _palette.ValueNormal, colX, y);
            }
        }

        /// <summary>
        /// Draws a single data row for the statistics table.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="x">The starting X coordinate.</param>
        /// <param name="y">The starting Y coordinate.</param>
        /// <param name="width">The total width of the table.</param>
        /// <param name="metric">The name of the metric being displayed.</param>
        /// <param name="values">The array of string values for each channel.</param>
        /// <param name="peakLevels">The linear peak levels behind <paramref name="values"/>, or a null value when the row has none.</param>
        /// <param name="clipCounts">The clip counts behind <paramref name="values"/>, or a null value when the row has none.</param>
        private void DrawStatDataRow(Graphics g, int x, int y, int width, string metric, string[] values, float[] peakLevels = null, int[] clipCounts = null)
        {
            int numChannels = values.Length;
            int metricWidth = (int)(width * 0.45f);
            if (numChannels > 4)
            {
                metricWidth = (int)(width * 0.35f);
            }
            int valueWidth = (width - metricWidth) / numChannels;

            // Draw the metric label.
            g.DrawString(metric, _fontLabel, _palette.Label, x, y);

            // Draw the value for each channel.
            for (int i = 0; i < numChannels; i++)
            {
                // Determine the color from the numeric value, never from the formatted string.
                Brush valBrush = _palette.ValueNormal;
                if (peakLevels != null && i < peakLevels.Length && peakLevels[i] >= AnalysisSettings.CLIP_THRESHOLD)
                {
                    valBrush = _palette.ValueDanger;
                }
                if (clipCounts != null && i < clipCounts.Length && clipCounts[i] > 0)
                {
                    valBrush = _palette.ValueWarning;
                }

                int colX = x + metricWidth + (i * valueWidth);
                g.DrawString(values[i], _fontValue, valBrush, colX, y);
            }
        }

        #endregion
        #region Loudness Panel
        /// <summary>
        /// Returns the loudness standard that is currently selected, falling back to the first configured standard
        /// while no standard is selected.
        /// </summary>
        /// <returns>The selected standard, or a standard with no targets when none is configured.</returns>
        private LoudnessStandard GetSelectedStandard()
        {
            LoudnessStandard standard = _selectedStandard;
            if (!string.IsNullOrEmpty(standard.Name))
            {
                return standard;
            }

            if (_loudnessStandards != null && _loudnessStandards.Count > 0)
            {
                return _loudnessStandards[0];
            }

            return default;
        }

        /// <summary>
        /// Draws the loudness information panel.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the panel will be drawn.</param>
        private void DrawLoudnessPanel(Graphics g, Rectangle bounds)
        {
            // Draw panel title.
            g.DrawString("LOUDNESS", _fontTitle, _palette.AxisText, bounds.X + 10, bounds.Y + 5);

            int startY = bounds.Y + 55;
            int rowH = 18;
            int startX = bounds.X + 10;
            int valX = startX + (int)(bounds.Width * 0.5f);

            // The standard comes from the combo box and can be unset while the form is being rebuilt, so it is read
            // through the null safe accessor instead of a direct field dereference.
            LoudnessStandard standard = GetSelectedStandard();

            // Determine colors and feedback text based on compliance with the selected standard.
            Brush colorIntegrated = _palette.ValueNormal;
            Brush colorTruePeak = _palette.ValueNormal;
            string feedbackText = " ";
            Brush feedbackBrush = _palette.Label;

            // Check integrated loudness compliance. FMOD reports -infinity for a silent item, and a raw float
            // interpolation would draw "-Infinity LUFS" as if it were a measurement.
            if (standard.TargetIntegratedLoudness.HasValue)
            {
                float targetLoudness = standard.TargetIntegratedLoudness.Value;
                float measuredLoudness = _loudnessInfo.integratedloudness;
                float diff = measuredLoudness - targetLoudness;

                if (float.IsNaN(measuredLoudness) || float.IsInfinity(measuredLoudness))
                {
                    feedbackText = "Loudness: n/a";
                    feedbackBrush = _palette.ValueNormal;
                }
                else if (Math.Abs(diff) <= 0.5f)
                {
                    colorIntegrated = _palette.ValueOk;
                    feedbackText = "Loudness: OK";
                    feedbackBrush = _palette.ValueOk;
                }
                else
                {
                    colorIntegrated = _palette.ValueWarning;
                    feedbackText = $"Loudness: {(diff > 0 ? "+" : "")}{diff:F1} LU";
                    feedbackBrush = _palette.ValueWarning;
                }
            }
            else
            {
                feedbackText = "Absolute Scale";
            }

            // Check true peak compliance.
            if (standard.MaxTruePeak.HasValue && _statMaxTruePeak > standard.MaxTruePeak.Value)
            {
                colorTruePeak = _palette.ValueDanger;
            }

            // Draw each loudness metric row.
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 0), "Integrated", FormatLoudness(_loudnessInfo.integratedloudness, "LUFS"), colorIntegrated);
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 1), "Short-Term Max", FormatLoudness(_statMaxShortTermLUFS, "LUFS"), _palette.ValueNormal);
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 2), "Momentary Max", FormatLoudness(_statMaxMomentaryLUFS, "LUFS"), _palette.ValueNormal);
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 3), "True Peak Max", FormatLoudness(_statMaxTruePeak, "dBTP", "F2"), colorTruePeak);

            // Draw the feedback text at the bottom.
            g.DrawString(feedbackText, _fontTitle, feedbackBrush, bounds.X + (bounds.Width / 2), bounds.Bottom - 55, _palette.Center);
        }

        /// <summary>
        /// Formats a loudness/true-peak value, showing "n/a" for a non-finite measurement.
        /// </summary>
        /// <param name="value">Measured value.</param>
        /// <param name="unit">Unit suffix, such as "LUFS" or "dBTP".</param>
        /// <param name="format">Numeric format; defaults to one decimal place.</param>
        /// <returns>The formatted value, or "n/a" when the measurement is NaN or infinite.</returns>
        private static string FormatLoudness(float value, string unit, string format = "F1")
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                return "n/a";
            }

            return value.ToString(format, CultureInfo.InvariantCulture) + " " + unit;
        }

        #endregion
        #region Dynamic Row Drawing & Channel Labels
        /// <summary>
        /// Draws a single row of dynamic statistics with label and value columns.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="y">The Y coordinate of the row.</param>
        /// <param name="cols">An array of X coordinates for each column.</param>
        /// <param name="vals">An array of string values for each column.</param>
        private void DrawStatRowDynamic(Graphics g, int y, int[] cols, string[] vals)
        {
            // Draw the label for the row.
            g.DrawString(vals[0], _fontLabel, _palette.Label, cols[0], y);

            // Draw the value for the row.
            if (vals.Length > 1)
            {
                g.DrawString(vals[1], _fontValue, _palette.ValueNormal, cols[1], y);
            }
        }

        /// <summary>
        /// Draws a row of loudness data with specific coloring for the value.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="labelX">The X coordinate for the label.</param>
        /// <param name="valX">The X coordinate for the value.</param>
        /// <param name="y">The Y coordinate for the row.</param>
        /// <param name="label">The label text.</param>
        /// <param name="val">The value text.</param>
        /// <param name="valBrush">The brush for the value text.</param>
        private void DrawLoudnessRowDynamic(Graphics g, int labelX, int valX, int y, string label, string val, Brush valBrush)
        {
            // Draw the label for the row.
            g.DrawString(label, _fontLabel, _palette.Label, labelX, y);

            // Draw the value with the specified brush.
            g.DrawString(val, _fontValue, valBrush, valX, y);
        }

        /// <summary>
        /// Gets a standard label for a given channel index (e.g., "L", "R", "C").
        /// </summary>
        /// <param name="channelIndex">The index of the channel.</param>
        /// <param name="totalChannels">The total number of channels.</param>
        /// <returns>A string label for the channel.</returns>
        private string GetChannelLabel(int channelIndex, int totalChannels)
        {
            if (totalChannels == 1)
            {
                return "Mono";
            }
            if (totalChannels == 2)
            {
                return (channelIndex == 0) ? "L" : "R";
            }

            // 5.1 Surround.
            if (totalChannels == 6)
            {
                string[] labels = { "L", "R", "C", "LFE", "SL", "SR" };
                return (channelIndex < labels.Length) ? labels[channelIndex] : $"Ch{channelIndex + 1}";
            }

            // 7.1 Surround.
            if (totalChannels == 8)
            {
                string[] labels = { "L", "R", "C", "LFE", "BL", "BR", "SL", "SR" };
                return (channelIndex < labels.Length) ? labels[channelIndex] : $"Ch{channelIndex + 1}";
            }
            return $"Ch{channelIndex + 1}";
        }

        #endregion
        #region Value Formatting & Color Mapping
        /// <summary>
        /// Formats a linear amplitude value (0.0 to 1.0) to a decibel string.
        /// </summary>
        /// <param name="lin">The linear amplitude value.</param>
        /// <returns>The value formatted as a decibel string (e.g., "-6.02 dB").</returns>
        private string FormatDb(float lin)
        {
            if (lin <= 0)
            {
                return "-inf dB";
            }
            float db = 20.0f * (float)Math.Log10(lin);

            // Invariant on purpose: the value is a measurement, so a locale with a decimal comma must not turn the
            // decimal point of the display into a different separator.
            return db.ToString("F2", CultureInfo.InvariantCulture) + " dB";
        }

        /// <summary>
        /// Gets a color for the spectrogram based on signal magnitude.
        /// </summary>
        /// <param name="magnitude">The signal magnitude from the FFT.</param>
        /// <returns>A color representing the magnitude, creating a heat map effect.</returns>
        private Color GetColorForMagnitude(float magnitude)
        {
            // Convert linear magnitude to decibels and normalize it to a 0-1 range.
            // Map -80dB to 0dB range.
            float db = 20 * (float)Math.Log10(magnitude + 1e-9);
            float normalized = Math.Max(0, Math.Min(1, (db + 80) / 80));

            // Use a gradient (Blue -> Cyan -> Green -> Yellow -> Red) for the heatmap.
            if (normalized < 0.25f)
            {
                // Blue.
                return Color.FromArgb(0, 0, (int)(normalized * 4 * 255));
            }
            if (normalized < 0.5f)
            {
                // Blue to Cyan.
                return Color.FromArgb(0, (int)((normalized - 0.25f) * 4 * 255), 255);
            }
            if (normalized < 0.75f)
            {
                // Cyan to Green to Yellow.
                return Color.FromArgb((int)((normalized - 0.5f) * 4 * 255), 255, (int)(255 - (normalized - 0.5f) * 4 * 255));
            }

            // Yellow to Red.
            return Color.FromArgb(255, (int)(255 - (normalized - 0.75f) * 4 * 255), 0);
        }

        #endregion
        #endregion

    }
}