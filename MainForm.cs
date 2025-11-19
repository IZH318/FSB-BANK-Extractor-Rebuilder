using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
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

        // 분석 상태 및 종료 플래그
        private Stopwatch _scanStopwatch = new Stopwatch();
        private volatile bool _isScanning = false;
        private volatile bool _isClosing = false;
        private int _totalFilesToScan = 0;
        private int _processedFilesCount = 0;
        private string _currentProcessingFile = "";

        // 탐색 바 제어용 플래그
        private bool _isDraggingSeek = false;

        // 트리 노드 원본 보관용 (검색 기능)
        private List<TreeNode> _originalNodes = new List<TreeNode>();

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

            // UI 타이머 시작 (30ms)
            _uiTimer = new System.Windows.Forms.Timer { Interval = 30 };
            _uiTimer.Tick += UiTimer_Tick;
            _uiTimer.Start();

            this.AllowDrop = true;
            this.DragEnter += (s, e) => e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            this.DragDrop += MainForm_DragDropAsync;

            // 탐색 바 초기 설정
            trackSeek.Minimum = 0;
            trackSeek.Maximum = 1000; // 0.1% 단위 정밀도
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

        private async void openFileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            OpenFileDialog ofd = new OpenFileDialog { Filter = "FMOD Files|*.bank;*.fsb" };
            if (ofd.ShowDialog() == DialogResult.OK) await LoadContextAsync(ofd.FileName, false);
        }

        private async void openFolderToolStripMenuItem_Click(object sender, EventArgs e)
        {
            FolderBrowserDialog fbd = new FolderBrowserDialog();
            if (fbd.ShowDialog() == DialogResult.OK) await LoadContextAsync(fbd.SelectedPath, true);
        }

        private async void MainForm_DragDropAsync(object sender, DragEventArgs e)
        {
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
            if (files.Length > 0) await LoadContextAsync(files[0], Directory.Exists(files[0]));
        }

        // --- UI Timer Tick ---
        private void UiTimer_Tick(object sender, EventArgs e)
        {
            if (_isClosing) return;

            if (_isScanning)
            {
                TimeSpan ts = _scanStopwatch.Elapsed;
                lblElapsedTime.Text = $"Elapsed: {ts.Minutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds / 10:D2}";

                lblStatus.Text = $"Scanning... [{_processedFilesCount}/{_totalFilesToScan}] {_currentProcessingFile}";
                if (_totalFilesToScan > 0)
                {
                    int progress = (int)((float)_processedFilesCount / _totalFilesToScan * 100);
                    if (progress > 100) progress = 100;
                    progressBar.Value = progress;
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
                _currentChannel.getPosition(out currentPos, TIMEUNIT.MS);
            }
            else if (_currentEvent.isValid())
            {
                _currentEvent.getPlaybackState(out PLAYBACK_STATE state);
                playing = (state != PLAYBACK_STATE.STOPPED);
                _currentEvent.getTimelinePosition(out int pos);
                currentPos = (uint)pos;
            }

            if (_isPlaying != playing)
            {
                _isPlaying = playing;
                btnPlay.Text = _isPlaying ? "Pause (||)" : "Play (▶)";
            }

            if (playing || _currentTotalLengthMs > 0)
            {
                TimeSpan cur = TimeSpan.FromMilliseconds(currentPos);
                TimeSpan tot = TimeSpan.FromMilliseconds(_currentTotalLengthMs);
                lblTime.Text = $"{cur:mm\\:ss\\.fff} / {tot:mm\\:ss\\.fff}";

                if (!_isDraggingSeek && _currentTotalLengthMs > 0)
                {
                    int newValue = (int)((float)currentPos / _currentTotalLengthMs * 1000);
                    if (newValue > 1000) newValue = 1000;
                    trackSeek.Value = newValue;
                }
            }
            else
            {
                lblTime.Text = "00:00.000 / 00:00.000";
                if (!_isDraggingSeek) trackSeek.Value = 0;
            }
        }

        // --- Core Logic ---
        private async Task LoadContextAsync(string path, bool isFolder)
        {
            StopAudio();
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
                string dir = isFolder ? path : Path.GetDirectoryName(path);

                try
                {
                    string[] stringBanks = Directory.GetFiles(dir, "*.strings.bank", SearchOption.TopDirectoryOnly);
                    foreach (string sb in stringBanks) _studioSystem.loadBankFile(sb, FMOD.Studio.LOAD_BANK_FLAGS.NORMAL, out _);
                }
                catch { }

                List<string> files = new List<string>();
                if (isFolder)
                {
                    try
                    {
                        files.AddRange(Directory.GetFiles(dir, "*.bank"));
                        files.AddRange(Directory.GetFiles(dir, "*.fsb"));
                    }
                    catch { }
                }
                else files.Add(path);

                _totalFilesToScan = files.Count;

                var resultNodes = new ConcurrentBag<TreeNode>();

                await Task.Run(() =>
                {
                    Parallel.ForEach(files, (file, loopState) =>
                    {
                        if (_isClosing) loopState.Stop();

                        string fileName = Path.GetFileName(file);
                        _currentProcessingFile = fileName;

                        if (fileName.Contains(".strings.bank"))
                        {
                            Interlocked.Increment(ref _processedFilesCount);
                            return;
                        }

                        TreeNode rootNode = new TreeNode(fileName, 0, 0);
                        string ext = Path.GetExtension(file).ToLower();

                        if (ext == ".bank") AnalyzeBankDeepScanOnly(file, rootNode);
                        else if (ext == ".fsb") AnalyzeFsbFile(file, rootNode);

                        resultNodes.Add(rootNode);
                        Interlocked.Increment(ref _processedFilesCount);
                    });
                });

                if (_isClosing) return;

                _currentProcessingFile = "Building Tree...";
                List<TreeNode> sortedNodes = new List<TreeNode>(resultNodes);
                sortedNodes.Sort((a, b) => string.Compare(a.Text, b.Text));
                treeViewInfo.Nodes.AddRange(sortedNodes.ToArray());

                foreach (TreeNode n in treeViewInfo.Nodes) _originalNodes.Add(n);

                _currentProcessingFile = "Linking Logic...";
                int logicCount = 0;
                foreach (TreeNode node in treeViewInfo.Nodes)
                {
                    if (_isClosing) return;

                    if (node.Tag is NodeData data && data.Type == NodeType.Bank)
                    {
                        AnalyzeBankLogic((string)data.ExtraInfo, node);
                    }
                    logicCount++;
                    if (logicCount % 10 == 0) await Task.Delay(1);
                }

                _scanStopwatch.Stop();
                _isScanning = false;

                TimeSpan finalTs = _scanStopwatch.Elapsed;
                lblElapsedTime.Text = $"Elapsed: {finalTs.Minutes:D2}:{finalTs.Seconds:D2}.{finalTs.Milliseconds / 10:D2}";

                lblStatus.Text = $"Ready. Processed {_totalFilesToScan} files.";
                progressBar.Value = 0;
            }
            catch (Exception ex)
            {
                if (!_isClosing)
                {
                    _isScanning = false;
                    _scanStopwatch.Stop();
                    lblStatus.Text = "Error occurred.";
                    MessageBox.Show($"Analysis Error: {ex.Message}", "Error");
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

        private unsafe void AnalyzeBankDeepScanOnly(string path, TreeNode root)
        {
            if (_isClosing) return;

            root.Tag = new NodeData { Type = NodeType.Bank, ExtraInfo = path };
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.SequentialScan))
                {
                    long fileSize = fs.Length;
                    int bufferSize = 4 * 1024 * 1024;
                    byte[] buffer = new byte[bufferSize];
                    List<long> offsets = new List<long>();
                    int magic = 0x35425346;
                    long position = 0;
                    int bytesRead = 0;

                    fixed (byte* ptr = buffer)
                    {
                        while ((bytesRead = fs.Read(buffer, 0, bufferSize)) > 0)
                        {
                            if (_isClosing) return;

                            int loopCount = bytesRead - 4;
                            for (int i = 0; i <= loopCount; i++)
                            {
                                if (*(int*)(ptr + i) == magic)
                                {
                                    offsets.Add(position + i);
                                    i += 32;
                                }
                            }
                            position += bytesRead;
                            if (position < fileSize)
                            {
                                long seekPos = position - 3;
                                if (seekPos > 0)
                                {
                                    fs.Position = seekPos;
                                    position = seekPos;
                                }
                            }
                        }
                    }

                    if (offsets.Count > 0)
                    {
                        TreeNode audioGroup = new TreeNode($"Embedded Audio Packs ({offsets.Count})", 1, 1);
                        audioGroup.ForeColor = Color.Blue;
                        root.Nodes.Add(audioGroup);

                        int chunkIdx = 0;
                        foreach (long offset in offsets)
                        {
                            if (_isClosing) return;
                            TreeNode chunkNode = (offsets.Count > 1) ? new TreeNode($"FSB Chunk #{chunkIdx++} (Offset: {offset})") : audioGroup;
                            if (offsets.Count > 1) audioGroup.Nodes.Add(chunkNode);

                            lock (_coreSystemLock)
                            {
                                ParseFsbHeader(_coreSystem, path, offset, fileSize - offset, chunkNode);
                            }
                        }
                    }
                }
            }
            catch { }
        }

        private void ParseFsbHeader(FMOD.System system, string path, long offset, long length, TreeNode parent)
        {
            if (_isClosing) return;

            FMOD.CREATESOUNDEXINFO ex = new FMOD.CREATESOUNDEXINFO();
            ex.cbsize = Marshal.SizeOf(typeof(FMOD.CREATESOUNDEXINFO));
            ex.fileoffset = (uint)offset;
            ex.length = (uint)length;

            FMOD.Sound sound;
            RESULT res = system.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM | MODE.IGNORETAGS, ref ex, out sound);

            if (res == RESULT.OK)
            {
                sound.getNumSubSounds(out int numSub);
                for (int i = 0; i < numSub; i++)
                {
                    if (_isClosing) { sound.release(); return; }
                    sound.getSubSound(i, out FMOD.Sound sub);
                    AudioInfo info = GetAudioInfo(sub, i, path, offset);
                    string displayName = string.IsNullOrEmpty(info.Name) ? $"Asset #{i}" : info.Name;

                    TreeNode node = new TreeNode(displayName, 6, 6);
                    node.Tag = new NodeData { Type = NodeType.AudioData, CachedAudio = info };
                    parent.Nodes.Add(node);
                }
                sound.release();
            }
        }

        private void AnalyzeBankLogic(string path, TreeNode root)
        {
            if (_isClosing) return;

            FMOD.Studio.Bank bank;
            RESULT res = _studioSystem.loadBankFile(path, FMOD.Studio.LOAD_BANK_FLAGS.NORMAL, out bank);
            if (res == RESULT.ERR_EVENT_ALREADY_LOADED)
            {
                _studioSystem.getBankList(out FMOD.Studio.Bank[] loaded);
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

                    FMOD.Studio.EventDescription[] events = new FMOD.Studio.EventDescription[evtCount];
                    bank.getEventList(out events);
                    foreach (var evt in events)
                    {
                        if (_isClosing) return;
                        evt.getPath(out string p); evt.getID(out FMOD.GUID id);
                        string name = string.IsNullOrEmpty(p) ? GuidStr(id) : p;
                        TreeNode node = new TreeNode(name, 2, 2);
                        node.Tag = new NodeData { Type = NodeType.Event, Data = evt };
                        evtGroup.Nodes.Add(node);
                    }
                }
            }
        }

        private void AnalyzeFsbFile(string path, TreeNode root)
        {
            lock (_coreSystemLock)
            {
                ParseFsbHeader(_coreSystem, path, 0, 0, root);
            }
        }

        private static AudioInfo GetAudioInfo(FMOD.Sound sub, int index, string path, long offset)
        {
            AudioInfo info = new AudioInfo();
            info.Index = index;
            info.SourcePath = path;
            info.FileOffset = offset;
            sub.getName(out info.Name, 256);
            sub.getLength(out info.LengthMs, TIMEUNIT.MS);
            sub.getLength(out info.LengthPcm, TIMEUNIT.PCM);
            sub.getFormat(out info.Type, out info.Format, out info.Channels, out info.Bits);
            sub.getLoopPoints(out info.LoopStart, TIMEUNIT.MS, out info.LoopEnd, TIMEUNIT.MS);
            sub.getMode(out info.Mode);
            return info;
        }
        private string GuidStr(FMOD.GUID g) => $"{g.Data1:X8}-{g.Data2:X4}-{g.Data3:X4}-{g.Data4:X8}";

        // --- UI Event Handlers ---
        private void btnPlay_Click(object sender, EventArgs e) => TogglePause();
        private void btnStop_Click(object sender, EventArgs e) => StopAudio();
        private void trackVol_Scroll(object sender, EventArgs e)
        {
            lblVol.Text = $"Volume: {trackVol.Value}%";
            SetVolume(trackVol.Value / 100.0f);
        }
        private void exitToolStripMenuItem_Click(object sender, EventArgs e) => Close();

        // --- Seek Bar Handlers ---
        private void trackSeek_MouseDown(object sender, MouseEventArgs e)
        {
            _isDraggingSeek = true;
        }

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

        // --- Search Handler ---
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
                    if (clone != null)
                    {
                        treeViewInfo.Nodes.Add(clone);
                        clone.ExpandAll();
                    }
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
                if (childClone != null)
                {
                    newNode.Nodes.Add(childClone);
                    childMatched = true;
                }
            }

            if (matched || childMatched) return newNode;
            return null;
        }

        // --- Export Handler (Fixed Logic) ---
        private void btnExport_Click(object sender, EventArgs e)
        {
            if (treeViewInfo.Nodes.Count == 0)
            {
                MessageBox.Show("No data to export.", "Export");
                return;
            }

            SaveFileDialog sfd = new SaveFileDialog { Filter = "CSV File|*.csv", FileName = "fmod_analysis.csv" };
            if (sfd.ShowDialog() == DialogResult.OK)
            {
                try
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("Type,Name,Duration (ms),Format,Channels,Loop,Extra Info");

                    ExportNodesRecursive(treeViewInfo.Nodes, sb);

                    File.WriteAllText(sfd.FileName, sb.ToString(), Encoding.UTF8);
                    MessageBox.Show("Export Complete!", "Success");
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Export Failed: {ex.Message}", "Error");
                }
            }
        }

        private void ExportNodesRecursive(TreeNodeCollection nodes, StringBuilder sb)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.Tag is NodeData data)
                {
                    string type = data.Type.ToString();
                    string name = node.Text.Replace(",", " "); // CSV Safe
                    string duration = "";
                    string format = "";
                    string channels = "";
                    string loop = "";
                    string extraInfo = "";

                    if (data.Type == NodeType.AudioData)
                    {
                        var info = data.CachedAudio;
                        duration = info.LengthMs.ToString();
                        format = $"{info.Type} ({info.Format})";
                        channels = info.Channels.ToString();
                        loop = (info.Mode & MODE.LOOP_NORMAL) != 0 ? "Yes" : "No";
                        extraInfo = $"Index: {info.Index} | Offset: {info.FileOffset}";
                    }
                    else if (data.Type == NodeType.Event && data.Data is FMOD.Studio.EventDescription evt)
                    {
                        evt.getLength(out int l);
                        duration = l.ToString();
                        evt.getID(out FMOD.GUID id);
                        evt.is3D(out bool is3d);
                        extraInfo = $"GUID: {GuidStr(id)} | 3D: {is3d}";
                    }
                    else if (data.Type == NodeType.Bank)
                    {
                        extraInfo = data.ExtraInfo.Replace(",", " ");
                    }

                    sb.AppendLine($"{type},{name},{duration},{format},{channels},{loop},{extraInfo}");
                }
                if (node.Nodes.Count > 0) ExportNodesRecursive(node.Nodes, sb);
            }
        }

        private void treeViewInfo_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (_isClosing) return;
            listViewDetails.Items.Clear();
            listViewDetails.Groups.Clear();

            _currentSelection = e.Node.Tag as NodeData;
            if (_currentSelection != null)
            {
                listViewDetails.BeginUpdate();
                switch (_currentSelection.Type)
                {
                    case NodeType.Bank: ShowBankDetails((FMOD.Studio.Bank)_currentSelection.Data, _currentSelection.ExtraInfo); break;
                    case NodeType.Event: ShowEventDetails((FMOD.Studio.EventDescription)_currentSelection.Data); break;
                    case NodeType.AudioData: ShowAudioDetails(_currentSelection.CachedAudio); break;
                    case NodeType.Bus: ShowBusDetails((FMOD.Studio.Bus)_currentSelection.Data); break;
                }
                listViewDetails.AutoResizeColumns(ColumnHeaderAutoResizeStyle.HeaderSize);
                listViewDetails.EndUpdate();

                if (chkAutoPlay.Checked && (_currentSelection.Type == NodeType.AudioData || _currentSelection.Type == NodeType.Event))
                    PlaySelection();
            }
        }
        private void treeViewInfo_NodeMouseDoubleClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            if (!chkAutoPlay.Checked && _currentSelection != null) PlaySelection();
        }

        private void PlaySelection()
        {
            if (_currentSelection == null || _isClosing) return;
            StopAudio();
            try
            {
                float vol = trackVol.Value / 100.0f;
                _currentTotalLengthMs = 0;
                bool forceLoop = chkLoop.Checked;

                if (_currentSelection.Type == NodeType.AudioData)
                {
                    AudioInfo info = _currentSelection.CachedAudio;
                    _currentTotalLengthMs = info.LengthMs;
                    FMOD.CREATESOUNDEXINFO ex = new FMOD.CREATESOUNDEXINFO();
                    ex.cbsize = Marshal.SizeOf(typeof(FMOD.CREATESOUNDEXINFO));
                    ex.fileoffset = (uint)info.FileOffset;

                    MODE mode = MODE.DEFAULT | MODE.CREATESTREAM | MODE.IGNORETAGS;
                    if (forceLoop) mode |= MODE.LOOP_NORMAL;
                    else mode |= MODE.LOOP_OFF;

                    RESULT res = _coreSystem.createStream(info.SourcePath, mode, ref ex, out _loadedSound);
                    if (res == RESULT.OK)
                    {
                        _loadedSound.getSubSound(info.Index, out FMOD.Sound sub);
                        sub.setMode(forceLoop ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
                        _coreSystem.playSound(sub, new ChannelGroup(IntPtr.Zero), false, out _currentChannel);
                        _currentChannel.setVolume(vol);
                    }
                }
                else if (_currentSelection.Type == NodeType.Event)
                {
                    FMOD.Studio.EventDescription evt = (FMOD.Studio.EventDescription)_currentSelection.Data;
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
            if (_currentChannel.hasHandle()) { _currentChannel.stop(); _currentChannel.clearHandle(); }
            if (_currentEvent.isValid()) { _currentEvent.stop(FMOD.Studio.STOP_MODE.IMMEDIATE); _currentEvent.release(); _currentEvent.clearHandle(); }
            if (_loadedSound.hasHandle()) { _loadedSound.release(); _loadedSound.clearHandle(); }
            _isPlaying = false;
            _currentTotalLengthMs = 0;
            lblTime.Text = "00:00.000 / 00:00.000";
            trackSeek.Value = 0;
            btnPlay.Text = "Play (▶)";
        }

        private void TogglePause()
        {
            if (_isPlaying)
            {
                if (_currentChannel.hasHandle()) _currentChannel.setPaused(true);
                if (_currentEvent.isValid()) _currentEvent.setPaused(true);
                _isPlaying = false;
                btnPlay.Text = "Resume (▶)";
            }
            else
            {
                bool isPaused = false;
                if (_currentChannel.hasHandle()) _currentChannel.getPaused(out isPaused);
                else if (_currentEvent.isValid()) _currentEvent.getPaused(out isPaused);
                if (isPaused)
                {
                    if (_currentChannel.hasHandle()) _currentChannel.setPaused(false);
                    if (_currentEvent.isValid()) _currentEvent.setPaused(false);
                }
                else PlaySelection();
            }
        }
        private void SetVolume(float volume)
        {
            if (_currentChannel.hasHandle()) _currentChannel.setVolume(volume);
            if (_currentEvent.isValid()) _currentEvent.setVolume(volume);
        }

        // --- Details Helpers ---
        private void AddItem(string group, string prop, string val)
        {
            ListViewGroup g = null;
            foreach (ListViewGroup lg in listViewDetails.Groups) if (lg.Header == group) { g = lg; break; }
            if (g == null) { g = new ListViewGroup(group); listViewDetails.Groups.Add(g); }
            var item = new ListViewItem(new[] { group, prop, val });
            item.Group = g;
            listViewDetails.Items.Add(item);
        }
        private void ShowAudioDetails(AudioInfo info)
        {
            AddItem("File Info", "Name", info.Name);
            AddItem("File Info", "SubSound Index", info.Index.ToString());
            AddItem("Format", "Encoding", info.Type.ToString());
            AddItem("Format", "Container", info.Format.ToString());
            AddItem("Format", "Channels", info.Channels.ToString());
            AddItem("Time", "Duration", $"{info.LengthMs} ms");
            bool looping = (info.Mode & MODE.LOOP_NORMAL) != 0;
            AddItem("Loop", "Default Loop", looping.ToString());
            if (info.LoopStart > 0 || info.LoopEnd > 0) AddItem("Loop", "Range", $"{info.LoopStart}-{info.LoopEnd} ms");
        }
        private void ShowBankDetails(FMOD.Studio.Bank bank, string path)
        {
            bank.getID(out FMOD.GUID id);
            bank.getLoadingState(out LOADING_STATE ls);
            AddItem("Bank Info", "Path", path);
            AddItem("Bank Info", "GUID", GuidStr(id));
            AddItem("Bank Info", "State", ls.ToString());
        }
        private void ShowEventDetails(FMOD.Studio.EventDescription evt)
        {
            evt.getID(out FMOD.GUID id);
            evt.is3D(out bool is3d);
            evt.isOneshot(out bool oneshot);
            evt.getLength(out int len);
            AddItem("Event", "GUID", GuidStr(id));
            AddItem("Event", "3D", is3d.ToString());
            AddItem("Event", "OneShot", oneshot.ToString());
            AddItem("Event", "Length", $"{len} ms");
            evt.getParameterDescriptionCount(out int pc);
            for (int i = 0; i < pc; i++)
            {
                evt.getParameterDescriptionByIndex(i, out PARAMETER_DESCRIPTION d);
                AddItem("Parameter", (string)d.name, $"Range: {d.minimum}~{d.maximum}");
            }
        }
        private void ShowBusDetails(FMOD.Studio.Bus bus)
        {
            bus.getID(out FMOD.GUID id);
            bus.getVolume(out float vol);
            AddItem("Bus", "Volume", vol.ToString());
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _isClosing = true;
            if (_uiTimer != null) _uiTimer.Stop();
            StopAudio();
            base.OnFormClosing(e);
            System.Diagnostics.Process.GetCurrentProcess().Kill();
        }
    }
}