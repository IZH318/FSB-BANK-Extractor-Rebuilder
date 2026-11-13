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
 *  - Last Update: 2026-11-13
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
            const int RULER_AREA_WIDTH = 35;
            const int METER_WIDTH = 20;
            const int METER_SPACING = 15;
            const int PANEL_HORIZONTAL_PADDING = 25;
            int totalMetersWidth = (channelsToCalc * METER_WIDTH) + Math.Max(0, channelsToCalc - 1) * METER_SPACING;
            return RULER_AREA_WIDTH + totalMetersWidth + PANEL_HORIZONTAL_PADDING;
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
            using (Brush titleBrush = new SolidBrush(AppTheme.AXIS_TEXT))
            {
                g.DrawString("METERS", _fontTitle, titleBrush, bounds.X + 5, bounds.Y + 5);
            }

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
            using (Pen gridPen = new Pen(AppTheme.GRID))
            using (Brush textBrush = new SolidBrush(AppTheme.AXIS_TEXT))
            using (StringFormat sfRight = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            {
                foreach (float db in dbTicks)
                {
                    float ratio = Math.Max(0, Math.Min(1, (db - AnalysisSettings.METER_MIN_DB) / (0 - AnalysisSettings.METER_MIN_DB)));
                    int yPos = meterAreaY + meterAreaH - (int)(ratio * meterAreaH);
                    g.DrawString($"{db}", _fontAxis, textBrush, rulerX + 20, yPos, sfRight);
                    g.DrawLine(gridPen, rulerX + 22, yPos, startX + totalMeterW, yPos);
                }
            }

            // Draw each channel's meter.
            for (int i = 0; i < channels; i++)
            {
                int xPos = startX + (i * (meterW + meterSpacing));
                Rectangle meterRect = new Rectangle(xPos, meterAreaY, meterW, meterAreaH);

                // Draw meter background.
                using (Brush meterBgBrush = new SolidBrush(AppTheme.METER_BG))
                {
                    g.FillRectangle(meterBgBrush, meterRect);
                }

                // Get smoothed RMS and Peak values.
                float rms = (_smoothedRMS != null && i < _smoothedRMS.Length) ? _smoothedRMS[i] : 0;
                float peak = (_smoothedPeak != null && i < _smoothedPeak.Length) ? _smoothedPeak[i] : 0;

                // Convert linear values to decibels and then to a height ratio.
                float rmsDb = 20.0f * (float)Math.Log10(rms + 1e-5);
                float peakDb = 20.0f * (float)Math.Log10(peak + 1e-5);
                float rmsRatio = Math.Max(0, Math.Min(1, (rmsDb - AnalysisSettings.METER_MIN_DB) / (0 - AnalysisSettings.METER_MIN_DB)));
                float peakRatio = Math.Max(0, Math.Min(1, (peakDb - AnalysisSettings.METER_MIN_DB) / (0 - AnalysisSettings.METER_MIN_DB)));
                int rmsH = (int)(rmsRatio * meterAreaH);
                int rmsY = meterAreaY + meterAreaH - rmsH;

                // Determine the color of the RMS bar based on its level.
                Color barColor = AppTheme.METER_LOW;
                if (rmsDb > -6)
                {
                    barColor = AppTheme.METER_MID;
                }
                if (rmsDb > 0)
                {
                    barColor = AppTheme.METER_HIGH;
                }

                // Draw the RMS bar.
                using (Brush barBrush = new SolidBrush(barColor))
                {
                    if (rmsH > 0)
                    {
                        g.FillRectangle(barBrush, xPos, rmsY, meterW, rmsH);
                    }
                }

                // Draw the peak level indicator line.
                int peakY = meterAreaY + meterAreaH - (int)(peakRatio * meterAreaH);
                using (Pen peakPen = new Pen(AppTheme.VAL_NORMAL))
                {
                    g.DrawLine(peakPen, xPos, peakY, xPos + meterW, peakY);
                }

                // Draw the clip indicator box.
                int clipH = 4;
                Rectangle clipBox = new Rectangle(xPos, meterAreaY - clipH - 2, meterW, clipH);
                bool showClip = (_clipResetTime != null && i < _clipResetTime.Length && DateTime.Now.Ticks < _clipResetTime[i]);
                using (Brush clipBrush = new SolidBrush(showClip ? AppTheme.CLIP_ON : AppTheme.CLIP_OFF))
                {
                    g.FillRectangle(clipBrush, clipBox);
                }

                // Draw the channel label below the meter.
                using (Brush labelBrush = new SolidBrush(AppTheme.LABEL))
                {
                    g.DrawString($"Ch{i + 1}", _fontAxis, labelBrush, xPos, meterAreaY + meterAreaH + 2);
                }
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
            using (Brush titleBrush = new SolidBrush(AppTheme.AXIS_TEXT))
            {
                g.DrawString("CHANNEL STATISTICS", _fontTitle, titleBrush, bounds.X + 10, bounds.Y + 5);
            }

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

            // Draw each data row.
            DrawStatDataRow(g, startX, startY + (rowH * 0), totalW, "Sample Peak Max", peakVals, checkPeak: true);
            DrawStatDataRow(g, startX, startY + (rowH * 1), totalW, "Max RMS", maxRmsVals);
            DrawStatDataRow(g, startX, startY + (rowH * 2), totalW, "Min RMS", minRmsVals);
            DrawStatDataRow(g, startX, startY + (rowH * 3), totalW, "Current RMS", currentRmsVals);
            DrawStatDataRow(g, startX, startY + (rowH * 4), totalW, "Clipped Samples", clipVals, checkClip: true);
            DrawStatRowDynamic(g, y: startY + (rowH * 5),
                cols: new[] { startX, startX + (int)(totalW * 0.45f) },
                vals: new[] { "DC Offset", $"{_statDcOffset * 100:F4}%" });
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

            using (Brush headerBrush = new SolidBrush(AppTheme.VAL_NORMAL))
            {
                g.DrawString("METRIC", _fontTitle, headerBrush, x, y);

                for (int i = 0; i < numChannels; i++)
                {
                    int colX = x + metricWidth + (i * valueWidth);
                    string chLabel = GetChannelLabel(i, numChannels);
                    g.DrawString(chLabel, _fontTitle, headerBrush, colX, y);
                }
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
        /// <param name="checkPeak">A flag to indicate if peak values should be color-coded for clipping.</param>
        /// <param name="checkClip">A flag to indicate if clip counts should be color-coded.</param>
        private void DrawStatDataRow(Graphics g, int x, int y, int width, string metric, string[] values, bool checkPeak = false, bool checkClip = false)
        {
            int numChannels = values.Length;
            int metricWidth = (int)(width * 0.45f);
            if (numChannels > 4)
            {
                metricWidth = (int)(width * 0.35f);
            }
            int valueWidth = (width - metricWidth) / numChannels;

            // Draw the metric label.
            using (Brush labelBrush = new SolidBrush(AppTheme.LABEL))
            {
                g.DrawString(metric, _fontLabel, labelBrush, x, y);
            }

            // Draw the value for each channel.
            for (int i = 0; i < numChannels; i++)
            {
                // Determine the color based on value thresholds.
                Color valColor = AppTheme.VAL_NORMAL;
                if (checkPeak && ParseDb(values[i]) >= 0)
                {
                    valColor = AppTheme.VAL_DANGER;
                }
                if (checkClip && int.Parse(values[i]) > 0)
                {
                    valColor = AppTheme.VAL_WARNING;
                }

                using (Brush bVal = new SolidBrush(valColor))
                {
                    int colX = x + metricWidth + (i * valueWidth);
                    g.DrawString(values[i], _fontValue, bVal, colX, y);
                }
            }
        }

        #endregion
        #region Loudness Panel
        /// <summary>
        /// Draws the loudness information panel.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the panel will be drawn.</param>
        private void DrawLoudnessPanel(Graphics g, Rectangle bounds)
        {
            // Draw panel title.
            using (Brush titleBrush = new SolidBrush(AppTheme.AXIS_TEXT))
            {
                g.DrawString("LOUDNESS", _fontTitle, titleBrush, bounds.X + 10, bounds.Y + 5);
            }

            int startY = bounds.Y + 55;
            int rowH = 18;
            int startX = bounds.X + 10;
            int valX = startX + (int)(bounds.Width * 0.5f);

            // Determine colors and feedback text based on compliance with the selected standard.
            var colorIntegrated = AppTheme.VAL_NORMAL;
            var colorTruePeak = AppTheme.VAL_NORMAL;
            string feedbackText = " ";
            Color feedbackColor = AppTheme.LABEL;

            // Check integrated loudness compliance.
            if (_selectedStandard.TargetIntegratedLoudness.HasValue)
            {
                float targetLoudness = _selectedStandard.TargetIntegratedLoudness.Value;
                float measuredLoudness = _loudnessInfo.integratedloudness;
                float diff = measuredLoudness - targetLoudness;

                if (Math.Abs(diff) <= 0.5f)
                {
                    colorIntegrated = AppTheme.VAL_OK;
                    feedbackText = "Loudness: OK";
                    feedbackColor = AppTheme.VAL_OK;
                }
                else
                {
                    colorIntegrated = AppTheme.VAL_WARNING;
                    feedbackText = $"Loudness: {(diff > 0 ? "+" : "")}{diff:F1} LU";
                    feedbackColor = AppTheme.VAL_WARNING;
                }
            }
            else
            {
                feedbackText = "Absolute Scale";
            }

            // Check true peak compliance.
            if (_selectedStandard.MaxTruePeak.HasValue && _statMaxTruePeak > _selectedStandard.MaxTruePeak.Value)
            {
                colorTruePeak = AppTheme.VAL_DANGER;
            }

            // Draw each loudness metric row.
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 0), "Integrated", $"{_loudnessInfo.integratedloudness:F1} LUFS", colorIntegrated);
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 1), "Short-Term Max", $"{_statMaxShortTermLUFS:F1} LUFS", AppTheme.VAL_NORMAL);
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 2), "Momentary Max", $"{_statMaxMomentaryLUFS:F1} LUFS", AppTheme.VAL_NORMAL);
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 3), "True Peak Max", $"{_statMaxTruePeak:F2} dBTP", colorTruePeak);

            // Draw the feedback text at the bottom.
            using (StringFormat sfCenter = new StringFormat { Alignment = StringAlignment.Center })
            using (Brush feedbackBrush = new SolidBrush(feedbackColor))
            {
                g.DrawString(feedbackText, _fontTitle, feedbackBrush, bounds.X + (bounds.Width / 2), bounds.Bottom - 55, sfCenter);
            }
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
            using (Brush labelBrush = new SolidBrush(AppTheme.LABEL))
            {
                g.DrawString(vals[0], _fontLabel, labelBrush, cols[0], y);
            }

            // Draw the value for the row.
            if (vals.Length > 1)
            {
                using (Brush valueBrush = new SolidBrush(AppTheme.VAL_NORMAL))
                {
                    g.DrawString(vals[1], _fontValue, valueBrush, cols[1], y);
                }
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
        /// <param name="valColor">The color for the value text.</param>
        private void DrawLoudnessRowDynamic(Graphics g, int labelX, int valX, int y, string label, string val, Color valColor)
        {
            // Draw the label for the row.
            using (Brush labelBrush = new SolidBrush(AppTheme.LABEL))
            {
                g.DrawString(label, _fontLabel, labelBrush, labelX, y);
            }

            // Draw the value with the specified color.
            using (Brush valBrush = new SolidBrush(valColor))
            {
                g.DrawString(val, _fontValue, valBrush, valX, y);
            }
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

            // Invariant on purpose: this string is parsed back by ParseDb to decide whether a peak is clipping, so
            // formatting and parsing must use one explicit culture instead of depending on the machine locale; the
            // display then reads the same whatever decimal separator the user's locale uses.
            return db.ToString("F2", CultureInfo.InvariantCulture) + " dB";
        }

        /// <summary>
        /// Parses a decibel string back to a float value.
        /// </summary>
        /// <param name="dbStr">The decibel string to parse. Can be <c>null</c>.</param>
        /// <returns>The parsed float value in decibels, or <c>-999</c> when the value cannot be read.</returns>
        private float ParseDb(string dbStr)
        {
            if (string.IsNullOrEmpty(dbStr) || dbStr.StartsWith("-inf", StringComparison.Ordinal))
            {
                return -999;
            }

            string num = dbStr.Replace(" dB", string.Empty);

            // Parsed with the same culture used by FormatDb, and a failed parse is treated as "not clipping" rather
            // than silently reading as zero (which is exactly the 0 dBFS clipping threshold).
            return float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float result)
                ? result
                : -999;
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