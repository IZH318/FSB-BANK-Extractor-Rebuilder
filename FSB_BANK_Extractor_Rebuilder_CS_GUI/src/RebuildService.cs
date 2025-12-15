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

        public RebuildService(FMOD.System coreSystem, object syncLock)
        {
            _coreSystem = coreSystem;
            _coreSystemLock = syncLock;
        }

        public async Task<(bool Success, string WorkspacePath)> RebuildAsync(
            AudioDataNode targetNode,
            List<BatchItem> batchReplacements,
            string finalSavePath,
            RebuildOptions options,
            Action<string, int> progressReporter)
        {
            string workspacePath = null;

            try
            {
                progressReporter("[1/4 PREPARING] Creating temporary workspace...", 0);
                workspacePath = await SetupWorkspaceAsync(targetNode, (subStatus, subProgress) => {
                    int overallProgress = (int)(subProgress * 0.30);
                    progressReporter($"[1/4 PREPARING] {subStatus}", overallProgress);
                });

                progressReporter($"[1/4 PREPARING] Replacing {batchReplacements.Count} audio files in workspace...", 30);
                await ReplaceAudioInWorkspaceAsync(workspacePath, batchReplacements, options);

                string rebuiltFsbPath = Path.Combine(workspacePath, "rebuilt.fsb");
                string buildListPath = Path.Combine(workspacePath, "buildlist.txt");
                byte[] originalBankData = await Utilities.ReadAllBytesAsync(targetNode.CachedAudio.SourcePath);
                long originalFsbSize = GetOriginalFsbLength(originalBankData, targetNode.FsbChunkOffset);

                if (originalFsbSize <= 0)
                {
                    progressReporter("[ERROR] Could not determine original FSB size.", 30);
                    return (false, workspacePath);
                }

                bool buildSuccess = await RunFsBankClWithSizeModeAsync_BinarySearch(buildListPath, rebuiltFsbPath, options, originalFsbSize, (subStatus, subProgress) => {
                    int overallProgress = 30 + (int)((subProgress / 100.0) * 60.0);
                    progressReporter($"[2/4 BUILDING] {subStatus}", overallProgress);
                });

                if (!buildSuccess)
                {
                    progressReporter("[ERROR] Failed to build new FSB within size constraints.", 90);
                    return (false, workspacePath);
                }

                progressReporter("[3/4 PATCHING] Writing new FSB data into the final file...", 95);
                await PatchFileWithNewFsbAsync(targetNode, rebuiltFsbPath, finalSavePath, originalBankData);

                progressReporter("[4/4 CLEANUP] Finalizing operation...", 99);

                return (true, workspacePath);
            }
            catch (Exception ex)
            {
                progressReporter($"[ERROR] {ex.Message}", 100);
                throw;
            }
        }

        #region Private Rebuild Workflow Methods

        private async Task<string> SetupWorkspaceAsync(AudioDataNode targetNode, Action<string, int> progressReporter)
        {
            var audioInfo = targetNode.CachedAudio;
            string sourcePath = audioInfo.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;

            string workspaceName = Utilities.SanitizeFileName($"{Path.GetFileName(sourcePath)}_{fsbOffset}");
            string workspacePath = Path.Combine(Path.GetTempPath(), "FsbRebuildTool", workspaceName);

            progressReporter("Initializing workspace...", 5);
            if (Directory.Exists(workspacePath))
            {
                await Task.Run(() => Directory.Delete(workspacePath, true));
            }
            Directory.CreateDirectory(workspacePath);

            string audioSourcePath = Path.Combine(workspacePath, "AudioSource");
            Directory.CreateDirectory(audioSourcePath);

            progressReporter("Reading source FSB data...", 10);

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
                int numSubSounds = 0;
                SOUND_TYPE buildType = SOUND_TYPE.UNKNOWN;
                {
                    Sound tempSound = new Sound();
                    try
                    {
                        // **FIX: Use shared lock**
                        lock (_coreSystemLock)
                        {
                            CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                            if (_coreSystem.createSound(tempFsbPath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out tempSound) == RESULT.OK)
                            {
                                tempSound.getNumSubSounds(out numSubSounds);
                                if (numSubSounds == 0) numSubSounds = 1;

                                Sound firstSub = new Sound();
                                if (numSubSounds > 1) tempSound.getSubSound(0, out firstSub);
                                else firstSub = tempSound;

                                firstSub.getFormat(out buildType, out _, out _, out _);
                                if (firstSub.hasHandle() && firstSub.handle != tempSound.handle) firstSub.release();
                            }
                        }
                    }
                    finally { Utilities.SafeRelease(ref tempSound); }
                }

                localManifest.BuildFormat = buildType;

                for (int i = 0; i < numSubSounds; i++)
                {
                    if (_isClosing) break;

                    int subProgress = 15 + (int)(((float)(i + 1) / numSubSounds) * 80);
                    progressReporter($"Extracting original sound {i + 1}/{numSubSounds}...", subProgress);

                    Sound currentFsb = new Sound();
                    Sound subSound = new Sound();

                    try
                    {
                        // **FIX: Use shared lock**
                        lock (_coreSystemLock)
                        {
                            CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                            RESULT res = _coreSystem.createSound(tempFsbPath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref exinfo, out currentFsb);

                            if (res == RESULT.OK)
                            {
                                if (numSubSounds > 1) currentFsb.getSubSound(i, out subSound);
                                else subSound = currentFsb;

                                subSound.getLength(out uint lenBytes, TIMEUNIT.PCMBYTES);
                                subSound.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                                subSound.getDefaults(out float rate, out _);
                                subSound.getLoopPoints(out uint loopStart, TIMEUNIT.MS, out uint loopEnd, TIMEUNIT.MS);
                                subSound.getMode(out MODE mode);
                                subSound.getName(out string name, 256);

                                if (rate < 100) rate = 44100;

                                string indexFolder = i.ToString("D3");
                                string subDirectoryPath = Path.Combine(audioSourcePath, indexFolder);
                                Directory.CreateDirectory(subDirectoryPath);

                                string fileNameOnly = Utilities.SanitizeFileName($"{name}.wav");
                                string fullWavPath = Path.Combine(subDirectoryPath, fileNameOnly);

                                using (FileStream wavFs = new FileStream(fullWavPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096))
                                {
                                    byte[] header = Utilities.CreateWavHeader((int)lenBytes, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT);
                                    wavFs.Write(header, 0, header.Length);

                                    subSound.seekData(0);
                                    byte[] buf = new byte[16384];
                                    uint totalRead = 0;

                                    while (totalRead < lenBytes)
                                    {
                                        subSound.readData(buf, out uint read);
                                        if (read == 0) break;
                                        wavFs.Write(buf, 0, (int)read);
                                        totalRead += read;
                                    }
                                }

                                buildListPaths.Add(fullWavPath);

                                string relativePath = Path.Combine(indexFolder, fileNameOnly);
                                subSoundInfos.Add(new SubSoundManifestInfo
                                {
                                    Index = i,
                                    Name = name,
                                    OriginalFileName = relativePath,
                                    Looping = (mode & MODE.LOOP_NORMAL) != 0,
                                    LoopStart = loopStart,
                                    LoopEnd = loopEnd,
                                });
                            }
                        }
                    }
                    finally
                    {
                        // **FIX: Use shared lock for release**
                        lock (_coreSystemLock)
                        {
                            if (subSound.hasHandle() && subSound.handle != currentFsb.handle) subSound.release();
                            Utilities.SafeRelease(ref currentFsb);
                        }
                    }
                }

                localManifest.SubSounds = subSoundInfos;
                return localManifest;
            });

            progressReporter("Generating build files...", 95);

            string buildListFile = Path.Combine(workspacePath, "buildlist.txt");
            await Utilities.WriteAllTextAsync(buildListFile, string.Join(Environment.NewLine, buildListPaths));

            string manifestPath = Path.Combine(workspacePath, "manifest.json");
            await Utilities.WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(manifest, Formatting.Indented));

            progressReporter("Workspace ready.", 100);
            return workspacePath;
        }

        private async Task ReplaceAudioInWorkspaceAsync(string workspacePath, List<BatchItem> replacements, RebuildOptions options)
        {
            string manifestPath = Path.Combine(workspacePath, "manifest.json");
            var manifestText = await Utilities.ReadAllTextAsync(manifestPath);
            var manifest = JsonConvert.DeserializeObject<FsbManifest>(manifestText);

            string audioSourcePath = Path.Combine(workspacePath, "AudioSource");

            Sound newSound = new Sound();
            CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };

            try
            {
                foreach (var item in replacements)
                {
                    var targetSubSound = manifest.SubSounds.FirstOrDefault(s => s.Index == item.TargetIndex);
                    if (targetSubSound == null) continue;

                    string targetWavPath = Path.Combine(audioSourcePath, targetSubSound.OriginalFileName);

                    // **FIX: Use shared lock**
                    lock (_coreSystemLock)
                    {
                        Utilities.CheckFmodResult(_coreSystem.createSound(item.NewFilePath, MODE.CREATESTREAM, ref exinfo, out newSound));
                    }

                    var tempInfo = Utilities.GetAudioInfo(newSound, 0, item.NewFilePath, 0);
                    await ExtractSingleWavAsync(tempInfo, targetWavPath);

                    // **FIX: Use shared lock**
                    lock (_coreSystemLock)
                    {
                        Utilities.SafeRelease(ref newSound);
                    }
                }
            }
            finally
            {
                Utilities.SafeRelease(ref newSound);
            }

            manifest.BuildFormat = options.EncodingFormat;
            await Utilities.WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(manifest, Formatting.Indented));
        }

        private async Task<bool> RunFsBankClWithSizeModeAsync_BinarySearch(string sourceAudioPath, string outputPath, RebuildOptions options, long targetSize, Action<string, int> progressReporter)
        {
            bool canAdjustQuality = options.EncodingFormat == SOUND_TYPE.VORBIS;

            if (!canAdjustQuality)
            {
                progressReporter($"Building with fixed format ({options.EncodingFormat})...", 10);
                long newSize = await BuildAndGetSizeAsync(sourceAudioPath, outputPath, options, options.Quality, (s, p) => { });

                if (newSize == -1)
                {
                    progressReporter("Build failed. fsbankcl.exe may have encountered an error.", 10);
                    return false;
                }

                if (newSize > targetSize)
                {
                    progressReporter("Awaiting user confirmation for oversized file...", 50);
                    string warningMessage = "Rebuild Warning: The resulting file is larger than the original.\n\n" +
                                            $" • Original Size: {targetSize} bytes\n" +
                                            $" • New Size:      {newSize} bytes (+{newSize - targetSize} bytes)\n\n" +
                                            "Patching this oversized FSB into a .bank file will likely corrupt it.\n" +
                                            "This is only safe if you are saving it as a standalone .fsb file.\n\n" +
                                            "Do you want to proceed and save the oversized file?";

                    DialogResult result = MessageBox.Show(warningMessage, "Oversized File Warning", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

                    if (result == DialogResult.No)
                    {
                        progressReporter("User cancelled due to oversized file.", 50);
                        return false;
                    }
                    progressReporter("User chose to proceed with oversized file.", 60);
                    return true;
                }

                if (newSize < targetSize)
                {
                    progressReporter($"Padding FSB with {targetSize - newSize} bytes...", 90);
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
            int attempts = 0;

            progressReporter("Starting binary search for optimal quality...", 0);

            while (minQuality <= maxQuality)
            {
                attempts++;
                int searchProgress = (int)((float)attempts / 7 * 100);
                int midQuality = minQuality + (maxQuality - minQuality) / 2;
                string tempBuildPath = outputPath + ".tmp";

                long currentSize = await BuildAndGetSizeAsync(sourceAudioPath, tempBuildPath, options, midQuality, (s, p) => {
                    progressReporter(s, searchProgress);
                });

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
                progressReporter($"Could not find any quality that fits within {targetSize} bytes.", 100);
                return false;
            }

            progressReporter($"Optimal quality found: {bestKnownQuality}%. Performing final build...", 95);
            long finalSize = await BuildAndGetSizeAsync(sourceAudioPath, outputPath, options, bestKnownQuality, (s, p) => { });

            if (finalSize == -1 || finalSize > targetSize)
            {
                progressReporter($"Final build with quality {bestKnownQuality}% failed or exceeded size.", 95);
                return false;
            }

            if (finalSize < targetSize)
            {
                progressReporter($"Padding final FSB with {targetSize - finalSize} bytes...", 98);
                using (var fs = new FileStream(outputPath, FileMode.Append, FileAccess.Write))
                {
                    fs.SetLength(targetSize);
                }
            }

            progressReporter("Build successful.", 100);
            return true;
        }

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

        private async Task<long> BuildAndGetSizeAsync(string sourceAudioPath, string outputPath, RebuildOptions options, int quality, Action<string, int> progressReporter)
        {
            var tempOptions = new RebuildOptions
            {
                EncodingFormat = options.EncodingFormat,
                Quality = quality
            };

            progressReporter($"Optimizing quality (trial at {quality}%)", -1);

            try
            {
                bool success = await RunFsBankClAsync(sourceAudioPath, outputPath, tempOptions);
                if (success && File.Exists(outputPath))
                {
                    long size = new FileInfo(outputPath).Length;
                    progressReporter($"Quality {quality}% = {size} bytes", -1);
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

            progressReporter($"Build failed at quality {quality}%", -1);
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

        private async Task<long> ExtractSingleWavAsync(AudioInfo info, string outputPath, Action<string, int> progressReporter = null)
        {
            long bytesWritten = 0;
            Sound s = new Sound();
            Sound sub = new Sound();
            bool streamSuccess = false;

            bool useInMemoryFallback = false;
            if (info.Type == SOUND_TYPE.MPEG || ((uint)info.Mode & (uint)FsbModeFlags.ImaAdpcm) != 0)
            {
                useInMemoryFallback = true;
            }

            if (!useInMemoryFallback)
            {
                try
                {
                    // **FIX: Use shared lock**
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

                            using (FileStream fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096))
                            {
                                byte[] header = Utilities.CreateWavHeader((int)lenBytes, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT);
                                fs.Write(header, 0, header.Length);

                                sub.seekData(0);
                                byte[] buf = new byte[16384];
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
                            streamSuccess = true;
                        }
                    }
                }
                catch
                {
                    streamSuccess = false;
                }
                finally
                {
                    // **FIX: Use shared lock for release**
                    lock (_coreSystemLock)
                    {
                        if (sub.hasHandle() && sub.handle != s.handle) sub.release();
                        Utilities.SafeRelease(ref s);
                    }
                }
            }

            if (!streamSuccess)
            {
                await Task.Run(async () =>
                {
                    try
                    {
                        progressReporter?.Invoke("Decoding legacy format...", 30);
                        // **FIX: Pass shared lock to utility**
                        byte[] wavData = Utilities.GetDecodedWavBytes(_coreSystem, _coreSystemLock, info);
                        progressReporter?.Invoke($"Writing {wavData?.Length / 1024.0:F1} KB to disk...", 80);

                        if (wavData != null)
                        {
                            using (FileStream fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write))
                            {
                                await fs.WriteAsync(wavData, 0, wavData.Length);
                                bytesWritten = fs.Length;
                            }
                        }
                    }
                    catch { bytesWritten = -1; }
                });
            }

            progressReporter?.Invoke("Complete", 100);

            if (bytesWritten <= 0 && !streamSuccess)
            {
                throw new Exception($"Failed to extract audio: {info.Name}");
            }

            return bytesWritten;
        }

        #endregion
    }
}