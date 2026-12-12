/**
 * @file SettingsForm.cs
 * @brief Application settings dialog: the temporary folder and the duplicate-file policy.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One dialog collects the settings a user can change between runs. Each topic sits in its own group box so a
 * later addition only needs another box. Confirming validates the temporary folder, then saves the duplicate
 * policy to disk, then applies the folder; a rejected folder keeps the dialog open and shows the reason in a
 * modal message box, but the duplicate policy saved just before it is not rolled back.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-13
 */

using System;
using System.Drawing;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Edits the persisted application settings.
    /// </summary>
    internal sealed class SettingsForm : Form
    {
        #region Settings Fields
        /// <summary>Entry field for the temporary folder path.</summary>
        private readonly TextBox _pathBox;

        /// <summary>Inline reason shown when the folder picker or the apply step fails.</summary>
        private readonly Label _errorLabel;

        /// <summary>Duplicate policy selection.</summary>
        private readonly ComboBox _duplicateBox;

        /// <summary>Group that holds the temporary folder setting.</summary>
        private readonly GroupBox _tempGroup;

        /// <summary>Group that holds the duplicate policy setting.</summary>
        private readonly GroupBox _duplicateGroup;

        /// <summary>Confirms and saves the settings.</summary>
        private readonly Button _okButton;

        /// <summary>Closes without saving.</summary>
        private readonly Button _cancelButton;

        #endregion
        #region Dialog Construction
        /// <summary>
        /// Initializes the dialog and fills it with the current settings.
        /// </summary>
        public SettingsForm()
        {
            Text = "Settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Icon = LoadApplicationIcon();

            _tempGroup = new GroupBox
            {
                Text = "Temporary Folder",
                Location = new Point(12, 12),
                Size = new Size(576, 100)
            };
            Controls.Add(_tempGroup);

            Label caption = new Label
            {
                Text = "Folder:",
                Location = new Point(16, 22),
                AutoSize = true
            };
            _tempGroup.Controls.Add(caption);

            _pathBox = new TextBox
            {
                Location = new Point(72, 19),
                Width = 392
            };
            _pathBox.Text = AppSettings.HasCustomTempFolder
                ? AppSettings.TempFolder
                : AppSettings.DefaultTempFolder;
            _tempGroup.Controls.Add(_pathBox);

            Button browseButton = new Button
            {
                Text = "Browse...",
                Location = new Point(472, 18),
                Width = 88
            };
            browseButton.Click += OnBrowseClick;
            _tempGroup.Controls.Add(browseButton);

            // The sentences sit in separate paragraphs, so the chosen-folder note and the default-folder
            // explanation never read as one run-on paragraph. AutoSize keeps the group tight under the last line.
            Label hint = new Label
            {
                Text = "Change this folder to keep the temporary files created while working somewhere else.\n\n" +
                       "By default, they go to the Windows temp folder, and the encoder cache fsbankcl creates while rebuilding (files it keeps to reuse earlier encoding results) goes to Documents\\FMOD SoundBank Generator\\Cache.\n\n" +
                       "If you choose a folder, everything goes there instead.",
                Location = new Point(16, 47),
                AutoSize = true,
                MaximumSize = new Size(448, 0),
                Padding = new Padding(0, 0, 0, 2)
            };
            _tempGroup.Controls.Add(hint);
            _tempGroup.Height = hint.Top + hint.Height + 8;

            Button defaultButton = new Button
            {
                Text = "Default",
                Location = new Point(472, 45),
                Width = 88
            };
            defaultButton.Click += OnDefaultClick;
            _tempGroup.Controls.Add(defaultButton);

            _errorLabel = new Label
            {
                Location = new Point(16, _tempGroup.Bottom + 4),
                AutoSize = true,
                MaximumSize = new Size(544, 0),
                Visible = false,
                ForeColor = Color.DarkRed
            };
            Controls.Add(_errorLabel);

            _duplicateGroup = new GroupBox
            {
                Text = "Duplicate File Names",
                Location = new Point(12, _tempGroup.Bottom + 8),
                Size = new Size(576, 56)
            };
            Controls.Add(_duplicateGroup);

            Label duplicateCaption = new Label
            {
                Text = "When the output file already exists:",
                Location = new Point(16, 25),
                AutoSize = true
            };
            _duplicateGroup.Controls.Add(duplicateCaption);

            _duplicateBox = new ComboBox
            {
                Location = new Point(232, 21),
                Width = 328,
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            _duplicateBox.Items.AddRange(new object[]
            {
                "Rename automatically (add _1, _2)",
                "Overwrite the existing file",
                "Skip the item"
            });
            _duplicateBox.SelectedIndex = AppSettings.DuplicatePolicyIndex;
            _duplicateGroup.Controls.Add(_duplicateBox);

            _okButton = new Button
            {
                Text = "OK",
                Location = new Point(400, _duplicateGroup.Bottom + 12),
                Width = 84
            };
            _okButton.Click += OnOkClick;
            Controls.Add(_okButton);

            _cancelButton = new Button
            {
                Text = "Cancel",
                Location = new Point(492, _okButton.Top),
                Width = 86,
                DialogResult = DialogResult.Cancel
            };
            CancelButton = _cancelButton;
            Controls.Add(_cancelButton);

            ClientSize = new Size(600, _okButton.Bottom + 12);
        }

        #endregion
        #region Application Icon
        /// <summary>
        /// Returns the icon embedded in the executable so the dialog matches the main window.
        /// </summary>
        /// <returns>The application icon, or the default application icon when it cannot be read.</returns>
        private static Icon LoadApplicationIcon()
        {
            try
            {
                // The assembly location is this executable; Application.ExecutablePath would name a hosting
                // process when the dialog is created by a test host.
                string assemblyPath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                Icon icon = Icon.ExtractAssociatedIcon(assemblyPath);
                return icon ?? SystemIcons.Application;
            }
            catch (Exception)
            {
                return SystemIcons.Application;
            }
        }

        #endregion
        #region Folder Selection & Defaults
        /// <summary>
        /// Opens the folder picker, validates the choice, and reopens the picker until a usable folder is
        /// chosen or the user cancels. Cancelling keeps the value the field already held.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void OnBrowseClick(object sender, EventArgs e)
        {
            try
            {
                string previous = _pathBox.Text;
                string picked;

                while ((picked = FolderPicker.ShowDialog(Handle, "Select the temporary folder")) != null)
                {
                    string normalized;
                    string reason;
                    if (AppSettings.Validate(picked, out normalized, out reason))
                    {
                        _pathBox.Text = picked;
                        ClearError();
                        return;
                    }

                    ShowInvalidFolder(reason);
                }

                // The picker was cancelled: keep whatever value the field had before it opened.
                _pathBox.Text = previous;
            }
            catch (Exception ex)
            {
                ShowError("The folder picker could not be opened: " + ex.Message);
            }
        }

        /// <summary>
        /// Restores the historical default folder in the field.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void OnDefaultClick(object sender, EventArgs e)
        {
            _pathBox.Text = AppSettings.DefaultTempFolder;
            ClearError();
        }

        #endregion
        #region Confirmation & Persistence
        /// <summary>
        /// Validates the temporary folder, saves the duplicate policy and then applies the folder; the dialog closes
        /// only when the folder is accepted. The duplicate policy is already written to disk when the folder apply
        /// fails, so the dialog stays open with that policy persisted.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event data.</param>
        private void OnOkClick(object sender, EventArgs e)
        {
            string normalized;
            string reason;
            if (!AppSettings.Validate(_pathBox.Text, out normalized, out reason))
            {
                ClearError();
                ShowInvalidFolder(reason);
                _pathBox.Focus();
                _pathBox.SelectAll();
                return;
            }

            AppSettings.SaveDuplicatePolicy(GetSelectedDuplicatePolicy());

            string error;
            if (!AppSettings.TryApply(_pathBox.Text, out error))
            {
                ShowError(error);
                _pathBox.Focus();
                _pathBox.SelectAll();
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        #endregion
        #region Error Display
        /// <summary>
        /// Shows the standard modal rejection for a temporary folder.
        /// </summary>
        /// <param name="reason">The reason the folder cannot be used.</param>
        private void ShowInvalidFolder(string reason)
        {
            MessageBox.Show(
                this,
                "This folder cannot be used as the temporary folder.\n\n" + reason,
                "Invalid Folder",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }

        /// <summary>
        /// Shows an error below the folder group. The dialog grows only while the error is visible, so a
        /// successful apply never leaves an empty row under the group.
        /// </summary>
        /// <param name="message">The reason to show.</param>
        private void ShowError(string message)
        {
            _errorLabel.Text = message;
            if (_errorLabel.Visible)
            {
                return;
            }

            _errorLabel.Visible = true;
            _errorLabel.Top = _tempGroup.Bottom + 4;
            _duplicateGroup.Top = _errorLabel.Bottom + 4;
            _okButton.Top = _cancelButton.Top = _duplicateGroup.Bottom + 12;
            ClientSize = new Size(ClientSize.Width, _okButton.Bottom + 12);
        }

        /// <summary>
        /// Hides a previously shown reason and shrinks the dialog back to its compact layout.
        /// </summary>
        private void ClearError()
        {
            if (!_errorLabel.Visible)
            {
                _errorLabel.Text = string.Empty;
                return;
            }

            _errorLabel.Text = string.Empty;
            _errorLabel.Visible = false;
            _duplicateGroup.Top = _tempGroup.Bottom + 8;
            _okButton.Top = _cancelButton.Top = _duplicateGroup.Bottom + 12;
            ClientSize = new Size(ClientSize.Width, _okButton.Bottom + 12);
        }

        #endregion
        #region Duplicate Policy Selection
        /// <summary>
        /// Returns the policy name for the selected combo box item.
        /// </summary>
        /// <returns>The policy name: <c>rename</c>, <c>overwrite</c> or <c>skip</c>.</returns>
        private string GetSelectedDuplicatePolicy()
        {
            switch (_duplicateBox.SelectedIndex)
            {
                case 1:
                    return "overwrite";
                case 2:
                    return "skip";
                default:
                    return "rename";
            }
        }
        #endregion
    }
}
