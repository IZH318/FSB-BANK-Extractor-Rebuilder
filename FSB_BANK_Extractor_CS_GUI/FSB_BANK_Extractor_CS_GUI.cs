/**
* @file FSB_BANK_Extractor_CS_GUI.cs
* @brief GUI tool for browsing, playing, extracting, and rebuilding audio in FMOD Sound Bank (.fsb) and Bank (.bank) files.
* @author (Github) IZH318 (https://github.com/IZH318)
*
* @details
* This application utilizes the FMOD Studio & Core API to analyze, preview, process, and modify FMOD audio containers.
* It provides a user-friendly interface to explore and alter the internal structures of .bank and .fsb files.
*
* Key Features:
*  - Advanced Analysis: Parses .bank files to identify and extract embedded .fsb containers and sub-sounds.
*  - Playback System: Integrated audio player with Seek, Loop, and Volume controls for previewing assets.
*  - Extraction: Converts proprietary FMOD audio streams into standard Waveform Audio (.wav) files.
*  - **Rebuilding & Repacking (New! v3.0 based on fsbankcl)**: Replaces audio data within a .bank/.fsb file by rebuilding the entire FSB container.
*      - **Workspace-based Workflow**: Extracts all sub-sounds of a target FSB into a temporary workspace.
*      - **Metadata Preservation**: Saves original format, quality, and loop settings to a `manifest.json`.
*      - **External Tool Integration**: Utilizes the official `fsbankcl.exe` for robust and compatible FSB rebuilding.
*      - **No Size Limitation**: The new audio can be of any length or size, as the container is rebuilt from scratch.
*      - **Intelligent Patching**: Re-inserts the newly built FSB into the original .bank file, handling size differences.
*  - Drag & Drop Support, Search & Filtering, Data Export, Logging, Index Tools.
*
* FMOD Engine & Development Environment Compatibility:
*
* Tested Environment:
*  - FMOD Engine Version: v2.03.06 (Studio API minor release, build 149358)
*  - Development Environment: Visual Studio 2022 (v143)
*  - Target Framework: .NET Framework 4.8
*  - Primary Test Platform: Windows 10 64-bit
*  - Last Update: 2025-11-28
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
using Newtonsoft.Json; // Required for manifest generation. Add via NuGet: Install-Package Newtonsoft.Json

namespace FSB_BANK_Extractor_CS_GUI
{
    public partial class FSB_BANK_Extractor_CS_GUI : Form
    {
        #region 1. Configuration & Constants

        // Buffer size for file reading operations
        private const int FILE_READ_BUFFER_SIZE = 65536;

        // Maximum number of threads to use when scanning files in parallel
        private const int MAX_PARALLEL_FILES = 4;

        // Header signature to identify FSB5 files
        private const string FSB5_SIGNATURE = "FSB5";

        // Name of the FMOD command-line tool for rebuilding FSBs
        private const string FsBankClExecutable = "fsbankcl.exe";

        // Image indexes for the TreeView/ListView icons
        private static class ImageIndex
        {
            public const int File = 0;
            public const int Folder = 1;
            public const int Event = 2;
            public const int Param = 3;
            public const int Bus = 4;
            public const int Vca = 5;
            public const int Audio = 6;
        }

        #endregion

        #region 2. Fields: FMOD Engine & State

        // FMOD System Objects
        private FMOD.Studio.System _studioSystem;
        private FMOD.System _coreSystem;

        // Lock object to ensure thread safety when accessing the Core System
        private static readonly object _coreSystemLock = new object();

        // Playback Objects
        private FMOD.Channel _currentChannel;
        private FMOD.Studio.EventInstance _currentEvent;
        private FMOD.Sound _loadedSound;

        // Playback State
        private bool _isPlaying = false;
        private uint _currentTotalLengthMs = 0;
        private bool _isDraggingSeek = false;

        // UI & Selection State
        private NodeData _currentSelection = null;
        private List<TreeNode> _originalNodes = new List<TreeNode>(); // Backup for search filtering
        private List<string> _tempDirectories = new List<string>();   // Track temp folders for cleanup

        // Timers & Utils
        private readonly System.Windows.Forms.Timer _uiTimer;             // Updates UI (ProgressBar, Time)
        private readonly System.Windows.Forms.Timer _searchDebounceTimer; // Delays search to prevent lag
        private readonly Stopwatch _scanStopwatch = new Stopwatch();      // Measures operation time

        // Process Flags
        private volatile bool _isScanning = false;
        private volatile bool _isClosing = false;
        private bool _isUpdatingChecks = false; // Prevents recursive check events

        // Progress Tracking
        private int _totalFilesToScan = 0;
        private int _processedFilesCount = 0;
        private string _currentProcessingFile = "";

        // Logging Utility
        private LogWriter _logger;

        #endregion

        #region 3. Initialization & Cleanup

        public FSB_BANK_Extractor_CS_GUI()
        {
            InitializeComponent();

            // Unlink ContextMenu set in Designer to allow dynamic menu generation
            lvSearchResults.ContextMenuStrip = null;

            // 1. Setup UI elements (Icons, Menus)
            SetupIcons();
            InitializeUiLogic();

            // 2. Initialize Audio Engine
            InitializeFmod();

            // 3. Setup Event Listeners
            treeViewInfo.AfterCheck += TreeViewInfo_AfterCheck;

            // 4. Start UI Refresh Timer (30ms interval ~ 33fps)
            _uiTimer = new System.Windows.Forms.Timer { Interval = 30 };
            _uiTimer.Tick += UiTimer_Tick;
            _uiTimer.Start();

            // 5. Setup Search Timer (500ms delay)
            _searchDebounceTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _searchDebounceTimer.Tick += SearchDebounceTimer_Tick;

            // 6. Enable Drag & Drop
            this.AllowDrop = true;
            this.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            this.DragDrop += MainForm_DragDropAsync;

            // 7. Setup Controls
            trackSeek.Minimum = 0;
            trackSeek.Maximum = 1000;
            chkLoop.CheckedChanged += chkLoop_CheckedChanged;

            // 8. Key Handling
            this.KeyPreview = true;
            this.KeyDown += MainForm_KeyDown;

            // 9. ListView Events
            lvSearchResults.SelectedIndexChanged += LvSearchResults_SelectedIndexChanged;
            lvSearchResults.DoubleClick += LvSearchResults_DoubleClick;
            lvSearchResults.MouseClick += LvSearchResults_MouseClick;
            lvSearchResults.ColumnClick += LvSearchResults_ColumnClick;
        }

        /// <summary>
        /// Populates the ImageList with system icons.
        /// </summary>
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

        /// <summary>
        /// Initializes the FMOD Studio and Core systems.
        /// </summary>
        private void InitializeFmod()
        {
            try
            {
                CheckFmodResult(FMOD.Studio.System.create(out _studioSystem));
                CheckFmodResult(_studioSystem.getCoreSystem(out _coreSystem));
                CheckFmodResult(_studioSystem.initialize(1024, FMOD.Studio.INITFLAGS.NORMAL, FMOD.INITFLAGS.NORMAL, IntPtr.Zero));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"FMOD Initialization Error: {ex.Message}\nThe application will exit.",
                    "Critical Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Application.Exit();
            }
        }

        private void InitializeUiLogic()
        {
            SetupAdditionalContextMenu();
            SetupManualBankLoader();
            SetupHelpMenu();
        }

        private void SetupAdditionalContextMenu()
        {
            if (treeViewContextMenu != null)
            {
                // Hide default items if necessary
                if (playContextMenuItem != null) playContextMenuItem.Visible = false;
                if (stopContextMenuItem != null) stopContextMenuItem.Visible = false;

                // Add "Select All"
                ToolStripMenuItem selectAllItem = new ToolStripMenuItem("Select All");
                selectAllItem.Click += (s, e) => CheckAllInCurrentView();
                treeViewContextMenu.Items.Insert(0, selectAllItem);

                // Add "Index Tools" (Range Select / Jump)
                treeViewContextMenu.Items.Insert(1, new ToolStripSeparator());
                ToolStripMenuItem indexToolItem = new ToolStripMenuItem("Index Tools (Select/Jump)...");
                indexToolItem.Click += IndexToolItem_Click;
                treeViewContextMenu.Items.Insert(2, indexToolItem);

                // Add "Rebuild" item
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

            // Insert into File menu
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

        /// <summary>
        /// Cleanup resources when form is closing.
        /// </summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_isClosing)
            {
                e.Cancel = true; // Already closing
                return;
            }

            e.Cancel = true; // Prevent immediate close to allow cleanup
            _isClosing = true;

            _uiTimer.Stop();
            StopAudio();

            // Dispose Logger
            _logger?.Dispose();

            this.Enabled = false;
            lblStatus.Text = "Closing application... Cleaning up resources...";
            progressBar.Style = ProgressBarStyle.Marquee;
            progressBar.Visible = true;
            Application.DoEvents();

            // Run cleanup on a background task to prevent UI freeze
            Task.Run(() =>
            {
                if (_studioSystem.isValid()) _studioSystem.release();

                // Clean up temporary files created during Drag&Drop and Repacking
                foreach (var dir in _tempDirectories)
                {
                    try
                    {
                        if (Directory.Exists(dir)) Directory.Delete(dir, true);
                    }
                    catch { /* Ignore cleanup errors */ }
                }

                Environment.Exit(0);
            });
        }

        #endregion

        #region 4. UI Interaction & Input

        // Handle keyboard shortcuts (Ctrl+F for search)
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

        private void MainForm_KeyDown(object sender, KeyEventArgs e) { }

        /// <summary>
        /// Toggles the enabled state of the main UI components.
        /// </summary>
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

        /// <summary>
        /// Main UI Loop: Updates status bar, progress, and FMOD engine.
        /// </summary>
        private void UiTimer_Tick(object sender, EventArgs e)
        {
            if (_isClosing) return;

            // 1. Update Scanning Status
            if (_isScanning)
            {
                TimeSpan ts = _scanStopwatch.Elapsed;
                lblElapsedTime.Text = $"Elapsed: {ts.Minutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds / 10:D2}";
                lblStatus.Text = $"Processing... [{_processedFilesCount}/{_totalFilesToScan}] {_currentProcessingFile}";

                if (_totalFilesToScan > 0)
                {
                    int pct = (int)((float)_processedFilesCount / _totalFilesToScan * 100);
                    progressBar.Value = Math.Min(pct, 100);
                }
            }

            // 2. Update FMOD Engine
            if (_studioSystem.isValid()) _studioSystem.update();
            if (_coreSystem.hasHandle()) _coreSystem.update();

            // 3. Update Playback GUI (Seekbar, Time)
            UpdatePlaybackStatus();
        }

        #endregion

        #region 5. File Analysis (Core Logic)

        private async void openFileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenFileDialog ofd = new OpenFileDialog { Filter = "FMOD Files|*.bank;*.fsb", Multiselect = true };
            if (ofd.ShowDialog() == DialogResult.OK) await LoadContextAsync(ofd.FileNames);
        }

        private async void openFolderToolStripMenuItem_Click(object sender, EventArgs e)
        {
            FolderBrowserDialog fbd = new FolderBrowserDialog();
            if (fbd.ShowDialog() == DialogResult.OK) await LoadContextAsync(new string[] { fbd.SelectedPath });
        }

        private async void MainForm_DragDropAsync(object sender, DragEventArgs e)
        {
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files != null && files.Length > 0) await LoadContextAsync(files);
        }

        /// <summary>
        /// Main entry point for loading and analyzing files/folders.
        /// </summary>
        private async Task LoadContextAsync(IEnumerable<string> inputPaths)
        {
            // --- Preparation Phase ---
            StopAudio();
            _currentTotalLengthMs = 0;
            lblTime.Text = "00:00.000 / 00:00.000";
            SetUiState(false);
            txtSearch.Text = "";

            _isScanning = true;
            _processedFilesCount = 0;
            _totalFilesToScan = 0;
            _currentProcessingFile = "Initializing...";
            _scanStopwatch.Restart();
            lblElapsedTime.Text = "Elapsed: 00:00.00";

            // Clear UI views
            treeViewInfo.BeginUpdate();
            treeViewInfo.Nodes.Clear();
            listViewDetails.Items.Clear();
            _originalNodes.Clear();
            lvSearchResults.Items.Clear();
            lvSearchResults.Visible = false;
            treeViewInfo.Visible = true;

            // Unload previous FMOD banks
            if (_studioSystem.isValid()) _studioSystem.unloadAll();

            try
            {
                // --- Discovery Phase (Threaded) ---
                List<string> allStringsBanks = new List<string>();
                List<string> allContentFiles = new List<string>();

                await Task.Run(() =>
                {
                    foreach (string path in inputPaths)
                    {
                        if (_isClosing) break;

                        if (Directory.Exists(path))
                        {
                            try
                            {
                                allStringsBanks.AddRange(Directory.GetFiles(path, "*.strings.bank", SearchOption.AllDirectories));
                                allContentFiles.AddRange(Directory.GetFiles(path, "*.bank", SearchOption.AllDirectories));
                                allContentFiles.AddRange(Directory.GetFiles(path, "*.fsb", SearchOption.AllDirectories));
                            }
                            catch { /* Ignore access errors */ }
                        }
                        else if (File.Exists(path))
                        {
                            string name = Path.GetFileName(path).ToLower();
                            if (name.EndsWith(".strings.bank")) allStringsBanks.Add(path);
                            else if (name.EndsWith(".bank") || name.EndsWith(".fsb")) allContentFiles.Add(path);
                        }
                    }
                });

                // Remove duplicates
                allStringsBanks = allStringsBanks.Distinct().ToList();
                allContentFiles = allContentFiles
                    .Where(f => !f.ToLower().EndsWith(".strings.bank"))
                    .Distinct()
                    .ToList();

                _totalFilesToScan = allContentFiles.Count;

                // --- Loading Strings Banks (For Name Resolution) ---
                foreach (string sb in allStringsBanks)
                {
                    if (_studioSystem.isValid())
                    {
                        _studioSystem.loadBankFile(sb, LOAD_BANK_FLAGS.NORMAL, out _);
                    }
                }

                // --- Analysis Phase (Parallel) ---
                var resultNodes = new ConcurrentBag<TreeNode>();
                var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = MAX_PARALLEL_FILES };

                await Task.Run(() =>
                {
                    Parallel.ForEach(allContentFiles, parallelOptions, (filePath, loopState) =>
                    {
                        try
                        {
                            if (_isClosing) loopState.Stop();

                            string fileName = Path.GetFileName(filePath);
                            _currentProcessingFile = fileName;

                            TreeNode rootNode = new TreeNode(fileName, ImageIndex.File, ImageIndex.File);
                            string ext = Path.GetExtension(filePath).ToLower();

                            // Analyze specific file type
                            if (ext == ".bank") AnalyzeBankFile(filePath, rootNode);
                            else if (ext == ".fsb") AnalyzeFsbFile(filePath, rootNode);

                            resultNodes.Add(rootNode);
                            Interlocked.Increment(ref _processedFilesCount);
                        }
                        catch
                        {
                            // Count failed files to keep progress bar accurate
                            Interlocked.Increment(ref _processedFilesCount);
                        }
                    });
                });

                if (_isClosing) return;

                // --- UI Population Phase ---
                List<TreeNode> sortedNodes = resultNodes.OrderBy(n => n.Text).ToList();
                treeViewInfo.Nodes.AddRange(sortedNodes.ToArray());

                // Post-process logic for Banks (resolving Events using the Studio System)
                foreach (TreeNode node in treeViewInfo.Nodes)
                {
                    if (_isClosing) return;
                    if (node.Tag is NodeData data && data.Type == NodeType.Bank)
                    {
                        AnalyzeBankLogic((string)data.ExtraInfo, node);
                    }
                }

                // Cache nodes for search
                foreach (TreeNode n in treeViewInfo.Nodes) _originalNodes.Add(n);

                // --- Finalization ---
                _scanStopwatch.Stop();
                _isScanning = false;
                lblElapsedTime.Text = $"Elapsed: {_scanStopwatch.Elapsed:mm\\:ss\\.ff}";
                lblStatus.Text = $"Ready. Processed {_totalFilesToScan} files. (Strings Banks: {allStringsBanks.Count})";
                progressBar.Value = 0;
            }
            catch (Exception ex)
            {
                if (!_isClosing)
                {
                    _isScanning = false;
                    MessageBox.Show($"Error processing files: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (!_isClosing)
                {
                    treeViewInfo.EndUpdate();
                    SetUiState(true);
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
                    if (_studioSystem.isValid())
                    {
                        RESULT res = _studioSystem.loadBankFile(ofd.FileName, LOAD_BANK_FLAGS.NORMAL, out Bank sb);
                        if (res == RESULT.OK || res == RESULT.ERR_EVENT_ALREADY_LOADED)
                        {
                            treeViewInfo.BeginUpdate();
                            RefreshNodeNamesRecursive(treeViewInfo.Nodes);
                            treeViewInfo.EndUpdate();

                            MessageBox.Show("Strings Bank loaded. Node names have been refreshed.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        else
                        {
                            CheckFmodResult(res);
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
                    if (data.Type == NodeType.Event && data.Data is EventDescription evt)
                    {
                        evt.getPath(out string p);
                        if (!string.IsNullOrEmpty(p)) newName = p.Substring(p.LastIndexOf('/') + 1);
                    }
                    else if (data.Type == NodeType.Bank && data.Data is Bank bank)
                    {
                        bank.getPath(out string p);
                        if (!string.IsNullOrEmpty(p)) newName = Path.GetFileName(p);
                    }
                    else if (data.Type == NodeType.Bus && data.Data is Bus bus)
                    {
                        bus.getPath(out string p);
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

        /// <summary>
        /// Reads a .bank file to find embedded FSB5 containers.
        /// </summary>
        private void AnalyzeBankFile(string path, TreeNode root)
        {
            if (_isClosing) return;
            root.Tag = new NodeData { Type = NodeType.Bank, ExtraInfo = path };

            try
            {
                var fsbOffsets = new List<uint>();
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length < 64) return; // 유효한 FSB 헤더의 최소 길이보다 작으면 스캔 의미 없음
                    byte[] buffer = new byte[FILE_READ_BUFFER_SIZE];
                    int bytesRead;
                    long position = 0;

                    while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        for (int i = 0; i < bytesRead - 3; i++)
                        {
                            // 1. "FSB5" 시그니처 확인
                            if (buffer[i] == 'F' && buffer[i + 1] == 'S' && buffer[i + 2] == 'B' && buffer[i + 3] == '5')
                            {
                                long currentOffset = position + i;

                                // 2. 헤더 유효성 검사 (Header Validation)
                                if (IsValidFsbHeader(fs, currentOffset))
                                {
                                    fsbOffsets.Add((uint)currentOffset);
                                }
                            }
                        }
                        // 오버랩 스캔을 위해 버퍼 끝에서 64바이트 이전으로 이동 (헤더 최소 크기)
                        if (fs.Position < fs.Length)
                        {
                            long seekPos = fs.Position - 64;
                            if (seekPos < 0) seekPos = 0;
                            fs.Seek(seekPos, SeekOrigin.Begin);
                            position = fs.Position;
                        }
                        else
                        {
                            position += bytesRead;
                        }
                    }
                }

                if (fsbOffsets.Count == 0) return;

                // Handle Single vs Multiple FSBs inside Bank
                if (fsbOffsets.Count == 1 && CountSubSounds(path, fsbOffsets[0]) > 1)
                {
                    ParseFsbFromSource(path, fsbOffsets[0], root);
                }
                else
                {
                    HashSet<string> usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    int fallbackIndex = 1;

                    foreach (var offset in fsbOffsets)
                    {
                        string rawName = GetFsbInternalName(path, offset);
                        string baseName = !string.IsNullOrEmpty(rawName) ?
                            Path.GetFileNameWithoutExtension(rawName) :
                            Path.GetFileNameWithoutExtension(path);

                        if (string.IsNullOrEmpty(rawName))
                        {
                            if (fallbackIndex > 1) baseName += $"_{fallbackIndex}";
                        }

                        string finalName = baseName + ".fsb";
                        int dupeCounter = 1;

                        // Resolve name collisions
                        while (usedNames.Contains(finalName))
                        {
                            finalName = $"{baseName}_{dupeCounter}.fsb";
                            dupeCounter++;
                        }
                        usedNames.Add(finalName);
                        fallbackIndex++;

                        TreeNode fsbNode = new TreeNode(finalName, ImageIndex.Folder, ImageIndex.Folder);
                        fsbNode.Tag = new NodeData { Type = NodeType.FsbFile, ExtraInfo = path, FsbChunkOffset = offset };
                        root.Nodes.Add(fsbNode);
                        ParseFsbFromSource(path, offset, fsbNode);
                    }
                }
            }
            catch { /* File read error */ }
        }

        /// <summary>
        /// 지정된 오프셋의 데이터가 유효한 FSB5 헤더인지 검사합니다.
        /// </summary>
        private bool IsValidFsbHeader(FileStream fs, long offset)
        {
            long originalPosition = fs.Position; // 현재 위치 저장
            try
            {
                // 헤더를 읽을 만큼 충분한 데이터가 있는지 확인
                if (offset + 64 > fs.Length)
                {
                    return false;
                }

                fs.Seek(offset, SeekOrigin.Begin);
                using (var br = new BinaryReader(fs, Encoding.ASCII, true)) // 스트림을 닫지 않도록 설정
                {
                    // 시그니처 재확인 (필수는 아님)
                    if (new string(br.ReadChars(4)) != "FSB5") return false;

                    int version = br.ReadInt32();
                    int numSamples = br.ReadInt32();
                    uint sampleHeadersSize = br.ReadUInt32();
                    uint dataSize = br.ReadUInt32();

                    // 간단한 논리 검사
                    // 1. 샘플 개수가 비정상적으로 많거나 적은가? (0개일 수는 있음)
                    if (numSamples < 0 || numSamples > 10000) return false;

                    // 2. 헤더/데이터 크기가 파일 전체 크기를 초과하는가?
                    if (offset + sampleHeadersSize + dataSize > fs.Length + 1024) // 약간의 오차 허용
                    {
                        return false;
                    }

                    // 3. 크기 정보가 0이 아닌 합리적인 값을 가지는가? (모두 0이면 가짜일 가능성 높음)
                    if (numSamples > 0 && sampleHeadersSize == 0 && dataSize == 0)
                    {
                        return false;
                    }
                }
                // 이 모든 검사를 통과하면 실제 헤더일 가능성이 매우 높음
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                fs.Seek(originalPosition, SeekOrigin.Begin); // 원래 위치로 복원
            }
        }

        private void AnalyzeFsbFile(string path, TreeNode root)
        {
            if (_isClosing) return;
            root.Tag = new NodeData { Type = NodeType.FsbFile, ExtraInfo = path, FsbChunkOffset = 0 }; // Standalone FSB
            ParseFsbFromSource(path, 0, root);
        }

        /// <summary>
        /// Uses FMOD Core API to open the FSB and list sub-sounds.
        /// </summary>
        private void ParseFsbFromSource(string path, uint offset, TreeNode parentNode)
        {
            if (_isClosing) return;

            Sound sound = new Sound();
            Sound subSound = new Sound();

            try
            {
                lock (_coreSystemLock)
                {
                    // Open as a stream, but do not play yet
                    CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };

                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getNumSubSounds(out int numSub);
                        if (numSub > 0)
                        {
                            for (int i = 0; i < numSub; i++)
                            {
                                if (_isClosing) break;
                                sound.getSubSound(i, out subSound);
                                AudioInfo info = GetAudioInfo(subSound, i, path, offset);
                                string displayName = string.IsNullOrEmpty(info.Name) ?
                                    $"{Path.GetFileNameWithoutExtension(path)}_{offset}_sub_{i}" : info.Name;

                                TreeNode node = new TreeNode(displayName, ImageIndex.Audio, ImageIndex.Audio)
                                {
                                    Tag = new NodeData { Type = NodeType.AudioData, CachedAudio = info, FsbChunkOffset = offset, ExtraInfo = path }
                                };
                                parentNode.Nodes.Add(node);
                                SafeRelease(ref subSound);
                            }
                        }
                        else
                        {
                            // Single sound in file
                            AudioInfo info = GetAudioInfo(sound, 0, path, offset);
                            if (info.LengthMs > 0)
                            {
                                string displayName = string.IsNullOrEmpty(info.Name) ?
                                    Path.GetFileNameWithoutExtension(path) : info.Name;

                                TreeNode node = new TreeNode(displayName, ImageIndex.Audio, ImageIndex.Audio)
                                {
                                    Tag = new NodeData { Type = NodeType.AudioData, CachedAudio = info, FsbChunkOffset = offset, ExtraInfo = path }
                                };
                                parentNode.Nodes.Add(node);
                            }
                        }
                    }
                }
            }
            finally { SafeRelease(ref sound); }
        }

        /// <summary>
        /// Loads the Bank using Studio API to find Events (Logic events, not just audio).
        /// </summary>
        private void AnalyzeBankLogic(string path, TreeNode root)
        {
            if (_isClosing || !_studioSystem.isValid()) return;

            RESULT res = _studioSystem.loadBankFile(path, LOAD_BANK_FLAGS.NORMAL, out Bank bank);

            // Handle case where bank is already loaded
            if (res == RESULT.ERR_EVENT_ALREADY_LOADED)
            {
                _studioSystem.getBankList(out Bank[] loaded);
                foreach (var b in loaded)
                {
                    b.getPath(out string p);
                    if (Path.GetFileName(p) == Path.GetFileName(path))
                    {
                        bank = b;
                        res = RESULT.OK;
                        break;
                    }
                }
            }

            if (res == RESULT.OK)
            {
                if (root.Tag is NodeData nd) nd.Data = bank;

                bank.getEventCount(out int evtCount);
                if (evtCount > 0)
                {
                    TreeNode evtGroup = new TreeNode($"Events ({evtCount})", ImageIndex.Folder, ImageIndex.Folder);
                    root.Nodes.Insert(0, evtGroup);

                    bank.getEventList(out EventDescription[] events);
                    foreach (var evt in events)
                    {
                        evt.getPath(out string p);
                        evt.getID(out GUID id);
                        string name = string.IsNullOrEmpty(p) ? GuidToString(id) : p.Substring(p.LastIndexOf('/') + 1);

                        TreeNode node = new TreeNode(name, ImageIndex.Event, ImageIndex.Event)
                        {
                            Tag = new NodeData { Type = NodeType.Event, Data = evt }
                        };
                        evtGroup.Nodes.Add(node);
                    }
                }
            }
        }

        #endregion

        #region 6. Playback Logic

        private void UpdatePlaybackStatus()
        {
            bool playing = false;
            uint currentPos = 0;

            // Check Channel (Raw Audio)
            if (_currentChannel.hasHandle())
            {
                _currentChannel.isPlaying(out playing);
                if (playing)
                {
                    _currentChannel.getPosition(out currentPos, TIMEUNIT.MS);
                    _currentChannel.getMode(out MODE mode);
                    // Manually handle stopping if not looping
                    if ((mode & MODE.LOOP_NORMAL) == 0 && _currentTotalLengthMs > 0 && currentPos >= _currentTotalLengthMs)
                    {
                        playing = false;
                    }
                }
            }
            // Check Event (Studio Event)
            else if (_currentEvent.isValid())
            {
                _currentEvent.getPlaybackState(out PLAYBACK_STATE state);
                playing = (state == PLAYBACK_STATE.PLAYING || state == PLAYBACK_STATE.STARTING);
                if (playing)
                {
                    _currentEvent.getTimelinePosition(out int pos);
                    currentPos = (uint)pos;
                }
            }

            // Sync Stop State
            if (_isPlaying && !playing) StopAudio();

            // Update Button Text
            if (_isPlaying != playing)
            {
                _isPlaying = playing;
                btnPlay.Text = _isPlaying ? "Pause (||)" : "Play (▶)";
            }

            // Update UI Counters and Seekbar
            if (playing && _currentTotalLengthMs > 0)
            {
                lblTime.Text = $"{TimeSpan.FromMilliseconds(currentPos):mm\\:ss\\.fff} / {TimeSpan.FromMilliseconds(_currentTotalLengthMs):mm\\:ss\\.fff}";
                if (!_isDraggingSeek)
                {
                    int newVal = (int)((float)currentPos / _currentTotalLengthMs * 1000);
                    trackSeek.Value = Math.Min(Math.Max(0, newVal), 1000);
                }
            }
        }

        private void btnPlay_Click(object sender, EventArgs e) => TogglePause();
        private void btnStop_Click(object sender, EventArgs e) => StopAudio();

        private void TogglePause()
        {
            bool playing = false, paused = false;

            // Check State
            if (_currentChannel.hasHandle())
            {
                _currentChannel.isPlaying(out playing);
                _currentChannel.getPaused(out paused);
            }
            else if (_currentEvent.isValid())
            {
                _currentEvent.getPlaybackState(out PLAYBACK_STATE s);
                playing = (s == PLAYBACK_STATE.PLAYING);
                _currentEvent.getPaused(out paused);
            }

            // Toggle Logic
            if (playing && !paused)
            {
                if (_currentChannel.hasHandle()) _currentChannel.setPaused(true);
                if (_currentEvent.isValid()) _currentEvent.setPaused(true);
            }
            else if (paused)
            {
                if (_currentChannel.hasHandle()) _currentChannel.setPaused(false);
                if (_currentEvent.isValid()) _currentEvent.setPaused(false);
            }
            else
            {
                PlaySelection();
            }
        }

        private void PlaySelection()
        {
            if (_currentSelection == null || _isClosing) return;
            StopAudio();

            try
            {
                // Play Raw Audio
                if (_currentSelection.Type == NodeType.AudioData)
                {
                    AudioInfo info = _currentSelection.CachedAudio;
                    _currentTotalLengthMs = info.LengthMs;

                    lock (_coreSystemLock)
                    {
                        CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };
                        SafeRelease(ref _loadedSound);
                        CheckFmodResult(_coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY, ref ex, out _loadedSound));

                        Sound soundToPlay;
                        _loadedSound.getNumSubSounds(out int numSub);
                        if (info.Index < numSub) CheckFmodResult(_loadedSound.getSubSound(info.Index, out soundToPlay));
                        else soundToPlay = _loadedSound;

                        CheckFmodResult(_coreSystem.playSound(soundToPlay, new ChannelGroup(IntPtr.Zero), false, out _currentChannel));
                        if (_currentChannel.hasHandle())
                        {
                            _currentChannel.setMode(chkLoop.Checked ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
                            _currentChannel.setVolume(trackVol.Value / 100.0f);
                        }
                    }
                }
                // Play Event
                else if (_currentSelection.Type == NodeType.Event)
                {
                    EventDescription evt = (EventDescription)_currentSelection.Data;
                    if (evt.isValid())
                    {
                        evt.getLength(out int len);
                        _currentTotalLengthMs = (uint)len;
                        evt.createInstance(out _currentEvent);
                        _currentEvent.setVolume(trackVol.Value / 100.0f);
                        _currentEvent.start();
                    }
                }
            }
            catch (Exception ex)
            {
                lblStatus.Text = $"Playback Error: {ex.Message}";
            }
        }

        private void StopAudio()
        {
            if (_currentChannel.hasHandle())
            {
                _currentChannel.stop();
                _currentChannel.clearHandle();
            }
            if (_currentEvent.isValid())
            {
                _currentEvent.stop(STOP_MODE.IMMEDIATE);
                _currentEvent.release();
                _currentEvent.clearHandle();
            }
            SafeRelease(ref _loadedSound);

            _isPlaying = false;
            if (!IsDisposed)
            {
                btnPlay.Text = "Play (▶)";
                trackSeek.Value = 0;
                lblTime.Text = $"00:00.000 / {TimeSpan.FromMilliseconds(_currentTotalLengthMs):mm\\:ss\\.fff}";
            }
        }

        private void trackVol_Scroll(object sender, EventArgs e)
        {
            lblVol.Text = $"Volume: {trackVol.Value}%";
            float vol = trackVol.Value / 100.0f;
            if (_currentChannel.hasHandle()) _currentChannel.setVolume(vol);
            if (_currentEvent.isValid()) _currentEvent.setVolume(vol);
        }

        private void trackSeek_MouseDown(object sender, MouseEventArgs e) => _isDraggingSeek = true;

        private void trackSeek_MouseUp(object sender, MouseEventArgs e)
        {
            if (_currentTotalLengthMs > 0)
            {
                uint newPos = (uint)((float)trackSeek.Value / 1000 * _currentTotalLengthMs);
                if (_currentChannel.hasHandle()) _currentChannel.setPosition(newPos, TIMEUNIT.MS);
                else if (_currentEvent.isValid()) _currentEvent.setTimelinePosition((int)newPos);
            }
            _isDraggingSeek = false;
        }

        private void chkLoop_CheckedChanged(object sender, EventArgs e)
        {
            if (_currentChannel.hasHandle())
            {
                _currentChannel.setMode(chkLoop.Checked ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
            }
        }

        #endregion

        #region 7. Search Logic

        private void txtSearch_TextChanged(object sender, EventArgs e)
        {
            // Reset timer on keystroke (Debounce)
            _searchDebounceTimer.Stop();
            _searchDebounceTimer.Start();
        }

        private void SearchDebounceTimer_Tick(object sender, EventArgs e)
        {
            _searchDebounceTimer.Stop();
            PerformSearch(txtSearch.Text);
        }

        private async void PerformSearch(string query)
        {
            string lowerQuery = query.ToLower();
            if (string.IsNullOrWhiteSpace(lowerQuery))
            {
                // Restore TreeView if search is empty
                lvSearchResults.Visible = false;
                treeViewInfo.Visible = true;
                return;
            }

            // Switch to List View
            treeViewInfo.Visible = false;
            lvSearchResults.Visible = true;
            lvSearchResults.Items.Clear();
            lvSearchResults.Clear(); // Clears items AND columns

            lvSearchResults.Columns.Add("", 20, HorizontalAlignment.Center);
            lvSearchResults.Columns.Add("Name", 220);
            lvSearchResults.Columns.Add("Type", 80);
            lvSearchResults.Columns.Add("Path", 300);

            if (_originalNodes.Count > 0)
            {
                SetUiState(false);

                // Perform search on background thread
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

                    // Store the actual TreeNode to allow "Open Location"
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
            bool isAudio = (data.Type == NodeType.AudioData);
            bool hasGuid = (data.Type == NodeType.Event || data.Type == NodeType.Bank);
            extractContextMenuItem.Enabled = isAudio;
            // Dynamically find the repacking menu item to set its state
            var rebuildItem = treeViewContextMenu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(item => item.Text == "Rebuild Sound with fsbankcl...");
            if (rebuildItem != null)
            {
                rebuildItem.Enabled = isAudio;
            }
            copyGuidContextMenuItem.Enabled = hasGuid;
        }

        private void treeViewInfo_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (_isClosing) return;
            StopAudio();
            _currentSelection = e.Node.Tag as NodeData;
            UpdateDetailsView();
        }

        private void treeViewInfo_NodeMouseDoubleClick(object sender, TreeNodeMouseClickEventArgs e) => PlaySelection();

        private void LvSearchResults_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (lvSearchResults.SelectedItems.Count > 0)
            {
                // Retrieve the stored TreeNode first, then get its data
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
                    // Retrieve the actual Node and Data
                    TreeNode targetNode = focusedItem.Tag as TreeNode;
                    NodeData data = targetNode?.Tag as NodeData;

                    // Create dynamic context menu matching the main tree style
                    ContextMenuStrip searchMenu = new ContextMenuStrip();

                    // 1. Select All
                    ToolStripMenuItem selectAllItem = new ToolStripMenuItem("Select All");
                    selectAllItem.Click += (s, args) => CheckAllInCurrentView();
                    searchMenu.Items.Add(selectAllItem);

                    searchMenu.Items.Add(new ToolStripSeparator());

                    // 2. Open File Location
                    ToolStripMenuItem openLocItem = new ToolStripMenuItem("Open File Location");
                    openLocItem.Click += (s, args) =>
                    {
                        if (targetNode != null)
                        {
                            // Switch View
                            lvSearchResults.Visible = false;
                            treeViewInfo.Visible = true;
                            // Select and Expand
                            treeViewInfo.SelectedNode = targetNode;
                            targetNode.EnsureVisible();
                            treeViewInfo.Focus();
                        }
                    };
                    searchMenu.Items.Add(openLocItem);

                    searchMenu.Items.Add(new ToolStripSeparator());

                    // 3. Extract This Item (Enabled only for Audio)
                    ToolStripMenuItem extractItem = new ToolStripMenuItem("Extract This Item...");
                    if (data != null && data.Type == NodeType.AudioData)
                    {
                        // Use a lambda to set the specific node context for extraction
                        extractItem.Click += (s, args) =>
                        {
                            // Temporarily select the node in tree to reuse existing extraction logic
                            if (treeViewInfo.SelectedNode != targetNode)
                                _currentSelection = data;

                            extractContextMenuItem_Click(s, args);
                        };
                    }
                    else
                    {
                        extractItem.Enabled = false;
                    }
                    searchMenu.Items.Add(extractItem);

                    // 4. Rebuild This Item
                    ToolStripMenuItem rebuildItem = new ToolStripMenuItem("Rebuild This Item...");
                    if (data != null && data.Type == NodeType.AudioData)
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

                    // 5. Copy Options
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
                        if (data.Data is EventDescription evt)
                        {
                            evt.getID(out GUID id);
                            copyGuid.Click += (s, args) => Clipboard.SetText(GuidToString(id));
                            hasGuid = true;
                        }
                        else if (data.Data is Bank bank)
                        {
                            bank.getID(out GUID id);
                            copyGuid.Click += (s, args) => Clipboard.SetText(GuidToString(id));
                            hasGuid = true;
                        }
                    }
                    copyGuid.Enabled = hasGuid;
                    searchMenu.Items.Add(copyGuid);

                    // Show Menu
                    searchMenu.Show(Cursor.Position);
                }
            }
        }

        private void LvSearchResults_ColumnClick(object sender, ColumnClickEventArgs e)
        {
            if (e.Column == 0) CheckAllInCurrentView();
        }

        /// <summary>
        /// Selects all items in the currently visible view (Tree or List).
        /// </summary>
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

            switch (_currentSelection.Type)
            {
                case NodeType.Bank:
                    if (_currentSelection.Data is Bank bank) ShowBankDetails(bank, _currentSelection.ExtraInfo);
                    break;
                case NodeType.Event:
                    if (_currentSelection.Data is EventDescription desc) ShowEventDetails(desc);
                    break;
                case NodeType.AudioData:
                    ShowAudioDetails(_currentSelection.CachedAudio);
                    break;
                case NodeType.Bus:
                    if (_currentSelection.Data is Bus bus) ShowBusDetails(bus);
                    break;
            }

            listViewDetails.AutoResizeColumns(ColumnHeaderAutoResizeStyle.ColumnContent);
            listViewDetails.EndUpdate();

            // Calculate duration for display
            uint len = 0;
            if (_currentSelection.Type == NodeType.AudioData)
            {
                len = _currentSelection.CachedAudio.LengthMs;
            }
            else if (_currentSelection.Type == NodeType.Event && _currentSelection.Data is EventDescription evt)
            {
                evt.getLength(out int l);
                len = (uint)l;
            }
            _currentTotalLengthMs = len;
            lblTime.Text = $"00:00.000 / {TimeSpan.FromMilliseconds(_currentTotalLengthMs):mm\\:ss\\.fff}";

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

        private void ShowAudioDetails(AudioInfo info)
        {
            AddDetailItem("Audio Info", "Name", info.Name);
            AddDetailItem("Audio Info", "Source File", Path.GetFileName(info.SourcePath));
            AddDetailItem("Audio Info", "Sub-Sound Index", info.Index.ToString());
            AddDetailItem("Format", "Encoding", info.Type.ToString());
            AddDetailItem("Format", "Container", info.Format.ToString());
            AddDetailItem("Format", "Channels", info.Channels.ToString());
            AddDetailItem("Format", "Bits", info.Bits.ToString());
            AddDetailItem("Time", "Duration (ms)", info.LengthMs.ToString());
            AddDetailItem("Data", "Data Size (Bytes)", info.DataLength.ToString());
            bool hasLoop = (info.Mode & MODE.LOOP_NORMAL) != 0 || (info.LoopStart != 0 || info.LoopEnd != 0);
            AddDetailItem("Looping", "Has Loop Points", hasLoop.ToString());
            AddDetailItem("Looping", "Loop Range (ms)", $"{info.LoopStart} - {info.LoopEnd}");
        }

        private void ShowBankDetails(Bank bank, string path)
        {
            bank.getID(out GUID id);
            AddDetailItem("Bank", "Path", path);
            AddDetailItem("Bank", "GUID", GuidToString(id));
        }

        private void ShowEventDetails(EventDescription evt)
        {
            evt.getID(out GUID id);
            AddDetailItem("Event", "GUID", GuidToString(id));
        }

        private void ShowBusDetails(Bus bus)
        {
            bus.getID(out GUID id);
            AddDetailItem("Bus", "GUID", GuidToString(id));
        }

        #endregion

        #region 10. Export, Extraction & Rebuilding

        private void exportCsvToolStripMenuItem_Click(object sender, EventArgs e) => ExportToCsv();
        private void extractCheckedToolStripMenuItem_Click(object sender, EventArgs e) => PerformExtraction(onlyChecked: true);
        private void extractAllToolStripMenuItem_Click(object sender, EventArgs e) => PerformExtraction(onlyChecked: false);
        private void exitToolStripMenuItem_Click(object sender, EventArgs e) => Close();

        /// <summary>
        /// Exports the current tree structure to a CSV file.
        /// </summary>
        private void ExportToCsv()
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
                try
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("Type,Path,Name,Duration(ms),Source,Index,Encoding,Container,Channels,Bits,LoopStart,LoopEnd,Mode,GUID");
                    ExportNodesRecursive(treeViewInfo.Nodes, sb, "");
                    File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
                    MessageBox.Show("Export Completed Successfully.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Export Error: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void ExportNodesRecursive(TreeNodeCollection nodes, StringBuilder sb, string path)
        {
            foreach (TreeNode node in nodes)
            {
                string currentPath = string.IsNullOrEmpty(path) ? node.Text : $"{path}/{node.Text}";

                if (node.Tag is NodeData data)
                {
                    string type = data.Type.ToString();
                    string name = SanitizeCsvField(node.Text);
                    string treePath = SanitizeCsvField(currentPath);
                    string duration = "", source = "", index = "", encoding = "", container = "";
                    string channels = "", bits = "", loopStart = "", loopEnd = "", mode = "", guid = "";

                    if (data.Type == NodeType.AudioData)
                    {
                        AudioInfo info = data.CachedAudio;
                        duration = info.LengthMs.ToString();
                        source = SanitizeCsvField(Path.GetFileName(info.SourcePath));
                        index = info.Index.ToString();
                        encoding = info.Type.ToString();
                        container = info.Format.ToString();
                        channels = info.Channels.ToString();
                        bits = info.Bits.ToString();
                        loopStart = info.LoopStart.ToString();
                        loopEnd = info.LoopEnd.ToString();
                        mode = SanitizeCsvField(info.Mode.ToString());
                    }
                    else if (data.Type == NodeType.Event && data.Data is EventDescription evt)
                    {
                        evt.getID(out GUID id);
                        guid = GuidToString(id);
                        evt.getLength(out int len);
                        duration = len.ToString();
                    }
                    else if (data.Type == NodeType.Bank && data.Data is Bank bank)
                    {
                        bank.getID(out GUID id);
                        guid = GuidToString(id);
                        source = SanitizeCsvField(data.ExtraInfo);
                    }

                    sb.AppendLine($"{type},{treePath},{name},{duration},{source},{index},{encoding},{container},{channels},{bits},{loopStart},{loopEnd},{mode},{guid}");
                }
                if (node.Nodes.Count > 0) ExportNodesRecursive(node.Nodes, sb, currentPath);
            }
        }

        private string SanitizeCsvField(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Contains(",") ? $"\"{s}\"" : s;
        }

        /// <summary>
        /// Orchestrates the bulk extraction of audio files.
        /// </summary>
        private async void PerformExtraction(bool onlyChecked)
        {
            int count = 0;
            List<NodeData> extractList = new List<NodeData>();

            // Calculate scope
            if (lvSearchResults.Visible)
            {
                foreach (ListViewItem item in lvSearchResults.CheckedItems)
                {
                    // Access NodeData via the saved TreeNode
                    if (item.Tag is TreeNode node && node.Tag is NodeData d && d.Type == NodeType.AudioData) extractList.Add(d);
                }
                count = extractList.Count;
            }
            else
            {
                if (treeViewInfo.Nodes.Count == 0) return;
                count = CountAudioNodes(treeViewInfo.Nodes, onlyChecked);
            }

            if (count == 0)
            {
                MessageBox.Show("No items selected for extraction.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            FolderBrowserDialog fbd = new FolderBrowserDialog();
            if (fbd.ShowDialog() == DialogResult.OK)
            {
                string target = fbd.SelectedPath;
                StopAudio();
                SetUiState(false);

                // --- Init Logger (TSV/CSV Optimized) ---
                if (chkVerboseLog.Checked)
                {
                    string logFile = Path.Combine(target, $"ExtractionLog_{DateTime.Now:yyyyMMdd_HHmmss}.log");
                    _logger = new LogWriter(logFile);
                    _logger.WriteRaw("[INFO] === Extraction Session Started ===");
                    _logger.WriteRaw($"[INFO] App Version: 3.0.0 | FMOD Version: 2.03.06");
                    _logger.WriteRaw($"[INFO] Target Directory: {target}");
                    _logger.WriteRaw($"[INFO] Total Files Queue: {count}");
                    _logger.WriteRaw("");
                    // TSV Header
                    _logger.WriteRaw("Timestamp\tLevel\tSourceFile\tEventName\tResult\tFormat\tDuration(ms)\tOutputPath\tTimeTaken(ms)");
                }

                _isScanning = true;
                _processedFilesCount = 0;
                _totalFilesToScan = count;
                int failedCount = 0;
                long totalExtractedBytes = 0;

                _scanStopwatch.Restart();

                await Task.Run(() =>
                {
                    if (lvSearchResults.Visible)
                    {
                        // Flat List Extraction
                        foreach (var d in extractList)
                        {
                            string sourceName = Path.GetFileName(d.CachedAudio.SourcePath);
                            string safeSourceName = SanitizeFileName(sourceName);
                            string subDir = Path.Combine(target, safeSourceName);
                            Directory.CreateDirectory(subDir);

                            ExtractItemWithLog(d, subDir, ref failedCount, ref totalExtractedBytes);
                            Interlocked.Increment(ref _processedFilesCount);
                        }
                    }
                    else
                    {
                        // Tree Recursive Extraction
                        ExtractNodesToWavRecursive(treeViewInfo.Nodes, target, onlyChecked, ref failedCount, ref totalExtractedBytes);
                    }
                });

                // Cleanup and Reporting
                _isScanning = false;
                _scanStopwatch.Stop();

                if (_logger != null)
                {
                    _logger.WriteRaw("");
                    _logger.WriteRaw("[INFO] === Extraction Session Finished ===");
                    _logger.WriteRaw($"[INFO] Total: {_totalFilesToScan} | Success: {_totalFilesToScan - failedCount} | Failed: {failedCount}");
                    _logger.WriteRaw($"[INFO] Total Output Size: {totalExtractedBytes / 1024.0 / 1024.0:F2} MB");
                    _logger.WriteRaw($"[INFO] Total Elapsed Time: {_scanStopwatch.Elapsed.TotalSeconds:F2} seconds");
                    _logger.Dispose();
                    _logger = null;
                }

                progressBar.Value = 100;
                SetUiState(true);

                lblStatus.Text = $"Processing... [{_totalFilesToScan}/{_totalFilesToScan}] Finished.";
                lblElapsedTime.Text = $"Elapsed: {_scanStopwatch.Elapsed:mm\\:ss\\.ff}";
                Application.DoEvents();

                string reportMessage = $"Process Complete!\n\n" +
                                       $"Total Processed: {_totalFilesToScan}\n" +
                                       $"Success: {_totalFilesToScan - failedCount}\n" +
                                       $"Failed: {failedCount}\n\n" +
                                       $"Elapsed Time: {_scanStopwatch.Elapsed:mm\\:ss\\.ff}";

                MessageBoxIcon icon = failedCount > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information;
                MessageBox.Show(reportMessage, "Extraction Report", MessageBoxButtons.OK, icon);

                progressBar.Value = 0;
                lblStatus.Text = "Ready.";
                lblElapsedTime.Text = "Elapsed: 00:00.00";
            }
        }

        private void ExtractItemWithLog(NodeData data, string outputDir, ref int failedCount, ref long totalBytes)
        {
            string p = Path.Combine(outputDir, SanitizeFileName(data.CachedAudio.Name) + ".wav");
            Stopwatch sw = Stopwatch.StartNew();

            // Return file size if success, -1 if failed
            long writtenBytes = ExtractSingleWav(data.CachedAudio, p);
            sw.Stop();

            if (writtenBytes >= 0)
            {
                Interlocked.Add(ref totalBytes, writtenBytes);

                string sourceName = Path.GetFileName(data.CachedAudio.SourcePath);
                string formatInfo = $"{data.CachedAudio.Format}/{data.CachedAudio.Channels}ch/{data.CachedAudio.Bits}bit";

                _logger?.LogTSV(LogLevel.INFO, sourceName, data.CachedAudio.Name, "OK", formatInfo, data.CachedAudio.LengthMs.ToString(), p, sw.ElapsedMilliseconds.ToString());
            }
            else
            {
                Interlocked.Increment(ref failedCount);
                string sourceName = Path.GetFileName(data.CachedAudio.SourcePath);
                _logger?.LogTSV(LogLevel.ERROR, sourceName, data.CachedAudio.Name, "FAIL", "-", "-", "Error Code Logged", sw.ElapsedMilliseconds.ToString());
            }
        }

        private int CountAudioNodes(TreeNodeCollection nodes, bool check)
        {
            int c = 0;
            foreach (TreeNode n in nodes)
            {
                if (n.Tag is NodeData d && d.Type == NodeType.AudioData && (!check || n.Checked)) c++;
                c += CountAudioNodes(n.Nodes, check);
            }
            return c;
        }

        private void ExtractNodesToWavRecursive(TreeNodeCollection nodes, string path, bool check, ref int failedCount, ref long totalBytes)
        {
            foreach (TreeNode n in nodes)
            {
                string next = path;
                // If not audio data (folder/bank), append to path
                if (!(n.Tag is NodeData d && d.Type == NodeType.AudioData))
                {
                    next = Path.Combine(path, SanitizeFileName(n.Text));
                }

                if (n.Tag is NodeData data && data.Type == NodeType.AudioData && (!check || n.Checked))
                {
                    Directory.CreateDirectory(next);
                    string p = Path.Combine(next, SanitizeFileName(n.Text) + ".wav");

                    Stopwatch sw = Stopwatch.StartNew();
                    long writtenBytes = ExtractSingleWav(data.CachedAudio, p);
                    sw.Stop();

                    if (writtenBytes >= 0)
                    {
                        Interlocked.Add(ref totalBytes, writtenBytes);
                        string sourceName = Path.GetFileName(data.CachedAudio.SourcePath);
                        string formatInfo = $"{data.CachedAudio.Format}/{data.CachedAudio.Channels}ch/{data.CachedAudio.Bits}bit";
                        _logger?.LogTSV(LogLevel.INFO, sourceName, data.CachedAudio.Name, "OK", formatInfo, data.CachedAudio.LengthMs.ToString(), p, sw.ElapsedMilliseconds.ToString());
                    }
                    else
                    {
                        Interlocked.Increment(ref failedCount);
                        string sourceName = Path.GetFileName(data.CachedAudio.SourcePath);
                        _logger?.LogTSV(LogLevel.ERROR, sourceName, data.CachedAudio.Name, "FAIL", "-", "-", "See Error Above", sw.ElapsedMilliseconds.ToString());
                    }

                    Interlocked.Increment(ref _processedFilesCount);
                }

                if (n.Nodes.Count > 0) ExtractNodesToWavRecursive(n.Nodes, next, check, ref failedCount, ref totalBytes);
            }
        }

        /// <summary>
        /// Reads audio data from FMOD and writes a valid WAV file.
        /// Returns bytes written or -1 on failure.
        /// </summary>
        private long ExtractSingleWav(AudioInfo info, string outputPath)
        {
            Sound s = new Sound();
            Sound sub = new Sound();
            long bytesWritten = -1;

            try
            {
                lock (_coreSystemLock)
                {
                    CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };

                    if (_coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY, ref ex, out s) != RESULT.OK)
                    {
                        _logger?.WriteRaw($"[ERROR] FMOD createSound failed for {info.SourcePath}");
                        return -1;
                    }

                    s.getNumSubSounds(out int num);
                    if (info.Index < num) s.getSubSound(info.Index, out sub);
                    else sub = s;

                    // Get Raw Data info
                    sub.getLength(out uint lenBytes, TIMEUNIT.PCMBYTES);
                    sub.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                    sub.getDefaults(out float rate, out _);

                    using (FileStream fs = new FileStream(outputPath, FileMode.Create))
                    using (BinaryWriter bw = new BinaryWriter(fs))
                    {
                        // Write WAV Header
                        WriteWavHeader(bw, (int)lenBytes, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT);

                        // Decode and Write Data
                        sub.seekData(0);
                        byte[] buf = new byte[4096];
                        uint totalRead = 0;

                        while (totalRead < lenBytes)
                        {
                            sub.readData(buf, out uint read);
                            if (read == 0) break;
                            bw.Write(buf, 0, (int)read);
                            totalRead += read;
                        }
                        bytesWritten = fs.Length;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.WriteRaw($"[ERROR] Exception in ExtractSingleWav: {ex.Message} | File: {info.Name}");
                bytesWritten = -1;
            }
            finally
            {
                // Release sub-sound handle if distinct
                if (sub.hasHandle() && sub.handle != s.handle) sub.release();
                SafeRelease(ref s);
            }
            return bytesWritten;
        }

        private void WriteWavHeader(BinaryWriter bw, int length, int rate, int channels, int bits, bool isFloat)
        {
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + length);
            bw.Write(Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((ushort)(isFloat ? 3 : 1));
            bw.Write((short)channels);
            bw.Write(rate);
            bw.Write(rate * channels * bits / 8);
            bw.Write((short)(channels * bits / 8));
            bw.Write((short)bits);
            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(length);
        }

        private string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        #endregion

        #region 11. Drag & Drop Out (TreeView to Explorer)

        private void treeViewInfo_ItemDrag(object sender, ItemDragEventArgs e)
        {
            TreeNode draggedNode = e.Item as TreeNode;
            if (draggedNode == null) return;

            try
            {
                List<string> filesToDrag = PrepareDragData(draggedNode);
                if (filesToDrag != null && filesToDrag.Count > 0)
                {
                    DataObject data = new DataObject(DataFormats.FileDrop, filesToDrag.ToArray());
                    treeViewInfo.DoDragDrop(data, DragDropEffects.Copy);
                }
            }
            catch { /* Drag init failed */ }
        }

        private List<string> PrepareDragData(TreeNode node)
        {
            // Create a temp directory for this drag operation
            string tempDirectoryPath = Path.Combine(Path.GetTempPath(), "FmodAnalyzer_Drag_" + Guid.NewGuid());
            Directory.CreateDirectory(tempDirectoryPath);
            _tempDirectories.Add(tempDirectoryPath);

            var fileList = new List<string>();

            if (node.Tag is NodeData data && data.Type == NodeType.AudioData)
            {
                string fileName = SanitizeFileName(node.Text) + ".wav";
                string tempFilePath = Path.Combine(tempDirectoryPath, fileName);
                ExtractSingleWav(data.CachedAudio, tempFilePath);
                fileList.Add(tempFilePath);
            }
            else
            {
                List<TreeNode> audioNodes = new List<TreeNode>();
                FindAudioNodesRecursive(node, audioNodes);

                if (audioNodes.Count > 0)
                {
                    string targetFolder = Path.Combine(tempDirectoryPath, SanitizeFileName(node.Text));
                    Directory.CreateDirectory(targetFolder);

                    foreach (var audioNode in audioNodes)
                    {
                        if (audioNode.Tag is NodeData audioData)
                        {
                            string fileName = SanitizeFileName(audioNode.Text) + ".wav";
                            string tempFilePath = Path.Combine(targetFolder, fileName);
                            ExtractSingleWav(audioData.CachedAudio, tempFilePath);
                        }
                    }
                    fileList.Add(targetFolder);
                }
            }
            return fileList;
        }

        private void FindAudioNodesRecursive(TreeNode startNode, List<TreeNode> foundNodes)
        {
            if (startNode.Tag is NodeData data && data.Type == NodeType.AudioData) foundNodes.Add(startNode);
            foreach (TreeNode childNode in startNode.Nodes) FindAudioNodesRecursive(childNode, foundNodes);
        }

        #endregion

        #region 12. Context Menus & Dialogs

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
                if (d.Data is EventDescription evt) { evt.getID(out GUID id); Clipboard.SetText(GuidToString(id)); }
                else if (d.Data is Bank bank) { bank.getID(out GUID id); Clipboard.SetText(GuidToString(id)); }
            }
        }

        private void playContextMenuItem_Click(object sender, EventArgs e) => TogglePause();
        private void stopContextMenuItem_Click(object sender, EventArgs e) => StopAudio();

        private async void extractContextMenuItem_Click(object sender, EventArgs e)
        {
            if (treeViewInfo.SelectedNode?.Tag is NodeData data && data.Type == NodeType.AudioData)
            {
                SaveFileDialog sfd = new SaveFileDialog { Filter = "WAV|*.wav", FileName = SanitizeFileName(treeViewInfo.SelectedNode.Text) + ".wav" };
                if (sfd.ShowDialog() == DialogResult.OK)
                {
                    bool success = await Task.Run(() => ExtractSingleWav(data.CachedAudio, sfd.FileName) >= 0);

                    if (success)
                    {
                        MessageBox.Show($"File successfully saved to:\n{sfd.FileName}", "Extraction Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else
                    {
                        MessageBox.Show("Failed to extract audio file.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private async void rebuildSoundContextMenuItem_Click(object sender, EventArgs e)
        {
            if (_currentSelection == null || _currentSelection.Type != NodeType.AudioData)
            {
                MessageBox.Show("Please select a single audio file to replace.", "Invalid Selection", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!File.Exists(FsBankClExecutable))
            {
                MessageBox.Show($"Rebuild tool '{FsBankClExecutable}' not found in the application directory.\nPlease place it alongside the extractor.", "Tool Not Found", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var nodeData = _currentSelection;
            var audioInfo = nodeData.CachedAudio;

            // 1. Get replacement audio file
            OpenFileDialog ofd = new OpenFileDialog
            {
                Filter = "Audio Files|*.wav;*.ogg;*.mp3;*.flac|All Files|*.*",
                Title = "Select Replacement Audio File"
            };
            if (ofd.ShowDialog() != DialogResult.OK) return;
            string replacementAudioPath = ofd.FileName;

            // 2. Get new audio's duration for comparison
            uint newDurationMs = 0;
            Sound newSound = new Sound();
            try
            {
                CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                lock (_coreSystemLock)
                {
                    CheckFmodResult(_coreSystem.createSound(replacementAudioPath, MODE.OPENONLY, ref exinfo, out newSound));
                }
                if (newSound.hasHandle())
                {
                    newSound.getLength(out newDurationMs, TIMEUNIT.MS);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error reading replacement audio file properties: {ex.Message}", "File Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            finally
            {
                SafeRelease(ref newSound);
            }

            if (newDurationMs == 0)
            {
                MessageBox.Show("Could not determine the duration of the replacement audio file.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // 3. Check if the new audio is longer than the original
            if (newDurationMs > audioInfo.LengthMs)
            {
                var errorBuilder = new System.Text.StringBuilder();
                errorBuilder.AppendLine("Rebuild Canceled: Replacement audio is too long.");
                errorBuilder.AppendLine();
                errorBuilder.AppendLine($"  • Original Duration: {TimeSpan.FromMilliseconds(audioInfo.LengthMs):mm\\:ss\\.fff}");
                errorBuilder.AppendLine($"  • Replacement Duration: {TimeSpan.FromMilliseconds(newDurationMs):mm\\:ss\\.fff}");
                errorBuilder.AppendLine();
                errorBuilder.AppendLine("To ensure stability, the replacement audio cannot be longer than the original.");

                MessageBox.Show(this, errorBuilder.ToString(), "Length Exceeded", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return; // Stop the process here
            }

            // 4. Get Rebuild Options from User
            RebuildOptions rebuildOptions;
            using (var optionsForm = new RebuildOptionsForm(audioInfo, replacementAudioPath))
            {
                if (optionsForm.ShowDialog(this) != DialogResult.OK)
                {
                    return; // User cancelled
                }
                rebuildOptions = optionsForm.Options;
            }

            // 5. Build the dynamic confirmation message
            var messageBuilder = new System.Text.StringBuilder();
            messageBuilder.AppendLine("Please review the following information before rebuilding:");
            messageBuilder.AppendLine();
            messageBuilder.AppendLine($"  • Original Duration: {TimeSpan.FromMilliseconds(audioInfo.LengthMs):mm\\:ss\\.fff}");
            messageBuilder.AppendLine($"  • Replacement Duration: {TimeSpan.FromMilliseconds(newDurationMs):mm\\:ss\\.fff}");
            messageBuilder.AppendLine();

            if (newDurationMs < audioInfo.LengthMs)
            {
                messageBuilder.AppendLine("NOTE: The new audio is SHORTER than the original.");
                messageBuilder.AppendLine("   The remaining time will be filled with SILENCE.");
            }

            if (audioInfo.LoopEnd > 0 || audioInfo.Mode.HasFlag(MODE.LOOP_NORMAL))
            {
                messageBuilder.AppendLine();
                messageBuilder.AppendLine("LOOPING WARNING: This sound has loop points.");
                messageBuilder.AppendLine("   Loop points are NOT automatically adjusted and are based on the original duration.");
                messageBuilder.AppendLine("   The loop may behave unexpectedly (e.g., loop in a silent section).");
            }

            messageBuilder.AppendLine();
            messageBuilder.AppendLine("The tool will automatically adjust encoding quality to match the original file size for maximum compatibility.");
            messageBuilder.AppendLine();
            messageBuilder.AppendLine("Do you want to proceed with the rebuild?");

            // 6. Show the message box and check user's choice
            DialogResult confirmResult = MessageBox.Show(this, messageBuilder.ToString(), "Confirm Rebuild", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

            if (confirmResult != DialogResult.Yes)
            {
                lblStatus.Text = "Rebuild cancelled by user.";
                return;
            }

            // 7. If user clicked "Yes", NOW ask for the save path
            SaveFileDialog sfd = new SaveFileDialog
            {
                Filter = "FMOD Files|*.bank;*.fsb",
                FileName = Path.GetFileName(audioInfo.SourcePath)
            };
            if (sfd.ShowDialog(this) != DialogResult.OK)
            {
                lblStatus.Text = "Rebuild cancelled by user.";
                return;
            }
            string finalSavePath = sfd.FileName;

            // 8. Start the actual rebuild process
            SetUiState(false);
            progressBar.Style = ProgressBarStyle.Marquee;
            lblStatus.Text = "Starting rebuild process...";
            StopAudio();

            bool success = false;
            string workspacePath = null;
            try
            {
                success = await PerformRebuildAndRepackAsync(nodeData, replacementAudioPath, finalSavePath, rebuildOptions, (status) =>
                {
                    if (InvokeRequired)
                    {
                        Invoke(new Action(() => {
                            lblStatus.Text = status;
                            if (status.StartsWith("Workspace created at:"))
                            {
                                workspacePath = status.Substring("Workspace created at:".Length).Trim();
                            }
                        }));
                    }
                    else
                    {
                        lblStatus.Text = status;
                        if (status.StartsWith("Workspace created at:"))
                        {
                            workspacePath = status.Substring("Workspace created at:".Length).Trim();
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"A critical error occurred during the rebuild process:\n\n{ex.Message}", "Rebuild Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                success = false;
            }
            finally
            {
                if (!string.IsNullOrEmpty(workspacePath) && Directory.Exists(workspacePath))
                {
                    try { Directory.Delete(workspacePath, true); } catch { /* ignore */ }
                }

                progressBar.Style = ProgressBarStyle.Blocks;
                progressBar.Value = 0;
                SetUiState(true);
            }

            if (success)
            {
                MessageBox.Show($"Successfully rebuilt and saved to:\n{finalSavePath}", "Rebuild Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                lblStatus.Text = "Rebuild complete. Ready.";
            }
            else
            {
                lblStatus.Text = "Rebuild failed. Check messages for details.";
            }
        }

        private async Task<bool> PerformRebuildAndRepackAsync(NodeData targetNode, string replacementAudioPath, string finalSavePath, RebuildOptions options, Action<string> updateStatus)
        {
            string workspacePath = null;
            try
            {
                // 1. 워크스페이스 준비
                updateStatus("Preparing workspace...");
                workspacePath = await SetupWorkspaceAsync(targetNode, updateStatus);
                updateStatus($"Workspace created at: {workspacePath}");
                _tempDirectories.Add(workspacePath);

                // 2. 오디오 파일 교체
                updateStatus("Replacing audio file...");
                await ReplaceAudioInWorkspaceAsync(workspacePath, targetNode.CachedAudio.Index, replacementAudioPath, options);

                // 3. FSB 재빌드 (핵심 수정 부분)
                updateStatus("Rebuilding FSB with fsbankcl.exe...");
                string rebuiltFsbPath = Path.Combine(workspacePath, "rebuilt.fsb");
                string audioSourcePath = Path.Combine(workspacePath, "AudioSource");

                // 3-1. 원본 FSB의 정확한 크기를 가져옵니다.
                long originalFsbSize = GetOriginalFsbLength(File.ReadAllBytes(targetNode.CachedAudio.SourcePath), targetNode.FsbChunkOffset);
                if (originalFsbSize <= 0)
                {
                    updateStatus("Error: Could not determine original FSB size.");
                    MessageBox.Show("Failed to determine the size of the original sound data. Cannot proceed with a safe rebuild.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }

                updateStatus($"Target size: {originalFsbSize} bytes. Finding optimal quality...");

                // 3-2. 크기를 맞추는 새로운 헬퍼 메서드를 호출합니다.
                bool buildSuccess = await RunFsBankClWithSizeModeAsync(audioSourcePath, rebuiltFsbPath, options, originalFsbSize, updateStatus);

                if (!buildSuccess)
                {
                    updateStatus("fsbankcl.exe failed to meet size constraints!");
                    MessageBox.Show("Failed to build the FSB within the size constraints.\nThe replacement audio might be too long or complex to compress into the available space, even at the lowest quality.", "Build Failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return false;
                }

                // 4. 파일 패치
                updateStatus("Patching original file with new FSB...");
                await PatchFileWithNewFsbAsync(targetNode, rebuiltFsbPath, finalSavePath);

                return true;
            }
            catch (Exception ex)
            {
                updateStatus($"Error: {ex.Message}");
                throw;
            }
        }

        private async Task<string> SetupWorkspaceAsync(NodeData targetNode, Action<string> updateStatus)
        {
            var audioInfo = targetNode.CachedAudio;
            string sourcePath = audioInfo.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;

            string workspaceName = SanitizeFileName($"{Path.GetFileName(sourcePath)}_{fsbOffset}");
            string workspacePath = Path.Combine(Path.GetTempPath(), "FsbRebuildTool", workspaceName);

            if (Directory.Exists(workspacePath))
            {
                Directory.Delete(workspacePath, true);
            }
            Directory.CreateDirectory(workspacePath);

            // *** 추가된 부분: 오디오 파일만 격리하여 fsbankcl이 불필요한 파일을 스캔하지 않도록 전용 폴더 생성 ***
            string audioSourcePath = Path.Combine(workspacePath, "AudioSource");
            Directory.CreateDirectory(audioSourcePath);

            // Get the raw FSB data
            byte[] fsbData;
            using (var fs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                fs.Seek(fsbOffset, SeekOrigin.Begin);
                // Simple heuristic for FSB length. This is a weakness. A better method is needed for complex banks.
                // For now, assume it runs to the end of the file or until the next FSB.
                // A robust solution would require parsing bank headers.
                fsbData = new byte[fs.Length - fsbOffset];
                await fs.ReadAsync(fsbData, 0, fsbData.Length);
            }
            string tempFsbPath = Path.Combine(workspacePath, "source.fsb");
            File.WriteAllBytes(tempFsbPath, fsbData);

            // Extract all sub-sounds and build manifest
            var manifest = new FsbManifest();
            var subSoundInfos = new List<SubSoundManifestInfo>();

            Sound fsbSound;
            CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
            CheckFmodResult(_coreSystem.createSound(tempFsbPath, MODE.OPENONLY, ref exinfo, out fsbSound));

            fsbSound.getNumSubSounds(out int numSubSounds);
            if (numSubSounds == 0) // Handle single-sound FSBs
            {
                numSubSounds = 1;
            }

            for (int i = 0; i < numSubSounds; i++)
            {
                updateStatus($"Extracting sub-sound {i + 1} of {numSubSounds}...");
                Sound subSound;
                if (numSubSounds > 1) fsbSound.getSubSound(i, out subSound);
                else subSound = fsbSound;

                var subInfo = GetAudioInfo(subSound, i, tempFsbPath, 0);

                if (i == 0) // Use first sound to determine FSB format
                {
                    manifest.BuildFormat = subInfo.Type;
                }

                string wavName = SanitizeFileName($"{i:D3}_{subInfo.Name}.wav");
                // *** 수정된 부분: 추출 경로를 'AudioSource' 하위 폴더로 변경 ***
                string wavPath = Path.Combine(audioSourcePath, wavName);
                ExtractSingleWav(subInfo, wavPath);

                subSoundInfos.Add(new SubSoundManifestInfo
                {
                    Index = i,
                    Name = subInfo.Name,
                    OriginalFileName = wavName,
                    Looping = (subInfo.Mode & MODE.LOOP_NORMAL) != 0,
                    LoopStart = subInfo.LoopStart,
                    LoopEnd = subInfo.LoopEnd,
                });

                if (numSubSounds > 1) subSound.release();
            }
            fsbSound.release();

            manifest.SubSounds = subSoundInfos;
            string manifestPath = Path.Combine(workspacePath, "manifest.json");
            File.WriteAllText(manifestPath, JsonConvert.SerializeObject(manifest, Newtonsoft.Json.Formatting.Indented));

            return workspacePath;
        }

        private async Task ReplaceAudioInWorkspaceAsync(string workspacePath, int targetIndex, string newAudioPath, RebuildOptions options)
        {
            string manifestPath = Path.Combine(workspacePath, "manifest.json");
            var manifest = JsonConvert.DeserializeObject<FsbManifest>(File.ReadAllText(manifestPath));
            var targetSubSound = manifest.SubSounds.FirstOrDefault(s => s.Index == targetIndex);

            if (targetSubSound == null)
            {
                throw new Exception($"Could not find sub-sound with index {targetIndex} in manifest.");
            }

            // *** 수정된 부분: 교체할 WAV 파일의 경로를 'AudioSource' 하위 폴더 기준으로 설정 ***
            string audioSourcePath = Path.Combine(workspacePath, "AudioSource");
            string targetWavPath = Path.Combine(audioSourcePath, targetSubSound.OriginalFileName);

            // Convert new audio to a temporary WAV using FMOD to ensure compatibility
            Sound newSound;
            CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };

            lock (_coreSystemLock)
            {
                CheckFmodResult(_coreSystem.createSound(newAudioPath, MODE.CREATESTREAM, ref exinfo, out newSound));
            }

            // This is a simplified extraction; we create a dummy AudioInfo to use the existing function.
            var tempInfo = GetAudioInfo(newSound, 0, newAudioPath, 0);
            ExtractSingleWav(tempInfo, targetWavPath);

            lock (_coreSystemLock)
            {
                newSound.release();
            }

            // Update manifest with user options
            // BuildFormat만 사용자가 선택한 값으로 업데이트합니다.
            // 루프 관련 정보는 수정하지 않으므로 원본 사운드의 루프 설정이 그대로 유지됩니다.
            manifest.BuildFormat = options.EncodingFormat;

            // 비동기 파일 쓰기
            await Task.Run(() => File.WriteAllText(manifestPath, JsonConvert.SerializeObject(manifest, Newtonsoft.Json.Formatting.Indented)));
        }

        /// <summary>
        /// 크기 맞춤 모드로 fsbankcl을 실행합니다. 품질을 1씩 반복적으로 낮추며 목표 크기 이하로 맞춥니다.
        /// </summary>
        private async Task<bool> RunFsBankClWithSizeModeAsync(string sourceAudioPath, string outputPath, RebuildOptions options, long targetSize, Action<string> updateStatus)
        {
            // Vorbis 같은 손실 압축 포맷만 품질 조절이 의미 있음
            bool canAdjustQuality = options.EncodingFormat == SOUND_TYPE.VORBIS;

            // 품질 조절이 불가능한 포맷 (PCM, FADPCM 등)에 대한 처리
            if (!canAdjustQuality)
            {
                updateStatus($"Building with fixed format ({options.EncodingFormat})...");

                // *** 여기에 await 추가 ***
                bool success = await RunFsBankClAsync(sourceAudioPath, outputPath, options);

                if (!success) return false;

                long newSize = new FileInfo(outputPath).Length;
                updateStatus($"Built FSB size: {newSize} bytes (Target: <= {targetSize})");

                if (newSize > targetSize)
                {
                    // 한 번의 시도로 크기를 넘으면 바로 실패
                    return false;
                }

                // 크기가 작거나 같으면 패딩 후 성공
                if (newSize < targetSize)
                {
                    updateStatus($"Padding FSB with {targetSize - newSize} bytes...");
                    using (var fs = new FileStream(outputPath, FileMode.Append, FileAccess.Write))
                    {
                        fs.SetLength(targetSize);
                    }
                }
                return true;
            }

            // 품질 조절이 가능한 포맷 (VORBIS 등)에 대한 처리
            // 사용자가 지정한 품질부터 1씩 낮추며 시도 (최소 0까지)
            for (int quality = options.Quality; quality >= 0; quality--)
            {
                var tempOptions = new RebuildOptions
                {
                    EncodingFormat = options.EncodingFormat,
                    Quality = quality
                };

                updateStatus($"Attempting build with quality {quality}%...");

                // *** 여기에 await 추가 ***
                bool success = await RunFsBankClAsync(sourceAudioPath, outputPath, tempOptions);

                // 빌드 자체가 실패하면 루프를 계속할 이유가 없음
                if (!success)
                {
                    updateStatus($"Build failed at quality {quality}%. Check fsbankcl compatibility or input files.");
                    return false;
                }

                long newSize = new FileInfo(outputPath).Length;

                // UI 업데이트를 너무 자주 하지 않도록 5의 배수 품질 또는 성공 시에만 로그
                if (quality % 5 == 0 || newSize <= targetSize)
                {
                    updateStatus($"Quality {quality}% -> Built FSB size: {newSize} bytes (Target: <= {targetSize})");
                }

                if (newSize <= targetSize)
                {
                    // 성공! 크기가 작으면 패딩으로 채웁니다.
                    if (newSize < targetSize)
                    {
                        updateStatus($"Padding FSB with {targetSize - newSize} bytes...");
                        using (var fs = new FileStream(outputPath, FileMode.Append, FileAccess.Write))
                        {
                            fs.SetLength(targetSize);
                        }
                    }
                    updateStatus($"Success! Optimal quality found: {quality}%");
                    return true; // 최종 성공
                }
            }

            // 모든 품질을 시도했음에도 크기를 맞추지 못함
            updateStatus($"Failed to build FSB within {targetSize} bytes even at lowest quality.");
            return false;
        }

        private async Task<bool> RunFsBankClAsync(string sourceAudioPath, string outputPath, RebuildOptions options)
        {
            // Basic format mapping.
            string formatArg;
            switch (options.EncodingFormat)
            {
                case SOUND_TYPE.VORBIS: formatArg = "vorbis"; break;
                case SOUND_TYPE.FADPCM: formatArg = "fadpcm"; break;
                case SOUND_TYPE.OPUS: formatArg = "opus"; break;
                case SOUND_TYPE.USER:
                default: formatArg = "pcm"; break;
            }

            string qualityArg = "";
            if (options.EncodingFormat == SOUND_TYPE.VORBIS || options.EncodingFormat == SOUND_TYPE.OPUS)
            {
                qualityArg = $"-q {options.Quality}";
            }

            // Task.Run을 사용하여 별도의 스레드에서 프로세스를 실행하고 기다립니다.
            // 이렇게 하면 UI 스레드가 차단되지 않습니다.
            return await Task.Run(() =>
            {
                try
                {
                    using (var process = new Process())
                    {
                        process.StartInfo.FileName = FsBankClExecutable;
                        process.StartInfo.Arguments = $"-o \"{outputPath}\" -format {formatArg} {qualityArg} \"{sourceAudioPath}\"";

                        // 표준 출력과 에러를 리디렉션하여 교착 상태를 방지합니다.
                        process.StartInfo.RedirectStandardOutput = true;
                        process.StartInfo.RedirectStandardError = true;
                        process.StartInfo.UseShellExecute = false;
                        process.StartInfo.CreateNoWindow = true; // 콘솔 창을 숨깁니다.
                        process.StartInfo.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;

                        // 출력과 에러를 비동기적으로 읽기 위한 준비
                        var outputBuilder = new System.Text.StringBuilder();
                        var errorBuilder = new System.Text.StringBuilder();

                        process.OutputDataReceived += (sender, e) => { if (e.Data != null) outputBuilder.AppendLine(e.Data); };
                        process.ErrorDataReceived += (sender, e) => { if (e.Data != null) errorBuilder.AppendLine(e.Data); };

                        // 프로세스 시작
                        process.Start();

                        // 비동기 출력/에러 읽기 시작
                        process.BeginOutputReadLine();
                        process.BeginErrorReadLine();

                        // 프로세스가 끝날 때까지 동기적으로 기다립니다.
                        // Task.Run 내부이므로 UI 스레드를 막지 않습니다.
                        bool exited = process.WaitForExit(30000); // 최대 30초 타임아웃

                        if (!exited)
                        {
                            // 타임아웃 발생 시 프로세스 강제 종료
                            try { process.Kill(); } catch { }
                            System.Diagnostics.Debug.WriteLine("fsbankcl.exe timed out and was killed.");
                            return false;
                        }

                        // 디버그용으로 출력/에러 로그를 남깁니다.
                        if (process.ExitCode != 0)
                        {
                            System.Diagnostics.Debug.WriteLine($"fsbankcl.exe exited with code {process.ExitCode}.");
                            System.Diagnostics.Debug.WriteLine($"Error Output: {errorBuilder.ToString()}");
                        }

                        return process.ExitCode == 0;
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"An exception occurred while running fsbankcl.exe: {ex.Message}");
                    return false;
                }
            });
        }

        private async Task PatchFileWithNewFsbAsync(NodeData targetNode, string newFsbPath, string finalSavePath)
        {
            string sourcePath = targetNode.CachedAudio.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;
            byte[] newFsbData = File.ReadAllBytes(newFsbPath);

            // Case 1: Standalone FSB file
            if (fsbOffset == 0 && Path.GetExtension(sourcePath).ToLower() == ".fsb")
            {
                File.Copy(newFsbPath, finalSavePath, true);
                return;
            }

            // Case 2: FSB embedded in a BANK file
            // WARNING: This simple concatenation logic assumes the bank is a simple container and does not have
            // a central header or table of contents that needs updating. This may break complex bank files.
            // A truly robust solution would require reverse-engineering the specific bank format.
            byte[] originalBankData = File.ReadAllBytes(sourcePath);
            long oldFsbLength = GetOriginalFsbLength(originalBankData, fsbOffset);

            using (var fs = new FileStream(finalSavePath, FileMode.Create, FileAccess.Write))
            {
                // Write part before the old FSB
                await fs.WriteAsync(originalBankData, 0, (int)fsbOffset);

                // Write the new FSB
                await fs.WriteAsync(newFsbData, 0, newFsbData.Length);

                // Write part after the old FSB
                long suffixStart = fsbOffset + oldFsbLength;
                if (suffixStart < originalBankData.Length)
                {
                    await fs.WriteAsync(originalBankData, (int)suffixStart, (int)(originalBankData.Length - suffixStart));
                }
            }
        }

        private long GetOriginalFsbLength(byte[] bankData, long fsbOffset)
        {
            // FSB5 헤더의 알려진 필드 오프셋
            const int fileSizeOffset = 0x08; // FSB5 시그니처(4) + 버전(4) 바로 뒤
            const int sampleHeadersSizeOffset = 0x0C;
            const int dataSizeOffset = 0x10;

            // 최소 헤더 크기 확인
            if (fsbOffset + 0x14 > bankData.Length)
            {
                // 헤더를 읽기에 데이터가 충분하지 않으면 폴백 로직으로 바로 이동
                return FallbackGetFsbLength(bankData, fsbOffset);
            }

            try
            {
                // 헤더에서 직접 파일 크기 필드를 읽어봅니다.
                // 이 필드는 FMOD Studio 툴이 생성할 때 기록하는 전체 FSB 청크 크기입니다.
                uint totalChunkSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + fileSizeOffset));

                // 읽어온 크기가 유효한지 간단히 검증합니다.
                // 1. 0보다 커야 합니다.
                // 2. 뱅크 파일의 남은 크기를 초과해서는 안 됩니다.
                if (totalChunkSize > 0 && fsbOffset + totalChunkSize <= bankData.Length)
                {
                    // 헤더에서 읽은 크기를 신뢰할 수 있다면, 해당 값을 반환합니다.

                    // 추가 검증: 헤더의 다른 필드와 비교하여 일관성이 있는지 확인
                    uint sampleHeadersSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + sampleHeadersSizeOffset));
                    uint dataSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + dataSizeOffset));

                    // 대략적인 최소 크기는 (기본 헤더 + 샘플 헤더 + 데이터) 크기보다 커야 합니다.
                    if (totalChunkSize >= 64 + sampleHeadersSize + dataSize)
                    {
                        return totalChunkSize;
                    }
                }
            }
            catch
            {
                // BitConverter 등에서 예외가 발생하면 무시하고 폴백 로직으로 넘어갑니다.
            }

            // try 블록의 계산이 실패했거나 유효하지 않으면, 원래의 안정적인 폴백 로직을 실행합니다.
            return FallbackGetFsbLength(bankData, fsbOffset);
        }

        // 원래 코드의 catch 블록 로직을 별도 메서드로 분리
        private long FallbackGetFsbLength(byte[] bankData, long fsbOffset)
        {
            byte[] signature = { 0x46, 0x53, 0x42, 0x35 }; // "FSB5"

            // 현재 FSB 시그니처 바로 다음 위치부터 검색 시작
            for (long i = fsbOffset + signature.Length; i <= bankData.Length - signature.Length; i++)
            {
                bool found = true;
                for (int j = 0; j < signature.Length; j++)
                {
                    if (bankData[i + j] != signature[j])
                    {
                        found = false;
                        break;
                    }
                }

                if (found)
                {
                    // 다음 FSB 시그니처를 찾음
                    return i - fsbOffset;
                }
            }

            // 다음 FSB 시그니처를 찾지 못함 (파일 끝까지)
            return bankData.Length - fsbOffset;
        }

        private void IndexToolItem_Click(object sender, EventArgs e)
        {
            TreeNode targetNode = treeViewInfo.SelectedNode;
            if (targetNode == null) return;

            if (targetNode.Tag is NodeData childData && childData.Type == NodeType.AudioData)
            {
                targetNode = targetNode.Parent;
            }

            bool isValidContainer = false;
            if (targetNode.Tag is NodeData data)
            {
                if (data.Type == NodeType.Bank || data.Type == NodeType.FsbFile)
                {
                    foreach (TreeNode child in targetNode.Nodes)
                    {
                        if (child.Tag is NodeData cd && cd.Type == NodeType.AudioData)
                        {
                            isValidContainer = true;
                            break;
                        }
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
                if (node.Tag is NodeData nd && nd.Type == NodeType.AudioData)
                {
                    if (nd.CachedAudio.Index == targetIndex)
                    {
                        treeViewInfo.SelectedNode = node;
                        node.EnsureVisible(); // Expand parent and scroll to item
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
                if (node.Tag is NodeData nd && nd.Type == NodeType.AudioData)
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
            HelpForm helpForm = new HelpForm();
            helpForm.Show();
        }

        private void ShowAboutDialog()
        {
            MessageBox.Show("FSB/BANK Extractor & Rebuilder GUI\n" +
                            "Version: 3.0 (fsbankcl Integration)\n" +
                            "Update: 2025-11-28\n\n" +
                            "Developer: (GitHub) IZH318\n" +
                            "Website: https://github.com/IZH318\n\n" +
                            "Using FMOD Studio API version 2.03.06\n" +
                            " - Studio API minor release (build 149358)\n\n" +
                            "© 2025 (GitHub) IZH318. All rights reserved.", "Program Information");
        }

        #endregion

        #region 13. Helper Methods & Classes

        private void CheckFmodResult(RESULT result)
        {
            if (result != RESULT.OK) throw new Exception($"FMOD Error [{result}]: {FMOD.Error.String(result)}");
        }

        /// <summary>
        /// Safely releases an FMOD Sound handle to prevent memory leaks.
        /// </summary>
        private void SafeRelease(ref Sound sound)
        {
            if (sound.hasHandle())
            {
                sound.release();
                sound.clearHandle();
            }
        }

        private string GuidToString(GUID g) => $"{g.Data1:X8}-{g.Data2:X4}-{g.Data3:X4}-{BitConverter.ToString(BitConverter.GetBytes(g.Data4)).Replace("-", "")}";

        private int CountSubSounds(string path, uint offset)
        {
            int numSub = 0;
            Sound sound = new Sound();
            try
            {
                lock (_coreSystemLock)
                {
                    CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getNumSubSounds(out numSub);
                    }
                }
            }
            finally { SafeRelease(ref sound); }
            return numSub;
        }

        private string GetFsbInternalName(string path, uint offset)
        {
            string name = "";
            Sound sound = new Sound();
            try
            {
                lock (_coreSystemLock)
                {
                    CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getName(out name, 256);
                    }
                }
            }
            finally { SafeRelease(ref sound); }
            return name;
        }

        /// <summary>
        /// Gathers audio information using both FMOD API and direct binary parsing for accuracy.
        /// </summary>
        private AudioInfo GetAudioInfo(Sound sub, int index, string path, long fsbChunkOffset)
        {
            AudioInfo info = new AudioInfo { Index = index, SourcePath = path, FileOffset = fsbChunkOffset };
            sub.getName(out info.Name, 256);
            sub.getLength(out info.LengthMs, TIMEUNIT.MS);
            sub.getLength(out info.LengthPcm, TIMEUNIT.PCM);
            sub.getFormat(out info.Type, out info.Format, out info.Channels, out info.Bits);
            sub.getLoopPoints(out info.LoopStart, TIMEUNIT.MS, out info.LoopEnd, TIMEUNIT.MS);
            sub.getMode(out info.Mode);

            // Get the compressed data length using FMOD API as a fallback
            sub.getLength(out info.DataLength, TIMEUNIT.RAWBYTES);

            // [CRITICAL FIX] Parse FSB header to get the accurate data offset and length
            var (dataOffset, dataLength) = ParseFsbHeaderAndGetSampleInfo(path, (uint)fsbChunkOffset, index);
            info.DataOffset = dataOffset;

            // Prefer the parsed length if it's valid, as it's more reliable.
            if (dataLength > 0)
            {
                info.DataLength = dataLength;
            }

            return info;
        }

        /// <summary>
        /// Parses the FSB5 header to find the exact offset and length of a specific sample's data.
        /// This is a robust implementation based on known FSB5 structures.
        /// </summary>
        /// <returns>A tuple containing (Data Offset relative to FSB start, Data Length in bytes). Returns (0, 0) on failure.</returns>
        private (uint, uint) ParseFsbHeaderAndGetSampleInfo(string filePath, uint fsbChunkOffset, int sampleIndex)
        {
            try
            {
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    fs.Seek(fsbChunkOffset, SeekOrigin.Begin);

                    // --- Read Main FSB5 Header ---
                    if (new string(br.ReadChars(4)) != "FSB5") return (0, 0);

                    br.ReadInt32(); // Version
                    int numSamples = br.ReadInt32();
                    if (sampleIndex >= numSamples) return (0, 0);

                    uint sampleHeadersSize = br.ReadUInt32();
                    uint dataSize = br.ReadUInt32();
                    uint headerVersion = br.ReadUInt32();

                    // The size of each sample header entry depends on the header version
                    uint sampleHeaderEntrySize;
                    uint sampleHeaderFieldsOffset; // Offset within a sample header where interesting fields start
                    if (headerVersion == 0)
                    {
                        sampleHeaderEntrySize = 64;
                        sampleHeaderFieldsOffset = 52; // Approximate for older versions
                    }
                    else
                    {
                        sampleHeaderEntrySize = 80;
                        sampleHeaderFieldsOffset = 68; // Standard for most modern FSBs
                    }

                    // Standard offset to the start of the sample header table
                    long sampleHeaderTableStart = fsbChunkOffset + 0x40;

                    // --- Read Sample Header Table ---
                    long sampleHeaderOffset = sampleHeaderTableStart + (sampleHeaderEntrySize * sampleIndex);
                    if (sampleHeaderOffset >= fs.Length) return (0, 0); // Safety check

                    fs.Seek(sampleHeaderOffset, SeekOrigin.Begin);

                    // --- Parse Individual Sample Header ---
                    fs.Seek(sampleHeaderFieldsOffset, SeekOrigin.Current); // Seek relative to start of this sample's header

                    uint sampleDataOffset = br.ReadUInt32();
                    uint sampleDataLength = br.ReadUInt32();

                    // Data offset is relative to the start of the data section.
                    // Calculate where the data section begins.
                    uint dataSectionStart = (uint)(sampleHeaderTableStart + sampleHeadersSize);

                    // The final data offset relative to the START OF THE FSB CHUNK
                    uint dataOffsetInFsb = (dataSectionStart - (uint)fsbChunkOffset) + sampleDataOffset;

                    // Final sanity check
                    if (fsbChunkOffset + dataOffsetInFsb + sampleDataLength > fs.Length) return (0, 0);

                    return (dataOffsetInFsb, sampleDataLength);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"FSB Header Parse Error: {ex.Message}");
                return (0, 0);
            }
        }

        // --- Data Structures ---

        /// <summary>
        /// Represents the data attached to a TreeView Node or ListView Item.
        /// </summary>
        private class NodeData
        {
            public NodeType Type { get; set; }
            public object Data { get; set; } // Can be Bank, EventDescription, or Bus
            public string ExtraInfo { get; set; } // Used for paths
            public AudioInfo CachedAudio { get; set; } // Used if Type is AudioData
            public long FsbChunkOffset { get; set; } // Stores the start offset of the parent FSB chunk within a .bank file. 0 for standalone .fsb.
        }

        /// <summary>
        /// Snapshot of audio properties to avoid calling FMOD continuously.
        /// </summary>
        public struct AudioInfo
        {
            public string Name;
            public uint LengthMs;
            public uint LengthPcm;
            public SOUND_TYPE Type;
            public SOUND_FORMAT Format;
            public int Channels;
            public int Bits;
            public uint LoopStart;
            public uint LoopEnd;
            public MODE Mode;
            public int Index;
            public string SourcePath;
            public long FileOffset; // Offset of the containing FSB chunk within the source file (.bank)
            public uint DataOffset;   // Offset of the raw audio data *within* the FSB chunk.
            public uint DataLength;   // Length in bytes of the raw/compressed audio data stream.
        }

        private enum NodeType { Bank, Event, Bus, VCA, FsbFile, SubSound, AudioData }

        // --- Rebuild Data Models ---
        public class FsbManifest
        {
            [JsonProperty("build_format")]
            public SOUND_TYPE BuildFormat { get; set; } = SOUND_TYPE.VORBIS;

            [JsonProperty("sub_sounds")]
            public List<SubSoundManifestInfo> SubSounds { get; set; }
        }

        public class SubSoundManifestInfo
        {
            [JsonProperty("index")]
            public int Index { get; set; }
            [JsonProperty("name")]
            public string Name { get; set; }
            [JsonProperty("original_file_name")]
            public string OriginalFileName { get; set; }
            [JsonProperty("looping")]
            public bool Looping { get; set; }
            [JsonProperty("loop_start_ms")]
            public uint LoopStart { get; set; }
            [JsonProperty("loop_end_ms")]
            public uint LoopEnd { get; set; }
        }

        // --- Enhanced Logging Helper Class ---
        public enum LogLevel { INFO, WARNING, ERROR }

        public class LogWriter : IDisposable
        {
            private StreamWriter _writer;
            private object _lock = new object();

            public LogWriter(string path)
            {
                try
                {
                    _writer = new StreamWriter(path, false, Encoding.UTF8) { AutoFlush = true };
                }
                catch { /* Logging Init Failed */ }
            }

            // Standard Message Log
            public void WriteRaw(string message)
            {
                if (_writer == null) return;
                try
                {
                    lock (_lock) { _writer.WriteLine(message); }
                }
                catch { }
            }

            // TSV Structured Log for Spreadsheet Import
            public void LogTSV(LogLevel level, string sourceFile, string eventName, string result, string format, string duration, string output, string timeTaken)
            {
                if (_writer == null) return;
                try
                {
                    string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                    string line = $"{timestamp}\t{level}\t{sourceFile}\t{eventName}\t{result}\t{format}\t{duration}\t{output}\t{timeTaken}";
                    lock (_lock) { _writer.WriteLine(line); }
                }
                catch { }
            }

            public void Dispose()
            {
                if (_writer != null)
                {
                    try { _writer.Close(); _writer.Dispose(); } catch { }
                    _writer = null;
                }
            }
        }

        // --- Index Tool Dialog Form ---
        public class IndexToolForm : Form
        {
            public string InputString { get; private set; }
            public bool IsJumpMode { get; private set; }

            private TextBox txtInput;
            private RadioButton rdoJump;
            private RadioButton rdoSelect;
            private Button btnOk;

            public IndexToolForm()
            {
                this.Text = "Sub-Sound Index Tools";
                this.Size = new Size(350, 180);
                this.FormBorderStyle = FormBorderStyle.FixedDialog;
                this.StartPosition = FormStartPosition.CenterParent;
                this.MaximizeBox = false;
                this.MinimizeBox = false;

                Label lblGuide = new Label()
                {
                    Text = "Enter Indexes (e.g. 100, 200-300, 500):",
                    Location = new Point(10, 15),
                    AutoSize = true
                };

                txtInput = new TextBox() { Location = new Point(10, 35), Width = 310 };
                // Input validation/detection logic
                txtInput.TextChanged += TxtInput_TextChanged;

                GroupBox grpMode = new GroupBox()
                {
                    Text = "Action Mode",
                    Location = new Point(10, 70),
                    Size = new Size(310, 50)
                };
                rdoJump = new RadioButton() { Text = "Jump to Index", Location = new Point(20, 20), AutoSize = true, Checked = true };
                rdoSelect = new RadioButton() { Text = "Select Range", Location = new Point(150, 20), AutoSize = true };
                grpMode.Controls.Add(rdoJump);
                grpMode.Controls.Add(rdoSelect);

                btnOk = new Button() { Text = "OK", Location = new Point(110, 130), Width = 100, Height = 30 };
                btnOk.Click += BtnOk_Click;

                this.Size = new Size(350, 210);
                this.Controls.AddRange(new Control[] { lblGuide, txtInput, grpMode, btnOk });
                this.AcceptButton = btnOk;

                this.Shown += (s, e) => { txtInput.Focus(); };
            }

            private void TxtInput_TextChanged(object sender, EventArgs e)
            {
                string text = txtInput.Text;

                // Detect multi-range input -> Disable Jump mode
                bool isMulti = text.Contains(",") || text.Contains("-");

                if (isMulti)
                {
                    if (rdoJump.Enabled)
                    {
                        rdoJump.Enabled = false;
                        rdoSelect.Checked = true;
                    }
                }
                else
                {
                    if (!rdoJump.Enabled)
                    {
                        rdoJump.Enabled = true;
                        rdoSelect.Text = "Select Range";
                    }
                }
            }

            private void BtnOk_Click(object sender, EventArgs e)
            {
                if (string.IsNullOrWhiteSpace(txtInput.Text))
                {
                    MessageBox.Show("Please enter a value.", "Empty Input");
                    return;
                }

                InputString = txtInput.Text;
                IsJumpMode = rdoJump.Checked;
                this.DialogResult = DialogResult.OK;
            }
        }

        #endregion
    }
}