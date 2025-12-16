/*
 * START OF FILE RebuildService.cs
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD;
using Newtonsoft.Json;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public class RebuildService
    {
        private const string FsBankClExecutable = "fsbankcl.exe";
        private readonly FMOD.System _coreSystem;
        private readonly object _coreSystemLock;
        private volatile bool _isClosing = false;
        private readonly ExtractionService _extractionService;

        public RebuildService(FMOD.System coreSystem, object syncLock, ExtractionService extractionService)
        {
            _coreSystem = coreSystem;
            _coreSystemLock = syncLock;
            _extractionService = extractionService;
        }

        public async Task<RebuildResult> RebuildAsync(
            AudioDataNode targetNode,
            List<BatchItem> batchReplacements,
            string finalSavePath,
            RebuildOptions options,
            IProgress<ProgressReport> progress,
            bool forceOversize = false)
        {
            string workspacePath = null;
            byte[] originalBankData = null;

            try
            {
                progress?.Report(new ProgressReport("[1/4 PREPARING] Creating temporary workspace...", 0));

                var prepareProgressHandler = new Progress<ProgressReport>(report => {
                    int overallProgress = (int)(report.Percentage * 0.30);
                    progress?.Report(new ProgressReport($"[1/4 PREPARING] {report.Status}", overallProgress));
                });

                workspacePath = await SetupWorkspaceAsync(targetNode, prepareProgressHandler);

                progress?.Report(new ProgressReport($"[1/4 PREPARING] Replacing {batchReplacements.Count} audio files in workspace...", 30));
                await ReplaceAudioInWorkspaceAsync(workspacePath, batchReplacements, options);

                string rebuiltFsbPath = Path.Combine(workspacePath, "rebuilt.fsb");
                string buildListPath = Path.Combine(workspacePath, "buildlist.txt");

                progress?.Report(new ProgressReport("[OPTIMIZING] Preparing memory for build process...", 32));
                originalBankData = await Utilities.ReadAllBytesAsync(targetNode.CachedAudio.SourcePath);
                GC.Collect();
                GC.WaitForPendingFinalizers();

                long originalFsbSize = GetOriginalFsbLength(originalBankData, targetNode.FsbChunkOffset);
                if (originalFsbSize <= 0)
                {
                    progress?.Report(new ProgressReport("[ERROR] Could not determine original FSB size.", 30));
                    return new RebuildResult { Status = RebuildStatus.Failed, Message = "Could not determine original FSB size.", WorkspacePath = workspacePath };
                }

                var buildProgressHandler = new Progress<ProgressReport>(report => {
                    int overallProgress = 30 + (int)((report.Percentage / 100.0) * 60.0);
                    progress?.Report(new ProgressReport($"[2/4 BUILDING] {report.Status}", overallProgress));
                });

                var buildResult = await RunFsBankClWithSizeModeAsync_BinarySearch(
                    buildListPath,
                    rebuiltFsbPath,
                    options,
                    originalFsbSize,
                    buildProgressHandler,
                    forceOversize
                );

                if (!buildResult.Success)
                {
                    buildResult.WorkspacePath = workspacePath;
                    return buildResult;
                }

                progress?.Report(new ProgressReport("[3/4 PATCHING] Writing new FSB data into the final file...", 95));
                await PatchFileWithNewFsbAsync(targetNode, rebuiltFsbPath, finalSavePath, originalBankData);

                // =================================================================
                // [FIX] 컴파일 오류 수정 및 메모리 참조 해제 로직 위치 변경
                // PatchFileWithNewFsbAsync 작업이 끝났으므로 여기서 참조를 해제합니다.
                originalBankData = null;
                // =================================================================

                progress?.Report(new ProgressReport("[4/4 CLEANUP] Finalizing operation...", 99));

                // [FIX] GC.Collect를 작업의 맨 마지막에 호출하여, 모든 중간 객체들을 정리하도록 유도합니다.
                GC.Collect();
                GC.WaitForPendingFinalizers();

                return new RebuildResult { Status = RebuildStatus.Success, WorkspacePath = workspacePath };
            }
            catch (Exception ex)
            {
                progress?.Report(new ProgressReport($"[ERROR] {ex.Message}", 100));
                return new RebuildResult { Status = RebuildStatus.Failed, Message = ex.Message, WorkspacePath = workspacePath };
            }
            finally
            {
                // finally 블록에서는 더 이상 참조 해제가 필요 없습니다.
            }
        }

        #region Private Rebuild Workflow Methods

        private async Task<string> SetupWorkspaceAsync(AudioDataNode targetNode, IProgress<ProgressReport> progress)
        {
            var audioInfo = targetNode.CachedAudio;
            string sourcePath = audioInfo.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;

            string workspaceName = Utilities.SanitizeFileName($"{Path.GetFileName(sourcePath)}_{fsbOffset}_workspace");
            string workspacePath = Path.Combine(Path.GetTempPath(), "FsbRebuildTool", workspaceName);

            progress?.Report(new ProgressReport("Initializing workspace...", 5));
            if (Directory.Exists(workspacePath))
            {
                await Task.Run(() => Directory.Delete(workspacePath, true));
            }
            Directory.CreateDirectory(workspacePath);

            string audioSourcePath = Path.Combine(workspacePath, "AudioSource");
            Directory.CreateDirectory(audioSourcePath);

            progress?.Report(new ProgressReport("Reading source FSB data...", 10));

            string tempFsbPath = Path.Combine(workspacePath, "source.fsb");
            using (var sourceFs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true))
            using (var destFs = new FileStream(tempFsbPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true))
            {
                sourceFs.Seek(fsbOffset, SeekOrigin.Begin);
                byte[] headerBuffer = new byte[64];
                await sourceFs.ReadAsync(headerBuffer, 0, headerBuffer.Length);

                long lengthToRead = GetOriginalFsbLength(headerBuffer, 0);
                if (lengthToRead <= 64 || fsbOffset + lengthToRead > sourceFs.Length)
                {
                    lengthToRead = sourceFs.Length - fsbOffset;
                }

                sourceFs.Seek(fsbOffset, SeekOrigin.Begin);

                byte[] buffer = new byte[81920];
                long totalCopied = 0;
                while (totalCopied < lengthToRead)
                {
                    int toRead = (int)Math.Min(buffer.Length, lengthToRead - totalCopied);
                    int read = await sourceFs.ReadAsync(buffer, 0, toRead);
                    if (read == 0) break;
                    await destFs.WriteAsync(buffer, 0, read);
                    totalCopied += read;
                }
            }

            List<string> buildListPaths = new List<string>();
            var manifest = await Task.Run(async () =>
            {
                var localManifest = new FsbManifest();
                var subSoundInfos = new List<SubSoundManifestInfo>();
                Sound currentFsb = new Sound();

                try
                {
                    int numSubSounds = 0;
                    SOUND_TYPE buildType = SOUND_TYPE.UNKNOWN;

                    lock (_coreSystemLock)
                    {
                        CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                        if (_coreSystem.createSound(tempFsbPath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out currentFsb) != RESULT.OK)
                        {
                            throw new Exception("Failed to open temporary FSB file in FMOD for pre-analysis.");
                        }

                        currentFsb.getNumSubSounds(out numSubSounds);
                        if (numSubSounds == 0) numSubSounds = 1;

                        Sound firstSub = new Sound();
                        try
                        {
                            if (numSubSounds > 1) currentFsb.getSubSound(0, out firstSub);
                            else firstSub = currentFsb;
                            firstSub.getFormat(out buildType, out _, out _, out _);
                        }
                        finally
                        {
                            if (firstSub.hasHandle() && firstSub.handle != currentFsb.handle) firstSub.release();
                        }
                    }

                    localManifest.BuildFormat = buildType;

                    for (int i = 0; i < numSubSounds; i++)
                    {
                        if (_isClosing) break;

                        int subProgress = 15 + (int)(((float)(i + 1) / numSubSounds) * 80);
                        progress?.Report(new ProgressReport($"Extracting original sound {i + 1}/{numSubSounds}...", subProgress));

                        Sound subSoundHandle = new Sound();
                        AudioInfo audioInfoForExtraction;

                        try
                        {
                            lock (_coreSystemLock)
                            {
                                if (numSubSounds > 1) currentFsb.getSubSound(i, out subSoundHandle);
                                else subSoundHandle = currentFsb;

                                audioInfoForExtraction = Utilities.GetAudioInfo(subSoundHandle, i, tempFsbPath, 0);
                            }

                            string indexFolder = i.ToString("D3");
                            string subDirectoryPath = Path.Combine(audioSourcePath, indexFolder);
                            Directory.CreateDirectory(subDirectoryPath);

                            string fileNameOnly = Utilities.SanitizeFileName($"{audioInfoForExtraction.Name}.wav");
                            string fullWavPath = Path.Combine(subDirectoryPath, fileNameOnly);

                            await _extractionService.ExtractSingleWavAsync(audioInfoForExtraction, fullWavPath, null);

                            buildListPaths.Add(fullWavPath);

                            string relativePath = Path.Combine(indexFolder, fileNameOnly);
                            subSoundInfos.Add(new SubSoundManifestInfo
                            {
                                Index = i,
                                Name = audioInfoForExtraction.Name,
                                OriginalFileName = relativePath,
                                Looping = (audioInfoForExtraction.Mode & MODE.LOOP_NORMAL) != 0,
                                LoopStart = audioInfoForExtraction.LoopStart,
                                LoopEnd = audioInfoForExtraction.LoopEnd,
                            });
                        }
                        finally
                        {
                            lock (_coreSystemLock)
                            {
                                if (subSoundHandle.hasHandle() && subSoundHandle.handle != currentFsb.handle) subSoundHandle.release();
                            }
                        }
                    }
                }
                finally
                {
                    lock (_coreSystemLock)
                    {
                        Utilities.SafeRelease(ref currentFsb);
                    }
                }

                localManifest.SubSounds = subSoundInfos;
                return localManifest;
            });

            progress?.Report(new ProgressReport("Generating build files...", 95));

            string buildListFile = Path.Combine(workspacePath, "buildlist.txt");
            await Utilities.WriteAllTextAsync(buildListFile, string.Join(Environment.NewLine, buildListPaths));

            string manifestPath = Path.Combine(workspacePath, "manifest.json");
            await Utilities.WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(manifest, Formatting.Indented));

            progress?.Report(new ProgressReport("Workspace ready.", 100));
            return workspacePath;
        }

        private async Task ReplaceAudioInWorkspaceAsync(string workspacePath, List<BatchItem> replacements, RebuildOptions options)
        {
            string manifestPath = Path.Combine(workspacePath, "manifest.json");
            var manifestText = await Utilities.ReadAllTextAsync(manifestPath);
            var manifest = JsonConvert.DeserializeObject<FsbManifest>(manifestText);

            string audioSourcePath = Path.Combine(workspacePath, "AudioSource");

            Sound newSound = new Sound();
            try
            {
                foreach (var item in replacements)
                {
                    var targetSubSound = manifest.SubSounds.FirstOrDefault(s => s.Index == item.TargetIndex);
                    if (targetSubSound == null) continue;

                    string targetWavPath = Path.Combine(audioSourcePath, targetSubSound.OriginalFileName);

                    AudioInfo tempInfo;
                    lock (_coreSystemLock)
                    {
                        CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                        Utilities.CheckFmodResult(_coreSystem.createSound(item.NewFilePath, MODE.CREATESTREAM, ref exinfo, out newSound));
                        tempInfo = Utilities.GetAudioInfo(newSound, 0, item.NewFilePath, 0);
                        Utilities.SafeRelease(ref newSound);
                    }

                    await _extractionService.ExtractSingleWavAsync(tempInfo, targetWavPath);
                }
            }
            finally
            {
                lock (_coreSystemLock)
                {
                    Utilities.SafeRelease(ref newSound);
                }
            }

            manifest.BuildFormat = options.EncodingFormat;
            await Utilities.WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(manifest, Formatting.Indented));
        }

        private async Task<RebuildResult> RunFsBankClWithSizeModeAsync_BinarySearch(
            string sourceAudioPath,
            string outputPath,
            RebuildOptions options,
            long targetSize,
            IProgress<ProgressReport> progress,
            bool forceOversize)
        {
            bool canAdjustQuality = options.EncodingFormat == SOUND_TYPE.VORBIS;

            if (!canAdjustQuality)
            {
                progress?.Report(new ProgressReport($"Building with fixed format ({options.EncodingFormat})...", 10));

                var buildProgress = new Progress<ProgressReport>(report => progress?.Report(report));
                long newSize = await BuildAndGetSizeAsync(sourceAudioPath, outputPath, options, options.Quality, buildProgress);

                if (newSize == -1)
                {
                    progress?.Report(new ProgressReport("Build failed. fsbankcl.exe may have encountered an error.", 10));
                    return new RebuildResult { Status = RebuildStatus.Failed, Message = "fsbankcl.exe build failed." };
                }

                if (newSize > targetSize && !forceOversize)
                {
                    progress?.Report(new ProgressReport("Build resulted in oversized file. Awaiting user confirmation...", 50));
                    return new RebuildResult
                    {
                        Status = RebuildStatus.OversizedConfirmationNeeded,
                        OriginalFsbSize = targetSize,
                        NewFsbSize = newSize
                    };
                }

                if (newSize < targetSize)
                {
                    progress?.Report(new ProgressReport($"Padding FSB with {targetSize - newSize} bytes...", 90));
                    using (var fs = new FileStream(outputPath, FileMode.Append, FileAccess.Write))
                    {
                        fs.SetLength(targetSize);
                    }
                }
                return new RebuildResult { Status = RebuildStatus.Success };
            }

            int minQuality = 0;
            int maxQuality = 100;
            int bestKnownQuality = -1;
            int attempts = 0;

            progress?.Report(new ProgressReport("Starting binary search for optimal quality...", 0));

            while (minQuality <= maxQuality)
            {
                attempts++;
                int searchProgress = (int)((float)attempts / 7 * 100);
                int midQuality = minQuality + (maxQuality - minQuality) / 2;
                string tempBuildPath = outputPath + ".tmp";

                var trialProgress = new Progress<ProgressReport>(report => {
                    progress?.Report(new ProgressReport(report.Status, searchProgress));
                });
                long currentSize = await BuildAndGetSizeAsync(sourceAudioPath, tempBuildPath, options, midQuality, trialProgress);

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
                string msg = $"Could not find any quality that fits within {targetSize} bytes.";
                progress?.Report(new ProgressReport(msg, 100));
                return new RebuildResult { Status = RebuildStatus.Failed, Message = msg };
            }

            progress?.Report(new ProgressReport($"Optimal quality found: {bestKnownQuality}%. Performing final build...", 95));
            long finalSize = await BuildAndGetSizeAsync(sourceAudioPath, outputPath, options, bestKnownQuality, null);

            if (finalSize == -1 || finalSize > targetSize)
            {
                string msg = $"Final build with quality {bestKnownQuality}% failed or exceeded size.";
                progress?.Report(new ProgressReport(msg, 95));
                return new RebuildResult { Status = RebuildStatus.Failed, Message = msg };
            }

            if (finalSize < targetSize)
            {
                progress?.Report(new ProgressReport($"Padding final FSB with {targetSize - finalSize} bytes...", 98));
                using (var fs = new FileStream(outputPath, FileMode.Append, FileAccess.Write))
                {
                    fs.SetLength(targetSize);
                }
            }

            progress?.Report(new ProgressReport("Build successful.", 100));
            return new RebuildResult { Status = RebuildStatus.Success };
        }

        // [FIX] ref 키워드 제거
        private async Task PatchFileWithNewFsbAsync(AudioDataNode targetNode, string newFsbPath, string finalSavePath, byte[] originalBankData)
        {
            string sourcePath = targetNode.CachedAudio.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;
            byte[] newFsbData = await Utilities.ReadAllBytesAsync(newFsbPath);

            if (fsbOffset == 0 && Path.GetExtension(sourcePath).ToLower() == ".fsb")
            {
                await Utilities.WriteAllBytesAsync(finalSavePath, newFsbData);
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

        #endregion

        #region Private Helper Methods

        private async Task<long> BuildAndGetSizeAsync(string sourceAudioPath, string outputPath, RebuildOptions options, int quality, IProgress<ProgressReport> progress)
        {
            var tempOptions = new RebuildOptions
            {
                EncodingFormat = options.EncodingFormat,
                Quality = quality
            };

            progress?.Report(new ProgressReport($"Optimizing quality (trial at {quality}%)", -1));

            try
            {
                bool success = await RunFsBankClAsync(sourceAudioPath, outputPath, tempOptions);
                if (success && File.Exists(outputPath))
                {
                    long size = new FileInfo(outputPath).Length;
                    progress?.Report(new ProgressReport($"Quality {quality}% = {size} bytes", -1));
                    return size;
                }
            }
            catch (Exception ex)
            {
                if (ex.Message.Contains("fsbankcl.exe failed") || ex.Message.Contains("Failed to execute"))
                {
                    throw;
                }
                System.Diagnostics.Debug.WriteLine($"Build attempt failed: {ex.Message}");
            }

            progress?.Report(new ProgressReport($"Build failed at quality {quality}%", -1));
            return -1;
        }

        private async Task<bool> RunFsBankClAsync(string sourceAudioPath, string outputPath, RebuildOptions options)
        {
            string formatArg;
            switch (options.EncodingFormat)
            {
                case SOUND_TYPE.VORBIS: formatArg = "vorbis"; break;
                case SOUND_TYPE.FADPCM: formatArg = "fadpcm"; break;
                case SOUND_TYPE.USER:
                default: formatArg = "pcm"; break;
            }

            string qualityArg = "";
            if (options.EncodingFormat == SOUND_TYPE.VORBIS)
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

                    var outputTask = process.StandardOutput.ReadToEndAsync();
                    var errorTask = process.StandardError.ReadToEndAsync();

                    await Task.Run(() => process.WaitForExit());
                    await Task.WhenAll(outputTask, errorTask);

                    string output = await outputTask;
                    string error = await errorTask;

                    if (process.ExitCode != 0)
                    {
                        throw new Exception($"fsbankcl.exe failed with Exit Code {process.ExitCode}.\n[STDERR]: {error}\n[STDOUT]: {output}");
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                if (ex.Message.Contains("fsbankcl.exe failed")) throw;
                System.Diagnostics.Debug.WriteLine($"An exception occurred while running fsbankcl.exe: {ex.Message}");
                throw new Exception($"Failed to execute build tool: {ex.Message}", ex);
            }
        }

        private long GetOriginalFsbLength(byte[] bankData, long fsbOffset)
        {
            if (fsbOffset + 0x14 > bankData.Length)
            {
                return FallbackGetFsbLength(bankData, fsbOffset);
            }

            try
            {
                uint totalChunkSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + 8));

                if (totalChunkSize > 0 && fsbOffset + totalChunkSize <= bankData.Length)
                {
                    uint sampleHeadersSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + 12));
                    uint dataSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + 16));

                    if (totalChunkSize >= FsbSpecs.HeaderSize_FSB5 + sampleHeadersSize + dataSize)
                    {
                        return totalChunkSize;
                    }
                }
            }
            catch (Exception)
            {
            }

            return FallbackGetFsbLength(bankData, fsbOffset);
        }

        private long FallbackGetFsbLength(byte[] bankData, long fsbOffset)
        {
            byte[] signature = { 0x46, 0x53, 0x42, 0x35 };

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

        #endregion
    }
}