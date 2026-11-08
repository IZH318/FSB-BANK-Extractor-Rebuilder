/**
 * @file FsbPasswordForm.cs
 * @brief Small dialog that asks for the keyword of a password-protected FSB container.
 *
 * @details
 * FSB containers may be encrypted with a keyword, which hides even the signature. When such a file is encountered the
 * parser asks for the keyword once per session through this dialog and keeps it in
 * <see cref="FSB_BANK_Extractor_Rebuilder_CS_GUI.Utilities.FsbPassword"/>.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-09
 */

using System;
using System.Drawing;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Dialog that collects the decryption keyword of one container.
    /// </summary>
    internal sealed class FsbPasswordForm : Form
    {
        private readonly TextBox _passwordBox;

        /// <summary>
        /// Gets the password the user entered, or <c>null</c> when the dialog was cancelled.
        /// </summary>
        public string Password { get; private set; }

        /// <summary>
        /// Initializes the dialog for the given container.
        /// </summary>
        /// <param name="fileName">File name shown to the user, so the right keyword can be chosen.</param>
        public FsbPasswordForm(string fileName)
        {
            Text = "Encrypted FSB container";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(420, 120);

            var label = new Label
            {
                Text = "'" + (fileName ?? string.Empty) + "' is password protected.\nEnter the keyword used for this container:",
                AutoSize = false,
                Location = new Point(12, 12),
                Size = new Size(396, 40)
            };

            _passwordBox = new TextBox
            {
                Location = new Point(12, 56),
                Size = new Size(396, 23),
                UseSystemPasswordChar = false
            };

            var okButton = new Button
            {
                Text = "OK",
                DialogResult = DialogResult.OK,
                Location = new Point(252, 88),
                Size = new Size(75, 23)
            };

            var cancelButton = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Location = new Point(333, 88),
                Size = new Size(75, 23)
            };

            okButton.Click += (sender, args) => { Password = _passwordBox.Text; };
            AcceptButton = okButton;
            CancelButton = cancelButton;

            Controls.Add(label);
            Controls.Add(_passwordBox);
            Controls.Add(okButton);
            Controls.Add(cancelButton);
        }
    }
}
