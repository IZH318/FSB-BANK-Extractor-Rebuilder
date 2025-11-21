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
using FMOD; // Core
using FMOD.Studio; // Studio

namespace FmodAnalyzer
{
    public partial class MainForm : Form
    {
        private FMOD.Studio.System _studioSystem;
        private FMOD.System _coreSystem;
        private System.Windows.Forms.Timer _uiTimer;

        // 검색 최적화를 위한 타이머 (Debouncing)
        private System.Windows.Forms.Timer _searchDebounceTimer;

        private FMOD.Channel _currentChannel;
        private FMOD.Studio.EventInstance _currentEvent;
        private FMOD.Sound _loadedSound;
        private bool _isPlaying = false;
        private NodeData _currentSelection = null;
        private static object _coreSystemLock = new object();
        private uint _currentTotalLengthMs = 0;
        private Stopwatch _scanStopwatch = new Stopwatch();

        private volatile bool _isScanning = false;
        private volatile bool _isClosing = false;

        private int _totalFilesToScan = 0;
        private int _processedFilesCount = 0;
        private string _currentProcessingFile = "";
        private bool _isDraggingSeek = false;

        // 검색을 위한 원본 노드 리스트 보관
        private List<TreeNode> _originalNodes = new List<TreeNode>();
        private bool _isUpdatingChecks = false;

        // 임시 인덱스 파일 경로
        private string _tempIndexFilePath;

        private enum NodeType { Bank, Event, Bus, VCA, FsbFile, SubSound, AudioData }
        private class NodeData
        {
            public NodeType Type { get; set; }
            public object Data { get; set; }
            public string ExtraInfo { get; set; }
            public AudioInfo CachedAudio { get; set; }
        }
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

        public MainForm()
        {
            InitializeComponent();
            SetupIcons();
            InitializeFmod();

            treeViewInfo.AfterCheck += TreeViewInfo_AfterCheck;

            _uiTimer = new System.Windows.Forms.Timer { Interval = 30 };
            _uiTimer.Tick += UiTimer_Tick;
            _uiTimer.Start();

            // 검색 타이머 초기화 (500ms 딜레이 - 타이핑 중 렉 방지)
            _searchDebounceTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _searchDebounceTimer.Tick += SearchDebounceTimer_Tick;

            // 임시 파일 경로 설정 (EXE 실행 위치)
            _tempIndexFilePath = Path.Combine(Application.StartupPath, "fmod_node_index.tmp");

            this.AllowDrop = true;
            this.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            this.DragDrop += MainForm_DragDropAsync;
            trackSeek.Minimum = 0;
            trackSeek.Maximum = 1000;

            this.KeyPreview = true;

            this.chkLoop.CheckedChanged += new System.EventHandler(this.chkLoop_CheckedChanged);

            // ListView Search Event Handlers
            lvSearchResults.SelectedIndexChanged += LvSearchResults_SelectedIndexChanged;
            lvSearchResults.DoubleClick += LvSearchResults_DoubleClick;
        }

        private void SetupIcons()
        {
            if (imageList1.Images.Count == 0)
            {
                imageList1.Images.Add("file", SystemIcons.WinLogo); // Bank
                imageList1.Images.Add("folder", SystemIcons.Shield); // FSB Chunk / Event Folder
                imageList1.Images.Add("event", SystemIcons.Exclamation); // Event
                imageList1.Images.Add("param", SystemIcons.Question);
                imageList1.Images.Add("bus", SystemIcons.Application);
                imageList1.Images.Add("vca", SystemIcons.Hand);
                imageList1.Images.Add("audio", SystemIcons.Information); // AudioData
            }
        }

        private void InitializeFmod()
        {
            try
            {
                CheckResult(FMOD.Studio.System.create(out _studioSystem));
                CheckResult(_studioSystem.getCoreSystem(out _coreSystem));
                CheckResult(_studioSystem.initialize(1024, FMOD.Studio.INITFLAGS.NORMAL, FMOD.INITFLAGS.NORMAL, IntPtr.Zero));
            }
            catch (DllNotFoundException)
            {
                MessageBox.Show(
                    "FMOD libraries not found.\nPlease make sure fmod.dll and fmodstudio.dll are in the same directory as the application.",
                    "Initialization Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                Application.Exit();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"An unexpected error occurred during FMOD initialization:\n\n{ex.Message}",
                    "Initialization Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                Application.Exit();
            }
        }

        private void CheckResult(RESULT result)
        {
            if (result != RESULT.OK)
            {
                throw new Exception($"FMOD Error [{result}]: {FMOD.Error.String(result)}");
            }
        }

        private void SetUiState(bool enabled)
        {
            if (_isClosing) return;
            if (this.IsDisposed) return;

            menuStrip1.Enabled = enabled;
            panelPlayback.Enabled = enabled;
            treeViewInfo.Enabled = enabled;
            lvSearchResults.Enabled = enabled; // Enable search list
            listViewDetails.Enabled = enabled;
            panelSearch.Enabled = enabled;
            Cursor = enabled ? Cursors.Default : Cursors.WaitCursor;
        }

        // --- Menu Event Handlers & Drag Drop ---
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
        private void extractCheckedToolStripMenuItem_Click(object sender, EventArgs e) => PerformExtraction(true);
        private void extractAllToolStripMenuItem_Click(object sender, EventArgs e) => PerformExtraction(false);
        private void exitToolStripMenuItem_Click(object sender, EventArgs e) => Close();
        private void exportCsvToolStripMenuItem_Click(object sender, EventArgs e) => ExportToCsv();
        private async void MainForm_DragDropAsync(object sender, DragEventArgs e)
        {
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files.Length > 0) await LoadContextAsync(files);
        }

        // --- TreeView Handlers ---
        private void TreeViewInfo_AfterCheck(object sender, TreeViewEventArgs e)
        {
            if (_isUpdatingChecks) return;
            if (e.Action != TreeViewAction.Unknown)
            {
                _isUpdatingChecks = true;
                CheckAllChildren(e.Node, e.Node.Checked);
                _isUpdatingChecks = false;
            }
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
                if (e.Node.Tag is NodeData data)
                {
                    bool isPlayable = (data.Type == NodeType.Event || data.Type == NodeType.AudioData);
                    bool isAudio = (data.Type == NodeType.AudioData);
                    bool hasGuid = (data.Type == NodeType.Event || data.Type == NodeType.Bank);

                    playContextMenuItem.Enabled = isPlayable;
                    stopContextMenuItem.Enabled = isPlayable;
                    extractContextMenuItem.Enabled = isAudio;
                    copyGuidContextMenuItem.Enabled = hasGuid;
                }
            }
        }

        // --- Drag and Drop (Drag Out) Logic ---
        private void treeViewInfo_ItemDrag(object sender, ItemDragEventArgs e)
        {
            TreeNode draggedNode = e.Item as TreeNode;
            if (draggedNode == null) return;

            string tempDirectoryPath = null;
            List<string> filesToDrag = null;

            try
            {
                filesToDrag = PrepareDragData(draggedNode, out tempDirectoryPath);
                if (filesToDrag == null || filesToDrag.Count == 0) return;

                DataObject data = new DataObject(DataFormats.FileDrop, filesToDrag.ToArray());
                treeViewInfo.DoDragDrop(data, DragDropEffects.Copy);
            }
            finally
            {
                // 임시 폴더는 윈도우 탐색기가 복사를 완료할 때까지 유지해야 하므로 즉시 삭제하지 않음
            }
        }
        private List<string> PrepareDragData(TreeNode node, out string tempDirectoryPath)
        {
            tempDirectoryPath = Path.Combine(Path.GetTempPath(), "FmodAnalyzer_DragDrop_" + Guid.NewGuid());
            Directory.CreateDirectory(tempDirectoryPath);

            var fileList = new List<string>();

            if (node.Tag is NodeData data && data.Type == NodeType.AudioData)
            {
                string fileName = SanitizeFileName(node.Text) + ".wav";
                string tempFilePath = Path.Combine(tempDirectoryPath, fileName);
                ExtractSingleWav(data.CachedAudio, tempFilePath, null);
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
                            ExtractSingleWav(audioData.CachedAudio, tempFilePath, null);
                        }
                    }
                    fileList.Add(targetFolder);
                }
            }
            return fileList;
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

        // --- Timer and Status Update ---
        private void UiTimer_Tick(object sender, EventArgs e)
        {
            if (_isClosing) return;

            if (_isScanning)
            {
                TimeSpan ts = _scanStopwatch.Elapsed;
                lblElapsedTime.Text = $"Elapsed: {ts.Minutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds / 10:D2}";
                lblStatus.Text = $"Processing... [{_processedFilesCount}/{_totalFilesToScan}] {_currentProcessingFile}";
                if (_totalFilesToScan > 0)
                {
                    int progress = (int)((float)_processedFilesCount / _totalFilesToScan * 100);
                    progressBar.Value = Math.Min(progress, 100);
                }
            }

            if (_studioSystem.isValid()) _studioSystem.update();
            if (_coreSystem.hasHandle()) _coreSystem.update();

            UpdatePlaybackStatus();
        }
        private void UpdatePlaybackStatus()
        {
            bool playing = false;
            uint currentPos = 0;

            if (_currentChannel.hasHandle())
            {
                _currentChannel.isPlaying(out playing);
                if (playing)
                {
                    _currentChannel.getPosition(out currentPos, TIMEUNIT.MS);
                    _currentChannel.getMode(out MODE currentMode);
                    bool isLooping = (currentMode & MODE.LOOP_NORMAL) != 0;
                    if (!isLooping && _currentTotalLengthMs > 0 && currentPos >= _currentTotalLengthMs)
                    {
                        playing = false;
                    }
                }
            }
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

            if (_isPlaying && !playing)
            {
                StopAudio();
                return;
            }

            if (_isPlaying != playing)
            {
                _isPlaying = playing;
                btnPlay.Text = _isPlaying ? "Pause (||)" : "Play (▶)";
            }

            if (playing && _currentTotalLengthMs > 0)
            {
                TimeSpan cur = TimeSpan.FromMilliseconds(currentPos);
                TimeSpan tot = TimeSpan.FromMilliseconds(_currentTotalLengthMs);
                lblTime.Text = $"{cur:mm\\:ss\\.fff} / {tot:mm\\:ss\\.fff}";
                if (!_isDraggingSeek)
                {
                    int newValue = (int)((float)currentPos / _currentTotalLengthMs * 1000);
                    trackSeek.Value = Math.Min(Math.Max(0, newValue), 1000);
                }
            }
        }

        // --- Core Analysis Logic ---
        private async Task LoadContextAsync(IEnumerable<string> inputPaths)
        {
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

            treeViewInfo.BeginUpdate();
            treeViewInfo.Nodes.Clear();
            listViewDetails.Items.Clear();
            _originalNodes.Clear();
            lvSearchResults.Items.Clear(); // Clear Search Results too
            lvSearchResults.Visible = false;
            treeViewInfo.Visible = true;

            if (_studioSystem.isValid())
            {
                _studioSystem.unloadAll();
            }

            try
            {
                List<string> allFiles = new List<string>();
                await Task.Run(() =>
                {
                    foreach (string path in inputPaths)
                    {
                        if (_isClosing) break;

                        if (Directory.Exists(path))
                        {
                            try
                            {
                                string[] stringBanks = Directory.GetFiles(path, "*.strings.bank", SearchOption.TopDirectoryOnly);
                                foreach (string sb in stringBanks)
                                {
                                    if (_studioSystem.isValid())
                                        _studioSystem.loadBankFile(sb, LOAD_BANK_FLAGS.NORMAL, out _);
                                }
                                allFiles.AddRange(Directory.GetFiles(path, "*.bank", SearchOption.AllDirectories));
                                allFiles.AddRange(Directory.GetFiles(path, "*.fsb", SearchOption.AllDirectories));
                            }
                            catch { }
                        }
                        else if (File.Exists(path))
                        {
                            string ext = Path.GetExtension(path).ToLower();
                            if (ext == ".bank" || ext == ".fsb")
                            {
                                try
                                {
                                    string dir = Path.GetDirectoryName(path);
                                    string[] stringBanks = Directory.GetFiles(dir, "*.strings.bank", SearchOption.TopDirectoryOnly);
                                    foreach (string sb in stringBanks)
                                    {
                                        if (_studioSystem.isValid())
                                            _studioSystem.loadBankFile(sb, LOAD_BANK_FLAGS.NORMAL, out _);
                                    }
                                }
                                catch { }
                                allFiles.Add(path);
                            }
                        }
                    }
                });
                allFiles = allFiles.Where(f => !Path.GetFileName(f).Contains(".strings.bank")).Distinct().ToList();
                _totalFilesToScan = allFiles.Count;

                var resultNodes = new ConcurrentBag<TreeNode>();
                await Task.Run(() =>
                {
                    Parallel.ForEach(allFiles, (filePath, loopState) =>
                    {
                        if (_isClosing) loopState.Stop();

                        string fileName = Path.GetFileName(filePath);
                        _currentProcessingFile = fileName;

                        TreeNode rootNode = new TreeNode(fileName, 0, 0);
                        string ext = Path.GetExtension(filePath).ToLower();

                        if (ext == ".bank")
                        {
                            AnalyzeBankFile(filePath, rootNode);
                        }
                        else if (ext == ".fsb")
                        {
                            AnalyzeFsbFile(filePath, rootNode);
                        }

                        resultNodes.Add(rootNode);
                        Interlocked.Increment(ref _processedFilesCount);
                    });
                });

                if (_isClosing) return;

                List<TreeNode> sortedNodes = resultNodes.OrderBy(n => n.Text).ToList();
                treeViewInfo.Nodes.AddRange(sortedNodes.ToArray());

                foreach (TreeNode node in treeViewInfo.Nodes)
                {
                    if (_isClosing) return;
                    if (node.Tag is NodeData data && data.Type == NodeType.Bank)
                    {
                        AnalyzeBankLogic((string)data.ExtraInfo, node);
                    }
                }

                // 1. 원본 노드 백업 (메모리 상주)
                foreach (TreeNode n in treeViewInfo.Nodes) _originalNodes.Add(n);

                // 2. 요청하신 임시 인덱스 파일 생성 (비동기)
                await Task.Run(() => GenerateTempIndexFile(_originalNodes));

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
                    _scanStopwatch.Stop();
                    lblStatus.Text = "An error occurred during analysis.";

                    MessageBox.Show($"An error occurred while analyzing the files:\n\n{ex.Message}\n\nPlease ensure the files are not corrupted and you have the necessary permissions to read them.",
                        "Analysis Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (!_isClosing && !treeViewInfo.IsDisposed)
                {
                    treeViewInfo.EndUpdate();
                    SetUiState(true);
                }
            }
        }

        // --- [추가] 임시 인덱스 파일 생성 로직 ---
        private void GenerateTempIndexFile(List<TreeNode> nodes)
        {
            try
            {
                using (StreamWriter writer = new StreamWriter(_tempIndexFilePath, false, Encoding.UTF8))
                {
                    writer.WriteLine("Path\tType\tExtraInfo");
                    foreach (var node in nodes)
                    {
                        WriteNodeToIndex(node, writer, "");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Failed to write temp index: {ex.Message}");
            }
        }

        private void WriteNodeToIndex(TreeNode node, StreamWriter writer, string parentPath)
        {
            string currentPath = string.IsNullOrEmpty(parentPath) ? node.Text : $"{parentPath}/{node.Text}";

            string type = "Folder";
            string extra = "";

            if (node.Tag is NodeData data)
            {
                type = data.Type.ToString();
                if (data.Type == NodeType.AudioData)
                {
                    extra = $"{data.CachedAudio.LengthMs}ms, {data.CachedAudio.Channels}ch, {data.CachedAudio.Format}";
                }
                else if (data.Type == NodeType.Bank)
                {
                    extra = data.ExtraInfo;
                }
            }

            writer.WriteLine($"{currentPath}\t{type}\t{extra}");

            foreach (TreeNode child in node.Nodes)
            {
                WriteNodeToIndex(child, writer, currentPath);
            }
        }

        private unsafe void AnalyzeBankFile(string path, TreeNode root)
        {
            if (_isClosing) return;
            root.Tag = new NodeData { Type = NodeType.Bank, ExtraInfo = path };

            try
            {
                byte[] fileBytes;
                try
                {
                    fileBytes = File.ReadAllBytes(path);
                }
                catch (Exception) { return; }

                if (fileBytes.Length < 4) return;

                var fsbOffsets = new List<uint>();
                fixed (byte* pBytes = fileBytes)
                {
                    int magic = 0x35425346; // "FSB5"
                    for (int i = 0; i <= fileBytes.Length - 4; i++)
                    {
                        if (*(int*)(pBytes + i) == magic)
                        {
                            fsbOffsets.Add((uint)i);
                        }
                    }
                }

                fileBytes = null;

                if (fsbOffsets.Count == 0) return;

                if (fsbOffsets.Count == 1 && CountSubSounds(path, fsbOffsets[0]) > 1)
                {
                    ParseFsbFromSource(path, fsbOffsets[0], root);
                }
                else
                {
                    int chunkIndex = 1;
                    foreach (var offset in fsbOffsets)
                    {
                        string fsbName = GetFsbInternalName(path, offset);
                        string nodeText = string.IsNullOrEmpty(fsbName)
                            ? $"{Path.GetFileNameWithoutExtension(path)}_{chunkIndex++}"
                            : fsbName;

                        TreeNode fsbNode = new TreeNode(nodeText, 1, 1);
                        root.Nodes.Add(fsbNode);
                        ParseFsbFromSource(path, offset, fsbNode);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error analyzing bank {path}: {ex.Message}");
            }
        }

        private int CountSubSounds(string path, uint offset)
        {
            int numSub = 0;
            Sound sound = new Sound();
            lock (_coreSystemLock)
            {
                try
                {
                    CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                    if (_coreSystem.createSound(path, MODE.OPENONLY, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getNumSubSounds(out numSub);
                    }
                }
                finally
                {
                    if (sound.hasHandle()) sound.release();
                }
            }
            return numSub;
        }

        private string GetFsbInternalName(string path, uint offset)
        {
            string name = "";
            Sound sound = new Sound();
            lock (_coreSystemLock)
            {
                try
                {
                    CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                    if (_coreSystem.createSound(path, MODE.OPENONLY, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getName(out name, 256);
                    }
                }
                finally
                {
                    if (sound.hasHandle()) sound.release();
                }
            }
            return name;
        }

        private void AnalyzeFsbFile(string path, TreeNode root)
        {
            if (_isClosing) return;
            root.Tag = new NodeData { Type = NodeType.FsbFile, ExtraInfo = path };
            ParseFsbFromSource(path, 0, root);
        }

        private void ParseFsbFromSource(string path, uint offset, TreeNode parentNode)
        {
            if (_isClosing) return;

            Sound sound = new Sound();
            Sound subSound = new Sound();

            lock (_coreSystemLock)
            {
                try
                {
                    CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getNumSubSounds(out int numSub);
                        if (numSub > 0)
                        {
                            for (int i = 0; i < numSub; i++)
                            {
                                if (_isClosing) break;

                                try
                                {
                                    sound.getSubSound(i, out subSound);
                                    AudioInfo info = GetAudioInfo(subSound, i, path, offset);
                                    string displayName = string.IsNullOrEmpty(info.Name) ? $"{Path.GetFileNameWithoutExtension(path)}_{offset}_sub_{i}" : info.Name;
                                    TreeNode node = new TreeNode(displayName, 6, 6) { Tag = new NodeData { Type = NodeType.AudioData, CachedAudio = info } };
                                    parentNode.Nodes.Add(node);
                                }
                                finally
                                {
                                    if (subSound.hasHandle()) subSound.release();
                                }
                            }
                        }
                        else
                        {
                            AudioInfo info = GetAudioInfo(sound, 0, path, offset);
                            if (info.LengthMs > 0)
                            {
                                string displayName = string.IsNullOrEmpty(info.Name) ? Path.GetFileNameWithoutExtension(path) : info.Name;
                                TreeNode node = new TreeNode(displayName, 6, 6) { Tag = new NodeData { Type = NodeType.AudioData, CachedAudio = info } };
                                parentNode.Nodes.Add(node);
                            }
                        }
                    }
                }
                finally
                {
                    if (sound.hasHandle()) sound.release();
                }
            }
        }

        private void AnalyzeBankLogic(string path, TreeNode root)
        {
            if (_isClosing) return;

            if (!_studioSystem.isValid()) return;

            RESULT res = _studioSystem.loadBankFile(path, LOAD_BANK_FLAGS.NORMAL, out Bank bank);
            if (res == RESULT.ERR_EVENT_ALREADY_LOADED)
            {
                _studioSystem.getBankList(out Bank[] loaded);
                foreach (var b in loaded) { b.getPath(out string p); if (Path.GetFileName(p) == Path.GetFileName(path)) { bank = b; res = RESULT.OK; break; } }
            }
            if (res == RESULT.OK)
            {
                if (root.Tag is NodeData nd) nd.Data = bank;
                bank.getEventCount(out int evtCount);
                if (evtCount > 0)
                {
                    TreeNode evtGroup = new TreeNode($"Events (Logic) : {evtCount}", 1, 1);
                    root.Nodes.Insert(0, evtGroup);
                    bank.getEventList(out EventDescription[] events);
                    foreach (var evt in events)
                    {
                        if (_isClosing) return;
                        evt.getPath(out string p); evt.getID(out GUID id);
                        string name = string.IsNullOrEmpty(p) ? GuidStr(id) : p.Substring(p.LastIndexOf('/') + 1);
                        TreeNode node = new TreeNode(name, 2, 2) { Tag = new NodeData { Type = NodeType.Event, Data = evt } };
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

        private string GuidStr(GUID g) => $"{g.Data1:X8}-{g.Data2:X4}-{g.Data3:X4}-{g.Data4:X8}";

        // --- UI Handlers (Buttons, Seek, Search) ---
        private void btnPlay_Click(object sender, EventArgs e) => TogglePause();
        private void btnStop_Click(object sender, EventArgs e) => StopAudio();
        private void trackVol_Scroll(object sender, EventArgs e) { lblVol.Text = $"Volume: {trackVol.Value}%"; SetVolume(trackVol.Value / 100.0f); }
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

        // --- [수정됨] 검색 로직: ListView로 결과 표시 ---
        private void txtSearch_TextChanged(object sender, EventArgs e)
        {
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
                // 검색어가 없으면 TreeView 복원
                lvSearchResults.Visible = false;
                treeViewInfo.Visible = true;
                return;
            }

            // 검색어가 있으면 ListView 표시
            treeViewInfo.Visible = false;
            lvSearchResults.Visible = true;
            lvSearchResults.Items.Clear();
            lvSearchResults.BeginUpdate();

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
                    ListViewItem item = new ListViewItem(node.Text);

                    // Add Type Info to 2nd Column
                    string type = "Unknown";
                    if (node.Tag is NodeData data) type = data.Type.ToString();
                    item.SubItems.Add(type);

                    // Add Path Info to 3rd Column
                    item.SubItems.Add(node.FullPath);

                    item.Tag = node.Tag; // Crucial: Store NodeData for playback details
                    lvSearchResults.Items.Add(item);
                }

                if (node.Nodes.Count > 0)
                {
                    SearchNodesRecursive(node.Nodes.Cast<TreeNode>(), query);
                }
            }
        }

        // ListView Event Handlers
        private void LvSearchResults_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (lvSearchResults.SelectedItems.Count > 0)
            {
                _currentSelection = lvSearchResults.SelectedItems[0].Tag as NodeData;
                UpdateDetailsViewFromSelection();
            }
        }

        private void LvSearchResults_DoubleClick(object sender, EventArgs e)
        {
            if (lvSearchResults.SelectedItems.Count > 0)
            {
                PlaySelection();
            }
        }

        // Helper to update details view (shared logic)
        private void UpdateDetailsViewFromSelection()
        {
            if (_isClosing) return;

            StopAudio();

            listViewDetails.Items.Clear();
            listViewDetails.Groups.Clear();

            if (_currentSelection != null)
            {
                listViewDetails.BeginUpdate();
                switch (_currentSelection.Type)
                {
                    case NodeType.Bank: if (_currentSelection.Data is Bank bank) ShowBankDetails(bank, _currentSelection.ExtraInfo); break;
                    case NodeType.Event: if (_currentSelection.Data is EventDescription desc) ShowEventDetails(desc); break;
                    case NodeType.AudioData: ShowAudioDetails(_currentSelection.CachedAudio); break;
                    case NodeType.Bus: if (_currentSelection.Data is Bus bus) ShowBusDetails(bus); break;
                }
                listViewDetails.AutoResizeColumns(ColumnHeaderAutoResizeStyle.ColumnContent);
                listViewDetails.EndUpdate();

                uint selectedLengthMs = 0;
                if (_currentSelection.Type == NodeType.AudioData)
                {
                    selectedLengthMs = _currentSelection.CachedAudio.LengthMs;
                }
                else if (_currentSelection.Type == NodeType.Event && _currentSelection.Data is EventDescription evt)
                {
                    evt.getLength(out int len);
                    selectedLengthMs = (uint)len;
                }

                _currentTotalLengthMs = selectedLengthMs;
                TimeSpan totalDuration = TimeSpan.FromMilliseconds(_currentTotalLengthMs);
                lblTime.Text = $"00:00.000 / {totalDuration:mm\\:ss\\.fff}";

                if (chkAutoPlay.Checked && (_currentSelection.Type == NodeType.AudioData || _currentSelection.Type == NodeType.Event))
                {
                    PlaySelection();
                }
            }
        }

        // --- CSV Export Logic ---
        private void ExportToCsv()
        {
            if (treeViewInfo.Nodes.Count == 0)
            {
                MessageBox.Show("There is no data to export.", "Export Canceled", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            SaveFileDialog sfd = new SaveFileDialog { Filter = "CSV File|*.csv", FileName = "fmod_analysis_export.csv", Title = "Save Analysis to CSV", OverwritePrompt = true };
            if (sfd.ShowDialog() == DialogResult.OK)
            {
                try
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("NodeType,FullPath,Name,DurationMs,SubSoundIndex,EncodingType,ContainerFormat,Channels,Bits,IsLooping,LoopStartMs,LoopEndMs,GUID,Is3D,IsOneShot,Parameters,FileOffset,LoadingState,SourceFile");
                    ExportNodesRecursive(treeViewInfo.Nodes, sb, "");
                    File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);

                    MessageBox.Show($"Analysis data has been successfully exported to:\n\n{sfd.FileName}",
                                    "Export Complete",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Information);
                }
                catch (IOException ioEx)
                {
                    MessageBox.Show($"Export Failed. The file may be in use by another program.\n\nPlease close any applications that might be using the file (like Excel) and try again.\n\nDetails: {ioEx.Message}",
                                    "File In Use",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Error);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"An unexpected error occurred during export:\n\n{ex.Message}",
                                    "Export Error",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Error);
                }
            }
        }

        private void ExportNodesRecursive(TreeNodeCollection nodes, StringBuilder sb, string currentPath)
        {
            foreach (TreeNode node in nodes)
            {
                string nodePath = string.IsNullOrEmpty(currentPath) ? node.Text : $"{currentPath}/{node.Text}";
                if (node.Tag is NodeData data)
                {
                    string nodeType = data.Type.ToString();
                    string name = node.Text;
                    string durationMs = "", subSoundIndex = "", encodingType = "", containerFormat = "", channels = "", bits = "";
                    string isLooping = "", loopStartMs = "", loopEndMs = "";
                    string guid = "", is3d = "", isOneShot = "", parameters = "";
                    string fileOffset = "", loadingState = "", sourceFile = "";

                    if (data.Type == NodeType.AudioData)
                    {
                        var info = data.CachedAudio;
                        durationMs = info.LengthMs.ToString();
                        subSoundIndex = info.Index.ToString();
                        encodingType = info.Type.ToString();
                        containerFormat = info.Format.ToString();
                        channels = info.Channels.ToString();
                        bits = info.Bits.ToString();
                        isLooping = (info.Mode & MODE.LOOP_NORMAL) != 0 ? "Yes" : "No";
                        loopStartMs = info.LoopStart.ToString();
                        loopEndMs = info.LoopEnd.ToString();
                        fileOffset = info.FileOffset.ToString();
                        sourceFile = info.SourcePath;
                    }
                    else if (data.Type == NodeType.Event && data.Data is EventDescription evt)
                    {
                        if (evt.isValid())
                        {
                            evt.getLength(out int len);
                            durationMs = len.ToString();
                            evt.getID(out GUID id);
                            guid = GuidStr(id);
                            evt.is3D(out bool bIs3d);
                            is3d = bIs3d.ToString();
                            evt.isOneshot(out bool bIsOneShot);
                            isOneShot = bIsOneShot.ToString();
                            sourceFile = GetSourceBankPath(node);

                            evt.getParameterDescriptionCount(out int paramCount);
                            if (paramCount > 0)
                            {
                                var paramList = new List<string>();
                                for (int i = 0; i < paramCount; i++) { evt.getParameterDescriptionByIndex(i, out PARAMETER_DESCRIPTION desc); paramList.Add($"{desc.name}:{desc.minimum}-{desc.maximum}"); }
                                parameters = string.Join("; ", paramList);
                            }
                        }
                    }
                    else if (data.Type == NodeType.Bank && data.Data is Bank bank)
                    {
                        if (bank.isValid())
                        {
                            bank.getID(out GUID id);
                            guid = GuidStr(id);
                            bank.getLoadingState(out LOADING_STATE ls);
                            loadingState = ls.ToString();
                            sourceFile = data.ExtraInfo;
                        }
                    }

                    sb.AppendLine(string.Join(",",
                        SanitizeCsvField(nodeType), SanitizeCsvField(nodePath), SanitizeCsvField(name),
                        durationMs, subSoundIndex, SanitizeCsvField(encodingType), SanitizeCsvField(containerFormat),
                        channels, bits, SanitizeCsvField(isLooping), loopStartMs, loopEndMs,
                        SanitizeCsvField(guid), SanitizeCsvField(is3d), SanitizeCsvField(isOneShot),
                        SanitizeCsvField(parameters), fileOffset, SanitizeCsvField(loadingState), SanitizeCsvField(sourceFile)
                    ));
                }

                if (node.Nodes.Count > 0)
                {
                    ExportNodesRecursive(node.Nodes, sb, nodePath);
                }
            }
        }
        private string GetSourceBankPath(TreeNode startNode)
        {
            TreeNode currentNode = startNode;
            while (currentNode != null)
            {
                if (currentNode.Tag is NodeData data && data.Type == NodeType.Bank)
                {
                    return data.ExtraInfo;
                }
                currentNode = currentNode.Parent;
            }
            return string.Empty;
        }
        private string SanitizeCsvField(string field) { if (string.IsNullOrEmpty(field)) return ""; if (field.Contains(",") || field.Contains("\"")) return $"\"{field.Replace("\"", "\"\"")}\""; return field; }

        // --- WAV Extraction Logic ---
        private async void PerformExtraction(bool onlyChecked)
        {
            if (treeViewInfo.Nodes.Count == 0)
            {
                MessageBox.Show("There are no files loaded to extract from.",
                                "Extraction Not Possible", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int totalToExtract = CountAudioNodes(treeViewInfo.Nodes, onlyChecked);
            if (totalToExtract == 0)
            {
                string msg = onlyChecked
                    ? "No items are checked for extraction.\nPlease check the boxes next to the audio files you wish to extract."
                    : "No audio items were found in the loaded files.";
                MessageBox.Show(msg, "Nothing to Extract", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            FolderBrowserDialog fbd = new FolderBrowserDialog { Description = "Select a folder to save the extracted WAV files." };
            if (fbd.ShowDialog() == DialogResult.OK)
            {
                string targetDir = fbd.SelectedPath;
                StopAudio();
                SetUiState(false);
                _isScanning = true;
                _processedFilesCount = 0;
                _totalFilesToScan = totalToExtract;
                lblStatus.Text = "Preparing Extraction...";
                StreamWriter logWriter = null;
                if (chkVerboseLog.Checked)
                {
                    try
                    {
                        string logPath = Path.Combine(targetDir, $"extraction_log_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
                        logWriter = new StreamWriter(logPath, false, Encoding.UTF8);
                        WriteLog(logWriter, "INFO", "Main", $"Extraction Started. Target: {targetDir}, Total: {totalToExtract}");
                    }
                    catch { }
                }

                await Task.Run(() => ExtractNodesToWavRecursive(treeViewInfo.Nodes, targetDir, logWriter, onlyChecked));

                logWriter?.Close();
                _isScanning = false;
                SetUiState(true);
                progressBar.Value = 0;
                lblStatus.Text = "Extraction Complete.";

                MessageBox.Show($"{_processedFilesCount} file(s) have been successfully extracted to:\n\n{targetDir}",
                                "Extraction Complete",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
            }
        }

        private int CountAudioNodes(TreeNodeCollection nodes, bool onlyChecked)
        {
            int count = 0;
            foreach (TreeNode node in nodes)
            {
                if (node.Tag is NodeData data && data.Type == NodeType.AudioData && (!onlyChecked || node.Checked)) count++;
                count += CountAudioNodes(node.Nodes, onlyChecked);
            }
            return count;
        }
        private void ExtractNodesToWavRecursive(TreeNodeCollection nodes, string currentPath, StreamWriter logger, bool onlyChecked)
        {
            foreach (TreeNode node in nodes)
            {
                if (_isClosing) return;

                string nextPath = currentPath;
                if (!(node.Tag is NodeData data && data.Type == NodeType.AudioData))
                {
                    string folderName = SanitizeFileName(Path.GetFileNameWithoutExtension(node.Text));
                    nextPath = Path.Combine(currentPath, folderName);
                }

                if (node.Tag is NodeData nodeData && nodeData.Type == NodeType.AudioData && (!onlyChecked || node.Checked))
                {
                    _currentProcessingFile = node.Text;

                    Directory.CreateDirectory(nextPath);
                    WriteLog(logger, "INFO", "Directory", $"Ensured directory exists: {nextPath}");

                    string fileName = SanitizeFileName(node.Text);
                    if (!fileName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) fileName += ".wav";
                    string wavPath = Path.Combine(nextPath, fileName);
                    ExtractSingleWav(nodeData.CachedAudio, wavPath, logger);
                    Interlocked.Increment(ref _processedFilesCount);
                }
                if (node.Nodes.Count > 0)
                {
                    ExtractNodesToWavRecursive(node.Nodes, nextPath, logger, onlyChecked);
                }
            }
        }

        private void ExtractSingleWav(AudioInfo info, string outPath, StreamWriter logger)
        {
            string funcName = "ExtractWav";
            WriteLog(logger, "INFO", funcName, $"Processing: {info.Name}");

            Sound sound = new Sound();
            Sound subSound = new Sound();

            try
            {
                lock (_coreSystemLock)
                {
                    CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };
                    RESULT res = _coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY, ref ex, out sound);

                    if (res != RESULT.OK)
                    {
                        WriteLog(logger, "ERROR", funcName, $"CreateSound failed: {res}");
                        return;
                    }

                    sound.getNumSubSounds(out int numSub);

                    if (info.Index < numSub)
                    {
                        res = sound.getSubSound(info.Index, out subSound);
                        if (res != RESULT.OK)
                        {
                            WriteLog(logger, "ERROR", funcName, $"GetSubSound failed: {res}");
                            return;
                        }
                    }
                    else
                    {
                        subSound = sound;
                    }

                    subSound.getFormat(out _, out SOUND_FORMAT format, out int channels, out int bits);
                    subSound.getDefaults(out float rate, out _);
                    subSound.getLength(out uint soundLengthBytes, TIMEUNIT.PCMBYTES);
                    if (bits == 0) bits = 16;
                    int sampleRate = (int)(rate > 0 ? rate : 44100);

                    WriteLog(logger, "INFO", funcName, $"Fmt: {format}, Ch: {channels}, Hz: {sampleRate}, Bit: {bits}, Len: {soundLengthBytes}");

                    using (FileStream fs = new FileStream(outPath, FileMode.Create))
                    using (BinaryWriter bw = new BinaryWriter(fs))
                    {
                        WriteWavHeader(bw, (int)soundLengthBytes, sampleRate, channels, bits, (format == SOUND_FORMAT.PCMFLOAT));
                        subSound.seekData(0);
                        byte[] buffer = new byte[4096];
                        uint totalBytesRead = 0;
                        while (totalBytesRead < soundLengthBytes && !_isClosing)
                        {
                            res = subSound.readData(buffer, out uint bytesRead);
                            if (res == RESULT.OK && bytesRead > 0)
                            {
                                bw.Write(buffer, 0, (int)bytesRead);
                                totalBytesRead += bytesRead;
                            }
                            else
                            {
                                if (res != RESULT.OK) WriteLog(logger, "ERROR", funcName, $"ReadData Failed: {res}");
                                break;
                            }
                        }
                        WriteLog(logger, "INFO", funcName, "Saved OK.");
                    }
                }
            }
            catch (Exception ex) { WriteLog(logger, "ERROR", funcName, $"Exception: {ex.Message}"); }
            finally
            {
                if (subSound.hasHandle() && subSound.handle != sound.handle) subSound.release();
                if (sound.hasHandle()) sound.release();
            }
        }
        private void WriteLog(StreamWriter writer, string level, string func, string msg) { if (writer != null && writer.BaseStream.CanWrite) lock (writer) writer.WriteLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] [{func}] {msg}"); }
        private void WriteWavHeader(BinaryWriter bw, int dataLength, int sampleRate, int channels, int bits, bool isFloat)
        {
            bw.Write(Encoding.ASCII.GetBytes("RIFF")); bw.Write(36 + dataLength); bw.Write(Encoding.ASCII.GetBytes("WAVE")); bw.Write(Encoding.ASCII.GetBytes("fmt ")); bw.Write(16); bw.Write((ushort)(isFloat ? 3 : 1)); bw.Write((short)channels); bw.Write(sampleRate); bw.Write(sampleRate * channels * bits / 8); bw.Write((short)(channels * bits / 8)); bw.Write((short)bits); bw.Write(Encoding.ASCII.GetBytes("data")); bw.Write(dataLength);
        }
        private string SanitizeFileName(string name) { foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_'); return name; }

        // --- Playback Logic ---
        private void treeViewInfo_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (_isClosing) return;

            StopAudio();

            listViewDetails.Items.Clear();
            listViewDetails.Groups.Clear();
            _currentSelection = e.Node.Tag as NodeData;

            // 공통 업데이트 로직 호출
            UpdateDetailsView();
        }
        private void treeViewInfo_NodeMouseDoubleClick(object sender, TreeNodeMouseClickEventArgs e) => PlaySelection();
        private void PlaySelection()
        {
            if (_currentSelection == null || _isClosing) return;
            StopAudio();
            try
            {
                float vol = trackVol.Value / 100.0f;
                bool forceLoop = chkLoop.Checked;

                if (_currentSelection.Type == NodeType.AudioData)
                {
                    AudioInfo info = _currentSelection.CachedAudio;
                    _currentTotalLengthMs = info.LengthMs;

                    lock (_coreSystemLock)
                    {
                        CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };

                        if (_loadedSound.hasHandle()) _loadedSound.release();

                        CheckResult(_coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY, ref ex, out _loadedSound));

                        _loadedSound.getNumSubSounds(out int numSub);
                        Sound soundToPlay;
                        if (info.Index < numSub)
                        {
                            CheckResult(_loadedSound.getSubSound(info.Index, out soundToPlay));
                        }
                        else
                        {
                            soundToPlay = _loadedSound;
                        }

                        CheckResult(_coreSystem.playSound(soundToPlay, new ChannelGroup(IntPtr.Zero), false, out _currentChannel));

                        if (_currentChannel.hasHandle())
                        {
                            _currentChannel.setMode(forceLoop ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
                            _currentChannel.setVolume(vol);
                        }
                    }
                }
                else if (_currentSelection.Type == NodeType.Event)
                {
                    EventDescription evt = (EventDescription)_currentSelection.Data;
                    if (evt.isValid())
                    {
                        evt.getLength(out int len);
                        _currentTotalLengthMs = (uint)len;
                        evt.createInstance(out _currentEvent);
                        _currentEvent.setVolume(vol);
                        _currentEvent.start();
                    }
                }
            }
            catch (Exception ex) { lblStatus.Text = $"Error: {ex.Message}"; }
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

            if (!this.IsDisposed && !this.Disposing)
            {
                Action updateUI = () => {
                    TimeSpan totalDuration = TimeSpan.FromMilliseconds(_currentTotalLengthMs);
                    lblTime.Text = $"00:00.000 / {totalDuration:mm\\:ss\\.fff}";
                    trackSeek.Value = 0;
                    btnPlay.Text = "Play (▶)";
                };

                if (this.InvokeRequired) this.Invoke(updateUI);
                else updateUI();
            }
        }
        private void TogglePause()
        {
            bool isCurrentlyPlaying = false, isCurrentlyPaused = false;
            if (_currentChannel.hasHandle())
            {
                _currentChannel.isPlaying(out isCurrentlyPlaying);
                _currentChannel.getPaused(out isCurrentlyPaused);
            }
            else if (_currentEvent.isValid())
            {
                _currentEvent.getPlaybackState(out PLAYBACK_STATE state);
                isCurrentlyPlaying = (state == PLAYBACK_STATE.PLAYING || state == PLAYBACK_STATE.STARTING);
                _currentEvent.getPaused(out isCurrentlyPaused);
            }

            if (isCurrentlyPlaying && !isCurrentlyPaused)
            {
                if (_currentChannel.hasHandle()) _currentChannel.setPaused(true);
                if (_currentEvent.isValid()) _currentEvent.setPaused(true);
            }
            else if (isCurrentlyPaused)
            {
                if (_currentChannel.hasHandle()) _currentChannel.setPaused(false);
                if (_currentEvent.isValid()) _currentEvent.setPaused(false);
            }
            else
            {
                PlaySelection();
            }
        }
        private void SetVolume(float volume) { if (_currentChannel.hasHandle()) _currentChannel.setVolume(volume); if (_currentEvent.isValid()) _currentEvent.setVolume(volume); }

        // --- Details View ---
        // Reusable method for updating details view from current selection
        private void UpdateDetailsView()
        {
            if (_currentSelection != null)
            {
                listViewDetails.BeginUpdate();
                switch (_currentSelection.Type)
                {
                    case NodeType.Bank: if (_currentSelection.Data is Bank bank) ShowBankDetails(bank, _currentSelection.ExtraInfo); break;
                    case NodeType.Event: if (_currentSelection.Data is EventDescription desc) ShowEventDetails(desc); break;
                    case NodeType.AudioData: ShowAudioDetails(_currentSelection.CachedAudio); break;
                    case NodeType.Bus: if (_currentSelection.Data is Bus bus) ShowBusDetails(bus); break;
                }
                listViewDetails.AutoResizeColumns(ColumnHeaderAutoResizeStyle.ColumnContent);
                listViewDetails.EndUpdate();

                uint selectedLengthMs = 0;
                if (_currentSelection.Type == NodeType.AudioData)
                {
                    selectedLengthMs = _currentSelection.CachedAudio.LengthMs;
                }
                else if (_currentSelection.Type == NodeType.Event && _currentSelection.Data is EventDescription evt)
                {
                    evt.getLength(out int len);
                    selectedLengthMs = (uint)len;
                }

                _currentTotalLengthMs = selectedLengthMs;
                TimeSpan totalDuration = TimeSpan.FromMilliseconds(_currentTotalLengthMs);
                lblTime.Text = $"00:00.000 / {totalDuration:mm\\:ss\\.fff}";

                if (chkAutoPlay.Checked && (_currentSelection.Type == NodeType.AudioData || _currentSelection.Type == NodeType.Event))
                {
                    PlaySelection();
                }
            }
        }

        private void AddItem(string group, string prop, string val)
        {
            ListViewGroup g = listViewDetails.Groups.Cast<ListViewGroup>().FirstOrDefault(lg => lg.Header == group) ?? new ListViewGroup(group, group);
            if (!listViewDetails.Groups.Contains(g)) listViewDetails.Groups.Add(g);
            var item = new ListViewItem(new[] { group, prop, val });
            item.Group = g;
            listViewDetails.Items.Add(item);
        }
        private void ShowAudioDetails(AudioInfo info)
        {
            AddItem("Audio Info", "Name", info.Name);
            AddItem("Audio Info", "Source File", Path.GetFileName(info.SourcePath));
            AddItem("Audio Info", "Sub-Sound Index", info.Index.ToString());
            AddItem("Format", "Encoding", info.Type.ToString());
            AddItem("Format", "Container", info.Format.ToString());
            AddItem("Format", "Channels", info.Channels.ToString());
            AddItem("Format", "Bits", info.Bits.ToString());
            AddItem("Time", "Duration (ms)", info.LengthMs.ToString());
            AddItem("Looping", "Has Loop Points", ((info.Mode & MODE.LOOP_NORMAL) != 0).ToString());
            if (info.LoopStart > 0 || info.LoopEnd > 0) AddItem("Looping", "Loop Range (ms)", $"{info.LoopStart} - {info.LoopEnd}");
        }
        private void ShowBankDetails(Bank bank, string path)
        {
            if (!bank.isValid()) return;
            bank.getID(out GUID id);
            bank.getLoadingState(out LOADING_STATE ls);
            AddItem("Bank Info", "Path", path);
            AddItem("Bank Info", "GUID", GuidStr(id));
            AddItem("Bank Info", "Loading State", ls.ToString());
        }
        private void ShowEventDetails(EventDescription evt)
        {
            if (!evt.isValid()) return;
            evt.getID(out GUID id);
            evt.is3D(out bool is3d);
            evt.isOneshot(out bool oneshot);
            evt.getLength(out int len);
            AddItem("Event Info", "GUID", GuidStr(id));
            AddItem("Event Info", "Is 3D", is3d.ToString());
            AddItem("Event Info", "Is Oneshot", oneshot.ToString());
            AddItem("Event Info", "Length (ms)", len.ToString());
            evt.getParameterDescriptionCount(out int pc);
            for (int i = 0; i < pc; i++)
            {
                evt.getParameterDescriptionByIndex(i, out PARAMETER_DESCRIPTION d);
                AddItem("Parameters", (string)d.name, $"Range: {d.minimum} to {d.maximum}");
            }
        }
        private void ShowBusDetails(Bus bus)
        {
            if (!bus.isValid()) return;
            bus.getID(out GUID id);
            bus.getVolume(out float vol, out float finalVol);
            bus.getMute(out bool mute);
            AddItem("Bus Info", "GUID", GuidStr(id));
            AddItem("Bus Info", "Volume", vol.ToString("F2"));
            AddItem("Bus Info", "Final Volume", finalVol.ToString("F2"));
            AddItem("Bus Info", "Muted", mute.ToString());
        }

        // --- Form Closing and Keyboard Shortcuts ---
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _isClosing = true;

            _uiTimer?.Stop();
            _searchDebounceTimer?.Stop(); // 검색 타이머 정지

            StopAudio();

            Application.DoEvents();

            try
            {
                if (_studioSystem.isValid())
                {
                    _studioSystem.unloadAll();
                    _studioSystem.release();
                    _studioSystem.clearHandle();
                }
                if (_coreSystem.hasHandle())
                {
                    _coreSystem.close();
                    _coreSystem.release();
                    _coreSystem.clearHandle();
                }

                // 임시 파일 정리 (선택 사항: 프로그램 종료 시 삭제하려면 주석 해제)
                /*
                if (File.Exists(_tempIndexFilePath))
                {
                    File.Delete(_tempIndexFilePath);
                }
                */
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error during shutdown: {ex.Message}");
            }

            base.OnFormClosing(e);
        }
        private void MainForm_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Control && e.KeyCode == Keys.F)
            {
                txtSearch.Focus();
                txtSearch.SelectAll();
                e.SuppressKeyPress = true;
            }
        }

        // --- View Menu Handlers ---
        private void expandAllToolStripMenuItem_Click(object sender, EventArgs e) => treeViewInfo.ExpandAll();
        private void collapseAllToolStripMenuItem_Click(object sender, EventArgs e) => treeViewInfo.CollapseAll();
        private void chkLoop_CheckedChanged(object sender, EventArgs e)
        {
            if (_currentChannel.hasHandle())
            {
                _currentChannel.setMode(chkLoop.Checked ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
            }
        }

        // --- Context Menu Handlers ---
        private void playContextMenuItem_Click(object sender, EventArgs e) => TogglePause();
        private void stopContextMenuItem_Click(object sender, EventArgs e) => StopAudio();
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
            if (treeViewInfo.SelectedNode?.Tag is NodeData data)
            {
                if (data.Data is EventDescription evt) { evt.getID(out GUID id); Clipboard.SetText(GuidStr(id)); }
                else if (data.Data is Bank bank) { bank.getID(out GUID id); Clipboard.SetText(GuidStr(id)); }
            }
        }
        private async void extractContextMenuItem_Click(object sender, EventArgs e)
        {
            if (treeViewInfo.SelectedNode?.Tag is NodeData data && data.Type == NodeType.AudioData)
            {
                await ExtractSingleNodeAsync(treeViewInfo.SelectedNode);
            }
        }
        private async Task ExtractSingleNodeAsync(TreeNode node)
        {
            if (!(node?.Tag is NodeData nodeData && nodeData.Type == NodeType.AudioData)) return;

            SaveFileDialog sfd = new SaveFileDialog
            {
                Filter = "WAV File|*.wav",
                FileName = SanitizeFileName(node.Text) + ".wav",
                Title = "Save Audio As"
            };

            if (sfd.ShowDialog() == DialogResult.OK)
            {
                SetUiState(false);
                lblStatus.Text = $"Extracting {node.Text}...";

                bool success = false;
                await Task.Run(() =>
                {
                    try
                    {
                        ExtractSingleWav(nodeData.CachedAudio, sfd.FileName, null);
                        if (File.Exists(sfd.FileName)) success = true;
                    }
                    catch { success = false; }
                });

                lblStatus.Text = success ? "Extraction Complete." : "Extraction Failed.";
                SetUiState(true);

                if (success)
                {
                    MessageBox.Show($"'{Path.GetFileName(sfd.FileName)}' has been successfully extracted.",
                                    "Extraction Complete",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Information);
                }
                else
                {
                    MessageBox.Show("Failed to extract the selected item. Please check the log for details.",
                                    "Extraction Failed",
                                    MessageBoxButtons.OK,
                                    MessageBoxIcon.Error);
                }
            }
        }
    }
}