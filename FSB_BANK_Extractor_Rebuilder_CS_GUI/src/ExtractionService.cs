using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public class ExtractionService
    {
        private readonly FMOD.System _coreSystem;
        private readonly object _coreSystemLock;
        private ConcurrentDictionary<string, LogWriter> _loggers;
        private int _totalFilesForSession;

        public ExtractionService(FMOD.System coreSystem, object syncLock)
        {
            _coreSystem = coreSystem;
            _coreSystemLock = syncLock;
            _loggers = new ConcurrentDictionary<string, LogWriter>();
        }

        public void SetTotalFilesForSession(int total)
        {
            _totalFilesForSession = total;
        }

        #region Public Extraction Methods

        public async Task<(int SuccessCount, int FailCount, long TotalBytes)> ExtractAsync(
            List<TreeNode> extractList,
            string userSelectedPath,
            bool enableVerboseLog,
            IProgress<ProgressReport> progress)
        {
            long totalExtractedBytes = 0;
            var failedExtractions = new ConcurrentBag<(string Context, Exception ex)>();
            _loggers.Clear();
            int totalFiles = extractList.Count;
            int processedCount = 0;

            await Task.Run(async () =>
            {
                foreach (var treeNode in extractList)
                {
                    var audioNode = treeNode.Tag as AudioDataNode;
                    if (audioNode == null) continue;
                    var audioInfo = audioNode.CachedAudio;

                    int currentFileIndex = Interlocked.Increment(ref processedCount);

                    try
                    {
                        string finalDir;
                        string outputFileName;
                        string logDirectory;

                        bool isStandaloneFsb = treeNode.Parent?.Parent == null;

                        if (userSelectedPath == "##SAME_AS_SOURCE##")
                        {
                            string sourceDir = Path.GetDirectoryName(audioInfo.SourcePath);
                            if (isStandaloneFsb)
                            {
                                string fsbFolderName = Utilities.SanitizeFileName(Path.GetFileNameWithoutExtension(audioInfo.SourcePath));
                                finalDir = Path.Combine(sourceDir, fsbFolderName);
                                logDirectory = finalDir;
                                outputFileName = Utilities.SanitizeFileName(audioInfo.Name) + ".wav";
                            }
                            else
                            {
                                string bankFileName = Utilities.SanitizeFileName(Path.GetFileNameWithoutExtension(treeNode.Parent.Parent.Text));
                                string fsbNodeName = Utilities.SanitizeFileName(Path.GetFileNameWithoutExtension(treeNode.Parent.Text));
                                string bankFolder = Path.Combine(sourceDir, bankFileName);
                                finalDir = Path.Combine(bankFolder, fsbNodeName);
                                logDirectory = bankFolder;
                                outputFileName = Utilities.SanitizeFileName(audioInfo.Name) + ".wav";
                            }
                        }
                        else
                        {
                            if (isStandaloneFsb)
                            {
                                string fsbFolderName = Utilities.SanitizeFileName(Path.GetFileNameWithoutExtension(audioInfo.SourcePath));
                                finalDir = Path.Combine(userSelectedPath, fsbFolderName);
                                logDirectory = finalDir;
                            }
                            else
                            {
                                string bankFileName = Utilities.SanitizeFileName(Path.GetFileNameWithoutExtension(treeNode.Parent.Parent.Text));
                                string fsbNodeName = Utilities.SanitizeFileName(Path.GetFileNameWithoutExtension(treeNode.Parent.Text));
                                string bankFolder = Path.Combine(userSelectedPath, bankFileName);
                                finalDir = Path.Combine(bankFolder, fsbNodeName);
                                logDirectory = bankFolder;
                            }
                            outputFileName = Utilities.SanitizeFileName(audioInfo.Name) + ".wav";
                        }

                        Directory.CreateDirectory(finalDir);

                        if (enableVerboseLog)
                        {
                            _loggers.GetOrAdd(logDirectory, path =>
                            {
                                string logFile = Path.Combine(path, $"ExtractionLog_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.log");
                                var newLogger = new LogWriter(logFile);
                                newLogger.WriteRaw("================================================================");
                                newLogger.WriteRaw($"[SESSION] Extraction Log Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                                newLogger.WriteRaw("================================================================");
                                newLogger.WriteRaw($"[TOOL]    App Version:     {FSB_BANK_Extractor_Rebuilder_CS_GUI.AppVersion} ({FSB_BANK_Extractor_Rebuilder_CS_GUI.AppLastUpdate})");
                                newLogger.WriteRaw($"[TOOL]    Developer:       {FSB_BANK_Extractor_Rebuilder_CS_GUI.AppDeveloper}");
                                newLogger.WriteRaw($"[ENGINE]  FMOD API:        {FSB_BANK_Extractor_Rebuilder_CS_GUI.FmodFullVersion}");
                                newLogger.WriteRaw($"[SYSTEM]  OS Version:      {Environment.OSVersion}");
                                newLogger.WriteRaw($"[SYSTEM]  Processor Count: {Environment.ProcessorCount} Cores (Parallel Processing)");
                                newLogger.WriteRaw($"[PATH]    Exec Path:       {AppDomain.CurrentDomain.BaseDirectory}");
                                newLogger.WriteRaw($"[TARGET]  Output Root:     {path}");
                                newLogger.WriteRaw($"[QUEUE]   Total Files:     {_totalFilesForSession}");
                                newLogger.WriteRaw("================================================================");
                                newLogger.WriteRaw("");
                                newLogger.WriteRaw("Timestamp\tLevel\tSourceFile\tSoundName\tResult\tEncoding\tContainer\tChannels\tBits\tFrequency(Hz)\tDuration(ms)\tLoopRange(ms)\tDataOffset\tOutputPath\tTimeTaken(ms)");
                                return newLogger;
                            });
                        }

                        string outputPath = Path.Combine(finalDir, outputFileName);
                        Stopwatch sw = Stopwatch.StartNew();

                        var singleFileProgressHandler = new Progress<ProgressReport>(report =>
                        {
                            double fileProgressStart = ((double)(currentFileIndex - 1) / totalFiles) * 100.0;
                            double fileProgressRange = 100.0 / totalFiles;
                            int overallProgress = (int)(fileProgressStart + (report.Percentage / 100.0 * fileProgressRange));
                            string statusText = $"[EXTRACTING] [{currentFileIndex}/{totalFiles}] {audioInfo.Name} | {report.Status}";
                            progress?.Report(new ProgressReport(statusText, overallProgress));
                        });

                        long writtenBytes = await ExtractSingleWavAsync(audioInfo, outputPath, singleFileProgressHandler);

                        sw.Stop();

                        if (writtenBytes >= 0 && enableVerboseLog && _loggers.TryGetValue(logDirectory, out var logger))
                        {
                            var details = audioNode.GetDetails();
                            string GetDetailValue(string group, string propName) => details.FirstOrDefault(d => d.Key.Equals(group, StringComparison.OrdinalIgnoreCase) && d.Value.StartsWith(propName, StringComparison.OrdinalIgnoreCase)).Value?.Split(new[] { ':' }, 2).Skip(1).FirstOrDefault()?.Trim() ?? "N/A";

                            logger.LogTSV(LogWriter.LogLevel.INFO,
                                Path.GetFileName(audioInfo.SourcePath), audioInfo.Name, "OK",
                                GetDetailValue("Format", "Encoding"), GetDetailValue("Format", "Container"),
                                GetDetailValue("Format", "Channels"), GetDetailValue("Format", "Bits"),
                                GetDetailValue("Format", "Frequency").Replace(" Hz", ""), GetDetailValue("Time", "Duration (ms)"),
                                GetDetailValue("Looping", "Loop Range (ms)"), $"0x{audioInfo.DataOffset:X}",
                                outputPath, sw.ElapsedMilliseconds.ToString());

                            Interlocked.Add(ref totalExtractedBytes, writtenBytes);
                        }
                    }
                    catch (Exception ex)
                    {
                        failedExtractions.Add((audioInfo.Name, ex));
                    }
                }
            });

            foreach (var logger in _loggers.Values)
            {
                logger?.Dispose();
            }

            int failCount = failedExtractions.Count;
            return (totalFiles - failCount, failCount, totalExtractedBytes);
        }

        public async Task ExportToCsvAsync(TreeNodeCollection nodes, string filePath)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("Type,Path,Name,Duration(ms),Source,Index,Encoding,Container,Channels,Bits,Frequency(Hz),LoopStart,LoopEnd,Mode,GUID");
            ExportNodesRecursive(nodes, sb, "");
            await Utilities.WriteAllTextAsync(filePath, sb.ToString());
        }

        #endregion

        #region Private Extraction & Helper Methods

        public async Task<long> ExtractSingleWavAsync(AudioInfo info, string outputPath, IProgress<ProgressReport> progress = null)
        {
            long bytesWritten = -1;

            // 이 작업은 이미 Task.Run으로 감싸진 백그라운드 스레드에서 실행되므로,
            // 내부적으로 동기 I/O를 사용해도 UI 응답성에 영향을 주지 않으면서 최고의 속도를 낼 수 있습니다.
            await Task.Run(() =>
            {
                Sound s = new Sound();
                Sound sub = new Sound();
                bool streamSuccess = false;

                // 레거시 포맷 폴백 로직은 그대로 유지
                bool useInMemoryFallback = info.Type == SOUND_TYPE.MPEG || ((uint)info.Mode & (uint)FsbModeFlags.ImaAdpcm) != 0;

                if (!useInMemoryFallback)
                {
                    try
                    {
                        // RebuildService에서 사용하던 빠르고 동기적인 I/O 로직을 그대로 적용
                        lock (_coreSystemLock)
                        {
                            CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = (uint)info.FileOffset };
                            RESULT res = _coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out s);

                            if (res == RESULT.OK)
                            {
                                s.getNumSubSounds(out int num);
                                if (info.Index < num) s.getSubSound(info.Index, out sub);
                                else sub = s;

                                sub.getLength(out uint lenBytes, TIMEUNIT.PCMBYTES);
                                sub.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                                sub.getDefaults(out float rate, out _);
                                if (rate < 100) rate = info.Frequency;

                                // [복원됨] 초기 진입 메시지 복원
                                progress?.Report(new ProgressReport("Writing to disk...", 0));

                                using (FileStream fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 65536))
                                {
                                    byte[] header = Utilities.CreateWavHeader((int)lenBytes, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT);
                                    fs.Write(header, 0, header.Length);

                                    sub.seekData(0);
                                    byte[] buf = new byte[65536];
                                    uint totalRead = 0;

                                    while (totalRead < lenBytes)
                                    {
                                        sub.readData(buf, out uint read);
                                        if (read == 0) break;
                                        fs.Write(buf, 0, (int)read);
                                        totalRead += read;

                                        // [요청사항 적용] 실시간 MB 단위 진행 상황 보고
                                        if (lenBytes > 0)
                                        {
                                            double currentMb = totalRead / 1048576.0; // 1024 * 1024
                                            double totalMb = lenBytes / 1048576.0;
                                            int percent = (int)((double)totalRead / lenBytes * 100);

                                            // MB 단위, 소수점 2자리 표기
                                            string progressText = $"{currentMb:F2} MB / {totalMb:F2} MB";
                                            progress?.Report(new ProgressReport(progressText, percent));
                                        }
                                    }
                                    bytesWritten = fs.Length;
                                }
                                streamSuccess = true;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Synchronous extraction failed: {ex.Message}");
                        streamSuccess = false;
                    }
                    finally
                    {
                        lock (_coreSystemLock)
                        {
                            if (sub.hasHandle() && sub.handle != s.handle) sub.release();
                            Utilities.SafeRelease(ref s);
                        }
                    }
                }

                // 스트리밍 실패 시 레거시 폴백 로직
                if (!streamSuccess)
                {
                    try
                    {
                        progress?.Report(new ProgressReport("Using fallback decoder...", 30));
                        byte[] wavData = Utilities.GetDecodedWavBytes(_coreSystem, _coreSystemLock, info);

                        if (wavData != null)
                        {
                            // 폴백 방식은 메모리에 이미 전체 데이터가 있으므로 쓰기 직전 크기만 표기
                            double sizeMb = wavData.Length / 1048576.0;
                            progress?.Report(new ProgressReport($"Writing {sizeMb:F2} MB to disk...", 80));

                            File.WriteAllBytes(outputPath, wavData);
                            bytesWritten = wavData.Length;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Fallback extraction failed: {ex.Message}");
                        bytesWritten = -1;
                    }
                }
            });

            // 완료 메시지
            progress?.Report(new ProgressReport("Complete", 100));

            if (bytesWritten <= 0)
            {
                throw new Exception($"Failed to extract audio: {info.Name}");
            }

            return bytesWritten;
        }

        private void ExportNodesRecursive(TreeNodeCollection nodes, StringBuilder sb, string path)
        {
            foreach (TreeNode node in nodes)
            {
                string currentPath = string.IsNullOrEmpty(path) ? node.Text : $"{path}/{node.Text}";
                if (node.Tag is NodeData data)
                {
                    string type = data.Type.ToString();
                    string name = Utilities.SanitizeCsvField(node.Text);
                    string treePath = Utilities.SanitizeCsvField(currentPath);

                    string duration = "", source = "", index = "", encoding = "", container = "";
                    string channels = "", bits = "", loopStart = "", loopEnd = "", mode = "", guid = "", frequency = "";

                    if (data is AudioDataNode audioNode)
                    {
                        var details = audioNode.GetDetails();
                        string GetDetailValue(string group, string propName) => details.FirstOrDefault(d => d.Key.Equals(group, StringComparison.OrdinalIgnoreCase) && d.Value.StartsWith(propName, StringComparison.OrdinalIgnoreCase)).Value?.Split(new[] { ':' }, 2).Skip(1).FirstOrDefault()?.Trim() ?? "";

                        AudioInfo info = audioNode.CachedAudio;
                        source = Utilities.SanitizeCsvField(Path.GetFileName(info.SourcePath));
                        index = info.Index.ToString();
                        mode = Utilities.SanitizeCsvField(info.Mode.ToString());
                        encoding = GetDetailValue("Format", "Encoding");
                        container = GetDetailValue("Format", "Container");
                        channels = GetDetailValue("Format", "Channels");
                        bits = GetDetailValue("Format", "Bits");
                        frequency = GetDetailValue("Format", "Frequency").Replace(" Hz", "");
                        duration = GetDetailValue("Time", "Duration (ms)");
                        var loopRange = GetDetailValue("Looping", "Loop Range (ms)");
                        var loopParts = loopRange.Split(new[] { '-' }, StringSplitOptions.RemoveEmptyEntries);
                        if (loopParts.Length == 2)
                        {
                            loopStart = loopParts[0].Trim();
                            loopEnd = loopParts[1].Trim();
                        }
                    }
                    else if (data is EventNode eventNode && eventNode.EventObject.isValid())
                    {
                        eventNode.EventObject.getID(out GUID id);
                        guid = Utilities.GuidToString(id);
                        eventNode.EventObject.getLength(out int len);
                        duration = len.ToString();
                    }
                    else if (data is BankNode bankNode)
                    {
                        if (bankNode.BankObject.isValid())
                        {
                            bankNode.BankObject.getID(out GUID id);
                            guid = Utilities.GuidToString(id);
                        }
                        source = Utilities.SanitizeCsvField(data.ExtraInfo);
                    }

                    sb.AppendLine($"{type},{treePath},{name},{duration},{source},{index},{encoding},{container},{channels},{bits},{frequency},{loopStart},{loopEnd},{mode},{guid}");
                }

                if (node.Nodes.Count > 0) ExportNodesRecursive(node.Nodes, sb, currentPath);
            }
        }

        #endregion
    }
}