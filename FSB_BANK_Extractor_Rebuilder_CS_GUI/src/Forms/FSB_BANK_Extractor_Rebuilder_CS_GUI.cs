/**
* @file FSB_BANK_Extractor_Rebuilder_CS_GUI.cs
* @brief GUI tool for browsing, playing, extracting, and rebuilding audio in FMOD Sound Bank (.fsb) and Bank (.bank) files.
* @author (Github) IZH3b18 (https://github.com/IZH318)
*
* @details
* This application utilizes the FMOD Studio & Core API to analyze, preview, process, and modify FMOD audio containers.
* It provides a user-friendly interface to explore and alter the internal structures of .bank and .fsb files.
*
* Key Features:
*  - Advanced Analysis: Parses .bank files to identify and extract embedded .fsb containers and sub-sounds.
*  - Hybrid Parsing Engine: Supports modern FSB5 via FMOD API and legacy formats (FSB3, FSB4) 
*    through a custom binary parser for broad compatibility.
*  - Playback System: Integrated audio player with Seek, Loop, and Volume controls for previewing assets.
*  - Extraction: Converts proprietary FMOD audio streams into standard Waveform Audio (.wav) files.
*  - Rebuilding & Repacking: Replaces audio data within a .bank/.fsb file by rebuilding the entire FSB container.
*  - Workspace-based Workflow: Extracts all sub-sounds of a target FSB into a temporary workspace.
*  - Metadata Preservation: Saves original format, quality, and loop settings to a `manifest.json`.
*  - External Tool Integration: Utilizes the official `fsbankcl.exe` for robust and compatible FSB rebuilding.
*  - Intelligent Size Patching: Uses binary search to optimize compression quality, ensuring the rebuilt file fits within original limits.
*  - User Convenience: Supports Drag & Drop (Import/Export), Keyword Search, and Index-based selection tools.
*
* @acknowledgements
* This project was originally inspired by 'fsb_aud_extr.exe' from id-daemon (zenhax.com) and was re-implemented in C#.
* The implementation of the legacy FSB parser was also heavily guided by the logic of 'fsbext' v0.3.5, 
* the excellent work of Luigi Auriemma.
*
*  - Initial Inspiration: id-daemon (https://zenhax.com/viewtopic.php?t=1901)
*  - Legacy Parser Reference: Luigi Auriemma (http://aluigi.altervista.org/)
*    - GitHub Mirror: https://github.com/gdawg/fsbext
*    
* Technical Environment:
*  - FMOD Engine Version: v2.03.11 (Studio API minor release, build 158528)
*  - Architecture: Built as 'Any CPU' for native execution on both x86 and x64 platforms.
*  - Target Framework: .NET Framework 4.8
*  - Key Dependencies: Newtonsoft.Json
*  - Primary Test Platform: Windows 10 64-bit
*  - Last Update: 2025-12-15
*/

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD; // Core API
using FMOD.Studio; // Studio API
using Newtonsoft.Json; // Required for manifest generation.

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI : Form
    {
        #region 1. Configuration & Constants

        private const int FILE_READ_BUFFER_SIZE = 65536;
        private const int MAX_PARALLEL_FILES = 4;
        private const string FsBankClExecutable = "fsbankcl.exe";

        public static class ImageIndex
        {
            public const int File = 0;
            public const int Folder = 1;
            public const int Event = 2;
            public const int Param = 3;
            public const int Bus = 4;
            public const int Vca = 5;
            public const int Audio = 6;
        }

        private enum ExtractLocationMode { SameAsSource, CustomPath, AskEveryTime }

        // [MODIFIED] Application State Enum
        private enum ApplicationState { Idle, Loading, Extracting, Rebuilding }

        public const string AppVersion = "3.3.0";
        public const string AppLastUpdate = "2025-12-15";
        public const string AppDeveloper = "(GitHub) IZH318";
        public const string AppWebsite = "https://github.com/IZH318";

        public const string FmodApiVersion = "v2.03.11";
        public const string FmodBuildNumber = "158528";

        public static string FmodFullVersion => $"{FmodApiVersion} (Build {FmodBuildNumber})";

        #endregion

        #region 2. Fields: FMOD & State

        private readonly FmodManager _fmodManager;
        private readonly ExtractionService _extractionService;
        private readonly RebuildService _rebuildService;

        private NodeData _currentSelection = null;
        private List<TreeNode> _originalNodes = new List<TreeNode>();
        private List<string> _tempDirectories = new List<string>();

        private AudioAnalyzerForm _audioAnalyzer;

        private readonly System.Windows.Forms.Timer _mainUpdateTimer;
        private readonly System.Windows.Forms.Timer _searchDebounceTimer;
        private readonly Stopwatch _scanStopwatch = new Stopwatch();

        // [REPLACED] Replaced bool flags with ApplicationState enum
        private ApplicationState _currentState = ApplicationState.Idle;
        private volatile bool _isClosing = false;
        private bool _isUpdatingChecks = false;
        private bool _isDraggingSeek = false;

        private LogWriter _logger;
        private string _customExtractPath = string.Empty;

        #endregion

        #region 3. Initialization & Cleanup

        public FSB_BANK_Extractor_Rebuilder_CS_GUI()
        {
            InitializeComponent();
            CleanupOrphanedTempFiles();
            lvSearchResults.ContextMenuStrip = null;
            SetupIcons();

            InitializeUiLogic();

            _fmodManager = new FmodManager();
            _fmodManager.Initialize();

            _extractionService = new ExtractionService(_fmodManager.CoreSystem, _fmodManager.SyncLock);
            _rebuildService = new RebuildService(_fmodManager.CoreSystem, _fmodManager.SyncLock, _extractionService);

            treeViewInfo.AfterCheck += TreeViewInfo_AfterCheck;

            _mainUpdateTimer = new System.Windows.Forms.Timer { Interval = 33 };
            _mainUpdateTimer.Tick += MainUpdateTimer_Tick;
            _mainUpdateTimer.Start();

            _searchDebounceTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _searchDebounceTimer.Tick += SearchDebounceTimer_Tick;

            this.AllowDrop = true;
            this.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            this.DragDrop += MainForm_DragDropAsync;

            trackSeek.Minimum = 0;
            trackSeek.Maximum = 1000;
            chkLoop.CheckedChanged += chkLoop_CheckedChanged;

            this.KeyPreview = true;

            lvSearchResults.SelectedIndexChanged += LvSearchResults_SelectedIndexChanged;
            lvSearchResults.DoubleClick += LvSearchResults_DoubleClick;
            lvSearchResults.MouseClick += LvSearchResults_MouseClick;
            lvSearchResults.ColumnClick += LvSearchResults_ColumnClick;

            cmbExtractLocation.Items.AddRange(new object[] {
                "Same as source file",
                "Custom path",
                "Ask every time"
            });
            cmbExtractLocation.SelectedIndex = 0;
            cmbExtractLocation.SelectedIndexChanged += CmbExtractLocation_SelectedIndexChanged;

            SetApplicationState(ApplicationState.Idle);
        }

        private void InitializeUiLogic()
        {
            SetupAdditionalContextMenu();
            SetupManualBankLoader();
            SetupHelpMenu();
            SetupAnalyzerMenu();
        }

        private void SetupAdditionalContextMenu()
        {
            if (treeViewContextMenu != null)
            {
                if (playContextMenuItem != null) playContextMenuItem.Visible = false;
                if (stopContextMenuItem != null) stopContextMenuItem.Visible = false;

                ToolStripMenuItem selectAllItem = new ToolStripMenuItem("Select All");
                selectAllItem.Click += (s, e) => CheckAllInCurrentView();
                treeViewContextMenu.Items.Insert(0, selectAllItem);

                treeViewContextMenu.Items.Insert(1, new ToolStripSeparator());
                ToolStripMenuItem indexToolItem = new ToolStripMenuItem("Index Tools (Select/Jump)...");
                indexToolItem.Click += IndexToolItem_Click;
                treeViewContextMenu.Items.Insert(2, indexToolItem);

                treeViewContextMenu.Items.Insert(3, new ToolStripSeparator());
                ToolStripMenuItem rebuildItem = new ToolStripMenuItem("Rebuild Sound with fsbankcl...");
                rebuildItem.Click += rebuildSoundContextMenuItem_Click;
                treeViewContextMenu.Items.Insert(4, rebuildItem);
            }
        }

        private void SetupManualBankLoader()
        {
            ToolStripMenuItem manualLoadItem = new ToolStripMenuItem("Load Strings Bank (Manual)...");
            manualLoadItem.Click += (s, e) => LoadStringsBankManually();

            if (menuStrip1.Items.Count > 0 && menuStrip1.Items[0] is ToolStripMenuItem fileMenu)
            {
                fileMenu.DropDownItems.Insert(2, manualLoadItem);
            }
        }

        private void SetupHelpMenu()
        {
            if (menuStrip1 == null || menuStrip1.Items.Count == 0) return;

            if (menuStrip1.Items[0] is ToolStripMenuItem fileMenu)
            {
                ToolStripMenuItem helpItem = new ToolStripMenuItem("Help");
                helpItem.ShortcutKeys = Keys.F1;
                helpItem.Click += (s, e) => ShowHelpForm();

                ToolStripMenuItem aboutItem = new ToolStripMenuItem("About");
                aboutItem.Click += (s, e) => ShowAboutDialog();

                ToolStripSeparator separator = new ToolStripSeparator();
                int exitIndex = fileMenu.DropDownItems.IndexOf(exitToolStripMenuItem);

                if (exitIndex != -1)
                {
                    fileMenu.DropDownItems.Insert(exitIndex, helpItem);
                    fileMenu.DropDownItems.Insert(exitIndex + 1, aboutItem);
                    fileMenu.DropDownItems.Insert(exitIndex + 2, separator);
                }
                else
                {
                    fileMenu.DropDownItems.Add(new ToolStripSeparator());
                    fileMenu.DropDownItems.Add(helpItem);
                    fileMenu.DropDownItems.Add(aboutItem);
                }
            }
        }

        private void SetupAnalyzerMenu()
        {
            ToolStripMenuItem toolsMenu = null;
            foreach (ToolStripItem item in menuStrip1.Items)
            {
                if (item.Text == "Tools")
                {
                    toolsMenu = (ToolStripMenuItem)item;
                    break;
                }
            }

            if (toolsMenu == null)
            {
                toolsMenu = new ToolStripMenuItem("Tools");
                menuStrip1.Items.Insert(1, toolsMenu);
            }

            ToolStripMenuItem analyzerItem = new ToolStripMenuItem("Audio Analyzer...");
            analyzerItem.Click += (s, e) => ShowAudioAnalyzer();
            toolsMenu.DropDownItems.Add(analyzerItem);
        }

        private void ShowAudioAnalyzer()
        {
            if (_audioAnalyzer == null || _audioAnalyzer.IsDisposed)
            {
                _audioAnalyzer = new AudioAnalyzerForm();
                _audioAnalyzer.Show();

                if (_fmodManager.IsPlaying)
                {
                    _audioAnalyzer.AttachToAudio(
                        _fmodManager.CoreSystem,
                        _fmodManager.CurrentChannel,
                        _fmodManager.CurrentSound
                    );
                }
            }
            else
            {
                _audioAnalyzer.BringToFront();
            }
        }

        #endregion

        #region 4. UI Interaction & Input

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.F))
            {
                txtSearch.Focus();
                txtSearch.SelectAll();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        // [MODIFIED] Centralized UI state management method
        private void SetApplicationState(ApplicationState newState)
        {
            if (this.InvokeRequired)
            {
                this.Invoke(new Action(() => SetApplicationState(newState)));
                return;
            }

            _currentState = newState;

            switch (_currentState)
            {
                case ApplicationState.Idle:
                    SetUiState(true);
                    progressBar.Value = 0;
                    if (_scanStopwatch.IsRunning)
                    {
                        _scanStopwatch.Stop();
                        lblElapsedTime.Text = $"Elapsed: {_scanStopwatch.Elapsed:hh\\:mm\\:ss\\.ff}";
                    }
                    lblStatus.Text = "[READY] Waiting for next operation.";
                    break;

                case ApplicationState.Loading:
                case ApplicationState.Extracting:
                case ApplicationState.Rebuilding:
                    SetUiState(false);
                    progressBar.Style = ProgressBarStyle.Blocks;
                    progressBar.Value = 0;
                    _scanStopwatch.Restart();
                    break;
            }
        }

        private void SetUiState(bool enabled)
        {
            if (_isClosing || this.IsDisposed) return;

            menuStrip1.Enabled = enabled;
            panelPlayback.Enabled = enabled;
            treeViewInfo.Enabled = enabled;
            lvSearchResults.Enabled = enabled;
            listViewDetails.Enabled = enabled;
            panelSearch.Enabled = enabled;

            Cursor = enabled ? Cursors.Default : Cursors.WaitCursor;
        }

        private void MainUpdateTimer_Tick(object sender, EventArgs e)
        {
            if (_isClosing || this.IsDisposed) return;

            // [MODIFIED] Use state enum for checks
            if (_currentState == ApplicationState.Idle)
            {
                _fmodManager.Update();
                UpdatePlaybackStatus();
            }

            if (_currentState != ApplicationState.Idle)
            {
                TimeSpan ts = _scanStopwatch.Elapsed;
                lblElapsedTime.Text = $"Elapsed: {ts.Hours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds / 10:D2}";
            }
        }

        #endregion

        #region 5. File Analysis (Core Logic)

        private async void openFileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                OpenFileDialog ofd = new OpenFileDialog { Filter = "FMOD Files|*.bank;*.fsb", Multiselect = true };
                if (ofd.ShowDialog() == DialogResult.OK) await LoadContextAsync(ofd.FileNames);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"An unexpected error occurred: {ex.Message}", "Critical Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
        }

        private async void openFolderToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                FolderBrowserDialog fbd = new FolderBrowserDialog();
                if (fbd.ShowDialog() == DialogResult.OK) await LoadContextAsync(new string[] { fbd.SelectedPath });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"An unexpected error occurred: {ex.Message}", "Critical Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
        }

        private async void MainForm_DragDropAsync(object sender, DragEventArgs e)
        {
            try
            {
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0) await LoadContextAsync(files);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"An unexpected error occurred: {ex.Message}", "Critical Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
        }

        private async Task LoadContextAsync(IEnumerable<string> inputPaths)
        {
            _fmodManager.Stop();
            lblTime.Text = "00:00.000 / 00:00.000";
            txtSearch.Text = "";

            // [MODIFIED] Set state to Loading
            SetApplicationState(ApplicationState.Loading);
            lblStatus.Text = "[INITIALIZING] Preparing to load files...";

            treeViewInfo.BeginUpdate();
            treeViewInfo.Nodes.Clear();
            listViewDetails.Items.Clear();
            _originalNodes.Clear();
            lvSearchResults.Items.Clear();
            lvSearchResults.Visible = false;
            treeViewInfo.Visible = true;
            treeViewInfo.EndUpdate();

            if (_fmodManager.StudioSystem.isValid()) _fmodManager.StudioSystem.unloadAll();

            var failedFiles = new ConcurrentBag<(string FilePath, Exception ex)>();
            List<TreeNode> loadedNodes = new List<TreeNode>();

            try
            {
                var assetLoader = new AssetLoader(_fmodManager.StudioSystem, _fmodManager.CoreSystem, _fmodManager.SyncLock);
                var cts = new CancellationTokenSource();

                // [MODIFIED] Use Progress<T> for progress reporting
                var progressHandler = new Progress<ProgressReport>(report =>
                {
                    if (this.IsDisposed || !this.IsHandleCreated || _isClosing) return;
                    if (_currentState != ApplicationState.Loading) return; // Ignore late reports

                    lblStatus.Text = report.Status;
                    if (report.Percentage >= 0)
                    {
                        progressBar.Value = Math.Min(report.Percentage, 100);
                    }
                });

                var result = await assetLoader.LoadAssetsAsync(inputPaths, progressHandler, cts.Token);

                loadedNodes = result.Nodes;
                foreach (var failure in result.FailedFiles)
                {
                    failedFiles.Add(failure);
                }

                treeViewInfo.BeginUpdate();
                treeViewInfo.Nodes.AddRange(loadedNodes.ToArray());
                foreach (TreeNode n in treeViewInfo.Nodes) _originalNodes.Add(n);

                progressBar.Value = 100;
            }
            catch (Exception ex)
            {
                if (!_isClosing)
                {
                    failedFiles.Add(("<General Operation>", ex));
                    MessageBox.Show($"Error processing files: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (!_isClosing)
                {
                    if (!failedFiles.IsEmpty)
                    {
                        string logFileName = await LogOperationErrorAsync("File Loading", failedFiles);
                        MessageBox.Show(
                            this,
                            $"{failedFiles.Count} errors occurred during the file loading process.\n\n" +
                            $"All errors have been recorded in the following log file:\n" +
                            $"{logFileName}",
                            "File Load Error",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning
                        );
                    }

                    // [MODIFIED] Set state to Idle
                    SetApplicationState(ApplicationState.Idle);
                    lblStatus.Text = $"[READY] {loadedNodes.Count} files loaded. ({failedFiles.Count} failures)";

                    treeViewInfo.EndUpdate();
                }
            }
        }

        private void LoadStringsBankManually()
        {
            OpenFileDialog ofd = new OpenFileDialog
            {
                Filter = "FMOD Strings Bank|*.strings.bank",
                Title = "Select Strings Bank (e.g. Master.strings.bank)"
            };

            if (ofd.ShowDialog() == DialogResult.OK)
            {
                try
                {
                    if (_fmodManager.StudioSystem.isValid())
                    {
                        RESULT res = _fmodManager.StudioSystem.loadBankFile(ofd.FileName, LOAD_BANK_FLAGS.NORMAL, out Bank sb);
                        if (res == RESULT.OK || res == RESULT.ERR_EVENT_ALREADY_LOADED)
                        {
                            treeViewInfo.BeginUpdate();
                            RefreshNodeNamesRecursive(treeViewInfo.Nodes);
                            treeViewInfo.EndUpdate();
                            MessageBox.Show("Strings Bank loaded. Node names have been refreshed.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        else
                        {
                            Utilities.CheckFmodResult(res);
                        }
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Failed to load strings bank: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void RefreshNodeNamesRecursive(TreeNodeCollection nodes)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.Tag is NodeData data)
                {
                    string newName = null;
                    if (data is EventNode eventNode && eventNode.EventObject.isValid())
                    {
                        eventNode.EventObject.getPath(out string p);
                        if (!string.IsNullOrEmpty(p)) newName = p.Substring(p.LastIndexOf('/') + 1);
                    }
                    else if (data is BankNode bankNode && bankNode.BankObject.isValid())
                    {
                        bankNode.BankObject.getPath(out string p);
                        if (!string.IsNullOrEmpty(p)) newName = Path.GetFileName(p);
                    }
                    else if (data is BusNode busNode && busNode.BusObject.isValid())
                    {
                        busNode.BusObject.getPath(out string p);
                        if (!string.IsNullOrEmpty(p)) newName = p.Substring(p.LastIndexOf('/') + 1);
                    }

                    if (!string.IsNullOrEmpty(newName) && newName != node.Text)
                    {
                        node.Text = newName;
                    }
                }
                if (node.Nodes.Count > 0) RefreshNodeNamesRecursive(node.Nodes);
            }
        }

        #endregion

        #region 6. Playback Logic

        private void UpdatePlaybackStatus()
        {
            var (isPlaying, currentPos, totalLength) = _fmodManager.GetPlaybackStatus();
            btnPlay.Text = isPlaying ? "Pause (||)" : "Play (▶)";

            if (totalLength > 0)
            {
                lblTime.Text = $"{TimeSpan.FromMilliseconds(currentPos):mm\\:ss\\.fff} / {TimeSpan.FromMilliseconds(totalLength):mm\\:ss\\.fff}";

                if (!_isDraggingSeek)
                {
                    int newVal = (int)((float)currentPos / totalLength * 1000);
                    trackSeek.Value = Math.Min(Math.Max(0, newVal), 1000);
                }
            }
        }

        private void btnPlay_Click(object sender, EventArgs e) => TogglePause();

        private void btnStop_Click(object sender, EventArgs e) => _fmodManager.Stop();

        private void TogglePause()
        {
            if (!_fmodManager.TogglePause())
            {
                PlaySelection();
            }
        }

        private async void PlaySelection()
        {
            if (_currentSelection == null || _isClosing) return;

            float targetVolume = trackVol.Value / 100.0f;
            bool isLooping = chkLoop.Checked;

            lblStatus.Text = "[PLAYBACK] Loading audio stream...";

            try
            {
                await _fmodManager.PlaySelectionAsync(_currentSelection, targetVolume, isLooping, (core, channel, sound) =>
                {
                    if (_audioAnalyzer != null && !_audioAnalyzer.IsDisposed)
                    {
                        this.BeginInvoke(new Action(() =>
                        {
                            if (_audioAnalyzer != null && !_audioAnalyzer.IsDisposed)
                            {
                                _audioAnalyzer.AttachToAudio(core, channel, sound);
                            }
                        }));
                    }
                });

                if (_currentSelection is AudioDataNode adn)
                    lblStatus.Text = $"[PLAYBACK] Now Playing: {adn.CachedAudio.Name}";
                else if (_currentSelection is EventNode)
                    lblStatus.Text = "[PLAYBACK] Playing FMOD Event";
            }
            catch (Exception ex)
            {
                lblStatus.Text = $"[ERROR] Playback failed: {ex.Message}";
            }
        }

        private void trackVol_Scroll(object sender, EventArgs e)
        {
            lblVol.Text = $"Volume: {trackVol.Value}%";
            float vol = trackVol.Value / 100.0f;
            _fmodManager.SetVolume(vol);
        }

        private void trackSeek_MouseDown(object sender, MouseEventArgs e) => _isDraggingSeek = true;

        private void trackSeek_MouseUp(object sender, MouseEventArgs e)
        {
            uint totalLength = _fmodManager.GetPlaybackStatus().TotalLength;
            if (totalLength > 0)
            {
                uint newPos = (uint)((float)trackSeek.Value / 1000 * totalLength);
                _fmodManager.SetPosition(newPos);
            }
            _isDraggingSeek = false;
        }

        private void chkLoop_CheckedChanged(object sender, EventArgs e)
        {
            _fmodManager.SetLooping(chkLoop.Checked);
        }

        #endregion

        #region 7. Search Logic

        private void txtSearch_TextChanged(object sender, EventArgs e)
        {
            _searchDebounceTimer.Stop();
            _searchDebounceTimer.Start();
        }

        private async void SearchDebounceTimer_Tick(object sender, EventArgs e)
        {
            _searchDebounceTimer.Stop();
            await PerformSearchAsync(txtSearch.Text);
        }

        private async Task PerformSearchAsync(string query)
        {
            string lowerQuery = query.ToLower();

            if (string.IsNullOrWhiteSpace(lowerQuery))
            {
                lvSearchResults.Visible = false;
                treeViewInfo.Visible = true;
                return;
            }

            treeViewInfo.Visible = false;
            lvSearchResults.Visible = true;
            lvSearchResults.Items.Clear();
            lvSearchResults.Clear();
            lvSearchResults.Columns.Add("", 20, HorizontalAlignment.Center);
            lvSearchResults.Columns.Add("Name", 220);
            lvSearchResults.Columns.Add("Type", 80);
            lvSearchResults.Columns.Add("Path", 300);

            if (_originalNodes.Count > 0)
            {
                SetUiState(false);
                List<ListViewItem> results = await Task.Run(() =>
                {
                    List<ListViewItem> items = new List<ListViewItem>();
                    SearchNodesRecursiveToList(_originalNodes, lowerQuery, items);
                    return items;
                });
                SetUiState(true);
                lvSearchResults.BeginUpdate();
                lvSearchResults.Items.AddRange(results.ToArray());
                lvSearchResults.EndUpdate();
            }
        }

        private void SearchNodesRecursiveToList(IEnumerable<TreeNode> nodes, string query, List<ListViewItem> results)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.Text.ToLower().Contains(query))
                {
                    ListViewItem item = new ListViewItem("");
                    item.Checked = node.Checked;
                    item.SubItems.Add(node.Text);
                    string type = "Unknown";
                    if (node.Tag is NodeData data) type = data.Type.ToString();
                    item.SubItems.Add(type);
                    item.SubItems.Add(node.FullPath);
                    item.Tag = node;
                    results.Add(item);
                }

                if (node.Nodes.Count > 0) SearchNodesRecursiveToList(node.Nodes.Cast<TreeNode>(), query, results);
            }
        }

        #endregion

        #region 8. TreeView & Selection Logic

        private void TreeViewInfo_AfterCheck(object sender, TreeViewEventArgs e)
        {
            if (_isUpdatingChecks) return;
            _isUpdatingChecks = true;
            CheckAllChildren(e.Node, e.Node.Checked);
            _isUpdatingChecks = false;
        }

        private void CheckAllChildren(TreeNode node, bool isChecked)
        {
            foreach (TreeNode child in node.Nodes)
            {
                child.Checked = isChecked;
                CheckAllChildren(child, isChecked);
            }
        }

        private void treeViewInfo_NodeMouseClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                treeViewInfo.SelectedNode = e.Node;
                if (e.Node.Tag is NodeData data) SetupContextMenu(data);
            }
        }

        private void SetupContextMenu(NodeData data)
        {
            bool isAudio = data is AudioDataNode;
            bool isContainer = data is FsbFileNode || data is BankNode;
            bool hasGuid = data is EventNode || data is BankNode;

            extractContextMenuItem.Enabled = isAudio;

            var managerItem = treeViewContextMenu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(item => item.Text == "Rebuild Manager...");
            if (managerItem == null)
            {
                managerItem = new ToolStripMenuItem("Rebuild Manager...");
                managerItem.Click += RebuildManagerContextMenuItem_Click;
                treeViewContextMenu.Items.Insert(4, managerItem);
            }

            managerItem.Visible = true;
            managerItem.Enabled = (isContainer || isAudio);

            var legacyRebuildItem = treeViewContextMenu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(item => item.Text == "Rebuild Sound with fsbankcl...");
            if (legacyRebuildItem != null)
            {
                legacyRebuildItem.Visible = false;
            }

            copyGuidContextMenuItem.Enabled = hasGuid;
        }

        private void treeViewInfo_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (_isClosing) return;
            _fmodManager.Stop();
            _currentSelection = e.Node.Tag as NodeData;
            UpdateDetailsView();
        }

        private void treeViewInfo_NodeMouseDoubleClick(object sender, TreeNodeMouseClickEventArgs e) => PlaySelection();

        private void LvSearchResults_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (lvSearchResults.SelectedItems.Count > 0)
            {
                if (lvSearchResults.SelectedItems[0].Tag is TreeNode node)
                {
                    _currentSelection = node.Tag as NodeData;
                    UpdateDetailsView();
                }
            }
        }
        private void LvSearchResults_DoubleClick(object sender, EventArgs e)
        {
            if (lvSearchResults.SelectedItems.Count > 0) PlaySelection();
        }
        private void LvSearchResults_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                ListViewItem focusedItem = lvSearchResults.FocusedItem;
                if (focusedItem != null && focusedItem.Bounds.Contains(e.Location))
                {
                    TreeNode targetNode = focusedItem.Tag as TreeNode;
                    NodeData data = targetNode?.Tag as NodeData;

                    ContextMenuStrip searchMenu = new ContextMenuStrip();

                    ToolStripMenuItem selectAllItem = new ToolStripMenuItem("Select All");
                    selectAllItem.Click += (s, args) => CheckAllInCurrentView();
                    searchMenu.Items.Add(selectAllItem);
                    searchMenu.Items.Add(new ToolStripSeparator());

                    ToolStripMenuItem openLocItem = new ToolStripMenuItem("Open File Location");
                    openLocItem.Click += (s, args) =>
                    {
                        if (targetNode != null)
                        {
                            lvSearchResults.Visible = false;
                            treeViewInfo.Visible = true;
                            treeViewInfo.SelectedNode = targetNode;
                            targetNode.EnsureVisible();
                            treeViewInfo.Focus();
                        }
                    };
                    searchMenu.Items.Add(openLocItem);
                    searchMenu.Items.Add(new ToolStripSeparator());

                    ToolStripMenuItem extractItem = new ToolStripMenuItem("Extract This Item...");
                    if (data is AudioDataNode)
                    {
                        extractItem.Click += (s, args) =>
                        {
                            treeViewInfo.SelectedNode = targetNode;
                            extractContextMenuItem_Click(s, args);
                        };
                    }
                    else
                    {
                        extractItem.Enabled = false;
                    }
                    searchMenu.Items.Add(extractItem);

                    ToolStripMenuItem rebuildItem = new ToolStripMenuItem("Rebuild This Item...");
                    if (data is AudioDataNode)
                    {
                        rebuildItem.Click += (s, args) =>
                        {
                            _currentSelection = data;
                            rebuildSoundContextMenuItem_Click(s, args);
                        };
                    }
                    else
                    {
                        rebuildItem.Enabled = false;
                    }
                    searchMenu.Items.Add(rebuildItem);

                    searchMenu.Items.Add(new ToolStripSeparator());

                    ToolStripMenuItem copyName = new ToolStripMenuItem("Copy Name");
                    copyName.Click += (s, args) => Clipboard.SetText(targetNode != null ? targetNode.Text : focusedItem.Text);
                    searchMenu.Items.Add(copyName);

                    ToolStripMenuItem copyPath = new ToolStripMenuItem("Copy Path");
                    copyPath.Click += (s, args) => Clipboard.SetText(targetNode != null ? targetNode.FullPath : focusedItem.SubItems[3].Text);
                    searchMenu.Items.Add(copyPath);

                    ToolStripMenuItem copyGuid = new ToolStripMenuItem("Copy GUID");
                    bool hasGuid = false;
                    if (data != null)
                    {
                        if (data is EventNode eventNode && eventNode.EventObject.isValid())
                        {
                            eventNode.EventObject.getID(out GUID id);
                            copyGuid.Click += (s, args) => Clipboard.SetText(Utilities.GuidToString(id));
                            hasGuid = true;
                        }
                        else if (data is BankNode bankNode && bankNode.BankObject.isValid())
                        {
                            bankNode.BankObject.getID(out GUID id);
                            copyGuid.Click += (s, args) => Clipboard.SetText(Utilities.GuidToString(id));
                            hasGuid = true;
                        }
                    }
                    copyGuid.Enabled = hasGuid;
                    searchMenu.Items.Add(copyGuid);

                    searchMenu.Show(Cursor.Position);
                }
            }
        }
        private void LvSearchResults_ColumnClick(object sender, ColumnClickEventArgs e)
        {
            if (e.Column == 0) CheckAllInCurrentView();
        }
        private void CheckAllInCurrentView()
        {
            if (lvSearchResults.Visible)
            {
                bool anyUnchecked = false;
                foreach (ListViewItem item in lvSearchResults.Items) if (!item.Checked) { anyUnchecked = true; break; }

                lvSearchResults.BeginUpdate();
                foreach (ListViewItem item in lvSearchResults.Items) item.Checked = anyUnchecked;
                lvSearchResults.EndUpdate();
            }
            else
            {
                treeViewInfo.BeginUpdate();
                _isUpdatingChecks = true;
                bool anyUnchecked = false;
                foreach (TreeNode node in treeViewInfo.Nodes) if (!node.Checked) { anyUnchecked = true; break; }

                foreach (TreeNode node in treeViewInfo.Nodes)
                {
                    node.Checked = anyUnchecked;
                    CheckAllChildren(node, anyUnchecked);
                }
                _isUpdatingChecks = false;
                treeViewInfo.EndUpdate();
            }
        }

        #endregion

        #region 9. Details View & Properties

        private void UpdateDetailsView()
        {
            if (_currentSelection == null) return;

            listViewDetails.Items.Clear();
            listViewDetails.Groups.Clear();
            listViewDetails.BeginUpdate();

            List<KeyValuePair<string, string>> details = _currentSelection.GetDetails();

            foreach (var detail in details)
            {
                string groupName = detail.Key;
                string[] parts = detail.Value.Split(new[] { ':' }, 2);
                string propName = parts[0].Trim();
                string propValue = parts.Length > 1 ? parts[1].Trim() : "";

                AddDetailItem(groupName, propName, propValue);
            }

            listViewDetails.AutoResizeColumns(ColumnHeaderAutoResizeStyle.ColumnContent);
            listViewDetails.EndUpdate();

            uint len = 0;
            if (_currentSelection is AudioDataNode audioNode)
            {
                len = audioNode.CachedAudio.LengthMs;
            }
            else if (_currentSelection is EventNode eventNode && eventNode.EventObject.isValid())
            {
                eventNode.EventObject.getLength(out int l);
                len = (uint)l;
            }

            _fmodManager.SetCurrentTotalLength(len);
            lblTime.Text = $"00:00.000 / {TimeSpan.FromMilliseconds(len):mm\\:ss\\.fff}";

            if (chkAutoPlay.Checked) PlaySelection();
        }

        private void AddDetailItem(string groupName, string propName, string value)
        {
            ListViewGroup grp = listViewDetails.Groups.Cast<ListViewGroup>().FirstOrDefault(x => x.Header == groupName);
            if (grp == null)
            {
                grp = new ListViewGroup(groupName, groupName);
                listViewDetails.Groups.Add(grp);
            }
            var item = new ListViewItem(new[] { groupName, propName, value }) { Group = grp };
            listViewDetails.Items.Add(item);
        }

        #endregion

        #region 10. Export, Extraction & Rebuilding

        private async void exportCsvToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                if (treeViewInfo.Nodes.Count == 0)
                {
                    MessageBox.Show("Nothing to export.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                string defaultName = $"FmodExport_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.csv";
                SaveFileDialog sfd = new SaveFileDialog { Filter = "CSV|*.csv", FileName = defaultName };

                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    await _extractionService.ExportToCsvAsync(treeViewInfo.Nodes, sfd.FileName);
                    MessageBox.Show("Export Completed Successfully.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"An unexpected error occurred while exporting to CSV: {ex.Message}", "Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
        }

        private void extractCheckedToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                PerformExtractionAsync(onlyChecked: true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"An unexpected error occurred during extraction: {ex.Message}", "Extraction Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
        }

        private void extractAllToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                PerformExtractionAsync(onlyChecked: false);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"An unexpected error occurred during extraction: {ex.Message}", "Extraction Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
        }

        private void exitToolStripMenuItem_Click(object sender, EventArgs e) => Close();

        private void CmbExtractLocation_SelectedIndexChanged(object sender, EventArgs e)
        {
            int previousIndex = (cmbExtractLocation.Tag is int idx) ? idx : 0;
            var selectedMode = (ExtractLocationMode)cmbExtractLocation.SelectedIndex;

            if (selectedMode == ExtractLocationMode.CustomPath)
            {
                using (var fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "Select a custom folder for all future extractions.";
                    if (!string.IsNullOrEmpty(_customExtractPath) && Directory.Exists(_customExtractPath))
                    {
                        fbd.SelectedPath = _customExtractPath;
                    }
                    if (fbd.ShowDialog() == DialogResult.OK)
                    {
                        _customExtractPath = fbd.SelectedPath;
                        lblStatus.Text = $"[INFO] Custom extraction path set to: {_customExtractPath}";
                        cmbExtractLocation.Tag = (int)selectedMode;
                    }
                    else
                    {
                        lblStatus.Text = "[INFO] Custom path selection cancelled.";
                        cmbExtractLocation.SelectedIndex = previousIndex;
                    }
                }
            }
            else
            {
                cmbExtractLocation.Tag = (int)selectedMode;
            }
        }

        private async Task<string> GetBasePathForExtractionAsync()
        {
            var selectedMode = (ExtractLocationMode)cmbExtractLocation.SelectedIndex;
            string basePath = null;

            switch (selectedMode)
            {
                case ExtractLocationMode.AskEveryTime:
                    using (var fbd = new FolderBrowserDialog())
                    {
                        if (fbd.ShowDialog() == DialogResult.OK)
                        {
                            basePath = fbd.SelectedPath;
                        }
                    }
                    break;

                case ExtractLocationMode.CustomPath:
                    if (string.IsNullOrEmpty(_customExtractPath) || !Directory.Exists(_customExtractPath))
                    {
                        MessageBox.Show("The previously set custom path is no longer valid. Please select a new one.", "Invalid Path", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        CmbExtractLocation_SelectedIndexChanged(null, null);

                        if (string.IsNullOrEmpty(_customExtractPath) || !Directory.Exists(_customExtractPath))
                        {
                            basePath = null;
                        }
                        else
                        {
                            basePath = _customExtractPath;
                        }
                    }
                    else
                    {
                        basePath = _customExtractPath;
                    }
                    break;

                case ExtractLocationMode.SameAsSource:
                    return "##SAME_AS_SOURCE##";
            }

            if ((selectedMode == ExtractLocationMode.AskEveryTime || selectedMode == ExtractLocationMode.CustomPath) && string.IsNullOrEmpty(basePath))
            {
                lblStatus.Text = "[CANCELLED] Extraction cancelled by user.";
                return null;
            }

            return basePath;
        }

        private async void PerformExtractionAsync(bool onlyChecked)
        {
            List<TreeNode> extractList = new List<TreeNode>();
            if (onlyChecked == false)
            {
                FindCheckedAudioNodesRecursive(_originalNodes, extractList, false);
            }
            else
            {
                if (lvSearchResults.Visible)
                {
                    foreach (ListViewItem item in lvSearchResults.CheckedItems)
                    {
                        if (item.Tag is TreeNode node && node.Tag is AudioDataNode)
                        {
                            extractList.Add(node);
                        }
                    }
                }
                else
                {
                    if (treeViewInfo.Nodes.Count == 0) return;
                    FindCheckedAudioNodesRecursive(treeViewInfo.Nodes, extractList, true);
                }
            }

            if (extractList.Count == 0)
            {
                MessageBox.Show("No audio items selected for extraction.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string userSelectedPath = await GetBasePathForExtractionAsync();
            if (userSelectedPath == null) return;

            string reportRootPath = userSelectedPath;
            if (reportRootPath == "##SAME_AS_SOURCE##")
            {
                if (extractList.Count > 0 && extractList[0].Tag is AudioDataNode firstData)
                    reportRootPath = Path.GetDirectoryName(firstData.CachedAudio.SourcePath);
                else
                    reportRootPath = Directory.GetCurrentDirectory();
            }

            _fmodManager.Stop();

            // [MODIFIED] Set state to Extracting
            SetApplicationState(ApplicationState.Extracting);

            _extractionService.SetTotalFilesForSession(extractList.Count);

            // [MODIFIED] Use Progress<T> for progress reporting
            var progressHandler = new Progress<ProgressReport>(report =>
            {
                if (this.IsDisposed || !this.IsHandleCreated || _isClosing) return;
                if (_currentState != ApplicationState.Extracting) return; // Ignore late reports

                lblStatus.Text = report.Status;
                if (report.Percentage >= 0)
                {
                    progressBar.Value = Math.Min(report.Percentage, 100);
                }
            });

            var (successCount, failCount, totalBytes) = await _extractionService.ExtractAsync(
                extractList,
                userSelectedPath,
                chkVerboseLog.Checked,
                progressHandler
            );

            progressBar.Value = 100;

            // [MODIFIED] Set state to Idle
            SetApplicationState(ApplicationState.Idle);
            lblStatus.Text = $"[COMPLETE] Extraction finished. Success: {successCount}, Failed: {failCount}";

            string reportMessage = $"Process Complete!\n\n" +
                                   $"Total Processed: {extractList.Count}\n" +
                                   $"Success: {successCount}\n" +
                                   $"Failed: {failCount}\n\n" +
                                   $"Elapsed Time: {_scanStopwatch.Elapsed:hh\\:mm\\:ss\\.ff}\n\n" +
                                   $"Output Location:\n{reportRootPath}";

            MessageBoxIcon icon = failCount > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information;
            MessageBox.Show(reportMessage, "Extraction Report", MessageBoxButtons.OK, icon);

            SetApplicationState(ApplicationState.Idle); // Reset UI fully
        }

        private void FindCheckedAudioNodesRecursive(System.Collections.IEnumerable nodes, List<TreeNode> foundNodes, bool onlyChecked)
        {
            foreach (TreeNode n in nodes)
            {
                if (n.Tag is AudioDataNode && (!onlyChecked || n.Checked))
                {
                    foundNodes.Add(n);
                }
                if (n.Nodes.Count > 0)
                {
                    FindCheckedAudioNodesRecursive(n.Nodes, foundNodes, onlyChecked);
                }
            }
        }

        #endregion

        #region 11. Context Menus & Dialogs

        private void expandAllToolStripMenuItem_Click(object sender, EventArgs e) => treeViewInfo.ExpandAll();

        private void collapseAllToolStripMenuItem_Click(object sender, EventArgs e) => treeViewInfo.CollapseAll();

        private void copyNameContextMenuItem_Click(object sender, EventArgs e)
        {
            if (treeViewInfo.SelectedNode != null) Clipboard.SetText(treeViewInfo.SelectedNode.Text);
        }

        private void copyPathContextMenuItem_Click(object sender, EventArgs e)
        {
            if (treeViewInfo.SelectedNode != null) Clipboard.SetText(treeViewInfo.SelectedNode.FullPath);
        }

        private void copyGuidContextMenuItem_Click(object sender, EventArgs e)
        {
            if (treeViewInfo.SelectedNode?.Tag is NodeData d)
            {
                if (d is EventNode eventNode && eventNode.EventObject.isValid())
                {
                    eventNode.EventObject.getID(out GUID id);
                    Clipboard.SetText(Utilities.GuidToString(id));
                }
                else if (d is BankNode bankNode && bankNode.BankObject.isValid())
                {
                    bankNode.BankObject.getID(out GUID id);
                    Clipboard.SetText(Utilities.GuidToString(id));
                }
            }
        }

        private void playContextMenuItem_Click(object sender, EventArgs e) => TogglePause();

        private void stopContextMenuItem_Click(object sender, EventArgs e) => _fmodManager.Stop();

        private async void extractContextMenuItem_Click(object sender, EventArgs e)
        {
            var selectedNode = treeViewInfo.SelectedNode;
            string finalFilePath = string.Empty;
            LogWriter localLogger = null;

            try
            {
                if (selectedNode?.Tag is AudioDataNode data)
                {
                    using (var sfd = new SaveFileDialog())
                    {
                        sfd.Title = "Save Audio File";
                        sfd.Filter = "WAV File|*.wav";
                        sfd.FileName = Utilities.SanitizeFileName(selectedNode.Text) + ".wav";

                        if (sfd.ShowDialog() == DialogResult.OK)
                        {
                            finalFilePath = sfd.FileName;
                            string outputDir = Path.GetDirectoryName(finalFilePath);

                            if (chkVerboseLog.Checked)
                            {
                                string logFile = Path.Combine(outputDir, $"ExtractionLog_Single_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log");
                                localLogger = new LogWriter(logFile);

                                localLogger.WriteRaw("================================================================");
                                localLogger.WriteRaw($"[SESSION] Single File Extraction Log Started");
                                localLogger.WriteRaw("================================================================");
                                localLogger.WriteRaw($"[TOOL]    App Version: {AppVersion} ({AppLastUpdate})");
                                localLogger.WriteRaw($"[ENGINE]  FMOD API:    {FmodFullVersion}");
                                localLogger.WriteRaw($"[SOURCE]  File:        {data.CachedAudio.SourcePath}");
                                localLogger.WriteRaw($"[SOURCE]  Sound:       {data.CachedAudio.Name} (Index: {data.CachedAudio.Index})");
                                localLogger.WriteRaw($"[TARGET]  Output Path: {finalFilePath}");
                                localLogger.WriteRaw("================================================================");
                                localLogger.WriteRaw("");
                                localLogger.WriteRaw("Timestamp\tLevel\tSourceFile\tEventName\tResult\tFormat\tLoopRange(ms)\tDataOffset\tDuration(ms)\tOutputPath\tTimeTaken(ms)");
                            }

                            SetUiState(false);
                            lblStatus.Text = $"[EXTRACTING] Processing {Path.GetFileName(finalFilePath)}...";
                            Application.DoEvents();

                            Stopwatch sw = Stopwatch.StartNew();

                            long bytesWritten = await _extractionService.ExtractSingleWavAsync(data.CachedAudio, finalFilePath);

                            sw.Stop();

                            if (bytesWritten >= 0)
                            {
                                if (localLogger != null)
                                {
                                    var info = data.CachedAudio;
                                    var details = data.GetDetails();

                                    string GetVal(string g, string p) => details.FirstOrDefault(d => d.Key.Equals(g, StringComparison.OrdinalIgnoreCase) && d.Value.StartsWith(p, StringComparison.OrdinalIgnoreCase)).Value?.Split(new[] { ':' }, 2).Skip(1).FirstOrDefault()?.Trim() ?? "N/A";

                                    string formatInfo = $"{GetVal("Format", "Encoding")}/{info.Channels}ch/{info.Bits}bit";
                                    string loopInfo = GetVal("Looping", "Loop Range (ms)");
                                    string offsetInfo = $"0x{info.DataOffset:X}";

                                    localLogger.LogTSV(LogWriter.LogLevel.INFO,
                                        Path.GetFileName(info.SourcePath),
                                        info.Name,
                                        "OK",
                                        formatInfo,
                                        loopInfo,
                                        offsetInfo,
                                        info.LengthMs.ToString(),
                                        finalFilePath,
                                        sw.ElapsedMilliseconds.ToString());
                                }

                                SetUiState(true);
                                lblStatus.Text = "[COMPLETE] Single file extraction finished.";
                                MessageBox.Show($"File successfully saved to:\n{finalFilePath}", "Extraction Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }
                            else
                            {
                                SetUiState(true);
                                lblStatus.Text = "[ERROR] Extraction failed.";
                                MessageBox.Show("Failed to extract audio file.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                SetUiState(true);
                lblStatus.Text = "[ERROR] Exception occurred during extraction.";

                localLogger?.WriteRaw($"[ERROR] An exception occurred during extraction.");
                localLogger?.WriteRaw($"[ERROR] Message: {ex.Message}");
                localLogger?.WriteRaw($"[ERROR] Stack Trace: {ex.StackTrace}");

                string context = $"Single file extraction of '{(selectedNode != null ? selectedNode.FullPath : "Unknown")}' to '{(string.IsNullOrEmpty(finalFilePath) ? "N/A" : finalFilePath)}'";
                string logFilePath = await LogOperationErrorAsync("Single File Extraction", new[] { (context, ex) });

                string userMessage = "An unexpected error occurred during extraction.\n\n" +
                                     $"Technical details have been saved to the log file:\n{Path.GetFileName(logFilePath)}";
                MessageBox.Show(this, userMessage, "Extraction Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                localLogger?.Dispose();
            }
        }

        private async void RebuildManagerContextMenuItem_Click(object sender, EventArgs e)
        {
            TreeNode selectedNode = treeViewInfo.SelectedNode;
            if (selectedNode == null) return;

            if (!File.Exists(FsBankClExecutable))
            {
                MessageBox.Show($"Rebuild tool '{FsBankClExecutable}' not found in the application directory.\nPlease place it alongside the extractor.", "Tool Not Found", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            List<AudioInfo> audioList = new List<AudioInfo>();
            AudioDataNode refNodeData = null;

            if (selectedNode.Tag is AudioDataNode singleAudio)
            {
                audioList.Add(singleAudio.CachedAudio);
                refNodeData = singleAudio;
            }
            else if (selectedNode.Tag is NodeData)
            {
                void CollectAudio(TreeNode parent)
                {
                    foreach (TreeNode child in parent.Nodes)
                    {
                        if (child.Tag is AudioDataNode aNode)
                        {
                            audioList.Add(aNode.CachedAudio);
                            if (refNodeData == null) refNodeData = aNode;
                        }
                        if (child.Nodes.Count > 0) CollectAudio(child);
                    }
                }
                CollectAudio(selectedNode);
            }

            if (audioList.Count == 0 || refNodeData == null)
            {
                MessageBox.Show("No audio files found in selection to rebuild.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            char fsbVersion = Utilities.GetFsbVersion(refNodeData.CachedAudio.SourcePath, refNodeData.FsbChunkOffset);
            if (fsbVersion != '5')
            {
                MessageBox.Show($"Rebuilding is only supported for FSB5 format files.\nThe selected container appears to be FSB version '{fsbVersion}'.", "Unsupported Format", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string bankName = Path.GetFileName(refNodeData.CachedAudio.SourcePath);
            string fsbName = "";

            TreeNode parentNode = selectedNode;
            if (selectedNode.Tag is AudioDataNode) parentNode = selectedNode.Parent;

            if (parentNode != null && parentNode.Tag is FsbFileNode)
            {
                fsbName = parentNode.Text;
            }
            else if (selectedNode.Tag is FsbFileNode)
            {
                fsbName = selectedNode.Text;
            }

            string displayTargetName = string.IsNullOrEmpty(fsbName) ? bankName : $"{bankName} / {fsbName}";

            using (var mgr = new RebuildManagerForm(displayTargetName, audioList, _fmodManager.CoreSystem, _fmodManager.SyncLock))
            {
                if (mgr.ShowDialog(this) == DialogResult.OK)
                {
                    var batchList = mgr.ResultBatchItems;
                    var options = mgr.ResultOptions;

                    if (batchList.Count == 0) return;

                    SaveFileDialog sfd = new SaveFileDialog
                    {
                        Filter = "FMOD Files|*.bank;*.fsb",
                        FileName = bankName
                    };
                    if (sfd.ShowDialog(this) != DialogResult.OK) return;

                    ExecuteBatchRebuild(refNodeData, batchList, sfd.FileName, options);
                }
            }
        }

        private void rebuildSoundContextMenuItem_Click(object sender, EventArgs e)
        {
            if (!(_currentSelection is AudioDataNode audioNode))
            {
                MessageBox.Show("Please select an audio file.", "Invalid Selection", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!File.Exists(FsBankClExecutable))
            {
                MessageBox.Show($"Rebuild tool '{FsBankClExecutable}' not found.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            char fsbVersion = Utilities.GetFsbVersion(audioNode.CachedAudio.SourcePath, audioNode.FsbChunkOffset);
            if (fsbVersion != '5')
            {
                MessageBox.Show($"Rebuilding is only supported for FSB5 format files.\nThe selected audio is from an FSB version '{fsbVersion}' container.", "Unsupported Format", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var audioList = new List<AudioInfo> { audioNode.CachedAudio };
            string containerName = Path.GetFileName(audioNode.CachedAudio.SourcePath);

            using (var mgr = new RebuildManagerForm(containerName, audioList, _fmodManager.CoreSystem, _fmodManager.SyncLock))
            {
                if (mgr.ShowDialog(this) == DialogResult.OK)
                {
                    var batchList = mgr.ResultBatchItems;
                    var options = mgr.ResultOptions;

                    if (batchList.Count == 0) return;

                    SaveFileDialog sfd = new SaveFileDialog
                    {
                        Filter = "FMOD Files|*.bank;*.fsb",
                        FileName = containerName
                    };

                    if (sfd.ShowDialog(this) != DialogResult.OK) return;

                    ExecuteBatchRebuild(audioNode, batchList, sfd.FileName, options);
                }
            }
        }

        private async void ExecuteBatchRebuild(AudioDataNode refNode, List<BatchItem> batchList, string savePath, RebuildOptions options)
        {
            _fmodManager.Stop();
            SetApplicationState(ApplicationState.Rebuilding);
            lblStatus.Text = "[INITIALIZING] Starting rebuild process...";

            if (chkVerboseLog.Checked)
            {
                try
                {
                    string outputDir = Path.GetDirectoryName(savePath);
                    string logFileName = $"RebuildLog_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log";
                    string logPath = Path.Combine(outputDir, logFileName);
                    _logger = new LogWriter(logPath);

                    _logger.WriteRaw("================================================================");
                    _logger.WriteRaw($"[SESSION] Rebuild Log Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                    _logger.WriteRaw("================================================================");
                    _logger.WriteRaw($"[TOOL]    App Version:     {AppVersion} ({AppLastUpdate})");
                    _logger.WriteRaw($"[ENGINE]  FMOD API:        {FmodFullVersion}");
                    _logger.WriteRaw($"[SYSTEM]  OS Version:      {Environment.OSVersion}");
                    _logger.WriteRaw($"[SOURCE]  Reference File:  {refNode.CachedAudio.SourcePath}");
                    _logger.WriteRaw($"[TARGET]  Output Path:     {savePath}");
                    _logger.WriteRaw($"[CONFIG]  Encoding:        {options.EncodingFormat}");
                    _logger.WriteRaw($"[QUEUE]   Files to Patch:  {batchList.Count}");
                    _logger.WriteRaw("================================================================");
                    _logger.WriteRaw("");
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to initialize logger: {ex.Message}");
                }
            }

            bool success = false;
            string workspacePath = null;

            try
            {
                var progressHandler = new Progress<ProgressReport>(report =>
                {
                    if (this.IsDisposed || !this.IsHandleCreated || _isClosing) return;
                    if (_currentState != ApplicationState.Rebuilding) return;

                    lblStatus.Text = report.Status;
                    if (report.Percentage >= 0)
                    {
                        progressBar.Value = Math.Min(report.Percentage, 100);
                    }
                    _logger?.WriteRaw($"[STATUS] {report.Status}");
                });

                var result = await _rebuildService.RebuildAsync(
                    refNode, batchList, savePath, options,
                    progressHandler,
                    forceOversize: false
                );

                workspacePath = result.WorkspacePath;

                if (result.Status == RebuildStatus.OversizedConfirmationNeeded)
                {
                    string warningMessage = "Rebuild Warning: The resulting file is larger than the original.\n\n" +
                                            $" • Original Size: {result.OriginalFsbSize} bytes\n" +
                                            $" • New Size:      {result.NewFsbSize} bytes (+{result.NewFsbSize - result.OriginalFsbSize} bytes)\n\n" +
                                            "Patching this oversized FSB into a .bank file will likely corrupt it.\n" +
                                            "This is only safe if you are saving it as a standalone .fsb file.\n\n" +
                                            "Do you want to proceed and save the oversized file?";

                    if (MessageBox.Show(this, warningMessage, "Oversized File Warning", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    {
                        lblStatus.Text = "[CONFIRMED] Retrying build with oversized file...";
                        Application.DoEvents();

                        result = await _rebuildService.RebuildAsync(
                            refNode, batchList, savePath, options,
                            progressHandler,
                            forceOversize: true
                        );
                    }
                    else
                    {
                        result.Status = RebuildStatus.CancelledByUser;
                        lblStatus.Text = "[CANCELLED] Rebuild cancelled by user.";
                    }
                }

                success = result.Success;

                if (!success && result.Status != RebuildStatus.CancelledByUser)
                {
                    _logger?.WriteRaw($"[ERROR] Rebuild failed. Reason: {result.Message}");
                }
            }
            catch (Exception ex)
            {
                string logFile = await LogOperationErrorAsync("Rebuild Process", new[] { ("Batch Operation", ex) });
                MessageBox.Show($"A critical error occurred during the rebuild process.\n\nDetails have been saved to:\n{logFile}", "Rebuild Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                if (workspacePath != null && Directory.Exists(workspacePath))
                {
                    try { await Task.Run(() => Directory.Delete(workspacePath, true)); }
                    catch (Exception cleanupEx) { System.Diagnostics.Debug.WriteLine($"Failed to clean up workspace '{workspacePath}': {cleanupEx.Message}"); }
                }

                progressBar.Value = success ? 100 : 0;
                SetApplicationState(ApplicationState.Idle);
                lblStatus.Text = success ? "[COMPLETE] Rebuild successful." : "[ERROR] Rebuild failed or was cancelled.";

                if (success)
                {
                    MessageBox.Show($"Rebuild Complete!\n\nSaved to: {savePath}", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    SetApplicationState(ApplicationState.Idle);
                }

                _logger?.WriteRaw("[INFO] Forcing garbage collection to release memory...");
                GC.Collect();
                GC.WaitForPendingFinalizers();
                _logger?.WriteRaw("[INFO] Memory released.");
            }
        }

        private void IndexToolItem_Click(object sender, EventArgs e)
        {
            TreeNode targetNode = treeViewInfo.SelectedNode;
            if (targetNode == null) return;

            if (targetNode.Tag is AudioDataNode)
            {
                targetNode = targetNode.Parent;
            }

            bool isValidContainer = false;
            if (targetNode.Tag is BankNode || targetNode.Tag is FsbFileNode)
            {
                foreach (TreeNode child in targetNode.Nodes)
                {
                    if (child.Tag is AudioDataNode)
                    {
                        isValidContainer = true;
                        break;
                    }
                }
            }

            if (!isValidContainer)
            {
                MessageBox.Show("Please select a file/folder that directly contains audio files.\n(e.g., an FSB node or a Bank node with audio)",
                    "Invalid Selection", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using (var form = new IndexToolForm())
            {
                if (form.ShowDialog() == DialogResult.OK)
                {
                    string input = form.InputString;
                    if (form.IsJumpMode)
                    {
                        int target = ExtractFirstNumber(input);
                        if (target != -1) PerformJumpToIndex(targetNode, target);
                        else MessageBox.Show("Invalid number format for Jump.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                    else
                    {
                        HashSet<int> targets = ParseRangeString(input);
                        PerformSmartSelect(targetNode, targets);
                    }
                }
            }
        }

        private int ExtractFirstNumber(string input)
        {
            var match = System.Text.RegularExpressions.Regex.Match(input, @"\d+");
            if (match.Success && int.TryParse(match.Value, out int val)) return val;
            return -1;
        }

        private HashSet<int> ParseRangeString(string input)
        {
            HashSet<int> result = new HashSet<int>();
            string[] parts = input.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (string part in parts)
            {
                string p = part.Trim();
                if (string.IsNullOrEmpty(p)) continue;

                if (p.Contains("-"))
                {
                    string[] rangeParts = p.Split('-');
                    if (rangeParts.Length >= 2 &&
                        int.TryParse(rangeParts[0], out int start) &&
                        int.TryParse(rangeParts[1], out int end))
                    {
                        int min = Math.Min(start, end);
                        int max = Math.Max(start, end);
                        for (int i = min; i <= max; i++) result.Add(i);
                    }
                }
                else
                {
                    if (int.TryParse(p, out int val)) result.Add(val);
                }
            }
            return result;
        }

        private void PerformJumpToIndex(TreeNode parent, int targetIndex)
        {
            foreach (TreeNode node in parent.Nodes)
            {
                if (node.Tag is AudioDataNode nd)
                {
                    if (nd.CachedAudio.Index == targetIndex)
                    {
                        treeViewInfo.SelectedNode = node;
                        node.EnsureVisible();
                        treeViewInfo.Focus();
                        return;
                    }
                }
            }
            MessageBox.Show($"Index {targetIndex} not found in this file.", "Not Found", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void PerformSmartSelect(TreeNode parent, HashSet<int> targets)
        {
            treeViewInfo.BeginUpdate();
            int count = 0;
            foreach (TreeNode node in parent.Nodes)
            {
                if (node.Tag is AudioDataNode nd)
                {
                    if (targets.Contains(nd.CachedAudio.Index))
                    {
                        node.Checked = true;
                        count++;
                    }
                }
            }
            treeViewInfo.EndUpdate();
            MessageBox.Show($"{count} items selected.", "Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void ShowHelpForm()
        {
            using (HelpForm helpForm = new HelpForm())
            {
                helpForm.ShowDialog(this);
            }
        }

        private void ShowAboutDialog()
        {
            string copyrightYear = AppLastUpdate.Length >= 4 ? AppLastUpdate.Substring(0, 4) : DateTime.Now.Year.ToString();
            MessageBox.Show($"FSB/BANK Extractor & Rebuilder (GUI)\n" +
                $"Version: {AppVersion}\n" +
                $"Update: {AppLastUpdate}\n\n" +
                $"Developer: {AppDeveloper}\n" +
                $"Website: {AppWebsite}\n\n" +
                $"Using FMOD Studio API version {FmodApiVersion}\n" +
                $" - Studio API minor release (build {FmodBuildNumber})\n\n" +
                $"© {copyrightYear} {AppDeveloper}. All rights reserved.", "Program Information");
        }

        #endregion

        #region 12. Helper Methods & Classes

        private async Task<string> LogOperationErrorAsync(string operationName, IEnumerable<(string Context, Exception ex)> failedItems)
        {
            string logFileName = $"ErrorLog_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.log";
            string logFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, logFileName);
            var sb = new StringBuilder();

            try
            {
                sb.AppendLine($"===== FSB/BANK Extractor - {operationName} Error Log =====");
                sb.AppendLine($"Timestamp: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine($"Program Version: {AppVersion}");
                sb.AppendLine($"Operating System: {Environment.OSVersion}");
                sb.AppendLine($"FMOD Engine Version: {FmodFullVersion}");
                sb.AppendLine("----------------------------------------");
                sb.AppendLine();
                sb.AppendLine($"Total Errors: {failedItems.Count()}");
                sb.AppendLine();

                int errorCount = 1;
                foreach (var (context, ex) in failedItems)
                {
                    sb.AppendLine($"--- Error #{errorCount++} ---");
                    sb.AppendLine($"Context/Source: {context}");
                    sb.AppendLine($"Exception Type: {ex.GetType().Name}");
                    sb.AppendLine($"Message: {ex.Message}");
                    sb.AppendLine("Stack Trace:");
                    sb.AppendLine(ex.StackTrace ?? "No stack trace available.");
                    sb.AppendLine("--------------------");
                    sb.AppendLine();
                }

                await Utilities.WriteAllTextAsync(logFilePath, sb.ToString());
            }
            catch (Exception writeEx)
            {
                MessageBox.Show(
                    this,
                    $"Failed to create the log file.\n\nError: {writeEx.Message}\n\n" +
                    "Please copy the following details manually:\n\n" + sb.ToString(),
                    "Log Creation Failed",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
            }

            return logFilePath;
        }

        private void RestoreUiAfterError()
        {
            // [MODIFIED] Use state enum for checks
            if (_currentState != ApplicationState.Idle)
            {
                SetApplicationState(ApplicationState.Idle);
                lblStatus.Text = "Ready after encountering an error.";
                Cursor = Cursors.Default;
            }
        }

        private void CleanupOrphanedTempFiles()
        {
            string tempPath = Path.GetTempPath();
            string targetDir = Path.Combine(tempPath, "FsbRebuildTool");

            // 1. [메인 스레드] 현재 작업 폴더가 존재한다면, 즉시 이름을 변경하여 '쓰레기'로 분류합니다.
            //    폴더 이동(Rename)은 파일 양과 상관없이 즉시 완료되므로 프로그램 시작 속도를 저하시키지 않습니다.
            if (Directory.Exists(targetDir))
            {
                string newTrashDir = Path.Combine(tempPath, $"FsbRebuildTool_Trash_{Guid.NewGuid()}");
                try
                {
                    Directory.Move(targetDir, newTrashDir);
                }
                catch (IOException)
                {
                    // 파일이 잠겨 있거나 하여 이동에 실패한 경우, 이동하지 않고 그대로 둡니다.
                    // 아래 백그라운드 로직이 가능한 범위 내에서 정리를 시도할 것입니다.
                }
            }

            // 2. [백그라운드 스레드] 방금 치운 폴더를 포함하여, 과거에 삭제되지 않고 남은 모든 쓰레기 폴더들을 찾아서 제거합니다.
            Task.Run(() =>
            {
                try
                {
                    // "FsbRebuildTool_Trash_" 패턴을 가진 모든 폴더 검색 (방금 이동한 것 + 과거에 남은 것)
                    string[] trashFolders = Directory.GetDirectories(tempPath, "FsbRebuildTool_Trash_*");

                    foreach (string trash in trashFolders)
                    {
                        try
                        {
                            // Windows CMD의 rmdir 명령어를 사용하여 가장 빠르고 강력하게 트리를 삭제합니다.
                            ProcessStartInfo psi = new ProcessStartInfo
                            {
                                FileName = "cmd.exe",
                                Arguments = $"/c rmdir /s /q \"{trash}\"",
                                CreateNoWindow = true,
                                UseShellExecute = false,
                                WindowStyle = ProcessWindowStyle.Hidden
                            };
                            Process.Start(psi);
                        }
                        catch
                        {
                            // 특정 폴더 삭제 실패 시(권한 부족, 파일 잠김 등) 무시하고 다음 폴더로 넘어갑니다.
                            // 삭제되지 않은 폴더는 다음번 프로그램 실행 시 다시 삭제 시도 대상이 됩니다.
                        }
                    }
                }
                catch
                {
                    // 디렉토리 목록 조회 실패 등 예외 발생 시 무시 (백그라운드 작업이므로 메인 로직에 영향 없음)
                }
            });
        }

        private void SetupIcons()
        {
            if (imageList1.Images.Count == 0)
            {
                imageList1.Images.Add("file", SystemIcons.WinLogo);
                imageList1.Images.Add("folder", SystemIcons.Shield);
                imageList1.Images.Add("event", SystemIcons.Exclamation);
                imageList1.Images.Add("param", SystemIcons.Question);
                imageList1.Images.Add("bus", SystemIcons.Application);
                imageList1.Images.Add("vca", SystemIcons.Hand);
                imageList1.Images.Add("audio", SystemIcons.Information);
            }
        }

        #endregion
    }
}