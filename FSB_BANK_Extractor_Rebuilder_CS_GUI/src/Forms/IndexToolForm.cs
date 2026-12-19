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
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-03
 */

using System;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Represents a dialog form that allows users to select audio files by index.
    /// </summary>
    public partial class IndexToolForm : Form
    {
        #region 1. Constants

        // Validation messages displayed to the user.
        private const string MSG_EMPTY_INPUT_CAPTION = "Empty Input";
        private const string MSG_EMPTY_INPUT_TEXT = "Please enter a value.";
        private const string MSG_INVALID_INPUT_CAPTION = "Invalid Input";
        private const string MSG_INVALID_INPUT_TEXT = "Use only numbers and ranges, such as: 1, 3, 5-10";

        // Input format separators used to detect ranges or lists.
        private const string SEPARATOR_COMMA = ",";
        private const string SEPARATOR_RANGE = "-";

        #endregion

        #region 2. Public Properties & Private State

        /// <summary>
        /// Gets the user-provided input string from the text box.
        /// </summary>
        /// <value>
        /// The string containing the index or range of indices to be processed.
        /// </value>
        public string InputString { get; private set; }

        /// <summary>
        /// Gets a value indicating whether the "Jump to Index" mode was active when the dialog was accepted.
        /// </summary>
        /// <value>
        /// <c>true</c> when the jump radio button is checked; otherwise, <c>false</c> for the "Select Range" mode.
        /// </value>
        /// <remarks>
        /// The value is read from <c>rdoJump</c> in btnOk_Click and is not necessarily a user choice: on a comma or
        /// dash the text handler checks rdoSelect itself, and it checks rdoJump again once the input is a single
        /// index (see <see cref="txtInput_TextChanged"/> and <see cref="btnOk_Click"/>).
        /// </remarks>
        public bool IsJumpMode { get; private set; }

        /// <summary>
        /// Whether the current Select mode was chosen automatically for a range input. When the input becomes a
        /// single index again the mode returns to Jump; a Select choice made while this flag was already clear is
        /// left alone.
        /// </summary>
        private bool _autoSwitchedToSelect;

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
            // Set the initial focus to the input text box to allow immediate typing.
            txtInput.Focus();
        }

        /// <summary>
        /// Handles the TextChanged event of the txtInput control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void txtInput_TextChanged(object sender, EventArgs e)
        {
            string text = txtInput.Text;

            // Determine if the input represents a multi-selection or range (e.g., contains "," or "-").
            bool isMultiRange = text.Contains(SEPARATOR_COMMA) || text.Contains(SEPARATOR_RANGE);

            // Disable the 'Jump to Index' option if the input format suggests a range or list,
            // as jumping is strictly for single numeric indices.
            rdoJump.Enabled = !isMultiRange;

            // A range or list input switches to the 'Select' mode automatically, and a single index switches back to
            // 'Jump' while the automatic switch is still recorded in _autoSwitchedToSelect; a Select the user picked
            // while that flag was already clear is kept.
            if (isMultiRange)
            {
                if (!rdoSelect.Checked)
                {
                    rdoSelect.Checked = true;
                    _autoSwitchedToSelect = true;
                }
            }
            else if (_autoSwitchedToSelect)
            {
                // The input is a single index again: Select was only switched on by the range input, so the mode
                // returns to Jump.
                _autoSwitchedToSelect = false;
                if (!rdoJump.Checked)
                {
                    rdoJump.Checked = true;
                }
            }
        }

        /// <summary>
        /// Handles the Click event of the btnOk control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void btnOk_Click(object sender, EventArgs e)
        {
            string input = txtInput.Text.Trim();

            // Validate the user input to ensure a value is provided before processing.
            if (input.Length == 0)
            {
                MessageBox.Show(MSG_EMPTY_INPUT_TEXT, MSG_EMPTY_INPUT_CAPTION, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // The parent parses the text after the dialog closes. Validating the shape here keeps a typo from
            // closing the dialog and then failing with a second modal after the user has lost the input.
            if (!IsValidIndexText(input))
            {
                MessageBox.Show(MSG_INVALID_INPUT_TEXT, MSG_INVALID_INPUT_CAPTION, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtInput.Focus();
                return;
            }

            // Capture the valid input and the selected operation mode for the parent form.
            InputString = input;
            IsJumpMode = rdoJump.Checked;

            // Signal successful completion to the caller and close the dialog.
            this.DialogResult = DialogResult.OK;
            this.Close();
        }

        /// <summary>
        /// Reports whether the text has the comma-separated number/range shape the parent parser expects. Only that
        /// syntax is checked; the <c>MaxIndexSelectionCount</c> expansion limit the parent parser applies as well
        /// is not, so input such as <c>1-200000</c> passes here and is rejected by the parent only after this
        /// dialog has already closed.
        /// </summary>
        /// <param name="text">Trimmed input text.</param>
        /// <returns><c>true</c> when every comma-separated part is a number or a number range, whatever number of indices it expands to.</returns>
        private static bool IsValidIndexText(string text)
        {
            string[] parts = text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                return false;
            }

            foreach (string part in parts)
            {
                string value = part.Trim();
                if (value.Length == 0)
                {
                    continue;
                }

                if (value.Contains(SEPARATOR_RANGE))
                {
                    string[] range = value.Split('-');
                    if (range.Length != 2
                        || !int.TryParse(range[0], out _)
                        || !int.TryParse(range[1], out _))
                    {
                        return false;
                    }
                }
                else if (!int.TryParse(value, out _))
                {
                    return false;
                }
            }

            return true;
        }

        #endregion
    }
}