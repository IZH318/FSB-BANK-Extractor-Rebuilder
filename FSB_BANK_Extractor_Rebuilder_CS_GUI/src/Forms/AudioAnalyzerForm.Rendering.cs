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
 *  - Last Update: 2026-12-03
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
        /// The rectangles of the three stacked sections of the drawing surface, in the coordinates of the panel.
        /// </summary>
        private struct PanelLayout
        {
            /// <summary>The timeline and vectorscope section.</summary>
            public Rectangle Waveform;

            /// <summary>The analysis tools section.</summary>
            public Rectangle Analysis;

            /// <summary>The meters, statistics and loudness section.</summary>
            public Rectangle Stats;
        }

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
        /// Converts a logical (96 DPI) pixel distance to device pixels, so the painted geometry and the laid out
        /// controls are derived from the same metrics at every display scale factor.
        /// </summary>
        /// <param name="logicalPixels">The distance in logical pixels.</param>
        /// <returns>The distance in device pixels.</returns>
        private int ScaleMetrics(int logicalPixels)
        {
            return this.LogicalToDeviceUnits(logicalPixels);
        }

        /// <summary>
        /// Calculates the rectangles of the three sections the drawing surface is split into.
        /// </summary>
        /// <param name="width">The width of the drawing surface.</param>
        /// <param name="height">The height of the drawing surface.</param>
        /// <returns>The layout of the three sections, in the coordinates of the drawing surface.</returns>
        private PanelLayout CalculatePanelLayout(int width, int height)
        {
            int padding = ScaleMetrics(LayoutConstants.PADDING);
            int availH = height - (padding * 4);
            int hWave = (int)(availH * LayoutConstants.RATIO_WAVEFORM);
            int hAnalysis = (int)(availH * LayoutConstants.RATIO_ANALYSIS);
            int hStats = availH - hWave - hAnalysis;

            PanelLayout layout;
            layout.Waveform = new Rectangle(padding, padding, width - (padding * 2), hWave);
            layout.Analysis = new Rectangle(padding, layout.Waveform.Bottom + padding, width - (padding * 2), hAnalysis);
            layout.Stats = new Rectangle(padding, layout.Analysis.Bottom + padding, width - (padding * 2), hStats);
            return layout;
        }

        /// <summary>
        /// Calculates the rectangle of the vectorscope panel inside the timeline section.
        /// </summary>
        /// <param name="waveformBounds">The rectangle of the timeline section.</param>
        /// <returns>The rectangle of the vectorscope panel.</returns>
        private Rectangle CalculateVectorscopePanel(Rectangle waveformBounds)
        {
            return new Rectangle(waveformBounds.Right - waveformBounds.Height, waveformBounds.Y, waveformBounds.Height, waveformBounds.Height);
        }

        /// <summary>
        /// Calculates the rectangle the static waveform of the timeline is drawn into.
        /// </summary>
        /// <param name="timelinePanel">The rectangle of the timeline panel.</param>
        /// <returns>The rectangle of the waveform image.</returns>
        private Rectangle CalculateTimelineWaveArea(Rectangle timelinePanel)
        {
            int padding = ScaleMetrics(LayoutConstants.PADDING);
            int titleHeight = ScaleMetrics(20);
            return new Rectangle(
                timelinePanel.X + padding,
                timelinePanel.Y + titleHeight,
                timelinePanel.Width - (padding * 2),
                timelinePanel.Height - titleHeight - padding);
        }

        /// <summary>
        /// Maps a playback position to the x coordinate of the playhead.
        /// </summary>
        /// <param name="waveArea">The rectangle of the waveform image.</param>
        /// <param name="positionMs">The playback position in milliseconds.</param>
        /// <returns>The x coordinate of the playhead.</returns>
        private int CalculatePlayheadX(Rectangle waveArea, uint positionMs)
        {
            if (_totalLengthMs == 0 || waveArea.Width <= 0)
            {
                return waveArea.X;
            }

            float progress = (float)positionMs / _totalLengthMs;
            if (progress < 0.0f)
            {
                progress = 0.0f;
            }
            if (progress > 1.0f)
            {
                progress = 1.0f;
            }
            return waveArea.X + (int)(waveArea.Width * progress);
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
            if (!_isInitialized || this.IsDisposed || this.Disposing)
            {
                DrawCenterText(g, "Audio Data Not Available", 0, h);
                return;
            }

            // Calculate the rectangles for each major UI section.
            PanelLayout layout = CalculatePanelLayout(w, h);

            // The rendering below runs several times a second for as long as the window is open, and an exception
            // escaping a Paint handler reaches the application-wide handler as a modal dialog. Closing that dialog
            // only paints again, so one bad frame would lock the user in a dialog loop. A defective frame must
            // therefore degrade to a message instead of propagating.
            try
            {
                // Call the dedicated rendering methods for each section.
                DrawTimelineAndVectorscope(g, layout.Waveform);
                DrawAnalysisPanel(g, layout.Analysis);
                DrawDetailedStats(g, layout.Stats);
            }
            catch (Exception ex)
            {
                // Trace rather than Debug: a release build defines TRACE, so a persistent paint failure is still
                // recorded there instead of pinning the panel to a generic message with no evidence anywhere.
                System.Diagnostics.Trace.WriteLine($"AudioAnalyzerForm: painting failed: {ex}");

                // The fallback draws on the same Graphics that just threw, so it can fail too. That second failure
                // must not escape either; an empty panel is the worst acceptable outcome.
                try
                {
                    DrawCenterText(g, "Audio Data Not Available", 0, h);
                }
                catch (Exception fallbackEx)
                {
                    System.Diagnostics.Trace.WriteLine($"AudioAnalyzerForm: fallback drawing failed: {fallbackEx}");
                }
            }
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
            Rectangle rectVectorscopePanel = CalculateVectorscopePanel(bounds);
            int vectorscopePanelSize = rectVectorscopePanel.Width;
            Rectangle rectTimelinePanel = new Rectangle(bounds.X, bounds.Y, bounds.Width - vectorscopePanelSize - ScaleMetrics(LayoutConstants.PADDING), bounds.Height);

            // Draw the Timeline Panel.
            using (new ClipScope(g, rectTimelinePanel))
            {
                g.FillRectangle(_palette.PanelBackground, rectTimelinePanel);
                g.DrawRectangle(_palette.Border, rectTimelinePanel);

                // Draw the pre-rendered static waveform. It is resampled one to one so its columns stay sharp.
                Rectangle waveArea = CalculateTimelineWaveArea(rectTimelinePanel);
                if (_staticWaveformBitmap != null)
                {
                    InterpolationMode previousInterpolation = g.InterpolationMode;
                    PixelOffsetMode previousPixelOffset = g.PixelOffsetMode;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(_staticWaveformBitmap, waveArea);
                    g.InterpolationMode = previousInterpolation;
                    g.PixelOffsetMode = previousPixelOffset;
                }

                // The playhead is the only part of the paint path that calls into FMOD, so it is the only part that
                // needs the session check. A session torn down on another thread must not be read here: the
                // position would belong to a released - possibly already recycled - channel.
                if (TryGetPlayheadPosition(out uint positionMs))
                {
                    int xPos = CalculatePlayheadX(waveArea, positionMs);

                    // Draw the vertical red playhead line.
                    g.DrawLine(_palette.Playhead, xPos, rectTimelinePanel.Top, xPos, rectTimelinePanel.Bottom);

                    // Draw time and format information.
                    g.DrawString($"TIMELINE: {TimeSpan.FromMilliseconds(positionMs):mm\\:ss\\.fff} / {TimeSpan.FromMilliseconds(_totalLengthMs):mm\\:ss\\.fff}",
                        _fontTitle, _palette.AxisText, rectTimelinePanel.X + 5, rectTimelinePanel.Y + 2);
                }

                // The item description is plain text: it stays on screen after a detach, when no position is left.
                if (!string.IsNullOrEmpty(_audioInfoString))
                {
                    g.DrawString(_audioInfoString, _fontTitle, _palette.AxisText, rectTimelinePanel.Right - 5, rectTimelinePanel.Y + 2, _palette.Far);
                }
            }

            // Draw the Vectorscope panel.
            DrawVectorscope(g, rectVectorscopePanel);
        }

        /// <summary>
        /// Reads the playback position the playhead is drawn at, or reports that it must not be drawn.
        /// </summary>
        /// <param name="positionMs">Receives the position in milliseconds when the method returns <c>true</c>.</param>
        /// <returns><c>false</c> when there is no live session, no channel, or FMOD refused the query.</returns>
        /// <remarks>
        /// Runs on the UI thread. Every native call is taken under the shared lock together with the liveness check,
        /// so a session torn down on another thread cannot be read here. The paint path stays read-only: it never
        /// clears handles or stops the timer.
        /// </remarks>
        private bool TryGetPlayheadPosition(out uint positionMs)
        {
            positionMs = 0;
            if (_totalLengthMs == 0)
            {
                return false;
            }

            lock (_fmodLock ?? _fmodFallbackLock)
            {
                if (!IsAttachedSessionLive() || !_activeChannel.hasHandle())
                {
                    return false;
                }

                return _activeChannel.getPosition(out positionMs, TIMEUNIT.MS) == RESULT.OK;
            }
        }

        /// <summary>
        /// Draws the middle panel containing dynamic analysis tools.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the panel will be drawn.</param>
        private void DrawAnalysisPanel(Graphics g, Rectangle bounds)
        {
            using (new ClipScope(g, bounds))
            {
                g.FillRectangle(_palette.PanelBackground, bounds);
                g.DrawRectangle(_palette.Border, bounds);

                // Define the area below the control bar for rendering the tools. The bar height is the same
                // scaled metric the controls are positioned with, so the combo boxes stay inside their rectangle.
                int controlBarHeight = ScaleMetrics(30);
                Rectangle rectRender = new Rectangle(bounds.X, bounds.Y + controlBarHeight, bounds.Width, bounds.Height - controlBarHeight);

                g.DrawString("ANALYSIS TOOLS", _fontTitle, _palette.AxisText, bounds.X + 5, bounds.Y + 7);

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
                    g.DrawLine(_palette.Border, splitPoint, rectRender.Top, splitPoint, rectRender.Bottom);
                }
            }
        }

        #endregion
        #region Sample Rate Resolution
        /// <summary>
        /// Returns the rate the channel DSPs process at: the mixer rate, falling back to the sound's own rate.
        /// </summary>
        /// <remarks>
        /// The FFT and loudness DSPs run on the mixer's output rate, not the source sound's rate. Mapping their bins
        /// with <see cref="_currentSampleRate"/> shifted every displayed frequency when a 44.1 kHz sound was played
        /// through a 48 kHz mixer. The analyzer's position code already uses the same mixer rate.
        /// </remarks>
        private float GetAnalysisSampleRate()
        {
            // Resolved once when the sound is attached, not per paint: the query takes the FMOD lock, and the
            // mixer rate never changes while the engine runs.
            return _analysisSampleRate > 0 ? _analysisSampleRate : _currentSampleRate;
        }

        /// <summary>
        /// Reads the mixer output rate once and caches it, returning 0 when it cannot be read.
        /// </summary>
        /// <returns>The mixer rate in hertz, or 0.</returns>
        /// <remarks>
        /// This runs from the attach path only. <see cref="GetMixerSampleRate"/> additionally requires the
        /// vectorscope reader's session to be live, which is not yet true while a sound is being attached, so it
        /// is not used here.
        /// </remarks>
        private float ResolveMixerRate()
        {
            if (_mixerSampleRate > 0)
            {
                return (float)_mixerSampleRate;
            }

            if (!_coreSystem.hasHandle())
            {
                return 0;
            }

            RESULT result;
            int sampleRate;
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                if (!_coreSystem.hasHandle())
                {
                    return 0;
                }

                result = _coreSystem.getSoftwareFormat(out sampleRate, out SPEAKERMODE _, out int _);
            }

            if (result == RESULT.OK && sampleRate > 0)
            {
                _mixerSampleRate = sampleRate;
                return sampleRate;
            }

            return 0;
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
                    DrawSpectrogram(g, bounds, GetAnalysisSampleRate() / 2.0f);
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
            using (new ClipScope(g, bounds))
            {
                g.FillRectangle(_palette.PanelBackground, bounds);
                g.DrawRectangle(_palette.Border, bounds);

                // Calculate the rectangles for the three sub-panels: meters, stats, and loudness. The loudness
                // column uses the same scaled width the controls are laid out with.
                int loudnessPanelWidth = ScaleMetrics(LayoutConstants.LOUDNESS_PANEL_WIDTH);
                int metersPanelWidth = CalculateMetersPanelWidth(_lastChannelCount);
                Rectangle rMeters = new Rectangle(bounds.X, bounds.Y, metersPanelWidth, bounds.Height);
                Rectangle rRight = new Rectangle(bounds.Right - loudnessPanelWidth, bounds.Y, loudnessPanelWidth, bounds.Height);
                Rectangle rStats = new Rectangle(rMeters.Right, bounds.Y, rRight.Left - rMeters.Right, bounds.Height);

                // Draw vertical separators between the sub-panels.
                g.DrawLine(_palette.Border, rMeters.Right, bounds.Top + 10, rMeters.Right, bounds.Bottom - 10);
                g.DrawLine(_palette.Border, rStats.Right, bounds.Top + 10, rStats.Right, bounds.Bottom - 10);

                // Call the dedicated rendering methods for each sub-panel.
                DrawVerticalMeters(g, rMeters, _lastChannelCount);
                DrawStatsTable(g, rStats);
                DrawLoudnessPanel(g, rRight);
            }
        }

        #endregion
        #region Live Region Invalidation
        /// <summary>
        /// Invalidates the sections that change with the audio data of one render tick, so a repaint does not have to
        /// blit the whole surface again. The timeline section is repainted in full even though only its playhead
        /// moves; see the note in the body.
        /// </summary>
        private void InvalidateLiveRegions()
        {
            if (this.IsDisposed || !panelDrawingSurface.IsHandleCreated)
            {
                return;
            }

            PanelLayout layout = CalculatePanelLayout(panelDrawingSurface.ClientSize.Width, panelDrawingSurface.ClientSize.Height);

            // A surface too small for the three sections falls back to the whole client area.
            if (layout.Analysis.Width <= 0 || layout.Analysis.Height <= 0 || layout.Stats.Width <= 0 || layout.Stats.Height <= 0)
            {
                panelDrawingSurface.Invalidate();
                return;
            }

            panelDrawingSurface.Invalidate(layout.Analysis);
            panelDrawingSurface.Invalidate(layout.Stats);

            // The timeline section is repainted in full. The playhead is a single column, but the position is read
            // while the paint runs and playback keeps advancing between the invalidation and the repaint, so a strip
            // computed here covers a column that the paint no longer draws. Every such disagreement left the older
            // column unrepainted over content that still held the line, which showed up as a trail of red lines.
            // Repainting the section removes the dependence on the two positions matching.
            panelDrawingSurface.Invalidate(layout.Waveform);
        }

        /// <summary>
        /// Invalidates the whole timeline section, which is what a newly finished static waveform needs.
        /// </summary>
        private void InvalidateTimeline()
        {
            if (this.IsDisposed || !panelDrawingSurface.IsHandleCreated)
            {
                return;
            }

            PanelLayout layout = CalculatePanelLayout(panelDrawingSurface.ClientSize.Width, panelDrawingSurface.ClientSize.Height);
            if (layout.Waveform.Width <= 0 || layout.Waveform.Height <= 0)
            {
                panelDrawingSurface.Invalidate();
                return;
            }

            panelDrawingSurface.Invalidate(layout.Waveform);
        }

        /// <summary>
        /// Invalidates the vectorscope strip and the analysis tools section, which are the only parts that draw
        /// published PCM frames.
        /// </summary>
        private void InvalidateVectorscopeRegions()
        {
            if (this.IsDisposed || !panelDrawingSurface.IsHandleCreated)
            {
                return;
            }

            PanelLayout layout = CalculatePanelLayout(panelDrawingSurface.ClientSize.Width, panelDrawingSurface.ClientSize.Height);

            // The oscilloscope in either tool panel reads the same published frames, so the analysis section is
            // invalidated with the vectorscope strip. Everything else keeps the pixels it already has.
            if (layout.Analysis.Width > 0 && layout.Analysis.Height > 0)
            {
                panelDrawingSurface.Invalidate(layout.Analysis);
            }

            Rectangle scopeBounds = CalculateVectorscopePanel(layout.Waveform);
            if (scopeBounds.Width > 0 && scopeBounds.Height > 0)
            {
                panelDrawingSurface.Invalidate(scopeBounds);
            }
            else
            {
                panelDrawingSurface.Invalidate(layout.Waveform);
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
            // The logarithmic frequency mapping below divides by the rate the DSP actually ran at. A sound that
            // reported no rate would turn the bin index into NaN, which casts to int.MinValue and indexes outside
            // the spectrum.
            float analysisRate = GetAnalysisSampleRate();
            if (analysisRate <= 0)
            {
                return;
            }

            using (new ClipScope(g, bounds))
            {
                // Define graph dimensions, accounting for axes and padding.
                int yAxisWidth = ScaleMetrics(35);
                int xAxisHeight = ScaleMetrics(20);
                int topPadding = ScaleMetrics(10);
                int hPadding = ScaleMetrics(5);
                Rectangle graphRect = new Rectangle(bounds.X + yAxisWidth, bounds.Y + topPadding, bounds.Width - yAxisWidth - hPadding, bounds.Height - xAxisHeight - topPadding);

                if (graphRect.Width <= 0 || graphRect.Height <= 0)
                {
                    return;
                }

                // Draw the graph background.
                g.FillRectangle(_palette.GraphBackground, graphRect);

                // Draw the axis grid and labels.
                float dbRange = AnalysisSettings.SPECTRUM_MAX_DB - AnalysisSettings.SPECTRUM_MIN_DB;
                float[] dbMarkers = { 0, -6, -12, -24, -36, -48, -60 };
                foreach (float db in dbMarkers)
                {
                    if (db > AnalysisSettings.SPECTRUM_MAX_DB || db < AnalysisSettings.SPECTRUM_MIN_DB)
                    {
                        continue;
                    }

                    int y = graphRect.Top + (int)((AnalysisSettings.SPECTRUM_MAX_DB - db) / dbRange * graphRect.Height);
                    g.DrawLine(_palette.GridDotted, graphRect.Left, y, graphRect.Right, y);
                    g.DrawString($"{db:F0}dB", _fontAxis, _palette.AxisText, graphRect.Left - 4, y, _palette.RightMiddle);
                }

                // Draw X-Axis (Frequency) on a logarithmic scale.
                float nyquist = analysisRate / 2.0f;
                float[] freqMarkers = { 100, 1000, 5000, 10000, 20000 };
                foreach (float freq in freqMarkers)
                {
                    if (freq > nyquist || freq < 20.0f)
                    {
                        continue;
                    }

                    float xRatio = (float)(Math.Log10(freq / 20.0) / Math.Log10(nyquist / 20.0));
                    int xPos = graphRect.Left + (int)(graphRect.Width * xRatio);
                    g.DrawLine(_palette.GridDotted, xPos, graphRect.Top, xPos, graphRect.Bottom);
                    string label = (freq >= 1000) ? $"{freq / 1000}k" : $"{freq}";
                    g.DrawString(label, _fontAxis, _palette.AxisText, xPos, graphRect.Bottom + 2, _palette.Center);
                }

                // Draw the spectrum bars using the newest FFT snapshot.
                float[] spectrum = _spectrumSnapshot;
                int numBins = _spectrumSnapshotLength;
                if (spectrum == null || numBins <= 0 || numBins > spectrum.Length)
                {
                    return;
                }

                // One gradient brush spans the whole graph height and every bar is filled with it; the previous code
                // created a separate LinearGradientBrush per pixel column, which is thousands of native GDI+ objects
                // per second at 60 fps. The gradient is vertical only, so a single brush paints the same result.
                using (Brush barBrush = new LinearGradientBrush(
                    new PointF(graphRect.Left, graphRect.Bottom),
                    new PointF(graphRect.Left, graphRect.Top),
                    AppTheme.FFT_BOTTOM,
                    AppTheme.FFT_TOP))
                {
                    // Iterate through each horizontal pixel of the graph area. Adjacent columns with the same
                    // integer bar height are drawn as one rectangle: a FillRectangle per pixel column was
                    // thousands of native GDI+ calls per second on a maximized window.
                    int runStart = -1;
                    int runHeight = 0;
                    for (int x = 0; x < graphRect.Width; x++)
                    {
                        // Map the pixel's x-coordinate to a logarithmic frequency.
                        float xRatio = (float)x / graphRect.Width;
                        float freq = 20.0f * (float)Math.Pow(nyquist / 20.0, xRatio);
                        int bin = (int)(freq * numBins / analysisRate);

                        int barHeight = 0;
                        if (bin >= 0 && bin < numBins)
                        {
                            // Convert the magnitude from the FFT bin to decibels, compensating the gain the window removed.
                            float magnitude = spectrum[bin] / AnalysisSettings.FFT_WINDOW_COHERENT_GAIN;
                            float db = 20 * (float)Math.Log10(magnitude + 1e-9);
                            float yRatio = (db - AnalysisSettings.SPECTRUM_MIN_DB) / dbRange;
                            if (yRatio < 0)
                            {
                                yRatio = 0;
                            }

                            float h = yRatio * graphRect.Height;
                            if (h > 1)
                            {
                                barHeight = (int)h;
                            }
                        }

                        if (barHeight == runHeight)
                        {
                            if (runStart < 0 && barHeight > 0)
                            {
                                runStart = x;
                            }
                            continue;
                        }

                        if (runStart >= 0 && runHeight > 0)
                        {
                            g.FillRectangle(barBrush, graphRect.Left + runStart, graphRect.Bottom - runHeight,
                                x - runStart, runHeight);
                        }

                        runStart = barHeight > 0 ? x : -1;
                        runHeight = barHeight;
                    }

                    if (runStart >= 0 && runHeight > 0)
                    {
                        g.FillRectangle(barBrush, graphRect.Left + runStart, graphRect.Bottom - runHeight,
                            graphRect.Width - runStart, runHeight);
                    }
                }
            }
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
            // Every row of the spectrogram is a frequency derived from the sample rate; without a valid rate there
            // is no row to draw and the bin index would be undefined.
            if (nyquist <= 0)
            {
                return;
            }

            using (new ClipScope(g, bounds))
            {
                // Define graph dimensions.
                int yAxisWidth = ScaleMetrics(35);
                int topPadding = ScaleMetrics(10);
                int hPadding = ScaleMetrics(5);
                Rectangle graphRect = new Rectangle(bounds.X + yAxisWidth, bounds.Y + topPadding, bounds.Width - yAxisWidth - hPadding, bounds.Height - topPadding * 2);

                if (graphRect.Width <= 0 || graphRect.Height <= 0)
                {
                    return;
                }

                // Draw the graph background.
                g.FillRectangle(_palette.GraphBackground, graphRect);

                // Hand out the bitmap for this rectangle. The reallocation is throttled, so the result still carries the
                // previous size while a resize is in flight; it is drawn scaled below instead of being skipped, which
                // is what keeps the spectrogram live during the throttle window.
                Bitmap spectrogram = EnsureSpectrogramBitmap(graphRect.Width, graphRect.Height);

                // Scroll the existing spectrogram image to the left and draw the newest column. Both operations run
                // on the raw pixel buffer: Bitmap.SetPixel per sample and a self-DrawImage shift were the two slowest
                // GDI+ paths available.
                BitmapData bitmapData = spectrogram.LockBits(
                    new Rectangle(0, 0, spectrogram.Width, spectrogram.Height),
                    ImageLockMode.ReadWrite,
                    PixelFormat.Format32bppArgb);

                try
                {
                    int stride = bitmapData.Stride;
                    int width = spectrogram.Width;
                    int height = spectrogram.Height;
                    int rowBytes = width * 4;

                    // The used span of the buffer, which stays stride * height even when the capacity is larger.
                    int pixelBytes = stride * height;

                    byte[] pixels = EnsureSpectrogramPixelBuffer(pixelBytes);

                    if (!_spectrogramPixelsInitialized)
                    {
                        // A fresh 32bpp bitmap is transparent black, which would render as a clear strip against the
                        // dark graph background. The whole used span is cleared and every alpha byte set once; the
                        // buffer is reused, so its colour bytes still carry the previous geometry or item and a
                        // partial write would leave that content visible.
                        Array.Clear(pixels, 0, pixelBytes);
                        for (int i = 3; i < pixelBytes; i += 4)
                        {
                            pixels[i] = 0xFF;
                        }
                        Marshal.Copy(pixels, 0, bitmapData.Scan0, pixelBytes);
                        _spectrogramPixelsInitialized = true;
                    }

                    // `pixels` is the master copy: the bitmap was last written from it, and a (re)created bitmap
                    // clears it through the initialization block above. Copying the bitmap back into the buffer
                    // every frame was a full-surface memcpy that never changed a byte.

                    // Advance the display by the columns the wall clock produced since the previous snapshot was
                    // consumed, so a resize, a split drag or an uncovered window never scrolls the history and a
                    // dropped frame scrolls several columns instead of losing the time it stood for.
                    int columns = ConsumeSpectrogramColumns(width);

                    if (columns > 0)
                    {
                        // Scroll left: each row moves its own bytes and the newest columns are overwritten below.
                        int shiftBytes = columns * 4;
                        for (int y = 0; y < height; y++)
                        {
                            int rowStart = y * stride;
                            Buffer.BlockCopy(pixels, rowStart + shiftBytes, pixels, rowStart, rowBytes - shiftBytes);
                        }

                        // Every column the display advanced stands for the snapshot that just arrived, so the whole
                        // advanced span is written with it instead of leaving a stale copy beside the newest column.
                        for (int column = width - columns; column < width; column++)
                        {
                            WriteSpectrogramColumn(pixels, stride, columnOffset: column, height: height, nyquist: nyquist);
                        }

                        // Only a frame that changed columns needs the upload; the initialization block above
                        // already pushed the cleared buffer when the bitmap was (re)created.
                        Marshal.Copy(pixels, 0, bitmapData.Scan0, pixelBytes);
                    }
                }
                finally
                {
                    spectrogram.UnlockBits(bitmapData);
                }

                // A bitmap that already has the size of the graph is blitted one to one, so its columns stay sharp; a
                // bitmap that is still waiting for its throttled reallocation is stretched to the rectangle instead.
                InterpolationMode previousInterpolation = g.InterpolationMode;
                PixelOffsetMode previousPixelOffset = g.PixelOffsetMode;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(spectrogram, graphRect);
                g.InterpolationMode = previousInterpolation;
                g.PixelOffsetMode = previousPixelOffset;

                // Draw the Y-Axis (Frequency) grid and labels. The pen, brush and label format are shared by every
                // frame: allocating them on each render tick was part of what the UI thread paid per frame.
                float[] freqMarkers = { 100, 500, 1000, 5000, 10000, 20000 };
                foreach (float freq in freqMarkers)
                {
                    if (freq > nyquist || freq < 20.0f)
                    {
                        continue;
                    }

                    double logRatio = Math.Log(freq / 20.0) / Math.Log(nyquist / 20.0);
                    int yPos = graphRect.Top + (int)((1.0 - logRatio) * graphRect.Height);
                    g.DrawLine(_palette.GridDotted, graphRect.Left, yPos, graphRect.Right, yPos);
                    string label = (freq >= 1000) ? $"{freq / 1000}kHz" : $"{freq}Hz";
                    g.DrawString(label, _fontAxis, _palette.AxisText, graphRect.Left - 4, yPos, _palette.Far);
                }
            }
        }

        #endregion
        #region Spectrogram Bitmap & Pixel Buffer
        /// <summary>
        /// Returns the spectrogram bitmap for a graph rectangle of the given pixel size, reallocating it at most once
        /// per <see cref="SPECTROGRAM_RESIZE_INTERVAL_MS"/>.
        /// </summary>
        /// <param name="width">The width the bitmap has to have, in pixels.</param>
        /// <param name="height">The height the bitmap has to have, in pixels.</param>
        /// <returns>
        /// The bitmap to draw. It has the requested size once the throttle allowed the reallocation, and the previous
        /// size while it did not; the caller stretches it to the rectangle in that case.
        /// </returns>
        /// <remarks>
        /// Runs on the UI thread, inside the paint of the analysis panel. A resize drag changes the graph rectangle on
        /// every paint, and creating a native GDI+ surface for each of those paints is what made the drag stutter, so
        /// the previous bitmap is kept and drawn scaled until the interval has passed. The interval is measured on
        /// <see cref="_spectrogramClock"/>, which is monotonic: a system clock change can neither pin the throttle nor
        /// make it expire early. The pending size is applied by the next paint after the interval, which a running
        /// analysis produces within one render tick (16 ms); until then the scaled bitmap keeps the panel live.
        /// </remarks>
        private Bitmap EnsureSpectrogramBitmap(int width, int height)
        {
            Bitmap current = _spectrogramBitmap;

            // The common case: the bitmap already has the size the rectangle needs, so nothing is allocated.
            if (current != null && current.Width == width && current.Height == height)
            {
                return current;
            }

            // A resize drag produces several paints per interval; only the first one after the interval reallocates.
            long now = _spectrogramClock.Elapsed.Ticks;
            long intervalTicks = SPECTROGRAM_RESIZE_INTERVAL_MS * TimeSpan.TicksPerMillisecond;
            if (current != null && now - _spectrogramBitmapAllocatedTicks < intervalTicks)
            {
                return current;
            }

            // The replacement is created before the previous bitmap is released, so a failed allocation leaves the last
            // frame drawable instead of a disposed bitmap behind. The pixel format is pinned to the one the scroll code
            // locks and writes, which is also the format the default constructor produced.
            Bitmap replacement = new Bitmap(width, height, PixelFormat.Format32bppArgb);

            _spectrogramBitmap = replacement;
            _spectrogramBitmapAllocatedTicks = now;

            // A new surface means the reused scratch buffer describes different pixels, so the next frame has to start
            // from opaque black again before it scrolls or writes anything.
            _spectrogramPixelsInitialized = false;

            current?.Dispose();
            return replacement;
        }

        /// <summary>
        /// Returns the scratch pixel buffer for the spectrogram, reallocating it only when its capacity is too small.
        /// </summary>
        /// <param name="requiredBytes">The span the current bitmap needs, which is stride * height.</param>
        /// <returns>The buffer to use, with a capacity of at least <paramref name="requiredBytes"/>.</returns>
        /// <remarks>
        /// The capacity is rounded up to <see cref="SPECTROGRAM_PIXEL_BUFFER_GRANULARITY"/>, so a resize that needs a
        /// few more bytes than the previous geometry reuses the array instead of allocating a new one per paint. The
        /// used span stays exactly <paramref name="requiredBytes"/>; the unused tail is never copied to the bitmap,
        /// which is what keeps the row arithmetic and the stride invariants of the scroll code intact.
        /// </remarks>
        private byte[] EnsureSpectrogramPixelBuffer(int requiredBytes)
        {
            byte[] buffer = _spectrogramPixels;
            if (buffer != null && buffer.Length >= requiredBytes)
            {
                return buffer;
            }

            int granularity = SPECTROGRAM_PIXEL_BUFFER_GRANULARITY;
            int capacity = ((requiredBytes + granularity - 1) / granularity) * granularity;

            _spectrogramPixels = new byte[capacity];

            // A freshly allocated buffer holds no pixels of the current geometry, so the used span has to be filled
            // with opaque black before it is scrolled or written.
            _spectrogramPixelsInitialized = false;

            return _spectrogramPixels;
        }

        #endregion
        #region Spectrogram Column Scroll & Paint
        /// <summary>
        /// Returns the number of spectrogram columns the wall clock has advanced since the previous snapshot was
        /// consumed, and consumes the current snapshot version.
        /// </summary>
        /// <param name="width">The width of the spectrogram bitmap, which bounds one advance.</param>
        /// <returns>The number of columns to scroll, or zero when no new data arrived or no time has passed.</returns>
        private int ConsumeSpectrogramColumns(int width)
        {
            lock (_spectrogramClockLock)
            {
                // Only a genuinely new snapshot may advance the display.
                int version = _spectrumSnapshotVersion;
                if (version == _spectrogramConsumedVersion)
                {
                    return 0;
                }
                _spectrogramConsumedVersion = version;

                long ticksPerColumn = AnalysisSettings.SPECTRUM_COLUMN_INTERVAL_MS * TimeSpan.TicksPerMillisecond;
                long now = _spectrogramClock.Elapsed.Ticks;
                long elapsedColumns = (now - _spectrogramLastColumnTicks) / ticksPerColumn;
                if (elapsedColumns <= 0)
                {
                    return 0;
                }

                int columns = (int)Math.Min(elapsedColumns, width);

                // After a stall the display jumps by at most one screen and the time base restarts from now instead
                // of scrolling through every column that was missed.
                _spectrogramLastColumnTicks = (elapsedColumns > width)
                    ? now
                    : _spectrogramLastColumnTicks + (elapsedColumns * ticksPerColumn);

                return columns;
            }
        }

        /// <summary>
        /// Writes the newest FFT snapshot into one column of the spectrogram pixel buffer.
        /// </summary>
        /// <param name="pixels">The unlocked scratch buffer of the spectrogram bitmap.</param>
        /// <param name="stride">The stride of the bitmap in bytes.</param>
        /// <param name="columnOffset">The column to write, in pixels.</param>
        /// <param name="height">The height of the bitmap in pixels.</param>
        /// <param name="nyquist">The Nyquist frequency of the audio.</param>
        private void WriteSpectrogramColumn(byte[] pixels, int stride, int columnOffset, int height, float nyquist)
        {
            float[] spectrum = _spectrumSnapshot;
            int numBins = _spectrumSnapshotLength;
            if (spectrum == null || numBins <= 0 || numBins > spectrum.Length)
            {
                return;
            }

            // Iterate through each vertical pixel of the new column.
            for (int y = 0; y < height; y++)
            {
                // Map the y-coordinate to a logarithmic frequency.
                double logY = 1.0 - (double)y / height;
                double freq = 20 * Math.Pow(nyquist / 20, logY);

                // The snapshot carries its own bin count, which bounds the read for this column.
                int binIndex = (int)(freq * numBins / (nyquist * 2.0));
                if (binIndex < 0 || binIndex >= numBins)
                {
                    continue;
                }

                // Set the pixel color based on the magnitude at that frequency.
                Color color = GetColorForMagnitude(spectrum[binIndex] / AnalysisSettings.FFT_WINDOW_COHERENT_GAIN);
                int pixel = y * stride + columnOffset * 4;

                // 32bppArgb is stored as B, G, R, A.
                pixels[pixel] = color.B;
                pixels[pixel + 1] = color.G;
                pixels[pixel + 2] = color.R;
                pixels[pixel + 3] = 0xFF;
            }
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
            using (new ClipScope(g, bounds))
            {
                // Define graph dimensions.
                int yAxisWidth = ScaleMetrics(35);
                int xAxisHeight = ScaleMetrics(20);
                int topPadding = ScaleMetrics(10);
                int hPadding = ScaleMetrics(5);
                Rectangle graphRect = new Rectangle(bounds.X + yAxisWidth, bounds.Y + topPadding, bounds.Width - yAxisWidth - hPadding, bounds.Height - xAxisHeight - topPadding);

                if (graphRect.Width <= 0 || graphRect.Height <= 0)
                {
                    return;
                }

                // Draw the graph background.
                g.FillRectangle(_palette.GraphBackground, graphRect);

                // Draw the axis grid and labels.
                float[] ampLevels = { 1.0f, 0.5f, 0, -0.5f, -1.0f };
                foreach (float amp in ampLevels)
                {
                    int y = graphRect.Top + (int)((-amp + 1.0f) / 2.0f * graphRect.Height);
                    g.DrawLine(_palette.GridDotted, graphRect.Left, y, graphRect.Right, y);
                    g.DrawString(amp.ToString("F1"), _fontAxis, _palette.AxisText, graphRect.Left - 4, y, _palette.RightMiddle);
                }
                // Draw X-Axis Label.
                g.DrawString("Samples", _fontAxis, _palette.AxisText, graphRect.Left + graphRect.Width / 2, graphRect.Bottom + 2, _palette.Center);

                // Draw the waveform from the real PCM window that the dedicated reader publishes. The FFT DSP block
                // holds frequency magnitudes only, so it cannot supply a time-domain trace.
                VectorscopeSnapshot snapshot = AcquireVectorscopeSnapshot();
                try
                {
                    if (snapshot == null || snapshot.Channels < 1 || snapshot.Frames < 2 || snapshot.Pcm == null)
                    {
                        return;
                    }

                    // Bound the readable frames by the buffer, which the snapshot carries with its frame count.
                    float[] samples = snapshot.Pcm;
                    int sourceChannels = snapshot.Channels;
                    int samplesPerChannel = Math.Min(snapshot.Frames, samples.Length / sourceChannels);

                    // One pixel column stands for the whole stride of frames it covers, so the trace represents the
                    // entire window instead of the first few milliseconds of it.
                    int stride = Math.Max(1, samplesPerChannel / graphRect.Width);
                    float yCenter = graphRect.Top + graphRect.Height / 2.0f;
                    float yScale = graphRect.Height / 2.0f;

                    for (int x = 0; x < graphRect.Width; x++)
                    {
                        int startFrame = x * stride;
                        if (startFrame >= samplesPerChannel)
                        {
                            break;
                        }

                        int endFrame = Math.Min(startFrame + stride, samplesPerChannel);

                        // The minimum and maximum of the column are drawn as one vertical line, which keeps a dense
                        // trace visible without stroking a thousand segment polyline per frame.
                        float min = float.MaxValue;
                        float max = float.MinValue;
                        for (int frame = startFrame; frame < endFrame; frame++)
                        {
                            // Read the sample value from the interleaved window (L, R, L, R...).
                            // We only visualize the first channel for simplicity.
                            float sample = samples[frame * sourceChannels];
                            if (sample < min)
                            {
                                min = sample;
                            }
                            if (sample > max)
                            {
                                max = sample;
                            }
                        }

                        if (min > max)
                        {
                            continue;
                        }

                        // Invert Y-axis for screen coordinates (0,0 is top-left).
                        int yTop = (int)(yCenter - (max * yScale));
                        int yBottom = (int)(yCenter - (min * yScale));
                        if (yTop == yBottom)
                        {
                            // A single sample still has to leave one visible pixel.
                            yBottom = yTop + 1;
                        }

                        g.DrawLine(_palette.Oscilloscope, graphRect.Left + x, yTop, graphRect.Left + x, yBottom);
                    }
                }
                finally
                {
                    ReleaseVectorscopeSnapshot();
                }
            }
        }

        /// <summary>
        /// Draws the real-time vectorscope (Goniometer) to visualize stereo width and phase correlation.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The Rectangle defining the area where the vectorscope should be rendered.</param>
        private void DrawVectorscope(Graphics g, Rectangle bounds)
        {
            // Draw the panel's main background and border.
            g.FillRectangle(_palette.PanelBackground, bounds);
            g.DrawRectangle(_palette.Border, bounds);

            using (new ClipScope(g, bounds))
            {
                // Define the inner black rectangle for the graph content.
                Rectangle graphRect = new Rectangle(bounds.X + 1, bounds.Y + 1, bounds.Width - 2, bounds.Height - 2);
                if (graphRect.Width <= 0 || graphRect.Height <= 0)
                {
                    return;
                }

                // Fill the graph area with a black background.
                g.FillRectangle(_palette.GraphBackground, graphRect);

                // Calculate geometry based on the inner graph rectangle.
                PointF center = new PointF(graphRect.X + graphRect.Width / 2.0f, graphRect.Top + graphRect.Height / 2.0f);
                float radius = Math.Min(graphRect.Width, graphRect.Height) / 2.0f;

                // Draw the grid lines (circle and diagonal lines) first for proper layering.
                g.DrawEllipse(_palette.Border, center.X - radius, center.Y - radius, radius * 2, radius * 2);

                // Vertical (Mid)
                g.DrawLine(_palette.Border, center.X, graphRect.Top, center.X, graphRect.Bottom);

                // Horizontal (Side)
                g.DrawLine(_palette.Border, graphRect.Left, center.Y, graphRect.Right, center.Y);

                // Left Channel Diagonal
                g.DrawLine(_palette.Border, graphRect.Left, graphRect.Top, graphRect.Right, graphRect.Bottom);

                // Right Channel Diagonal
                g.DrawLine(_palette.Border, graphRect.Left, graphRect.Bottom, graphRect.Right, graphRect.Top);

                // Draw the title string on top of the grid.
                g.DrawString("VECTORSCOPE", _fontTitle, _palette.AxisText, bounds.X + 5, bounds.Y);

                // Choose the L/R source for the Lissajous figure. Only the dedicated vectorscope reader supplies real
                // time-domain L/R pairs, so the figure stays empty while the reader is disabled (for example on a
                // legacy FSB3/4 container that FMOD cannot open).
                VectorscopeSnapshot snapshot = AcquireVectorscopeSnapshot();
                try
                {
                    if (_lastChannelCount >= 2 && snapshot != null && snapshot.Channels >= 2 && snapshot.Frames >= 2 && snapshot.Pcm != null)
                    {
                        // The snapshot carries its frame count, so the readable frames are bounded without a torn read.
                        float[] scopeSamples = snapshot.Pcm;
                        int scopeChannels = snapshot.Channels;
                        int availableFrames = Math.Min(snapshot.Frames, scopeSamples.Length / scopeChannels);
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
                        g.DrawLines(_palette.Vectorscope, points);
                        g.SmoothingMode = SmoothingMode.Default;
                    }
                    else if (_vectorscopeReaderEnabled && _lastChannelCount >= 2)
                    {
                        // The reader is armed but has published no frames yet (a paused or rewound stream), so the
                        // figure is empty rather than missing: say so instead of drawing nothing at all.
                        g.DrawString("No Signal", _fontAxis, _palette.Label, graphRect, _palette.CenterMiddle);
                    }
                    else if (_lastChannelCount < 2)
                    {
                        // Display a message if the audio is not stereo.
                        g.DrawString("Stereo Required", _fontAxis, _palette.Label, graphRect, _palette.CenterMiddle);
                    }
                }
                finally
                {
                    ReleaseVectorscopeSnapshot();
                }
            }
        }

        #endregion
        #endregion

    }
}
