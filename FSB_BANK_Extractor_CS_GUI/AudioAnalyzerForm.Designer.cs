namespace FSB_BANK_Extractor_CS_GUI
{
    partial class AudioAnalyzerForm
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
            // Clean up visualization resources
            if (_staticWaveformBitmap != null)
            {
                _staticWaveformBitmap.Dispose();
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
            this.components = new System.ComponentModel.Container();
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(AudioAnalyzerForm));
            this.renderTimer = new System.Windows.Forms.Timer(this.components);
            this.panelSettings = new System.Windows.Forms.Panel();
            this.lblPeakHold = new System.Windows.Forms.Label();
            this.trackPeakHold = new System.Windows.Forms.TrackBar();
            this.lblSmoothing = new System.Windows.Forms.Label();
            this.trackSmoothing = new System.Windows.Forms.TrackBar();
            this.panelSettings.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)(this.trackPeakHold)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.trackSmoothing)).BeginInit();
            this.SuspendLayout();
            // 
            // renderTimer
            // 
            this.renderTimer.Interval = 16;
            this.renderTimer.Tick += new System.EventHandler(this.renderTimer_Tick);
            // 
            // panelSettings
            // 
            this.panelSettings.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(45)))), ((int)(((byte)(45)))), ((int)(((byte)(48)))));
            this.panelSettings.Controls.Add(this.lblPeakHold);
            this.panelSettings.Controls.Add(this.trackPeakHold);
            this.panelSettings.Controls.Add(this.lblSmoothing);
            this.panelSettings.Controls.Add(this.trackSmoothing);
            this.panelSettings.Dock = System.Windows.Forms.DockStyle.Top;
            this.panelSettings.Location = new System.Drawing.Point(0, 0);
            this.panelSettings.Name = "panelSettings";
            this.panelSettings.Size = new System.Drawing.Size(704, 40);
            this.panelSettings.TabIndex = 0;
            // 
            // lblPeakHold
            // 
            this.lblPeakHold.AutoSize = true;
            this.lblPeakHold.ForeColor = System.Drawing.Color.LightGray;
            this.lblPeakHold.Location = new System.Drawing.Point(380, 14);
            this.lblPeakHold.Name = "lblPeakHold";
            this.lblPeakHold.Size = new System.Drawing.Size(83, 12);
            this.lblPeakHold.TabIndex = 4;
            this.lblPeakHold.Text = "Peak Hold: 1s";
            // 
            // trackPeakHold
            // 
            this.trackPeakHold.AutoSize = false;
            this.trackPeakHold.Location = new System.Drawing.Point(500, 8);
            this.trackPeakHold.Maximum = 1000;
            this.trackPeakHold.Name = "trackPeakHold";
            this.trackPeakHold.Size = new System.Drawing.Size(120, 24);
            this.trackPeakHold.TabIndex = 3;
            this.trackPeakHold.TickFrequency = 100;
            this.trackPeakHold.Value = 250;
            this.trackPeakHold.Scroll += new System.EventHandler(this.trackPeakHold_Scroll);
            // 
            // lblSmoothing
            // 
            this.lblSmoothing.AutoSize = true;
            this.lblSmoothing.ForeColor = System.Drawing.Color.LightGray;
            this.lblSmoothing.Location = new System.Drawing.Point(100, 14);
            this.lblSmoothing.Name = "lblSmoothing";
            this.lblSmoothing.Size = new System.Drawing.Size(95, 12);
            this.lblSmoothing.TabIndex = 2;
            this.lblSmoothing.Text = "Smoothing: 70%";
            // 
            // trackSmoothing
            // 
            this.trackSmoothing.AutoSize = false;
            this.trackSmoothing.Location = new System.Drawing.Point(200, 8);
            this.trackSmoothing.Maximum = 99;
            this.trackSmoothing.Name = "trackSmoothing";
            this.trackSmoothing.Size = new System.Drawing.Size(120, 24);
            this.trackSmoothing.TabIndex = 1;
            this.trackSmoothing.TickFrequency = 10;
            this.trackSmoothing.Value = 70;
            this.trackSmoothing.Scroll += new System.EventHandler(this.trackSmoothing_Scroll);
            // 
            // AudioAnalyzerForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.BackColor = System.Drawing.Color.FromArgb(((int)(((byte)(30)))), ((int)(((byte)(30)))), ((int)(((byte)(30)))));
            this.ClientSize = new System.Drawing.Size(704, 481);
            this.Controls.Add(this.panelSettings);
            this.DoubleBuffered = true;
            this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
            this.MinimumSize = new System.Drawing.Size(720, 520);
            this.Name = "AudioAnalyzerForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "Audio Analyzer";
            this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.AudioAnalyzerForm_FormClosing);
            this.Paint += new System.Windows.Forms.PaintEventHandler(this.AudioAnalyzerForm_Paint);
            this.Resize += new System.EventHandler(this.AudioAnalyzerForm_Resize);
            this.panelSettings.ResumeLayout(false);
            this.panelSettings.PerformLayout();
            ((System.ComponentModel.ISupportInitialize)(this.trackPeakHold)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.trackSmoothing)).EndInit();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Timer renderTimer;
        private System.Windows.Forms.Panel panelSettings;
        private System.Windows.Forms.Label lblSmoothing;
        private System.Windows.Forms.TrackBar trackSmoothing;
        private System.Windows.Forms.Label lblPeakHold;
        private System.Windows.Forms.TrackBar trackPeakHold;
    }
}