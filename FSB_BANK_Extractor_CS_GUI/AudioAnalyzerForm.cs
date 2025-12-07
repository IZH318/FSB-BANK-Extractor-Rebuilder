/**
* @file AudioAnalyzerForm.cs
* @brief Professional Audio Analysis Tool (Bit-Depth Safe & Dynamic Layout).
* @author (Github) IZH318
*
* @details
* Comprehensive audio analyzer with configurable metering settings.
*
* Updates:
*  - Feature: "Sync Main Volume" removed (Always Raw Source Monitoring).
*  - Logic: Enhanced Waveform Generator to strictly handle PCM8, PCM16, PCM24, PCM32, and PCMFLOAT.
*  - UI: Fixed text overlapping, 10px Clip Box, Vertical Meters.
*  - Fix: 32-bit Float handling logic optimized to prevent GC allocation.
*/

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using FMOD; // Core API

namespace FSB_BANK_Extractor_CS_GUI
{
    public partial class AudioAnalyzerForm : Form
    {
        #region 1. Configuration & Constants

        // Analysis Settings.
        private const int FFT_WINDOW_SIZE = 4096;
        private const float SILENCE_THRESHOLD_DB = -90.0f;
        private const float METER_MIN_DB = -60.0f;

        // Visual Layout Constants.
        private const float RATIO_WAVEFORM = 0.20f;
        private const float RATIO_SPECTRUM = 0.35f;
        private const float RATIO_STATS = 0.45f;
        private const int PADDING = 8;

        // Color Palette.
        private readonly Color COLOR_BG = Color.FromArgb(20, 20, 20);
        private readonly Color COLOR_PANEL_BG = Color.FromArgb(32, 32, 35);
        private readonly Color COLOR_GRID = Color.FromArgb(60, 60, 60);

        // Text Colors.
        private readonly Color COLOR_LABEL = Color.Gray;
        private readonly Color COLOR_AXIS_TEXT = Color.FromArgb(180, 180, 180);
        private readonly Color COLOR_VAL_NORMAL = Color.White;
        private readonly Color COLOR_VAL_WARNING = Color.Yellow;
        private readonly Color COLOR_VAL_DANGER = Color.Red;

        // Graph Colors.
        private readonly Color COLOR_WAVEFORM_STATIC = Color.FromArgb(100, 149, 237);
        private readonly Color COLOR_PLAYHEAD = Color.Red;
        private readonly Color COLOR_FFT_TOP = Color.FromArgb(0, 255, 128);
        private readonly Color COLOR_FFT_BOTTOM = Color.FromArgb(0, 100, 200);
        private readonly Color COLOR_SCOPE = Color.Lime;

        // Meter Colors.
        private readonly Color COLOR_METER_BG = Color.FromArgb(10, 10, 10);
        private readonly Color COLOR_METER_LOW = Color.FromArgb(0, 180, 0);
        private readonly Color COLOR_METER_MID = Color.FromArgb(200, 200, 0);
        private readonly Color COLOR_METER_HIGH = Color.Red;

        // Clip Indicator Colors.
        private readonly Color COLOR_CLIP_ON = Color.Red;
        private readonly Color COLOR_CLIP_OFF = Color.FromArgb(60, 0, 0);

        // Fonts.
        private Font _fontLabel;
        private Font _fontValue;
        private Font _fontTitle;
        private Font _fontAxis;

        #endregion

        #region 2. Fields: FMOD & State

        // FMOD System Objects.
        private FMOD.System _coreSystem;
        private FMOD.Channel _activeChannel;
        private FMOD.Sound _activeSound;

        // FMOD DSP Units.
        private FMOD.DSP _fftDsp;
        private FMOD.DSP _meteringDsp; // Custom DSP for RMS/Peak
        private FMOD.DSP _loudnessDsp;

        // Analysis Data Structures (FMOD 2.03.11 optimized).
        private FMOD.DSP_PARAMETER_FFT _fftData;
        private FMOD.DSP_METERING_INFO _meteringOutput;
        private FMOD.DSP_LOUDNESS_METER_INFO_TYPE _loudnessInfo;

        // Visualization State.
        private Bitmap _staticWaveformBitmap;
        private bool _isInitialized = false;
        private uint _totalLengthMs = 0;
        private float _currentSampleRate = 48000;
        private int _lastChannelCount = 0; // Latches the channel count to prevent UI reset on stop.

        // Smoothing & Hold State.
        private float[] _smoothedRMS;
        private float[] _smoothedPeak;
        private long[] _clipResetTime;
        private float _smoothingFactor = 0.5f; // Controlled by slider
        private int _peakHoldTimeMs = 1000;    // Controlled by slider

        // Statistics History (Accumulators).
        private float[] _statMaxPeak;
        private float[] _statMaxRMS;
        private float[] _statMinRMS;
        private int[] _statClipCount;
        private float _statMaxMomentaryLUFS = -100.0f;
        private float _statMaxShortTermLUFS = -100.0f;
        private float _statDcOffset = 0.0f;

        #endregion

        #region 3. Initialization & Cleanup

        /// <summary>
        /// Initializes a new instance of the AudioAnalyzerForm.
        /// </summary>
        public AudioAnalyzerForm()
        {
            InitializeComponent();
            InitializeCustomResources();
            UpdateSettingsLabels();
        }

        /// <summary>
        /// Sets up GDI+ resources and drawing styles.
        /// </summary>
        private void InitializeCustomResources()
        {
            _fontTitle = new Font("Segoe UI", 9f, FontStyle.Bold);
            _fontLabel = new Font("Segoe UI", 8f, FontStyle.Regular);
            _fontValue = new Font("Consolas", 9f, FontStyle.Bold);
            _fontAxis = new Font("Segoe UI", 7f, FontStyle.Regular);

            // Enable double buffering to reduce flicker during high-speed rendering.
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.DoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.UpdateStyles();
        }

        /// <summary>
        /// Attaches the analyzer to the currently playing audio stream.
        /// </summary>
        /// <param name="coreSystem">The FMOD Core system.</param>
        /// <param name="channel">The active playback channel.</param>
        /// <param name="sound">The sound being played.</param>
        public void AttachToAudio(FMOD.System coreSystem, FMOD.Channel channel, FMOD.Sound sound)
        {
            ResetAnalysis();

            _coreSystem = coreSystem;
            _activeChannel = channel;
            _activeSound = sound;

            if (!_activeChannel.hasHandle()) return;

            sound.getDefaults(out _currentSampleRate, out _);

            // 1. Setup Metering DSP (HEAD: Raw Source).
            _coreSystem.createDSPByType(DSP_TYPE.LOUDNESS_METER, out _meteringDsp);
            if (_meteringDsp.hasHandle())
            {
                _activeChannel.addDSP(CHANNELCONTROL_DSP_INDEX.HEAD, _meteringDsp);
                _meteringDsp.setActive(true);
                _meteringDsp.setMeteringEnabled(true, true);
            }

            // 2. Setup FFT DSP (HEAD: Raw Source).
            _coreSystem.createDSPByType(DSP_TYPE.FFT, out _fftDsp);
            if (_fftDsp.hasHandle())
            {
                _fftDsp.setParameterInt((int)DSP_FFT.WINDOWSIZE, FFT_WINDOW_SIZE);
                _activeChannel.addDSP(CHANNELCONTROL_DSP_INDEX.HEAD, _fftDsp);
                _fftDsp.setActive(true);
            }

            // 3. Setup Loudness Meter DSP (HEAD: Raw Source).
            _coreSystem.createDSPByType(DSP_TYPE.LOUDNESS_METER, out _loudnessDsp);
            if (_loudnessDsp.hasHandle())
            {
                _activeChannel.addDSP(CHANNELCONTROL_DSP_INDEX.HEAD, _loudnessDsp);
                _loudnessDsp.setActive(true);
            }

            // 4. Initialize Statistics Arrays.
            _activeSound.getFormat(out _, out _, out int numChannels, out _);
            _lastChannelCount = numChannels;

            int safeChannels = Math.Max(numChannels, 8);
            _statMaxPeak = new float[safeChannels];
            _statMaxRMS = new float[safeChannels];
            _statMinRMS = new float[safeChannels];
            _statClipCount = new int[safeChannels];
            _smoothedRMS = new float[safeChannels];
            _smoothedPeak = new float[safeChannels];
            _clipResetTime = new long[safeChannels];

            for (int i = 0; i < safeChannels; i++) _statMinRMS[i] = 0.0f;
            _statMaxMomentaryLUFS = -100.0f;
            _statMaxShortTermLUFS = -100.0f;

            // 5. Generate Static Waveform and start the render loop.
            GenerateStaticWaveform();

            _activeSound.getLength(out _totalLengthMs, TIMEUNIT.MS);
            _isInitialized = true;
            renderTimer.Start();
        }

        /// <summary>
        /// Resets the analyzer state and releases FMOD DSP resources.
        /// </summary>
        private void ResetAnalysis()
        {
            renderTimer.Stop();
            _isInitialized = false;

            if (_fftDsp.hasHandle())
            {
                if (_activeChannel.hasHandle()) _activeChannel.removeDSP(_fftDsp);
                _fftDsp.release(); _fftDsp.clearHandle();
            }
            if (_meteringDsp.hasHandle())
            {
                if (_activeChannel.hasHandle()) _activeChannel.removeDSP(_meteringDsp);
                _meteringDsp.release(); _meteringDsp.clearHandle();
            }
            if (_loudnessDsp.hasHandle())
            {
                if (_activeChannel.hasHandle()) _activeChannel.removeDSP(_loudnessDsp);
                _loudnessDsp.release(); _loudnessDsp.clearHandle();
            }
            if (_staticWaveformBitmap != null)
            {
                _staticWaveformBitmap.Dispose(); _staticWaveformBitmap = null;
            }
        }

        /// <summary>
        /// Handles the FormClosing event to clean up resources.
        /// </summary>
        private void AudioAnalyzerForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            ResetAnalysis();
            _fontLabel?.Dispose();
            _fontValue?.Dispose();
            _fontTitle?.Dispose();
            _fontAxis?.Dispose();
        }

        /// <summary>
        /// Handles the Resize event to trigger a repaint.
        /// </summary>
        private void AudioAnalyzerForm_Resize(object sender, EventArgs e)
        {
            this.Invalidate();
        }

        #endregion

        #region 4. Settings & Events

        /// <summary>
        /// Handles the Scroll event of the trackSmoothing control.
        /// </summary>
        private void trackSmoothing_Scroll(object sender, EventArgs e)
        {
            float val = trackSmoothing.Value;
            _smoothingFactor = val / 100.0f;
            UpdateSettingsLabels();
        }

        /// <summary>
        /// Handles the Scroll event of the trackPeakHold control.
        /// </summary>
        private void trackPeakHold_Scroll(object sender, EventArgs e)
        {
            _peakHoldTimeMs = trackPeakHold.Value;
            UpdateSettingsLabels();
        }

        /// <summary>
        /// Updates the text labels for the setting sliders.
        /// </summary>
        private void UpdateSettingsLabels()
        {
            lblSmoothing.Text = $"Smoothing: {(int)(_smoothingFactor * 100)}%";
            lblPeakHold.Text = $"Peak Hold: {_peakHoldTimeMs}ms";
        }

        #endregion

        #region 5. Data Processing

        /// <summary>
        /// Periodic timer callback to update data and redraw the UI.
        /// </summary>
        private void renderTimer_Tick(object sender, EventArgs e)
        {
            if (_isInitialized && !this.IsDisposed)
            {
                UpdateAnalysisData();
                this.Invalidate();
            }
        }

        /// <summary>
        /// Fetches the latest metering, FFT, and loudness data from FMOD.
        /// Updates statistics and applies smoothing logic.
        /// </summary>
        private void UpdateAnalysisData()
        {
            if (!_activeChannel.hasHandle()) return;

            // Metering Stats.
            if (_meteringDsp.hasHandle())
            {
                _meteringDsp.getMeteringInfo(IntPtr.Zero, out _meteringOutput);

                if (_meteringOutput.numchannels > 0) _lastChannelCount = _meteringOutput.numchannels;

                int channels = Math.Min(_lastChannelCount, _statMaxPeak.Length);
                for (int i = 0; i < channels; i++)
                {
                    if (i >= _meteringOutput.peaklevel.Length) break;

                    float rawPeak = _meteringOutput.peaklevel[i];
                    float rawRms = _meteringOutput.rmslevel[i];

                    // Apply Smoothing (Decay Only).
                    if (rawPeak >= _smoothedPeak[i])
                        _smoothedPeak[i] = rawPeak;
                    else
                        _smoothedPeak[i] = _smoothedPeak[i] * _smoothingFactor + rawPeak * (1.0f - _smoothingFactor);

                    if (rawRms >= _smoothedRMS[i])
                        _smoothedRMS[i] = rawRms;
                    else
                        _smoothedRMS[i] = _smoothedRMS[i] * _smoothingFactor + rawRms * (1.0f - _smoothingFactor);

                    // Statistics Update (Use Raw values).
                    if (rawPeak > _statMaxPeak[i]) _statMaxPeak[i] = rawPeak;
                    if (rawRms > _statMaxRMS[i]) _statMaxRMS[i] = rawRms;

                    float dbRms = 20.0f * (float)Math.Log10(rawRms + 1e-5);
                    if (dbRms > SILENCE_THRESHOLD_DB)
                    {
                        if (_statMinRMS[i] == 0.0f) _statMinRMS[i] = rawRms;
                        else if (rawRms < _statMinRMS[i]) _statMinRMS[i] = rawRms;
                    }

                    if (rawPeak >= 1.0f)
                    {
                        _statClipCount[i]++;
                        _clipResetTime[i] = DateTime.Now.Ticks + (_peakHoldTimeMs * 10000);
                    }
                }
            }

            // FFT & DC Offset.
            if (_fftDsp.hasHandle())
            {
                IntPtr dataPtr; uint length;
                _fftDsp.getParameterData((int)DSP_FFT.SPECTRUMDATA, out dataPtr, out length);
                if (dataPtr != IntPtr.Zero && length > 0)
                {
                    _fftData = (DSP_PARAMETER_FFT)Marshal.PtrToStructure(dataPtr, typeof(DSP_PARAMETER_FFT));
                    if (_fftData.numchannels > 0)
                    {
                        float[] spectrum = new float[length];
                        _fftData.getSpectrum(0, ref spectrum);
                        _statDcOffset = spectrum[0];
                    }
                }
            }

            // Loudness.
            if (_loudnessDsp.hasHandle())
            {
                IntPtr dataPtr; uint length;
                _loudnessDsp.getParameterData((int)DSP_LOUDNESS_METER.INFO, out dataPtr, out length);
                if (dataPtr != IntPtr.Zero)
                {
                    _loudnessInfo = (DSP_LOUDNESS_METER_INFO_TYPE)Marshal.PtrToStructure(dataPtr, typeof(DSP_LOUDNESS_METER_INFO_TYPE));
                    if (_loudnessInfo.momentaryloudness > _statMaxMomentaryLUFS) _statMaxMomentaryLUFS = _loudnessInfo.momentaryloudness;
                    if (_loudnessInfo.shorttermloudness > _statMaxShortTermLUFS) _statMaxShortTermLUFS = _loudnessInfo.shorttermloudness;
                }
            }
        }

        /// <summary>
        /// Reads the entire audio buffer to generate a static waveform image.
        /// Now strictly handles format types (PCM8, PCM16, PCM24, PCM32, PCMFLOAT).
        /// </summary>
        private void GenerateStaticWaveform()
        {
            if (!_activeSound.hasHandle()) return;
            IntPtr ptr1, ptr2; uint len1, len2;
            _activeSound.getLength(out uint lengthBytes, TIMEUNIT.PCMBYTES);
            _activeSound.getFormat(out _, out SOUND_FORMAT format, out int channels, out int bits);
            RESULT res = _activeSound.@lock(0, lengthBytes, out ptr1, out ptr2, out len1, out len2);
            if (res != RESULT.OK) return;

            int width = 2048; int height = 200;
            Bitmap bmp = new Bitmap(width, height);
            using (Graphics g = Graphics.FromImage(bmp))
            using (Pen pen = new Pen(COLOR_WAVEFORM_STATIC, 1))
            {
                g.Clear(Color.Transparent);
                int bytesPerSample = bits / 8;
                if (bytesPerSample == 0) bytesPerSample = 2; // Default fallback

                long totalSamples = len1 / bytesPerSample / channels;
                int samplesPerPixel = (int)Math.Max(1, totalSamples / width);

                float yCenter = height / 2f;
                float yScale = height / 2f;

                // Reusable buffer for float read (Optimization)
                float[] fBuf = new float[1];

                for (int x = 0; x < width; x++)
                {
                    long offsetBytes = (long)x * samplesPerPixel * bytesPerSample * channels;
                    if (offsetBytes >= len1) break;

                    float sampleVal = 0.0f;

                    try
                    {
                        IntPtr readPtr = new IntPtr(ptr1.ToInt64() + offsetBytes);

                        if (format == SOUND_FORMAT.PCM8 || bits == 8)
                        {
                            byte val = Marshal.ReadByte(readPtr);
                            sampleVal = (val - 128) / 128f;
                        }
                        else if (format == SOUND_FORMAT.PCM16 || bits == 16)
                        {
                            short val = Marshal.ReadInt16(readPtr);
                            sampleVal = val / 32768f;
                        }
                        else if (format == SOUND_FORMAT.PCM24 || bits == 24)
                        {
                            byte b0 = Marshal.ReadByte(readPtr);
                            byte b1 = Marshal.ReadByte(readPtr, 1);
                            byte b2 = Marshal.ReadByte(readPtr, 2);
                            int val = (b0 | (b1 << 8) | (b2 << 16));
                            if ((val & 0x800000) != 0) val |= unchecked((int)0xFF000000);
                            sampleVal = val / 8388608f;
                        }
                        else if (format == SOUND_FORMAT.PCM32 || bits == 32)
                        {
                            // Check if Float or Int
                            if (format == SOUND_FORMAT.PCMFLOAT)
                            {
                                Marshal.Copy(readPtr, fBuf, 0, 1);
                                sampleVal = fBuf[0];
                            }
                            else // PCM32 Int
                            {
                                int val = Marshal.ReadInt32(readPtr);
                                sampleVal = val / 2147483648f;
                            }
                        }
                        else if (format == SOUND_FORMAT.PCMFLOAT)
                        {
                            Marshal.Copy(readPtr, fBuf, 0, 1);
                            sampleVal = fBuf[0];
                        }
                    }
                    catch { break; } // Safety break

                    // Draw
                    float y1 = yCenter;
                    float y2 = yCenter + (sampleVal * yScale);
                    g.DrawLine(pen, x, y1, x, y2);
                }
            }
            _activeSound.unlock(ptr1, ptr2, len1, len2);
            _staticWaveformBitmap = bmp;
        }

        #endregion

        #region 6. Rendering

        /// <summary>
        /// Handles the Paint event to draw all visualization components.
        /// </summary>
        private void AudioAnalyzerForm_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(COLOR_BG);

            // Shift drawing area down to account for Settings Panel.
            int topOffset = panelSettings.Height;
            int w = this.ClientSize.Width;
            int h = this.ClientSize.Height - topOffset;

            if (!_isInitialized)
            {
                DrawCenterText(g, "Audio Data Not Available", topOffset, h);
                return;
            }

            int availH = h - (PADDING * 4);
            int hWave = (int)(availH * RATIO_WAVEFORM);
            int hSpec = (int)(availH * RATIO_SPECTRUM);
            int hStats = availH - hWave - hSpec;

            Rectangle rectWave = new Rectangle(PADDING, topOffset + PADDING, w - (PADDING * 2), hWave);
            Rectangle rectSpec = new Rectangle(PADDING, rectWave.Bottom + PADDING, w - (PADDING * 2), hSpec);
            Rectangle rectStats = new Rectangle(PADDING, rectSpec.Bottom + PADDING, w - (PADDING * 2), hStats);

            DrawStaticWaveform(g, rectWave);
            DrawSpectrumAndScope(g, rectSpec);
            DrawDetailedStats(g, rectStats);
        }

        private void DrawCenterText(Graphics g, string msg, int offset, int height)
        {
            SizeF size = g.MeasureString(msg, _fontLabel);
            g.DrawString(msg, _fontLabel, Brushes.Gray, (this.Width - size.Width) / 2, offset + (height - size.Height) / 2);
        }

        // --- SECTION 1: STATIC WAVEFORM ---
        private void DrawStaticWaveform(Graphics g, Rectangle bounds)
        {
            g.FillRectangle(new SolidBrush(COLOR_PANEL_BG), bounds);
            g.DrawRectangle(Pens.DimGray, bounds);
            Region prev = g.Clip; g.SetClip(bounds);

            Rectangle waveArea = new Rectangle(bounds.X, bounds.Y + 20, bounds.Width, bounds.Height - 20);
            if (_staticWaveformBitmap != null) g.DrawImage(_staticWaveformBitmap, waveArea);

            if (_activeChannel.hasHandle() && _totalLengthMs > 0)
            {
                _activeChannel.getPosition(out uint positionMs, TIMEUNIT.MS);
                float progress = (float)positionMs / _totalLengthMs;
                int xPos = waveArea.X + (int)(waveArea.Width * progress);
                g.DrawLine(new Pen(COLOR_PLAYHEAD, 1), xPos, bounds.Top, xPos, bounds.Bottom);
                g.DrawString($"TIMELINE: {TimeSpan.FromMilliseconds(positionMs):mm\\:ss\\.fff} / {TimeSpan.FromMilliseconds(_totalLengthMs):mm\\:ss\\.fff}",
                    _fontTitle, Brushes.Gray, bounds.X + 5, bounds.Y + 2);
            }
            g.Clip = prev;
        }

        // --- SECTION 2: FFT & OSCILLOSCOPE ---
        private void DrawSpectrumAndScope(Graphics g, Rectangle bounds)
        {
            g.FillRectangle(Brushes.Black, bounds);
            g.DrawRectangle(Pens.DimGray, bounds);
            Region prev = g.Clip; g.SetClip(bounds);

            float nyquist = _currentSampleRate / 2.0f;
            g.DrawString($"FREQUENCY ANALYSIS (0Hz - {nyquist / 1000:F1}kHz)", _fontTitle, Brushes.Gray, bounds.X + 5, bounds.Y + 2);

            Rectangle graphRect = new Rectangle(bounds.X, bounds.Y + 15, bounds.Width, bounds.Height - 30);

            using (Pen gridPen = new Pen(COLOR_GRID) { DashStyle = DashStyle.Dot })
            using (Brush axisBrush = new SolidBrush(COLOR_AXIS_TEXT))
            {
                for (int i = 1; i < 4; i++)
                {
                    int y = graphRect.Top + (graphRect.Height * i / 4);
                    g.DrawLine(gridPen, graphRect.Left, y, graphRect.Right, y);
                }

                float[] freqMarkers = { 100, 1000, 5000, 10000, 20000 };
                StringFormat sfCenter = new StringFormat { Alignment = StringAlignment.Center };

                foreach (float freq in freqMarkers)
                {
                    if (freq > nyquist) continue;
                    float xRatio = freq / nyquist;
                    int xPos = graphRect.Left + (int)(graphRect.Width * xRatio);
                    g.DrawLine(gridPen, xPos, graphRect.Top, xPos, graphRect.Bottom);
                    string label = (freq >= 1000) ? $"{freq / 1000}k" : $"{freq}";
                    g.DrawString(label, _fontAxis, axisBrush, xPos, graphRect.Bottom + 2, sfCenter);
                }
                g.DrawString($"{nyquist / 1000:F1}k", _fontAxis, axisBrush, graphRect.Right - 10, graphRect.Bottom + 2, sfCenter);
            }

            if (_fftData.length > 0)
            {
                int numBins = _fftData.length / 2;
                float[] spectrum = new float[_fftData.length];
                if (_fftData.numchannels > 0) _fftData.getSpectrum(0, ref spectrum);

                float barWidth = (float)graphRect.Width / numBins;
                int step = (barWidth < 1) ? (int)(1 / barWidth) : 1;

                for (int i = 0; i < numBins; i += step)
                {
                    float mag = spectrum[i];
                    float h = (float)Math.Log10(mag * 500 + 1) * graphRect.Height * 0.6f;
                    if (h > 1)
                    {
                        float x = graphRect.Left + (i * barWidth);
                        float y = graphRect.Bottom - h;
                        using (Brush b = new LinearGradientBrush(new PointF(x, graphRect.Bottom), new PointF(x, graphRect.Top), COLOR_FFT_BOTTOM, COLOR_FFT_TOP))
                        {
                            g.FillRectangle(b, x, y, Math.Max(1, barWidth * step), h);
                        }
                    }
                }

                int pts = Math.Min(spectrum.Length / 2, graphRect.Width);
                if (pts > 2)
                {
                    PointF[] points = new PointF[pts];
                    float xStep = (float)graphRect.Width / pts;
                    float midY = graphRect.Top + (graphRect.Height / 4);
                    for (int i = 0; i < pts; i++)
                    {
                        float val = spectrum[i] * 50.0f;
                        if (i % 2 != 0) val = -val;
                        points[i] = new PointF(graphRect.Left + (i * xStep), midY + val);
                    }
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (Pen p = new Pen(COLOR_SCOPE, 1.5f)) g.DrawLines(p, points);
                    g.SmoothingMode = SmoothingMode.None;
                }
            }
            g.Clip = prev;
        }

        // --- SECTION 3: DETAILED STATS (VERTICAL METERS + DYNAMIC TABLE) ---
        private void DrawDetailedStats(Graphics g, Rectangle bounds)
        {
            g.FillRectangle(new SolidBrush(COLOR_PANEL_BG), bounds);
            g.DrawRectangle(Pens.DimGray, bounds);
            Region prev = g.Clip; g.SetClip(bounds);

            // Calculate Split Positions based on Width.
            int splitX1 = bounds.X + (int)(bounds.Width * 0.35f);
            int splitX2 = bounds.X + (int)(bounds.Width * 0.70f);

            Rectangle rMeters = new Rectangle(bounds.X, bounds.Y, splitX1 - bounds.X, bounds.Height);
            Rectangle rStats = new Rectangle(splitX1, bounds.Y, splitX2 - splitX1, bounds.Height);
            Rectangle rRight = new Rectangle(splitX2, bounds.Y, bounds.Right - splitX2, bounds.Height);

            g.DrawLine(Pens.DimGray, splitX1, bounds.Top + 10, splitX1, bounds.Bottom - 10);
            g.DrawLine(Pens.DimGray, splitX2, bounds.Top + 10, splitX2, bounds.Bottom - 10);

            // === LEFT: Vertical Meters ===
            int numChannels = (_lastChannelCount > 0) ? Math.Min(_lastChannelCount, 8) : 2;
            DrawVerticalMeters(g, rMeters, numChannels);

            // === CENTER: Channel Statistics Table ===
            DrawStatsTable(g, rStats);

            // === RIGHT: Loudness ===
            DrawLoudnessPanel(g, rRight);

            g.Clip = prev;
        }

        private void DrawVerticalMeters(Graphics g, Rectangle bounds, int channels)
        {
            g.DrawString("METERS", _fontTitle, Brushes.LightGray, bounds.X + 5, bounds.Y + 5);

            int meterAreaH = bounds.Height - 50;
            int meterAreaY = bounds.Y + 35;
            int meterW = 20;
            int meterSpacing = 15;
            int totalMeterW = (channels * meterW) + ((channels - 1) * meterSpacing);
            int startX = bounds.X + (bounds.Width - totalMeterW) / 2;

            float[] dbTicks = { 0, -6, -12, -24, -36, -48, -60 };
            int rulerX = startX - 25;
            using (Pen gridPen = new Pen(Color.DimGray))
            using (Brush textBrush = new SolidBrush(COLOR_AXIS_TEXT))
            {
                StringFormat sfRight = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
                foreach (float db in dbTicks)
                {
                    float ratio = (db - METER_MIN_DB) / (0 - METER_MIN_DB);
                    ratio = Math.Max(0, Math.Min(1, ratio));
                    int yPos = meterAreaY + meterAreaH - (int)(ratio * meterAreaH);

                    g.DrawString($"{db}", _fontAxis, textBrush, rulerX + 20, yPos, sfRight);
                    g.DrawLine(gridPen, rulerX + 22, yPos, startX + totalMeterW, yPos);
                }
            }

            for (int i = 0; i < channels; i++)
            {
                int xPos = startX + (i * (meterW + meterSpacing));
                Rectangle meterRect = new Rectangle(xPos, meterAreaY, meterW, meterAreaH);
                g.FillRectangle(new SolidBrush(COLOR_METER_BG), meterRect);

                float rms = 0, peak = 0;
                if (i < _meteringOutput.numchannels)
                {
                    rms = _smoothedRMS[i];  // Use Smoothed Value
                    peak = _smoothedPeak[i]; // Use Smoothed Value
                }

                float rmsDb = 20.0f * (float)Math.Log10(rms + 1e-5);
                float peakDb = 20.0f * (float)Math.Log10(peak + 1e-5);

                float rmsRatio = Math.Max(0, Math.Min(1, (rmsDb - METER_MIN_DB) / (0 - METER_MIN_DB)));
                float peakRatio = Math.Max(0, Math.Min(1, (peakDb - METER_MIN_DB) / (0 - METER_MIN_DB)));

                int rmsH = (int)(rmsRatio * meterAreaH);
                int rmsY = meterAreaY + meterAreaH - rmsH;

                Brush barBrush = new SolidBrush(COLOR_METER_LOW);
                if (rmsDb > -6) barBrush = new SolidBrush(COLOR_METER_MID);
                if (rmsDb > 0) barBrush = new SolidBrush(COLOR_METER_HIGH);

                if (rmsH > 0) g.FillRectangle(barBrush, xPos, rmsY, meterW, rmsH);

                int peakY = meterAreaY + meterAreaH - (int)(peakRatio * meterAreaH);
                g.DrawLine(Pens.White, xPos, peakY, xPos + meterW, peakY);

                // *** CLIP INDICATOR BOX (6px -> 10px Updated) ***
                int clipH = 10;
                Rectangle clipBox = new Rectangle(xPos, meterAreaY - clipH - 2, meterW, clipH);

                // Show red if currently clipped or within reset time.
                bool showClip = (DateTime.Now.Ticks < _clipResetTime[i]);

                g.FillRectangle(new SolidBrush(showClip ? COLOR_CLIP_ON : COLOR_CLIP_OFF), clipBox);

                g.DrawString($"Ch{i + 1}", _fontAxis, Brushes.Gray, xPos, meterAreaY + meterAreaH + 2);
            }
        }

        private void DrawStatsTable(Graphics g, Rectangle bounds)
        {
            g.DrawString("CHANNEL STATISTICS", _fontTitle, Brushes.LightGray, bounds.X + 10, bounds.Y + 5);

            int startY = bounds.Y + 45;
            int rowH = 18;
            int startX = bounds.X + 10;
            int totalW = bounds.Width - 20;

            int xMetric = startX;
            int xLeft = startX + (int)(totalW * 0.40f);
            int xRight = startX + (int)(totalW * 0.70f);

            DrawStatRowDynamic(g, y: startY - rowH,
                cols: new[] { xMetric, xLeft, xRight },
                vals: new[] { "METRIC", "LEFT", "RIGHT" },
                isHeader: true);

            DrawStatRowDynamic(g, y: startY + (rowH * 0),
                cols: new[] { xMetric, xLeft, xRight },
                vals: new[] { "True Peak Max", FormatDb(_statMaxPeak[0]), FormatDb(_statMaxPeak[1]) },
                checkPeak: true);

            DrawStatRowDynamic(g, y: startY + (rowH * 1),
                cols: new[] { xMetric, xLeft, xRight },
                vals: new[] { "Max RMS", FormatDb(_statMaxRMS[0]), FormatDb(_statMaxRMS[1]) });

            DrawStatRowDynamic(g, y: startY + (rowH * 2),
                cols: new[] { xMetric, xLeft, xRight },
                vals: new[] { "Min RMS", FormatDb(_statMinRMS[0]), FormatDb(_statMinRMS[1]) });

            DrawStatRowDynamic(g, y: startY + (rowH * 3),
                cols: new[] { xMetric, xLeft, xRight },
                vals: new[] { "Current RMS", FormatDb(_smoothedRMS[0]), FormatDb(_smoothedRMS[1]) });

            DrawStatRowDynamic(g, y: startY + (rowH * 4),
                cols: new[] { xMetric, xLeft, xRight },
                vals: new[] { "Clipped", _statClipCount[0].ToString(), _statClipCount[1].ToString() },
                checkClip: true);

            DrawStatRowDynamic(g, y: startY + (rowH * 5),
                cols: new[] { xMetric, xLeft, xRight },
                vals: new[] { "DC Offset", $"{_statDcOffset * 100:F4}%", "" });
        }

        private void DrawLoudnessPanel(Graphics g, Rectangle bounds)
        {
            g.DrawString("LOUDNESS (EBU R 128)", _fontTitle, Brushes.LightGray, bounds.X + 10, bounds.Y + 5);
            int startY = bounds.Y + 45;
            int rowH = 18;
            int startX = bounds.X + 10;
            int valX = startX + (int)(bounds.Width * 0.6f);

            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 0), "Integrated", $"{_loudnessInfo.integratedloudness:F1} LUFS", COLOR_VAL_NORMAL);
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 1), "Short-Term Max", $"{_statMaxShortTermLUFS:F1} LUFS", COLOR_VAL_NORMAL);
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 2), "Momentary Max", $"{_statMaxMomentaryLUFS:F1} LUFS", COLOR_VAL_NORMAL);
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 3), "True Peak Max", $"{_loudnessInfo.maxtruepeak:F2} dBTP",
                (_loudnessInfo.maxtruepeak > 0) ? COLOR_VAL_DANGER : COLOR_VAL_NORMAL);
        }

        private void DrawStatRowDynamic(Graphics g, int y, int[] cols, string[] vals, bool isHeader = false, bool checkPeak = false, bool checkClip = false)
        {
            Brush bLabel = isHeader ? Brushes.White : new SolidBrush(COLOR_LABEL);
            Brush bVal1 = isHeader ? Brushes.White : new SolidBrush(COLOR_VAL_NORMAL);
            Brush bVal2 = isHeader ? Brushes.White : new SolidBrush(COLOR_VAL_NORMAL);

            if (checkPeak)
            {
                if (ParseDb(vals[1]) >= 0) bVal1 = new SolidBrush(COLOR_VAL_DANGER);
                if (ParseDb(vals[2]) >= 0) bVal2 = new SolidBrush(COLOR_VAL_DANGER);
            }
            if (checkClip)
            {
                if (int.Parse(vals[1]) > 0) bVal1 = new SolidBrush(COLOR_VAL_WARNING);
                if (int.Parse(vals[2]) > 0) bVal2 = new SolidBrush(COLOR_VAL_WARNING);
            }

            g.DrawString(vals[0], isHeader ? _fontTitle : _fontLabel, bLabel, cols[0], y);
            g.DrawString(vals[1], isHeader ? _fontTitle : _fontValue, bVal1, cols[1], y);
            g.DrawString(vals[2], isHeader ? _fontTitle : _fontValue, bVal2, cols[2], y);
        }

        private void DrawLoudnessRowDynamic(Graphics g, int labelX, int valX, int y, string label, string val, Color valColor)
        {
            g.DrawString(label, _fontLabel, new SolidBrush(COLOR_LABEL), labelX, y);
            g.DrawString(val, _fontValue, new SolidBrush(valColor), valX, y);
        }

        private string FormatDb(float lin)
        {
            if (lin <= 0) return "-inf dB";
            float db = 20.0f * (float)Math.Log10(lin);
            return $"{db:F2} dB";
        }

        private float ParseDb(string dbStr)
        {
            if (dbStr.StartsWith("-inf")) return -999;
            string num = dbStr.Replace(" dB", "");
            float.TryParse(num, out float result);
            return result;
        }

        #endregion
    }
}