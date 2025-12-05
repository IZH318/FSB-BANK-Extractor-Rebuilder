/**
* @file RebuildOptionsForm.cs
* @brief A modal dialog for configuring FMOD sound rebuild options.
* @author (Github) IZH318 (https://github.com/IZH318)
*
* @details
* This form is presented to the user during the sound rebuilding process.
* Its primary role is to gather the desired encoding format for the new audio data.
* It separates the UI logic from the data by using the 'RebuildOptions' class.
*
* Key Features:
*  - Displays original and replacement sound names for context.
*  - Allows selection of the target FMOD encoding format (Vorbis, FADPCM, PCM).
*  - Provides a user-friendly display for technical enum values (e.g., SOUND_TYPE.USER is shown as "PCM").
*  - Passes the selected options back to the main form via a dedicated data class.
*/
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using FMOD; // Add FMOD namespace

namespace FSB_BANK_Extractor_CS_GUI
{
    /// <summary>
    /// GUI form for setting FMOD sound rebuild options.
    /// </summary>
    public partial class RebuildOptionsForm : Form
    {
        public RebuildOptions Options { get; private set; }
        private readonly FSB_BANK_Extractor_CS_GUI.AudioInfo _originalAudio;
        private readonly string _replacementAudioPath;

        public RebuildOptionsForm(FSB_BANK_Extractor_CS_GUI.AudioInfo originalAudio, string replacementAudioPath)
        {
            _originalAudio = originalAudio;
            _replacementAudioPath = replacementAudioPath;
            Options = new RebuildOptions();

            // This method is defined in the RebuildOptionsForm.Designer.cs file and
            // initializes all controls on the form.
            InitializeComponent();

            PopulateControls();
        }

        /// <summary>
        /// Initializes the form's controls with relevant data.
        /// </summary>
        private void PopulateControls()
        {
            // --- Context Information ---
            // Display file names to ensure the user knows what they are modifying.
            lblOriginalSoundName.Text = $"Original Sound: {_originalAudio.Name}";
            lblReplacementSoundName.Text = $"Replacement Sound: {Path.GetFileName(_replacementAudioPath)}";

            // --- Encoding Format Setup ---
            // Add the most relevant encoding options for the user to choose from.
            comboFormat.Items.Add(SOUND_TYPE.VORBIS); // Most common and flexible choice, set as default.
            comboFormat.Items.Add(SOUND_TYPE.FADPCM); // A common, low-cost ADPCM format.
            comboFormat.Items.Add(SOUND_TYPE.USER);   // This enum value is used to represent uncompressed PCM data.

            // To improve user experience, we'll custom-draw the ComboBox items.
            // This allows us to display "PCM" instead of the less intuitive "USER".
            comboFormat.DrawMode = DrawMode.OwnerDrawFixed;
            comboFormat.DrawItem += (sender, e) =>
            {
                e.DrawBackground();
                if (e.Index >= 0)
                {
                    SOUND_TYPE type = (SOUND_TYPE)comboFormat.Items[e.Index];
                    string text = type.ToString();
                    if (type == SOUND_TYPE.USER)
                    {
                        text = "PCM"; // Display SOUND_TYPE.USER as "PCM".
                    }
                    e.Graphics.DrawString(text, e.Font, new SolidBrush(e.ForeColor), e.Bounds);
                }
                e.DrawFocusRectangle();
            };

            // Set the default selection to VORBIS for user convenience.
            comboFormat.SelectedItem = SOUND_TYPE.VORBIS;
        }

        /// <summary>
        /// Handles the click event for the Rebuild button.
        /// </summary>
        private void btnRebuild_Click(object sender, EventArgs e)
        {
            // --- Finalize Options ---
            // Save the user's selection into the public Options object.
            Options.EncodingFormat = (SOUND_TYPE)comboFormat.SelectedItem;

            // The actual Quality value for lossy formats is determined later by a binary search algorithm
            // in the main form to match the original file size.
            // However, for formats without quality scaling (like PCM), we need a default.
            // Setting it to 100 serves as a safe default for those cases.
            Options.Quality = 100;

            this.DialogResult = DialogResult.OK;
            this.Close();
        }

        /// <summary>
        /// Handles the click event for the Cancel button.
        /// </summary>
        private void btnCancel_Click(object sender, EventArgs e)
        {
            this.DialogResult = DialogResult.Cancel;
            this.Close();
        }
    }

    /// <summary>
    /// A simple data class to hold the user's selected rebuild options.
    /// </summary>
    public class RebuildOptions
    {
        public SOUND_TYPE EncodingFormat { get; set; }
        public int Quality { get; set; } // Represents quality from 1-100.
    }
}