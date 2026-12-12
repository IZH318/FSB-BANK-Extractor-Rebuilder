/**
 * @file RebuildManagerForm.cs
 * @brief Provides a modal dialog for managing single or batch audio file replacements before an FSB rebuild.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This form serves as the primary user interface for configuring audio replacements. It allows users to
 * specify new audio files for one or more sub-sounds within an FSB container. The form validates the
 * duration of replacement files against the originals, provides clear warnings about potential issues
 * (e.g., mismatched lengths, looping problems), and offers an auto-match feature to streamline the
 * replacement process. The grid is populated and the replacement files are analysed asynchronously to keep the
 * UI responsive, while the source container header is read synchronously in the constructor (through
 * RebuildFormatProfile.Create) before the dialog can appear.
 *
 * Key Features:
 *  - Batch & Single Item Replacement: Manages one or more audio file replacements in a DataGridView.
 *  - Asynchronous Validation: Checks the duration of replacement audio against the original without blocking the UI.
 *  - Auto-Match Functionality: Scans a user-selected folder to automatically find and suggest replacement files.
 *  - User-Friendly Warnings: Provides clear, color-coded feedback about potential duration and looping issues.
 *  - Format Configuration: Allows the user to select the target encoding format for the rebuilt FSB.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-12
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class RebuildManagerForm : Form
    {
        #region 1. Public Properties

        /// <summary>
        /// Gets the list of items configured for replacement by the user.
        /// </summary>
        public List<BatchItem> ResultBatchItems { get; private set; }

        /// <summary>
        /// Gets the rebuild options (e.g., encoding format) selected by the user.
        /// </summary>
        public RebuildOptions ResultOptions { get; private set; }

        #endregion

        #region 2. Private Fields & Constants

        // Column Names (Constants to prevent magic strings)
        private const string COL_IDX = "colIdx";
        private const string COL_INTERNAL_NAME = "colInternalName";
        private const string COL_ORIGINAL_INFO = "colOriginalInfo";
        private const string COL_REPLACEMENT_PATH = "colReplacementPath";
        private const string COL_BTN_FIND = "colBtnFind";
        private const string COL_STATE = "colState";
        private const string COL_BTN_RESET = "colBtnReset";

        // UI Colors & Visual States
        private static readonly Color ColorBgLong = Color.FromArgb(255, 240, 230);
        private static readonly Color ColorBgShort = Color.FromArgb(240, 245, 255);
        private static readonly Color ColorBgError = Color.MistyRose;
        private static readonly Color ColorBgNew = Color.FromArgb(235, 255, 235);

        private static readonly Color ColorTextLong = Color.Red;
        private static readonly Color ColorTextShort = Color.Blue;
        private static readonly Color ColorTextNew = Color.Green;
        private static readonly Color ColorTextError = Color.Red;
        private static readonly Color ColorTextWarningLoop = Color.DarkGoldenrod;

        // Messages & Extensions
        private const string MSG_LONG_BODY = "Proceeding may cause unexpected behavior with game event timelines or looping, as these often rely on the original audio's duration.\n\nStability is not guaranteed.";
        private const string MSG_SHORT_BODY = "NOTE: The new audio is SHORTER. The remaining time might be filled with silence, which could affect looping behavior.";
        private const string MSG_LOOP_BODY = "This sound has loop points based on the original timeline.\n\nThe loop may behave unexpectedly if the new audio's length is different.";

        private const string OK_MSG_LONG = "OK: No items exceed their original duration.";
        private const string OK_MSG_SHORT = "OK: No items are shorter than their original.";
        private const string OK_MSG_LOOP = "OK: No potential looping issues detected based on duration changes.";

        private const string MSG_AUTO_MATCH_CONFIRM =
            "This will automatically search for replacement files in a selected folder.\n\n" +
            "It supports two modes:\n" +
            "1. Exact Match (e.g., Sound_1 -> Sound_1.wav)\n" +
            "2. Smart Match (e.g., Sound_1 -> Sound.wav)\n\n" +
            "No changes will be applied until you confirm the results.\n\n" +
            "Do you want to start scanning?";

        private const string MSG_DISCARD_CONFIRM =
            "The list still holds configured replacements.\n\n" +
            "Closing now discards them without rebuilding.\n\nDo you want to close?";

        // Supported audio extensions for auto-matching.
        private static readonly string[] SupportedExtensions = { ".wav", ".ogg", ".mp3", ".flac", ".aif", ".aiff", ".m4a" };

        // Regex to identify numbered suffixes (e.g., "_01") for smart matching.
        private const string REGEX_SUFFIX_PATTERN = @"_(\d+)$";

        // Logical width of a warning line before it wraps. A MaximumSize is a device-pixel value that the
        // font-based auto scaling never touches, so the cap is applied from code at the control's DPI.
        private const int WARNING_TEXT_MAX_WIDTH = 660;

        // Logical widths of the fixed grid columns, scaled to the current DPI by ApplyColumnWidths.
        private const int COL_WIDTH_IDX = 40;
        private const int COL_WIDTH_INTERNAL_NAME = 150;
        private const int COL_WIDTH_ORIGINAL_INFO = 130;
        private const int COL_WIDTH_BUTTON = 40;
        private const int COL_WIDTH_STATE = 60;

        // Logical minimum window size, scaled to the current DPI by ApplyMinimumSize. It matches the designer value so
        // a 100 % display behaves exactly as before.
        private const int MIN_WINDOW_WIDTH = 640;
        private const int MIN_WINDOW_HEIGHT = 460;

        // Core Logic Fields
        /// <summary>
        /// A list of the original audio information for the items being managed.
        /// </summary>
        private readonly List<AudioInfo> _sourceList;

        /// <summary>
        /// The rebuild capability profile derived from the source container. It decides whether the format selector
        /// is live and which fixed value is shown when the source codec is locked (legacy, CELT, IMA, GC-ADPCM).
        /// </summary>
        private readonly RebuildFormatProfile _formatProfile;

        /// <summary>
        /// Whether the FSB5 CELT revision probe could not confidently identify 0.6.1 vs 0.11.0.
        /// </summary>
        private readonly bool _isCeltVersionInconclusive;

        /// <summary>
        /// One item in the format combo box. Keeping the display text separate from the FMOD value lets a source with
        /// a locked codec (legacy, CELT, IMA ADPCM, GC-ADPCM) show its fixed value without pretending it is a
        /// selectable FSB5 target.
        /// </summary>
        private sealed class FormatChoice
        {
            public SOUND_TYPE Format { get; private set; }
            public string DisplayName { get; private set; }

            public FormatChoice(SOUND_TYPE format, string displayName)
            {
                Format = format;
                DisplayName = displayName;
            }

            public override string ToString()
            {
                return DisplayName;
            }
        }

        /// <summary>
        /// The name of the parent container (e.g., .bank or .fsb file).
        /// </summary>
        private readonly string _containerName;

        /// <summary>
        /// A reference to the shared FMOD Core System instance.
        /// </summary>
        private FMOD.System _coreSystem;

        /// <summary>
        /// A lock object to synchronize access to the shared FMOD Core System.
        /// </summary>
        private readonly object _fmodLock;

        /// <summary>
        /// A token source to signal cancellation for asynchronous operations.
        /// </summary>
        private CancellationTokenSource _cts;

        /// <summary>
        /// Set while a handler owns the form, so a click that arrives while a modal dialog pumps messages does
        /// not start the same operation a second time.
        /// </summary>
        private bool _busy;

        /// <summary>
        /// Whether the build was started, which makes the close guard skip its discard confirmation.
        /// </summary>
        private bool _buildStarted;

        /// <summary>
        /// Whether the user cancelled the dialog explicitly, which already means "discard the configuration".
        /// </summary>
        private bool _cancelRequested;

        #endregion

        #region 3. Initialization & Cleanup

        #region Constructor & Initialization
        /// <summary>
        /// Initializes a new instance of the <see cref="RebuildManagerForm"/> class.
        /// </summary>
        /// <param name="containerName">The display name of the container being rebuilt.</param>
        /// <param name="audioItems">A list of <see cref="AudioInfo"/> values representing the original sub-sounds.</param>
        /// <param name="sharedCoreSystem">The shared FMOD Core System instance for audio analysis.</param>
        /// <param name="syncLock">The lock object for synchronizing FMOD API calls.</param>
        public RebuildManagerForm(string containerName, List<AudioInfo> audioItems, FMOD.System sharedCoreSystem, object syncLock)
        {
            _containerName = containerName;
            _sourceList = audioItems ?? new List<AudioInfo>();
            _formatProfile = RebuildFormatProfile.Create(_sourceList);
            _isCeltVersionInconclusive = _formatProfile.Kind == RebuildFormatKind.Fsb5Celt
                && _sourceList.Exists(a => !a.CeltLibVersionConclusive);
            ResultOptions = new RebuildOptions();
            ResultBatchItems = new List<BatchItem>();

            _cts = new CancellationTokenSource();
            _coreSystem = sharedCoreSystem;
            _fmodLock = syncLock;

            InitializeComponent();

            this.Load += RebuildManagerForm_Load;

            // The Cancel button and the Esc key both close the dialog, and both mean the user has already decided to
            // throw the configuration away, so the close guard must not ask a second time.
            btnCancel.Click += BtnCancel_Click;

            this.Text = "Rebuild Manager";
            lblTarget.Text = $"Target: {_containerName}";
            lblStatus.Text = "[LOADING] Loading items...";

            ApplyWarningLabelCaps();
            ApplyAccessibility();

            InitializeGrid();
            PopulateFormatComboBox();
            UpdateWarningPanels();
            ApplyMinimumSize();
        }

        #endregion
        #region Warning Label Sizing
        /// <summary>
        /// Clips the warning lines to a wrap width measured at the control's current DPI instead of the fixed
        /// device-pixel cap that the font-based auto scaling leaves untouched.
        /// </summary>
        private void ApplyWarningLabelCaps()
        {
            Size wrapLimit = new Size(this.LogicalToDeviceUnits(WARNING_TEXT_MAX_WIDTH), 0);
            lblWarningLongText.MaximumSize = wrapLimit;
            lblWarningShortText.MaximumSize = wrapLimit;
            lblWarningLoopText.MaximumSize = wrapLimit;
        }

        #endregion
        #region DPI & Layout Scaling
        /// <summary>
        /// Re-applies the DPI-dependent sizes after the window moves to a monitor with a different scale factor.
        /// </summary>
        /// <param name="e">The DPI change event data.</param>
        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            ApplyWarningLabelCaps();
            ApplyColumnWidths();
            ApplyMinimumSize();
        }

        /// <summary>
        /// Scales the window's minimum size for the current DPI.
        /// </summary>
        /// <remarks>
        /// <see cref="System.Windows.Forms.Form.MinimumSize"/> is a device-pixel value that
        /// <c>AutoScaleMode.Font</c> never scales, so at 150% the floor stayed at its 96-DPI size and the window could
        /// be shrunk until the grid collapsed to nothing. The logical floor is kept here and converted on every DPI
        /// change.
        /// </remarks>
        private void ApplyMinimumSize()
        {
            this.MinimumSize = new Size(
                this.LogicalToDeviceUnits(MIN_WINDOW_WIDTH),
                this.LogicalToDeviceUnits(MIN_WINDOW_HEIGHT));
        }

        #endregion
        #region Accessibility Metadata
        /// <summary>
        /// Gives the main controls the names and descriptions assistive technology reads out.
        /// </summary>
        private void ApplyAccessibility()
        {
            this.AccessibleName = "Rebuild Manager";
            this.AccessibleDescription = "Configure audio file replacements and the target encoding format before rebuilding the FSB.";

            dgvItems.AccessibleName = "Replacement list";
            dgvItems.AccessibleDescription = "One row per sub-sound, showing the internal name, the original format and length, the replacement file and its state.";

            btnAutoMatch.AccessibleName = "Auto-match from folder";
            btnAutoMatch.AccessibleDescription = "Scans a selected folder and applies matching replacement files to the list.";
            btnClearAll.AccessibleName = "Clear all replacements";
            btnClearAll.AccessibleDescription = "Resets every row to the original audio file.";
            btnStart.AccessibleName = "Start build";
            btnStart.AccessibleDescription = "Validates the configured replacements and starts the rebuild.";
            btnCancel.AccessibleName = "Cancel";
            btnCancel.AccessibleDescription = "Closes the dialog without rebuilding.";

            cmbFormat.AccessibleName = _formatProfile.CanSelectFormat ? "Target format" : "Source format";
            cmbFormat.AccessibleDescription = _formatProfile.CanSelectFormat
                ? "Encoding format used for the rebuilt FSB."
                : "The original codec is preserved and the format selector is read-only.";

            lblStatus.AccessibleName = "Status";
            lblStatus.AccessibleDescription = "Current operation and its progress.";
        }

        #endregion
        #region Load & Teardown
        /// <summary>
        /// Handles the Load event of the RebuildManagerForm control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private async void RebuildManagerForm_Load(object sender, EventArgs e)
        {
            // The token source is captured once for the whole handler: the field may be touched by Dispose while a
            // continuation is pending, so every continuation reads the local instead.
            CancellationTokenSource cts = _cts;
            if (cts == null)
            {
                return;
            }

            try
            {
                // Asynchronously populate the grid with audio data when the form loads.
                await PopulateDataAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                // This exception is expected if the form is closed while loading, so it can be safely ignored.
            }
        }

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // Signal cancellation to any running asynchronous tasks. The source itself is deliberately left
                // alive: a continuation of an in-flight handler still reads its token, and disposing or nulling it
                // here turned a clean cancellation into a NullReferenceException out of an async void handler.
                // Nothing here reads the source's WaitHandle, so no unmanaged handle is ever created and the
                // instance can be left to the garbage collector once the continuations are gone.
                if (_cts != null)
                {
                    _cts.Cancel();
                }

                // Explicitly clear DataGridView resources to prevent memory leaks.
                // The DataGridView maintains strong references to its rows, preventing Garbage Collection
                // even after the form is closed. Clearing them manually resolves the RAM accumulation issue.
                if (dgvItems != null)
                {
                    dgvItems.DataSource = null;
                    dgvItems.Rows.Clear();
                    dgvItems.Columns.Clear();
                }

                // In-flight row updates may still complete after this; dropping their version entries also drops
                // the last references to the rows that just left the grid.
                _rowStateVersions.Clear();

                if (components != null)
                {
                    components.Dispose();
                }
            }
            base.Dispose(disposing);
        }

        #endregion
        #region Close Guard
        /// <summary>
        /// Confirms the discard of a configured replacement list before the dialog closes.
        /// </summary>
        /// <param name="e">The <see cref="FormClosingEventArgs"/> instance containing the event data.</param>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);

            if (e.Cancel || _buildStarted || _cancelRequested || _busy)
            {
                return;
            }

            if (!GridHasConfiguredReplacements())
            {
                return;
            }

            if (MessageBox.Show(MSG_DISCARD_CONFIRM, "Discard Replacements", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.No)
            {
                e.Cancel = true;
            }
        }

        /// <summary>
        /// Reports whether the grid currently holds a row that is not left at the original audio.
        /// </summary>
        /// <returns><c>true</c> when at least one replacement has been configured.</returns>
        private bool GridHasConfiguredReplacements()
        {
            if (dgvItems == null || dgvItems.IsDisposed)
            {
                return false;
            }

            foreach (DataGridViewRow row in dgvItems.Rows)
            {
                // A row that has not been populated yet has no state cell value, which is not a configuration.
                string state = row.Cells[COL_STATE].Value?.ToString();
                if (!string.IsNullOrEmpty(state) && state != "[ORG]")
                {
                    return true;
                }
            }

            return false;
        }

        #endregion
        #region Replacement Grid Construction
        /// <summary>
        /// Configures the structure and properties of the DataGridView control.
        /// </summary>
        private void InitializeGrid()
        {
            // Columns declared by the designer belong to the form and are not touched here; only a grid that the
            // designer left empty is filled with the code-declared columns below.
            if (dgvItems.Columns.Count > 0)
            {
                ApplyColumnWidths();
                return;
            }

            int buttonWidth = this.LogicalToDeviceUnits(COL_WIDTH_BUTTON);

            // The auto-match scan snapshots row indices and resolves them after an await. The unbound text columns
            // default to SortMode.Automatic, so a header click during the scan reordered the rows and the replacement
            // was applied to the wrong sub-sound. The grid is not sortable for that reason; it is ordered by IDX.
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = COL_IDX,
                HeaderText = "IDX",
                Width = this.LogicalToDeviceUnits(COL_WIDTH_IDX),
                ReadOnly = true,
                Frozen = true,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = COL_INTERNAL_NAME,
                HeaderText = "Internal Name",
                Width = this.LogicalToDeviceUnits(COL_WIDTH_INTERNAL_NAME),
                ReadOnly = true,
                Frozen = true,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = COL_ORIGINAL_INFO,
                HeaderText = "Original Info",
                Width = this.LogicalToDeviceUnits(COL_WIDTH_ORIGINAL_INFO),
                ReadOnly = true,
                Frozen = true,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = COL_REPLACEMENT_PATH,
                HeaderText = "Replacement File (Path)",
                ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            dgvItems.Columns.Add(new DataGridViewButtonColumn
            {
                Name = COL_BTN_FIND,
                HeaderText = "Edit",
                Text = "...",
                UseColumnTextForButtonValue = true,
                Width = buttonWidth
            });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = COL_STATE,
                HeaderText = "State",
                Width = this.LogicalToDeviceUnits(COL_WIDTH_STATE),
                ReadOnly = true,
                DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter },
                SortMode = DataGridViewColumnSortMode.NotSortable
            });
            dgvItems.Columns.Add(new DataGridViewButtonColumn
            {
                Name = COL_BTN_RESET,
                HeaderText = "Reset",
                Text = "X",
                UseColumnTextForButtonValue = true,
                Width = buttonWidth,
                DefaultCellStyle = { ForeColor = Color.Red }
            });

            // The code-created path also needs the DPI pass: it is the branch actually taken (the designer declares no
            // columns), and ApplyColumnWidths is what raises ColumnHeadersHeight above the fixed 96-DPI value.
            ApplyColumnWidths();
        }

        /// <summary>
        /// Resizes the fixed grid columns for the current DPI.
        /// </summary>
        private void ApplyColumnWidths()
        {
            // AutoScaleMode.Font scales the controls declared by the designer but never a width assigned in code,
            // so at 150% the frozen columns stayed at their 96-DPI pixel size and clipped their text.
            SetColumnWidth(COL_IDX, COL_WIDTH_IDX);
            SetColumnWidth(COL_INTERNAL_NAME, COL_WIDTH_INTERNAL_NAME);
            SetColumnWidth(COL_ORIGINAL_INFO, COL_WIDTH_ORIGINAL_INFO);
            SetColumnWidth(COL_BTN_FIND, COL_WIDTH_BUTTON);
            SetColumnWidth(COL_STATE, COL_WIDTH_STATE);
            SetColumnWidth(COL_BTN_RESET, COL_WIDTH_BUTTON);

            // The designer value is a fixed 96-DPI pixel height, which clips the header text at 125% and above.
            dgvItems.ColumnHeadersHeight = this.LogicalToDeviceUnits(25);
        }

        /// <summary>
        /// Scales one grid column to the DPI of the form, leaving columns the designer did not declare untouched.
        /// </summary>
        /// <param name="columnName">Name of the column.</param>
        /// <param name="logicalWidth">Width in 96-DPI pixels.</param>
        private void SetColumnWidth(string columnName, int logicalWidth)
        {
            if (dgvItems.Columns[columnName] != null)
            {
                dgvItems.Columns[columnName].Width = this.LogicalToDeviceUnits(logicalWidth);
            }
        }

        #endregion
        #region Format Selector Population
        /// <summary>
        /// Populates the format selector from the source container profile. Legacy, CELT, IMA and GC-ADPCM sources
        /// show one fixed value and cannot be changed, and an unsupported source shows "Unavailable"; only the generic
        /// FSB5 path offers a target-format list.
        /// </summary>
        private void PopulateFormatComboBox()
        {
            cmbFormat.Items.Clear();

            // Enable custom drawing to display "PCM" instead of "USER" and to show preserved CELT/legacy values.
            cmbFormat.DrawMode = DrawMode.OwnerDrawFixed;
            cmbFormat.DrawItem += CmbFormat_DrawItem;
            cmbFormat.SelectedIndexChanged += CmbFormat_SelectedIndexChanged;

            if (_formatProfile.CanSelectFormat)
            {
                int defaultIndex = 0;
                foreach (SOUND_TYPE format in _formatProfile.AllowedFormats)
                {
                    cmbFormat.Items.Add(new FormatChoice(format, GetFormatDisplayName(format)));
                    if (format == _formatProfile.DefaultFormat)
                    {
                        defaultIndex = cmbFormat.Items.Count - 1;
                    }
                }

                cmbFormat.SelectedIndex = defaultIndex;
                cmbFormat.Enabled = true;
                grpEncoding.Text = "Encoding Options";
                lblFmt.Text = "Target:";
            }
            else
            {
                cmbFormat.Items.Add(new FormatChoice(
                    _formatProfile.DefaultFormat,
                    string.IsNullOrEmpty(_formatProfile.FixedFormatLabel) ? "Unavailable" : _formatProfile.FixedFormatLabel));
                cmbFormat.SelectedIndex = 0;
                cmbFormat.Enabled = false;
                grpEncoding.Text = _formatProfile.Kind == RebuildFormatKind.Legacy
                    ? "Encoding Options (preserved)"
                    : _formatProfile.Kind == RebuildFormatKind.Fsb5Celt
                        ? "Encoding Options (fixed)"
                        : _formatProfile.Kind == RebuildFormatKind.Fsb5GcAdpcm
                            ? "Encoding Options (fixed)"
                            : _formatProfile.Kind == RebuildFormatKind.Fsb5Ima
                                ? "Encoding Options (fixed)"
                                : "Encoding Options (unavailable)";
                lblFmt.Text = "Source:";
            }

            btnStart.Enabled = _formatProfile.CanRebuild;
            UpdateFormatInfo();
        }

        /// <summary>
        /// Returns the user-facing name of a selectable FSB5 target format.
        /// </summary>
        /// <param name="format">The FMOD sound type used by the rebuild pipeline.</param>
        /// <returns>The label shown in the format combo box.</returns>
        private static string GetFormatDisplayName(SOUND_TYPE format)
        {
            if (format == SOUND_TYPE.USER)
            {
                return "PCM";
            }

            if (format == SOUND_TYPE.VORBIS)
            {
                return "Vorbis";
            }

            if (format == SOUND_TYPE.FADPCM)
            {
                return "FADPCM";
            }

            if (format == SOUND_TYPE.OPUS)
            {
                return "Opus";
            }

            if (format == SOUND_TYPE.MPEG)
            {
                return "MPEG (same codec)";
            }

            return format.ToString();
        }

        #endregion
        #region Format Explanation Text
        /// <summary>
        /// Refreshes the format explanation for the current profile and selected target.
        /// </summary>
        private void UpdateFormatInfo()
        {
            if (_formatProfile.Kind == RebuildFormatKind.Legacy)
            {
                lblFormatInfo.ForeColor = SystemColors.ControlText;
                lblFormatInfo.Text = _formatProfile.SourceFormatLabel +
                    " is preserved. Legacy containers are patched in place, so the target format is not used.";
                return;
            }

            if (_formatProfile.Kind == RebuildFormatKind.Fsb5Celt)
            {
                lblFormatInfo.ForeColor = ColorTextWarningLoop;
                lblFormatInfo.Text = GetCeltFormatText();
                return;
            }

            if (_formatProfile.Kind == RebuildFormatKind.Fsb5Ima)
            {
                lblFormatInfo.ForeColor = SystemColors.ControlText;
                lblFormatInfo.Text = _formatProfile.SourceFormatLabel +
                    " is preserved. IMA ADPCM is re-encoded and spliced into the original data window.";
                return;
            }

            if (_formatProfile.Kind == RebuildFormatKind.Fsb5GcAdpcm)
            {
                lblFormatInfo.ForeColor = SystemColors.ControlText;
                lblFormatInfo.Text = _formatProfile.SourceFormatLabel +
                    " is preserved. GC-ADPCM is re-encoded and spliced into the original data window.";
                return;
            }

            if (_formatProfile.Kind == RebuildFormatKind.Unsupported)
            {
                lblFormatInfo.ForeColor = ColorTextError;
                lblFormatInfo.Text = _formatProfile.Reason;
                return;
            }

            FormatChoice choice = cmbFormat.SelectedItem as FormatChoice;
            if (choice == null)
            {
                lblFormatInfo.ForeColor = SystemColors.ControlText;
                lblFormatInfo.Text = "Source: " + _formatProfile.SourceFormatLabel + ".";
                return;
            }

            lblFormatInfo.ForeColor = SystemColors.ControlText;
            if (choice.Format == SOUND_TYPE.VORBIS)
            {
                lblFormatInfo.Text = "Source: " + _formatProfile.SourceFormatLabel +
                    ". Target: Vorbis. Quality is fitted automatically. (Recommended)";
            }
            else if (choice.Format == SOUND_TYPE.FADPCM)
            {
                lblFormatInfo.Text = "Source: " + _formatProfile.SourceFormatLabel +
                    ". Target: FADPCM. Fast fixed-quality encoding; size and quality differ from Vorbis.";
            }
            else if (choice.Format == SOUND_TYPE.OPUS)
            {
                lblFormatInfo.Text = "Source: " + _formatProfile.SourceFormatLabel +
                    ". Target: Opus. Fixed-quality encoding; size and quality differ from Vorbis.";
            }
            else if (choice.Format == SOUND_TYPE.MPEG)
            {
                lblFormatInfo.Text = "Source: " + _formatProfile.SourceFormatLabel +
                    ". Target: MPEG (same codec). The replacement is re-encoded with LAME and spliced in place.";
            }
            else
            {
                lblFormatInfo.Text = "Source: " + _formatProfile.SourceFormatLabel +
                    ". Target: PCM. WARNING: the rebuilt file will be much larger.";
            }
        }

        /// <summary>
        /// Builds the format-panel explanation for an FSB5 CELT source, including the detected revision or the
        /// notice that Start will ask the user to choose 0.6.1 or 0.11.0 when the probe was inconclusive.
        /// </summary>
        private string GetCeltFormatText()
        {
            if (_isCeltVersionInconclusive)
            {
                return "CELT source: libcelt revision could not be confirmed; Start will ask 0.6.1/0.11.0.";
            }

            string revision = _sourceList[0].CeltLibVersion == 0x80000009 ? "0.6.1" : "0.11.0";
            return "CELT source (libcelt " + revision + "): source codec kept; target format does not apply.";
        }

        #endregion
        #endregion
    }
}