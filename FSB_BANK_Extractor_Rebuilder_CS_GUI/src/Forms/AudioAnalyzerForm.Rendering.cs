/**
 * @file AudioAnalyzerForm.Rendering.cs
 * @brief Partial of the audio analyzer form: main rendering logic and sub-renderers.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>AudioAnalyzerForm</c> class (the real-time audio visualization window).
 * It holds the main paint entry point, the panel/split layout rendering and the individual
 * visualizers (spectrum, spectrogram, oscilloscope, vectorscope) together with the layout of the
 * stats section; the meters, statistics table and loudness panel renderers live in the render helpers.
 * The code is a verbatim move from the former single-file AudioAnalyzerForm.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-13
 */

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class AudioAnalyzerForm
    {
        #region 7. Main Rendering Logic

        #region Panel Layout & Form Paint
        /// <summary>
        /// Handles the Paint event of the form.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="PaintEventArgs"/> instance containing the event data.</param>
        private void AudioAnalyzerForm_Paint(object sender, PaintEventArgs e)
        {
            // All drawing logic is handled by panelDrawingSurface_Paint to leverage
            // double buffering and prevent rendering on the main form surface.
        }

        /// <summary>
        /// Handles the Paint event of the main drawing panel, orchestrating all rendering.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="PaintEventArgs"/> instance containing the event data.</param>
        private void panelDrawingSurface_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(AppTheme.BG);

            Panel panel = sender as Panel;
            int w = panel.ClientSize.Width;
            int h = panel.ClientSize.Height;

            // If not initialized, display a message and exit.
            if (!_isInitialized || this.IsDisposed)
            {
                DrawCenterText(g, "Audio Data Not Available", 0, h);
                return;
            }

            // Calculate the rectangles for each major UI section.
            int availH = h - (LayoutConstants.PADDING * 4);
            int hWave = (int)(availH * LayoutConstants.RATIO_WAVEFORM);
            int hAnalysis = (int)(availH * LayoutConstants.RATIO_ANALYSIS);
            int hStats = availH - hWave - hAnalysis;

            Rectangle rectWave = new Rectangle(LayoutConstants.PADDING, LayoutConstants.PADDING, w - (LayoutConstants.PADDING * 2), hWave);
            Rectangle rectAnalysis = new Rectangle(LayoutConstants.PADDING, rectWave.Bottom + LayoutConstants.PADDING, w - (LayoutConstants.PADDING * 2), hAnalysis);
            Rectangle rectStats = new Rectangle(LayoutConstants.PADDING, rectAnalysis.Bottom + LayoutConstants.PADDING, w - (LayoutConstants.PADDING * 2), hStats);

            // Call the dedicated rendering methods for each section.
            DrawTimelineAndVectorscope(g, rectWave);
            DrawAnalysisPanel(g, rectAnalysis);
            DrawDetailedStats(g, rectStats);
        }

        #endregion
        #region Timeline & Analysis Panel Rendering
        /// <summary>
        /// Draws the top section, which contains the Timeline and Vectorscope panels.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the section will be drawn.</param>
        private void DrawTimelineAndVectorscope(Graphics g, Rectangle bounds)
        {
            // Calculate panel rectangles for timeline and vectorscope.
            int vectorscopePanelSize = bounds.Height;
            Rectangle rectVectorscopePanel = new Rectangle(bounds.Right - vectorscopePanelSize, bounds.Y, vectorscopePanelSize, bounds.Height);
            Rectangle rectTimelinePanel = new Rectangle(bounds.X, bounds.Y, bounds.Width - vectorscopePanelSize - LayoutConstants.PADDING, bounds.Height);

            // Draw the Timeline Panel.
            using (Brush panelBrush = new SolidBrush(AppTheme.PANEL_BG))
            using (Pen borderPen = new Pen(AppTheme.GRID))
            using (Brush titleBrush = new SolidBrush(AppTheme.AXIS_TEXT))
            {
                g.FillRectangle(panelBrush, rectTimelinePanel);
                g.DrawRectangle(borderPen, rectTimelinePanel);
                Region prev = g.Clip;
                g.SetClip(rectTimelinePanel);

                // Draw the pre-rendered static waveform.
                Rectangle waveArea = new Rectangle(rectTimelinePanel.X + LayoutConstants.PADDING, rectTimelinePanel.Y + 20, rectTimelinePanel.Width - LayoutConstants.PADDING * 2, rectTimelinePanel.Height - 20 - LayoutConstants.PADDING);
                if (_staticWaveformBitmap != null)
                {
                    g.DrawImage(_staticWaveformBitmap, waveArea);
                }

                // Draw the playhead and time information if audio is playing.
                if (_activeChannel.hasHandle() && _totalLengthMs > 0)
                {
                    // Read the playback position under the shared lock; all drawing below stays outside it.
                    uint positionMs;
                    lock (_fmodLock ?? _fmodFallbackLock)
                    {
                        _activeChannel.getPosition(out positionMs, TIMEUNIT.MS);
                    }
                    float progress = (float)positionMs / _totalLengthMs;
                    int xPos = waveArea.X + (int)(waveArea.Width * progress);

                    // Draw the vertical red playhead line.
                    using (Pen playheadPen = new Pen(AppTheme.PLAYHEAD, 1))
                    {
                        g.DrawLine(playheadPen, xPos, rectTimelinePanel.Top, xPos, rectTimelinePanel.Bottom);
                    }

                    // Draw time and format information.
                    g.DrawString($"TIMELINE: {TimeSpan.FromMilliseconds(positionMs):mm\\:ss\\.fff} / {TimeSpan.FromMilliseconds(_totalLengthMs):mm\\:ss\\.fff}",
                        _fontTitle, titleBrush, rectTimelinePanel.X + 5, rectTimelinePanel.Y + 2);

                    if (!string.IsNullOrEmpty(_audioInfoString))
                    {
                        using (StringFormat sfRight = new StringFormat { Alignment = StringAlignment.Far })
                        {
                            g.DrawString(_audioInfoString, _fontTitle, titleBrush, rectTimelinePanel.Right - 5, rectTimelinePanel.Y + 2, sfRight);
                        }
                    }
                }
                g.Clip = prev;
                prev.Dispose();
            }

            // Draw the Vectorscope panel.
            DrawVectorscope(g, rectVectorscopePanel);
        }

        /// <summary>
        /// Draws the middle panel containing dynamic analysis tools.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the panel will be drawn.</param>
        private void DrawAnalysisPanel(Graphics g, Rectangle bounds)
        {
            using (Brush panelBrush = new SolidBrush(AppTheme.PANEL_BG))
            using (Pen borderPen = new Pen(AppTheme.GRID))
            using (Brush titleBrush = new SolidBrush(AppTheme.AXIS_TEXT))
            {
                g.FillRectangle(panelBrush, bounds);
                g.DrawRectangle(borderPen, bounds);
                Region prev = g.Clip;
                g.SetClip(bounds);

                // Define the area below the control bar for rendering the tools.
                int controlBarHeight = 30;
                Rectangle rectRender = new Rectangle(bounds.X, bounds.Y + controlBarHeight, bounds.Width, bounds.Height - controlBarHeight);

                g.DrawString("ANALYSIS TOOLS", _fontTitle, titleBrush, bounds.X + 5, bounds.Y + 7);

                int splitPoint = rectRender.X + (int)(rectRender.Width * _splitRatio);

                // Define padded rectangles for each tool to create a visual border.
                int internalPadding = 5;
                Rectangle rect1 = new Rectangle(
                    rectRender.X + internalPadding,
                    rectRender.Y + internalPadding,
                    (splitPoint - rectRender.X) - internalPadding - (_splitRatio < 0.99f ? 2 : internalPadding),
                    rectRender.Height - (internalPadding * 2)
                    );

                Rectangle rect2 = new Rectangle(
                    splitPoint + (_splitRatio > 0.01f ? 2 : internalPadding),
                    rectRender.Y + internalPadding,
                    (rectRender.Right - splitPoint) - internalPadding - (_splitRatio > 0.01f ? 2 : internalPadding),
                    rectRender.Height - (internalPadding * 2)
                    );

                // Draw the selected tools in their respective rectangles.
                if (rect1.Width > 1)
                {
                    DrawTool(g, _panel1Tool, rect1);
                }
                if (rect2.Width > 1)
                {
                    DrawTool(g, _panel2Tool, rect2);
                }

                // Draw a separator line between the two tool views if split is active.
                if (_splitRatio > 0.01f && _splitRatio < 0.99f)
                {
                    using (Pen separatorPen = new Pen(AppTheme.GRID))
                    {
                        g.DrawLine(separatorPen, splitPoint, rectRender.Top, splitPoint, rectRender.Bottom);
                    }
                }

                g.Clip = prev;
                prev.Dispose();
            }
        }

        #endregion
        #region Tool & Detailed Stats Drawing
        /// <summary>
        /// Dispatches the drawing call to the appropriate rendering method based on the selected tool.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="tool">The analysis tool to draw.</param>
        /// <param name="bounds">The rectangular area where the tool will be drawn.</param>
        private void DrawTool(Graphics g, AnalysisTool tool, Rectangle bounds)
        {
            switch (tool)
            {
                case AnalysisTool.Oscilloscope:
                    DrawRealtimeOscilloscope(g, bounds);
                    break;
                case AnalysisTool.Spectrum:
                    DrawSpectrum(g, bounds);
                    break;
                case AnalysisTool.Spectrogram:
                    DrawSpectrogram(g, bounds, _currentSampleRate / 2.0f);
                    break;
            }
        }

        /// <summary>
        /// Draws the detailed statistics panel including meters, numeric stats, and loudness info.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the statistics will be drawn.</param>
        private void DrawDetailedStats(Graphics g, Rectangle bounds)
        {
            using (Brush panelBrush = new SolidBrush(AppTheme.PANEL_BG))
            using (Pen borderPen = new Pen(AppTheme.GRID))
            using (Pen separatorPen = new Pen(AppTheme.GRID))
            {
                g.FillRectangle(panelBrush, bounds);
                g.DrawRectangle(borderPen, bounds);
                Region prev = g.Clip;
                g.SetClip(bounds);

                // Calculate the rectangles for the three sub-panels: meters, stats, and loudness.
                int metersPanelWidth = CalculateMetersPanelWidth(_lastChannelCount);
                Rectangle rMeters = new Rectangle(bounds.X, bounds.Y, metersPanelWidth, bounds.Height);
                Rectangle rRight = new Rectangle(bounds.Right - LayoutConstants.LOUDNESS_PANEL_WIDTH, bounds.Y, LayoutConstants.LOUDNESS_PANEL_WIDTH, bounds.Height);
                Rectangle rStats = new Rectangle(rMeters.Right, bounds.Y, rRight.Left - rMeters.Right, bounds.Height);

                // Draw vertical separators between the sub-panels.
                g.DrawLine(separatorPen, rMeters.Right, bounds.Top + 10, rMeters.Right, bounds.Bottom - 10);
                g.DrawLine(separatorPen, rStats.Right, bounds.Top + 10, rStats.Right, bounds.Bottom - 10);

                // Call the dedicated rendering methods for each sub-panel.
                DrawVerticalMeters(g, rMeters, _lastChannelCount);
                DrawStatsTable(g, rStats);
                DrawLoudnessPanel(g, rRight);

                g.Clip = prev;
                prev.Dispose();
            }
        }

        #endregion
        #endregion

        #region 8. Sub-Renderers (Visualizers)

        #region Spectrum Visualizer
        /// <summary>
        /// Draws the real-time frequency spectrum analyzer.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the spectrum will be drawn.</param>
        private void DrawSpectrum(Graphics g, Rectangle bounds)
        {
            Region prev = g.Clip;
            g.SetClip(bounds);

            // Define graph dimensions, accounting for axes and padding.
            int yAxisWidth = 35;
            int xAxisHeight = 20;
            int topPadding = 10;
            int hPadding = 5;
            Rectangle graphRect = new Rectangle(bounds.X + yAxisWidth, bounds.Y + topPadding, bounds.Width - yAxisWidth - hPadding, bounds.Height - xAxisHeight - topPadding);

            if (graphRect.Width <= 0 || graphRect.Height <= 0)
            {
                g.Clip = prev;
                prev.Dispose();
                return;
            }

            // Draw the graph background.
            using (Brush bgBrush = new SolidBrush(AppTheme.GRAPH_BG))
            {
                g.FillRectangle(bgBrush, graphRect);
            }

            // Draw the axis grid and labels.
            using (Pen gridPen = new Pen(AppTheme.GRID) { DashStyle = DashStyle.Dot })
            using (Brush axisBrush = new SolidBrush(AppTheme.AXIS_TEXT))
            using (StringFormat sfRight = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            using (StringFormat sfCenter = new StringFormat { Alignment = StringAlignment.Center })
            {
                // Draw Y-Axis (dB) with standard audio level markers.
                float dbRange = AnalysisSettings.SPECTRUM_MAX_DB - AnalysisSettings.SPECTRUM_MIN_DB;
                float[] dbMarkers = { 0, -6, -12, -24, -36, -48, -60 };
                foreach (float db in dbMarkers)
                {
                    if (db > AnalysisSettings.SPECTRUM_MAX_DB || db < AnalysisSettings.SPECTRUM_MIN_DB)
                    {
                        continue;
                    }

                    int y = graphRect.Top + (int)((AnalysisSettings.SPECTRUM_MAX_DB - db) / dbRange * graphRect.Height);
                    g.DrawLine(gridPen, graphRect.Left, y, graphRect.Right, y);
                    g.DrawString($"{db:F0}dB", _fontAxis, axisBrush, graphRect.Left - 4, y, sfRight);
                }

                // Draw X-Axis (Frequency) on a logarithmic scale.
                float nyquist = _currentSampleRate / 2.0f;
                float[] freqMarkers = { 100, 1000, 5000, 10000, 20000 };
                foreach (float freq in freqMarkers)
                {
                    if (freq > nyquist || freq < 20.0f)
                    {
                        continue;
                    }

                    float xRatio = (float)(Math.Log10(freq / 20.0) / Math.Log10(nyquist / 20.0));
                    int xPos = graphRect.Left + (int)(graphRect.Width * xRatio);
                    g.DrawLine(gridPen, xPos, graphRect.Top, xPos, graphRect.Bottom);
                    string label = (freq >= 1000) ? $"{freq / 1000}k" : $"{freq}";
                    g.DrawString(label, _fontAxis, axisBrush, xPos, graphRect.Bottom + 2, sfCenter);
                }
            }

            // Draw the spectrum bars using the latest FFT data.
            if (_spectrumHistory.Count > 0)
            {
                float[] spectrum = _spectrumHistory[_spectrumHistory.Count - 1];
                int numBins = spectrum.Length / 2;

                // One gradient brush spans the whole graph height and every bar is filled with it; the previous code
                // created a separate LinearGradientBrush per pixel column, which is thousands of native GDI+ objects
                // per second at 60 fps. The gradient is vertical only, so a single brush paints the same result.
                using (Brush barBrush = new LinearGradientBrush(
                    new PointF(graphRect.Left, graphRect.Bottom),
                    new PointF(graphRect.Left, graphRect.Top),
                    AppTheme.FFT_BOTTOM,
                    AppTheme.FFT_TOP))
                {
                    // Iterate through each horizontal pixel of the graph area.
                    for (int x = 0; x < graphRect.Width; x++)
                    {
                        // Map the pixel's x-coordinate to a logarithmic frequency.
                        float xRatio = (float)x / graphRect.Width;
                        float freq = 20.0f * (float)Math.Pow(_currentSampleRate / 2.0 / 20.0, xRatio);
                        int bin = (int)(freq * spectrum.Length / _currentSampleRate);

                        if (bin >= numBins)
                        {
                            continue;
                        }

                        // Convert the magnitude from the FFT bin to decibels.
                        float db = 20 * (float)Math.Log10(spectrum[bin] + 1e-9);
                        float dbRange = AnalysisSettings.SPECTRUM_MAX_DB - AnalysisSettings.SPECTRUM_MIN_DB;
                        float yRatio = (db - AnalysisSettings.SPECTRUM_MIN_DB) / dbRange;
                        if (yRatio < 0)
                        {
                            yRatio = 0;
                        }

                        float h = yRatio * graphRect.Height;

                        // Draw the vertical bar with the shared gradient.
                        if (h > 1)
                        {
                            g.FillRectangle(barBrush, graphRect.Left + x, graphRect.Bottom - h, 1, h);
                        }
                    }
                }
            }
            g.Clip = prev;
            prev.Dispose();
        }

        #endregion
        #region Spectrogram Visualizer
        /// <summary>
        /// Draws the real-time spectrogram.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the spectrogram will be drawn.</param>
        /// <param name="nyquist">The Nyquist frequency of the audio.</param>
        private void DrawSpectrogram(Graphics g, Rectangle bounds, float nyquist)
        {
            Region prev = g.Clip;
            g.SetClip(bounds);

            // Define graph dimensions.
            int yAxisWidth = 35;
            int topPadding = 10;
            int hPadding = 5;
            Rectangle graphRect = new Rectangle(bounds.X + yAxisWidth, bounds.Y + topPadding, bounds.Width - yAxisWidth - hPadding, bounds.Height - topPadding * 2);

            if (graphRect.Width <= 0 || graphRect.Height <= 0)
            {
                g.Clip = prev;
                prev.Dispose();
                return;
            }

            // Draw the graph background.
            using (Brush bgBrush = new SolidBrush(AppTheme.GRAPH_BG))
            {
                g.FillRectangle(bgBrush, graphRect);
            }

            // Recreate the bitmap if the size has changed.
            if (_spectrogramBitmap == null || _spectrogramBitmap.Width != graphRect.Width || _spectrogramBitmap.Height != graphRect.Height)
            {
                _spectrogramBitmap?.Dispose();
                _spectrogramBitmap = new Bitmap(graphRect.Width, graphRect.Height);
            }

            // Shift the existing spectrogram image one pixel to the left and draw the newest column. Both operations
            // run on the raw pixel buffer: Bitmap.SetPixel per sample and a self-DrawImage shift were the two slowest
            // GDI+ paths available. This method still advances the image exactly one column per call, so the time axis
            // follows how often it runs rather than elapsed time.
            BitmapData bitmapData = _spectrogramBitmap.LockBits(
                new Rectangle(0, 0, _spectrogramBitmap.Width, _spectrogramBitmap.Height),
                ImageLockMode.ReadWrite,
                PixelFormat.Format32bppArgb);

            try
            {
                int stride = bitmapData.Stride;
                int width = _spectrogramBitmap.Width;
                int height = _spectrogramBitmap.Height;
                int rowBytes = width * 4;

                if (_spectrogramPixels == null || _spectrogramPixels.Length != stride * height)
                {
                    _spectrogramPixels = new byte[stride * height];
                    // A fresh 32bpp bitmap is transparent black, which would render as a clear strip against the
                    // dark graph background; fill the scratch buffer with opaque black once.
                    for (int i = 3; i < _spectrogramPixels.Length; i += 4)
                    {
                        _spectrogramPixels[i] = 0xFF;
                    }
                    Marshal.Copy(_spectrogramPixels, 0, bitmapData.Scan0, _spectrogramPixels.Length);
                }

                Marshal.Copy(bitmapData.Scan0, _spectrogramPixels, 0, _spectrogramPixels.Length);

                // Scroll left by one pixel: each row moves its own bytes, and the last column is overwritten below.
                for (int y = 0; y < height; y++)
                {
                    int rowStart = y * stride;
                    Buffer.BlockCopy(_spectrogramPixels, rowStart + 4, _spectrogramPixels, rowStart, rowBytes - 4);
                }

                // Draw the newest spectrum data on the far right column.
                if (_spectrumHistory.Count > 0)
                {
                    float[] latestSpectrum = _spectrumHistory[_spectrumHistory.Count - 1];
                    int numBins = latestSpectrum.Length / 2;
                    int columnOffset = width - 1;

                    // Iterate through each vertical pixel of the new column.
                    for (int y = 0; y < height; y++)
                    {
                        // Map the y-coordinate to a logarithmic frequency.
                        double logY = 1.0 - (double)y / height;
                        double freq = 20 * Math.Pow(nyquist / 20, logY);
                        int binIndex = (int)(freq * _fftData.length / _currentSampleRate);

                        // Set the pixel color based on the magnitude at that frequency.
                        if (binIndex >= 0 && binIndex < numBins)
                        {
                            Color color = GetColorForMagnitude(latestSpectrum[binIndex]);
                            int pixel = y * stride + columnOffset * 4;

                            // 32bppArgb is stored as B, G, R, A.
                            _spectrogramPixels[pixel] = color.B;
                            _spectrogramPixels[pixel + 1] = color.G;
                            _spectrogramPixels[pixel + 2] = color.R;
                            _spectrogramPixels[pixel + 3] = 0xFF;
                        }
                    }
                }

                Marshal.Copy(_spectrogramPixels, 0, bitmapData.Scan0, _spectrogramPixels.Length);
            }
            finally
            {
                _spectrogramBitmap.UnlockBits(bitmapData);
            }

            g.DrawImage(_spectrogramBitmap, graphRect);

            // Draw the Y-Axis (Frequency) grid and labels. The pen, brush and label format are reused across frames:
            // allocating them on every render tick was part of what the UI thread paid for each spectrogram frame.
            float[] freqMarkers = { 100, 500, 1000, 5000, 10000, 20000 };
            foreach (float freq in freqMarkers)
            {
                if (freq > nyquist || freq < 20.0f)
                {
                    continue;
                }

                double logRatio = Math.Log(freq / 20.0) / Math.Log(nyquist / 20.0);
                int yPos = graphRect.Top + (int)((1.0 - logRatio) * graphRect.Height);
                g.DrawLine(_spectrogramGridPen, graphRect.Left, yPos, graphRect.Right, yPos);
                string label = (freq >= 1000) ? $"{freq / 1000}kHz" : $"{freq}Hz";
                g.DrawString(label, _fontAxis, _spectrogramAxisBrush, graphRect.Left - 4, yPos, _spectrogramAxisFormat);
            }
            g.Clip = prev;
            prev.Dispose();
        }

        #endregion
        #region Oscilloscope & Vectorscope Visualizers
        /// <summary>
        /// Draws the real-time oscilloscope.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the oscilloscope will be drawn.</param>
        private void DrawRealtimeOscilloscope(Graphics g, Rectangle bounds)
        {
            Region prev = g.Clip;
            g.SetClip(bounds);

            // Define graph dimensions.
            int yAxisWidth = 35;
            int xAxisHeight = 20;
            int topPadding = 10;
            int hPadding = 5;
            Rectangle graphRect = new Rectangle(bounds.X + yAxisWidth, bounds.Y + topPadding, bounds.Width - yAxisWidth - hPadding, bounds.Height - xAxisHeight - topPadding);

            if (graphRect.Width <= 0 || graphRect.Height <= 0)
            {
                g.Clip = prev;
                prev.Dispose();
                return;
            }

            // Draw the graph background.
            using (Brush bgBrush = new SolidBrush(AppTheme.GRAPH_BG))
            {
                g.FillRectangle(bgBrush, graphRect);
            }

            // Draw the axis grid and labels.
            using (Pen gridPen = new Pen(AppTheme.GRID) { DashStyle = DashStyle.Dot })
            using (Brush axisBrush = new SolidBrush(AppTheme.AXIS_TEXT))
            using (StringFormat sfRight = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            using (StringFormat sfCenter = new StringFormat { Alignment = StringAlignment.Center })
            {
                // Draw Y-Axis (Amplitude) from -1.0 to 1.0.
                float[] ampLevels = { 1.0f, 0.5f, 0, -0.5f, -1.0f };
                foreach (float amp in ampLevels)
                {
                    int y = graphRect.Top + (int)((-amp + 1.0f) / 2.0f * graphRect.Height);
                    g.DrawLine(gridPen, graphRect.Left, y, graphRect.Right, y);
                    g.DrawString(amp.ToString("F1"), _fontAxis, axisBrush, graphRect.Left - 4, y, sfRight);
                }
                // Draw X-Axis Label.
                g.DrawString("Samples", _fontAxis, axisBrush, graphRect.Left + graphRect.Width / 2, graphRect.Bottom + 2, sfCenter);
            }

            // Draw the waveform from the real PCM window that the dedicated reader publishes. The FFT DSP block
            // holds frequency magnitudes only, so it cannot supply a time-domain trace.
            int samplesPerChannel = 0;
            int sourceChannels = 0;
            float[] sourceSamples = null;
            if (_vectorscopeReaderEnabled)
            {
                // The frame count is read here, but the buffer is overwritten in place by the next publish, so the snapshot can still be torn.
                sourceChannels = _vectorscopeChannels;
                samplesPerChannel = _vectorscopeFrames;
                sourceSamples = _vectorscopePcm;
            }

            if (sourceSamples != null && sourceChannels >= 1 && samplesPerChannel >= 1)
            {
                // Bound the readable frames by the buffer so a torn snapshot can never read out of range.
                samplesPerChannel = Math.Min(samplesPerChannel, sourceSamples.Length / sourceChannels);
            }

            if (samplesPerChannel >= 2)
            {
                int pointsToDraw = Math.Min(graphRect.Width, samplesPerChannel);
                if (pointsToDraw < 2)
                {
                    g.Clip = prev;
                prev.Dispose();
                    return;
                }

                PointF[] points = new PointF[pointsToDraw];
                float yCenter = graphRect.Top + graphRect.Height / 2.0f;
                float yScale = graphRect.Height / 2.0f;

                // Create an array of points to draw the waveform lines.
                for (int i = 0; i < pointsToDraw; i++)
                {
                    // Map the sample index to the horizontal pixel coordinate.
                    float x = graphRect.Left + ((float)i / (pointsToDraw - 1)) * (graphRect.Width - 1);

                    // Read the sample value from the interleaved window (L, R, L, R...).
                    // We only visualize the first channel for simplicity.
                    int sampleIndex = i * sourceChannels;
                    float sampleValue = (sampleIndex < sourceSamples.Length) ? sourceSamples[sampleIndex] : 0.0f;

                    // Invert Y-axis for screen coordinates (0,0 is top-left).
                    float y = yCenter - (sampleValue * yScale);
                    points[i] = new PointF(x, y);
                }

                // Draw the lines connecting the points.
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (Pen wavePen = new Pen(AppTheme.OSCILLOSCOPE, 1.5f))
                {
                    g.DrawLines(wavePen, points);
                }
                g.SmoothingMode = SmoothingMode.Default;
            }
            g.Clip = prev;
            prev.Dispose();
        }

        /// <summary>
        /// Draws the real-time vectorscope (Goniometer) to visualize stereo width and phase correlation.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The Rectangle defining the area where the vectorscope should be rendered.</param>
        private void DrawVectorscope(Graphics g, Rectangle bounds)
        {
            // Draw the panel's main background and border.
            using (Brush panelBrush = new SolidBrush(AppTheme.PANEL_BG))
            using (Pen borderPen = new Pen(AppTheme.GRID))
            {
                g.FillRectangle(panelBrush, bounds);
                g.DrawRectangle(borderPen, bounds);
            }

            Region prev = g.Clip;
            g.SetClip(bounds);

            // Define the inner black rectangle for the graph content.
            Rectangle graphRect = new Rectangle(bounds.X + 1, bounds.Y + 1, bounds.Width - 2, bounds.Height - 2);
            if (graphRect.Width <= 0 || graphRect.Height <= 0)
            {
                g.Clip = prev;
                prev.Dispose();
                return;
            }

            // Fill the graph area with a black background.
            using (Brush bgBrush = new SolidBrush(AppTheme.GRAPH_BG))
            {
                g.FillRectangle(bgBrush, graphRect);
            }

            // Calculate geometry based on the inner graph rectangle.
            PointF center = new PointF(graphRect.X + graphRect.Width / 2.0f, graphRect.Top + graphRect.Height / 2.0f);
            float radius = Math.Min(graphRect.Width, graphRect.Height) / 2.0f;

            // Draw the grid lines (circle and diagonal lines) first for proper layering.
            using (Pen gridPen = new Pen(AppTheme.GRID))
            {
                g.DrawEllipse(gridPen, center.X - radius, center.Y - radius, radius * 2, radius * 2);

                // Vertical (Mid)
                g.DrawLine(gridPen, center.X, graphRect.Top, center.X, graphRect.Bottom);

                // Horizontal (Side)
                g.DrawLine(gridPen, graphRect.Left, center.Y, graphRect.Right, center.Y);

                // Left Channel Diagonal
                g.DrawLine(gridPen, graphRect.Left, graphRect.Top, graphRect.Right, graphRect.Bottom);

                // Right Channel Diagonal
                g.DrawLine(gridPen, graphRect.Left, graphRect.Bottom, graphRect.Right, graphRect.Top);
            }

            // Draw the title string on top of the grid.
            using (Brush titleBrush = new SolidBrush(AppTheme.AXIS_TEXT))
            {
                g.DrawString("VECTORSCOPE", _fontTitle, titleBrush, bounds.X + 5, bounds.Y);
            }

            // Choose the L/R source for the Lissajous figure. Only the dedicated vectorscope reader supplies real
            // time-domain L/R pairs, so the figure stays empty while the reader is disabled (for example on a
            // legacy FSB3/4 container that FMOD cannot open).
            float[] scopeSamples = null;
            int scopeChannels = 0;
            int scopeFrames = 0;

            if (_vectorscopeReaderEnabled)
            {
                // The volatile counts are read here, but the buffer is overwritten in place by the next publish, so the snapshot can still be torn.
                scopeFrames = _vectorscopeFrames;
                scopeChannels = _vectorscopeChannels;
                scopeSamples = _vectorscopePcm;
            }

            if (scopeSamples != null && scopeChannels >= 2 && scopeFrames >= 1)
            {
                // Bound the readable frames by the buffer so a torn snapshot can never read out of range.
                int availableFrames = Math.Min(scopeFrames, scopeSamples.Length / scopeChannels);
                int pointsToDraw = Math.Min(512, availableFrames); // Limit points for performance.

                // Reuse one point buffer so the paint path does not allocate per frame.
                if (_vectorscopePoints == null || _vectorscopePoints.Length != pointsToDraw)
                {
                    _vectorscopePoints = new PointF[pointsToDraw];
                }
                PointF[] points = _vectorscopePoints;

                // Scale the figure to the panel radius so the trace fills the circle.
                // This amplifies the signal to ensure it's visible even at low volumes.
                float scale = radius * 2.0f;

                // Create points for the vectorscope plot.
                for (int i = 0; i < pointsToDraw; i++)
                {
                    // Get left and right samples from the interleaved buffer.
                    int leftIndex = i * scopeChannels;
                    int rightIndex = leftIndex + 1;

                    float l = scopeSamples[leftIndex];
                    float r = scopeSamples[rightIndex];

                    // Standard goniometer calculation to map L/R to X/Y.
                    // Side channel (L-R)
                    float x_raw = (l - r) * 0.7071f;

                    // Mid channel (L+R)
                    float y_raw = (l + r) * 0.7071f;

                    // Apply scale.
                    float x_scaled = x_raw * scale;
                    float y_scaled = y_raw * scale;

                    // Clamp the values to the radius to prevent drawing outside the circle.
                    float magnitude = (float)Math.Sqrt(x_scaled * x_scaled + y_scaled * y_scaled);
                    if (magnitude > radius)
                    {
                        x_scaled = (x_scaled / magnitude) * radius;
                        y_scaled = (y_scaled / magnitude) * radius;
                    }

                    // Y is inverted for screen coordinates.
                    points[i] = new PointF(center.X + x_scaled, center.Y - y_scaled);
                }

                // Draw the resulting shape.
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (Pen scopePen = new Pen(AppTheme.VECTORSCOPE, 1.0f))
                {
                    g.DrawLines(scopePen, points);
                }
                g.SmoothingMode = SmoothingMode.Default;
            }
            else if (_lastChannelCount < 2)
            {
                // Display a message if the audio is not stereo.
                using (StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (Brush infoBrush = new SolidBrush(AppTheme.LABEL))
                {
                    g.DrawString("Stereo Required", _fontAxis, infoBrush, graphRect, sf);
                }
            }
            g.Clip = prev;
            prev.Dispose();
        }

        #endregion
        #endregion

    }
}