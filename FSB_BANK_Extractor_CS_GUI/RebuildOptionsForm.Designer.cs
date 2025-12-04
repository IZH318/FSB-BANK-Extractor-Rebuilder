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
            this.groupBoxFormat = new System.Windows.Forms.GroupBox();
            this.lblQualityValue = new System.Windows.Forms.Label();
            this.trackQuality = new System.Windows.Forms.TrackBar();
            this.label2 = new System.Windows.Forms.Label();
            this.comboFormat = new System.Windows.Forms.ComboBox();
            this.label1 = new System.Windows.Forms.Label();
            this.btnRebuild = new System.Windows.Forms.Button();
            this.btnCancel = new System.Windows.Forms.Button();
            this.lblOriginalSoundName = new System.Windows.Forms.Label();
            this.lblReplacementSoundName = new System.Windows.Forms.Label();
            this.groupBoxFormat.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.trackQuality)).BeginInit();
            this.SuspendLayout();
            // 
            // groupBoxFormat
            // 
            this.groupBoxFormat.Controls.Add(this.lblQualityValue);
            this.groupBoxFormat.Controls.Add(this.trackQuality);
            this.groupBoxFormat.Controls.Add(this.label2);
            this.groupBoxFormat.Controls.Add(this.comboFormat);
            this.groupBoxFormat.Controls.Add(this.label1);
            this.groupBoxFormat.Location = new System.Drawing.Point(12, 68);
            this.groupBoxFormat.Name = "groupBoxFormat";
            this.groupBoxFormat.Size = new System.Drawing.Size(360, 110);
            this.groupBoxFormat.TabIndex = 2;
            this.groupBoxFormat.TabStop = false;
            this.groupBoxFormat.Text = "Audio Format & Quality";
            // 
            // lblQualityValue
            // 
            this.lblQualityValue.AutoSize = true;
            this.lblQualityValue.Location = new System.Drawing.Point(315, 68);
            this.lblQualityValue.Name = "lblQualityValue";
            this.lblQualityValue.Size = new System.Drawing.Size(29, 12);
            this.lblQualityValue.TabIndex = 4;
            this.lblQualityValue.Text = "75%";
            // 
            // trackQuality
            // 
            this.trackQuality.Location = new System.Drawing.Point(100, 60);
            this.trackQuality.Maximum = 100;
            this.trackQuality.Minimum = 1;
            this.trackQuality.Name = "trackQuality";
            this.trackQuality.Size = new System.Drawing.Size(209, 45);
            this.trackQuality.TabIndex = 3;
            this.trackQuality.TickFrequency = 10;
            this.trackQuality.Value = 75;
            this.trackQuality.Scroll += new System.EventHandler(this.trackQuality_Scroll);
            // 
            // label2
            // 
            this.label2.AutoSize = true;
            this.label2.Location = new System.Drawing.Point(15, 68);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(46, 12);
            this.label2.TabIndex = 2;
            this.label2.Text = "Quality:";
            // 
            // comboFormat
            // 
            this.comboFormat.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.comboFormat.FormattingEnabled = true;
            this.comboFormat.Location = new System.Drawing.Point(123, 28);
            this.comboFormat.Name = "comboFormat";
            this.comboFormat.Size = new System.Drawing.Size(221, 20);
            this.comboFormat.TabIndex = 1;
            this.comboFormat.SelectedIndexChanged += new System.EventHandler(this.comboFormat_SelectedIndexChanged);
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.Location = new System.Drawing.Point(15, 31);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(102, 12);
            this.label1.TabIndex = 0;
            this.label1.Text = "Encoding Format:";
            // 
            // btnRebuild
            // 
            this.btnRebuild.Location = new System.Drawing.Point(82, 193);
            this.btnRebuild.Name = "btnRebuild";
            this.btnRebuild.Size = new System.Drawing.Size(100, 30);
            this.btnRebuild.TabIndex = 4;
            this.btnRebuild.Text = "Rebuild";
            this.btnRebuild.UseVisualStyleBackColor = true;
            this.btnRebuild.Click += new System.EventHandler(this.btnRebuild_Click);
            // 
            // btnCancel
            // 
            this.btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            this.btnCancel.Location = new System.Drawing.Point(202, 193);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(100, 30);
            this.btnCancel.TabIndex = 5;
            this.btnCancel.Text = "Cancel";
            this.btnCancel.UseVisualStyleBackColor = true;
            this.btnCancel.Click += new System.EventHandler(this.btnCancel_Click);
            // 
            // lblOriginalSoundName
            // 
            this.lblOriginalSoundName.AutoEllipsis = true;
            this.lblOriginalSoundName.Location = new System.Drawing.Point(12, 13);
            this.lblOriginalSoundName.Name = "lblOriginalSoundName";
            this.lblOriginalSoundName.Size = new System.Drawing.Size(360, 18);
            this.lblOriginalSoundName.TabIndex = 0;
            this.lblOriginalSoundName.Text = "Original: ";
            // 
            // lblReplacementSoundName
            // 
            this.lblReplacementSoundName.AutoEllipsis = true;
            this.lblReplacementSoundName.Location = new System.Drawing.Point(12, 35);
            this.lblReplacementSoundName.Name = "lblReplacementSoundName";
            this.lblReplacementSoundName.Size = new System.Drawing.Size(360, 18);
            this.lblReplacementSoundName.TabIndex = 1;
            this.lblReplacementSoundName.Text = "Replacement: ";
            // 
            // RebuildOptionsForm
            // 
            this.AcceptButton = this.btnRebuild;
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.CancelButton = this.btnCancel;
            this.ClientSize = new System.Drawing.Size(384, 236);
            this.Controls.Add(this.lblReplacementSoundName);
            this.Controls.Add(this.lblOriginalSoundName);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnRebuild);
            this.Controls.Add(this.groupBoxFormat);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.Name = "RebuildOptionsForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Rebuild Options";
            this.groupBoxFormat.ResumeLayout(false);
            this.groupBoxFormat.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.trackQuality)).EndInit();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.GroupBox groupBoxFormat;
        private System.Windows.Forms.Label lblQualityValue;
        private System.Windows.Forms.TrackBar trackQuality;
        private System.Windows.Forms.Label label2;
        private System.Windows.Forms.ComboBox comboFormat;
        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.Button btnRebuild;
        private System.Windows.Forms.Button btnCancel;
        private System.Windows.Forms.Label lblOriginalSoundName;
        private System.Windows.Forms.Label lblReplacementSoundName;
    }
}