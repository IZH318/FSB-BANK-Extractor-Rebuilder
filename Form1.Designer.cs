namespace fsbcsguitest
{
    partial class Form1
    {
        /// <summary>
        /// 필수 디자이너 변수입니다.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// 사용 중인 모든 리소스를 정리합니다.
        /// </summary>
        /// <param name="disposing">관리되는 리소스를 삭제해야 하면 true이고, 그렇지 않으면 false입니다.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form 디자이너에서 생성한 코드

        /// <summary>
        /// 디자이너 지원에 필요한 메서드입니다.
        /// 이 메서드의 내용을 코드 편집기로 수정하지 마십시오.
        /// </summary>
        private void InitializeComponent()
        {
            this.groupBoxOutputDir = new System.Windows.Forms.GroupBox();
            this.radioButtonOutputDirCustom = new System.Windows.Forms.RadioButton();
            this.buttonOutputDirBrowse = new System.Windows.Forms.Button();
            this.textBoxOutputDirPath = new System.Windows.Forms.TextBox();
            this.radioButtonOutputDirExe = new System.Windows.Forms.RadioButton();
            this.radioButtonOutputDirRes = new System.Windows.Forms.RadioButton();
            this.checkBoxVerboseLog = new System.Windows.Forms.CheckBox();
            this.textBoxLog = new System.Windows.Forms.TextBox();
            this.listViewFSBFiles = new System.Windows.Forms.ListView();
            this.columnHeaderFileName = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.columnHeaderStatus = ((System.Windows.Forms.ColumnHeader)(new System.Windows.Forms.ColumnHeader()));
            this.buttonAddFiles = new System.Windows.Forms.Button();
            this.buttonAddFolder = new System.Windows.Forms.Button();
            this.buttonRemoveSelectedFiles = new System.Windows.Forms.Button();
            this.buttonClearFileList = new System.Windows.Forms.Button();
            this.buttonBatchExtract = new System.Windows.Forms.Button();
            this.progressBarBatch = new System.Windows.Forms.ProgressBar();
            this.labelFileProgress = new System.Windows.Forms.Label();
            this.labelSubSoundProgress = new System.Windows.Forms.Label();
            this.progressBarSubSound = new System.Windows.Forms.ProgressBar();
            this.groupBoxOutputDir.SuspendLayout();
            this.SuspendLayout();
            //
            // groupBoxOutputDir
            //
            this.groupBoxOutputDir.Controls.Add(this.radioButtonOutputDirCustom);
            this.groupBoxOutputDir.Controls.Add(this.buttonOutputDirBrowse);
            this.groupBoxOutputDir.Controls.Add(this.textBoxOutputDirPath);
            this.groupBoxOutputDir.Controls.Add(this.radioButtonOutputDirExe);
            this.groupBoxOutputDir.Controls.Add(this.radioButtonOutputDirRes);
            this.groupBoxOutputDir.Controls.Add(this.checkBoxVerboseLog);
            this.groupBoxOutputDir.Location = new System.Drawing.Point(12, 141);
            this.groupBoxOutputDir.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.groupBoxOutputDir.Name = "groupBoxOutputDir";
            this.groupBoxOutputDir.Padding = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.groupBoxOutputDir.Size = new System.Drawing.Size(515, 110);
            this.groupBoxOutputDir.TabIndex = 3;
            this.groupBoxOutputDir.TabStop = false;
            this.groupBoxOutputDir.Text = "출력 폴더";
            //
            // radioButtonOutputDirCustom
            //
            this.radioButtonOutputDirCustom.AutoSize = true;
            this.radioButtonOutputDirCustom.Location = new System.Drawing.Point(6, 58);
            this.radioButtonOutputDirCustom.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.radioButtonOutputDirCustom.Name = "radioButtonOutputDirCustom";
            this.radioButtonOutputDirCustom.Size = new System.Drawing.Size(119, 16);
            this.radioButtonOutputDirCustom.TabIndex = 4;
            this.radioButtonOutputDirCustom.Text = "사용자 지정 폴더:";
            this.radioButtonOutputDirCustom.UseVisualStyleBackColor = true;
            this.radioButtonOutputDirCustom.CheckedChanged += new System.EventHandler(this.RadioButton_OutputDirCustom_CheckedChanged);
            //
            // buttonOutputDirBrowse
            //
            this.buttonOutputDirBrowse.Enabled = false;
            this.buttonOutputDirBrowse.Location = new System.Drawing.Point(155, 55);
            this.buttonOutputDirBrowse.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.buttonOutputDirBrowse.Name = "buttonOutputDirBrowse";
            this.buttonOutputDirBrowse.Size = new System.Drawing.Size(66, 22);
            this.buttonOutputDirBrowse.TabIndex = 6;
            this.buttonOutputDirBrowse.Text = "찾아보기";
            this.buttonOutputDirBrowse.UseVisualStyleBackColor = true;
            this.buttonOutputDirBrowse.Click += new System.EventHandler(this.Button_OutputDirBrowse_Click);
            //
            // textBoxOutputDirPath
            //
            this.textBoxOutputDirPath.Enabled = false;
            this.textBoxOutputDirPath.Location = new System.Drawing.Point(6, 81);
            this.textBoxOutputDirPath.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.textBoxOutputDirPath.Name = "textBoxOutputDirPath";
            this.textBoxOutputDirPath.Size = new System.Drawing.Size(503, 21);
            this.textBoxOutputDirPath.TabIndex = 5;
            //
            // radioButtonOutputDirExe
            //
            this.radioButtonOutputDirExe.AutoSize = true;
            this.radioButtonOutputDirExe.Location = new System.Drawing.Point(6, 38);
            this.radioButtonOutputDirExe.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.radioButtonOutputDirExe.Name = "radioButtonOutputDirExe";
            this.radioButtonOutputDirExe.Size = new System.Drawing.Size(143, 16);
            this.radioButtonOutputDirExe.TabIndex = 1;
            this.radioButtonOutputDirExe.Text = "EXE 파일과 동일 폴더";
            this.radioButtonOutputDirExe.UseVisualStyleBackColor = true;
            //
            // radioButtonOutputDirRes
            //
            this.radioButtonOutputDirRes.AutoSize = true;
            this.radioButtonOutputDirRes.Checked = true;
            this.radioButtonOutputDirRes.Location = new System.Drawing.Point(6, 18);
            this.radioButtonOutputDirRes.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.radioButtonOutputDirRes.Name = "radioButtonOutputDirRes";
            this.radioButtonOutputDirRes.Size = new System.Drawing.Size(142, 16);
            this.radioButtonOutputDirRes.TabIndex = 0;
            this.radioButtonOutputDirRes.TabStop = true;
            this.radioButtonOutputDirRes.Text = "FSB 파일과 동일 폴더";
            this.radioButtonOutputDirRes.UseVisualStyleBackColor = true;
            //
            // checkBoxVerboseLog
            //
            this.checkBoxVerboseLog.AutoSize = true;
            this.checkBoxVerboseLog.Location = new System.Drawing.Point(370, 18);
            this.checkBoxVerboseLog.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.checkBoxVerboseLog.Name = "checkBoxVerboseLog";
            this.checkBoxVerboseLog.Size = new System.Drawing.Size(139, 16);
            this.checkBoxVerboseLog.TabIndex = 4;
            this.checkBoxVerboseLog.Text = "Verbose 로그 활성화";
            this.checkBoxVerboseLog.UseVisualStyleBackColor = true;
            //
            // textBoxLog
            //
            this.textBoxLog.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom)
            | System.Windows.Forms.AnchorStyles.Left)
            | System.Windows.Forms.AnchorStyles.Right)));
            this.textBoxLog.Location = new System.Drawing.Point(12, 291);
            this.textBoxLog.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.textBoxLog.Multiline = true;
            this.textBoxLog.Name = "textBoxLog";
            this.textBoxLog.ReadOnly = true;
            this.textBoxLog.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.textBoxLog.Size = new System.Drawing.Size(516, 150);
            this.textBoxLog.TabIndex = 6;
            //
            // listViewFSBFiles
            //
            this.listViewFSBFiles.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
            this.columnHeaderFileName,
            this.columnHeaderStatus});
            this.listViewFSBFiles.FullRowSelect = true;
            this.listViewFSBFiles.HideSelection = false;
            this.listViewFSBFiles.Location = new System.Drawing.Point(11, 11);
            this.listViewFSBFiles.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.listViewFSBFiles.MultiSelect = false;
            this.listViewFSBFiles.Name = "listViewFSBFiles";
            this.listViewFSBFiles.Size = new System.Drawing.Size(516, 100);
            this.listViewFSBFiles.TabIndex = 7;
            this.listViewFSBFiles.UseCompatibleStateImageBehavior = false;
            this.listViewFSBFiles.View = System.Windows.Forms.View.Details;
            //
            // columnHeaderFileName
            //
            this.columnHeaderFileName.Text = "파일 이름";
            this.columnHeaderFileName.Width = 350;
            //
            // columnHeaderStatus
            //
            this.columnHeaderStatus.Text = "상태";
            this.columnHeaderStatus.Width = 100;
            //
            // buttonAddFiles
            //
            this.buttonAddFiles.Location = new System.Drawing.Point(11, 115);
            this.buttonAddFiles.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.buttonAddFiles.Name = "buttonAddFiles";
            this.buttonAddFiles.Size = new System.Drawing.Size(81, 22);
            this.buttonAddFiles.TabIndex = 8;
            this.buttonAddFiles.Text = "파일 추가";
            this.buttonAddFiles.UseVisualStyleBackColor = true;
            this.buttonAddFiles.Click += new System.EventHandler(this.Button_AddFiles_Click);
            //
            // buttonAddFolder
            //
            this.buttonAddFolder.Location = new System.Drawing.Point(97, 115);
            this.buttonAddFolder.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.buttonAddFolder.Name = "buttonAddFolder";
            this.buttonAddFolder.Size = new System.Drawing.Size(81, 22);
            this.buttonAddFolder.TabIndex = 9;
            this.buttonAddFolder.Text = "폴더 추가";
            this.buttonAddFolder.UseVisualStyleBackColor = true;
            this.buttonAddFolder.Click += new System.EventHandler(this.Button_AddFolder_Click);
            //
            // buttonRemoveSelectedFiles
            //
            this.buttonRemoveSelectedFiles.Location = new System.Drawing.Point(184, 115);
            this.buttonRemoveSelectedFiles.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.buttonRemoveSelectedFiles.Name = "buttonRemoveSelectedFiles";
            this.buttonRemoveSelectedFiles.Size = new System.Drawing.Size(95, 22);
            this.buttonRemoveSelectedFiles.TabIndex = 10;
            this.buttonRemoveSelectedFiles.Text = "선택 제거";
            this.buttonRemoveSelectedFiles.UseVisualStyleBackColor = true;
            this.buttonRemoveSelectedFiles.Click += new System.EventHandler(this.Button_RemoveSelectedFiles_Click);
            //
            // buttonClearFileList
            //
            this.buttonClearFileList.Location = new System.Drawing.Point(285, 115);
            this.buttonClearFileList.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.buttonClearFileList.Name = "buttonClearFileList";
            this.buttonClearFileList.Size = new System.Drawing.Size(95, 22);
            this.buttonClearFileList.TabIndex = 11;
            this.buttonClearFileList.Text = "목록 비우기";
            this.buttonClearFileList.UseVisualStyleBackColor = true;
            this.buttonClearFileList.Click += new System.EventHandler(this.Button_ClearFileList_Click);
            //
            // buttonBatchExtract
            //
            this.buttonBatchExtract.Location = new System.Drawing.Point(12, 255);
            this.buttonBatchExtract.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.buttonBatchExtract.Name = "buttonBatchExtract";
            this.buttonBatchExtract.Size = new System.Drawing.Size(515, 32);
            this.buttonBatchExtract.TabIndex = 12;
            this.buttonBatchExtract.Text = "일괄 추출 시작";
            this.buttonBatchExtract.UseVisualStyleBackColor = true;
            this.buttonBatchExtract.Click += new System.EventHandler(this.Button_BatchExtract_Click);
            //
            // progressBarBatch
            //
            this.progressBarBatch.Location = new System.Drawing.Point(220, 520);
            this.progressBarBatch.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.progressBarBatch.Name = "progressBarBatch";
            this.progressBarBatch.Size = new System.Drawing.Size(141, 22);
            this.progressBarBatch.TabIndex = 13;
            //
            // labelFileProgress
            //
            this.labelFileProgress.AutoSize = true;
            this.labelFileProgress.Location = new System.Drawing.Point(218, 506);
            this.labelFileProgress.Name = "labelFileProgress";
            this.labelFileProgress.Size = new System.Drawing.Size(122, 12);
            this.labelFileProgress.TabIndex = 14;
            this.labelFileProgress.Text = "FSB 파일 진행률: 0/0";
            //
            // labelSubSoundProgress
            //
            this.labelSubSoundProgress.AutoSize = true;
            this.labelSubSoundProgress.Location = new System.Drawing.Point(12, 506);
            this.labelSubSoundProgress.Name = "labelSubSoundProgress";
            this.labelSubSoundProgress.Size = new System.Drawing.Size(191, 12);
            this.labelSubSoundProgress.TabIndex = 15;
            this.labelSubSoundProgress.Text = "현재 파일 Sub-Sound 진행률: 0/0";
            //
            // progressBarSubSound
            //
            this.progressBarSubSound.Location = new System.Drawing.Point(11, 520);
            this.progressBarSubSound.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.progressBarSubSound.Name = "progressBarSubSound";
            this.progressBarSubSound.Size = new System.Drawing.Size(141, 22);
            this.progressBarSubSound.TabIndex = 16;
            //
            // Form1
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(539, 553);
            this.Controls.Add(this.labelFileProgress);
            this.Controls.Add(this.labelSubSoundProgress);
            this.Controls.Add(this.progressBarSubSound);
            this.Controls.Add(this.progressBarBatch);
            this.Controls.Add(this.buttonBatchExtract);
            this.Controls.Add(this.buttonClearFileList);
            this.Controls.Add(this.buttonRemoveSelectedFiles);
            this.Controls.Add(this.buttonAddFolder);
            this.Controls.Add(this.buttonAddFiles);
            this.Controls.Add(this.listViewFSBFiles);
            this.Controls.Add(this.textBoxLog);
            this.Controls.Add(this.groupBoxOutputDir);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedSingle;
            this.Margin = new System.Windows.Forms.Padding(3, 2, 3, 2);
            this.MaximizeBox = false;
            this.Name = "Form1";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "FSB Extractor GUI";
            this.Load += new System.EventHandler(this.Form1_Load);
            this.groupBoxOutputDir.ResumeLayout(false);
            this.groupBoxOutputDir.PerformLayout();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.GroupBox groupBoxOutputDir;
        private System.Windows.Forms.RadioButton radioButtonOutputDirCustom;
        private System.Windows.Forms.Button buttonOutputDirBrowse;
        private System.Windows.Forms.TextBox textBoxOutputDirPath;
        private System.Windows.Forms.RadioButton radioButtonOutputDirExe;
        private System.Windows.Forms.RadioButton radioButtonOutputDirRes;
        private System.Windows.Forms.CheckBox checkBoxVerboseLog;
        private System.Windows.Forms.TextBox textBoxLog;
        private System.Windows.Forms.ListView listViewFSBFiles;
        private System.Windows.Forms.ColumnHeader columnHeaderFileName;
        private System.Windows.Forms.ColumnHeader columnHeaderStatus;
        private System.Windows.Forms.Button buttonAddFiles;
        private System.Windows.Forms.Button buttonAddFolder;
        private System.Windows.Forms.Button buttonRemoveSelectedFiles;
        private System.Windows.Forms.Button buttonClearFileList;
        private System.Windows.Forms.Button buttonBatchExtract;
        private System.Windows.Forms.ProgressBar progressBarBatch;
        private System.Windows.Forms.Label labelFileProgress;
        private System.Windows.Forms.Label labelSubSoundProgress;
        private System.Windows.Forms.ProgressBar progressBarSubSound;
    }
}