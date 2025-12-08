/**
 * @file AudioAnalyzerForm.cs
 * @brief Provides a real-time audio visualization and analysis interface using FMOD.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This form renders a static waveform, frequency spectrum, vector scope, and detailed
 * loudness statistics (LUFS, True Peak) for the currently playing audio stream.
 * It strictly follows loudness standards like EBU R 128 and ATSC A/85.
 *
 * Key Features:
 *  - Real-time FFT spectrum analysis and oscilloscope.
 *  - Comprehensive loudness metering (Momentary, Short-Term, Integrated, True Peak).
 *  - Compliance checks against various broadcasting standards.
 *  - Detailed per-channel statistics including RMS, Peak, and Clip detection.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11
 *  - Target Framework: .NET Framework 4.8
 *  - Last Update: 2025-12-08
 */

using System;
using System.Collections.Generic;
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

        // Define analysis settings constants.
        private const int FFT_WINDOW_SIZE = 4096;
        private const float SILENCE_THRESHOLD_DB = -90.0f;
        private const float METER_MIN_DB = -60.0f;

        // Define visual layout constants.
        private const float RATIO_WAVEFORM = 0.20f;
        private const float RATIO_SPECTRUM = 0.35f;
        private const float RATIO_STATS = 0.45f;
        private const int PADDING = 8;
        private const int LOUDNESS_PANEL_WIDTH = 200;

        // Define color palette.
        private readonly Color COLOR_BG = Color.FromArgb(20, 20, 20);
        private readonly Color COLOR_PANEL_BG = Color.FromArgb(32, 32, 35);
        private readonly Color COLOR_GRID = Color.FromArgb(60, 60, 60);

        // Define text colors.
        private readonly Color COLOR_LABEL = Color.Gray;
        private readonly Color COLOR_AXIS_TEXT = Color.FromArgb(180, 180, 180);
        private readonly Color COLOR_VAL_NORMAL = Color.White;
        private readonly Color COLOR_VAL_WARNING = Color.Yellow;
        private readonly Color COLOR_VAL_DANGER = Color.Red;
        private readonly Color COLOR_VAL_OK = Color.FromArgb(0, 200, 0);

        // Define graph colors.
        private readonly Color COLOR_WAVEFORM_STATIC = Color.FromArgb(100, 149, 237);
        private readonly Color COLOR_PLAYHEAD = Color.Red;
        private readonly Color COLOR_FFT_TOP = Color.FromArgb(0, 255, 128);
        private readonly Color COLOR_FFT_BOTTOM = Color.FromArgb(0, 100, 200);
        private readonly Color COLOR_SCOPE = Color.Lime;

        // Define meter colors.
        private readonly Color COLOR_METER_BG = Color.FromArgb(10, 10, 10);
        private readonly Color COLOR_METER_LOW = Color.FromArgb(0, 180, 0);
        private readonly Color COLOR_METER_MID = Color.FromArgb(200, 200, 0);
        private readonly Color COLOR_METER_HIGH = Color.Red;

        // Define clip indicator colors.
        private readonly Color COLOR_CLIP_ON = Color.Red;
        private readonly Color COLOR_CLIP_OFF = Color.FromArgb(60, 0, 0);

        // Define font objects.
        private Font _fontLabel;
        private Font _fontValue;
        private Font _fontTitle;
        private Font _fontAxis;

        #endregion

        #region 2. Fields: FMOD, State & Loudness Standards

        // Declare FMOD system objects.
        private FMOD.System _coreSystem;
        private FMOD.Channel _activeChannel;
        private FMOD.Sound _activeSound;

        // Declare FMOD DSP units.
        private FMOD.DSP _fftDsp;
        private FMOD.DSP _meteringDsp;
        private FMOD.DSP _loudnessDsp;

        // Declare analysis data structures.
        private FMOD.DSP_PARAMETER_FFT _fftData;
        private FMOD.DSP_METERING_INFO _meteringOutput;
        private FMOD.DSP_LOUDNESS_METER_INFO_TYPE _loudnessInfo;

        // Declare visualization state variables.
        private Bitmap _staticWaveformBitmap;
        private bool _isInitialized = false;
        private uint _totalLengthMs = 0;
        private float _currentSampleRate = 48000;
        private int _lastChannelCount = 0;
        private string _audioInfoString = "";

        // Declare smoothing and hold state variables.
        private float[] _smoothedRMS;
        private float[] _smoothedPeak;
        private long[] _clipResetTime;
        private float _smoothingFactor = 0.7f;
        private int _peakHoldTimeMs = 2000;

        // Declare statistics history accumulators.
        private float[] _statMaxPeak;
        private float[] _statMaxRMS;
        private float[] _statMinRMS;
        private int[] _statClipCount;
        private float _statMaxMomentaryLUFS = -100.0f;
        private float _statMaxShortTermLUFS = -100.0f;
        private float _statMaxTruePeak = -100.0f;
        private float _statDcOffset = 0.0f;

        // Define the loudness standard structure.
        private struct LoudnessStandard
        {
            public string Name { get; set; }
            public float? TargetIntegratedLoudness { get; set; }
            public float? MaxTruePeak { get; set; }
            public override string ToString() => Name;
        }
        private List<LoudnessStandard> _loudnessStandards;
        private LoudnessStandard _selectedStandard;

        // Track volume for auto-reset functionality.
        private float _lastKnownVolume = -1.0f;

        #endregion

        #region 3. Initialization & Cleanup

        /// <summary>
        /// Initializes a new instance of the AudioAnalyzerForm class.
        /// </summary>
        public AudioAnalyzerForm()
        {
            InitializeComponent();
            InitializeCustomResources();
            InitializeLoudnessStandardsAndComboBox();
            UpdateSettingsLabels();

            // Perform initial layout update.
            UpdateControlLayout();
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
        /// Initializes the list of loudness standards and configures the ComboBox.
        /// </summary>
        private void InitializeLoudnessStandardsAndComboBox()
        {
            _loudnessStandards = new List<LoudnessStandard>
            {
                new LoudnessStandard { Name = "EBU R 128", TargetIntegratedLoudness = -23.0f, MaxTruePeak = -1.0f },
                new LoudnessStandard { Name = "ATSC A/85", TargetIntegratedLoudness = -24.0f, MaxTruePeak = -2.0f },
                new LoudnessStandard { Name = "ARIB TR-B32", TargetIntegratedLoudness = -24.0f, MaxTruePeak = -1.0f },
                new LoudnessStandard { Name = "OP-59", TargetIntegratedLoudness = -24.0f, MaxTruePeak = -2.0f },
                new LoudnessStandard { Name = "ITU-R BS.1770", TargetIntegratedLoudness = null, MaxTruePeak = null }
            };

            // Configure the data source for the combo box.
            comboBoxStandards.DataSource = _loudnessStandards;
            comboBoxStandards.SelectedIndex = 0;
            _selectedStandard = (LoudnessStandard)comboBoxStandards.SelectedItem;
            comboBoxStandards.SelectedIndexChanged += ComboBoxStandards_SelectedIndexChanged;
        }

        /// <summary>
        /// Handles the SelectedIndexChanged event of the comboBoxStandards control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void ComboBoxStandards_SelectedIndexChanged(object sender, EventArgs e)
        {
            _selectedStandard = (LoudnessStandard)comboBoxStandards.SelectedItem;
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
        /// Resets all loudness-related DSPs and tracked statistics to start a new measurement session.
        /// </summary>
        private void ResetLoudnessAnalysis()
        {
            if (_loudnessDsp.hasHandle())
            {
                // Reset the internal state of the DSP.
                _loudnessDsp.reset();
            }

            // Reset tracked maximum values for a clean session.
            _statMaxMomentaryLUFS = -100.0f;
            _statMaxShortTermLUFS = -100.0f;
            _statMaxTruePeak = -100.0f;

            // Redraw the form to reflect the reset.
            this.Invalidate();
        }

        /// <summary>
        /// Attaches the analyzer to the currently playing audio stream.
        /// </summary>
        /// <param name="coreSystem">The FMOD Core system.</param>
        /// <param name="channel">The active playback channel.</param>
        /// <param name="sound">The sound being played.</param>
        public void AttachToAudio(FMOD.System coreSystem, FMOD.Channel channel, FMOD.Sound sound)
        {
            // Reset existing analysis data.
            ResetAnalysis();

            _coreSystem = coreSystem;
            _activeChannel = channel;
            _activeSound = sound;

            if (!_activeChannel.hasHandle()) return;

            // Capture initial volume to prevent immediate reset loop.
            _activeChannel.getVolume(out _lastKnownVolume);

            sound.getDefaults(out _currentSampleRate, out _);

            // Configure the metering DSP at the head of the channel.
            _coreSystem.createDSPByType(DSP_TYPE.LOUDNESS_METER, out _meteringDsp);
            if (_meteringDsp.hasHandle())
            {
                _activeChannel.addDSP(CHANNELCONTROL_DSP_INDEX.HEAD, _meteringDsp);
                _meteringDsp.setActive(true);
                _meteringDsp.setMeteringEnabled(true, true);
            }

            // Configure the FFT DSP with a specific window size.
            _coreSystem.createDSPByType(DSP_TYPE.FFT, out _fftDsp);
            if (_fftDsp.hasHandle())
            {
                _fftDsp.setParameterInt((int)DSP_FFT.WINDOWSIZE, FFT_WINDOW_SIZE);
                _activeChannel.addDSP(CHANNELCONTROL_DSP_INDEX.HEAD, _fftDsp);
                _fftDsp.setActive(true);
            }

            // Configure the loudness meter DSP.
            _coreSystem.createDSPByType(DSP_TYPE.LOUDNESS_METER, out _loudnessDsp);
            if (_loudnessDsp.hasHandle())
            {
                _activeChannel.addDSP(CHANNELCONTROL_DSP_INDEX.HEAD, _loudnessDsp);
                _loudnessDsp.setActive(true);
            }

            // Retrieve audio format and initialize statistics arrays.
            _activeSound.getFormat(out _, out SOUND_FORMAT format, out int numChannels, out int bits);
            _lastChannelCount = numChannels;

            // Build the audio info string for display.
            string formatType = "";
            if (format == SOUND_FORMAT.PCMFLOAT)
            {
                formatType = " Float";
            }

            // Determine the string representation of the channel count.
            string channelStr = numChannels switch
            {
                1 => "Mono",
                2 => "Stereo",
                4 => "Quad",
                6 => "5.1",
                8 => "7.1",
                _ => $"{numChannels} Ch"
            };
            _audioInfoString = $"{_currentSampleRate / 1000:F1} kHz, {bits}-bit{formatType}, {channelStr}";

            // Initialize statistics arrays based on the channel count.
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
            _statMaxTruePeak = -100.0f;

            // Generate the static waveform and start the render loop.
            GenerateStaticWaveform();

            _activeSound.getLength(out _totalLengthMs, TIMEUNIT.MS);
            _isInitialized = true;

            // Make controls visible and update layout based on new state.
            comboBoxStandards.Visible = true;
            btnResetLoudness.Visible = true;
            UpdateControlLayout();

            renderTimer.Start();
        }

        /// <summary>
        /// Resets the analyzer state and releases FMOD DSP resources.
        /// </summary>
        private void ResetAnalysis()
        {
            // Stop the render timer and reset initialization state.
            renderTimer.Stop();
            _isInitialized = false;
            _audioInfoString = "";

            // Hide controls when not analyzing.
            comboBoxStandards.Visible = false;
            btnResetLoudness.Visible = false;

            // Release the FFT DSP if it exists.
            if (_fftDsp.hasHandle())
            {
                if (_activeChannel.hasHandle()) _activeChannel.removeDSP(_fftDsp);
                _fftDsp.release(); _fftDsp.clearHandle();
            }
            // Release the metering DSP if it exists.
            if (_meteringDsp.hasHandle())
            {
                if (_activeChannel.hasHandle()) _activeChannel.removeDSP(_meteringDsp);
                _meteringDsp.release(); _meteringDsp.clearHandle();
            }
            // Release the loudness DSP if it exists.
            if (_loudnessDsp.hasHandle())
            {
                if (_activeChannel.hasHandle()) _activeChannel.removeDSP(_loudnessDsp);
                _loudnessDsp.release(); _loudnessDsp.clearHandle();
            }
            // Dispose of the static waveform bitmap.
            if (_staticWaveformBitmap != null)
            {
                _staticWaveformBitmap.Dispose(); _staticWaveformBitmap = null;
            }
        }

        /// <summary>
        /// Handles the FormClosing event of the AudioAnalyzerForm control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="FormClosingEventArgs"/> instance containing the event data.</param>
        private void AudioAnalyzerForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            ResetAnalysis();
            _fontLabel?.Dispose();
            _fontValue?.Dispose();
            _fontTitle?.Dispose();
            _fontAxis?.Dispose();
        }

        #endregion

        #region 4. Settings & Layout

        /// <summary>
        /// Handles the Scroll event of the trackSmoothing control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void trackSmoothing_Scroll(object sender, EventArgs e)
        {
            float val = trackSmoothing.Value;
            _smoothingFactor = val / 100.0f;
            UpdateSettingsLabels();
        }

        /// <summary>
        /// Handles the Scroll event of the trackPeakHold control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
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
            lblSmoothing.Text = $"Smoothing: {Math.Round(_smoothingFactor * 100)}%";
            lblPeakHold.Text = $"Peak Hold: {_peakHoldTimeMs}ms";
        }

        /// <summary>
        /// Handles the Resize event of the AudioAnalyzerForm control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void AudioAnalyzerForm_Resize(object sender, EventArgs e)
        {
            UpdateControlLayout();
            this.Invalidate();
        }

        /// <summary>
        /// Recalculates the positions of controls to prevent painting artifacts.
        /// </summary>
        private void UpdateControlLayout()
        {
            int topOffset = panelSettings.Height;
            int w = this.ClientSize.Width;
            int h = this.ClientSize.Height - topOffset;

            // Calculate the available height for drawing.
            int availH = h - (PADDING * 4);
            int hWave = (int)(availH * RATIO_WAVEFORM);
            int hSpec = (int)(availH * RATIO_SPECTRUM);
            int hStats = availH - hWave - hSpec;

            // Calculate panel rectangles to match paint logic.
            Rectangle rectWave = new Rectangle(PADDING, topOffset + PADDING, w - (PADDING * 2), hWave);
            Rectangle rectSpec = new Rectangle(PADDING, rectWave.Bottom + PADDING, w - (PADDING * 2), hSpec);
            Rectangle rectStats = new Rectangle(PADDING, rectSpec.Bottom + PADDING, w - (PADDING * 2), hStats);

            // Calculate the width of the loudness panel.
            int metersPanelWidth = CalculateMetersPanelWidth(_lastChannelCount);
            Rectangle rRight = new Rectangle(rectStats.Right - LOUDNESS_PANEL_WIDTH, rectStats.Y, LOUDNESS_PANEL_WIDTH, rectStats.Height);

            // Position controls safely outside the paint loop.
            if (rRight.Width > 20 && rRight.Height > 60)
            {
                comboBoxStandards.Location = new Point(rRight.X + 10, rRight.Y + 25);
                comboBoxStandards.Width = rRight.Width - 20;

                btnResetLoudness.Location = new Point(rRight.X + 10, rRight.Bottom - 30);
                btnResetLoudness.Width = rRight.Width - 20;
            }
        }

        #endregion

        #region 5. Data Processing

        /// <summary>
        /// Handles the Tick event of the renderTimer control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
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
        /// </summary>
        private void UpdateAnalysisData()
        {
            if (!_activeChannel.hasHandle()) return;

            // Retrieve the current volume level.
            float currentVolume;
            _activeChannel.getVolume(out currentVolume);

            // Reset statistics if the volume has changed significantly.
            if (Math.Abs(currentVolume - _lastKnownVolume) > 0.001f)
            {
                _lastKnownVolume = currentVolume;
                ResetLoudnessAnalysis();
            }

            // Retrieve metering info from the DSP.
            if (_meteringDsp.hasHandle())
            {
                _meteringDsp.getMeteringInfo(IntPtr.Zero, out _meteringOutput);

                if (_meteringOutput.numchannels > 0) _lastChannelCount = _meteringOutput.numchannels;

                // Process metering data for each channel.
                int channels = Math.Min(_lastChannelCount, _statMaxPeak.Length);
                for (int i = 0; i < channels; i++)
                {
                    if (i >= _meteringOutput.peaklevel.Length) break;

                    float rawPeak = _meteringOutput.peaklevel[i];
                    float rawRms = _meteringOutput.rmslevel[i];

                    // Apply smoothing to the peak and RMS values.
                    if (rawPeak >= _smoothedPeak[i])
                        _smoothedPeak[i] = rawPeak;
                    else
                        _smoothedPeak[i] = _smoothedPeak[i] * _smoothingFactor + rawPeak * (1.0f - _smoothingFactor);

                    if (rawRms >= _smoothedRMS[i])
                        _smoothedRMS[i] = rawRms;
                    else
                        _smoothedRMS[i] = _smoothedRMS[i] * _smoothingFactor + rawRms * (1.0f - _smoothingFactor);

                    // Update maximum peak and RMS statistics.
                    if (rawPeak > _statMaxPeak[i]) _statMaxPeak[i] = rawPeak;
                    if (rawRms > _statMaxRMS[i]) _statMaxRMS[i] = rawRms;

                    // Calculate decibel values for RMS.
                    float dbRms = 20.0f * (float)Math.Log10(rawRms + 1e-5);

                    // Track the minimum RMS value above the silence threshold.
                    if (dbRms > SILENCE_THRESHOLD_DB)
                    {
                        if (_statMinRMS[i] == 0.0f) _statMinRMS[i] = rawRms;
                        else if (rawRms < _statMinRMS[i]) _statMinRMS[i] = rawRms;
                    }

                    // Check for digital clipping based on sample peak.
                    if (rawPeak >= 1.0f)
                    {
                        _statClipCount[i]++;
                        _clipResetTime[i] = DateTime.Now.Ticks + (_peakHoldTimeMs * 10000);
                    }
                }
            }

            // Retrieve spectrum data from the FFT DSP.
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
                        // Extract the DC offset from the first spectrum bin.
                        _statDcOffset = spectrum[0];
                    }
                }
            }

            // Retrieve loudness data from the DSP.
            if (_loudnessDsp.hasHandle())
            {
                IntPtr dataPtr; uint length;
                _loudnessDsp.getParameterData((int)DSP_LOUDNESS_METER.INFO, out dataPtr, out length);
                if (dataPtr != IntPtr.Zero)
                {
                    _loudnessInfo = (DSP_LOUDNESS_METER_INFO_TYPE)Marshal.PtrToStructure(dataPtr, typeof(DSP_LOUDNESS_METER_INFO_TYPE));

                    // Check if the DSP has been reset.
                    if (_loudnessInfo.integratedloudness < -90.0f && _statMaxTruePeak > -90.0f)
                    {
                        _statMaxMomentaryLUFS = _loudnessInfo.momentaryloudness;
                        _statMaxShortTermLUFS = _loudnessInfo.shorttermloudness;
                        _statMaxTruePeak = _loudnessInfo.maxtruepeak;
                    }
                    else
                    {
                        // Update the maximum loudness values.
                        if (_loudnessInfo.momentaryloudness > _statMaxMomentaryLUFS) _statMaxMomentaryLUFS = _loudnessInfo.momentaryloudness;
                        if (_loudnessInfo.shorttermloudness > _statMaxShortTermLUFS) _statMaxShortTermLUFS = _loudnessInfo.shorttermloudness;
                        if (_loudnessInfo.maxtruepeak > _statMaxTruePeak) _statMaxTruePeak = _loudnessInfo.maxtruepeak;
                    }
                }
            }
        }

        /// <summary>
        /// Reads the entire audio buffer to generate a static waveform image.
        /// </summary>
        private void GenerateStaticWaveform()
        {
            if (!_activeSound.hasHandle()) return;
            IntPtr ptr1, ptr2; uint len1, len2;
            _activeSound.getLength(out uint lengthBytes, TIMEUNIT.PCMBYTES);
            _activeSound.getFormat(out _, out SOUND_FORMAT format, out int channels, out int bits);

            // Lock the sound data for reading.
            RESULT res = _activeSound.@lock(0, lengthBytes, out ptr1, out ptr2, out len1, out len2);
            if (res != RESULT.OK) return;

            int width = 2048; int height = 200;
            Bitmap bmp = new Bitmap(width, height);

            // Create a new bitmap for the waveform.
            using (Graphics g = Graphics.FromImage(bmp))
            using (Pen pen = new Pen(COLOR_WAVEFORM_STATIC, 1))
            {
                // Clear the background.
                g.Clear(Color.Transparent);
                int bytesPerSample = bits / 8;
                if (bytesPerSample == 0) bytesPerSample = 2;

                // Calculate samples per pixel for the waveform.
                long totalSamples = len1 / bytesPerSample / channels;
                int samplesPerPixel = (int)Math.Max(1, totalSamples / width);

                float yCenter = height / 2f;
                float yScale = height / 2f;

                float[] fBuf = new float[1];

                for (int x = 0; x < width; x++)
                {
                    long offsetBytes = (long)x * samplesPerPixel * bytesPerSample * channels;
                    if (offsetBytes >= len1) break;

                    float sampleVal = 0.0f;

                    try
                    {
                        // Read sample data based on the audio format.
                        IntPtr readPtr = new IntPtr(ptr1.ToInt64() + offsetBytes);

                        if (format == SOUND_FORMAT.PCM8 || bits == 8)
                        {
                            // Normalize the 8-bit sample value.
                            byte val = Marshal.ReadByte(readPtr);
                            sampleVal = (val - 128) / 128f;
                        }
                        else if (format == SOUND_FORMAT.PCM16 || bits == 16)
                        {
                            // Normalize the 16-bit sample value.
                            short val = Marshal.ReadInt16(readPtr);
                            sampleVal = val / 32768f;
                        }
                        else if (format == SOUND_FORMAT.PCM24 || bits == 24)
                        {
                            // Normalize the 24-bit sample value.
                            byte b0 = Marshal.ReadByte(readPtr);
                            byte b1 = Marshal.ReadByte(readPtr, 1);
                            byte b2 = Marshal.ReadByte(readPtr, 2);
                            int val = (b0 | (b1 << 8) | (b2 << 16));
                            if ((val & 0x800000) != 0) val |= unchecked((int)0xFF000000);
                            sampleVal = val / 8388608f;
                        }
                        else if (format == SOUND_FORMAT.PCM32 || bits == 32)
                        {
                            if (format == SOUND_FORMAT.PCMFLOAT)
                            {
                                Marshal.Copy(readPtr, fBuf, 0, 1);
                                sampleVal = fBuf[0];
                            }
                            else
                            {
                                // Normalize the 32-bit sample value.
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
                    catch { break; }

                    // Draw the waveform line.
                    float y1 = yCenter;
                    float y2 = yCenter + (sampleVal * yScale);
                    g.DrawLine(pen, x, y1, x, y2);
                }
            }
            // Unlock the sound data.
            _activeSound.unlock(ptr1, ptr2, len1, len2);
            _staticWaveformBitmap = bmp;
        }

        #endregion

        #region 6. Rendering

        /// <summary>
        /// Handles the Paint event of the AudioAnalyzerForm control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="PaintEventArgs"/> instance containing the event data.</param>
        private void AudioAnalyzerForm_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            // Configure high-quality text rendering.
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            // Clear the background.
            g.Clear(COLOR_BG);

            // Calculate the drawing area dimensions.
            int topOffset = panelSettings.Height;
            int w = this.ClientSize.Width;
            int h = this.ClientSize.Height - topOffset;

            bool showControls = _isInitialized && !this.IsDisposed;

            // Check if controls should be displayed.
            if (!showControls)
            {
                DrawCenterText(g, "Audio Data Not Available", topOffset, h);
                return;
            }

            int availH = h - (PADDING * 4);
            int hWave = (int)(availH * RATIO_WAVEFORM);
            int hSpec = (int)(availH * RATIO_SPECTRUM);
            int hStats = availH - hWave - hSpec;

            // Calculate layout rectangles.
            Rectangle rectWave = new Rectangle(PADDING, topOffset + PADDING, w - (PADDING * 2), hWave);
            Rectangle rectSpec = new Rectangle(PADDING, rectWave.Bottom + PADDING, w - (PADDING * 2), hSpec);
            Rectangle rectStats = new Rectangle(PADDING, rectSpec.Bottom + PADDING, w - (PADDING * 2), hStats);

            DrawStaticWaveform(g, rectWave);
            DrawSpectrumAndScope(g, rectSpec);
            DrawDetailedStats(g, rectStats);
        }

        /// <summary>
        /// Draws centered text on the canvas when no audio is loaded.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="msg">The message string to display.</param>
        /// <param name="offset">The vertical offset to start drawing from.</param>
        /// <param name="height">The height of the drawing area.</param>
        private void DrawCenterText(Graphics g, string msg, int offset, int height)
        {
            SizeF size = g.MeasureString(msg, _fontLabel);
            g.DrawString(msg, _fontLabel, Brushes.Gray, (this.Width - size.Width) / 2, offset + (height - size.Height) / 2);
        }

        /// <summary>
        /// Draws the pre-generated static waveform and the playback playhead.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the waveform will be drawn.</param>
        private void DrawStaticWaveform(Graphics g, Rectangle bounds)
        {
            // Draw the background and border.
            g.FillRectangle(new SolidBrush(COLOR_PANEL_BG), bounds);
            g.DrawRectangle(Pens.DimGray, bounds);
            Region prev = g.Clip; g.SetClip(bounds);

            // Draw the pre-generated waveform image.
            Rectangle waveArea = new Rectangle(bounds.X, bounds.Y + 20, bounds.Width, bounds.Height - 20);
            if (_staticWaveformBitmap != null) g.DrawImage(_staticWaveformBitmap, waveArea);

            if (_activeChannel.hasHandle() && _totalLengthMs > 0)
            {
                // Calculate the current playback position.
                _activeChannel.getPosition(out uint positionMs, TIMEUNIT.MS);
                float progress = (float)positionMs / _totalLengthMs;
                int xPos = waveArea.X + (int)(waveArea.Width * progress);

                // Draw the playhead line.
                g.DrawLine(new Pen(COLOR_PLAYHEAD, 1), xPos, bounds.Top, xPos, bounds.Bottom);
                // Draw the timeline text.
                g.DrawString($"TIMELINE: {TimeSpan.FromMilliseconds(positionMs):mm\\:ss\\.fff} / {TimeSpan.FromMilliseconds(_totalLengthMs):mm\\:ss\\.fff}",
                    _fontTitle, Brushes.Gray, bounds.X + 5, bounds.Y + 2);

                if (!string.IsNullOrEmpty(_audioInfoString))
                {
                    using (StringFormat sfRight = new StringFormat { Alignment = StringAlignment.Far })
                    {
                        // Draw the audio info string.
                        g.DrawString(_audioInfoString, _fontTitle, Brushes.Gray, bounds.Right - 5, bounds.Y + 2, sfRight);
                    }
                }
            }
            // Restore the previous clipping region.
            g.Clip = prev;
        }

        /// <summary>
        /// Draws the FFT frequency spectrum and the vector scope.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the spectrum will be drawn.</param>
        private void DrawSpectrumAndScope(Graphics g, Rectangle bounds)
        {
            // Draw the background and border.
            g.FillRectangle(Brushes.Black, bounds);
            g.DrawRectangle(Pens.DimGray, bounds);
            Region prev = g.Clip; g.SetClip(bounds);

            // Draw the title text.
            float nyquist = _currentSampleRate / 2.0f;
            g.DrawString($"FREQUENCY ANALYSIS (0Hz - {nyquist / 1000:F1}kHz)", _fontTitle, Brushes.Gray, bounds.X + 5, bounds.Y + 2);

            Rectangle graphRect = new Rectangle(bounds.X, bounds.Y + 15, bounds.Width, bounds.Height - 30);

            using (Pen gridPen = new Pen(COLOR_GRID) { DashStyle = DashStyle.Dot })
            using (Brush axisBrush = new SolidBrush(COLOR_AXIS_TEXT))
            {
                // Draw the frequency grid lines.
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
                    // Draw frequency markers on the x-axis.
                    g.DrawString(label, _fontAxis, axisBrush, xPos, graphRect.Bottom + 2, sfCenter);
                }
                g.DrawString($"{nyquist / 1000:F1}k", _fontAxis, axisBrush, graphRect.Right - 10, graphRect.Bottom + 2, sfCenter);
            }

            if (_fftData.length > 0)
            {
                int numBins = _fftData.length / 2;
                float[] spectrum = new float[_fftData.length];
                if (_fftData.numchannels > 0) _fftData.getSpectrum(0, ref spectrum);

                // Calculate bar width for the spectrum.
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
                        // Draw the spectrum bars using a gradient brush.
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
                    // Draw the oscilloscope lines.
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    using (Pen p = new Pen(COLOR_SCOPE, 1.5f)) g.DrawLines(p, points);
                    g.SmoothingMode = SmoothingMode.None;
                }
            }
            g.Clip = prev;
        }

        /// <summary>
        /// Draws the detailed statistics panel including meters, numeric stats, and loudness info.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the statistics will be drawn.</param>
        private void DrawDetailedStats(Graphics g, Rectangle bounds)
        {
            // Draw the background and border.
            g.FillRectangle(new SolidBrush(COLOR_PANEL_BG), bounds);
            g.DrawRectangle(Pens.DimGray, bounds);
            Region prev = g.Clip; g.SetClip(bounds);

            // Calculate the required width for the meters panel.
            int metersPanelWidth = CalculateMetersPanelWidth(_lastChannelCount);

            // Define rectangles for the sub-panels.
            Rectangle rMeters = new Rectangle(bounds.X, bounds.Y, metersPanelWidth, bounds.Height);
            Rectangle rRight = new Rectangle(bounds.Right - LOUDNESS_PANEL_WIDTH, bounds.Y, LOUDNESS_PANEL_WIDTH, bounds.Height);
            Rectangle rStats = new Rectangle(rMeters.Right, bounds.Y, rRight.Left - rMeters.Right, bounds.Height);

            // Draw separator lines between panels.
            g.DrawLine(Pens.DimGray, rMeters.Right, bounds.Top + 10, rMeters.Right, bounds.Bottom - 10);
            g.DrawLine(Pens.DimGray, rStats.Right, bounds.Top + 10, rStats.Right, bounds.Bottom - 10);

            // Draw the vertical meters.
            DrawVerticalMeters(g, rMeters, _lastChannelCount);

            // Draw the channel statistics table.
            DrawStatsTable(g, rStats);

            // Draw the loudness panel.
            DrawLoudnessPanel(g, rRight);

            g.Clip = prev;
        }

        /// <summary>
        /// Calculates the required width for the Meters panel based on channel count.
        /// </summary>
        /// <param name="channels">The number of audio channels.</param>
        /// <returns>The calculated width in pixels.</returns>
        private int CalculateMetersPanelWidth(int channels)
        {
            // Ensure a minimum width for aesthetic balance.
            int channelsToCalc = Math.Max(2, channels);

            const int RULER_AREA_WIDTH = 35;
            const int METER_WIDTH = 20;
            const int METER_SPACING = 15;
            const int PANEL_HORIZONTAL_PADDING = 25;

            // Calculate the total width based on channel count.
            int totalMetersWidth = (channelsToCalc * METER_WIDTH) + Math.Max(0, channelsToCalc - 1) * METER_SPACING;

            return RULER_AREA_WIDTH + totalMetersWidth + PANEL_HORIZONTAL_PADDING;
        }

        /// <summary>
        /// Draws vertical volume meters for each audio channel.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the meters will be drawn.</param>
        /// <param name="channels">The number of channels to draw.</param>
        private void DrawVerticalMeters(Graphics g, Rectangle bounds, int channels)
        {
            // Draw the panel title.
            g.DrawString("METERS", _fontTitle, Brushes.LightGray, bounds.X + 5, bounds.Y + 5);

            if (channels == 0) return;

            // Calculate dimensions for the meter area.
            int meterAreaH = bounds.Height - 50;
            int meterAreaY = bounds.Y + 35;
            int meterW = 20;
            int meterSpacing = 15;
            int totalMeterW = (channels * meterW) + ((channels - 1) * meterSpacing);

            int startX = bounds.X + (bounds.Width - totalMeterW - 35) / 2 + 25;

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

                    // Draw the dB ruler marks.
                    g.DrawString($"{db}", _fontAxis, textBrush, rulerX + 20, yPos, sfRight);
                    g.DrawLine(gridPen, rulerX + 22, yPos, startX + totalMeterW, yPos);
                }
            }

            // Draw individual meters for each channel.
            for (int i = 0; i < channels; i++)
            {
                int xPos = startX + (i * (meterW + meterSpacing));
                Rectangle meterRect = new Rectangle(xPos, meterAreaY, meterW, meterAreaH);
                g.FillRectangle(new SolidBrush(COLOR_METER_BG), meterRect);

                float rms = 0, peak = 0;
                if (i < _meteringOutput.numchannels)
                {
                    rms = _smoothedRMS[i];
                    peak = _smoothedPeak[i];
                }

                float rmsDb = 20.0f * (float)Math.Log10(rms + 1e-5);
                float peakDb = 20.0f * (float)Math.Log10(peak + 1e-5);

                float rmsRatio = Math.Max(0, Math.Min(1, (rmsDb - METER_MIN_DB) / (0 - METER_MIN_DB)));
                float peakRatio = Math.Max(0, Math.Min(1, (peakDb - METER_MIN_DB) / (0 - METER_MIN_DB)));

                // Calculate the RMS bar height.
                int rmsH = (int)(rmsRatio * meterAreaH);
                int rmsY = meterAreaY + meterAreaH - rmsH;

                // Determine the color based on the RMS level.
                Brush barBrush = new SolidBrush(COLOR_METER_LOW);
                if (rmsDb > -6) barBrush = new SolidBrush(COLOR_METER_MID);
                if (rmsDb > 0) barBrush = new SolidBrush(COLOR_METER_HIGH);

                // Draw the RMS bar.
                if (rmsH > 0) g.FillRectangle(barBrush, xPos, rmsY, meterW, rmsH);

                // Draw the peak line.
                int peakY = meterAreaY + meterAreaH - (int)(peakRatio * meterAreaH);
                g.DrawLine(Pens.White, xPos, peakY, xPos + meterW, peakY);

                // Define the clip indicator box.
                int clipH = 4;
                Rectangle clipBox = new Rectangle(xPos, meterAreaY - clipH - 2, meterW, clipH);

                // Determine if the clip indicator should be active.
                bool showClip = (DateTime.Now.Ticks < _clipResetTime[i]);

                // Draw the clip indicator.
                g.FillRectangle(new SolidBrush(showClip ? COLOR_CLIP_ON : COLOR_CLIP_OFF), clipBox);

                // Draw the channel label.
                g.DrawString($"Ch{i + 1}", _fontAxis, Brushes.Gray, xPos, meterAreaY + meterAreaH + 2);
            }
        }

        /// <summary>
        /// Draws the table of channel statistics (Peak, RMS, etc.).
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the table will be drawn.</param>
        private void DrawStatsTable(Graphics g, Rectangle bounds)
        {
            // Exit if the panel is too compressed.
            if (bounds.Width < 150) return;

            g.DrawString("CHANNEL STATISTICS", _fontTitle, Brushes.LightGray, bounds.X + 10, bounds.Y + 5);

            int startY = bounds.Y + 45;
            int rowH = 18;
            int startX = bounds.X + 10;
            int totalW = bounds.Width - 20;

            int numChannels = _lastChannelCount;
            int channelsToDisplay = Math.Min(numChannels, 8);
            if (channelsToDisplay == 0) return;

            // Draw the table header.
            DrawStatHeader(g, startX, startY - rowH, totalW, channelsToDisplay);

            string[] peakVals = new string[channelsToDisplay];
            string[] maxRmsVals = new string[channelsToDisplay];
            string[] minRmsVals = new string[channelsToDisplay];
            string[] currentRmsVals = new string[channelsToDisplay];
            string[] clipVals = new string[channelsToDisplay];

            // Format statistics values for display.
            for (int i = 0; i < channelsToDisplay; i++)
            {
                peakVals[i] = FormatDb(_statMaxPeak[i]);
                maxRmsVals[i] = FormatDb(_statMaxRMS[i]);
                minRmsVals[i] = FormatDb(_statMinRMS[i]);
                currentRmsVals[i] = FormatDb(_smoothedRMS[i]);
                clipVals[i] = _statClipCount[i].ToString();
            }

            // Draw data rows for each metric.
            DrawStatDataRow(g, startX, startY + (rowH * 0), totalW, "Sample Peak Max", peakVals, checkPeak: true);
            DrawStatDataRow(g, startX, startY + (rowH * 1), totalW, "Max RMS", maxRmsVals);
            DrawStatDataRow(g, startX, startY + (rowH * 2), totalW, "Min RMS", minRmsVals);
            DrawStatDataRow(g, startX, startY + (rowH * 3), totalW, "Current RMS", currentRmsVals);
            DrawStatDataRow(g, startX, startY + (rowH * 4), totalW, "Clipped Samples", clipVals, checkClip: true);

            // Draw the DC offset row.
            DrawStatRowDynamic(g, y: startY + (rowH * 5),
                cols: new[] { startX, startX + (int)(totalW * 0.45f) },
                vals: new[] { "DC Offset", $"{_statDcOffset * 100:F4}%" });
        }

        /// <summary>
        /// Draws the header row for the dynamic statistics table.
        /// </summary>
        private void DrawStatHeader(Graphics g, int x, int y, int width, int numChannels)
        {
            // Adjust metric width for high channel counts.
            int metricWidth = (int)(width * 0.45f);
            if (numChannels > 4) metricWidth = (int)(width * 0.35f);
            int valueWidth = (width - metricWidth) / numChannels;

            // Draw the metric column header.
            g.DrawString("METRIC", _fontTitle, Brushes.White, x, y);

            for (int i = 0; i < numChannels; i++)
            {
                int colX = x + metricWidth + (i * valueWidth);
                string chLabel = GetChannelLabel(i, numChannels);
                // Draw channel headers.
                g.DrawString(chLabel, _fontTitle, Brushes.White, colX, y);
            }
        }

        /// <summary>
        /// Draws a data row for the dynamic statistics table.
        /// </summary>
        private void DrawStatDataRow(Graphics g, int x, int y, int width, string metric, string[] values, bool checkPeak = false, bool checkClip = false)
        {
            int numChannels = values.Length;
            // Adjust metric width for high channel counts.
            int metricWidth = (int)(width * 0.45f);
            if (numChannels > 4) metricWidth = (int)(width * 0.35f);
            int valueWidth = (width - metricWidth) / numChannels;

            // Draw the metric label.
            g.DrawString(metric, _fontLabel, new SolidBrush(COLOR_LABEL), x, y);

            for (int i = 0; i < numChannels; i++)
            {
                Brush bVal = new SolidBrush(COLOR_VAL_NORMAL);
                // Check for peak warning.
                if (checkPeak && ParseDb(values[i]) >= 0)
                {
                    bVal = new SolidBrush(COLOR_VAL_DANGER);
                }
                // Check for clip warning.
                if (checkClip && int.Parse(values[i]) > 0)
                {
                    bVal = new SolidBrush(COLOR_VAL_WARNING);
                }

                int colX = x + metricWidth + (i * valueWidth);
                // Draw the value.
                g.DrawString(values[i], _fontValue, bVal, colX, y);
            }
        }

        /// <summary>
        /// Gets a standard label for a given channel index.
        /// </summary>
        private string GetChannelLabel(int channelIndex, int totalChannels)
        {
            if (totalChannels == 1) return "Mono";
            if (totalChannels == 2) return (channelIndex == 0) ? "L" : "R";
            if (totalChannels == 6)
            {
                // Return labels for 5.1 surround sound.
                string[] labels = { "L", "R", "C", "LFE", "SL", "SR" };
                if (channelIndex < labels.Length) return labels[channelIndex];
            }
            if (totalChannels == 8)
            {
                // Return labels for 7.1 surround sound.
                string[] labels = { "L", "R", "C", "LFE", "BL", "BR", "SL", "SR" };
                if (channelIndex < labels.Length) return labels[channelIndex];
            }
            // Return a generic channel label.
            return $"Ch{channelIndex + 1}";
        }

        /// <summary>
        /// Draws the loudness information panel.
        /// </summary>
        /// <param name="g">The Graphics object used for drawing.</param>
        /// <param name="bounds">The rectangular area where the panel will be drawn.</param>
        private void DrawLoudnessPanel(Graphics g, Rectangle bounds)
        {
            // Draw the panel title.
            g.DrawString("LOUDNESS", _fontTitle, Brushes.LightGray, bounds.X + 10, bounds.Y + 5);

            // Calculate layout coordinates.
            int startY = bounds.Y + 55;
            int rowH = 18;
            int startX = bounds.X + 10;
            int valX = startX + (int)(bounds.Width * 0.5f);

            var colorIntegrated = COLOR_VAL_NORMAL;
            var colorTruePeak = COLOR_VAL_NORMAL;

            string feedbackText = " ";
            Brush feedbackBrush = Brushes.Gray;

            // Check compliance against the selected standard.
            if (_selectedStandard.TargetIntegratedLoudness.HasValue)
            {
                float targetLoudness = _selectedStandard.TargetIntegratedLoudness.Value;
                float measuredLoudness = _loudnessInfo.integratedloudness;
                float diff = measuredLoudness - targetLoudness;
                float tolerance = 0.5f;

                // Determine if the measured loudness is within tolerance.
                if (Math.Abs(diff) <= tolerance)
                {
                    colorIntegrated = COLOR_VAL_OK;
                    feedbackText = "Loudness: OK";
                    feedbackBrush = new SolidBrush(COLOR_VAL_OK);
                }
                else
                {
                    colorIntegrated = COLOR_VAL_WARNING;
                    string sign = diff > 0 ? "+" : "";
                    feedbackText = $"Loudness: {sign}{diff:F1} LU";
                    feedbackBrush = new SolidBrush(COLOR_VAL_WARNING);
                }
            }
            else
            {
                feedbackText = "Absolute Scale";
            }

            if (_selectedStandard.MaxTruePeak.HasValue)
            {
                if (_statMaxTruePeak > _selectedStandard.MaxTruePeak.Value)
                {
                    colorTruePeak = COLOR_VAL_DANGER;
                }
            }

            // Draw loudness data rows.
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 0), "Integrated", $"{_loudnessInfo.integratedloudness:F1} LUFS", colorIntegrated);
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 1), "Short-Term Max", $"{_statMaxShortTermLUFS:F1} LUFS", COLOR_VAL_NORMAL);
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 2), "Momentary Max", $"{_statMaxMomentaryLUFS:F1} LUFS", COLOR_VAL_NORMAL);
            DrawLoudnessRowDynamic(g, startX, valX, startY + (rowH * 3), "True Peak Max", $"{_statMaxTruePeak:F2} dBTP", colorTruePeak);

            // Draw feedback text.
            int feedbackY = bounds.Bottom - 55;
            using (StringFormat sfCenter = new StringFormat { Alignment = StringAlignment.Center })
            {
                g.DrawString(feedbackText, _fontTitle, feedbackBrush, bounds.X + (bounds.Width / 2), feedbackY, sfCenter);
            }
        }

        /// <summary>
        /// Draws a single row of dynamic statistics with label and value columns.
        /// </summary>
        private void DrawStatRowDynamic(Graphics g, int y, int[] cols, string[] vals)
        {
            g.DrawString(vals[0], _fontLabel, new SolidBrush(COLOR_LABEL), cols[0], y);
            if (vals.Length > 1)
            {
                g.DrawString(vals[1], _fontValue, new SolidBrush(COLOR_VAL_NORMAL), cols[1], y);
            }
        }

        /// <summary>
        /// Draws a row of loudness data with specific coloring for the value.
        /// </summary>
        private void DrawLoudnessRowDynamic(Graphics g, int labelX, int valX, int y, string label, string val, Color valColor)
        {
            g.DrawString(label, _fontLabel, new SolidBrush(COLOR_LABEL), labelX, y);
            g.DrawString(val, _fontValue, new SolidBrush(valColor), valX, y);
        }

        /// <summary>
        /// Formats a linear amplitude value to a dB string.
        /// </summary>
        private string FormatDb(float lin)
        {
            // Return negative infinity for zero or negative input.
            if (lin <= 0) return "-inf dB";
            // Convert linear value to decibels.
            float db = 20.0f * (float)Math.Log10(lin);
            return $"{db:F2} dB";
        }

        /// <summary>
        /// Parses a dB string back to a float value.
        /// </summary>
        private float ParseDb(string dbStr)
        {
            // Handle negative infinity string.
            if (dbStr.StartsWith("-inf")) return -999;
            // Remove the unit string and parse the number.
            string num = dbStr.Replace(" dB", "");
            float.TryParse(num, out float result);
            return result;
        }

        #endregion
    }
}