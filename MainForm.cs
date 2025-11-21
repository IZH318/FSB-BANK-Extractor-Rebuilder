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

        // 검색 최적화를 위한 타이머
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
            SetupAdditionalContextMenu(); // 컨텍스트 메뉴 설정

            treeViewInfo.AfterCheck += TreeViewInfo_AfterCheck;

            _uiTimer = new System.Windows.Forms.Timer { Interval = 30 };
            _uiTimer.Tick += UiTimer_Tick;
            _uiTimer.Start();

            _searchDebounceTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _searchDebounceTimer.Tick += SearchDebounceTimer_Tick;

            _tempIndexFilePath = Path.Combine(Application.StartupPath, "fmod_node_index.tmp");

            this.AllowDrop = true;
            this.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            this.DragDrop += MainForm_DragDropAsync;
            trackSeek.Minimum = 0;
            trackSeek.Maximum = 1000;

            this.KeyPreview = true;
            // Designer.cs와의 연결 유지를 위해 이벤트 핸들러 등록
            this.KeyDown += MainForm_KeyDown;

            this.chkLoop.CheckedChanged += new System.EventHandler(this.chkLoop_CheckedChanged);

            // ListView 이벤트 핸들러 연결
            lvSearchResults.SelectedIndexChanged += LvSearchResults_SelectedIndexChanged;
            lvSearchResults.DoubleClick += LvSearchResults_DoubleClick;
            lvSearchResults.MouseClick += LvSearchResults_MouseClick;
            lvSearchResults.ColumnClick += LvSearchResults_ColumnClick; // 헤더 클릭 이벤트 연결
        }

        // --- 키보드 입력 처리 (Ctrl+A 기능 제거됨) ---
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Ctrl + F : 검색창 포커스
            if (keyData == (Keys.Control | Keys.F))
            {
                txtSearch.Focus();
                txtSearch.SelectAll();
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        // Designer.cs 오류 방지를 위한 빈 메서드
        private void MainForm_KeyDown(object sender, KeyEventArgs e)
        {
            // 필요한 경우 일반 키 입력 처리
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

        // --- 컨텍스트 메뉴 설정 ---
        private void SetupAdditionalContextMenu()
        {
            if (treeViewContextMenu != null)
            {
                // 기존 Play/Stop 메뉴 숨김
                if (playContextMenuItem != null) playContextMenuItem.Visible = false;
                if (stopContextMenuItem != null) stopContextMenuItem.Visible = false;

                // Select All 메뉴 생성
                ToolStripMenuItem selectAllItem = new ToolStripMenuItem("Select All");
                selectAllItem.Click += (s, e) => CheckAllInCurrentView();

                // 메뉴 맨 위에 추가 (Index 0)
                treeViewContextMenu.Items.Insert(0, selectAllItem);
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
            catch (Exception ex)
            {
                MessageBox.Show($"FMOD Init Error: {ex.Message}");
                Application.Exit();
            }
        }

        private void CheckResult(RESULT result)
        {
            if (result != RESULT.OK) throw new Exception($"FMOD Error [{result}]: {FMOD.Error.String(result)}");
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

        // --- Menu Event Handlers ---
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

        // --- TreeView Logic ---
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
            copyGuidContextMenuItem.Enabled = hasGuid;
        }

        // --- Drag & Drop Out ---
        private void treeViewInfo_ItemDrag(object sender, ItemDragEventArgs e)
        {
            TreeNode draggedNode = e.Item as TreeNode;
            if (draggedNode == null) return;
            try
            {
                List<string> filesToDrag = PrepareDragData(draggedNode, out _);
                if (filesToDrag != null && filesToDrag.Count > 0)
                {
                    DataObject data = new DataObject(DataFormats.FileDrop, filesToDrag.ToArray());
                    treeViewInfo.DoDragDrop(data, DragDropEffects.Copy);
                }
            }
            catch { }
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
            if (startNode.Tag is NodeData data && data.Type == NodeType.AudioData) foundNodes.Add(startNode);
            foreach (TreeNode childNode in startNode.Nodes) FindAudioNodesRecursive(childNode, foundNodes);
        }

        // --- Timer & Playback Status ---
        private void UiTimer_Tick(object sender, EventArgs e)
        {
            if (_isClosing) return;
            if (_isScanning)
            {
                TimeSpan ts = _scanStopwatch.Elapsed;
                lblElapsedTime.Text = $"Elapsed: {ts.Minutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds / 10:D2}";
                lblStatus.Text = $"Processing... [{_processedFilesCount}/{_totalFilesToScan}] {_currentProcessingFile}";
                if (_totalFilesToScan > 0) progressBar.Value = Math.Min((int)((float)_processedFilesCount / _totalFilesToScan * 100), 100);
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
                    _currentChannel.getMode(out MODE mode);
                    if ((mode & MODE.LOOP_NORMAL) == 0 && _currentTotalLengthMs > 0 && currentPos >= _currentTotalLengthMs) playing = false;
                }
            }
            else if (_currentEvent.isValid())
            {
                _currentEvent.getPlaybackState(out PLAYBACK_STATE state);
                playing = (state == PLAYBACK_STATE.PLAYING || state == PLAYBACK_STATE.STARTING);
                if (playing) { _currentEvent.getTimelinePosition(out int pos); currentPos = (uint)pos; }
            }

            if (_isPlaying && !playing) StopAudio();
            if (_isPlaying != playing) { _isPlaying = playing; btnPlay.Text = _isPlaying ? "Pause (||)" : "Play (▶)"; }

            if (playing && _currentTotalLengthMs > 0)
            {
                lblTime.Text = $"{TimeSpan.FromMilliseconds(currentPos):mm\\:ss\\.fff} / {TimeSpan.FromMilliseconds(_currentTotalLengthMs):mm\\:ss\\.fff}";
                if (!_isDraggingSeek) trackSeek.Value = Math.Min(Math.Max(0, (int)((float)currentPos / _currentTotalLengthMs * 1000)), 1000);
            }
        }

        // --- Core Loading ---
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
            lvSearchResults.Items.Clear();
            lvSearchResults.Visible = false;
            treeViewInfo.Visible = true;

            if (_studioSystem.isValid()) _studioSystem.unloadAll();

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
                            string[] stringBanks = Directory.GetFiles(path, "*.strings.bank", SearchOption.TopDirectoryOnly);
                            foreach (string sb in stringBanks) if (_studioSystem.isValid()) _studioSystem.loadBankFile(sb, LOAD_BANK_FLAGS.NORMAL, out _);
                            allFiles.AddRange(Directory.GetFiles(path, "*.bank", SearchOption.AllDirectories));
                            allFiles.AddRange(Directory.GetFiles(path, "*.fsb", SearchOption.AllDirectories));
                        }
                        else if (File.Exists(path))
                        {
                            string ext = Path.GetExtension(path).ToLower();
                            if (ext == ".bank" || ext == ".fsb") allFiles.Add(path);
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
                        if (ext == ".bank") AnalyzeBankFile(filePath, rootNode);
                        else if (ext == ".fsb") AnalyzeFsbFile(filePath, rootNode);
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
                    if (node.Tag is NodeData data && data.Type == NodeType.Bank) AnalyzeBankLogic((string)data.ExtraInfo, node);
                }

                foreach (TreeNode n in treeViewInfo.Nodes) _originalNodes.Add(n);
                await Task.Run(() => GenerateTempIndexFile(_originalNodes));

                _scanStopwatch.Stop();
                _isScanning = false;
                lblElapsedTime.Text = $"Elapsed: {_scanStopwatch.Elapsed:mm\\:ss\\.ff}";
                lblStatus.Text = $"Ready. Processed {_totalFilesToScan} files.";
                progressBar.Value = 0;
            }
            catch (Exception ex)
            {
                if (!_isClosing) { _isScanning = false; MessageBox.Show($"Error: {ex.Message}"); }
            }
            finally
            {
                if (!_isClosing) { treeViewInfo.EndUpdate(); SetUiState(true); }
            }
        }

        private void GenerateTempIndexFile(List<TreeNode> nodes)
        {
            try
            {
                using (StreamWriter writer = new StreamWriter(_tempIndexFilePath, false, Encoding.UTF8))
                {
                    writer.WriteLine("Path\tType\tExtraInfo");
                    foreach (var node in nodes) WriteNodeToIndex(node, writer, "");
                }
            }
            catch { }
        }
        private void WriteNodeToIndex(TreeNode node, StreamWriter writer, string parentPath)
        {
            string currentPath = string.IsNullOrEmpty(parentPath) ? node.Text : $"{parentPath}/{node.Text}";
            string type = "Folder";
            string extra = "";
            if (node.Tag is NodeData data)
            {
                type = data.Type.ToString();
                if (data.Type == NodeType.AudioData) extra = $"{data.CachedAudio.LengthMs}ms";
                else if (data.Type == NodeType.Bank) extra = data.ExtraInfo;
            }
            writer.WriteLine($"{currentPath}\t{type}\t{extra}");
            foreach (TreeNode child in node.Nodes) WriteNodeToIndex(child, writer, currentPath);
        }

        private unsafe void AnalyzeBankFile(string path, TreeNode root)
        {
            if (_isClosing) return;
            root.Tag = new NodeData { Type = NodeType.Bank, ExtraInfo = path };
            try
            {
                byte[] fileBytes = File.ReadAllBytes(path);
                if (fileBytes.Length < 4) return;
                var fsbOffsets = new List<uint>();
                fixed (byte* pBytes = fileBytes)
                {
                    int magic = 0x35425346;
                    for (int i = 0; i <= fileBytes.Length - 4; i++) if (*(int*)(pBytes + i) == magic) fsbOffsets.Add((uint)i);
                }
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
                        string nodeText = string.IsNullOrEmpty(fsbName) ? $"{Path.GetFileNameWithoutExtension(path)}_{chunkIndex++}" : fsbName;
                        TreeNode fsbNode = new TreeNode(nodeText, 1, 1);
                        root.Nodes.Add(fsbNode);
                        ParseFsbFromSource(path, offset, fsbNode);
                    }
                }
            }
            catch { }
        }

        private int CountSubSounds(string path, uint offset)
        {
            int numSub = 0;
            Sound sound = new Sound();
            lock (_coreSystemLock)
            {
                CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                if (_coreSystem.createSound(path, MODE.OPENONLY, ref exinfo, out sound) == RESULT.OK)
                {
                    sound.getNumSubSounds(out numSub);
                    sound.release();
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
                CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                if (_coreSystem.createSound(path, MODE.OPENONLY, ref exinfo, out sound) == RESULT.OK)
                {
                    sound.getName(out name, 256);
                    sound.release();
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
            Sound sound = new Sound(); Sound subSound = new Sound();
            lock (_coreSystemLock)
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
                            sound.getSubSound(i, out subSound);
                            AudioInfo info = GetAudioInfo(subSound, i, path, offset);
                            string displayName = string.IsNullOrEmpty(info.Name) ? $"{Path.GetFileNameWithoutExtension(path)}_{offset}_sub_{i}" : info.Name;
                            TreeNode node = new TreeNode(displayName, 6, 6) { Tag = new NodeData { Type = NodeType.AudioData, CachedAudio = info } };
                            parentNode.Nodes.Add(node);
                            subSound.release();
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
                    sound.release();
                }
            }
        }
        private void AnalyzeBankLogic(string path, TreeNode root)
        {
            if (_isClosing || !_studioSystem.isValid()) return;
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
                    TreeNode evtGroup = new TreeNode($"Events ({evtCount})", 1, 1);
                    root.Nodes.Insert(0, evtGroup);
                    bank.getEventList(out EventDescription[] events);
                    foreach (var evt in events)
                    {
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

        // --- UI Events & Handlers ---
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
        private void chkLoop_CheckedChanged(object sender, EventArgs e) { if (_currentChannel.hasHandle()) _currentChannel.setMode(chkLoop.Checked ? MODE.LOOP_NORMAL : MODE.LOOP_OFF); }

        // --- Search Logic ---
        private void txtSearch_TextChanged(object sender, EventArgs e) { _searchDebounceTimer.Stop(); _searchDebounceTimer.Start(); }
        private void SearchDebounceTimer_Tick(object sender, EventArgs e) { _searchDebounceTimer.Stop(); PerformSearch(txtSearch.Text); }

        private void PerformSearch(string query)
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

            // 열 구조 재설정
            lvSearchResults.Clear();
            lvSearchResults.Columns.Add("", 20, HorizontalAlignment.Center);
            lvSearchResults.Columns.Add("Name", 220);
            lvSearchResults.Columns.Add("Type", 80);
            lvSearchResults.Columns.Add("Path", 300);

            lvSearchResults.BeginUpdate();

            if (_originalNodes.Count > 0) SearchNodesRecursive(_originalNodes, lowerQuery);

            lvSearchResults.EndUpdate();
        }
        private void SearchNodesRecursive(IEnumerable<TreeNode> nodes, string query)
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
                    item.Tag = node.Tag;
                    lvSearchResults.Items.Add(item);
                }
                if (node.Nodes.Count > 0) SearchNodesRecursive(node.Nodes.Cast<TreeNode>(), query);
            }
        }

        // 헤더 클릭 시 전체 선택/해제 로직
        private void LvSearchResults_ColumnClick(object sender, ColumnClickEventArgs e)
        {
            if (e.Column == 0) // 첫번째 빈 열 클릭 시
            {
                CheckAllInCurrentView();
            }
        }

        // 현재 뷰(검색결과 또는 트리) 전체 체크 로직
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
                _isUpdatingChecks = true;

                bool anyUnchecked = false;
                foreach (TreeNode node in treeViewInfo.Nodes) if (!node.Checked) anyUnchecked = true;

                foreach (TreeNode node in treeViewInfo.Nodes)
                {
                    node.Checked = anyUnchecked;
                    CheckAllChildren(node, anyUnchecked);
                }

                _isUpdatingChecks = false;
                treeViewInfo.EndUpdate();
            }
        }

        private void LvSearchResults_SelectedIndexChanged(object sender, EventArgs e) { if (lvSearchResults.SelectedItems.Count > 0) { _currentSelection = lvSearchResults.SelectedItems[0].Tag as NodeData; UpdateDetailsView(); } }
        private void LvSearchResults_DoubleClick(object sender, EventArgs e) { if (lvSearchResults.SelectedItems.Count > 0) PlaySelection(); }
        private void LvSearchResults_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right && lvSearchResults.FocusedItem != null && lvSearchResults.FocusedItem.Bounds.Contains(e.Location))
            {
                if (lvSearchResults.FocusedItem.Tag is NodeData data) { SetupContextMenu(data); treeViewContextMenu.Show(Cursor.Position); }
            }
        }

        // --- Playback & Details ---
        private void treeViewInfo_AfterSelect(object sender, TreeViewEventArgs e) { if (_isClosing) return; StopAudio(); _currentSelection = e.Node.Tag as NodeData; UpdateDetailsView(); }
        private void treeViewInfo_NodeMouseDoubleClick(object sender, TreeNodeMouseClickEventArgs e) => PlaySelection();

        private void UpdateDetailsView()
        {
            if (_currentSelection == null) return;
            listViewDetails.Items.Clear(); listViewDetails.Groups.Clear(); listViewDetails.BeginUpdate();
            switch (_currentSelection.Type)
            {
                case NodeType.Bank: if (_currentSelection.Data is Bank bank) ShowBankDetails(bank, _currentSelection.ExtraInfo); break;
                case NodeType.Event: if (_currentSelection.Data is EventDescription desc) ShowEventDetails(desc); break;
                case NodeType.AudioData: ShowAudioDetails(_currentSelection.CachedAudio); break;
                case NodeType.Bus: if (_currentSelection.Data is Bus bus) ShowBusDetails(bus); break;
            }
            listViewDetails.AutoResizeColumns(ColumnHeaderAutoResizeStyle.ColumnContent);
            listViewDetails.EndUpdate();

            uint len = 0;
            if (_currentSelection.Type == NodeType.AudioData) len = _currentSelection.CachedAudio.LengthMs;
            else if (_currentSelection.Type == NodeType.Event && _currentSelection.Data is EventDescription evt) { evt.getLength(out int l); len = (uint)l; }
            _currentTotalLengthMs = len;
            lblTime.Text = $"00:00.000 / {TimeSpan.FromMilliseconds(_currentTotalLengthMs):mm\\:ss\\.fff}";
            if (chkAutoPlay.Checked) PlaySelection();
        }

        private void PlaySelection()
        {
            if (_currentSelection == null || _isClosing) return;
            StopAudio();
            try
            {
                if (_currentSelection.Type == NodeType.AudioData)
                {
                    AudioInfo info = _currentSelection.CachedAudio;
                    _currentTotalLengthMs = info.LengthMs;
                    lock (_coreSystemLock)
                    {
                        CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };
                        if (_loadedSound.hasHandle()) _loadedSound.release();
                        CheckResult(_coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY, ref ex, out _loadedSound));
                        Sound soundToPlay;
                        _loadedSound.getNumSubSounds(out int numSub);
                        if (info.Index < numSub) CheckResult(_loadedSound.getSubSound(info.Index, out soundToPlay));
                        else soundToPlay = _loadedSound;
                        CheckResult(_coreSystem.playSound(soundToPlay, new ChannelGroup(IntPtr.Zero), false, out _currentChannel));
                        if (_currentChannel.hasHandle()) { _currentChannel.setMode(chkLoop.Checked ? MODE.LOOP_NORMAL : MODE.LOOP_OFF); _currentChannel.setVolume(trackVol.Value / 100.0f); }
                    }
                }
                else if (_currentSelection.Type == NodeType.Event)
                {
                    EventDescription evt = (EventDescription)_currentSelection.Data;
                    if (evt.isValid())
                    {
                        evt.getLength(out int len); _currentTotalLengthMs = (uint)len;
                        evt.createInstance(out _currentEvent); _currentEvent.setVolume(trackVol.Value / 100.0f); _currentEvent.start();
                    }
                }
            }
            catch (Exception ex) { lblStatus.Text = $"Error: {ex.Message}"; }
        }

        private void StopAudio()
        {
            if (_currentChannel.hasHandle()) { _currentChannel.stop(); _currentChannel.clearHandle(); }
            if (_currentEvent.isValid()) { _currentEvent.stop(STOP_MODE.IMMEDIATE); _currentEvent.release(); _currentEvent.clearHandle(); }
            if (_loadedSound.hasHandle()) { _loadedSound.release(); _loadedSound.clearHandle(); }
            _isPlaying = false;
            if (!IsDisposed)
            {
                btnPlay.Text = "Play (▶)";
                trackSeek.Value = 0;

                lblTime.Text = $"00:00.000 / {TimeSpan.FromMilliseconds(_currentTotalLengthMs):mm\\:ss\\.fff}";
            }
        }

        private void TogglePause()
        {
            bool playing = false, paused = false;
            if (_currentChannel.hasHandle()) { _currentChannel.isPlaying(out playing); _currentChannel.getPaused(out paused); }
            else if (_currentEvent.isValid()) { _currentEvent.getPlaybackState(out PLAYBACK_STATE s); playing = (s == PLAYBACK_STATE.PLAYING); _currentEvent.getPaused(out paused); }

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
            else PlaySelection();
        }
        private void SetVolume(float v) { if (_currentChannel.hasHandle()) _currentChannel.setVolume(v); if (_currentEvent.isValid()) _currentEvent.setVolume(v); }

        // --- Details ---
        private void AddItem(string g, string p, string v)
        {
            ListViewGroup grp = listViewDetails.Groups.Cast<ListViewGroup>().FirstOrDefault(x => x.Header == g) ?? new ListViewGroup(g, g);
            if (!listViewDetails.Groups.Contains(grp)) listViewDetails.Groups.Add(grp);
            listViewDetails.Items.Add(new ListViewItem(new[] { g, p, v }) { Group = grp });
        }
        private void ShowAudioDetails(AudioInfo info)
        {
            // Category: Audio Info
            AddItem("Audio Info", "Name", info.Name);
            AddItem("Audio Info", "Source File", Path.GetFileName(info.SourcePath));
            AddItem("Audio Info", "Sub-Sound Index", info.Index.ToString());

            // Category: Format
            AddItem("Format", "Encoding", info.Type.ToString()); // e.g., VORBIS
            AddItem("Format", "Container", info.Format.ToString()); // e.g., PCMFLOAT
            AddItem("Format", "Channels", info.Channels.ToString());
            AddItem("Format", "Bits", info.Bits.ToString());

            // Category: Time
            AddItem("Time", "Duration (ms)", info.LengthMs.ToString());

            // Category: Looping
            bool hasLoop = (info.Mode & MODE.LOOP_NORMAL) != 0 || (info.LoopStart != 0 || info.LoopEnd != 0);
            AddItem("Looping", "Has Loop Points", hasLoop.ToString());
            AddItem("Looping", "Loop Range (ms)", $"{info.LoopStart} - {info.LoopEnd}");
        }

        private void ShowBankDetails(Bank bank, string path) { bank.getID(out GUID id); AddItem("Bank", "Path", path); AddItem("Bank", "GUID", GuidStr(id)); }
        private void ShowEventDetails(EventDescription evt) { evt.getID(out GUID id); AddItem("Event", "GUID", GuidStr(id)); }
        private void ShowBusDetails(Bus bus) { bus.getID(out GUID id); AddItem("Bus", "GUID", GuidStr(id)); }

        // --- [수정됨] Export & Extract (CSV 상세 정보 강화) ---
        private void ExportToCsv()
        {
            if (treeViewInfo.Nodes.Count == 0) { MessageBox.Show("Nothing to export."); return; }
            SaveFileDialog sfd = new SaveFileDialog { Filter = "CSV|*.csv", FileName = "export.csv" };
            if (sfd.ShowDialog() == DialogResult.OK)
            {
                try
                {
                    StringBuilder sb = new StringBuilder();
                    // 헤더를 상세하게 수정
                    sb.AppendLine("Type,Path,Name,Duration(ms),Source,Index,Encoding,Container,Channels,Bits,LoopStart,LoopEnd,Mode,GUID");
                    ExportNodesRecursive(treeViewInfo.Nodes, sb, "");
                    File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
                    MessageBox.Show("Export Done.");
                }
                catch (Exception ex) { MessageBox.Show($"Error: {ex.Message}"); }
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

                    // 모든 필드 초기화
                    string duration = "";
                    string source = "";
                    string index = "";
                    string encoding = "";
                    string container = "";
                    string channels = "";
                    string bits = "";
                    string loopStart = "";
                    string loopEnd = "";
                    string mode = "";
                    string guid = "";

                    if (data.Type == NodeType.AudioData)
                    {
                        AudioInfo info = data.CachedAudio;
                        duration = info.LengthMs.ToString();
                        // 파일명만 기록하거나, 필요하면 전체 경로 사용
                        source = SanitizeCsvField(Path.GetFileName(info.SourcePath));
                        index = info.Index.ToString();
                        encoding = info.Type.ToString();
                        container = info.Format.ToString();
                        channels = info.Channels.ToString();
                        bits = info.Bits.ToString();
                        loopStart = info.LoopStart.ToString();
                        loopEnd = info.LoopEnd.ToString();
                        // 모드에 쉼표가 있을 수 있으므로 처리
                        mode = SanitizeCsvField(info.Mode.ToString());
                    }
                    else if (data.Type == NodeType.Event && data.Data is EventDescription evt)
                    {
                        evt.getID(out GUID id);
                        guid = GuidStr(id);
                        evt.getLength(out int len);
                        duration = len.ToString();
                    }
                    else if (data.Type == NodeType.Bank && data.Data is Bank bank)
                    {
                        bank.getID(out GUID id);
                        guid = GuidStr(id);
                        source = SanitizeCsvField(data.ExtraInfo);
                    }
                    else if (data.Type == NodeType.Bank) // 로드되지 않은 뱅크 파일
                    {
                        source = SanitizeCsvField(data.ExtraInfo);
                    }

                    // CSV 한 줄 생성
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

            if (lvSearchResults.Visible)
            {
                foreach (ListViewItem item in lvSearchResults.CheckedItems)
                    if (item.Tag is NodeData d && d.Type == NodeType.AudioData) extractList.Add(d);
                count = extractList.Count;
            }
            else
            {
                if (treeViewInfo.Nodes.Count == 0) return;
                count = CountAudioNodes(treeViewInfo.Nodes, onlyChecked);
            }

            if (count == 0) { MessageBox.Show("Nothing selected."); return; }

            FolderBrowserDialog fbd = new FolderBrowserDialog();
            if (fbd.ShowDialog() == DialogResult.OK)
            {
                string target = fbd.SelectedPath;
                StopAudio();
                SetUiState(false);
                _isScanning = true; _processedFilesCount = 0; _totalFilesToScan = count;
                _scanStopwatch.Restart();

                await Task.Run(() =>
                {
                    if (lvSearchResults.Visible)
                    {
                        foreach (var d in extractList)
                        {
                            string p = Path.Combine(target, SanitizeFileName(d.CachedAudio.Name) + ".wav");
                            ExtractSingleWav(d.CachedAudio, p, null);
                            Interlocked.Increment(ref _processedFilesCount);
                        }
                    }
                    else ExtractNodesToWavRecursive(treeViewInfo.Nodes, target, null, onlyChecked);
                });

                _isScanning = false;
                _scanStopwatch.Stop();
                progressBar.Value = 100;
                lblStatus.Text = $"Completed. [{_processedFilesCount}/{_totalFilesToScan}]";
                lblElapsedTime.Text = $"Elapsed: {_scanStopwatch.Elapsed:mm\\:ss\\.ff}";

                SetUiState(true);
                MessageBox.Show("Extraction Complete.");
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
        private void ExtractNodesToWavRecursive(TreeNodeCollection nodes, string path, StreamWriter log, bool check)
        {
            foreach (TreeNode n in nodes)
            {
                string next = path;
                if (!(n.Tag is NodeData d && d.Type == NodeType.AudioData)) next = Path.Combine(path, SanitizeFileName(n.Text));

                if (n.Tag is NodeData data && data.Type == NodeType.AudioData && (!check || n.Checked))
                {
                    Directory.CreateDirectory(next);
                    string p = Path.Combine(next, SanitizeFileName(n.Text) + ".wav");
                    ExtractSingleWav(data.CachedAudio, p, log);
                    Interlocked.Increment(ref _processedFilesCount);
                }
                if (n.Nodes.Count > 0) ExtractNodesToWavRecursive(n.Nodes, next, log, check);
            }
        }
        private void ExtractSingleWav(AudioInfo info, string path, StreamWriter log)
        {
            Sound s = new Sound(); Sound sub = new Sound();
            try
            {
                lock (_coreSystemLock)
                {
                    CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };
                    if (_coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY, ref ex, out s) != RESULT.OK) return;
                    s.getNumSubSounds(out int num);
                    if (info.Index < num) s.getSubSound(info.Index, out sub); else sub = s;

                    sub.getLength(out uint len, TIMEUNIT.PCMBYTES);
                    sub.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                    sub.getDefaults(out float rate, out _);

                    using (FileStream fs = new FileStream(path, FileMode.Create))
                    using (BinaryWriter bw = new BinaryWriter(fs))
                    {
                        WriteWavHeader(bw, (int)len, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT);
                        sub.seekData(0);
                        byte[] buf = new byte[4096];
                        uint total = 0;
                        while (total < len)
                        {
                            sub.readData(buf, out uint read);
                            if (read == 0) break;
                            bw.Write(buf, 0, (int)read);
                            total += read;
                        }
                    }
                }
            }
            catch { }
            finally { if (sub.hasHandle() && sub.handle != s.handle) sub.release(); if (s.hasHandle()) s.release(); }
        }
        private void WriteWavHeader(BinaryWriter bw, int length, int rate, int channels, int bits, bool isFloat)
        {
            bw.Write(Encoding.ASCII.GetBytes("RIFF")); bw.Write(36 + length); bw.Write(Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(Encoding.ASCII.GetBytes("fmt ")); bw.Write(16); bw.Write((ushort)(isFloat ? 3 : 1)); bw.Write((short)channels);
            bw.Write(rate); bw.Write(rate * channels * bits / 8); bw.Write((short)(channels * bits / 8)); bw.Write((short)bits);
            bw.Write(Encoding.ASCII.GetBytes("data")); bw.Write(length);
        }
        private string SanitizeFileName(string name) { foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_'); return name; }

        private void expandAllToolStripMenuItem_Click(object sender, EventArgs e) => treeViewInfo.ExpandAll();
        private void collapseAllToolStripMenuItem_Click(object sender, EventArgs e) => treeViewInfo.CollapseAll();
        private void copyNameContextMenuItem_Click(object sender, EventArgs e) { if (treeViewInfo.SelectedNode != null) Clipboard.SetText(treeViewInfo.SelectedNode.Text); }
        private void copyPathContextMenuItem_Click(object sender, EventArgs e) { if (treeViewInfo.SelectedNode != null) Clipboard.SetText(treeViewInfo.SelectedNode.FullPath); }
        private void copyGuidContextMenuItem_Click(object sender, EventArgs e)
        {
            if (treeViewInfo.SelectedNode?.Tag is NodeData d)
            {
                if (d.Data is EventDescription evt) { evt.getID(out GUID id); Clipboard.SetText(GuidStr(id)); }
                else if (d.Data is Bank bank) { bank.getID(out GUID id); Clipboard.SetText(GuidStr(id)); }
            }
        }
        private void playContextMenuItem_Click(object sender, EventArgs e) => TogglePause();
        private void stopContextMenuItem_Click(object sender, EventArgs e) => StopAudio();

        private async void extractContextMenuItem_Click(object sender, EventArgs e)
        {
            if (treeViewInfo.SelectedNode?.Tag is NodeData data && data.Type == NodeType.AudioData)
            {
                SaveFileDialog sfd = new SaveFileDialog { Filter = "WAV|*.wav", FileName = SanitizeFileName(treeViewInfo.SelectedNode.Text) + ".wav" };
                if (sfd.ShowDialog() == DialogResult.OK) await Task.Run(() => ExtractSingleWav(data.CachedAudio, sfd.FileName, null));
            }
        }
    }
}