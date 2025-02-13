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
            this.columnHeader3dMinDistance = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeader3dMaxDistance = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderLoopMode = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderLoopCount = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderMusicChannels = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderMusicSpeed = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderPriority = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderTagType = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderTagName = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderTagDataType = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderTagDataLength = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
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
            this.columnHeaderSoundType,
            this.columnHeader3dMinDistance,
            this.columnHeader3dMaxDistance,
            this.columnHeaderLoopMode,
            this.columnHeaderLoopCount,
            this.columnHeaderMusicChannels,
            this.columnHeaderMusicSpeed,
            this.columnHeaderPriority,
            this.columnHeaderTagType,
            this.columnHeaderTagName,
            this.columnHeaderTagDataType,
            this.columnHeaderTagDataLength});
            this.listViewDetails.Dock = System.Windows.Forms.DockStyle.Fill;
            this.listViewDetails.FullRowSelect = true;
            this.listViewDetails.HideSelection = false;
            this.listViewDetails.Location = new System.Drawing.Point(0, 0);
            this.listViewDetails.Name = "listViewDetails";
            this.listViewDetails.Size = new System.Drawing.Size(1200, 450);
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
            this.columnHeaderSampleRate.Text = "샘플레이트";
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
            // columnHeader3dMinDistance
            // 
            this.columnHeader3dMinDistance.Text = "3D 최소 거리";
            this.columnHeader3dMinDistance.Width = 100;
            // 
            // columnHeader3dMaxDistance
            // 
            this.columnHeader3dMaxDistance.Text = "3D 최대 거리";
            this.columnHeader3dMaxDistance.Width = 100;
            // 
            // columnHeaderLoopMode
            // 
            this.columnHeaderLoopMode.Text = "Loop 모드";
            this.columnHeaderLoopMode.Width = 100;
            // 
            // columnHeaderLoopCount
            // 
            this.columnHeaderLoopCount.Text = "Loop 횟수";
            this.columnHeaderLoopCount.Width = 80;
            // 
            // columnHeaderMusicChannels
            // 
            this.columnHeaderMusicChannels.Text = "음악 채널 수";
            this.columnHeaderMusicChannels.Width = 100;
            // 
            // columnHeaderMusicSpeed
            // 
            this.columnHeaderMusicSpeed.Text = "음악 속도";
            this.columnHeaderMusicSpeed.Width = 100;
            // 
            // columnHeaderPriority
            // 
            this.columnHeaderPriority.Text = "우선 순위";
            this.columnHeaderPriority.Width = 80;
            // 
            // columnHeaderTagType
            // 
            this.columnHeaderTagType.Text = "Tag 유형";
            this.columnHeaderTagType.Width = 100;
            // 
            // columnHeaderTagName
            // 
            this.columnHeaderTagName.Text = "Tag 이름";
            this.columnHeaderTagName.Width = 150;
            // 
            // columnHeaderTagDataType
            // 
            this.columnHeaderTagDataType.Text = "Tag 데이터 유형";
            this.columnHeaderTagDataType.Width = 120;
            // 
            // columnHeaderTagDataLength
            // 
            this.columnHeaderTagDataLength.Text = "Tag 데이터 길이";
            this.columnHeaderTagDataLength.Width = 100;
            // 
            // FSBDetailsForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(1200, 450);
            this.Controls.Add(this.listViewDetails);
            this.Name = "FSBDetailsForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "FSB 파일 상세 정보";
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
        private System.Windows.Forms.ColumnHeader columnHeader3dMinDistance;
        private System.Windows.Forms.ColumnHeader columnHeader3dMaxDistance;
        private System.Windows.Forms.ColumnHeader columnHeaderLoopMode;
        private System.Windows.Forms.ColumnHeader columnHeaderLoopCount;
        private System.Windows.Forms.ColumnHeader columnHeaderMusicChannels;
        private System.Windows.Forms.ColumnHeader columnHeaderMusicSpeed;
        private System.Windows.Forms.ColumnHeader columnHeaderPriority;
        private System.Windows.Forms.ColumnHeader columnHeaderTagType;
        private System.Windows.Forms.ColumnHeader columnHeaderTagName;
        private System.Windows.Forms.ColumnHeader columnHeaderTagDataType;
        private System.Windows.Forms.ColumnHeader columnHeaderTagDataLength;
    }
}