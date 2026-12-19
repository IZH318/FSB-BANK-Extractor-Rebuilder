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
 *  - Last Update: 2026-12-11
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
            /// Peak level that counts as a clip. PCM16's positive full scale is 32767/32768 (0.99997), so a
            /// threshold of exactly 1.0 missed every positive-side clip.
            /// </summary>
            public const float CLIP_THRESHOLD = 32767f / 32768f;

            /// <summary>
            /// The threshold in decibels below which the signal is considered silent.
            /// </summary>
            public const float SILENCE_THRESHOLD_DB = -90.0f;

            /// <summary>
            /// The minimum decibel value displayed on volume meters.
            /// </summary>
            public const float METER_MIN_DB = -60.0f;

            /// <summary>
            /// The wall clock length in milliseconds of one spectrogram column. It matches the render timer
            /// interval, but a column does not stand for one FFT snapshot: when a new snapshot is consumed the
            /// display advances by every interval that elapsed, so one snapshot fills several columns after a
            /// dropped frame and the time axis follows the wall clock rather than the snapshot count.
            /// </summary>
            public const int SPECTRUM_COLUMN_INTERVAL_MS = 16;

            /// <summary>
            /// The coherent gain of the analysis window (Hanning: the window averages 0.5). The FFT DSP reports
            /// windowed magnitudes, so they are divided by this gain before the decibel conversion.
            /// </summary>
            public const float FFT_WINDOW_COHERENT_GAIN = 0.5f;

            /// <summary>
            /// The number of consecutive DSP read failures after which the render timer is stopped. A single
            /// transient failure is recovered from; only a persistent one ends the display.
            /// </summary>
            public const int MAX_CONSECUTIVE_READ_FAILURES = 25;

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
            /// The padding used between UI elements.
            /// </summary>
            public const int PADDING = 8;

            /// <summary>
            /// The fixed width of the loudness information panel.
            /// </summary>
            public const int LOUDNESS_PANEL_WIDTH = 200;
        }

        /// <summary>
        /// Contains the bounds the form uses when it has to wait for another party during teardown.
        /// </summary>
        private static class AnalyzerConstants
        {
            /// <summary>
            /// Upper bound, in milliseconds, for the close path to wait until the vectorscope reader left its native
            /// calls. The reader checks its token between short waits and between bounded reads, so it normally returns
            /// far inside this bound.
            /// </summary>
            /// <remarks>
            /// The wait does not guarantee that a reader stuck in a native call is gone: after this bound the close
            /// path proceeds and the FMOD systems are released anyway. A read still in flight at that point relies on
            /// FMOD returning an error for a released handle rather than crashing, which is why the bound is kept
            /// short and the reader's reads are size-limited.
            /// </remarks>
            public const int READER_DRAIN_TIMEOUT_MS = 1000;

            /// <summary>
            /// Upper bound, in milliseconds, for the close path to wait until the static waveform worker left its
            /// bounded native lock/copy calls. A superseded worker is only cancelled on an item change; the close
            /// path drains it before the FMOD systems are released.
            /// </summary>
            public const int WAVEFORM_DRAIN_TIMEOUT_MS = 500;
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
        #region Render Palette
        /// <summary>
        /// Holds the GDI+ objects every repaint draws with. The previous code allocated the same brushes, pens and
        /// string formats dozens of times per frame; they now live for the whole form and are released by
        /// <see cref="Dispose(bool)"/>.
        /// </summary>
        private sealed class RenderPalette : IDisposable
        {
            /// <summary>The background brush of every panel.</summary>
            public readonly SolidBrush PanelBackground = new SolidBrush(AppTheme.PANEL_BG);

            /// <summary>The background brush of the graph areas.</summary>
            public readonly SolidBrush GraphBackground = new SolidBrush(AppTheme.GRAPH_BG);

            /// <summary>The text brush of the axis labels, the panel titles and the timeline header.</summary>
            public readonly SolidBrush AxisText = new SolidBrush(AppTheme.AXIS_TEXT);

            /// <summary>The text brush of the secondary labels.</summary>
            public readonly SolidBrush Label = new SolidBrush(AppTheme.LABEL);

            /// <summary>The text brush of a value that is not flagged.</summary>
            public readonly SolidBrush ValueNormal = new SolidBrush(AppTheme.VAL_NORMAL);

            /// <summary>The text brush of a value that exceeds a limit.</summary>
            public readonly SolidBrush ValueDanger = new SolidBrush(AppTheme.VAL_DANGER);

            /// <summary>The text brush of a value that deserves attention without being over a limit.</summary>
            public readonly SolidBrush ValueWarning = new SolidBrush(AppTheme.VAL_WARNING);

            /// <summary>The text brush of a value that satisfies its target.</summary>
            public readonly SolidBrush ValueOk = new SolidBrush(AppTheme.VAL_OK);

            /// <summary>The fill brush of a blinking clip indicator.</summary>
            public readonly SolidBrush ClipOn = new SolidBrush(AppTheme.CLIP_ON);

            /// <summary>The fill brush of an inactive clip indicator.</summary>
            public readonly SolidBrush ClipOff = new SolidBrush(AppTheme.CLIP_OFF);

            /// <summary>The fill brush of a meter bar below the warning range.</summary>
            public readonly SolidBrush MeterLow = new SolidBrush(AppTheme.METER_LOW);

            /// <summary>The background brush of a meter slot.</summary>
            public readonly SolidBrush MeterBackground = new SolidBrush(AppTheme.METER_BG);

            /// <summary>The fill brush of a meter bar in the warning range.</summary>
            public readonly SolidBrush MeterMid = new SolidBrush(AppTheme.METER_MID);

            /// <summary>The fill brush of a meter bar at or above 0 dBFS.</summary>
            public readonly SolidBrush MeterHigh = new SolidBrush(AppTheme.METER_HIGH);

            /// <summary>The solid pen of the panel frames, the separators and the vectorscope grid.</summary>
            public readonly Pen Border = new Pen(AppTheme.GRID);

            /// <summary>The dotted pen of the graph grids.</summary>
            public readonly Pen GridDotted = new Pen(AppTheme.GRID) { DashStyle = DashStyle.Dot };

            /// <summary>The pen of the playback position line.</summary>
            public readonly Pen Playhead = new Pen(AppTheme.PLAYHEAD, 1);

            /// <summary>The pen of the oscilloscope trace.</summary>
            public readonly Pen Oscilloscope = new Pen(AppTheme.OSCILLOSCOPE, 1.5f);

            /// <summary>The pen of the Lissajous figure.</summary>
            public readonly Pen Vectorscope = new Pen(AppTheme.VECTORSCOPE, 1.0f);

            /// <summary>The pen of the per-channel peak marker.</summary>
            public readonly Pen PeakMarker = new Pen(AppTheme.VAL_NORMAL);

            /// <summary>The centred single-line label format.</summary>
            public readonly StringFormat Center = new StringFormat { Alignment = StringAlignment.Center };

            /// <summary>The centred label format that also centres vertically.</summary>
            public readonly StringFormat CenterMiddle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

            /// <summary>The right-aligned, vertically centred label format of the metric axes.</summary>
            public readonly StringFormat RightMiddle = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };

            /// <summary>The right-aligned label format of the timeline header and the spectrogram axis.</summary>
            public readonly StringFormat Far = new StringFormat { Alignment = StringAlignment.Far };

            /// <summary>
            /// Releases every cached GDI+ object. A second call disposes already released objects again, which
            /// GDI+ tolerates.
            /// </summary>
            public void Dispose()
            {
                PanelBackground.Dispose();
                GraphBackground.Dispose();
                AxisText.Dispose();
                Label.Dispose();
                ValueNormal.Dispose();
                ValueDanger.Dispose();
                ValueWarning.Dispose();
                ValueOk.Dispose();
                ClipOn.Dispose();
                ClipOff.Dispose();
                MeterLow.Dispose();
                MeterBackground.Dispose();
                MeterMid.Dispose();
                MeterHigh.Dispose();
                Border.Dispose();
                GridDotted.Dispose();
                Playhead.Dispose();
                Oscilloscope.Dispose();
                Vectorscope.Dispose();
                PeakMarker.Dispose();
                Center.Dispose();
                CenterMiddle.Dispose();
                RightMiddle.Dispose();
                Far.Dispose();
            }
        }

        #endregion
        #region Clip Scope Helper
        /// <summary>
        /// Restricts the drawing of a Graphics object to one rectangle for the lifetime of the scope and restores
        /// the previous clip region when it ends, so no early return can leave the clip narrowed or leak the saved
        /// region.
        /// </summary>
        private struct ClipScope : IDisposable
        {
            /// <summary>The Graphics object whose clip is narrowed.</summary>
            private readonly Graphics _graphics;

            /// <summary>The clip that was active before the scope started; null once it has been restored.</summary>
            private Region _previous;

            /// <summary>
            /// Saves the current clip of <paramref name="graphics"/> and restricts it to <paramref name="bounds"/>.
            /// </summary>
            /// <param name="graphics">The Graphics object to narrow.</param>
            /// <param name="bounds">The rectangle the drawing is limited to until the scope ends.</param>
            public ClipScope(Graphics graphics, Rectangle bounds)
            {
                _graphics = graphics;
                _previous = graphics.Clip;
                graphics.SetClip(bounds);
            }

            /// <summary>
            /// Restores the saved clip and releases the region it was copied from. Calling it twice is harmless.
            /// </summary>
            public void Dispose()
            {
                if (_previous == null)
                {
                    return;
                }

                _graphics.Clip = _previous;
                _previous.Dispose();
                _previous = null;
            }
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

        /// <summary>
        /// The brushes, pens and string formats every frame paints with. They live for the whole form, so a
        /// repaint never allocates one; <see cref="Dispose(bool)"/> releases them.
        /// </summary>
        private readonly RenderPalette _palette = new RenderPalette();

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

        /// <summary>
        /// Cancels the static waveform worker of the current attach. A new attach cancels the previous source and
        /// starts its own worker; the close path also waits for every tracked worker to leave its native call.
        /// </summary>
        private CancellationTokenSource _staticWaveformCts;

        /// <summary>
        /// Completion tasks of every static waveform worker, including superseded ones that were only cancelled.
        /// The close path drains this list; an item change does not wait.
        /// </summary>
        private readonly List<Task> _staticWaveformTasks = new List<Task>();

        /// <summary>
        /// Guards <see cref="_staticWaveformTasks"/>. The worker is registered before it starts and removes itself
        /// through a continuation, so a worker that finishes immediately cannot be added after its own removal.
        /// </summary>
        private readonly object _staticWaveformTaskLock = new object();

        /// <summary>
        /// Tells the caller whether the captured sound handle still belongs to the current playback session.
        /// The delegate is thread-safe and takes the shared FMOD lock itself, so it may be called while that lock
        /// is held (the static waveform worker and the attach path do so) and without it (DetachFromAudio and the
        /// visibility handler OnVisibleChanged do so). A teardown disposes the session under that same lock, so
        /// the answer is the session state at the moment of the call.
        /// </summary>
        private Func<bool> _activeSoundLiveness;

        /// <summary>
        /// The off-screen spectrogram image. It only gets the size of the graph rectangle when the resize throttle
        /// allows it; until then the previous bitmap is kept and drawn scaled, so the display stays alive instead of
        /// blanking out while the window is dragged.
        /// </summary>
        private Bitmap _spectrogramBitmap;

        /// <summary>
        /// Minimum interval in milliseconds between two reallocations of <see cref="_spectrogramBitmap"/>. A resize
        /// drag changes the graph rectangle on every paint, and creating a native GDI+ surface for each of those
        /// paints was the dominant cost of the drag, so at most one reallocation is made per interval.
        /// </summary>
        private const int SPECTROGRAM_RESIZE_INTERVAL_MS = 100;

        /// <summary>
        /// Capacity step of <see cref="_spectrogramPixels"/>. The buffer is allocated in multiples of this size, so a
        /// resize that needs a few more bytes than the last one reuses the array instead of allocating a new one.
        /// The used span is always exactly stride * height, never the whole capacity.
        /// </summary>
        private const int SPECTROGRAM_PIXEL_BUFFER_GRANULARITY = 64 * 1024;

        /// <summary>
        /// The time in <see cref="_spectrogramClock"/> ticks at which <see cref="_spectrogramBitmap"/> was last
        /// (re)allocated. The throttle is measured on that monotonic clock - the same one the column scroll uses - so
        /// a system clock change can neither stall the reallocation nor defeat the throttle.
        /// </summary>
        private long _spectrogramBitmapAllocatedTicks;

        /// <summary>
        /// True while <see cref="_spectrogramPixels"/> carries the pixel content of the current spectrogram bitmap.
        /// It is cleared when the bitmap is replaced and on an item reset, which makes the next frame fill the used
        /// span with opaque black before anything is scrolled in - the same first frame a freshly allocated buffer
        /// produced - so neither the previous geometry nor the previous item can leave pixels behind.
        /// </summary>
        private bool _spectrogramPixelsInitialized;

        /// <summary>
        /// Scratch pixel buffer used to scroll and extend the spectrogram without per-pixel GDI+ calls. Its capacity
        /// is at least the span the current bitmap needs, rounded up to
        /// <see cref="SPECTROGRAM_PIXEL_BUFFER_GRANULARITY"/>, and it is reused for every frame of that size.
        /// </summary>
        private byte[] _spectrogramPixels;

        /// <summary>
        /// The magnitude spectrum of the newest FFT snapshot, in the units the FFT DSP reports. One buffer is
        /// reused for every snapshot, so no tick allocates; the paint path only ever needs this newest one.
        /// </summary>
        private float[] _spectrumSnapshot;

        /// <summary>
        /// How many entries of <see cref="_spectrumSnapshot"/> hold valid data. Zero while no snapshot is available.
        /// </summary>
        private volatile int _spectrumSnapshotLength;

        /// <summary>
        /// Incremented for every published snapshot, so the paint path can tell whether the columns it draws
        /// stand for data that has already been scrolled in.
        /// </summary>
        private int _spectrumSnapshotVersion;

        /// <summary>
        /// The version of the snapshot the spectrogram has already scrolled in. Measured against
        /// <see cref="_spectrumSnapshotVersion"/> while holding <see cref="_spectrogramClockLock"/>.
        /// </summary>
        private int _spectrogramConsumedVersion;

        /// <summary>
        /// Stopwatch that drives the spectrogram time axis; the display scrolls by elapsed wall time, never by
        /// how often the paint handler happened to run.
        /// </summary>
        private readonly System.Diagnostics.Stopwatch _spectrogramClock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>
        /// The wall clock time in <see cref="_spectrogramClock"/> ticks of the last scrolled spectrogram column.
        /// </summary>
        private long _spectrogramLastColumnTicks;

        /// <summary>
        /// Guards the spectrogram column bookkeeping, which the paint path reads and the reset path rewinds.
        /// </summary>
        private readonly object _spectrogramClockLock = new object();

        #endregion
        #region Audio Info & Session State
        private bool _isInitialized = false;
        private uint _totalLengthMs = 0;
        private float _currentSampleRate = 48000;

        /// <summary>
        /// Rate the channel DSPs process at, resolved once when a sound is attached. Zero means "not resolved",
        /// in which case the frequency axis falls back to <see cref="_currentSampleRate"/>.
        /// </summary>
        private float _analysisSampleRate;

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

        /// <summary>
        /// Shortest time a clip indicator stays lit. The clip hold used to borrow the Peak Hold slider, so
        /// setting that slider to zero (for a fast peak marker) also disabled the clip indicator entirely.
        /// </summary>
        private const int MinimumClipHoldMs = 500;

        /// <summary>
        /// The peak marker level held per channel. A new maximum takes over immediately; once
        /// <see cref="_peakHoldExpiry"/> has passed, the value follows the current peak again.
        /// </summary>
        private float[] _heldPeak;

        /// <summary>
        /// The time in milliseconds of the monotonic <see cref="_spectrogramClock"/> at which the peak marker of each
        /// channel stops holding the captured maximum.
        /// </summary>
        private long[] _peakHoldExpiry;

        /// <summary>
        /// The number of consecutive DSP read failures, so one transient FMOD hiccup does not stop the display.
        /// </summary>
        private int _consecutiveReadFailures;

        // Accumulators for tracking session statistics.
        private float[] _statMaxPeak;
        private float[] _statMaxRMS;
        private float[] _statMinRMS;
        private int[] _statClipCount;
        private float _statMaxMomentaryLUFS = -100.0f;
        private float _statMaxShortTermLUFS = -100.0f;
        private float _statMaxTruePeak = -100.0f;
        private float _statDcOffset = 0.0f;
        /// <summary>
        /// Whether <see cref="_statDcOffset"/> holds a real measurement. It stays false while no PCM window has been
        /// published, so the panel can show "n/a" instead of a correct-looking zero.
        /// </summary>
        private bool _statDcOffsetMeasured = false;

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
        /// Generation of the vectorscope reader. Every start takes the next value, so a loop of a reader that has
        /// been replaced recognises that the rolling buffer and the enabled flag belong to its successor and leaves
        /// them alone. Taken on the UI thread through <see cref="Interlocked"/>, read by the reader loop through
        /// <see cref="Volatile"/>.
        /// </summary>
        private int _vectorscopeReaderGeneration;

        /// <summary>
        /// True while the form is visible, so the reader can idle while the window is hidden.
        /// </summary>
        private volatile bool _isFormVisible;

        #endregion
        #region Vectorscope Snapshot Type
        /// <summary>
        /// One published window of interleaved L/R frames. The object is immutable once it is published, so the
        /// paint side always reads a stable array together with the number of frames that belong to it.
        /// </summary>
        private sealed class VectorscopeSnapshot
        {
            /// <summary>
            /// Creates a snapshot over a buffer the publisher no longer writes to until its next cycle.
            /// </summary>
            /// <param name="pcm">The interleaved frames.</param>
            /// <param name="frames">The number of valid frames in <paramref name="pcm"/>.</param>
            /// <param name="channels">The number of interleaved channels per frame.</param>
            /// <param name="bufferIndex">The index of the triple-buffer slot that holds <paramref name="pcm"/>, or <c>-1</c> when the buffer does not come from that pool.</param>
            public VectorscopeSnapshot(float[] pcm, int frames, int channels, int bufferIndex = -1)
            {
                Pcm = pcm;
                Frames = frames;
                Channels = channels;
                BufferIndex = bufferIndex;
            }

            /// <summary>Gets the interleaved frames.</summary>
            public float[] Pcm { get; }

            /// <summary>Gets the number of valid frames.</summary>
            public int Frames { get; }

            /// <summary>Gets the number of interleaved channels per frame.</summary>
            public int Channels { get; }

            /// <summary>Gets the buffer index in the triple buffer pool.</summary>
            public int BufferIndex { get; }
        }

        #endregion
        #region Vectorscope Snapshot & Buffer Pool
        /// <summary>
        /// The interleaved L/R window published to the paint code. The reader fills an unconsumed buffer from a
        /// triple-buffered pool and publishes it under a lock, so the paint path always reads an array that is not
        /// being written and never sees a half updated window or torn frames.
        /// </summary>
        private VectorscopeSnapshot _vectorscopeSnapshot;

        private readonly object _vectorscopeLock = new object();
        private float[][] _vectorscopeBuffers;
        private int _vectorscopeConsumerIndex = -1;
        private int _vectorscopePublishedIndex = -1;

        private VectorscopeSnapshot AcquireVectorscopeSnapshot()
        {
            if (!_vectorscopeReaderEnabled)
            {
                return null;
            }

            lock (_vectorscopeLock)
            {
                VectorscopeSnapshot snapshot = _vectorscopeSnapshot;
                if (snapshot != null)
                {
                    _vectorscopeConsumerIndex = snapshot.BufferIndex;
                }
                return snapshot;
            }
        }

        private void ReleaseVectorscopeSnapshot()
        {
            lock (_vectorscopeLock)
            {
                _vectorscopeConsumerIndex = -1;
            }
        }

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
        /// Serialises the FMOD calls the vectorscope reader makes on the handle it opened for itself.
        /// </summary>
        /// <remarks>
        /// The reader decodes from its own stream, never from the playing channel, so these calls need no ordering
        /// against playback or the paint path. Making them take the application-wide lock put a 100 Hz disk read in
        /// the same critical section the UI thread uses for the tick, the playhead position and every playback
        /// start, which made selection feel unresponsive. Only the calls that touch a shared object - opening the
        /// stream on the core system, the playback position query and the mixer latency - still take that lock.
        /// </remarks>
        private readonly object _vectorscopeReaderLock = new object();

        /// <summary>
        /// The running reader loops, so the close path can drain every one of them before the FMOD systems are
        /// released. A superseded reader is cancelled by the next attach but may still be inside a native call when
        /// that happens, so tracking only the newest one would leave the older ones running into the release.
        /// Guarded by <see cref="_vectorscopeReaderTaskLock"/>: the UI thread registers an entry, the reader's
        /// completion continuation removes it on the thread pool, and the close path snapshots the list to drain.
        /// </summary>
        private readonly System.Collections.Generic.List<System.Threading.Tasks.Task> _vectorscopeReaderTasks = new System.Collections.Generic.List<System.Threading.Tasks.Task>();

        /// <summary>
        /// Guards <see cref="_vectorscopeReaderTasks"/>.
        /// </summary>
        private readonly object _vectorscopeReaderTaskLock = new object();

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
            ApplySavedSettings();
            InitializeDynamicViewControls();
            InitializeLoudnessStandardsAndComboBox();
            ApplySavedLoudnessStandard();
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

        /// <summary>
        /// Applies the saved display settings to the fields and controls.
        /// </summary>
        private void ApplySavedSettings()
        {
            _panel1Tool = ParseToolName(AppSettings.AnalyzerPanel1, AnalysisTool.Spectrum);
            _panel2Tool = ParseToolName(AppSettings.AnalyzerPanel2, AnalysisTool.Spectrogram);

            _smoothingFactor = AppSettings.MeterResponse;
            _peakHoldTimeMs = AppSettings.PeakHoldMs;
            _splitRatio = AppSettings.SplitRatio;

            trackSmoothing.Value = ToTrackValue(_smoothingFactor * 100f, trackSmoothing.Minimum, trackSmoothing.Maximum);
            trackPeakHold.Value = ToTrackValue(_peakHoldTimeMs, trackPeakHold.Minimum, trackPeakHold.Maximum);
            trackViewSplit.Value = ToTrackValue(_splitRatio * 100f, trackViewSplit.Minimum, trackViewSplit.Maximum);
        }

        /// <summary>
        /// Applies the saved loudness standard to the selection.
        /// </summary>
        private void ApplySavedLoudnessStandard()
        {
            int index = _loudnessStandards.FindIndex(
                standard => string.Equals(standard.Name, AppSettings.LoudnessStandard, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                comboBoxStandards.SelectedIndex = index;
            }
        }

        /// <summary>
        /// Parses an analysis tool name, falling back when the stored value is unknown.
        /// </summary>
        /// <param name="name">The stored tool name.</param>
        /// <param name="fallback">The tool to use when the name is unknown.</param>
        /// <returns>The parsed tool.</returns>
        private static AnalysisTool ParseToolName(string name, AnalysisTool fallback)
        {
            AnalysisTool parsed;
            return Enum.TryParse(name, true, out parsed) ? parsed : fallback;
        }

        /// <summary>
        /// Converts a setting value to a track bar position inside its range.
        /// </summary>
        /// <param name="value">The value to convert.</param>
        /// <param name="minimum">The track bar minimum.</param>
        /// <param name="maximum">The track bar maximum.</param>
        /// <returns>The clamped integer position.</returns>
        private static int ToTrackValue(float value, int minimum, int maximum)
        {
            int rounded = (int)Math.Round(value);
            if (rounded < minimum)
            {
                return minimum;
            }

            if (rounded > maximum)
            {
                return maximum;
            }

            return rounded;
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
        /// <param name="soundLiveness">
        /// Tells the static waveform worker whether the captured sound still belongs to the current playback session.
        /// The worker calls it while holding <paramref name="fmodLock"/>; null keeps the static waveform disabled.
        /// </param>
        public void AttachToAudio(FMOD.System coreSystem, FMOD.Channel channel, FMOD.Sound sound, string sourcePath = null, long containerOffset = 0, int subSoundIndex = -1, object fmodLock = null, Func<bool> soundLiveness = null)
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
            _activeSoundLiveness = fmodLock != null ? soundLiveness : null;

            // A teardown can land between the manager handing out the handles and this attach. The first check
            // rejects an already-dead session early; every native block below re-checks under the same lock so a
            // teardown cannot interleave between the blocks either.
            if (_activeSoundLiveness != null)
            {
                lock (_fmodLock ?? _fmodFallbackLock)
                {
                    if (!IsSoundUsable(_activeSound, _activeSoundLiveness, CancellationToken.None))
                    {
                        return;
                    }
                }
            }

            // Exit if the channel is not valid.
            if (!_activeChannel.hasHandle())
            {
                return;
            }

            // Capture initial volume to prevent an immediate reset loop when volume monitoring starts.
            bool attachAborted = false;
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                if (_activeSoundLiveness != null && !IsSoundUsable(_activeSound, _activeSoundLiveness, CancellationToken.None))
                {
                    attachAborted = true;
                }
                else
                {
                    _activeChannel.getVolume(out _lastKnownVolume);
                }
            }
            if (attachAborted)
            {
                DetachFromAudio();
                return;
            }

            // Retrieve sample rate to configure analysis parameters. A sound that reports no rate would make every
            // bin calculation below a division by zero, so the value is clamped to a rate that is still valid for
            // the frequency mapping.
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                if (_activeSoundLiveness != null && !IsSoundUsable(_activeSound, _activeSoundLiveness, CancellationToken.None))
                {
                    attachAborted = true;
                }
                else
                {
                    sound.getDefaults(out _currentSampleRate, out _);
                }
            }
            if (attachAborted)
            {
                DetachFromAudio();
                return;
            }
            _currentSampleRate = Math.Max(_currentSampleRate, 8000.0f);

            // The channel DSPs run at the mixer's output rate, so the frequency axis is mapped with that rate.
            // The rate itself is a property of the engine, so it is cached; it is resolved here, outside any paint,
            // and falls back to the sound's own rate when the query fails.
            _mixerSampleRate = 0;
            _analysisSampleRate = ResolveMixerRate();

            // The DSP units are created and attached, and the sound format is queried, under the shared
            // lock. Each hold only covers these short native calls: no drawing or allocation happens here.
            SOUND_FORMAT format = SOUND_FORMAT.NONE;
            int numChannels = 0;
            int bits = 0;
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                if (_activeSoundLiveness != null && !IsSoundUsable(_activeSound, _activeSoundLiveness, CancellationToken.None))
                {
                    attachAborted = true;
                }
                else
                {
                    // Create and attach the FFT DSP for frequency spectrum analysis.
                    _coreSystem.createDSPByType(DSP_TYPE.FFT, out _fftDsp);
                    if (_fftDsp.hasHandle())
                    {
                        // A Hanning window keeps the leakage of a tone into neighbouring bins about two orders of
                        // magnitude below a rectangular one; the paint path divides the reported magnitudes by the
                        // window's coherent gain before converting them to decibels.
                        _fftDsp.setParameterInt((int)DSP_FFT.WINDOWSIZE, AnalysisSettings.FFT_WINDOW_SIZE);
                        _fftDsp.setParameterInt((int)DSP_FFT.WINDOW, (int)DSP_FFT_WINDOW_TYPE.HANNING);
                        _activeChannel.addDSP(CHANNELCONTROL_DSP_INDEX.HEAD, _fftDsp);
                        _fftDsp.setActive(true);
                    }

                    // Create and attach the Loudness Meter DSP for both RMS/Peak and EBU R 128/BS.1770 analysis.
                    _coreSystem.createDSPByType(DSP_TYPE.LOUDNESS_METER, out _loudnessDsp);
                    if (_loudnessDsp.hasHandle())
                    {
                        _activeChannel.addDSP(CHANNELCONTROL_DSP_INDEX.HEAD, _loudnessDsp);
                        _loudnessDsp.setActive(true);
                        _loudnessDsp.setMeteringEnabled(true, true);
                    }

                    // Retrieve sound format details to display channel and bit depth information.
                    _activeSound.getFormat(out _, out format, out numChannels, out bits);
                }
            }
            if (attachAborted)
            {
                DetachFromAudio();
                return;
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
            _heldPeak = new float[safeChannels];
            _peakHoldExpiry = new long[safeChannels];

            // Clear arrays to ensure a clean state.
            Array.Clear(_statMinRMS, 0, safeChannels);
            Array.Clear(_statClipCount, 0, safeChannels);

            // Pre-render the static waveform for the timeline view.
            GenerateStaticWaveform();

            lock (_fmodLock ?? _fmodFallbackLock)
            {
                if (_activeSoundLiveness != null && !IsSoundUsable(_activeSound, _activeSoundLiveness, CancellationToken.None))
                {
                    attachAborted = true;
                }
                else
                {
                    _activeSound.getLength(out _totalLengthMs, TIMEUNIT.MS);
                }
            }
            if (attachAborted)
            {
                DetachFromAudio();
                return;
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
        #region Detach & Session Teardown
        /// <summary>
        /// Detaches the analyzer from a playback session that has ended, without leaving native calls behind.
        /// </summary>
        /// <remarks>
        /// Called when the manager reports that the current session was torn down. It stops the two background
        /// readers and the render timer, releases the DSP units, and clears the channel/sound/core wrappers so a
        /// later paint or timer tick cannot call into the released handles. The last static waveform and the
        /// statistics stay on screen; the next attach resets them normally. If a newer session was attached before
        /// this notification reached the UI thread, the liveness delegate reports it as live and this call does
        /// nothing.
        /// </remarks>
        public void DetachFromAudio()
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    if (!IsHandleCreated)
                    {
                        return;
                    }
                    BeginInvoke(new Action(DetachFromAudio));
                }
                catch (InvalidOperationException)
                {
                    // The window handle disappeared between the guard and the post.
                }
                return;
            }

            Func<bool> isLive = _activeSoundLiveness;
            if (isLive != null)
            {
                bool live;
                try
                {
                    live = isLive();
                }
                catch (Exception)
                {
                    live = false;
                }

                if (live)
                {
                    // A newer attach already replaced the session this notification was about.
                    return;
                }
            }

            // StopVectorscopeReader clears the reader flag first, so the last vectorscope snapshot stays in its field
            // but AcquireVectorscopeSnapshot returns null while the reader is disabled: the last figure is not kept on
            // screen. The static waveform does stay. The next attach clears the snapshot in ResetAnalysis.
            StopVectorscopeReader(false, false);
            StopStaticWaveformWorker(false);
            renderTimer.Stop();

            // Release the DSP units without touching the dead channel: removeDSP on a cleared channel would be a
            // native call with no valid target. They are recreated by the next attach.
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                if (_fftDsp.hasHandle())
                {
                    _fftDsp.release();
                    _fftDsp.clearHandle();
                }

                if (_loudnessDsp.hasHandle())
                {
                    _loudnessDsp.release();
                    _loudnessDsp.clearHandle();
                }
            }

            _activeChannel = new FMOD.Channel();
            _activeSound = new FMOD.Sound();
            _coreSystem = new FMOD.System();
            _activeSoundLiveness = null;
            _analysisSampleRate = 0;

            // Keep the vectorscope/static waveform reader from opening the old item again.
            _sourcePath = null;
            _containerOffset = 0;
            _subSoundIndex = -1;

            panelDrawingSurface.Invalidate();
        }

        #endregion
        #region Analysis & Loudness Reset
        /// <summary>
        /// Resets the analyzer state and releases FMOD DSP resources.
        /// </summary>
        /// <param name="drainReader">
        /// When <c>true</c>, waits a bounded time for the vectorscope reader to leave its native calls before they are
        /// returned. Only the close path passes <c>true</c>: an item change keeps the FMOD systems alive and waiting
        /// there would stall the selection for no reason, while the close path is followed by the release of those
        /// systems and a reader still inside a call would touch freed objects.
        /// </param>
        /// <param name="drainWaveform">
        /// When <c>true</c>, also waits a bounded time for every tracked static waveform worker to leave its native
        /// call. Only the close path passes <c>true</c>, for the same reason as <paramref name="drainReader"/>.
        /// </param>
        private void ResetAnalysis(bool drainReader = false, bool drainWaveform = false)
        {
            // Capture the old predicate before the field is dropped: it decides whether the channel below is still
            // safe to remove the DSPs from, or whether the session was already torn down.
            Func<bool> livenessBeforeReset = _activeSoundLiveness;

            // Cancel the dedicated vectorscope reader so it never reads for a stale item.
            StopVectorscopeReader(drainReader);

            // Cancel the static waveform worker. The close path also drains it before the FMOD systems are released;
            // an item change only cancels, because the old worker's liveness check keeps it away from a dead handle.
            StopStaticWaveformWorker(drainWaveform);
            _activeSoundLiveness = null;

            // Stop updates and reset state flags.
            renderTimer.Stop();
            _isInitialized = false;
            _audioInfoString = "";

            // The next attach resolves the mixer rate again; a stale value from the previous item must not be reused.
            _analysisSampleRate = 0;

            // Hide UI controls related to analysis.
            cmbView1.Visible = false;
            cmbView2.Visible = false;
            trackViewSplit.Visible = false;
            lblSplitLeft.Visible = false;
            lblSplitRight.Visible = false;
            comboBoxStandards.Visible = false;
            btnResetLoudness.Visible = false;

            // Safely remove and release each DSP unit under the shared lock. The hold covers only the
            // native removeDSP/release calls, never any drawing or allocation. removeDSP is skipped when the
            // session was torn down: the channel wrapper is then a stale copy whose native object is gone.
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                bool staleChannel = livenessBeforeReset != null
                    && !IsSoundUsable(_activeSound, livenessBeforeReset, CancellationToken.None);

                if (_fftDsp.hasHandle())
                {
                    if (!staleChannel && _activeChannel.hasHandle())
                    {
                        _activeChannel.removeDSP(_fftDsp);
                    }
                    _fftDsp.release();
                    _fftDsp.clearHandle();
                }

                if (_loudnessDsp.hasHandle())
                {
                    if (!staleChannel && _activeChannel.hasHandle())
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

            // The scratch buffer still holds the columns of the previous item. Its capacity is kept - the first frame
            // of the next item reuses the array instead of allocating a new one - but it is marked uninitialised, so
            // that frame fills the whole used span with opaque black before the first column is written. Reacting to
            // the reset exactly like a dropped buffer is what keeps the previous item's history off the display.
            _spectrogramPixelsInitialized = false;

            // Drop the published spectrum so the next item never paints the magnitudes of the previous one, and
            // rewind the spectrogram time base with it.
            lock (_spectrogramClockLock)
            {
                _spectrumSnapshotLength = 0;
                _spectrumSnapshotVersion = 0;
                _spectrogramConsumedVersion = 0;
                _spectrogramLastColumnTicks = _spectrogramClock.Elapsed.Ticks;
            }

            // Reset the session maxima with the buffers. Without this, the panels of the next item would report
            // the largest momentary, short term, true peak and DC values of the item analysed before it.
            ClearLoudnessAccumulators();

            // The volume baseline belongs to the item as well: a stale value would trigger one spurious
            // "volume changed" reset on the first tick of the next item.
            _lastKnownVolume = -1.0f;

            // The DSP read failure budget is per item; a new attach gets a fresh one.
            _consecutiveReadFailures = 0;
        }

        /// <summary>
        /// Resets the tracked loudness accumulators to the values a fresh measurement session starts from.
        /// </summary>
        private void ClearLoudnessAccumulators()
        {
            _statMaxMomentaryLUFS = -100.0f;
            _statMaxShortTermLUFS = -100.0f;
            _statMaxTruePeak = -100.0f;
            _statDcOffset = 0.0f;
            _statDcOffsetMeasured = false;

            // The channel statistics are part of the same measurement session, so a Reset has to clear them as well.
            // They used to survive it, and the panel then reported the previous interval's peak, RMS and clip counts
            // next to freshly zeroed loudness values.
            if (_statMaxPeak != null)
            {
                Array.Clear(_statMaxPeak, 0, _statMaxPeak.Length);
            }
            if (_statMaxRMS != null)
            {
                Array.Clear(_statMaxRMS, 0, _statMaxRMS.Length);
            }
            if (_statMinRMS != null)
            {
                Array.Clear(_statMinRMS, 0, _statMinRMS.Length);
            }
            if (_statClipCount != null)
            {
                Array.Clear(_statClipCount, 0, _statClipCount.Length);
            }
            if (_clipResetTime != null)
            {
                Array.Clear(_clipResetTime, 0, _clipResetTime.Length);
            }
            if (_heldPeak != null)
            {
                Array.Clear(_heldPeak, 0, _heldPeak.Length);
            }
            if (_smoothedRMS != null)
            {
                Array.Clear(_smoothedRMS, 0, _smoothedRMS.Length);
            }
            if (_smoothedPeak != null)
            {
                Array.Clear(_smoothedPeak, 0, _smoothedPeak.Length);
            }
        }

        /// <summary>
        /// Resets all loudness-related DSPs and tracked statistics to start a new measurement session.
        /// </summary>
        private void ResetLoudnessAnalysis()
        {
            // Reset the FMOD loudness meter DSP if it exists. The handle and session checks run under the same lock
            // as the call: this reset is also reachable from the render tick (volume change).
            lock (_fmodLock ?? _fmodFallbackLock)
            {
                if (IsAttachedSessionLive() && _loudnessDsp.hasHandle())
                {
                    _loudnessDsp.setParameterInt((int)DSP_LOUDNESS_METER.STATE, (int)DSP_LOUDNESS_METER_STATE_TYPE.RESET_ALL);
                }
            }

            // Reset tracked maximum loudness statistics and clear current readout.
            _loudnessInfo = default(DSP_LOUDNESS_METER_INFO_TYPE);
            ClearLoudnessAccumulators();

            // Force a repaint to reflect the reset values.
            panelDrawingSurface.Invalidate();
        }

        #endregion
        #endregion
    }
}