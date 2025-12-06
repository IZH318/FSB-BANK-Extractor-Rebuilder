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
* - Advanced Analysis: Parses .bank files to identify and extract embedded .fsb containers and sub-sounds.
* - Playback System: Integrated audio player with Seek, Loop, and Volume controls for previewing assets.
* - Extraction: Converts proprietary FMOD audio streams into standard Waveform Audio (.wav) files.
* - Rebuilding & Repacking (New! v3.0 based on fsbankcl): Replaces audio data within a .bank/.fsb file by rebuilding the entire FSB container.
* - Workspace-based Workflow: Extracts all sub-sounds of a target FSB into a temporary workspace.
* - Metadata Preservation: Saves original format, quality, and loop settings to a `manifest.json`.
* - External Tool Integration: Utilizes the official `fsbankcl.exe` for robust and compatible FSB rebuilding.
* - No Size Limitation: The new audio can be of any length or size, as the container is rebuilt from scratch.
* - Intelligent Patching: Re-inserts the newly built FSB into the original .bank file, handling size differences.
* - Drag & Drop Support, Search & Filtering, Data Export, Logging, Index Tools.
*
* FMOD Engine & Development Environment Compatibility:
*
* Tested Environment:
* - FMOD Engine Version: v2.03.06 (Studio API minor release, build 149358)
* - Development Environment: Visual Studio 2022 (v143)
* - Target Framework: .NET Framework 4.8
* - Primary Test Platform: Windows 10 64-bit
* - Last Update: 2025-11-28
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

        // Buffer size for file reading operations (64KB)
        private const int FILE_READ_BUFFER_SIZE = 65536;

        // Maximum number of threads to use when scanning files in parallel
        private const int MAX_PARALLEL_FILES = 4;

        // Header signature to identify FSB5 files in binary streams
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

        // --- FMOD System Objects ---
        private FMOD.Studio.System _studioSystem;
        private FMOD.System _coreSystem;

        // Lock object to ensure thread safety when accessing the Core System
        private static readonly object _coreSystemLock = new object();

        // --- Playback Objects ---
        private FMOD.Channel _currentChannel;
        private FMOD.Studio.EventInstance _currentEvent;
        private FMOD.Sound _loadedSound;

        // --- Playback State ---
        private bool _isPlaying = false;
        private uint _currentTotalLengthMs = 0;
        private bool _isDraggingSeek = false;

        // --- UI & Selection State ---
        private NodeData _currentSelection = null;
        private List<TreeNode> _originalNodes = new List<TreeNode>(); // Backup for search filtering
        private List<string> _tempDirectories = new List<string>(); // Track temp folders for cleanup

        // --- Timers & Utils ---
        private readonly System.Windows.Forms.Timer _uiTimer; // For FMOD updates and non-critical UI
        private readonly System.Threading.Timer _progressTimer; // High-priority timer for progress bar and elapsed time
        private readonly System.Windows.Forms.Timer _searchDebounceTimer; // Delays search to prevent lag
        private readonly Stopwatch _scanStopwatch = new Stopwatch(); // Measures operation time

        // --- Process Flags ---
        private volatile bool _isWorking = false; // General flag for any long-running operation
        private volatile bool _isScanning = false; // Specific flag for file scanning progress
        private volatile bool _isClosing = false;
        private bool _isUpdatingChecks = false; // Prevents recursive check events

        // --- Progress Tracking ---
        private int _totalFilesToScan = 0;
        private int _processedFilesCount = 0;
        private string _currentProcessingFile = "";

        // --- Logging Utility ---
        private LogWriter _logger;

        // --- Extraction Path Management ---
        private enum ExtractLocationMode { SameAsSource, CustomPath, AskEveryTime }
        private string _customExtractPath = string.Empty;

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

            // 4. Start UI Refresh Timers
            _uiTimer = new System.Windows.Forms.Timer { Interval = 30 };
            _uiTimer.Tick += UiTimer_Tick;
            _uiTimer.Start();

            _progressTimer = new System.Threading.Timer(ProgressTimer_Callback, null, Timeout.Infinite, Timeout.Infinite);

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
            treeViewInfo.ItemDrag += treeViewInfo_ItemDrag; // Enable Drag from TreeView

            // 8. Key Handling
            this.KeyPreview = true;

            // 9. ListView Events
            lvSearchResults.SelectedIndexChanged += LvSearchResults_SelectedIndexChanged;
            lvSearchResults.DoubleClick += LvSearchResults_DoubleClick;
            lvSearchResults.MouseClick += LvSearchResults_MouseClick;
            lvSearchResults.ColumnClick += LvSearchResults_ColumnClick;

            // Setup Extraction Location ComboBox
            cmbExtractLocation.Items.AddRange(new object[] {
                "Same as source file",
                "Custom path",
                "Ask every time"
            });
            cmbExtractLocation.SelectedIndex = 0; // Default to "Ask every time"
            cmbExtractLocation.SelectedIndexChanged += CmbExtractLocation_SelectedIndexChanged;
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
                // Initialize with default flags, 1024 max channels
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

        /// <summary>
        /// Adds custom items to the TreeView context menu.
        /// </summary>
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
            _progressTimer.Dispose();
            StopAudio();

            // Dispose Logger
            _logger?.Dispose();

            this.Enabled = false;
            lblStatus.Text = "Closing application... Cleaning up resources...";
            progressBar.Style = ProgressBarStyle.Marquee;
            progressBar.Visible = true;
            Application.DoEvents();

            // Run cleanup on a background task to prevent UI freeze
            Task.Run(async () =>
            {
                if (_studioSystem.isValid()) _studioSystem.release();

                // Clean up temporary files created during Drag&Drop and Repacking
                foreach (var dir in _tempDirectories)
                {
                    try
                    {
                        if (Directory.Exists(dir))
                        {
                            await Task.Run(() => Directory.Delete(dir, true));
                        }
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
        /// High-priority timer callback running on a background thread.
        /// Safely updates the progress bar and elapsed time label.
        /// </summary>
        private void ProgressTimer_Callback(object state)
        {
            if (!_isWorking || _isClosing || this.IsDisposed || !this.IsHandleCreated)
                return;

            try
            {
                // Use BeginInvoke for non-blocking UI update requests
                this.BeginInvoke((MethodInvoker)delegate
                {
                    if (_isClosing || this.IsDisposed) return;

                    TimeSpan ts = _scanStopwatch.Elapsed;
                    lblElapsedTime.Text = $"Elapsed: {ts.Minutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds / 10:D2}";

                    if (_isScanning && _totalFilesToScan > 0)
                    {
                        int pct = (int)((float)Volatile.Read(ref _processedFilesCount) / _totalFilesToScan * 100);
                        if (progressBar.Value != pct) progressBar.Value = Math.Min(pct, 100);
                    }
                });
            }
            catch (Exception)
            {
                // Ignore exceptions during form closing.
            }
        }

        /// <summary>
        /// Standard UI Loop: Updates FMOD and non-critical UI elements.
        /// </summary>
        private void UiTimer_Tick(object sender, EventArgs e)
        {
            if (_isClosing) return;

            // Status text is now updated directly by the worker methods for better accuracy.
            // This timer is now only responsible for FMOD and Playback UI.

            // Update FMOD Engine
            if (_studioSystem.isValid()) _studioSystem.update();
            if (_coreSystem.hasHandle()) _coreSystem.update();

            // Update Playback GUI (Seekbar, Time)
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

            _isWorking = true;
            _isScanning = true;
            progressBar.Style = ProgressBarStyle.Blocks;
            _processedFilesCount = 0;
            _totalFilesToScan = 0;
            _currentProcessingFile = "Initializing...";
            _scanStopwatch.Restart();
            _progressTimer.Change(0, 50);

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

            List<string> allStringsBanks = new List<string>();

            try
            {
                // --- Discovery Phase (Threaded) ---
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

                            // Update status text during analysis
                            int currentCount = Volatile.Read(ref _processedFilesCount) + 1;
                            int percent = (_totalFilesToScan > 0) ? (currentCount * 100 / _totalFilesToScan) : 0;
                            string statusText = $"[ANALYZING] [{currentCount}/{_totalFilesToScan}] ({percent}%) | {fileName}";

                            this.BeginInvoke((MethodInvoker)delegate { lblStatus.Text = statusText; });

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
            }
            catch (Exception ex)
            {
                if (!_isClosing)
                    MessageBox.Show($"Error processing files: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                // --- Finalization ---
                _scanStopwatch.Stop();
                _progressTimer.Change(Timeout.Infinite, Timeout.Infinite);
                _isWorking = false;
                _isScanning = false;

                if (!_isClosing)
                {
                    lblElapsedTime.Text = $"Elapsed: {_scanStopwatch.Elapsed:mm\\:ss\\.ff}";
                    lblStatus.Text = $"[READY] -> {_totalFilesToScan} files loaded successfully.";
                    progressBar.Value = 0;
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
                    if (fs.Length < 64) return; // Not worth scanning if smaller than min FSB header size

                    byte[] buffer = new byte[FILE_READ_BUFFER_SIZE];
                    int bytesRead;
                    long position = 0;

                    while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        for (int i = 0; i < bytesRead - 3; i++)
                        {
                            // 1. Check for "FSB5" signature
                            if (buffer[i] == 'F' && buffer[i + 1] == 'S' && buffer[i + 2] == 'B' && buffer[i + 3] == '5')
                            {
                                long currentOffset = position + i;

                                // 2. Validate Header
                                if (IsValidFsbHeader(fs, currentOffset))
                                {
                                    fsbOffsets.Add((uint)currentOffset);
                                }
                            }
                        }

                        // Move back 64 bytes (min header size) to handle signatures spanning buffer boundaries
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
        /// Checks if the data at a given offset is a valid FSB5 header.
        /// </summary>
        private bool IsValidFsbHeader(FileStream fs, long offset)
        {
            long originalPosition = fs.Position; // Save current position
            try
            {
                // Ensure there is enough data to read a header
                if (offset + 64 > fs.Length)
                {
                    return false;
                }

                fs.Seek(offset, SeekOrigin.Begin);
                using (var br = new BinaryReader(fs, Encoding.ASCII, true)) // Set leaveOpen to true
                {
                    // Re-verify signature (optional but safe)
                    if (new string(br.ReadChars(4)) != "FSB5") return false;

                    int version = br.ReadInt32();
                    int numSamples = br.ReadInt32();
                    uint sampleHeadersSize = br.ReadUInt32();
                    uint dataSize = br.ReadUInt32();

                    // Simple sanity checks
                    // 1. Is the sample count abnormally high or low? (can be 0)
                    if (numSamples < 0 || numSamples > 10000) return false;

                    // 2. Do the header/data sizes exceed the total file size?
                    if (offset + sampleHeadersSize + dataSize > fs.Length + 1024) // Allow a small margin of error
                    {
                        return false;
                    }

                    // 3. Do sizes have reasonable non-zero values? (all zero is suspicious)
                    if (numSamples > 0 && sampleHeadersSize == 0 && dataSize == 0)
                    {
                        return false;
                    }
                }

                // If all checks pass, it is very likely a real header
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                fs.Seek(originalPosition, SeekOrigin.Begin); // Restore original position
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
                            // Temporarily set the selection to the right-clicked node
                            treeViewInfo.SelectedNode = targetNode;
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

        private async void exportCsvToolStripMenuItem_Click(object sender, EventArgs e) => await ExportToCsvAsync();
        private void extractCheckedToolStripMenuItem_Click(object sender, EventArgs e) => PerformExtraction(onlyChecked: true);
        private void extractAllToolStripMenuItem_Click(object sender, EventArgs e) => PerformExtraction(onlyChecked: false);
        private void exitToolStripMenuItem_Click(object sender, EventArgs e) => Close();

        /// <summary>
        /// Handles the user changing the extraction location option.
        /// If "Custom path" is selected, it immediately prompts the user to choose a directory.
        /// </summary>
        private void CmbExtractLocation_SelectedIndexChanged(object sender, EventArgs e)
        {
            var selectedMode = (ExtractLocationMode)cmbExtractLocation.SelectedIndex;

            if (selectedMode == ExtractLocationMode.CustomPath)
            {
                using (var fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "Select a custom folder for all future extractions.";
                    // If a path was previously set, start from there
                    if (!string.IsNullOrEmpty(_customExtractPath) && Directory.Exists(_customExtractPath))
                    {
                        fbd.SelectedPath = _customExtractPath;
                    }

                    if (fbd.ShowDialog() == DialogResult.OK)
                    {
                        _customExtractPath = fbd.SelectedPath;
                        lblStatus.Text = $"[INFO] Custom extraction path set to: {_customExtractPath}";
                    }
                    else
                    {
                        // If the user cancels setting a path, revert to a safer default to avoid confusion
                        cmbExtractLocation.SelectedIndex = (int)ExtractLocationMode.AskEveryTime;
                        lblStatus.Text = "[INFO] Custom path selection cancelled.";
                    }
                }
            }
        }

        /// <summary>
        /// Exports the current tree structure to a CSV file.
        /// </summary>
        private async Task ExportToCsvAsync()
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

                    await WriteAllTextAsync(sfd.FileName, sb.ToString());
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
        /// Determines the root directory for extraction based on the user's selection in the UI.
        /// Handles showing FolderBrowserDialog if "Ask every time" is selected.
        /// </summary>
        /// <returns>
        /// The base path for extraction. Returns null if the user cancels a dialog.
        /// Returns a special string "##SAME_AS_SOURCE##" for the same-as-source option.
        /// </returns>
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
                    // The path should have been set when the option was selected.
                    // This is a fallback in case the path becomes invalid (e.g., folder deleted).
                    if (string.IsNullOrEmpty(_customExtractPath) || !Directory.Exists(_customExtractPath))
                    {
                        MessageBox.Show("The previously set custom path is no longer valid. Please select a new one.", "Invalid Path", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        // Trigger the selection logic again
                        CmbExtractLocation_SelectedIndexChanged(null, null);

                        // Check if the path was successfully re-set
                        if (string.IsNullOrEmpty(_customExtractPath) || !Directory.Exists(_customExtractPath))
                        {
                            basePath = null; // User cancelled the re-selection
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

            // If a path is required but not provided (user cancellation), return null.
            if ((selectedMode == ExtractLocationMode.AskEveryTime || selectedMode == ExtractLocationMode.CustomPath) && string.IsNullOrEmpty(basePath))
            {
                lblStatus.Text = "[CANCELLED] -> Extraction cancelled by user.";
                return null;
            }

            return basePath;
        }


        /// <summary>
        /// Orchestrates the bulk extraction of audio files.
        /// </summary>
        private async void PerformExtraction(bool onlyChecked)
        {
            List<TreeNode> extractList = new List<TreeNode>();

            // Calculate scope
            if (onlyChecked == false) // "Extract All" menu was clicked
            {
                // Ignore current view (search results) and always use the original full tree.
                FindCheckedAudioNodesRecursive(_originalNodes, extractList, false);
            }
            else // "Extract Checked" menu was clicked, respect the current view
            {
                if (lvSearchResults.Visible)
                {
                    foreach (ListViewItem item in lvSearchResults.CheckedItems)
                    {
                        if (item.Tag is TreeNode node && node.Tag is NodeData d && d.Type == NodeType.AudioData)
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

            string basePath = await GetBasePathForExtractionAsync();
            if (basePath == null) // User cancelled the dialog
            {
                return;
            }

            string target = basePath;
            StopAudio();
            SetUiState(false);

            _isWorking = true;
            _isScanning = true;
            progressBar.Style = ProgressBarStyle.Blocks;
            _processedFilesCount = 0;
            _totalFilesToScan = extractList.Count;
            int failedCount = 0;
            long totalExtractedBytes = 0;

            _scanStopwatch.Restart();
            _progressTimer.Change(0, 50);

            // --- Init Logger (TSV/CSV Optimized) ---
            if (chkVerboseLog.Checked)
            {
                string logFileDirectory = (target == "##SAME_AS_SOURCE##") ?
                    Environment.GetFolderPath(Environment.SpecialFolder.Desktop) :
                    target;
                string logFile = Path.Combine(logFileDirectory, $"ExtractionLog_{DateTime.Now:yyyyMMdd_HHmmss}.log");
                _logger = new LogWriter(logFile);
                _logger.WriteRaw("[INFO] === Extraction Session Started ===");
                _logger.WriteRaw($"[INFO] App Version: 3.0.0 | FMOD Version: 2.03.06");
                _logger.WriteRaw($"[INFO] Target Directory: {target}");
                _logger.WriteRaw($"[INFO] Total Files Queue: {_totalFilesToScan}");
                _logger.WriteRaw("");
                _logger.WriteRaw("Timestamp\tLevel\tSourceFile\tEventName\tResult\tFormat\tDuration(ms)\tOutputPath\tTimeTaken(ms)");
            }

            await Task.Run(async () =>
            {
                foreach (var audioNode in extractList)
                {
                    var data = audioNode.Tag as NodeData;

                    // Update status text
                    int currentCount = Interlocked.Increment(ref _processedFilesCount);
                    int percent = (_totalFilesToScan > 0) ? (currentCount * 100 / _totalFilesToScan) : 0;
                    string containerName = Path.GetFileName(data.CachedAudio.SourcePath);
                    string itemName = data.CachedAudio.Name;
                    string statusText = $"[EXTRACTING] [{currentCount}/{_totalFilesToScan}] ({percent}%) | {containerName} -> {itemName}";
                    this.BeginInvoke((MethodInvoker)delegate { lblStatus.Text = statusText; });

                    // --- Determine final output directory ---
                    string baseOutputDir = (target == "##SAME_AS_SOURCE##")
                        ? Path.GetDirectoryName(data.CachedAudio.SourcePath)
                        : target;

                    string subPath = GetExtractionSubPath(audioNode);
                    string finalDir = Path.Combine(baseOutputDir, subPath);
                    Directory.CreateDirectory(finalDir);

                    var (success, bytesWritten) = await ExtractItemWithLogAsync(data, finalDir);
                    if (!success) Interlocked.Increment(ref failedCount);
                    Interlocked.Add(ref totalExtractedBytes, bytesWritten);
                }
            });


            _isWorking = false;
            _isScanning = false;
            _scanStopwatch.Stop();
            _progressTimer.Change(Timeout.Infinite, Timeout.Infinite);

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
            lblStatus.Text = $"[COMPLETE] -> Extraction finished. Success: {_totalFilesToScan - failedCount}, Failed: {failedCount}";
            lblElapsedTime.Text = $"Elapsed: {_scanStopwatch.Elapsed:mm\\:ss\\.ff}";
            Application.DoEvents();

            SetUiState(true);
            string reportMessage = $"Process Complete!\n\n" +
                                   $"Total Processed: {_totalFilesToScan}\n" +
                                   $"Success: {_totalFilesToScan - failedCount}\n" +
                                   $"Failed: {failedCount}\n\n" +
                                   $"Elapsed Time: {_scanStopwatch.Elapsed:mm\\:ss\\.ff}";

            MessageBoxIcon icon = failedCount > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information;
            MessageBox.Show(reportMessage, "Extraction Report", MessageBoxButtons.OK, icon);

            progressBar.Value = 0;
            lblStatus.Text = "[READY] -> Waiting for next operation.";
        }

        private async Task<(bool success, long bytesWritten)> ExtractItemWithLogAsync(NodeData data, string outputDir)
        {
            string p = Path.Combine(outputDir, SanitizeFileName(data.CachedAudio.Name) + ".wav");

            Stopwatch sw = Stopwatch.StartNew();
            long writtenBytes = await ExtractSingleWavAsync(data.CachedAudio, p);
            sw.Stop();

            if (writtenBytes >= 0)
            {
                string sourceName = Path.GetFileName(data.CachedAudio.SourcePath);
                string formatInfo = $"{data.CachedAudio.Format}/{data.CachedAudio.Channels}ch/{data.CachedAudio.Bits}bit";
                _logger?.LogTSV(LogLevel.INFO, sourceName, data.CachedAudio.Name, "OK", formatInfo, data.CachedAudio.LengthMs.ToString(), p, sw.ElapsedMilliseconds.ToString());
                return (true, writtenBytes);
            }
            else
            {
                string sourceName = Path.GetFileName(data.CachedAudio.SourcePath);
                _logger?.LogTSV(LogLevel.ERROR, sourceName, data.CachedAudio.Name, "FAIL", "-", "-", "Error Code Logged", sw.ElapsedMilliseconds.ToString());
                return (false, 0);
            }
        }

        /// <summary>
        /// Recursively finds all checked audio nodes from a collection and adds them to a list.
        /// This method handles various collection types like List<TreeNode> and TreeNodeCollection.
        /// </summary>
        private void FindCheckedAudioNodesRecursive(System.Collections.IEnumerable nodes, List<TreeNode> foundNodes, bool onlyChecked)
        {
            foreach (TreeNode n in nodes)
            {
                if (n.Tag is NodeData d && d.Type == NodeType.AudioData && (!onlyChecked || n.Checked))
                {
                    foundNodes.Add(n);
                }
                if (n.Nodes.Count > 0)
                {
                    // The recursive call works because n.Nodes also implements IEnumerable.
                    FindCheckedAudioNodesRecursive(n.Nodes, foundNodes, onlyChecked);
                }
            }
        }


        /// <summary>
        /// Determines the relative sub-path for extraction based on an audio node's position in the tree.
        /// This centralizes the folder structure logic.
        /// </summary>
        /// <param name="audioNode">The TreeNode representing the audio file to be extracted.</param>
        /// <returns>A relative path string, e.g., "BankFileName\FsbFileName" or just "FsbFileName".</returns>
        private string GetExtractionSubPath(TreeNode audioNode)
        {
            if (audioNode?.Parent == null || !(audioNode.Tag is NodeData))
            {
                return "Uncategorized";
            }

            var parentNode = audioNode.Parent;
            var parentData = parentNode.Tag as NodeData;

            // Case 1: Parent is a root node (a standalone .fsb or a .bank with one logical FSB)
            if (parentNode.Parent == null)
            {
                // The source file path is stored in ExtraInfo
                string rootFileName = parentData.ExtraInfo as string;
                return SanitizeFileName(Path.GetFileNameWithoutExtension(rootFileName));
            }
            // Case 2: Parent is an intermediate FSB node inside a .bank file
            else
            {
                var grandparentNode = parentNode.Parent;
                var grandparentData = grandparentNode.Tag as NodeData;

                // The source bank file path
                string bankFileName = grandparentData.ExtraInfo as string;
                // The name of the intermediate FSB node
                string fsbNodeName = parentNode.Text;

                return Path.Combine(
                    SanitizeFileName(Path.GetFileNameWithoutExtension(bankFileName)),
                    SanitizeFileName(Path.GetFileNameWithoutExtension(fsbNodeName))
                );
            }
        }

        /// <summary>
        /// Reads audio data from FMOD and writes a valid WAV file asynchronously.
        /// Returns bytes written or -1 on failure.
        /// </summary>
        private async Task<long> ExtractSingleWavAsync(AudioInfo info, string outputPath)
        {
            Sound s = new Sound();
            Sound sub = new Sound();
            long bytesWritten = -1;

            try
            {
                await Task.Run(() => // Move FMOD's blocking operations off the UI thread
                {
                    lock (_coreSystemLock)
                    {
                        CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };

                        if (_coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY, ref ex, out s) != RESULT.OK)
                        {
                            _logger?.WriteRaw($"[ERROR] FMOD createSound failed for {info.SourcePath}");
                            return; // Exit Task
                        }

                        s.getNumSubSounds(out int num);
                        if (info.Index < num) s.getSubSound(info.Index, out sub);
                        else sub = s;

                        // Get Raw Data info
                        sub.getLength(out uint lenBytes, TIMEUNIT.PCMBYTES);
                        sub.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                        sub.getDefaults(out float rate, out _);

                        using (FileStream fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096))
                        {
                            byte[] header = CreateWavHeader((int)lenBytes, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT);
                            fs.Write(header, 0, header.Length);

                            sub.seekData(0);
                            byte[] buf = new byte[4096];
                            uint totalRead = 0;

                            while (totalRead < lenBytes)
                            {
                                sub.readData(buf, out uint read);
                                if (read == 0) break;
                                fs.Write(buf, 0, (int)read);
                                totalRead += read;
                            }
                            bytesWritten = fs.Length;
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                _logger?.WriteRaw($"[ERROR] Exception in ExtractSingleWavAsync: {ex.Message} | File: {info.Name}");
                bytesWritten = -1;
            }
            finally
            {
                lock (_coreSystemLock)
                {
                    if (sub.hasHandle() && sub.handle != s.handle) sub.release();
                    SafeRelease(ref s);
                }
            }

            return bytesWritten;
        }

        private byte[] CreateWavHeader(int length, int rate, int channels, int bits, bool isFloat)
        {
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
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
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Sanitizes a string to create a valid and readable file name.
        /// It intelligently replaces invalid characters with visually similar Unicode counterparts
        /// and handles reserved file names.
        /// </summary>
        /// <param name="name">The input string to sanitize.</param>
        /// <returns>A file-system-safe string.</returns>
        private string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "_";

            // --- Step 1: Intelligent character replacement for readability ---
            string sanitized = name
                .Replace(':', '：')
                .Replace('*', '＊')
                .Replace('?', '？')
                .Replace('"', '＂')
                .Replace('<', '〈')
                .Replace('>', '〉')
                .Replace('|', '｜')
                .Replace('/', '／')
                .Replace('\\', '＼');

            // --- Step 2: Replace remaining invalid characters with an underscore ---
            // This includes control characters that Path.GetInvalidFileNameChars() returns.
            var invalidChars = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(sanitized.Length);

            foreach (char c in sanitized)
            {
                sb.Append(invalidChars.Contains(c) ? '_' : c);
            }

            sanitized = sb.ToString();

            // --- Step 3: Handle reserved file names (e.g., CON, PRN, AUX) ---
            // This prevents creating files like "CON.wav" which is invalid in Windows.
            string nameWithoutExtension = Path.GetFileNameWithoutExtension(sanitized);
            if (FileSystemDefs.ReservedFileNames.Contains(nameWithoutExtension))
            {
                sanitized = "_" + sanitized;
            }

            return sanitized;
        }

        /// <summary>
        /// Defines sets of characters and names that are invalid for file systems.
        /// </summary>
        private static class FileSystemDefs
        {
            /// <summary>
            /// A set of device names reserved by Windows that cannot be used as file names.
            /// </summary>
            public static readonly HashSet<string> ReservedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "CON", "PRN", "AUX", "NUL",
                "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
            };
        }

        #endregion

        #region 11. Drag & Drop Out (TreeView to Explorer)

        private void treeViewInfo_ItemDrag(object sender, ItemDragEventArgs e)
        {
            if (!(e.Item is TreeNode draggedNode)) return;

            try
            {
                string tempDirectoryPath = Path.Combine(Path.GetTempPath(), "FmodExtractor_DragDrop_" + Guid.NewGuid());
                Directory.CreateDirectory(tempDirectoryPath);
                _tempDirectories.Add(tempDirectoryPath); // For later cleanup

                List<string> filesAndFoldersToDrag = new List<string>();

                // Find all audio nodes under the dragged node (including the node itself if it's audio)
                List<TreeNode> audioNodesToExtract = new List<TreeNode>();
                FindAudioNodesRecursive(draggedNode, audioNodesToExtract);

                if (audioNodesToExtract.Any())
                {
                    // Use a dictionary to group files by their target sub-directory
                    var folderToFileMap = new Dictionary<string, List<(AudioInfo, string)>>();

                    foreach (var audioNode in audioNodesToExtract)
                    {
                        string subPath = GetExtractionSubPath(audioNode);
                        if (!folderToFileMap.ContainsKey(subPath))
                        {
                            folderToFileMap[subPath] = new List<(AudioInfo, string)>();
                        }
                        var data = audioNode.Tag as NodeData;
                        string fileName = SanitizeFileName(audioNode.Text) + ".wav";
                        folderToFileMap[subPath].Add((data.CachedAudio, fileName));
                    }

                    // Extract files into the structured temp directory
                    foreach (var entry in folderToFileMap)
                    {
                        string targetDir = Path.Combine(tempDirectoryPath, entry.Key);
                        Directory.CreateDirectory(targetDir);
                        foreach (var (audioInfo, fileName) in entry.Value)
                        {
                            string finalPath = Path.Combine(targetDir, fileName);
                            // Run extraction synchronously for drag-drop
                            ExtractSingleWavAsync(audioInfo, finalPath).GetAwaiter().GetResult();
                        }
                    }

                    // Decide what to add to the drag data object
                    // If only one top-level folder was created, drag that folder. Otherwise, drag all contents.
                    var topLevelItems = Directory.GetFileSystemEntries(tempDirectoryPath);
                    filesAndFoldersToDrag.AddRange(topLevelItems);
                }

                if (filesAndFoldersToDrag.Any())
                {
                    DataObject data = new DataObject(DataFormats.FileDrop, filesAndFoldersToDrag.ToArray());
                    treeViewInfo.DoDragDrop(data, DragDropEffects.Copy);
                }
                else
                {
                    // If no audio files were found, we might clean up the empty temp dir
                    Directory.Delete(tempDirectoryPath);
                    _tempDirectories.Remove(tempDirectoryPath);
                }
            }
            catch (Exception ex)
            {
                // Log or show error if drag-drop prep fails
                MessageBox.Show($"Error preparing files for drag-and-drop: {ex.Message}", "Drag-Drop Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void FindAudioNodesRecursive(TreeNode startNode, List<TreeNode> foundNodes)
        {
            if (startNode.Tag is NodeData data && data.Type == NodeType.AudioData)
            {
                foundNodes.Add(startNode);
            }
            foreach (TreeNode childNode in startNode.Nodes)
            {
                FindAudioNodesRecursive(childNode, foundNodes);
            }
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
            var selectedNode = treeViewInfo.SelectedNode;
            if (selectedNode?.Tag is NodeData data && data.Type == NodeType.AudioData)
            {
                using (var fbd = new FolderBrowserDialog { Description = "Select a folder to extract the audio file into." })
                {
                    if (fbd.ShowDialog() == DialogResult.OK)
                    {
                        string baseOutputDir = fbd.SelectedPath;
                        string subPath = GetExtractionSubPath(selectedNode);
                        string finalDir = Path.Combine(baseOutputDir, subPath);
                        Directory.CreateDirectory(finalDir);

                        string finalFilePath = Path.Combine(finalDir, SanitizeFileName(selectedNode.Text) + ".wav");

                        bool success = await ExtractSingleWavAsync(data.CachedAudio, finalFilePath) >= 0;
                        if (success)
                        {
                            MessageBox.Show($"File successfully saved to:\n{finalFilePath}", "Extraction Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        }
                        else
                        {
                            MessageBox.Show("Failed to extract audio file.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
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

            OpenFileDialog ofd = new OpenFileDialog
            {
                Filter = "Audio Files|*.wav;*.ogg;*.mp3;*.flac|All Files|*.*",
                Title = "Select Replacement Audio File"
            };
            if (ofd.ShowDialog() != DialogResult.OK) return;

            string replacementAudioPath = ofd.FileName;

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

            RebuildOptions rebuildOptions;
            using (var optionsForm = new RebuildOptionsForm(audioInfo, replacementAudioPath))
            {
                if (optionsForm.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
                rebuildOptions = optionsForm.Options;
            }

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

            SetUiState(false);
            _isWorking = true;
            _isScanning = false;
            progressBar.Style = ProgressBarStyle.Marquee;
            lblStatus.Text = "Starting rebuild process...";
            StopAudio();

            _scanStopwatch.Restart();
            _progressTimer.Change(0, 50);

            bool success = false;
            string workspacePath = null;

            try
            {
                var (rebuildSuccess, path) = await PerformRebuildAndRepackAsync(nodeData, replacementAudioPath, finalSavePath, rebuildOptions, (status) =>
                {
                    if (InvokeRequired)
                    {
                        BeginInvoke(new Action(() => { lblStatus.Text = status; }));
                    }
                    else
                    {
                        lblStatus.Text = status;
                    }
                });

                success = rebuildSuccess;
                workspacePath = path;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"A critical error occurred during the rebuild process:\n\n{ex.Message}", "Rebuild Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                success = false;
            }
            finally
            {
                _isWorking = false;
                _scanStopwatch.Stop();
                _progressTimer.Change(Timeout.Infinite, Timeout.Infinite);

                if (workspacePath != null && Directory.Exists(workspacePath))
                {
                    try { await Task.Run(() => Directory.Delete(workspacePath, true)); } catch { /* ignore */ }
                }

                progressBar.Style = ProgressBarStyle.Blocks;
                progressBar.Value = 0;
                SetUiState(true);

                lblStatus.Text = success ? "[COMPLETE] -> Rebuild successful." : "[ERROR] -> Rebuild failed.";
                lblElapsedTime.Text = $"Elapsed: {_scanStopwatch.Elapsed:mm\\:ss\\.ff}";

                if (success)
                {
                    MessageBox.Show($"Successfully rebuilt and saved to:\n{finalSavePath}", "Rebuild Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        #region Rebuild Helpers (Binary Search Implementation)

        /// <summary>
        /// Builds an FSB with the specified quality and returns its size on success. Returns -1 on failure.
        /// </summary>
        private async Task<long> BuildAndGetSizeAsync(string sourceAudioPath, string outputPath, RebuildOptions options, int quality, Action<string> updateStatus)
        {
            var tempOptions = new RebuildOptions
            {
                EncodingFormat = options.EncodingFormat,
                Quality = quality
            };

            updateStatus($"[REBUILDING] (Step 2 of 4) | Finding Quality -> Trial with {quality}%...");

            bool success = await RunFsBankClAsync(sourceAudioPath, outputPath, tempOptions);

            if (success && File.Exists(outputPath))
            {
                long size = new FileInfo(outputPath).Length;
                updateStatus($"[REBUILDING] (Step 2 of 4) | Finding Quality -> {quality}% = {size} bytes");
                return size;
            }
            else
            {
                updateStatus($"[REBUILDING] (Step 2 of 4) | Finding Quality -> Build failed at {quality}%");
                return -1;
            }
        }

        /// <summary>
        /// Uses a binary search to find the optimal quality to build an FSB that fits a target size.
        /// For fixed-size formats (PCM, FADPCM), it performs a single build and prompts the user for confirmation if the size exceeds the target.
        /// </summary>
        private async Task<bool> RunFsBankClWithSizeModeAsync_BinarySearch(string sourceAudioPath, string outputPath, RebuildOptions options, long targetSize, Action<string> updateStatus)
        {
            bool canAdjustQuality = options.EncodingFormat == SOUND_TYPE.VORBIS || options.EncodingFormat == SOUND_TYPE.OPUS;

            if (!canAdjustQuality)
            {
                updateStatus($"[REBUILDING] (Step 2 of 4) | Building with fixed format ({options.EncodingFormat})...");
                long newSize = await BuildAndGetSizeAsync(sourceAudioPath, outputPath, options, options.Quality, (s) => { });

                if (newSize == -1)
                {
                    updateStatus($"[ERROR] -> Build failed. fsbankcl.exe may have encountered an error.");
                    return false;
                }

                // If the build results in a larger file, confirm with the user before proceeding.
                if (newSize > targetSize)
                {
                    updateStatus($"[WAITING] Awaiting user confirmation for oversized file...");

                    string warningMessage = "Rebuild Warning: The resulting file is larger than the original.\n\n" +
                                            $" • Original Size: {targetSize} bytes\n" +
                                            $" • New Size:      {newSize} bytes (+{newSize - targetSize} bytes)\n\n" +
                                            "Patching this oversized FSB into a .bank file will likely corrupt it.\n" +
                                            "This is only safe if you are saving it as a standalone .fsb file.\n\n" +
                                            "Do you want to proceed and save the oversized file?";

                    DialogResult result = MessageBox.Show(warningMessage, "Oversized File Warning", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

                    if (result == DialogResult.No)
                    {
                        updateStatus($"[CANCELLED] -> User cancelled the operation due to oversized file.");
                        return false; // User chose not to proceed.
                    }

                    // User confirmed to proceed with the oversized file.
                    updateStatus($"[PROCEEDING] -> User chose to proceed with the oversized file.");
                    return true;
                }

                if (newSize < targetSize)
                {
                    updateStatus($"[REBUILDING] (Step 3 of 4) | Padding FSB with {targetSize - newSize} bytes...");
                    using (var fs = new FileStream(outputPath, FileMode.Append, FileAccess.Write))
                    {
                        fs.SetLength(targetSize);
                    }
                }
                return true;
            }

            int minQuality = 0;
            int maxQuality = 100;
            int bestKnownQuality = -1;

            updateStatus("[REBUILDING] (Step 2 of 4) | Starting binary search for optimal quality...");

            while (minQuality <= maxQuality)
            {
                int midQuality = minQuality + (maxQuality - minQuality) / 2;
                string tempBuildPath = outputPath + ".tmp";

                long currentSize = await BuildAndGetSizeAsync(sourceAudioPath, tempBuildPath, options, midQuality, updateStatus);

                if (File.Exists(tempBuildPath))
                {
                    try { File.Delete(tempBuildPath); } catch { }
                }

                if (currentSize != -1 && currentSize <= targetSize)
                {
                    bestKnownQuality = midQuality;
                    minQuality = midQuality + 1;
                }
                else
                {
                    maxQuality = midQuality - 1;
                }
            }

            if (bestKnownQuality == -1)
            {
                updateStatus($"[ERROR] -> Could not find any quality that fits within {targetSize} bytes.");
                return false;
            }

            updateStatus($"[REBUILDING] (Step 3 of 4) | Optimal quality found: {bestKnownQuality}%. Performing final build...");
            long finalSize = await BuildAndGetSizeAsync(sourceAudioPath, outputPath, options, bestKnownQuality, (s) => { });

            if (finalSize == -1 || finalSize > targetSize)
            {
                updateStatus($"[ERROR] -> Final build with quality {bestKnownQuality}% failed or exceeded size.");
                return false;
            }

            if (finalSize < targetSize)
            {
                updateStatus($"[REBUILDING] (Step 3 of 4) | Padding final FSB with {targetSize - finalSize} bytes...");
                using (var fs = new FileStream(outputPath, FileMode.Append, FileAccess.Write))
                {
                    fs.SetLength(targetSize);
                }
            }

            return true;
        }

        #endregion

        private async Task<(bool Success, string WorkspacePath)> PerformRebuildAndRepackAsync(NodeData targetNode, string replacementAudioPath, string finalSavePath, RebuildOptions options, Action<string> updateStatus)
        {
            string workspacePath = null;

            try
            {
                updateStatus("[REBUILDING] (Step 1 of 4) | Preparing workspace...");
                workspacePath = await SetupWorkspaceAsync(targetNode, updateStatus);
                _tempDirectories.Add(workspacePath);

                updateStatus("[REBUILDING] (Step 1 of 4) | Replacing audio file...");
                await ReplaceAudioInWorkspaceAsync(workspacePath, targetNode.CachedAudio.Index, replacementAudioPath, options);

                string rebuiltFsbPath = Path.Combine(workspacePath, "rebuilt.fsb");
                string buildListPath = Path.Combine(workspacePath, "buildlist.txt");

                byte[] originalBankData = await ReadAllBytesAsync(targetNode.CachedAudio.SourcePath);
                long originalFsbSize = GetOriginalFsbLength(originalBankData, targetNode.FsbChunkOffset);

                if (originalFsbSize <= 0)
                {
                    updateStatus("[ERROR] -> Could not determine original FSB size.");
                    MessageBox.Show("Failed to determine the size of the original sound data. Cannot proceed.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return (false, workspacePath);
                }

                updateStatus($"[REBUILDING] (Step 2 of 4) | Target size: {originalFsbSize} bytes. Finding optimal quality...");

                bool buildSuccess = await RunFsBankClWithSizeModeAsync_BinarySearch(buildListPath, rebuiltFsbPath, options, originalFsbSize, updateStatus);

                if (!buildSuccess)
                {
                    updateStatus("[ERROR] -> fsbankcl.exe failed to meet size constraints!");
                    return (false, workspacePath);
                }

                updateStatus("[REBUILDING] (Step 4 of 4) | Patching original file with new FSB...");
                await PatchFileWithNewFsbAsync(targetNode, rebuiltFsbPath, finalSavePath, originalBankData);

                return (true, workspacePath);
            }
            catch (Exception ex)
            {
                updateStatus($"[ERROR] -> {ex.Message}");
                return (false, workspacePath);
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
                await Task.Run(() => Directory.Delete(workspacePath, true));
            }
            Directory.CreateDirectory(workspacePath);

            string audioSourcePath = Path.Combine(workspacePath, "AudioSource");
            Directory.CreateDirectory(audioSourcePath);

            byte[] fsbData;
            using (var fs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true))
            {
                fs.Seek(fsbOffset, SeekOrigin.Begin);
                fsbData = new byte[fs.Length - fsbOffset];
                await fs.ReadAsync(fsbData, 0, fsbData.Length);
            }

            string tempFsbPath = Path.Combine(workspacePath, "source.fsb");
            await WriteAllBytesAsync(tempFsbPath, fsbData);

            // [FIX] Create a list to store file paths for buildlist.txt
            List<string> buildListPaths = new List<string>();

            var manifest = await Task.Run(async () =>
            {
                var localManifest = new FsbManifest();
                var subSoundInfos = new List<SubSoundManifestInfo>();

                Sound fsbSound = new Sound();

                try
                {
                    CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                    CheckFmodResult(_coreSystem.createSound(tempFsbPath, MODE.OPENONLY, ref exinfo, out fsbSound));

                    fsbSound.getNumSubSounds(out int numSubSounds);
                    if (numSubSounds == 0) numSubSounds = 1;

                    for (int i = 0; i < numSubSounds; i++)
                    {
                        this.BeginInvoke((MethodInvoker)delegate { updateStatus($"[REBUILDING] (Step 1 of 4) | Extracting sub-sound {i + 1} of {numSubSounds}..."); });

                        Sound subSound = new Sound();
                        try
                        {
                            if (numSubSounds > 1) fsbSound.getSubSound(i, out subSound);
                            else subSound = fsbSound;

                            var subInfo = GetAudioInfo(subSound, i, tempFsbPath, 0);
                            if (i == 0) localManifest.BuildFormat = subInfo.Type;

                            // 1. Create Index Folder
                            string indexFolder = i.ToString("D3");
                            string subDirectoryPath = Path.Combine(audioSourcePath, indexFolder);
                            Directory.CreateDirectory(subDirectoryPath);

                            // 2. Save with ORIGINAL Name
                            string fileNameOnly = SanitizeFileName($"{subInfo.Name}.wav");
                            string fullWavPath = Path.Combine(subDirectoryPath, fileNameOnly);

                            await ExtractSingleWavAsync(subInfo, fullWavPath);

                            // [FIX] Add absolute path to build list
                            buildListPaths.Add(fullWavPath);

                            string relativePath = Path.Combine(indexFolder, fileNameOnly);
                            subSoundInfos.Add(new SubSoundManifestInfo
                            {
                                Index = i,
                                Name = subInfo.Name,
                                OriginalFileName = relativePath,
                                Looping = (subInfo.Mode & MODE.LOOP_NORMAL) != 0,
                                LoopStart = subInfo.LoopStart,
                                LoopEnd = subInfo.LoopEnd,
                            });
                        }
                        finally
                        {
                            if (subSound.hasHandle() && subSound.handle != fsbSound.handle) subSound.release();
                        }
                    }
                    localManifest.SubSounds = subSoundInfos;
                    return localManifest;
                }
                finally
                {
                    if (fsbSound.hasHandle()) fsbSound.release();
                }
            });

            // [FIX] Generate buildlist.txt
            string buildListFile = Path.Combine(workspacePath, "buildlist.txt");
            await WriteAllTextAsync(buildListFile, string.Join(Environment.NewLine, buildListPaths));

            string manifestPath = Path.Combine(workspacePath, "manifest.json");
            await WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(manifest, Formatting.Indented));

            return workspacePath;
        }

        private async Task ReplaceAudioInWorkspaceAsync(string workspacePath, int targetIndex, string newAudioPath, RebuildOptions options)
        {
            string manifestPath = Path.Combine(workspacePath, "manifest.json");
            var manifestText = await ReadAllTextAsync(manifestPath);
            var manifest = JsonConvert.DeserializeObject<FsbManifest>(manifestText);

            var targetSubSound = manifest.SubSounds.FirstOrDefault(s => s.Index == targetIndex);
            if (targetSubSound == null)
            {
                throw new Exception($"Could not find sub-sound with index {targetIndex} in manifest.");
            }

            string audioSourcePath = Path.Combine(workspacePath, "AudioSource");
            string targetWavPath = Path.Combine(audioSourcePath, targetSubSound.OriginalFileName);

            Sound newSound;
            CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };

            lock (_coreSystemLock)
            {
                CheckFmodResult(_coreSystem.createSound(newAudioPath, MODE.CREATESTREAM, ref exinfo, out newSound));
            }

            var tempInfo = GetAudioInfo(newSound, 0, newAudioPath, 0);
            await ExtractSingleWavAsync(tempInfo, targetWavPath);

            lock (_coreSystemLock)
            {
                newSound.release();
            }

            manifest.BuildFormat = options.EncodingFormat;
            await WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(manifest, Formatting.Indented));
        }

        private async Task<bool> RunFsBankClAsync(string sourceAudioPath, string outputPath, RebuildOptions options)
        {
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

            try
            {
                using (var process = new Process())
                {
                    process.StartInfo.FileName = FsBankClExecutable;
                    process.StartInfo.Arguments = $"-o \"{outputPath}\" -format {formatArg} {qualityArg} \"{sourceAudioPath}\"";
                    process.StartInfo.RedirectStandardOutput = true;
                    process.StartInfo.RedirectStandardError = true;
                    process.StartInfo.UseShellExecute = false;
                    process.StartInfo.CreateNoWindow = true;
                    process.StartInfo.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;

                    process.Start();

                    // Asynchronously read streams to prevent deadlocks
                    var outputTask = process.StandardOutput.ReadToEndAsync();
                    var errorTask = process.StandardError.ReadToEndAsync();

                    // Asynchronously wait for the process to exit
                    await Task.Run(() => process.WaitForExit());

                    // Wait for the stream reading to complete
                    await Task.WhenAll(outputTask, errorTask);

                    string error = await errorTask;

                    if (process.ExitCode != 0)
                    {
                        System.Diagnostics.Debug.WriteLine($"fsbankcl.exe exited with code {process.ExitCode}.");
                        if (!string.IsNullOrWhiteSpace(error))
                        {
                            System.Diagnostics.Debug.WriteLine($"Error Output: {error}");
                        }
                        return false;
                    }
                    return process.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"An exception occurred while running fsbankcl.exe: {ex.Message}");
                return false;
            }
        }

        private async Task PatchFileWithNewFsbAsync(NodeData targetNode, string newFsbPath, string finalSavePath, byte[] originalBankData)
        {
            string sourcePath = targetNode.CachedAudio.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;
            byte[] newFsbData = await ReadAllBytesAsync(newFsbPath);

            if (fsbOffset == 0 && Path.GetExtension(sourcePath).ToLower() == ".fsb")
            {
                await WriteAllBytesAsync(finalSavePath, newFsbData);
                return;
            }

            long oldFsbLength = GetOriginalFsbLength(originalBankData, fsbOffset);

            using (var fs = new FileStream(finalSavePath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true))
            {
                await fs.WriteAsync(originalBankData, 0, (int)fsbOffset);
                await fs.WriteAsync(newFsbData, 0, newFsbData.Length);

                long suffixStart = fsbOffset + oldFsbLength;
                if (suffixStart < originalBankData.Length)
                {
                    await fs.WriteAsync(originalBankData, (int)suffixStart, (int)(originalBankData.Length - suffixStart));
                }
            }
        }

        private long GetOriginalFsbLength(byte[] bankData, long fsbOffset)
        {
            const int fileSizeOffset = 0x08;
            const int sampleHeadersSizeOffset = 0x0C;
            const int dataSizeOffset = 0x10;

            if (fsbOffset + 0x14 > bankData.Length)
            {
                return FallbackGetFsbLength(bankData, fsbOffset);
            }

            try
            {
                uint totalChunkSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + fileSizeOffset));
                if (totalChunkSize > 0 && fsbOffset + totalChunkSize <= bankData.Length)
                {
                    uint sampleHeadersSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + sampleHeadersSizeOffset));
                    uint dataSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + dataSizeOffset));

                    if (totalChunkSize >= 64 + sampleHeadersSize + dataSize)
                    {
                        return totalChunkSize;
                    }
                }
            }
            catch { }

            return FallbackGetFsbLength(bankData, fsbOffset);
        }

        private long FallbackGetFsbLength(byte[] bankData, long fsbOffset)
        {
            byte[] signature = { 0x46, 0x53, 0x42, 0x35 }; // "FSB5"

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
                    return i - fsbOffset;
                }
            }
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

        /// <summary>
        /// Asynchronously reads the entire content of a file into a byte array.
        /// This is a replacement for File.ReadAllBytes to prevent UI thread blocking.
        /// </summary>
        private async Task<byte[]> ReadAllBytesAsync(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true))
            using (MemoryStream ms = new MemoryStream())
            {
                await fs.CopyToAsync(ms);
                return ms.ToArray();
            }
        }

        /// <summary>
        /// Asynchronously reads the entire content of a text file.
        /// </summary>
        private async Task<string> ReadAllTextAsync(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 4096, useAsync: true))
            using (StreamReader sr = new StreamReader(fs, Encoding.UTF8))
            {
                return await sr.ReadToEndAsync();
            }
        }

        /// <summary>
        /// Asynchronously writes a string to a file.
        /// </summary>
        private Task WriteAllTextAsync(string path, string contents)
        {
            byte[] encodedText = Encoding.UTF8.GetBytes(contents);
            return WriteAllBytesAsync(path, encodedText);
        }

        /// <summary>
        /// Asynchronously writes a byte array to a file.
        /// </summary>
        private async Task WriteAllBytesAsync(string path, byte[] data)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true))
            {
                await fs.WriteAsync(data, 0, data.Length);
            }
        }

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
            public uint DataOffset; // Offset of the raw audio data *within* the FSB chunk.
            public uint DataLength; // Length in bytes of the raw/compressed audio data stream.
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

        #endregion
    }
}