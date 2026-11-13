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
 * replacement process. All file I/O and analysis operations are performed asynchronously to maintain
 * UI responsiveness.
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
 *  - Last Update: 2026-11-14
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
        private const string MSG_LONG_BODY = "Proceeding may cause unexpected behavior with game event timelines or looping, as these often rely on the original audio's duration. Stability is not guaranteed.";
        private const string MSG_SHORT_BODY = "NOTE: The new audio is SHORTER. The remaining time might be filled with silence, which could affect looping behavior.";
        private const string MSG_LOOP_BODY = "This sound has loop points based on the original timeline.\nThe loop may behave unexpectedly if the new audio's length is different.";

        private const string OK_MSG_LONG = "OK: No items exceed their original duration.";
        private const string OK_MSG_SHORT = "OK: No items are shorter than their original.";
        private const string OK_MSG_LOOP = "OK: No potential looping issues detected based on duration changes.";

        private const string MSG_AUTO_MATCH_CONFIRM =
            "This will automatically search for replacement files in a selected folder.\n\n" +
            "It supports two modes:\n" +
            "1. Exact Match (e.g., Sound_1 -> Sound_1.wav)\n" +
            "2. Smart Match (e.g., Sound_1 -> Sound.wav)\n\n" +
            "No changes will be applied until you confirm the results.\n" +
            "Do you want to start scanning?";

        private const string MSG_BACKUP_WARNING =
            "Rebuilding the FSB file is an irreversible action. It is strongly recommended to back up the original file before proceeding.\n\n" +
            "Have you backed up your original files and wish to start the build?";

        // Supported audio extensions for auto-matching.
        private static readonly string[] SupportedExtensions = { ".wav", ".ogg", ".mp3", ".flac", ".aif", ".aiff", ".m4a" };

        // Regex to identify numbered suffixes (e.g., "_01") for smart matching.
        private const string REGEX_SUFFIX_PATTERN = @"_(\d+)$";

        // Core Logic Fields
        /// <summary>
        /// A list of the original audio information for the items being managed.
        /// </summary>
        private readonly List<AudioInfo> _sourceList;

        /// <summary>
        /// Whether every selected item belongs to an FSB5 CELT container, whose rebuild keeps CELT and ignores the
        /// target-format selector.
        /// </summary>
        private readonly bool _isFsb5CeltSource;

        /// <summary>
        /// Whether the FSB5 CELT revision probe could not confidently identify 0.6.1 vs 0.11.0.
        /// </summary>
        private readonly bool _isCeltVersionInconclusive;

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
            _sourceList = audioItems;
            _isFsb5CeltSource = audioItems != null && audioItems.Count > 0
                && audioItems.TrueForAll(a => a.Fsb5Codec == Utilities.Fsb5CodecCelt);
            _isCeltVersionInconclusive = _isFsb5CeltSource
                && audioItems.Exists(a => !a.CeltLibVersionConclusive);
            ResultOptions = new RebuildOptions();
            ResultBatchItems = new List<BatchItem>();

            _cts = new CancellationTokenSource();
            _coreSystem = sharedCoreSystem;
            _fmodLock = syncLock;

            InitializeComponent();

            this.Load += RebuildManagerForm_Load;

            this.Text = "Rebuild Manager";
            lblTarget.Text = $"Target: {_containerName}";

            InitializeGrid();
            PopulateFormatComboBox();
            UpdateWarningPanels();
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
            try
            {
                // Asynchronously populate the grid with audio data when the form loads.
                await PopulateDataAsync(_cts.Token);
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
                // Signal cancellation to any running asynchronous tasks.
                if (_cts != null)
                {
                    _cts.Cancel();
                    _cts.Dispose();
                    _cts = null;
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

                if (components != null)
                {
                    components.Dispose();
                }
            }
            base.Dispose(disposing);
        }

        #endregion
        #region Replacement Grid Construction
        /// <summary>
        /// Configures the structure and properties of the DataGridView control.
        /// </summary>
        private void InitializeGrid()
        {
            dgvItems.Columns.Clear();

            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = COL_IDX,
                HeaderText = "IDX",
                Width = 40,
                ReadOnly = true,
                Frozen = true
            });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = COL_INTERNAL_NAME,
                HeaderText = "Internal Name",
                Width = 150,
                ReadOnly = true,
                Frozen = true
            });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = COL_ORIGINAL_INFO,
                HeaderText = "Original Info",
                Width = 130,
                ReadOnly = true,
                Frozen = true
            });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = COL_REPLACEMENT_PATH,
                HeaderText = "Replacement File (Path)",
                ReadOnly = true,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill
            });
            dgvItems.Columns.Add(new DataGridViewButtonColumn
            {
                Name = COL_BTN_FIND,
                HeaderText = "Edit",
                Text = "...",
                UseColumnTextForButtonValue = true,
                Width = 40
            });
            dgvItems.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = COL_STATE,
                HeaderText = "State",
                Width = 60,
                ReadOnly = true,
                DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleCenter }
            });
            dgvItems.Columns.Add(new DataGridViewButtonColumn
            {
                Name = COL_BTN_RESET,
                HeaderText = "Reset",
                Text = "X",
                UseColumnTextForButtonValue = true,
                Width = 40,
                DefaultCellStyle = { ForeColor = Color.Red }
            });
        }

        #endregion
        #region Format Selector Population
        /// <summary>
        /// Populates the format selection ComboBox with supported FMOD sound types.
        /// </summary>
        private void PopulateFormatComboBox()
        {
            cmbFormat.Items.Add(SOUND_TYPE.VORBIS);
            cmbFormat.Items.Add(SOUND_TYPE.FADPCM);
            cmbFormat.Items.Add(SOUND_TYPE.USER); // Represents uncompressed PCM.
            cmbFormat.SelectedIndex = 0;

            // Enable custom drawing to display "PCM" instead of "USER".
            cmbFormat.DrawMode = DrawMode.OwnerDrawFixed;
            cmbFormat.DrawItem += CmbFormat_DrawItem;
            cmbFormat.SelectedIndexChanged += CmbFormat_SelectedIndexChanged;

            // FSB5 CELT is rebuilt by splicing the source codec; fsbankcl cannot encode it, so make the fixed
            // codec explicit instead of letting the user believe Vorbis/FADPCM/PCM will be written.
            if (_isFsb5CeltSource)
            {
                cmbFormat.Enabled = false;
                lblFormatInfo.ForeColor = ColorTextWarningLoop;
                lblFormatInfo.Text = GetCeltFormatText();
                return;
            }

            // Trigger the event handler to set the initial info label text.
            CmbFormat_SelectedIndexChanged(null, null);
        }

        #endregion
        #region Format Explanation Text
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