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

namespace FmodAnalyzer
{
    public partial class MainForm : Form
    {
        #region Constants & Enums

        // Image List Indices for TreeView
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

        private enum NodeType { Bank, Event, Bus, VCA, FsbFile, SubSound, AudioData }

        #endregion

        #region Fields

        // --- FMOD Systems ---
        private FMOD.Studio.System _studioSystem;
        private FMOD.System _coreSystem;
        private static readonly object _coreSystemLock = new object(); // Ensures thread safety for Core API calls

        // --- Playback State ---
        private FMOD.Channel _currentChannel;
        private FMOD.Studio.EventInstance _currentEvent;
        private FMOD.Sound _loadedSound;

        private bool _isPlaying = false;
        private uint _currentTotalLengthMs = 0;
        private bool _isDraggingSeek = false;

        // --- Data & Selection ---
        private NodeData _currentSelection = null;
        private List<TreeNode> _originalNodes = new List<TreeNode>(); // Backup for search cancellation

        // --- UI & Timing ---
        private readonly System.Windows.Forms.Timer _uiTimer;
        private readonly System.Windows.Forms.Timer _searchDebounceTimer;
        private readonly Stopwatch _scanStopwatch = new Stopwatch();

        // --- Process State flags ---
        private volatile bool _isScanning = false;
        private volatile bool _isClosing = false;
        private bool _isUpdatingChecks = false; // Prevents recursive check events

        // --- Progress Tracking ---
        private int _totalFilesToScan = 0;
        private int _processedFilesCount = 0;
        private string _currentProcessingFile = "";

        #endregion

        #region Data Structures

        /// <summary>
        /// Holds metadata for a TreeView node.
        /// </summary>
        private class NodeData
        {
            public NodeType Type { get; set; }
            public object Data { get; set; } // Stores FMOD Objects (EventDescription, Bank, etc.)
            public string ExtraInfo { get; set; } // Stores file paths or extra strings
            public AudioInfo CachedAudio { get; set; } // Stores extracted audio metadata
        }

        /// <summary>
        /// Struct to cache audio properties to avoid frequent FMOD calls.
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
            public long FileOffset;
        }

        #endregion

        #region Constructor & Initialization

        public MainForm()
        {
            InitializeComponent();
            SetupIcons();
            InitializeFmod();
            SetupAdditionalContextMenu();

            // Setup UI Event Bindings
            treeViewInfo.AfterCheck += TreeViewInfo_AfterCheck;

            // Initialize Playback UI Timer (approx 30fps)
            _uiTimer = new System.Windows.Forms.Timer { Interval = 30 };
            _uiTimer.Tick += UiTimer_Tick;
            _uiTimer.Start();

            // Initialize Search Optimization Timer (Debounce)
            _searchDebounceTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _searchDebounceTimer.Tick += SearchDebounceTimer_Tick;

            // Setup Drag & Drop
            this.AllowDrop = true;
            this.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            this.DragDrop += MainForm_DragDropAsync;

            // Setup Slider Controls
            trackSeek.Minimum = 0;
            trackSeek.Maximum = 1000;
            chkLoop.CheckedChanged += chkLoop_CheckedChanged;

            // Setup Key Handling
            this.KeyPreview = true;
            this.KeyDown += MainForm_KeyDown;

            // Setup ListView Events
            lvSearchResults.SelectedIndexChanged += LvSearchResults_SelectedIndexChanged;
            lvSearchResults.DoubleClick += LvSearchResults_DoubleClick;
            lvSearchResults.MouseClick += LvSearchResults_MouseClick;
            lvSearchResults.ColumnClick += LvSearchResults_ColumnClick;
        }

        private void SetupIcons()
        {
            if (imageList1.Images.Count == 0)
            {
                imageList1.Images.Add("file", SystemIcons.WinLogo);      // Index 0
                imageList1.Images.Add("folder", SystemIcons.Shield);     // Index 1
                imageList1.Images.Add("event", SystemIcons.Exclamation); // Index 2
                imageList1.Images.Add("param", SystemIcons.Question);    // Index 3
                imageList1.Images.Add("bus", SystemIcons.Application);   // Index 4
                imageList1.Images.Add("vca", SystemIcons.Hand);          // Index 5
                imageList1.Images.Add("audio", SystemIcons.Information); // Index 6
            }
        }

        private void InitializeFmod()
        {
            try
            {
                // Create Studio System
                CheckFmodResult(FMOD.Studio.System.create(out _studioSystem));
                CheckFmodResult(_studioSystem.getCoreSystem(out _coreSystem));

                // Initialize: Max 1024 channels, Normal initialization flags
                CheckFmodResult(_studioSystem.initialize(1024, FMOD.Studio.INITFLAGS.NORMAL, FMOD.INITFLAGS.NORMAL, IntPtr.Zero));
            }
            catch (Exception ex)
            {
                MessageBox.Show($"FMOD Initialization Error: {ex.Message}\nThe application will exit.",
                    "Critical Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Application.Exit();
            }
        }

        private void SetupAdditionalContextMenu()
        {
            if (treeViewContextMenu != null)
            {
                // Hide context menu items that are handled dynamically
                if (playContextMenuItem != null) playContextMenuItem.Visible = false;
                if (stopContextMenuItem != null) stopContextMenuItem.Visible = false;

                // Insert 'Select All' functionality at the top
                ToolStripMenuItem selectAllItem = new ToolStripMenuItem("Select All");
                selectAllItem.Click += (s, e) => CheckAllInCurrentView();
                treeViewContextMenu.Items.Insert(0, selectAllItem);
            }
        }

        /// <summary>
        /// Releases FMOD resources upon closing the form.
        /// </summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _isClosing = true;
            _uiTimer.Stop();
            StopAudio();

            if (_studioSystem.isValid())
            {
                _studioSystem.release();
            }

            base.OnFormClosing(e);
        }

        #endregion

        #region FMOD Helper Methods

        /// <summary>
        /// Validates FMOD API results and throws exceptions on failure.
        /// </summary>
        private void CheckFmodResult(RESULT result)
        {
            if (result != RESULT.OK)
            {
                throw new Exception($"FMOD Error [{result}]: {FMOD.Error.String(result)}");
            }
        }

        private string GuidToString(GUID g) => $"{g.Data1:X8}-{g.Data2:X4}-{g.Data3:X4}-{g.Data4:X8}";

        #endregion

        #region UI Logic & Input Handling

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Shortcut: Ctrl + F to focus search
            if (keyData == (Keys.Control | Keys.F))
            {
                txtSearch.Focus();
                txtSearch.SelectAll();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void MainForm_KeyDown(object sender, KeyEventArgs e) { /* Placeholder for designer binding */ }

        /// <summary>
        /// Toggles the enabled state of UI controls during processing.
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

        private void UiTimer_Tick(object sender, EventArgs e)
        {
            if (_isClosing) return;

            // Update Scanning Status UI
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

            // Pump FMOD Events
            if (_studioSystem.isValid()) _studioSystem.update();
            if (_coreSystem.hasHandle()) _coreSystem.update();

            UpdatePlaybackStatus();
        }

        #endregion

        #region File Analysis Engine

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
            // 1. Reset State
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

            // Clear Views
            treeViewInfo.BeginUpdate();
            treeViewInfo.Nodes.Clear();
            listViewDetails.Items.Clear();
            _originalNodes.Clear();
            lvSearchResults.Items.Clear();
            lvSearchResults.Visible = false;
            treeViewInfo.Visible = true;

            // Unload existing FMOD data to free memory
            if (_studioSystem.isValid()) _studioSystem.unloadAll();

            try
            {
                // 2. Gather Files (Background)
                List<string> allFiles = new List<string>();
                await Task.Run(() =>
                {
                    foreach (string path in inputPaths)
                    {
                        if (_isClosing) break;

                        if (Directory.Exists(path))
                        {
                            // Priority: Load *.strings.bank files first for GUID resolution
                            try
                            {
                                string[] stringBanks = Directory.GetFiles(path, "*.strings.bank", SearchOption.TopDirectoryOnly);
                                foreach (string sb in stringBanks)
                                {
                                    if (_studioSystem.isValid()) _studioSystem.loadBankFile(sb, LOAD_BANK_FLAGS.NORMAL, out _);
                                }

                                allFiles.AddRange(Directory.GetFiles(path, "*.bank", SearchOption.AllDirectories));
                                allFiles.AddRange(Directory.GetFiles(path, "*.fsb", SearchOption.AllDirectories));
                            }
                            catch (UnauthorizedAccessException) { /* Skip inaccessible folders */ }
                        }
                        else if (File.Exists(path))
                        {
                            string ext = Path.GetExtension(path).ToLower();
                            if (ext == ".bank" || ext == ".fsb") allFiles.Add(path);
                        }
                    }
                });

                // Remove duplicate string banks from processing list (they are already loaded)
                allFiles = allFiles.Where(f => !Path.GetFileName(f).Contains(".strings.bank")).Distinct().ToList();
                _totalFilesToScan = allFiles.Count;

                // 3. Parallel Analysis with Limit
                var resultNodes = new ConcurrentBag<TreeNode>();

                // [FIX] Limit MaxDegreeOfParallelism to reduce memory spikes during concurrent FMOD loading
                var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = 4 };

                await Task.Run(() =>
                {
                    Parallel.ForEach(allFiles, parallelOptions, (filePath, loopState) =>
                    {
                        if (_isClosing) loopState.Stop();

                        string fileName = Path.GetFileName(filePath);
                        _currentProcessingFile = fileName;

                        // Create Root Node for this file
                        TreeNode rootNode = new TreeNode(fileName, ImageIndex.File, ImageIndex.File);
                        string ext = Path.GetExtension(filePath).ToLower();

                        if (ext == ".bank") AnalyzeBankFile(filePath, rootNode);
                        else if (ext == ".fsb") AnalyzeFsbFile(filePath, rootNode);

                        resultNodes.Add(rootNode);
                        Interlocked.Increment(ref _processedFilesCount);
                    });
                });

                if (_isClosing) return;

                // 4. Update UI (Main Thread)
                List<TreeNode> sortedNodes = resultNodes.OrderBy(n => n.Text).ToList();
                treeViewInfo.Nodes.AddRange(sortedNodes.ToArray());

                // 5. Post-Process Banks (Link logical data needing the Studio System)
                foreach (TreeNode node in treeViewInfo.Nodes)
                {
                    if (_isClosing) return;
                    if (node.Tag is NodeData data && data.Type == NodeType.Bank)
                    {
                        AnalyzeBankLogic((string)data.ExtraInfo, node);
                    }
                }

                // 6. Cache for Search
                foreach (TreeNode n in treeViewInfo.Nodes) _originalNodes.Add(n);

                // Finalize Status
                _scanStopwatch.Stop();
                _isScanning = false;
                lblElapsedTime.Text = $"Elapsed: {_scanStopwatch.Elapsed:mm\\:ss\\.ff}";
                lblStatus.Text = $"Ready. Processed {_totalFilesToScan} files.";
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

        /// <summary>
        /// Analyzes a .bank file structure. 
        /// [Optimization] Uses FileStream to avoid loading the entire file into RAM.
        /// </summary>
        private void AnalyzeBankFile(string path, TreeNode root)
        {
            if (_isClosing) return;
            root.Tag = new NodeData { Type = NodeType.Bank, ExtraInfo = path };

            try
            {
                var fsbOffsets = new List<uint>();

                // [Optimization] Read file in chunks instead of loading all bytes at once
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    byte[] buffer = new byte[65536]; // 64KB buffer
                    int bytesRead;
                    long position = 0;

                    while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        for (int i = 0; i < bytesRead - 3; i++)
                        {
                            // Search for "FSB5" signature: 'F' 'S' 'B' '5'
                            if (buffer[i] == 'F' && buffer[i + 1] == 'S' && buffer[i + 2] == 'B' && buffer[i + 3] == '5')
                            {
                                fsbOffsets.Add((uint)(position + i));
                            }
                        }

                        // Handle boundary conditions (if signature is split between buffers)
                        if (fs.Position < fs.Length)
                        {
                            fs.Seek(-3, SeekOrigin.Current);
                            position = fs.Position;
                        }
                        else
                        {
                            position += bytesRead;
                        }
                    }
                }

                if (fsbOffsets.Count == 0) return;

                // Scenario A: Single FSB containing multiple sounds
                if (fsbOffsets.Count == 1 && CountSubSounds(path, fsbOffsets[0]) > 1)
                {
                    ParseFsbFromSource(path, fsbOffsets[0], root);
                }
                else
                {
                    // Scenario B: Multiple FSBs (Chunks)
                    HashSet<string> usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    int fallbackIndex = 1;

                    foreach (var offset in fsbOffsets)
                    {
                        string rawName = GetFsbInternalName(path, offset);
                        string baseName;

                        if (!string.IsNullOrEmpty(rawName))
                        {
                            baseName = Path.GetFileNameWithoutExtension(rawName);
                        }
                        else
                        {
                            baseName = Path.GetFileNameWithoutExtension(path);
                            if (fallbackIndex > 1) baseName += $"_{fallbackIndex}";
                        }

                        string finalName = baseName + ".fsb";
                        int dupeCounter = 1;
                        while (usedNames.Contains(finalName))
                        {
                            finalName = $"{baseName}_{dupeCounter}.fsb";
                            dupeCounter++;
                        }

                        usedNames.Add(finalName);
                        fallbackIndex++;

                        TreeNode fsbNode = new TreeNode(finalName, ImageIndex.Folder, ImageIndex.Folder);
                        fsbNode.Tag = new NodeData { Type = NodeType.FsbFile, ExtraInfo = path };

                        root.Nodes.Add(fsbNode);
                        ParseFsbFromSource(path, offset, fsbNode);
                    }
                }
            }
            catch { /* Fail silently to continue batch processing */ }
        }

        private int CountSubSounds(string path, uint offset)
        {
            int numSub = 0;
            Sound sound = new Sound();
            try
            {
                lock (_coreSystemLock)
                {
                    CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };

                    // [FIX] Added MODE.CREATESTREAM to prevent loading the entire file into RAM for simple metadata check
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getNumSubSounds(out numSub);
                    }
                }
            }
            finally
            {
                if (sound.hasHandle()) sound.release();
            }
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

                    // [FIX] Added MODE.CREATESTREAM here too
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getName(out name, 256);
                    }
                }
            }
            finally
            {
                if (sound.hasHandle()) sound.release();
            }
            return name;
        }

        private void AnalyzeFsbFile(string path, TreeNode root)
        {
            if (_isClosing) return;
            root.Tag = new NodeData { Type = NodeType.FsbFile, ExtraInfo = path };
            ParseFsbFromSource(path, 0, root);
        }

        /// <summary>
        /// Reads an FSB stream and populates the tree with its audio contents.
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
                    CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                    // Use CREATESTREAM to extract metadata without loading PCM data into RAM
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getNumSubSounds(out int numSub);

                        if (numSub > 0)
                        {
                            // Multi-sound FSB
                            for (int i = 0; i < numSub; i++)
                            {
                                if (_isClosing) break;
                                sound.getSubSound(i, out subSound);
                                AudioInfo info = GetAudioInfo(subSound, i, path, offset);

                                string displayName = string.IsNullOrEmpty(info.Name) ? $"{Path.GetFileNameWithoutExtension(path)}_{offset}_sub_{i}" : info.Name;
                                TreeNode node = new TreeNode(displayName, ImageIndex.Audio, ImageIndex.Audio)
                                {
                                    Tag = new NodeData { Type = NodeType.AudioData, CachedAudio = info }
                                };
                                parentNode.Nodes.Add(node);
                                subSound.release();
                            }
                        }
                        else
                        {
                            // Single sound FSB
                            AudioInfo info = GetAudioInfo(sound, 0, path, offset);
                            if (info.LengthMs > 0)
                            {
                                string displayName = string.IsNullOrEmpty(info.Name) ? Path.GetFileNameWithoutExtension(path) : info.Name;
                                TreeNode node = new TreeNode(displayName, ImageIndex.Audio, ImageIndex.Audio)
                                {
                                    Tag = new NodeData { Type = NodeType.AudioData, CachedAudio = info }
                                };
                                parentNode.Nodes.Add(node);
                            }
                        }
                    }
                }
            }
            finally
            {
                if (sound.hasHandle()) sound.release();
            }
        }

        /// <summary>
        /// Loads the Bank via Studio API to get logic data (Events, Buses).
        /// </summary>
        private void AnalyzeBankLogic(string path, TreeNode root)
        {
            if (_isClosing || !_studioSystem.isValid()) return;

            RESULT res = _studioSystem.loadBankFile(path, LOAD_BANK_FLAGS.NORMAL, out Bank bank);

            // Handle case where bank was already loaded by .strings.bank auto-loading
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
                        // Use path name if available, otherwise GUID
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

        private static AudioInfo GetAudioInfo(Sound sub, int index, string path, long offset)
        {
            AudioInfo info = new AudioInfo { Index = index, SourcePath = path, FileOffset = offset };
            sub.getName(out info.Name, 256);
            sub.getLength(out info.LengthMs, TIMEUNIT.MS);
            sub.getLength(out info.LengthPcm, TIMEUNIT.PCM);
            sub.getFormat(out info.Type, out info.Format, out info.Channels, out info.Bits);
            sub.getLoopPoints(out info.LoopStart, TIMEUNIT.MS, out info.LoopEnd, TIMEUNIT.MS);
            sub.getMode(out info.Mode);
            return info;
        }

        #endregion

        #region Playback Logic

        private void UpdatePlaybackStatus()
        {
            bool playing = false;
            uint currentPos = 0;

            // 1. Check Channel (Raw Audio Mode)
            if (_currentChannel.hasHandle())
            {
                _currentChannel.isPlaying(out playing);
                if (playing)
                {
                    _currentChannel.getPosition(out currentPos, TIMEUNIT.MS);
                    _currentChannel.getMode(out MODE mode);

                    // Workaround: Stop if not looping and reached end (FMOD sometimes lingers)
                    if ((mode & MODE.LOOP_NORMAL) == 0 && _currentTotalLengthMs > 0 && currentPos >= _currentTotalLengthMs)
                    {
                        playing = false;
                    }
                }
            }
            // 2. Check EventInstance (Studio Event Mode)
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

            // 3. Sync State with UI
            if (_isPlaying && !playing) StopAudio();

            if (_isPlaying != playing)
            {
                _isPlaying = playing;
                btnPlay.Text = _isPlaying ? "Pause (||)" : "Play (▶)";
            }

            // 4. Update Slider & Label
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

            if (playing && !paused)
            {
                // Pause
                if (_currentChannel.hasHandle()) _currentChannel.setPaused(true);
                if (_currentEvent.isValid()) _currentEvent.setPaused(true);
            }
            else if (paused)
            {
                // Resume
                if (_currentChannel.hasHandle()) _currentChannel.setPaused(false);
                if (_currentEvent.isValid()) _currentEvent.setPaused(false);
            }
            else
            {
                // Start
                PlaySelection();
            }
        }

        private void PlaySelection()
        {
            if (_currentSelection == null || _isClosing) return;
            StopAudio();

            try
            {
                // Mode 1: Raw Audio (FSB contents)
                if (_currentSelection.Type == NodeType.AudioData)
                {
                    AudioInfo info = _currentSelection.CachedAudio;
                    _currentTotalLengthMs = info.LengthMs;

                    lock (_coreSystemLock)
                    {
                        CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };

                        if (_loadedSound.hasHandle()) _loadedSound.release();

                        // Create Stream
                        CheckFmodResult(_coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY, ref ex, out _loadedSound));

                        Sound soundToPlay;
                        _loadedSound.getNumSubSounds(out int numSub);

                        // Select SubSound if necessary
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
                // Mode 2: Studio Event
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
            if (_loadedSound.hasHandle())
            {
                _loadedSound.release();
                _loadedSound.clearHandle();
            }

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

        #region Search Logic

        private void txtSearch_TextChanged(object sender, EventArgs e)
        {
            // Reset debounce timer on every keystroke
            _searchDebounceTimer.Stop();
            _searchDebounceTimer.Start();
        }

        private void SearchDebounceTimer_Tick(object sender, EventArgs e)
        {
            _searchDebounceTimer.Stop();
            PerformSearch(txtSearch.Text);
        }

        private void PerformSearch(string query)
        {
            string lowerQuery = query.ToLower();
            if (string.IsNullOrWhiteSpace(lowerQuery))
            {
                // Restore TreeView
                lvSearchResults.Visible = false;
                treeViewInfo.Visible = true;
                return;
            }

            // Switch to ListView
            treeViewInfo.Visible = false;
            lvSearchResults.Visible = true;

            lvSearchResults.BeginUpdate();
            lvSearchResults.Items.Clear();
            lvSearchResults.Clear(); // Clear columns

            // Re-add Columns
            lvSearchResults.Columns.Add("", 20, HorizontalAlignment.Center); // Checkbox column
            lvSearchResults.Columns.Add("Name", 220);
            lvSearchResults.Columns.Add("Type", 80);
            lvSearchResults.Columns.Add("Path", 300);

            if (_originalNodes.Count > 0)
            {
                SearchNodesRecursive(_originalNodes, lowerQuery);
            }

            lvSearchResults.EndUpdate();
        }

        private void SearchNodesRecursive(IEnumerable<TreeNode> nodes, string query)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.Text.ToLower().Contains(query))
                {
                    ListViewItem item = new ListViewItem(""); // Empty first col
                    item.Checked = node.Checked;
                    item.SubItems.Add(node.Text);

                    string type = "Unknown";
                    if (node.Tag is NodeData data) type = data.Type.ToString();
                    item.SubItems.Add(type);

                    item.SubItems.Add(node.FullPath);
                    item.Tag = node.Tag;
                    lvSearchResults.Items.Add(item);
                }

                if (node.Nodes.Count > 0)
                {
                    SearchNodesRecursive(node.Nodes.Cast<TreeNode>(), query);
                }
            }
        }

        #endregion

        #region TreeView & Selection Logic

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

        // Handle Right-Click Selection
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

        // --- ListView Selection Sync ---
        private void LvSearchResults_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (lvSearchResults.SelectedItems.Count > 0)
            {
                _currentSelection = lvSearchResults.SelectedItems[0].Tag as NodeData;
                UpdateDetailsView();
            }
        }

        private void LvSearchResults_DoubleClick(object sender, EventArgs e)
        {
            if (lvSearchResults.SelectedItems.Count > 0) PlaySelection();
        }

        private void LvSearchResults_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right && lvSearchResults.FocusedItem != null && lvSearchResults.FocusedItem.Bounds.Contains(e.Location))
            {
                if (lvSearchResults.FocusedItem.Tag is NodeData data)
                {
                    SetupContextMenu(data);
                    treeViewContextMenu.Show(Cursor.Position);
                }
            }
        }

        private void LvSearchResults_ColumnClick(object sender, ColumnClickEventArgs e)
        {
            // Check/Uncheck all if header of checkbox column (Index 0) is clicked
            if (e.Column == 0) CheckAllInCurrentView();
        }

        private void CheckAllInCurrentView()
        {
            if (lvSearchResults.Visible)
            {
                bool anyUnchecked = false;
                foreach (ListViewItem item in lvSearchResults.Items)
                {
                    if (!item.Checked) { anyUnchecked = true; break; }
                }

                lvSearchResults.BeginUpdate();
                foreach (ListViewItem item in lvSearchResults.Items) item.Checked = anyUnchecked;
                lvSearchResults.EndUpdate();
            }
            else
            {
                treeViewInfo.BeginUpdate();
                _isUpdatingChecks = true; // Prevent recursive events

                bool anyUnchecked = false;
                foreach (TreeNode node in treeViewInfo.Nodes)
                {
                    if (!node.Checked) { anyUnchecked = true; break; }
                }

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

        #region Details View & Properties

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

            // Update Duration Label in Playback Panel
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

            AddDetailItem("Format", "Encoding", info.Type.ToString()); // e.g., VORBIS
            AddDetailItem("Format", "Container", info.Format.ToString()); // e.g., PCMFLOAT
            AddDetailItem("Format", "Channels", info.Channels.ToString());
            AddDetailItem("Format", "Bits", info.Bits.ToString());

            AddDetailItem("Time", "Duration (ms)", info.LengthMs.ToString());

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

        #region Export & Extraction

        private void exportCsvToolStripMenuItem_Click(object sender, EventArgs e) => ExportToCsv();
        private void extractCheckedToolStripMenuItem_Click(object sender, EventArgs e) => PerformExtraction(onlyChecked: true);
        private void extractAllToolStripMenuItem_Click(object sender, EventArgs e) => PerformExtraction(onlyChecked: false);
        private void exitToolStripMenuItem_Click(object sender, EventArgs e) => Close();

        private void ExportToCsv()
        {
            if (treeViewInfo.Nodes.Count == 0)
            {
                MessageBox.Show("Nothing to export.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SaveFileDialog sfd = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "export.csv" };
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

                    // Field Placeholders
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

        private async void PerformExtraction(bool onlyChecked)
        {
            int count = 0;
            List<NodeData> extractList = new List<NodeData>();

            // Determine what to extract based on current view (List vs Tree)
            if (lvSearchResults.Visible)
            {
                foreach (ListViewItem item in lvSearchResults.CheckedItems)
                {
                    if (item.Tag is NodeData d && d.Type == NodeType.AudioData)
                    {
                        extractList.Add(d);
                    }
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

                _isScanning = true;
                _processedFilesCount = 0;
                _totalFilesToScan = count;
                _scanStopwatch.Restart();

                await Task.Run(() =>
                {
                    if (lvSearchResults.Visible)
                    {
                        foreach (var d in extractList)
                        {
                            string p = Path.Combine(target, SanitizeFileName(d.CachedAudio.Name) + ".wav");
                            ExtractSingleWav(d.CachedAudio, p);
                            Interlocked.Increment(ref _processedFilesCount);
                        }
                    }
                    else
                    {
                        ExtractNodesToWavRecursive(treeViewInfo.Nodes, target, onlyChecked);
                    }
                });

                _isScanning = false;
                _scanStopwatch.Stop();

                progressBar.Value = 100;
                lblStatus.Text = $"Completed. [{_processedFilesCount}/{_totalFilesToScan}]";
                lblElapsedTime.Text = $"Elapsed: {_scanStopwatch.Elapsed:mm\\:ss\\.ff}";

                SetUiState(true);
                MessageBox.Show("Extraction Complete.", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);

                progressBar.Value = 0;
                lblStatus.Text = "Ready.";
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

        private void ExtractNodesToWavRecursive(TreeNodeCollection nodes, string path, bool check)
        {
            foreach (TreeNode n in nodes)
            {
                string next = path;
                // If it's a folder/bank node, create subdirectory
                if (!(n.Tag is NodeData d && d.Type == NodeType.AudioData))
                {
                    next = Path.Combine(path, SanitizeFileName(n.Text));
                }

                if (n.Tag is NodeData data && data.Type == NodeType.AudioData && (!check || n.Checked))
                {
                    Directory.CreateDirectory(next);
                    string p = Path.Combine(next, SanitizeFileName(n.Text) + ".wav");
                    ExtractSingleWav(data.CachedAudio, p);
                    Interlocked.Increment(ref _processedFilesCount);
                }

                if (n.Nodes.Count > 0) ExtractNodesToWavRecursive(n.Nodes, next, check);
            }
        }

        /// <summary>
        /// Reads raw PCM data from FMOD and writes a WAV file header + data.
        /// </summary>
        private void ExtractSingleWav(AudioInfo info, string outputPath)
        {
            Sound s = new Sound();
            Sound sub = new Sound();
            try
            {
                lock (_coreSystemLock)
                {
                    CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };
                    if (_coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY, ref ex, out s) != RESULT.OK) return;

                    s.getNumSubSounds(out int num);
                    if (info.Index < num) s.getSubSound(info.Index, out sub);
                    else sub = s;

                    sub.getLength(out uint lenBytes, TIMEUNIT.PCMBYTES);
                    sub.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                    sub.getDefaults(out float rate, out _);

                    using (FileStream fs = new FileStream(outputPath, FileMode.Create))
                    using (BinaryWriter bw = new BinaryWriter(fs))
                    {
                        WriteWavHeader(bw, (int)lenBytes, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT);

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
                    }
                }
            }
            catch { /* Ignore write errors during bulk extract */ }
            finally
            {
                if (sub.hasHandle() && sub.handle != s.handle) sub.release();
                if (s.hasHandle()) s.release();
            }
        }

        private void WriteWavHeader(BinaryWriter bw, int length, int rate, int channels, int bits, bool isFloat)
        {
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + length);
            bw.Write(Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16); // Chunk size
            bw.Write((ushort)(isFloat ? 3 : 1)); // Format (3=Float, 1=PCM)
            bw.Write((short)channels);
            bw.Write(rate);
            bw.Write(rate * channels * bits / 8); // Bytes per second
            bw.Write((short)(channels * bits / 8)); // Block align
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

        #region Drag & Drop Out (TreeView to Explorer)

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
            // Use a unique temp directory for this drag operation
            string tempDirectoryPath = Path.Combine(Path.GetTempPath(), "FmodAnalyzer_Drag_" + Guid.NewGuid());
            Directory.CreateDirectory(tempDirectoryPath);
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
                // Recursive extract for folder drag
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

        #region Context Menu Handlers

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
                    await Task.Run(() => ExtractSingleWav(data.CachedAudio, sfd.FileName));
                }
            }
        }

        #endregion
    }
}