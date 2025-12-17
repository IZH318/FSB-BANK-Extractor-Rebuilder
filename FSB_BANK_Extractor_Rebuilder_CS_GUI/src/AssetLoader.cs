/*
* @file AssetLoader.cs
* @brief Handles the loading, parsing, and analysis of FMOD .bank and .fsb files.
*/

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD;
using FMOD.Studio;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public class AssetLoader
    {
        private const int FILE_READ_BUFFER_SIZE = 65536;
        private const int MAX_PARALLEL_FILES = 4;

        private readonly FMOD.Studio.System _studioSystem;
        private readonly FMOD.System _coreSystem;

        private readonly object _fmodLock;

        private volatile bool _isClosing = false;

        public AssetLoader(FMOD.Studio.System studioSystem, FMOD.System coreSystem, object syncLock)
        {
            _studioSystem = studioSystem;
            _coreSystem = coreSystem;
            _fmodLock = syncLock;
        }

        public async Task<(List<TreeNode> Nodes, ConcurrentBag<(string FilePath, Exception ex)> FailedFiles)> LoadAssetsAsync(
            IEnumerable<string> inputPaths,
            IProgress<ProgressReport> progress,
            CancellationToken token)
        {
            var failedFiles = new ConcurrentBag<(string FilePath, Exception ex)>();
            token.Register(() => _isClosing = true);

            if (_studioSystem.isValid()) _studioSystem.unloadAll();

            progress?.Report(new ProgressReport("[SCANNING] Discovering files in selected paths...", 2));

            var (allContentFiles, allStringsBanks) = await DiscoverFilesAsync(inputPaths, failedFiles);
            int totalFilesToScan = allContentFiles.Count;

            if (totalFilesToScan == 0)
            {
                progress?.Report(new ProgressReport("[INFO] No compatible .bank or .fsb files were found.", 100));
                return (new List<TreeNode>(), failedFiles);
            }

            progress?.Report(new ProgressReport($"[PRE-PROCESSING] Loading {allStringsBanks.Count} strings bank(s)...", 7));
            foreach (string sb in allStringsBanks)
            {
                if (_studioSystem.isValid()) _studioSystem.loadBankFile(sb, LOAD_BANK_FLAGS.NORMAL, out _);
            }

            progress?.Report(new ProgressReport("[ANALYZING] Starting parallel file analysis...", 10));
            var resultNodes = new ConcurrentBag<TreeNode>();
            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = MAX_PARALLEL_FILES, CancellationToken = token };
            int processedFilesCount = 0;

            await Task.Run(() =>
            {
                try
                {
                    Parallel.ForEach(allContentFiles, parallelOptions, (filePath) =>
                    {
                        token.ThrowIfCancellationRequested();
                        int currentFileIndex = Interlocked.Increment(ref processedFilesCount);
                        string fileName = Path.GetFileName(filePath);

                        Action<string, int> singleFileProgress = (subStatus, subProgress) =>
                        {
                            double fileProgressStart = 10.0 + ((double)(currentFileIndex - 1) / totalFilesToScan * 85.0);
                            double fileProgressRange = 85.0 / totalFilesToScan;
                            int overallProgress = subProgress >= 0 ? (int)(fileProgressStart + (subProgress / 100.0 * fileProgressRange)) : -1;
                            string statusText = $"[ANALYZING] [{currentFileIndex}/{totalFilesToScan}] {fileName} | {subStatus}";
                            progress?.Report(new ProgressReport(statusText, overallProgress));
                        };

                        try
                        {
                            singleFileProgress("Initializing analysis...", 0);
                            TreeNode rootNode = new TreeNode(fileName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.File, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.File);
                            string ext = Path.GetExtension(filePath).ToLower();

                            if (ext == ".bank") AnalyzeBankFile(filePath, rootNode, singleFileProgress);
                            else if (ext == ".fsb") AnalyzeFsbFile(filePath, rootNode, singleFileProgress);

                            singleFileProgress("Analysis complete.", 100);
                            resultNodes.Add(rootNode);
                        }
                        catch (Exception ex)
                        {
                            failedFiles.Add((filePath, ex));
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    _isClosing = true;
                }
            }, token);

            if (_isClosing) return (new List<TreeNode>(), failedFiles);

            var nodesList = resultNodes.OrderBy(n => n.Text).ToList();

            progress?.Report(new ProgressReport("[FINALIZING] Building logical structure...", 98));
            foreach (TreeNode node in nodesList)
            {
                if (_isClosing) break;
                if (node.Tag is BankNode data) AnalyzeBankLogic(data.ExtraInfo, node);
            }

            return (nodesList, failedFiles);
        }

        private async Task<(List<string> contentFiles, List<string> stringsBanks)> DiscoverFilesAsync(IEnumerable<string> inputPaths, ConcurrentBag<(string FilePath, Exception ex)> failedFiles)
        {
            var allStringsBanks = new List<string>();
            var allContentFiles = new List<string>();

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
                        catch (Exception ex) { failedFiles.Add((path, ex)); }
                    }
                    else if (File.Exists(path))
                    {
                        string name = Path.GetFileName(path).ToLower();
                        if (name.EndsWith(".strings.bank")) allStringsBanks.Add(path);
                        else if (name.EndsWith(".bank") || name.EndsWith(".fsb")) allContentFiles.Add(path);
                    }
                }
            });

            return (
                allContentFiles.Where(f => !f.ToLower().EndsWith(".strings.bank")).Distinct().ToList(),
                allStringsBanks.Distinct().ToList()
            );
        }

        private void AnalyzeBankFile(string path, TreeNode root, Action<string, int> progressReporter)
        {
            if (_isClosing) return;
            root.Tag = new BankNode(path);

            var fsbOffsets = new List<uint>();

            progressReporter("[ANALYZING] Scanning for embedded FSB chunks...", 10);
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length < FsbSpecs.ScanOverlapSize) return;

                    byte[] buffer = new byte[FILE_READ_BUFFER_SIZE];
                    int bytesRead;

                    while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        long bufferStartOffset = fs.Position - bytesRead;

                        int scanLimit = bytesRead - FsbSpecs.SignatureFSB5.Length;

                        for (int i = 0; i < scanLimit; i++)
                        {
                            if (buffer[i] == 'F' && buffer[i + 1] == 'S' && buffer[i + 2] == 'B')
                            {
                                if (IsValidFsbHeader(buffer, i))
                                {
                                    fsbOffsets.Add((uint)(bufferStartOffset + i));
                                }
                            }
                        }

                        if (fs.Position < fs.Length)
                        {
                            fs.Seek(-FsbSpecs.ScanOverlapSize, SeekOrigin.Current);
                        }
                    }
                }
            }
            catch (IOException) { return; }

            progressReporter($"[ANALYZING] Found {fsbOffsets.Count} potential FSB chunk(s). Validating...", 30);
            if (fsbOffsets.Count == 0) return;

            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int fsbCounter = 0;

            foreach (var offset in fsbOffsets)
            {
                fsbCounter++;
                int subProgress = 30 + (int)(((float)fsbCounter / fsbOffsets.Count) * 60);
                progressReporter($"[ANALYZING] Validating chunk {fsbCounter}/{fsbOffsets.Count}...", subProgress);

                string rawName = GetFsbInternalName(path, offset);

                if (rawName != null)
                {
                    string baseName = !string.IsNullOrEmpty(rawName)
                        ? Path.GetFileNameWithoutExtension(rawName)
                        : $"{Path.GetFileNameWithoutExtension(path)}_{offset:X}";

                    string finalName = baseName + ".fsb";
                    int dupeCounter = 1;
                    while (usedNames.Contains(finalName))
                    {
                        finalName = $"{baseName}_{dupeCounter++}.fsb";
                    }
                    usedNames.Add(finalName);

                    TreeNode fsbNode = new TreeNode(finalName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder)
                    {
                        Tag = new FsbFileNode(path, offset)
                    };
                    root.Nodes.Add(fsbNode);

                    ParseFsbFromSource(path, offset, fsbNode, progressReporter);
                }
            }
        }

        private bool IsValidFsbHeader(byte[] buffer, int index)
        {
            try
            {
                if (index + FsbSpecs.LegacyAlignment > buffer.Length) return false;
                if (buffer[index] != 'F' || buffer[index + 1] != 'S' || buffer[index + 2] != 'B') return false;

                byte versionChar = buffer[index + 3];

                if (versionChar == '5')
                {
                    int numSamples = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_0x08);
                    if (numSamples <= 0) return false;
                    uint sampleHeadersSize = BitConverter.ToUInt32(buffer, index + FsbSpecs.Offset_0x0C);
                    uint dataSize = BitConverter.ToUInt32(buffer, index + FsbSpecs.Offset_0x10);
                    if (sampleHeadersSize == 0 || dataSize == 0) return false;
                    return true;
                }
                else if (versionChar >= '2' && versionChar <= '4')
                {
                    int numSamples = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB4_NumSamples);
                    int shdrSize = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB4_SHdrSize);
                    int dataSize = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB4_DataSize);
                    if (numSamples <= 0 || shdrSize <= 0 || dataSize <= 0) return false;
                    if (shdrSize % numSamples != 0) return false;
                    int singleHeaderSize = shdrSize / numSamples;
                    if (singleHeaderSize < FsbSpecs.MinSampleHeaderSize || singleHeaderSize > FsbSpecs.MaxSampleHeaderSize) return false;
                    return true;
                }
                else if (versionChar == '1')
                {
                    int numSamples = BitConverter.ToInt32(buffer, index + 4);
                    if (numSamples <= 0) return false;
                    return true;
                }
                return false;
            }
            catch { return false; }
        }

        private void AnalyzeFsbFile(string path, TreeNode root, Action<string, int> progressReporter)
        {
            if (_isClosing) return;
            root.Tag = new FsbFileNode(path, 0);
            ParseFsbFromSource(path, 0, root, progressReporter);
        }

        private void ParseFsbFromSource(string path, uint offset, TreeNode parentNode, Action<string, int> progressReporter)
        {
            if (_isClosing) return;

            char version = Utilities.GetFsbVersion(path, offset);
            if (version == '\0')
            {
                progressReporter($"[ERROR] Could not determine FSB version at offset 0x{offset:X}", 100);
                return;
            }

            // [핵심 수정] 분기 로직을 명확하게 변경하여 중복/잘못된 처리를 원천 차단합니다.
            switch (version)
            {
                case '5':
                    // FSB5는 항상 FMOD API 파서를 사용합니다.
                    ParseFsbViaFmod(path, offset, parentNode, progressReporter);
                    break;

                case '3':
                case '4':
                    // FSB3, FSB4는 항상 레거시 수동 파서를 사용합니다.
                    bool success = ParseLegacyFsb(path, offset, parentNode, version, progressReporter);
                    if (!success)
                    {
                        progressReporter($"[ERROR] Failed to manually parse FSB version '{version}'.", 100);
                    }
                    break;

                default:
                    // 지원하지 않는 버전(FSB1, FSB2 등)은 FMOD API 파서에 처리를 위임해봅니다.
                    // (성공 가능성은 낮지만, 시도해볼 가치는 있습니다.)
                    progressReporter($"[WARNING] Unsupported FSB version '{version}'. Attempting to parse with FMOD API...", 50);
                    ParseFsbViaFmod(path, offset, parentNode, progressReporter);
                    break;
            }
        }

        private void ParseFsbViaFmod(string path, uint offset, TreeNode parentNode, Action<string, int> progressReporter)
        {
            Sound sound = new Sound();
            Sound subSound = new Sound();

            try
            {
                List<TreeNode> newNodes = new List<TreeNode>();

                lock (_fmodLock)
                {
                    var exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM | MODE.IGNORETAGS, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getNumSubSounds(out int numSub);
                        if (numSub > 0)
                        {
                            for (int i = 0; i < numSub; i++)
                            {
                                if (_isClosing) break;
                                int subSoundProgress = (int)((float)(i + 1) / numSub * 100);
                                progressReporter($"Processing sub-sound {i + 1}/{numSub}", subSoundProgress);

                                sound.getSubSound(i, out subSound);
                                AudioInfo info = Utilities.GetAudioInfo(subSound, i, path, offset);

                                string displayName = string.IsNullOrEmpty(info.Name) ? $"Sub_{i}" : info.Name;
                                TreeNode node = new TreeNode(displayName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                                {
                                    Tag = new AudioDataNode(info, offset, path)
                                };
                                newNodes.Add(node);
                                Utilities.SafeRelease(ref subSound);
                            }
                        }
                        else
                        {
                            AudioInfo info = Utilities.GetAudioInfo(sound, 0, path, offset);
                            if (info.LengthMs > 0)
                            {
                                string displayName = string.IsNullOrEmpty(info.Name) ? Path.GetFileNameWithoutExtension(path) : info.Name;
                                TreeNode node = new TreeNode(displayName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                                {
                                    Tag = new AudioDataNode(info, offset, path)
                                };
                                newNodes.Add(node);
                            }
                        }
                    }
                }

                if (newNodes.Count > 0)
                {
                    parentNode.Nodes.AddRange(newNodes.ToArray());
                }
            }
            finally { Utilities.SafeRelease(ref sound); }
        }

        private bool ParseLegacyFsb(string path, uint offset, TreeNode parentNode, char version, Action<string, int> progressReporter)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    fs.Seek(offset, SeekOrigin.Begin);

                    int numSamples = 0;
                    int shdrSize = 0;
                    long sampleHeaderStart = 0;
                    long dataStartOffset = 0;
                    uint globalMode = 0;

                    if (version == '4')
                    {
                        br.ReadBytes(4);
                        numSamples = br.ReadInt32();
                        shdrSize = br.ReadInt32();
                        br.ReadInt32();
                        br.ReadUInt32();
                        globalMode = br.ReadUInt32();
                        fs.Seek(24, SeekOrigin.Current);
                        sampleHeaderStart = fs.Position;
                        dataStartOffset = offset + FsbSpecs.HeaderSize_FSB4 + shdrSize;
                    }
                    else if (version == '3')
                    {
                        br.ReadBytes(4);
                        numSamples = br.ReadInt32();
                        shdrSize = br.ReadInt32();
                        br.ReadInt32();
                        br.ReadUInt32();
                        globalMode = br.ReadUInt32();
                        sampleHeaderStart = fs.Position;
                        dataStartOffset = offset + FsbSpecs.HeaderSize_FSB3 + shdrSize;
                    }
                    else
                    {
                        return false;
                    }

                    long currentDataPointer = dataStartOffset;

                    for (int i = 0; i < numSamples; i++)
                    {
                        fs.Seek(sampleHeaderStart, SeekOrigin.Begin);
                        ushort size = br.ReadUInt16();
                        int nextHeaderOffset = (int)fs.Position - 2 + size;

                        byte[] nameBytes = br.ReadBytes(FsbSpecs.NameFieldLength);
                        string name = Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');

                        uint lengthSamples = br.ReadUInt32();
                        uint lengthCompressedBytes = br.ReadUInt32();
                        uint loopStart = br.ReadUInt32();
                        uint loopEnd = br.ReadUInt32();
                        uint mode = br.ReadUInt32();
                        int defFreq = br.ReadInt32();
                        br.ReadUInt16();
                        br.ReadInt16();
                        br.ReadUInt16();
                        ushort numChannels = br.ReadUInt16();

                        var info = new AudioInfo
                        {
                            Name = string.IsNullOrEmpty(name) ? $"Sample_{i}" : name,
                            Index = i,
                            SourcePath = path,
                            FileOffset = offset,
                            DataOffset = (uint)(currentDataPointer - offset),
                            DataLength = lengthCompressedBytes,
                            Channels = numChannels > 0 ? numChannels : 1,
                            LengthPcm = lengthSamples,
                            Bits = 16,
                            Frequency = defFreq > 0 ? defFreq : 44100,
                            Type = SOUND_TYPE.RAW,
                            Format = SOUND_FORMAT.NONE,
                            Mode = (MODE)mode,
                            LoopStart = loopStart,
                            LoopEnd = loopEnd > lengthSamples ? lengthSamples : loopEnd
                        };

                        if ((mode & (uint)FsbModeFlags.Bits8) != 0) info.Bits = 8;
                        if ((mode & (uint)FsbModeFlags.Mono) != 0) info.Channels = 1;
                        if ((mode & (uint)FsbModeFlags.Stereo) != 0) info.Channels = 2;

                        if (info.Frequency > 0)
                        {
                            info.LoopStart = (uint)(info.LoopStart * 1000.0 / info.Frequency);
                            info.LoopEnd = (uint)(info.LoopEnd * 1000.0 / info.Frequency);
                        }
                        else
                        {
                            info.LoopStart = 0; info.LoopEnd = 0;
                        }

                        // [구버전 로직 그대로 복원]
                        if ((mode & (uint)FsbModeFlags.MpegPadded) != 0 || (mode & (uint)FsbModeFlags.Mpeg) != 0)
                        {
                            info.Type = SOUND_TYPE.MPEG;
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else if ((mode & (uint)FsbModeFlags.ImaAdpcm) != 0)
                        {
                            info.Type = SOUND_TYPE.RAW;
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else if ((mode & (uint)FsbModeFlags.Xma) != 0)
                        {
                            info.Type = SOUND_TYPE.XMA;
                        }
                        else if ((mode & (uint)FsbModeFlags.Vag) != 0)
                        {
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else
                        {
                            if (info.Bits == 8) info.Format = SOUND_FORMAT.PCM8;
                            else info.Format = SOUND_FORMAT.PCM16;
                        }

                        var node = new TreeNode(info.Name, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                        {
                            Tag = new AudioDataNode(info, offset, path)
                        };
                        parentNode.Nodes.Add(node);

                        sampleHeaderStart = nextHeaderOffset;
                        currentDataPointer += lengthCompressedBytes;

                        if (version == '4' || (globalMode & (uint)FsbModeFlags.Stereo) != 0)
                        {
                            if ((currentDataPointer % FsbSpecs.LegacyAlignment) != 0)
                                currentDataPointer += FsbSpecs.LegacyAlignment - (currentDataPointer % FsbSpecs.LegacyAlignment);
                        }
                    }
                }
                progressReporter($"Manually parsed FSB{version}.", 100);
                return true;
            }
            catch { return false; }
        }

        private void AnalyzeBankLogic(string path, TreeNode root)
        {
            if (_isClosing || !_studioSystem.isValid()) return;

            RESULT res = _studioSystem.loadBankFile(path, LOAD_BANK_FLAGS.NORMAL, out Bank bank);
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
                if (root.Tag is BankNode nd) nd.FmodObject = bank;

                bank.getEventCount(out int evtCount);
                if (evtCount > 0)
                {
                    var evtGroup = new TreeNode($"Events ({evtCount})", FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder);
                    root.Nodes.Insert(0, evtGroup);

                    bank.getEventList(out EventDescription[] events);
                    foreach (var evt in events)
                    {
                        evt.getPath(out string p);
                        evt.getID(out GUID id);
                        string name = string.IsNullOrEmpty(p) ? Utilities.GuidToString(id) : p.Substring(p.LastIndexOf('/') + 1);

                        var node = new TreeNode(name, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Event, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Event)
                        {
                            Tag = new EventNode(evt)
                        };
                        evtGroup.Nodes.Add(node);
                    }
                }
            }
        }

        private string GetFsbInternalName(string path, uint offset)
        {
            string name = null;
            Sound sound = new Sound();
            try
            {
                lock (_fmodLock)
                {
                    var exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getNumSubSounds(out int numSubSounds);
                        sound.getLength(out uint length, TIMEUNIT.MS);
                        if (numSubSounds > 0 && length > 0)
                        {
                            sound.getName(out name, 256);
                        }
                    }
                }
            }
            finally { Utilities.SafeRelease(ref sound); }
            return name;
        }
    }
}