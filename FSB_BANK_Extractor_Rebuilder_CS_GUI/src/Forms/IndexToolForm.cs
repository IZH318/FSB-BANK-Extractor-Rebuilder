/**
 * @file IndexToolForm.cs
 * @brief Provides a dialog for users to jump to or select audio files by their index.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This form allows users to input a single index number to jump to a specific sub-sound
 * or a range/list of indices (e.g., "10-20, 35") to select multiple items at once.
 * The form's logic dynamically adjusts UI options based on the input format.
 *
 * Key Features:
 *  - Single Index Input: Supports numeric input for "Jump to Index" functionality.
 *  - Range and List Input: Supports range ("5-10") and list ("15, 20") formats for "Select Indices" functionality.
 *  - Dynamic UI Logic: Automatically disables the "Jump" option when a multi-selection format is detected.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Last Update: 2025-12-15
 */

using System;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// A dialog form that allows users to select audio files by index.
    /// </summary>
    public partial class IndexToolForm : Form
    {
        #region 1. Constants

        // Defines the caption for the empty input validation message box.
        private const string MSG_EMPTY_INPUT_CAPTION = "Empty Input";

        // Defines the text for the empty input validation message box.
        private const string MSG_EMPTY_INPUT_TEXT = "Please enter a value.";

        #endregion

        #region 2. Public Properties

        /// <summary>
        /// Gets the user-provided input string from the text box.
        /// </summary>
        /// <value>
        /// The string containing the index or range of indices to be processed.
        /// </value>
        public string InputString { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the user selected the "Jump to Index" mode.
        /// </summary>
        /// <value>
        /// <c>true</c> if the jump mode is selected; otherwise, <c>false</c> if select mode is chosen.
        /// </value>
        public bool IsJumpMode { get; private set; }

        #endregion

        #region 3. Initialization

        /// <summary>
        /// Initializes a new instance of the <see cref="IndexToolForm"/> class.
        /// </summary>
        public IndexToolForm()
        {
            InitializeComponent();
        }

        #endregion

        #region 4. UI Event Handlers

        /// <summary>
        /// Handles the Load event of the IndexToolForm control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void IndexToolForm_Load(object sender, EventArgs e)
        {
            // Set the initial focus to the input text box for immediate user input.
            txtInput.Focus();
        }

        /// <summary>
        /// Handles the TextChanged event of the txtInput control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void txtInput_TextChanged(object sender, EventArgs e)
        {
            // Retrieve the current text from the input box.
            string text = txtInput.Text;

            // Check if the input suggests a multi-selection or range format (e.g., contains "," or "-").
            bool isMultiRange = text.Contains(",") || text.Contains("-");

            // The 'Jump to Index' option is only available for single, numeric inputs.
            // Disable it if the format indicates a range or list.
            rdoJump.Enabled = !isMultiRange;

            // If the jump option becomes disabled, automatically switch to the select option
            // to provide a more intuitive user experience.
            if (isMultiRange)
            {
                rdoSelect.Checked = true;
            }
        }

        /// <summary>
        /// Handles the Click event of the btnOk control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void btnOk_Click(object sender, EventArgs e)
        {
            // Validate that the input text box is not empty before proceeding.
            if (string.IsNullOrWhiteSpace(txtInput.Text))
            {
                MessageBox.Show(MSG_EMPTY_INPUT_TEXT, MSG_EMPTY_INPUT_CAPTION, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Store the user's input and selected mode in public properties for the calling form to access.
            InputString = txtInput.Text;
            IsJumpMode = rdoJump.Checked;

            // Set the dialog result to OK, which indicates successful completion to the main form.
            this.DialogResult = DialogResult.OK;
            this.Close();
        }

        #endregion
    }
}