namespace FSB_BANK_Extractor_CS_GUI
{
    partial class RebuildOptionsForm
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.lblOriginalSoundName = new System.Windows.Forms.Label();
            this.lblReplacementSoundName = new System.Windows.Forms.Label();
            this.grpEncodingOptions = new System.Windows.Forms.GroupBox();
            this.lblQualityValue = new System.Windows.Forms.Label();
            this.trackQuality = new System.Windows.Forms.TrackBar();
            this.comboFormat = new System.Windows.Forms.ComboBox();
            this.lblQuality = new System.Windows.Forms.Label();
            this.lblFormat = new System.Windows.Forms.Label();
            this.btnRebuild = new System.Windows.Forms.Button();
            this.btnCancel = new System.Windows.Forms.Button();
            this.lblInfo = new System.Windows.Forms.Label();
            this.grpEncodingOptions.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.trackQuality)).BeginInit();
            this.SuspendLayout();
            // 
            // lblOriginalSoundName
            // 
            this.lblOriginalSoundName.AutoSize = true;
            this.lblOriginalSoundName.Location = new System.Drawing.Point(12, 9);
            this.lblOriginalSoundName.Name = "lblOriginalSoundName";
            this.lblOriginalSoundName.Size = new System.Drawing.Size(123, 12);
            this.lblOriginalSoundName.TabIndex = 0;
            this.lblOriginalSoundName.Text = "Original Sound: ...";
            // 
            // lblReplacementSoundName
            // 
            this.lblReplacementSoundName.AutoSize = true;
            this.lblReplacementSoundName.Location = new System.Drawing.Point(12, 31);
            this.lblReplacementSoundName.Name = "lblReplacementSoundName";
            this.lblReplacementSoundName.Size = new System.Drawing.Size(155, 12);
            this.lblReplacementSoundName.TabIndex = 1;
            this.lblReplacementSoundName.Text = "Replacement Sound: ...";
            // 
            // grpEncodingOptions
            // 
            this.grpEncodingOptions.Controls.Add(this.lblQualityValue);
            this.grpEncodingOptions.Controls.Add(this.trackQuality);
            this.grpEncodingOptions.Controls.Add(this.comboFormat);
            this.grpEncodingOptions.Controls.Add(this.lblQuality);
            this.grpEncodingOptions.Controls.Add(this.lblFormat);
            this.grpEncodingOptions.Location = new System.Drawing.Point(14, 60);
            this.grpEncodingOptions.Name = "grpEncodingOptions";
            this.grpEncodingOptions.Size = new System.Drawing.Size(358, 98);
            this.grpEncodingOptions.TabIndex = 2;
            this.grpEncodingOptions.TabStop = false;
            this.grpEncodingOptions.Text = "Encoding Options";
            // 
            // lblQualityValue
            // 
            this.lblQualityValue.AutoSize = true;
            this.lblQualityValue.Location = new System.Drawing.Point(308, 62);
            this.lblQualityValue.Name = "lblQualityValue";
            this.lblQualityValue.Size = new System.Drawing.Size(33, 12);
            this.lblQualityValue.TabIndex = 4;
            this.lblQualityValue.Text = "80%";
            // 
            // trackQuality
            // 
            this.trackQuality.Location = new System.Drawing.Point(92, 54);
            this.trackQuality.Maximum = 100;
            this.trackQuality.Name = "trackQuality";
            this.trackQuality.Size = new System.Drawing.Size(210, 45);
            this.trackQuality.TabIndex = 3;
            this.trackQuality.TickFrequency = 10;
            this.trackQuality.Value = 80;
            this.trackQuality.Scroll += new System.EventHandler(this.trackQuality_Scroll);
            // 
            // comboFormat
            // 
            this.comboFormat.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.comboFormat.FormattingEnabled = true;
            this.comboFormat.Location = new System.Drawing.Point(92, 23);
            this.comboFormat.Name = "comboFormat";
            this.comboFormat.Size = new System.Drawing.Size(121, 20);
            this.comboFormat.TabIndex = 2;
            this.comboFormat.SelectedIndexChanged += new System.EventHandler(this.comboFormat_SelectedIndexChanged);
            // 
            // lblQuality
            // 
            this.lblQuality.AutoSize = true;
            this.lblQuality.Location = new System.Drawing.Point(17, 62);
            this.lblQuality.Name = "lblQuality";
            this.lblQuality.Size = new System.Drawing.Size(69, 12);
            this.lblQuality.TabIndex = 1;
            this.lblQuality.Text = "Max Quality:";
            // 
            // lblFormat
            // 
            this.lblFormat.AutoSize = true;
            this.lblFormat.Location = new System.Drawing.Point(17, 26);
            this.lblFormat.Name = "lblFormat";
            this.lblFormat.Size = new System.Drawing.Size(48, 12);
            this.lblFormat.TabIndex = 0;
            this.lblFormat.Text = "Format:";
            // 
            // btnRebuild
            // 
            this.btnRebuild.Location = new System.Drawing.Point(88, 203);
            this.btnRebuild.Name = "btnRebuild";
            this.btnRebuild.Size = new System.Drawing.Size(95, 30);
            this.btnRebuild.TabIndex = 3;
            this.btnRebuild.Text = "Rebuild";
            this.btnRebuild.UseVisualStyleBackColor = true;
            this.btnRebuild.Click += new System.EventHandler(this.btnRebuild_Click);
            // 
            // btnCancel
            // 
            this.btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.btnCancel.Location = new System.Drawing.Point(203, 203);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(95, 30);
            this.btnCancel.TabIndex = 4;
            this.btnCancel.Text = "Cancel";
            this.btnCancel.UseVisualStyleBackColor = true;
            this.btnCancel.Click += new System.EventHandler(this.btnCancel_Click);
            // 
            // lblInfo
            // 
            this.lblInfo.AutoSize = true;
            this.lblInfo.ForeColor = System.Drawing.SystemColors.ControlDarkDark;
            this.lblInfo.Location = new System.Drawing.Point(12, 171);
            this.lblInfo.Name = "lblInfo";
            this.lblInfo.Size = new System.Drawing.Size(360, 24);
            this.lblInfo.TabIndex = 5;
            this.lblInfo.Text = "The tool will automatically find the best quality that fits within\r\nthe original sound\'s file size, starting from your selected max.";
            // 
            // RebuildOptionsForm
            // 
            this.AcceptButton = this.btnRebuild;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.CancelButton = this.btnCancel;
            this.ClientSize = new System.Drawing.Size(384, 245);
            this.Controls.Add(this.lblInfo);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnRebuild);
            this.Controls.Add(this.grpEncodingOptions);
            this.Controls.Add(this.lblReplacementSoundName);
            this.Controls.Add(this.lblOriginalSoundName);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "RebuildOptionsForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Rebuild Sound Options";
            this.grpEncodingOptions.ResumeLayout(false);
            this.grpEncodingOptions.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.trackQuality)).EndInit();
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        #endregion

        private System.Windows.Forms.Label lblOriginalSoundName;
        private System.Windows.Forms.Label lblReplacementSoundName;
        private System.Windows.Forms.GroupBox grpEncodingOptions;
        private System.Windows.Forms.Label lblQualityValue;
        private System.Windows.Forms.TrackBar trackQuality;
        private System.Windows.Forms.ComboBox comboFormat;
        private System.Windows.Forms.Label lblQuality;
        private System.Windows.Forms.Label lblFormat;
        private System.Windows.Forms.Button btnRebuild;
        private System.Windows.Forms.Button btnCancel;
        private System.Windows.Forms.Label lblInfo;
    }
}