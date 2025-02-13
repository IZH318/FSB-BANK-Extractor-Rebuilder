namespace fsbcsguitest
{
    partial class FSBDetailsForm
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
            this.listViewDetails = new System.Windows.Forms.ListView();
            this.columnHeaderSubSound = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderName = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderFormat = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderChannels = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSampleRate = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderLengthMs = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderLengthBytes = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderBitsPerSample = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSoundType = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.SuspendLayout();
            //
            // listViewDetails
            //
            this.listViewDetails.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
            this.columnHeaderSubSound,
            this.columnHeaderName,
            this.columnHeaderFormat,
            this.columnHeaderChannels,
            this.columnHeaderSampleRate,
            this.columnHeaderLengthMs,
            this.columnHeaderLengthBytes,
            this.columnHeaderBitsPerSample,
            this.columnHeaderSoundType});
            this.listViewDetails.Dock = System.Windows.Forms.DockStyle.Fill;
            this.listViewDetails.FullRowSelect = true;
            this.listViewDetails.HideSelection = false;
            this.listViewDetails.Location = new System.Drawing.Point(0, 0);
            this.listViewDetails.Name = "listViewDetails";
            this.listViewDetails.Size = new System.Drawing.Size(800, 450);
            this.listViewDetails.TabIndex = 0;
            this.listViewDetails.UseCompatibleStateImageBehavior = false;
            this.listViewDetails.View = System.Windows.Forms.View.Details;
            //
            // columnHeaderSubSound
            //
            this.columnHeaderSubSound.Text = "서브 사운드";
            this.columnHeaderSubSound.Width = 100;
            //
            // columnHeaderName
            //
            this.columnHeaderName.Text = "이름";
            this.columnHeaderName.Width = 150;
            //
            // columnHeaderFormat
            //
            this.columnHeaderFormat.Text = "포맷";
            this.columnHeaderFormat.Width = 80;
            //
            // columnHeaderChannels
            //
            this.columnHeaderChannels.Text = "채널";
            this.columnHeaderChannels.Width = 50;
            //
            // columnHeaderSampleRate
            //
            this.columnHeaderSampleRate.Text = "샘플 레이트";
            this.columnHeaderSampleRate.Width = 100;
            //
            // columnHeaderLengthMs
            //
            this.columnHeaderLengthMs.Text = "길이 (ms)";
            this.columnHeaderLengthMs.Width = 80;
            //
            // columnHeaderLengthBytes
            //
            this.columnHeaderLengthBytes.Text = "길이 (bytes)";
            this.columnHeaderLengthBytes.Width = 100;
            //
            // columnHeaderBitsPerSample
            //
            this.columnHeaderBitsPerSample.Text = "비트/샘플";
            this.columnHeaderBitsPerSample.Width = 80;
            //
            // columnHeaderSoundType
            //
            this.columnHeaderSoundType.Text = "사운드 타입";
            this.columnHeaderSoundType.Width = 100;
            //
            // FSBDetailsForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(800, 450);
            this.Controls.Add(this.listViewDetails);
            this.Name = "FSBDetailsForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "FSB 파일 정보";
            this.ResumeLayout(false);

        }

        #endregion

        public System.Windows.Forms.ListView listViewDetails;
        private System.Windows.Forms.ColumnHeader columnHeaderSubSound;
        private System.Windows.Forms.ColumnHeader columnHeaderName;
        private System.Windows.Forms.ColumnHeader columnHeaderFormat;
        private System.Windows.Forms.ColumnHeader columnHeaderChannels;
        private System.Windows.Forms.ColumnHeader columnHeaderSampleRate;
        private System.Windows.Forms.ColumnHeader columnHeaderLengthMs;
        private System.Windows.Forms.ColumnHeader columnHeaderLengthBytes;
        private System.Windows.Forms.ColumnHeader columnHeaderBitsPerSample;
        private System.Windows.Forms.ColumnHeader columnHeaderSoundType;
    }
}