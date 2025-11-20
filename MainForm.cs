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
        private List<TreeNode> _originalNodes = new List<TreeNode>();
        private bool _isUpdatingChecks = false;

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

            this.AllowDrop = true;
            this.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            this.DragDrop += MainForm_DragDropAsync;
            trackSeek.Minimum = 0;
            trackSeek.Maximum = 1000;

            this.KeyPreview = true;

            this.chkLoop.CheckedChanged += new System.EventHandler(this.chkLoop_CheckedChanged);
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
                MessageBox.Show($"FMOD Init Error: {ex.Message}", "Error");
            }
        }
        private void CheckResult(RESULT result) { if (result != RESULT.OK) throw new Exception(result.ToString()); }
        private void SetUiState(bool enabled)
        {
            if (_isClosing) return;
            menuStrip1.Enabled = enabled;
            panelPlayback.Enabled = enabled;
            treeViewInfo.Enabled = enabled;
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

        // --- Drag Drop (Drag In) Handlers ---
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
        /// <summary>
        /// 사용자가 TreeView에서 항목을 끌기 시작할 때 호출됩니다.
        /// </summary>
        private void treeViewInfo_ItemDrag(object sender, ItemDragEventArgs e)
        {
            // 끌고 있는 노드를 가져옵니다.
            TreeNode draggedNode = e.Item as TreeNode;
            if (draggedNode == null) return;

            // 추출할 파일 목록과 임시 디렉토리 경로를 준비합니다.
            string tempDirectoryPath = null;
            List<string> filesToDrag = null;

            try
            {
                // 드래그할 데이터를 임시 폴더에 준비합니다.
                filesToDrag = PrepareDragData(draggedNode, out tempDirectoryPath);

                // 준비된 파일이 없으면 드래그를 시작하지 않습니다.
                if (filesToDrag == null || filesToDrag.Count == 0) return;

                // DataObject에 파일 목록을 설정합니다.
                DataObject data = new DataObject(DataFormats.FileDrop, filesToDrag.ToArray());

                // 드래그 앤 드롭 작업을 시작하고, 복사 효과를 지정합니다.
                // 이 메서드는 드롭이 완료되거나 취소될 때까지 실행을 멈춥니다.
                treeViewInfo.DoDragDrop(data, DragDropEffects.Copy);
            }
            finally
            {
                // 드래그 앤 드롭 작업이 끝나면 임시 디렉토리를 항상 삭제합니다.
                if (!string.IsNullOrEmpty(tempDirectoryPath) && Directory.Exists(tempDirectoryPath))
                {
                    try
                    {
                        Directory.Delete(tempDirectoryPath, true);
                    }
                    catch (Exception ex)
                    {
                        // 로깅 또는 오류 처리 (선택 사항)
                        System.Diagnostics.Debug.WriteLine($"Failed to delete temp directory: {ex.Message}");
                    }
                }
            }
        }

        /// <summary>
        /// 드래그할 데이터를 임시 폴더에 준비하고, 그 경로 목록을 반환합니다.
        /// </summary>
        /// <param name="node">사용자가 드래그하는 노드</param>
        /// <param name="tempDirectoryPath">생성된 임시 디렉토리의 경로</param>
        /// <returns>드래그할 파일 또는 폴더의 전체 경로 목록</returns>
        private List<string> PrepareDragData(TreeNode node, out string tempDirectoryPath)
        {
            // 고유한 이름의 임시 디렉토리 생성
            tempDirectoryPath = Path.Combine(Path.GetTempPath(), "FmodAnalyzer_DragDrop_" + Guid.NewGuid());
            Directory.CreateDirectory(tempDirectoryPath);

            var fileList = new List<string>();

            if (node.Tag is NodeData data && data.Type == NodeType.AudioData)
            {
                // [CASE 1: 단일 오디오 파일 드래그]
                string fileName = SanitizeFileName(node.Text) + ".wav";
                string tempFilePath = Path.Combine(tempDirectoryPath, fileName);

                // 임시 경로에 WAV 파일 추출
                ExtractSingleWav(data.CachedAudio, tempFilePath, null);

                fileList.Add(tempFilePath);
            }
            else
            {
                // [CASE 2: 폴더(Bank, Event 등) 드래그]
                List<TreeNode> audioNodes = new List<TreeNode>();
                // 해당 노드 아래의 모든 오디오 노드를 찾습니다.
                FindAudioNodesRecursive(node, audioNodes);

                if (audioNodes.Count > 0)
                {
                    // 드래그한 노드 이름으로 하위 폴더 생성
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
                    // 폴더 자체를 드래그 목록에 추가합니다.
                    fileList.Add(targetFolder);
                }
            }

            return fileList;
        }

        /// <summary>
        /// 지정된 노드와 그 모든 하위 노드를 탐색하여 AudioData 타입의 노드를 찾습니다.
        /// </summary>
        /// <param name="startNode">검색을 시작할 노드</param>
        /// <param name="foundNodes">찾은 오디오 노드를 추가할 리스트</param>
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

            if (!_isClosing)
            {
                if (_studioSystem.isValid()) _studioSystem.update();
                if (_coreSystem.hasHandle()) _coreSystem.update();
                UpdatePlaybackStatus();
            }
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
            _studioSystem.unloadAll();

            try
            {
                List<string> allFiles = new List<string>();
                await Task.Run(() =>
                {
                    foreach (string path in inputPaths)
                    {
                        if (Directory.Exists(path))
                        {
                            try
                            {
                                string[] stringBanks = Directory.GetFiles(path, "*.strings.bank", SearchOption.TopDirectoryOnly);
                                foreach (string sb in stringBanks) _studioSystem.loadBankFile(sb, LOAD_BANK_FLAGS.NORMAL, out _);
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
                                    foreach (string sb in stringBanks) _studioSystem.loadBankFile(sb, LOAD_BANK_FLAGS.NORMAL, out _);
                                }
                                catch { }
                                allFiles.Add(path);
                            }
                        }
                    }
                });
                allFiles = allFiles.Distinct().ToList();
                _totalFilesToScan = allFiles.Count;
                var resultNodes = new ConcurrentBag<TreeNode>();
                await Task.Run(() =>
                {
                    Parallel.ForEach(allFiles, (file, loopState) =>
                    {
                        if (_isClosing) loopState.Stop();
                        string fileName = Path.GetFileName(file);
                        _currentProcessingFile = fileName;
                        if (fileName.Contains(".strings.bank")) { Interlocked.Increment(ref _processedFilesCount); return; }
                        TreeNode rootNode = new TreeNode(fileName, 0, 0);
                        string ext = Path.GetExtension(file).ToLower();
                        if (ext == ".bank") AnalyzeBankDeepScanOnly(file, rootNode); else if (ext == ".fsb") AnalyzeFsbFile(file, rootNode);
                        resultNodes.Add(rootNode);
                        Interlocked.Increment(ref _processedFilesCount);
                    });
                });
                if (_isClosing) return;
                List<TreeNode> sortedNodes = new List<TreeNode>(resultNodes);
                sortedNodes.Sort((a, b) => string.Compare(a.Text, b.Text));
                treeViewInfo.Nodes.AddRange(sortedNodes.ToArray());
                foreach (TreeNode n in treeViewInfo.Nodes) _originalNodes.Add(n);
                int logicCount = 0;
                foreach (TreeNode node in treeViewInfo.Nodes)
                {
                    if (_isClosing) return;
                    if (node.Tag is NodeData data && data.Type == NodeType.Bank) AnalyzeBankLogic((string)data.ExtraInfo, node);
                    logicCount++;
                    if (logicCount % 10 == 0) await Task.Delay(1);
                }
                _scanStopwatch.Stop();
                _isScanning = false;
                lblElapsedTime.Text = $"Elapsed: {_scanStopwatch.Elapsed:mm\\:ss\\.f}";
                lblStatus.Text = $"Ready. Processed {_totalFilesToScan} files.";
                progressBar.Value = 0;
            }
            catch (Exception ex)
            {
                if (!_isClosing) { _isScanning = false; _scanStopwatch.Stop(); lblStatus.Text = "Error occurred."; MessageBox.Show($"Analysis Error: {ex.Message}", "Error"); }
            }
            finally
            {
                if (!_isClosing) { treeViewInfo.EndUpdate(); SetUiState(true); }
            }
        }
        private unsafe void AnalyzeBankDeepScanOnly(string path, TreeNode root)
        {
            if (_isClosing) return;

            root.Tag = new NodeData { Type = NodeType.Bank, ExtraInfo = path };
            try
            {
                byte[] fileBytes = File.ReadAllBytes(path);
                long fileSize = fileBytes.Length;
                List<long> offsets = new List<long>();
                int magic = 0x35425346; // "FSB5"

                // 파일 전체를 한 번에 읽어 시그니처 검색 (스트리밍보다 빠름)
                fixed (byte* ptr = fileBytes)
                {
                    for (int i = 0; i <= fileSize - 4; i++)
                    {
                        if (*(int*)(ptr + i) == magic)
                        {
                            offsets.Add(i);
                            i += 32; // 다음 검색 위치로 점프
                        }
                    }
                }

                // FSB 청크가 하나라도 있을 경우에만 분석 진행
                if (offsets.Count > 0)
                {
                    var fsbChunks = new List<(long offset, string name, int numSubSounds)>();

                    // 발견된 모든 FSB 청크의 정보를 먼저 수집
                    foreach (long offset in offsets)
                    {
                        if (_isClosing) return;
                        int numSubSounds = 0;
                        string fsbName = "";
                        lock (_coreSystemLock)
                        {
                            CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)offset, length = (uint)(fileSize - offset) };
                            if (_coreSystem.createSound(path, MODE.OPENONLY, ref ex, out Sound tempSound) == RESULT.OK)
                            {
                                tempSound.getNumSubSounds(out numSubSounds);
                                tempSound.getName(out fsbName, 256);
                                tempSound.release();
                            }
                        }
                        fsbChunks.Add((offset, fsbName, numSubSounds));
                    }

                    if (fsbChunks.Count == 1 && fsbChunks[0].numSubSounds > 1)
                    {
                        // 중간 폴더 노드를 만들지 않고, 바로 root(Bank) 노드에 오디오 파일들을 추가
                        lock (_coreSystemLock)
                        {
                            ParseFsbHeader(_coreSystem, path, fsbChunks[0].offset, fileSize - fsbChunks[0].offset, root);
                        }
                    }
                    else // 그 외의 경우 (청크가 여러 개이거나, 사운드가 하나뿐인 청크 등)
                    {
                        int chunkIdx = 1;
                        foreach (var chunk in fsbChunks)
                        {
                            if (_isClosing) return;

                            // 사운드가 하나 이하면 바로 root에 추가
                            if (chunk.numSubSounds <= 1)
                            {
                                lock (_coreSystemLock)
                                {
                                    ParseFsbHeader(_coreSystem, path, chunk.offset, fileSize - chunk.offset, root);
                                }
                            }
                            else // 사운드가 여러 개면 폴더 노드를 만들고 그 안에 추가
                            {
                                string nodeText = (string.IsNullOrEmpty(chunk.name) || chunk.name.Equals(root.Text, StringComparison.OrdinalIgnoreCase))
                                                    ? $"{Path.GetFileNameWithoutExtension(root.Text)}_{chunkIdx++}"
                                                    : chunk.name;

                                TreeNode fsbFolderNode = new TreeNode(nodeText, 1, 1) { ForeColor = Color.DarkSlateGray };
                                root.Nodes.Add(fsbFolderNode);
                                lock (_coreSystemLock)
                                {
                                    ParseFsbHeader(_coreSystem, path, chunk.offset, fileSize - chunk.offset, fsbFolderNode);
                                }
                            }
                        }
                    }
                }
            }
            catch { /* 파일 읽기 또는 분석 중 오류 발생 시 무시 */ }
        }

        private void ParseFsbHeader(FMOD.System system, string path, long offset, long length, TreeNode parent)
        {
            if (_isClosing) return;
            CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)offset, length = (uint)length };
            if (system.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM | MODE.IGNORETAGS, ref ex, out Sound sound) == RESULT.OK)
            {
                sound.getNumSubSounds(out int numSub);
                for (int i = 0; i < numSub; i++)
                {
                    if (_isClosing) { sound.release(); return; }
                    sound.getSubSound(i, out Sound sub);
                    AudioInfo info = GetAudioInfo(sub, i, path, offset);
                    string displayName = string.IsNullOrEmpty(info.Name) ? $"Asset #{i}" : info.Name;
                    TreeNode node = new TreeNode(displayName, 6, 6) { Tag = new NodeData { Type = NodeType.AudioData, CachedAudio = info } };
                    parent.Nodes.Add(node);
                }
                sound.release();
            }
        }
        private void AnalyzeBankLogic(string path, TreeNode root)
        {
            if (_isClosing) return;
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
                        string name = string.IsNullOrEmpty(p) ? GuidStr(id) : p;
                        TreeNode node = new TreeNode(name, 2, 2) { Tag = new NodeData { Type = NodeType.Event, Data = evt } };
                        evtGroup.Nodes.Add(node);
                    }
                }
            }
        }
        private void AnalyzeFsbFile(string path, TreeNode root) { lock (_coreSystemLock) ParseFsbHeader(_coreSystem, path, 0, 0, root); }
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
        private void txtSearch_TextChanged(object sender, EventArgs e)
        {
            string query = txtSearch.Text.ToLower();
            treeViewInfo.BeginUpdate();
            treeViewInfo.Nodes.Clear();
            if (string.IsNullOrWhiteSpace(query))
            {
                foreach (var n in _originalNodes) treeViewInfo.Nodes.Add(n);
            }
            else
            {
                foreach (var node in _originalNodes)
                {
                    TreeNode clone = CloneNodeIfMatch(node, query);
                    if (clone != null) { treeViewInfo.Nodes.Add(clone); clone.ExpandAll(); }
                }
            }
            treeViewInfo.EndUpdate();
        }
        private TreeNode CloneNodeIfMatch(TreeNode node, string query)
        {
            TreeNode newNode = (TreeNode)node.Clone();
            newNode.Nodes.Clear();
            bool matched = node.Text.ToLower().Contains(query);
            bool childMatched = false;
            foreach (TreeNode child in node.Nodes)
            {
                TreeNode childClone = CloneNodeIfMatch(child, query);
                if (childClone != null) { newNode.Nodes.Add(childClone); childMatched = true; }
            }
            return (matched || childMatched) ? newNode : null;
        }

        // --- CSV Export Logic ---
        private void ExportToCsv()
        {
            if (treeViewInfo.Nodes.Count == 0) { MessageBox.Show("No data to export.", "Export", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            SaveFileDialog sfd = new SaveFileDialog { Filter = "CSV File|*.csv", FileName = "fmod_analysis_export.csv", Title = "Save Analysis to CSV", OverwritePrompt = true };
            if (sfd.ShowDialog() == DialogResult.OK)
            {
                try
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("NodeType,FullPath,Name,DurationMs,SubSoundIndex,EncodingType,ContainerFormat,Channels,Bits,IsLooping,LoopStartMs,LoopEndMs,GUID,Is3D,IsOneShot,Parameters,FileOffset,LoadingState,SourceFile");

                    ExportNodesRecursive(treeViewInfo.Nodes, sb, "");
                    File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
                    MessageBox.Show("Export Complete!", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (IOException ioEx) { MessageBox.Show($"Export Failed. The file may be open in another program.\n\nDetails: {ioEx.Message}", "File In Use", MessageBoxButtons.OK, MessageBoxIcon.Error); }
                catch (Exception ex) { MessageBox.Show($"An unexpected error occurred during export: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error); }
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
                    else if (data.Type == NodeType.Bank && data.Data is Bank bank)
                    {
                        bank.getID(out GUID id);
                        guid = GuidStr(id);
                        bank.getLoadingState(out LOADING_STATE ls);
                        loadingState = ls.ToString();
                        sourceFile = data.ExtraInfo;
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
            if (treeViewInfo.Nodes.Count == 0) { MessageBox.Show("No files loaded.", "Extract"); return; }
            int totalToExtract = CountAudioNodes(treeViewInfo.Nodes, onlyChecked);
            if (totalToExtract == 0) { string msg = onlyChecked ? "No items checked for extraction." : "No audio items found."; MessageBox.Show(msg, "Info"); return; }
            FolderBrowserDialog fbd = new FolderBrowserDialog { Description = "Select a folder to save extracted WAV files." };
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
                MessageBox.Show($"Extracted {_processedFilesCount} files.", "Success");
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
                if (!(node.Tag is NodeData data && data.Type == NodeType.AudioData) && !node.Text.StartsWith("FSB Chunk") && node.Text != "Embedded Audio Packs")
                    nextPath = Path.Combine(currentPath, SanitizeFileName(node.Text));
                if (node.Tag is NodeData nodeData && nodeData.Type == NodeType.AudioData && (!onlyChecked || node.Checked))
                {
                    _currentProcessingFile = node.Text;
                    if (!Directory.Exists(nextPath)) { Directory.CreateDirectory(nextPath); WriteLog(logger, "INFO", "Directory", $"Created: {nextPath}"); }
                    string fileName = SanitizeFileName(node.Text);
                    if (!fileName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) fileName += ".wav";
                    string wavPath = Path.Combine(nextPath, fileName);
                    ExtractSingleWav(nodeData.CachedAudio, wavPath, logger);
                    Interlocked.Increment(ref _processedFilesCount);
                }
                if (node.Nodes.Count > 0) ExtractNodesToWavRecursive(node.Nodes, nextPath, logger, onlyChecked);
            }
        }
        private void ExtractSingleWav(AudioInfo info, string outPath, StreamWriter logger)
        {
            Sound sound = new Sound(), subSound = new Sound();
            string funcName = "ExtractWav";
            WriteLog(logger, "INFO", funcName, $"Processing: {info.Name}");
            try
            {
                CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };
                RESULT res = _coreSystem.createSound(info.SourcePath, MODE.DEFAULT | MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS | MODE.ACCURATETIME, ref ex, out sound);
                if (res != RESULT.OK) { WriteLog(logger, "ERROR", funcName, $"CreateStream Failed: {res}"); return; }
                sound.getSubSound(info.Index, out subSound);
                subSound.getFormat(out SOUND_TYPE type, out SOUND_FORMAT format, out int channels, out int bits);
                subSound.getDefaults(out float rate, out int priority);
                subSound.getLength(out uint soundLengthBytes, TIMEUNIT.PCMBYTES);
                if (bits == 0) bits = 16; int sampleRate = (int)(rate > 0 ? rate : 44100);
                WriteLog(logger, "INFO", funcName, $"Fmt: {format}, Ch: {channels}, Hz: {sampleRate}, Bit: {bits}, Len: {soundLengthBytes}");
                using (FileStream fs = new FileStream(outPath, FileMode.Create)) using (BinaryWriter bw = new BinaryWriter(fs))
                {
                    WriteWavHeader(bw, (int)soundLengthBytes, sampleRate, channels, bits, (format == SOUND_FORMAT.PCMFLOAT));
                    subSound.seekData(0);
                    byte[] buffer = new byte[4096];
                    uint totalBytesRead = 0;
                    while (totalBytesRead < soundLengthBytes && !_isClosing)
                    {
                        res = subSound.readData(buffer, out uint bytesRead);
                        if (res == RESULT.OK && bytesRead > 0) { bw.Write(buffer, 0, (int)bytesRead); totalBytesRead += bytesRead; }
                        else { if (res != RESULT.OK) WriteLog(logger, "ERROR", funcName, $"ReadData Failed: {res}"); break; }
                    }
                    WriteLog(logger, "INFO", funcName, "Saved OK.");
                }
                subSound.release();
                sound.release();
            }
            catch (Exception ex) { WriteLog(logger, "ERROR", funcName, $"Exception: {ex.Message}"); }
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

            if (_currentSelection != null)
            {
                listViewDetails.BeginUpdate();
                switch (_currentSelection.Type)
                {
                    case NodeType.Bank: ShowBankDetails((Bank)_currentSelection.Data, _currentSelection.ExtraInfo); break;
                    case NodeType.Event: ShowEventDetails((EventDescription)_currentSelection.Data); break;
                    case NodeType.AudioData: ShowAudioDetails(_currentSelection.CachedAudio); break;
                    case NodeType.Bus: ShowBusDetails((Bus)_currentSelection.Data); break;
                }
                listViewDetails.AutoResizeColumns(ColumnHeaderAutoResizeStyle.HeaderSize);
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
        private void treeViewInfo_NodeMouseDoubleClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            PlaySelection();
        }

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
                    CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };

                    MODE createMode = MODE.DEFAULT | MODE.CREATESTREAM | MODE.IGNORETAGS;
                    if (_coreSystem.createStream(info.SourcePath, createMode, ref ex, out _loadedSound) == RESULT.OK)
                    {
                        _loadedSound.getSubSound(info.Index, out Sound sub);

                        _coreSystem.playSound(sub, new ChannelGroup(IntPtr.Zero), false, out _currentChannel);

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
                    evt.getLength(out int len);
                    _currentTotalLengthMs = (uint)len;
                    evt.createInstance(out _currentEvent);
                    _currentEvent.setVolume(vol);
                    _currentEvent.start();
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

            if (!this.IsDisposed && this.InvokeRequired)
            {
                this.Invoke((MethodInvoker)delegate {
                    TimeSpan totalDuration = TimeSpan.FromMilliseconds(_currentTotalLengthMs);
                    lblTime.Text = $"00:00.000 / {totalDuration:mm\\:ss\\.fff}";
                    trackSeek.Value = 0;
                    btnPlay.Text = "Play (▶)";
                });
            }
            else if (!this.IsDisposed)
            {
                TimeSpan totalDuration = TimeSpan.FromMilliseconds(_currentTotalLengthMs);
                lblTime.Text = $"00:00.000 / {totalDuration:mm\\:ss\\.fff}";
                trackSeek.Value = 0;
                btnPlay.Text = "Play (▶)";
            }
        }

        private void TogglePause()
        {
            bool isCurrentlyPlaying = false;
            bool isCurrentlyPaused = false;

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
        private void AddItem(string group, string prop, string val)
        {
            ListViewGroup g = listViewDetails.Groups.Cast<ListViewGroup>().FirstOrDefault(lg => lg.Header == group) ?? new ListViewGroup(group);
            if (!listViewDetails.Groups.Contains(g)) listViewDetails.Groups.Add(g);
            listViewDetails.Items.Add(new ListViewItem(new[] { group, prop, val }) { Group = g });
        }
        private void ShowAudioDetails(AudioInfo info)
        {
            AddItem("File Info", "Name", info.Name); AddItem("File Info", "SubSound Index", info.Index.ToString());
            AddItem("Format", "Encoding", info.Type.ToString()); AddItem("Format", "Container", info.Format.ToString()); AddItem("Format", "Channels", info.Channels.ToString());
            AddItem("Time", "Duration", $"{info.LengthMs} ms");
            AddItem("Loop", "Default Loop", ((info.Mode & MODE.LOOP_NORMAL) != 0).ToString());
            if (info.LoopStart > 0 || info.LoopEnd > 0) AddItem("Loop", "Range", $"{info.LoopStart}-{info.LoopEnd} ms");
        }
        private void ShowBankDetails(Bank bank, string path) { bank.getID(out GUID id); bank.getLoadingState(out LOADING_STATE ls); AddItem("Bank Info", "Path", path); AddItem("Bank Info", "GUID", GuidStr(id)); AddItem("Bank Info", "State", ls.ToString()); }
        private void ShowEventDetails(EventDescription evt)
        {
            evt.getID(out GUID id); evt.is3D(out bool is3d); evt.isOneshot(out bool oneshot); evt.getLength(out int len);
            AddItem("Event", "GUID", GuidStr(id)); AddItem("Event", "3D", is3d.ToString()); AddItem("Event", "OneShot", oneshot.ToString()); AddItem("Event", "Length", $"{len} ms");
            evt.getParameterDescriptionCount(out int pc);
            for (int i = 0; i < pc; i++) { evt.getParameterDescriptionByIndex(i, out PARAMETER_DESCRIPTION d); AddItem("Parameter", (string)d.name, $"Range: {d.minimum}~{d.maximum}"); }
        }
        private void ShowBusDetails(Bus bus) { bus.getID(out GUID id); bus.getVolume(out float vol); AddItem("Bus", "Volume", vol.ToString()); }

        // --- Form Closing and Keyboard Shortcuts ---
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _isClosing = true;
            _uiTimer?.Stop();
            StopAudio();
            base.OnFormClosing(e);
            Process.GetCurrentProcess().Kill();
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
                bool forceLoop = chkLoop.Checked;
                _currentChannel.setMode(forceLoop ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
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
                await Task.Run(() => ExtractSingleWav(nodeData.CachedAudio, sfd.FileName, null));
                lblStatus.Text = "Extraction Complete.";
                SetUiState(true);
            }
        }
    }
}