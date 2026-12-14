/**
 * @file HelpForm.Designer.cs
 * @brief Auto-generated code for the Help GUI form layout and component initialization.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This file contains the automated setup for Windows Forms controls (language selector,
 * section tree, and read-only content view).
 * It is managed by the Visual Studio Form Designer.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-14
 */

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    partial class HelpForm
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
            System.ComponentModel.ComponentResourceManager resources = new System.ComponentModel.ComponentResourceManager(typeof(HelpForm));
            this.panelHeader = new System.Windows.Forms.Panel();
            this.lblLanguage = new System.Windows.Forms.Label();
            this.cmbLanguage = new System.Windows.Forms.ComboBox();
            this.btnExpandAll = new System.Windows.Forms.Button();
            this.btnCollapseAll = new System.Windows.Forms.Button();
            this.btnGitHubIssues = new System.Windows.Forms.Button();
            this.splitContainer = new System.Windows.Forms.SplitContainer();
            this.treeViewSections = new System.Windows.Forms.TreeView();
            this.richTextBoxContent = new System.Windows.Forms.RichTextBox();
            ((System.ComponentModel.ISupportInitialize)(this.splitContainer)).BeginInit();
            this.splitContainer.Panel1.SuspendLayout();
            this.splitContainer.Panel2.SuspendLayout();
            this.splitContainer.SuspendLayout();
            this.panelHeader.SuspendLayout();
            this.SuspendLayout();
            // 
            // panelHeader
            // 
            this.panelHeader.Controls.Add(this.lblLanguage);
            this.panelHeader.Controls.Add(this.cmbLanguage);
            this.panelHeader.Controls.Add(this.btnExpandAll);
            this.panelHeader.Controls.Add(this.btnCollapseAll);
            this.panelHeader.Controls.Add(this.btnGitHubIssues);
            this.panelHeader.Dock = System.Windows.Forms.DockStyle.Top;
            this.panelHeader.Location = new System.Drawing.Point(0, 0);
            this.panelHeader.Name = "panelHeader";
            this.panelHeader.Size = new System.Drawing.Size(640, 40);
            this.panelHeader.TabIndex = 0;
            // 
            // lblLanguage
            // 
            this.lblLanguage.AutoSize = true;
            this.lblLanguage.Location = new System.Drawing.Point(9, 12);
            this.lblLanguage.Name = "lblLanguage";
            this.lblLanguage.Size = new System.Drawing.Size(33, 12);
            this.lblLanguage.TabIndex = 0;
            this.lblLanguage.Text = "언어:";
            // 
            // cmbLanguage
            // 
            this.cmbLanguage.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.cmbLanguage.FormattingEnabled = true;
            this.cmbLanguage.Location = new System.Drawing.Point(115, 9);
            this.cmbLanguage.Name = "cmbLanguage";
            this.cmbLanguage.Size = new System.Drawing.Size(130, 20);
            this.cmbLanguage.TabIndex = 1;
            // 
            // btnExpandAll
            // 
            this.btnExpandAll.Location = new System.Drawing.Point(255, 9);
            this.btnExpandAll.Name = "btnExpandAll";
            this.btnExpandAll.Size = new System.Drawing.Size(90, 23);
            this.btnExpandAll.TabIndex = 2;
            this.btnExpandAll.Text = "모두 펼치기";
            this.btnExpandAll.UseVisualStyleBackColor = true;
            // 
            // btnCollapseAll
            // 
            this.btnCollapseAll.Location = new System.Drawing.Point(355, 9);
            this.btnCollapseAll.Name = "btnCollapseAll";
            this.btnCollapseAll.Size = new System.Drawing.Size(90, 23);
            this.btnCollapseAll.TabIndex = 3;
            this.btnCollapseAll.Text = "모두 접기";
            this.btnCollapseAll.UseVisualStyleBackColor = true;
            // 
            // btnGitHubIssues
            // 
            this.btnGitHubIssues.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnGitHubIssues.Location = new System.Drawing.Point(501, 9);
            this.btnGitHubIssues.Name = "btnGitHubIssues";
            this.btnGitHubIssues.Size = new System.Drawing.Size(130, 23);
            this.btnGitHubIssues.TabIndex = 4;
            this.btnGitHubIssues.Text = "GitHub 피드백";
            this.btnGitHubIssues.UseVisualStyleBackColor = true;
            // 
            // splitContainer
            // 
            this.splitContainer.Dock = System.Windows.Forms.DockStyle.Fill;
            this.splitContainer.FixedPanel = System.Windows.Forms.FixedPanel.Panel1;
            this.splitContainer.Location = new System.Drawing.Point(0, 40);
            this.splitContainer.Name = "splitContainer";
            this.splitContainer.Panel1.Controls.Add(this.treeViewSections);
            this.splitContainer.Panel1MinSize = 180;
            this.splitContainer.Panel2.Controls.Add(this.richTextBoxContent);
            this.splitContainer.Panel2MinSize = 300;
            this.splitContainer.Size = new System.Drawing.Size(640, 320);
            this.splitContainer.SplitterDistance = 220;
            this.splitContainer.TabIndex = 1;
            // 
            // treeViewSections
            // 
            this.treeViewSections.Dock = System.Windows.Forms.DockStyle.Fill;
            this.treeViewSections.FullRowSelect = true;
            this.treeViewSections.HideSelection = false;
            this.treeViewSections.Location = new System.Drawing.Point(0, 0);
            this.treeViewSections.Name = "treeViewSections";
            this.treeViewSections.ShowLines = true;
            this.treeViewSections.ShowNodeToolTips = true;
            this.treeViewSections.ShowPlusMinus = true;
            this.treeViewSections.ShowRootLines = true;
            this.treeViewSections.Size = new System.Drawing.Size(220, 320);
            this.treeViewSections.TabIndex = 0;
            // 
            // richTextBoxContent
            // 
            this.richTextBoxContent.BackColor = System.Drawing.Color.White;
            this.richTextBoxContent.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.richTextBoxContent.DetectUrls = false;
            this.richTextBoxContent.Dock = System.Windows.Forms.DockStyle.Fill;
            this.richTextBoxContent.Location = new System.Drawing.Point(0, 0);
            this.richTextBoxContent.Name = "richTextBoxContent";
            this.richTextBoxContent.ReadOnly = true;
            this.richTextBoxContent.ScrollBars = System.Windows.Forms.RichTextBoxScrollBars.Vertical;
            this.richTextBoxContent.Size = new System.Drawing.Size(416, 320);
            this.richTextBoxContent.TabIndex = 0;
            this.richTextBoxContent.Text = "";
            this.richTextBoxContent.WordWrap = true;
            // 
            // HelpForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(640, 360);
            this.Controls.Add(this.splitContainer);
            this.Controls.Add(this.panelHeader);
            this.Icon = ((System.Drawing.Icon)(resources.GetObject("$this.Icon")));
            this.Name = "HelpForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "도움말(Help)";
            this.panelHeader.ResumeLayout(false);
            this.panelHeader.PerformLayout();
            this.splitContainer.Panel1.ResumeLayout(false);
            this.splitContainer.Panel2.ResumeLayout(false);
            this.splitContainer.ResumeLayout(false);
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        #endregion

        private System.Windows.Forms.Panel panelHeader;
        private System.Windows.Forms.Label lblLanguage;
        private System.Windows.Forms.ComboBox cmbLanguage;
        private System.Windows.Forms.Button btnExpandAll;
        private System.Windows.Forms.Button btnCollapseAll;
        private System.Windows.Forms.Button btnGitHubIssues;
        private System.Windows.Forms.SplitContainer splitContainer;
        private System.Windows.Forms.TreeView treeViewSections;
        private System.Windows.Forms.RichTextBox richTextBoxContent;
    }
}
