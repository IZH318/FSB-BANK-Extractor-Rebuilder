/**
 * @file AudioAnalyzerForm.cs
 * @brief Provides a real-time audio visualization and analysis interface using the FMOD audio engine.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This form renders a static waveform, frequency spectrum, spectrogram, vectorscope, and oscilloscope
 * for a playing audio stream in real-time. It also provides detailed loudness statistics (LUFS, True Peak)
 * by leveraging FMOD's Digital Signal Processing (DSP) units for FFT and Loudness Metering. The loudness
 * analysis strictly follows standards like EBU R 128 and ATSC A/85.
 *
 * Key Features:
 *  - Dynamic Analysis Panel: Features a split-view for displaying multiple analysis tools simultaneously.
 *  - Real-time Visualizers: Includes FFT Spectrum, Spectrogram, Oscilloscope, and Vectorscope.
 *  - Comprehensive Loudness Metering: Measures Momentary, Short-Term, and Integrated loudness, along with True Peak levels.
 *  - Configurable Metering Ballistics: Allows user adjustment of RMS smoothing and Peak hold time for tailored visual feedback.
 *  - Measurement Integrity: Automatically resets loudness analysis when the source volume changes to prevent data corruption and ensure accurate readings.
 *  - Compliance Checks: Validates loudness against various broadcasting standards.
 *  - Per-Channel Statistics: Provides detailed stats including RMS, Peak, and Clip detection for each channel.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-13
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Represents the main window for visualizing audio data and analyzing loudness statistics.
    /// </summary>
    public partial class AudioAnalyzerForm : Form
    {
        #region 1. Constants & Configuration

        #region Analysis Settings
        /// <summary>
        /// Contains constants related to audio analysis parameters and visual thresholds.
        /// </summary>
        private static class AnalysisSettings
        {
            /// <summary>
            /// The size of the FFT window used for spectrum analysis.
            /// Higher values provide better frequency resolution but lower time resolution.
            /// The oscilloscope does not read this buffer: it draws published PCM frames instead, of which
            /// <see cref="VECTORSCOPE_WINDOW_FRAMES"/> are published per snapshot.
            /// </summary>
            public const int FFT_WINDOW_SIZE = 4096;

            /// <summary>
            /// The threshold in decibels below which the signal is considered silent.
            /// </summary>
            public const float SILENCE_THRESHOLD_DB = -90.0f;

            /// <summary>
            /// The minimum decibel value displayed on volume meters.
            /// </summary>
            public const float METER_MIN_DB = -60.0f;

            /// <summary>
            /// The number of historical spectrum snapshots to keep for rendering the spectrogram.
            /// </summary>
            public const int SPECTRUM_HISTORY_COUNT = 512;

            /// <summary>
            /// The minimum decibel value for the spectrum analyzer's Y-axis.
            /// </summary>
            public const float SPECTRUM_MIN_DB = -72.0f;

            /// <summary>
            /// The maximum decibel value for the spectrum analyzer's Y-axis.
            /// </summary>
            public const float SPECTRUM_MAX_DB = 6.0f;

            /// <summary>
            /// The number of PCM frames the vectorscope publishes in a single snapshot and draws from the newest
            /// end of the rolling display buffer.
            /// </summary>
            public const int VECTORSCOPE_WINDOW_FRAMES = 4096;

            /// <summary>
            /// The interval in milliseconds between two reads by the vectorscope reader. Every interval the reader
            /// samples the playback position and reads exactly the frames playback advanced in between.
            /// </summary>
            public const int VECTORSCOPE_REFRESH_INTERVAL_MS = 10;

            /// <summary>
            /// The maximum number of frames the reader reads in a single cycle. Playback normally advances far
            /// fewer frames per cycle, so the bound only caps the catch up after the reader fell behind.
            /// </summary>
            public const int VECTORSCOPE_MAX_READ_FRAMES = 2048;

            /// <summary>
            /// The minimum interval in milliseconds between two published snapshots. The reader samples faster, but
            /// the snapshot and the repaint are throttled to this rate so the UI never runs faster than the display.
            /// </summary>
            public const int VECTORSCOPE_PUBLISH_INTERVAL_MS = 16;

            /// <summary>
            /// The length in milliseconds of the rolling display buffer the vectorscope draws from.
            /// </summary>
            public const int VECTORSCOPE_BUFFER_MS = 1000;

            /// <summary>
            /// The maximum number of bytes one native read of the dedicated handle requests. The read fills at most
            /// this many bytes under the reader's own lock, not the shared FMOD lock, so the bound keeps a single
            /// lock hold short and the token is checked between chunks.
            /// </summary>
            public const int VECTORSCOPE_MAX_READ_BYTES = 65536;

            /// <summary>
            /// The distance in milliseconds the reader cursor may fall behind the playback position before the reader
            /// treats the gap as a jump and re-primes with a seek. It only has to exceed normal cycle jitter.
            /// </summary>
            public const int VECTORSCOPE_MAX_SKIP_MS = 250;
        }

        #endregion
        #region Layout & Analyzer Constants
        /// <summary>
        /// Contains constants related to the visual layout of the form.
        /// </summary>
        private static class LayoutConstants
        {
            /// <summary>
            /// The proportional height of the waveform panel.
            /// </summary>
            public const float RATIO_WAVEFORM = 0.20f;

            /// <summary>
            /// The proportional height of the analysis tools panel.
            /// </summary>
            public const float RATIO_ANALYSIS = 0.35f;

            /// <summary>
            /// The proportional height of the statistics panel.
            /// </summary>
            public const float RATIO_STATS = 0.45f;

            /// <summary>
            /// The padding used between UI elements.
            /// </summary>
            public const int PADDING = 8;

            /// <summary>
            /// The fixed width of the loudness information panel.
            /// </summary>
            public const int LOUDNESS_PANEL_WIDTH = 200;
        }

        #endregion
        #region Theme Color Palette
        /// <summary>
        /// Defines the color palette and fonts used throughout the application theme.
        /// </summary>
        private static class AppTheme
        {
            // Panel and background colors.
            public static readonly Color BG = Color.FromArgb(20, 20, 20);
            public static readonly Color PANEL_BG = Color.FromArgb(32, 32, 35);
            public static readonly Color SETTINGS_PANEL_BG = Color.FromArgb(45, 45, 48);
            public static readonly Color GRID = Color.FromArgb(60, 60, 60);
            public static readonly Color GRAPH_BG = Color.Black;

            // Text colors.
            public static readonly Color LABEL = Color.Gray;
            public static readonly Color AXIS_TEXT = Color.FromArgb(180, 180, 180);
            public static readonly Color VAL_NORMAL = Color.White;
            public static readonly Color VAL_WARNING = Color.Yellow;
            public static readonly Color VAL_DANGER = Color.Red;
            public static readonly Color VAL_OK = Color.FromArgb(0, 200, 0);

            // Graph colors.
            public static readonly Color WAVEFORM_STATIC = Color.FromArgb(100, 149, 237);
            public static readonly Color PLAYHEAD = Color.Red;
            public static readonly Color OSCILLOSCOPE = Color.Lime;
            public static readonly Color VECTORSCOPE = Color.FromArgb(0, 255, 128);
            public static readonly Color FFT_TOP = Color.FromArgb(0, 255, 128);
            public static readonly Color FFT_BOTTOM = Color.FromArgb(0, 100, 200);

            // Meter colors.
            public static readonly Color METER_BG = Color.FromArgb(10, 10, 10);
            public static readonly Color METER_LOW = Color.FromArgb(0, 180, 0);
            public static readonly Color METER_MID = Color.FromArgb(200, 200, 0);
            public static readonly Color METER_HIGH = Color.Red;

            // Clip indicator colors.
            public static readonly Color CLIP_ON = Color.Red;
            public static readonly Color CLIP_OFF = Color.FromArgb(60, 0, 0);
        }

        #endregion
        #endregion

        #region 2. Enums & Structs

        #region Analysis Tool & Loudness Standard
        /// <summary>
        /// Defines the available analysis tools for the dynamic view panels.
        /// </summary>
        private enum AnalysisTool { Oscilloscope, Spectrum, Spectrogram }

        /// <summary>
        /// Defines the properties of a broadcasting loudness standard used for compliance checks.
        /// </summary>
        private struct LoudnessStandard
        {
            /// <summary>
            /// Gets or sets the display name of the standard (e.g., "EBU R 128").
            /// </summary>
            public string Name { get; set; }

            /// <summary>
            /// Gets or sets the target integrated loudness in LUFS. A null value indicates no specific target.
            /// </summary>
            public float? TargetIntegratedLoudness { get; set; }

            /// <summary>
            /// Gets or sets the maximum allowable true peak in dBTP. A null value indicates no specific limit.
            /// </summary>
            public float? MaxTruePeak { get; set; }

            /// <summary>
            /// Returns the name of the standard for display purposes.
            /// </summary>
            /// <returns>A string representing the standard's name.</returns>
            public override string ToString() => Name;
        }

        #endregion
        #endregion

        #region 3. Fields & State

        #region Fonts, Render Resources & Panel Selection
        // GDI+ font objects for rendering text.
        private Font _fontLabel;
        private Font _fontValue;
        private Font _fontTitle;
        private Font _fontAxis;

        /// <summary>Grid pen shared by every spectrogram frame; it used to be allocated on each render tick.</summary>
        private readonly Pen _spectrogramGridPen = new Pen(AppTheme.GRID) { DashStyle = DashStyle.Dot };

        /// <summary>Axis text brush shared by every spectrogram frame.</summary>
        private readonly Brush _spectrogramAxisBrush = new SolidBrush(AppTheme.AXIS_TEXT);

        /// <summary>Right-aligned axis label format shared by every spectrogram frame.</summary>
        private readonly StringFormat _spectrogramAxisFormat = new StringFormat
        {
            Alignment = StringAlignment.Far,
            LineAlignment = StringAlignment.Center
        };

        // State variables for the dynamic analysis view.
        private AnalysisTool _panel1Tool = AnalysisTool.Spectrum;
        private AnalysisTool _panel2Tool = AnalysisTool.Spectrogram;

        // Range: 0.0 to 1.0.
        private float _splitRatio = 0.5f;

        #endregion
        #region FMOD Handles & DSP State
        // FMOD system objects.
        private FMOD.System _coreSystem;
        private FMOD.Channel _activeChannel;
        private FMOD.Sound _activeSound;

        // FMOD Digital Signal Processing (DSP) units.
        private FMOD.DSP _fftDsp;
        private FMOD.DSP _meteringDsp;
        private FMOD.DSP _loudnessDsp;

        // Data structures for storing analysis results from DSPs.
        private FMOD.DSP_PARAMETER_FFT _fftData;
        private FMOD.DSP_METERING_INFO _meteringOutput;
        private FMOD.DSP_LOUDNESS_METER_INFO_TYPE _loudnessInfo;

        #endregion
        #region Static Waveform & Spectrogram State
        // State variables for visualization.
        private Bitmap _staticWaveformBitmap;

        /// <summary>
        /// Generation counter of the static waveform. Every attach and every reset takes the next token, so a
        /// bitmap that a superseded generation rendered while it was still running is discarded instead of
        /// overwriting the waveform of the item that is analysed now. The counter is only taken and read on
        /// the UI thread.
        /// </summary>
        private int _staticWaveformGeneration;

        private Bitmap _spectrogramBitmap;

        /// <summary>
        /// Scratch pixel buffer used to scroll and extend the spectrogram without per-pixel GDI+ calls. Allocated once
        /// per bitmap size and reused for every frame.
        /// </summary>
        private byte[] _spectrogramPixels;
        private List<float[]> _spectrumHistory;
        #endregion
        #region Audio Info & Session State
        private bool _isInitialized = false;
        private uint _totalLengthMs = 0;
        private float _currentSampleRate = 48000;
        private int _lastChannelCount = 0;
        private string _audioInfoString = "";

        #endregion
        #region Metering, Peak Hold & Statistics
        // State variables for metering ballistics (smoothing and peak hold).
        private float[] _smoothedRMS;
        private float[] _smoothedPeak;
        private long[] _clipResetTime;
        private float _smoothingFactor = 0.7f;
        private int _peakHoldTimeMs = 2000;

        // Accumulators for tracking session statistics.
        private float[] _statMaxPeak;
        private float[] _statMaxRMS;
        private float[] _statMinRMS;
        private int[] _statClipCount;
        private float _statMaxMomentaryLUFS = -100.0f;
        private float _statMaxShortTermLUFS = -100.0f;
        private float _statMaxTruePeak = -100.0f;
        private float _statDcOffset = 0.0f;

        #endregion
        #region Loudness Standards State
        // Variables for managing loudness standards.
        private List<LoudnessStandard> _loudnessStandards;
        private LoudnessStandard _selectedStandard;

        // Tracks the last known volume to detect changes for auto-resetting loudness analysis.
        private float _lastKnownVolume = -1.0f;

        // State for the dedicated vectorscope reader, which feeds the vectorscope with real L/R PCM frames
        // instead of the frequency-domain FFT block.

        #endregion
        #region Source Identity & FMOD Lock State
        /// <summary>
        /// The source file path of the analysed item. A null value keeps the vectorscope reader disabled.
        /// </summary>
        private string _sourcePath;

        /// <summary>
        /// The file offset of the parent FSB container that holds the analysed item.
        /// </summary>
        private long _containerOffset;

        /// <summary>
        /// The sub-sound index of the analysed item inside its container, or a negative value for a non sub-sound item.
        /// </summary>
        private int _subSoundIndex = -1;

        /// <summary>
        /// The application-wide lock that serialises FMOD calls, shared with the playback manager.
        /// A null value keeps the vectorscope reader disabled.
        /// </summary>
        private object _fmodLock;

        /// <summary>
        /// The lock the form guards its own FMOD calls with when no application-wide lock was supplied.
        /// Every guarded call uses <c>_fmodLock ?? _fmodFallbackLock</c>, so a missing shared lock can never be
        /// dereferenced and the form's own calls stay serialised. Both current caller branches pass the manager's
        /// shared lock, for an FMOD event and for an item without identity alike; the fallback only covers a
        /// caller that leaves <c>fmodLock</c> at its default.
        /// </summary>
        private readonly object _fmodFallbackLock = new object();

        #endregion
        #region Vectorscope Reader State
        /// <summary>
        /// Cancels the vectorscope reader when the item changes or the form closes.
        /// </summary>
        private CancellationTokenSource _vectorscopeCts;

        /// <summary>
        /// True while the vectorscope reader may read for the current item; false keeps the 3.3.1 drawing behaviour.
        /// </summary>
        private volatile bool _vectorscopeReaderEnabled;

        /// <summary>
        /// True while the form is visible, so the reader can idle while the window is hidden.
        /// </summary>
        private volatile bool _isFormVisible;

        /// <summary>
        /// The interleaved L/R window published to the paint code. A fixed buffer reused across windows, so the
        /// paint path never allocates per frame.
        /// </summary>
        private float[] _vectorscopePcm;

        /// <summary>
        /// The number of valid frames in <see cref="_vectorscopePcm"/>; zero while no window is available.
        /// </summary>
        private volatile int _vectorscopeFrames;

        /// <summary>
        /// The number of interleaved channels in <see cref="_vectorscopePcm"/>, clamped to two for display.
        /// </summary>
        private volatile int _vectorscopeChannels;

        #endregion
        #region Vectorscope Roll Buffers & Reader Runtime State
        /// <summary>
        /// Fixed rolling buffer of interleaved L/R frames that covers about one second of audio. It is allocated
        /// once when the reader starts and reused for every read, so no cycle allocates.
        /// </summary>
        private float[] _vectorscopeRollBuffer;

        /// <summary>
        /// The frame capacity of <see cref="_vectorscopeRollBuffer"/>; the write index wraps once it reaches it.
        /// </summary>
        private int _vectorscopeRollCapacity;

        /// <summary>
        /// The ring index of the next frame to write in <see cref="_vectorscopeRollBuffer"/>.
        /// </summary>
        private int _vectorscopeRollWrite;

        /// <summary>
        /// The number of valid frames currently held in <see cref="_vectorscopeRollBuffer"/>, bounded by its capacity.
        /// </summary>
        private int _vectorscopeRollCount;

        /// <summary>
        /// Reusable byte buffer for reading one PCM window from the dedicated handle.
        /// </summary>
        private byte[] _vectorscopeReadBuffer;

        /// <summary>
        /// Reusable scratch buffer for one bounded read; each native read fills at most
        /// <see cref="AnalysisSettings.VECTORSCOPE_MAX_READ_BYTES"/> bytes so a single lock hold stays short.
        /// </summary>
        private byte[] _vectorscopeChunkBuffer;

        /// <summary>
        /// True while a vectorscope read is running, so a read is never started on top of one that is still in
        /// flight; a slow read is skipped instead of queued.
        /// </summary>
        private volatile bool _vectorscopeReadInFlight;

        /// <summary>
        /// Output latency in frames derived once from the DSP buffer size. A negative value means "not computed yet".
        /// </summary>
        private long _vectorscopeLatencyFrames = -1;

        /// <summary>
        /// Reusable point buffer for the vectorscope, sized to the last drawn frame count.
        /// </summary>
        private PointF[] _vectorscopePoints;

        #endregion
        #endregion

        #region 4. Initialization & Cleanup

        #region Construction & Saved Settings
        /// <summary>
        /// Initializes a new instance of the AudioAnalyzerForm class.
        /// </summary>
        public AudioAnalyzerForm()
        {
            InitializeComponent();
            InitializeCustomResources();
            InitializeDynamicViewControls();
            InitializeLoudnessStandardsAndComboBox();
            UpdateSettingsLabels();
            UpdateSplitLabels();

            // Override designer properties with theme constants for consistency.
            this.BackColor = AppTheme.BG;
            panelSettings.BackColor = AppTheme.SETTINGS_PANEL_BG;
            lblPeakHold.ForeColor = AppTheme.AXIS_TEXT;
            lblSmoothing.ForeColor = AppTheme.AXIS_TEXT;
            lblSplitLeft.ForeColor = AppTheme.AXIS_TEXT;
            lblSplitRight.ForeColor = AppTheme.AXIS_TEXT;
            comboBoxStandards.BackColor = AppTheme.PANEL_BG;
            comboBoxStandards.ForeColor = AppTheme.VAL_NORMAL;
            cmbView1.BackColor = AppTheme.PANEL_BG;
            cmbView1.ForeColor = AppTheme.VAL_NORMAL;
            cmbView2.BackColor = AppTheme.PANEL_BG;
            cmbView2.ForeColor = AppTheme.VAL_NORMAL;
            btnResetLoudness.BackColor = AppTheme.GRID;
            btnResetLoudness.ForeColor = AppTheme.VAL_NORMAL;

            // Enable double buffering on the custom drawing panel to reduce flicker.
            // This uses reflection as the 'DoubleBuffered' property is protected.
            typeof(Panel).InvokeMember("DoubleBuffered",
                System.Reflection.BindingFlags.SetProperty | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                null, this.panelDrawingSurface, new object[] { true });

            // Perform an initial layout update.
            UpdateControlLayout();
        }

        #endregion
        #region Initialization Helpers
        /// <summary>
        /// Sets up GDI+ resources and drawing styles.
        /// </summary>
        private void InitializeCustomResources()
        {
            // Initialize font objects.
            _fontTitle = new Font("Segoe UI", 9f, FontStyle.Bold);
            _fontLabel = new Font("Segoe UI", 8f, FontStyle.Regular);
            _fontValue = new Font("Consolas", 9f, FontStyle.Bold);
            _fontAxis = new Font("Segoe UI", 7f, FontStyle.Regular);

            _spectrumHistory = new List<float[]>();

            // Enable double buffering to reduce flicker during high-speed rendering.
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.DoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.UpdateStyles();
        }

        /// <summary>
        /// Initializes controls for the dynamic view system.
        /// </summary>
        private void InitializeDynamicViewControls()
        {
            // Populate combo boxes with analysis tool options.
            cmbView1.DataSource = Enum.GetValues(typeof(AnalysisTool));
            cmbView2.DataSource = Enum.GetValues(typeof(AnalysisTool));

            // Set default selections.
            cmbView1.SelectedItem = _panel1Tool;
            cmbView2.SelectedItem = _panel2Tool;

            // Attach event handlers.
            cmbView1.SelectedIndexChanged += CmbView_SelectedIndexChanged;
            cmbView2.SelectedIndexChanged += CmbView_SelectedIndexChanged;

            // Ensure combo box states are consistent.
            UpdateComboBoxes();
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

            // Attach event handler.
            comboBoxStandards.SelectedIndexChanged += ComboBoxStandards_SelectedIndexChanged;
        }

        #endregion
        #region Audio Attachment
        /// <summary>
        /// Attaches the analyzer to the currently playing audio stream and initializes DSP units.
        /// </summary>
        /// <param name="coreSystem">The FMOD Core system instance responsible for low-level audio processing.</param>
        /// <param name="channel">The active playback channel to analyze.</param>
        /// <param name="sound">The sound object currently being played on the channel.</param>
        /// <param name="sourcePath">The source file path of the item, used by the vectorscope reader to open its own handle. Null keeps the reader disabled.</param>
        /// <param name="containerOffset">The file offset of the parent FSB container that holds the item.</param>
        /// <param name="subSoundIndex">The sub-sound index of the item inside its container, or a negative value for a non sub-sound item.</param>
        /// <param name="fmodLock">The application-wide lock that serialises FMOD calls. Null keeps the reader disabled.</param>
        public void AttachToAudio(FMOD.System coreSystem, FMOD.Channel channel, FMOD.Sound sound, string sourcePath = null, long containerOffset = 0, int subSoundIndex = -1, object fmodLock = null)
        {
            // Clean up any previous analysis sessions and reset state variables.
            ResetAnalysis();

            _coreSystem = coreSystem;
            _activeChannel = channel;
            _activeSound = sound;

            // Remember the item identity so the dedicated vectorscope reader can open its own handle.
            _sourcePath = sourcePath;
            _containerOffset = containerOffset;
            _subSoundIndex = subSoundIndex;
            _fmodLock = fmodLock;

            // Exit if the channel is not valid.
            if (!_activeChannel.hasHandle())
            {
                return;
            }

            // Capture initial volume to prevent an immediate reset loop when volume monitoring starts.
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                _activeChannel.getVolume(out _lastKnownVolume);
            }

            // Retrieve sample rate to configure analysis parameters.
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                sound.getDefaults(out _currentSampleRate, out _);
            }

            // The DSP units are created and attached, and the sound format is queried, under the shared
            // lock. Each hold only covers these short native calls: no drawing or allocation happens here.
            SOUND_FORMAT format;
            int numChannels;
            int bits;
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                // Create and attach a Loudness Meter DSP to the channel head and use its metering output for RMS and Peak analysis.
                _coreSystem.createDSPByType(DSP_TYPE.LOUDNESS_METER, out _meteringDsp);
                if (_meteringDsp.hasHandle())
                {
                    _activeChannel.addDSP(CHANNELCONTROL_DSP_INDEX.HEAD, _meteringDsp);
                    _meteringDsp.setActive(true);
                    _meteringDsp.setMeteringEnabled(true, true);
                }

                // Create and attach the FFT DSP for frequency spectrum analysis.
                _coreSystem.createDSPByType(DSP_TYPE.FFT, out _fftDsp);
                if (_fftDsp.hasHandle())
                {
                    _fftDsp.setParameterInt((int)DSP_FFT.WINDOWSIZE, AnalysisSettings.FFT_WINDOW_SIZE);
                    _fftDsp.setParameterInt((int)DSP_FFT.WINDOW, (int)DSP_FFT_WINDOW_TYPE.RECT);
                    _activeChannel.addDSP(CHANNELCONTROL_DSP_INDEX.HEAD, _fftDsp);
                    _fftDsp.setActive(true);
                }

                // Create and attach the Loudness Meter DSP for EBU R 128/BS.1770 compliance checks.
                _coreSystem.createDSPByType(DSP_TYPE.LOUDNESS_METER, out _loudnessDsp);
                if (_loudnessDsp.hasHandle())
                {
                    _activeChannel.addDSP(CHANNELCONTROL_DSP_INDEX.HEAD, _loudnessDsp);
                    _loudnessDsp.setActive(true);
                }

                // Retrieve sound format details to display channel and bit depth information.
                _activeSound.getFormat(out _, out format, out numChannels, out bits);
            }
            _lastChannelCount = numChannels;

            // Format the audio information string for display.
            string formatType = (format == SOUND_FORMAT.PCMFLOAT) ? " Float" : "";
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
            // Use a safe minimum of 8 channels: the arrays then cover the reported channel count and keep room for
            // the statistics code that indexes up to 8 channels.
            int safeChannels = Math.Max(numChannels, 8);
            _statMaxPeak = new float[safeChannels];
            _statMaxRMS = new float[safeChannels];
            _statMinRMS = new float[safeChannels];
            _statClipCount = new int[safeChannels];
            _smoothedRMS = new float[safeChannels];
            _smoothedPeak = new float[safeChannels];
            _clipResetTime = new long[safeChannels];

            // Clear arrays to ensure a clean state.
            Array.Clear(_statMinRMS, 0, safeChannels);
            Array.Clear(_statClipCount, 0, safeChannels);

            // Pre-render the static waveform for the timeline view.
            GenerateStaticWaveform();

            lock (_fmodLock ?? _fmodFallbackLock)
            {
                _activeSound.getLength(out _totalLengthMs, TIMEUNIT.MS);
            }
            _isInitialized = true;

            // Enable UI controls associated with active analysis.
            cmbView1.Visible = true;
            cmbView2.Visible = true;
            trackViewSplit.Visible = true;
            lblSplitLeft.Visible = true;
            lblSplitRight.Visible = true;
            comboBoxStandards.Visible = true;
            btnResetLoudness.Visible = true;
            UpdateControlLayout();

            // Start the dedicated reader that feeds the vectorscope with real L/R PCM frames.
            StartVectorscopeReader();

            // Start the rendering timer to begin real-time visualization.
            renderTimer.Start();
        }

        #endregion
        #region Analysis & Loudness Reset
        /// <summary>
        /// Resets the analyzer state and releases FMOD DSP resources.
        /// </summary>
        private void ResetAnalysis()
        {
            // Cancel the dedicated vectorscope reader so it never reads for a stale item.
            StopVectorscopeReader();

            // Stop updates and reset state flags.
            renderTimer.Stop();
            _isInitialized = false;
            _audioInfoString = "";

            // Hide UI controls related to analysis.
            cmbView1.Visible = false;
            cmbView2.Visible = false;
            trackViewSplit.Visible = false;
            lblSplitLeft.Visible = false;
            lblSplitRight.Visible = false;
            comboBoxStandards.Visible = false;
            btnResetLoudness.Visible = false;

            // Safely remove and release each DSP unit under the shared lock. The hold covers only the
            // native removeDSP/release calls, never any drawing or allocation.
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                if (_fftDsp.hasHandle())
                {
                    if (_activeChannel.hasHandle())
                    {
                        _activeChannel.removeDSP(_fftDsp);
                    }
                    _fftDsp.release();
                    _fftDsp.clearHandle();
                }

                if (_meteringDsp.hasHandle())
                {
                    if (_activeChannel.hasHandle())
                    {
                        _activeChannel.removeDSP(_meteringDsp);
                    }
                    _meteringDsp.release();
                    _meteringDsp.clearHandle();
                }

                if (_loudnessDsp.hasHandle())
                {
                    if (_activeChannel.hasHandle())
                    {
                        _activeChannel.removeDSP(_loudnessDsp);
                    }
                    _loudnessDsp.release();
                    _loudnessDsp.clearHandle();
                }
            }

            // Dispose of GDI+ resources and clear data buffers. Taking the next generation token first drops
            // a static waveform that an older attach is still rendering.
            Interlocked.Increment(ref _staticWaveformGeneration);

            _staticWaveformBitmap?.Dispose();
            _staticWaveformBitmap = null;

            _spectrogramBitmap?.Dispose();
            _spectrogramBitmap = null;

            _spectrumHistory?.Clear();
        }

        /// <summary>
        /// Resets all loudness-related DSPs and tracked statistics to start a new measurement session.
        /// </summary>
        private void ResetLoudnessAnalysis()
        {
            // Reset the FMOD loudness meter DSP if it exists.
            if (_loudnessDsp.hasHandle())
            {
                lock (_fmodLock ?? _fmodFallbackLock)
                {
                    _loudnessDsp.reset();
                }
            }

            // Reset tracked maximum loudness statistics.
            _statMaxMomentaryLUFS = -100.0f;
            _statMaxShortTermLUFS = -100.0f;
            _statMaxTruePeak = -100.0f;

            // Force a repaint to reflect the reset values.
            panelDrawingSurface.Invalidate();
        }

        #endregion
        #endregion
    }
}