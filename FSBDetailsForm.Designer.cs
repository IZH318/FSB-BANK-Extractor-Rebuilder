// FSBDetailsForm.Designer.cs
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
            this.columnHeaderSoundName = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSoundLengthMs = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSoundType = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSoundFormat = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderChannels = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderBitsPerSample = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSubsoundCount = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSubsound = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSubsoundObject = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSubsoundParentObject = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderTagCount = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderTagInfoAll = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderOpenState = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderBufferingProgress = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderStarvingState = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderDiskBusyState = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeader3dMinDistance = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeader3dMaxDistance = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeader3dConeSettings = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeader3dCustomRolloffPointer = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeader3dCustomRolloffPointCount = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderMusicChannelCount = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderMusicChannelVolume = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderMusicSpeed = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSyncPointCount = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSyncPointInfoAll = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderDefaultFrequency = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderDefaultPriority = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderLoopMode = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderLoopCount = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderLoopStartPointMs = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderLoopEndPointMs = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSoundGroupObject = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderSystemObject = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderUserDataPointer = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.SuspendLayout();
            //
            // listViewDetails
            //
            this.listViewDetails.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
            this.columnHeaderSoundName,
            this.columnHeaderSoundLengthMs,
            this.columnHeaderSoundType,
            this.columnHeaderSoundFormat,
            this.columnHeaderChannels,
            this.columnHeaderBitsPerSample,
            this.columnHeaderSubsoundCount,
            this.columnHeaderSubsound,
            this.columnHeaderSubsoundObject,
            this.columnHeaderSubsoundParentObject,
            this.columnHeaderTagCount,
            this.columnHeaderTagInfoAll,
            this.columnHeaderOpenState,
            this.columnHeaderBufferingProgress,
            this.columnHeaderStarvingState,
            this.columnHeaderDiskBusyState,
            this.columnHeader3dMinDistance,
            this.columnHeader3dMaxDistance,
            this.columnHeader3dConeSettings,
            this.columnHeader3dCustomRolloffPointer,
            this.columnHeader3dCustomRolloffPointCount,
            this.columnHeaderMusicChannelCount,
            this.columnHeaderMusicChannelVolume,
            this.columnHeaderMusicSpeed,
            this.columnHeaderSyncPointCount,
            this.columnHeaderSyncPointInfoAll,
            this.columnHeaderDefaultFrequency,
            this.columnHeaderDefaultPriority,
            this.columnHeaderLoopMode,
            this.columnHeaderLoopCount,
            this.columnHeaderLoopStartPointMs,
            this.columnHeaderLoopEndPointMs,
            this.columnHeaderSoundGroupObject,
            this.columnHeaderSystemObject,
            this.columnHeaderUserDataPointer});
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
            // columnHeaderSoundName
            //
            this.columnHeaderSoundName.Text = "사운드 이름";
            this.columnHeaderSoundName.Width = 200;
            //
            // columnHeaderSoundLengthMs
            //
            this.columnHeaderSoundLengthMs.Text = "사운드 길이 (ms)";
            this.columnHeaderSoundLengthMs.Width = 100;
            //
            // columnHeaderSoundType
            //
            this.columnHeaderSoundType.Text = "사운드 유형 (SOUND_TYPE)";
            this.columnHeaderSoundType.Width = 150;
            //
            // columnHeaderSoundFormat
            //
            this.columnHeaderSoundFormat.Text = "사운드 포맷 종류 (SOUND_FORMAT)";
            this.columnHeaderSoundFormat.Width = 150;
            //
            // columnHeaderChannels
            //
            this.columnHeaderChannels.Text = "채널 수";
            this.columnHeaderChannels.Width = 60;
            //
            // columnHeaderBitsPerSample
            //
            this.columnHeaderBitsPerSample.Text = "비트 심도";
            this.columnHeaderBitsPerSample.Width = 60;
            //
            // columnHeaderSubsoundCount
            //
            this.columnHeaderSubsoundCount.Text = "서브 사운드 개수";
            this.columnHeaderSubsoundCount.Width = 100;
            //
            // columnHeaderSubsound
            //
            this.columnHeaderSubsound.Text = "서브 사운드";
            this.columnHeaderSubsound.Width = 100;
            //
            // columnHeaderSubsoundObject
            //
            this.columnHeaderSubsoundObject.Text = "서브 사운드 (FMOD.Sound 객체)";
            this.columnHeaderSubsoundObject.Width = 200;
            //
            // columnHeaderSubsoundParentObject
            //
            this.columnHeaderSubsoundParentObject.Text = "서브 사운드 부모 사운드 (FMOD.Sound 객체)";
            this.columnHeaderSubsoundParentObject.Width = 200;
            //
            // columnHeaderTagCount
            //
            this.columnHeaderTagCount.Text = "태그 개수";
            this.columnHeaderTagCount.Width = 80;
            //
            // columnHeaderTagInfoAll
            //
            this.columnHeaderTagInfoAll.Text = "태그 정보 (전체)";
            this.columnHeaderTagInfoAll.Width = 300;
            //
            // columnHeaderOpenState
            //
            this.columnHeaderOpenState.Text = "열림 상태 (OPENSTATE)";
            this.columnHeaderOpenState.Width = 150;
            //
            // columnHeaderBufferingProgress
            //
            this.columnHeaderBufferingProgress.Text = "버퍼링 진행률 (%)";
            this.columnHeaderBufferingProgress.Width = 100;
            //
            // columnHeaderStarvingState
            //
            this.columnHeaderStarvingState.Text = "Starving 상태";
            this.columnHeaderStarvingState.Width = 80;
            //
            // columnHeaderDiskBusyState
            //
            this.columnHeaderDiskBusyState.Text = "Disk Busy 상태";
            this.columnHeaderDiskBusyState.Width = 80;
            //
            // columnHeader3dMinDistance
            //
            this.columnHeader3dMinDistance.Text = "3D 최소 거리";
            this.columnHeader3dMinDistance.Width = 80;
            //
            // columnHeader3dMaxDistance
            //
            this.columnHeader3dMaxDistance.Text = "3D 최대 거리";
            this.columnHeader3dMaxDistance.Width = 80;
            //
            // columnHeader3dConeSettings
            //
            this.columnHeader3dConeSettings.Text = "3D 콘 설정";
            this.columnHeader3dConeSettings.Width = 200;
            //
            // columnHeader3dCustomRolloffPointer
            //
            this.columnHeader3dCustomRolloffPointer.Text = "3D 사용자 정의 RollOff (포인터)";
            this.columnHeader3dCustomRolloffPointer.Width = 150;
            //
            // columnHeader3dCustomRolloffPointCount
            //
            this.columnHeader3dCustomRolloffPointCount.Text = "3D 사용자 정의 RollOff (점 개수)";
            this.columnHeader3dCustomRolloffPointCount.Width = 120;
            //
            // columnHeaderMusicChannelCount
            //
            this.columnHeaderMusicChannelCount.Text = "음악 채널 개수";
            this.columnHeaderMusicChannelCount.Width = 80;
            //
            // columnHeaderMusicChannelVolume
            //
            this.columnHeaderMusicChannelVolume.Text = "음악 채널 볼륨 (채널 0)";
            this.columnHeaderMusicChannelVolume.Width = 120;
            //
            // columnHeaderMusicSpeed
            //
            this.columnHeaderMusicSpeed.Text = "음악 속도";
            this.columnHeaderMusicSpeed.Width = 80;
            //
            // columnHeaderSyncPointCount
            //
            this.columnHeaderSyncPointCount.Text = "동기화 포인트 개수";
            this.columnHeaderSyncPointCount.Width = 80;
            //
            // columnHeaderSyncPointInfoAll
            //
            this.columnHeaderSyncPointInfoAll.Text = "동기화 포인트 정보 (전체)";
            this.columnHeaderSyncPointInfoAll.Width = 300;
            //
            // columnHeaderDefaultFrequency
            //
            this.columnHeaderDefaultFrequency.Text = "기본 주파수";
            this.columnHeaderDefaultFrequency.Width = 100;
            //
            // columnHeaderDefaultPriority
            //
            this.columnHeaderDefaultPriority.Text = "기본 우선 순위";
            this.columnHeaderDefaultPriority.Width = 80;
            //
            // columnHeaderLoopMode
            //
            this.columnHeaderLoopMode.Text = "루프 모드 (MODE)";
            this.columnHeaderLoopMode.Width = 150;
            //
            // columnHeaderLoopCount
            //
            this.columnHeaderLoopCount.Text = "루프 횟수";
            this.columnHeaderLoopCount.Width = 80;
            //
            // columnHeaderLoopStartPointMs
            //
            this.columnHeaderLoopStartPointMs.Text = "루프 시작 지점 (ms)";
            this.columnHeaderLoopStartPointMs.Width = 120;
            //
            // columnHeaderLoopEndPointMs
            //
            this.columnHeaderLoopEndPointMs.Text = "루프 종료 지점 (ms)";
            this.columnHeaderLoopEndPointMs.Width = 120;
            //
            // columnHeaderSoundGroupObject
            //
            this.columnHeaderSoundGroupObject.Text = "사운드 그룹 (FMOD.SoundGroup 객체)";
            this.columnHeaderSoundGroupObject.Width = 200;
            //
            // columnHeaderSystemObject
            //
            this.columnHeaderSystemObject.Text = "시스템 객체 (FMOD.System 객체)";
            this.columnHeaderSystemObject.Width = 200;
            //
            // columnHeaderUserDataPointer
            //
            this.columnHeaderUserDataPointer.Text = "사용자 데이터 (포인터)";
            this.columnHeaderUserDataPointer.Width = 150;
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
        private System.Windows.Forms.ColumnHeader columnHeaderSoundName;
        private System.Windows.Forms.ColumnHeader columnHeaderSoundLengthMs;
        private System.Windows.Forms.ColumnHeader columnHeaderSoundType;
        private System.Windows.Forms.ColumnHeader columnHeaderSoundFormat;
        private System.Windows.Forms.ColumnHeader columnHeaderChannels;
        private System.Windows.Forms.ColumnHeader columnHeaderBitsPerSample;
        private System.Windows.Forms.ColumnHeader columnHeaderSubsoundCount;
        private System.Windows.Forms.ColumnHeader columnHeaderSubsound;
        private System.Windows.Forms.ColumnHeader columnHeaderSubsoundObject;
        private System.Windows.Forms.ColumnHeader columnHeaderSubsoundParentObject;
        private System.Windows.Forms.ColumnHeader columnHeaderTagCount;
        private System.Windows.Forms.ColumnHeader columnHeaderTagInfoAll;
        private System.Windows.Forms.ColumnHeader columnHeaderOpenState;
        private System.Windows.Forms.ColumnHeader columnHeaderBufferingProgress;
        private System.Windows.Forms.ColumnHeader columnHeaderStarvingState;
        private System.Windows.Forms.ColumnHeader columnHeaderDiskBusyState;
        private System.Windows.Forms.ColumnHeader columnHeader3dMinDistance;
        private System.Windows.Forms.ColumnHeader columnHeader3dMaxDistance;
        private System.Windows.Forms.ColumnHeader columnHeader3dConeSettings;
        private System.Windows.Forms.ColumnHeader columnHeader3dCustomRolloffPointer;
        private System.Windows.Forms.ColumnHeader columnHeader3dCustomRolloffPointCount;
        private System.Windows.Forms.ColumnHeader columnHeaderMusicChannelCount;
        private System.Windows.Forms.ColumnHeader columnHeaderMusicChannelVolume;
        private System.Windows.Forms.ColumnHeader columnHeaderMusicSpeed;
        private System.Windows.Forms.ColumnHeader columnHeaderSyncPointCount;
        private System.Windows.Forms.ColumnHeader columnHeaderSyncPointInfoAll;
        private System.Windows.Forms.ColumnHeader columnHeaderDefaultFrequency;
        private System.Windows.Forms.ColumnHeader columnHeaderDefaultPriority;
        private System.Windows.Forms.ColumnHeader columnHeaderLoopMode;
        private System.Windows.Forms.ColumnHeader columnHeaderLoopCount;
        private System.Windows.Forms.ColumnHeader columnHeaderLoopStartPointMs;
        private System.Windows.Forms.ColumnHeader columnHeaderLoopEndPointMs;
        private System.Windows.Forms.ColumnHeader columnHeaderSoundGroupObject;
        private System.Windows.Forms.ColumnHeader columnHeaderSystemObject;
        private System.Windows.Forms.ColumnHeader columnHeaderUserDataPointer;
    }
}