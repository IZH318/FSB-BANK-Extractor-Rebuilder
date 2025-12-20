/**
 * @file RebuildService.cs
 * @brief Provides core logic for rebuilding FMOD Sound Bank (.fsb) containers.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This service class orchestrates the entire FSB rebuilding process. It manages a temporary
 * workspace, extracts original audio data, replaces specified files, and integrates with the
 * external 'fsbankcl.exe' tool to generate a new FSB file.
 *
 * Key Features:
 *  - Memory Optimization: Uses stream-based processing to handle large files (GB+) without high RAM usage.
 *  - Multi-FSB Support: Correctly handles .bank files containing multiple concatenated FSB containers.
 *  - Binary Search: Optimizes Vorbis quality.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: Newtonsoft.Json, FMOD Core API
 *  - Last Update: 2025-12-18
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using FMOD; // Core API
using Newtonsoft.Json; // Required for manifest generation.

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public class RebuildService
    {
        #region 1. Constants and Fields

        private readonly FMOD.System _coreSystem;
        private readonly object _coreSystemLock;
        private readonly ExtractionService _extractionService;

        #endregion

        #region 2. Initialization

        public RebuildService(FMOD.System coreSystem, object syncLock, ExtractionService extractionService)
        {
            _coreSystem = coreSystem;
            _coreSystemLock = syncLock;
            _extractionService = extractionService;
        }

        #endregion

        #region 3. Public Rebuild Method

        /// <summary>
        /// Asynchronously rebuilds the FSB container by replacing specified audio files.
        /// </summary>
        /// <param name="targetNode">The audio data node representing the target FSB container.</param>
        /// <param name="batchReplacements">A list of batch items containing replacement details.</param>
        /// <param name="finalSavePath">The full path where the rebuilt file will be saved.</param>
        /// <param name="options">Configuration options for the rebuild process.</param>
        /// <param name="progress">An object to report progress updates to the UI.</param>
        /// <param name="forceOversize">If set to <c>true</c>, proceeds even if the file size exceeds the original.</param>
        /// <param name="previousResult">The result of a previous attempt to allow workspace reuse.</param>
        /// <returns>A <see cref="RebuildResult"/> indicating success or failure.</returns>
        /// <remarks>
        /// Processing steps:
        ///  1) Calculate the exact size of the original FSB chunk.
        ///  2) Initialize the temporary workspace and extract original audio assets.
        ///  3) Run the build tool with binary search optimization.
        ///  4) Patch the newly built FSB data back into the final container file.
        ///  5) Finalize the operation and perform cleanup.
        /// </remarks>
        public async Task<RebuildResult> RebuildAsync(
            AudioDataNode targetNode,
            List<BatchItem> batchReplacements,
            string finalSavePath,
            RebuildOptions options,
            IProgress<ProgressReport> progress,
            bool forceOversize = false,
            RebuildResult previousResult = null)
        {
            string workspacePath = previousResult?.WorkspacePath;

            try
            {
                string rebuiltFsbPath;
                long originalFsbSize = 0;

                // Step 1: Calculate the exact size of the original FSB chunk using a robust stream calculator.
                using (var fs = new FileStream(targetNode.CachedAudio.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, AppConstants.BufferSizeSmall, true))
                {
                    originalFsbSize = await CalculateFsbLengthAsync(fs, targetNode.FsbChunkOffset);
                }

                if (previousResult == null || string.IsNullOrEmpty(previousResult.TemporaryFsbPath))
                {
                    progress?.Report(new ProgressReport("[1/4 PREPARING] Creating temporary workspace...", 0));

                    var prepareProgressHandler = new Progress<ProgressReport>(report =>
                    {
                        int overallProgress = (int)(report.Percentage * 0.30);
                        progress?.Report(new ProgressReport($"[1/4 PREPARING] {report.Status}", overallProgress));
                    });

                    // Step 2: Initialize the workspace and extract original audio assets.
                    workspacePath = await SetupWorkspaceAsync(targetNode, prepareProgressHandler);

                    progress?.Report(new ProgressReport($"[1/4 PREPARING] Replacing {batchReplacements.Count} audio files in workspace...", 30));
                    await ReplaceAudioInWorkspaceAsync(workspacePath, batchReplacements, options);

                    rebuiltFsbPath = Path.Combine(workspacePath, "rebuilt.fsb");
                    string buildListPath = Path.Combine(workspacePath, "buildlist.txt");

                    GC.Collect();
                    GC.WaitForPendingFinalizers();

                    if (originalFsbSize <= 0)
                    {
                        progress?.Report(new ProgressReport("[ERROR] Could not determine original FSB size.", 30));
                        return new RebuildResult { Status = RebuildStatus.Failed, Message = "Could not determine original FSB size.", WorkspacePath = workspacePath };
                    }

                    var buildProgressHandler = new Progress<ProgressReport>(report =>
                    {
                        int overallProgress = 30 + (int)((report.Percentage / 100.0) * 60.0);
                        progress?.Report(new ProgressReport($"[2/4 BUILDING] {report.Status}", overallProgress));
                    });

                    // Step 3: Run the build tool with binary search optimization to fit the target size.
                    var buildResult = await RunFsBankClWithSizeModeAsync_BinarySearch(
                        buildListPath,
                        rebuiltFsbPath,
                        options,
                        originalFsbSize,
                        buildProgressHandler,
                        forceOversize
                    );

                    buildResult.WorkspacePath = workspacePath;

                    if (!buildResult.Success)
                    {
                        return buildResult;
                    }
                }
                else
                {
                    progress?.Report(new ProgressReport("[SKIPPED] Reusing previously built file.", 30));
                    rebuiltFsbPath = previousResult.TemporaryFsbPath;
                    workspacePath = previousResult.WorkspacePath;
                }

                // Step 4: Patch the newly built FSB data back into the final container file.
                progress?.Report(new ProgressReport("[3/4 PATCHING] Writing new FSB data into the final file...", 95));
                await PatchFileWithNewFsbAsync(targetNode, rebuiltFsbPath, finalSavePath);

                // Step 5: Finalize the operation and perform cleanup.
                progress?.Report(new ProgressReport("[4/4 CLEANUP] Finalizing operation...", 99));

                GC.Collect();
                GC.WaitForPendingFinalizers();

                return new RebuildResult { Status = RebuildStatus.Success, WorkspacePath = workspacePath };
            }
            catch (Exception ex)
            {
                progress?.Report(new ProgressReport($"[ERROR] {ex.Message}", 100));
                return new RebuildResult { Status = RebuildStatus.Failed, Message = ex.Message, WorkspacePath = workspacePath };
            }
        }

        #endregion

        #region 4. Private Rebuild Workflow Methods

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

            using (var sourceFs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, AppConstants.BufferSizeSmall, true))
            using (var destFs = new FileStream(tempFsbPath, FileMode.Create, FileAccess.Write, FileShare.None, AppConstants.BufferSizeSmall, true))
            {
                // Determine length correctly before copying
                long lengthToRead = await CalculateFsbLengthAsync(sourceFs, fsbOffset);

                sourceFs.Seek(fsbOffset, SeekOrigin.Begin);

                byte[] buffer = new byte[AppConstants.BufferSizeXLarge];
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

            var buildData = await Task.Run(() =>
            {
                var localManifest = new FsbManifest();
                localManifest.SubSounds = new List<SubSoundManifestInfo>();
                var localBuildListPaths = new List<string>();

                int numSubSounds = 0;
                SOUND_TYPE buildType = SOUND_TYPE.UNKNOWN;

                Sound tempSound = new Sound();
                try
                {
                    lock (_coreSystemLock)
                    {
                        CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                        if (_coreSystem.createSound(tempFsbPath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out tempSound) == RESULT.OK)
                        {
                            tempSound.getNumSubSounds(out numSubSounds);
                            if (numSubSounds == 0)
                            {
                                numSubSounds = 1;
                            }

                            Sound firstSub = new Sound();
                            if (numSubSounds > 1)
                            {
                                tempSound.getSubSound(0, out firstSub);
                            }
                            else
                            {
                                firstSub = tempSound;
                            }

                            firstSub.getFormat(out buildType, out _, out _, out _);
                            if (firstSub.hasHandle() && firstSub.handle != tempSound.handle)
                            {
                                firstSub.release();
                            }
                        }
                    }
                }
                finally
                {
                    Utilities.SafeRelease(ref tempSound);
                }

                localManifest.BuildFormat = buildType;

                for (int i = 0; i < numSubSounds; i++)
                {
                    int subProgress = 15 + (int)(((float)(i + 1) / numSubSounds) * 80);
                    progress?.Report(new ProgressReport($"Extracting original sound {i + 1}/{numSubSounds}...", subProgress));

                    Sound currentFsb = new Sound();
                    Sound subSound = new Sound();

                    try
                    {
                        lock (_coreSystemLock)
                        {
                            CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                            RESULT res = _coreSystem.createSound(tempFsbPath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref exinfo, out currentFsb);

                            if (res == RESULT.OK)
                            {
                                if (numSubSounds > 1)
                                {
                                    currentFsb.getSubSound(i, out subSound);
                                }
                                else
                                {
                                    subSound = currentFsb;
                                }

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

                                using (FileStream wavFs = new FileStream(fullWavPath, FileMode.Create, FileAccess.Write, FileShare.None, AppConstants.BufferSizeSmall))
                                {
                                    byte[] header = Utilities.CreateWavHeader((int)lenBytes, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT);
                                    wavFs.Write(header, 0, header.Length);

                                    subSound.seekData(0);
                                    byte[] buf = new byte[AppConstants.BufferSizeMedium];
                                    uint totalRead = 0;

                                    while (totalRead < lenBytes)
                                    {
                                        subSound.readData(buf, out uint read);
                                        if (read == 0) break;
                                        wavFs.Write(buf, 0, (int)read);
                                        totalRead += read;
                                    }
                                }

                                localBuildListPaths.Add(fullWavPath);

                                string relativePath = Path.Combine(indexFolder, fileNameOnly);
                                localManifest.SubSounds.Add(new SubSoundManifestInfo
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
                        lock (_coreSystemLock)
                        {
                            if (subSound.hasHandle() && subSound.handle != currentFsb.handle)
                            {
                                subSound.release();
                            }
                            Utilities.SafeRelease(ref currentFsb);
                        }
                    }
                }

                return new { Manifest = localManifest, Paths = localBuildListPaths };
            });

            progress?.Report(new ProgressReport("Generating build files...", 95));

            string buildListFile = Path.Combine(workspacePath, "buildlist.txt");
            await Utilities.WriteAllTextAsync(buildListFile, string.Join(Environment.NewLine, buildData.Paths));

            string manifestPath = Path.Combine(workspacePath, "manifest.json");
            await Utilities.WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(buildData.Manifest, Formatting.Indented));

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

                var buildProgress = new Progress<ProgressReport>(report =>
                {
                    string detailedStatus = $"Building with fixed format: {report.Status}";
                    progress?.Report(new ProgressReport(detailedStatus, 10 + (int)(report.Percentage * 0.8)));
                });
                long newSize = await BuildAndGetSizeAsync(sourceAudioPath, outputPath, options, options.Quality, buildProgress);

                if (newSize == -1)
                {
                    return new RebuildResult { Status = RebuildStatus.Failed, Message = "fsbankcl.exe build failed." };
                }

                if (newSize > targetSize && !forceOversize)
                {
                    progress?.Report(new ProgressReport("Build resulted in oversized file. Awaiting user confirmation...", 50));
                    return new RebuildResult
                    {
                        Status = RebuildStatus.OversizedConfirmationNeeded,
                        OriginalFsbSize = targetSize,
                        NewFsbSize = newSize,
                        TemporaryFsbPath = outputPath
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
            const int maxAttempts = 8;

            progress?.Report(new ProgressReport("Starting binary search for optimal quality...", 0));

            while (minQuality <= maxQuality && attempts < maxAttempts)
            {
                attempts++;
                int overallSearchProgress = (int)((float)attempts / maxAttempts * 90);
                int midQuality = minQuality + (maxQuality - minQuality) / 2;
                string tempBuildPath = outputPath + ".tmp";

                var trialProgress = new Progress<ProgressReport>(report =>
                {
                    string detailedStatus = $"Optimizing (Trial #{attempts} at {midQuality}% Quality): {report.Status}";
                    progress?.Report(new ProgressReport(detailedStatus, overallSearchProgress));
                });

                long currentSize = await BuildAndGetSizeAsync(sourceAudioPath, tempBuildPath, options, midQuality, trialProgress);

                if (File.Exists(tempBuildPath))
                {
                    try
                    {
                        File.Delete(tempBuildPath);
                    }
                    catch
                    {
                        // Ignored: Temporary file deletion failure should not stop the process.
                    }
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
            var finalBuildProgress = new Progress<ProgressReport>(report =>
            {
                string detailedStatus = $"Final Build (at {bestKnownQuality}% Quality): {report.Status}";
                progress?.Report(new ProgressReport(detailedStatus, 95 + (int)(report.Percentage * 0.03)));
            });
            long finalSize = await BuildAndGetSizeAsync(sourceAudioPath, outputPath, options, bestKnownQuality, finalBuildProgress);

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

        private async Task PatchFileWithNewFsbAsync(AudioDataNode targetNode, string newFsbPath, string finalSavePath)
        {
            string sourcePath = targetNode.CachedAudio.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;

            if (!File.Exists(newFsbPath))
                throw new FileNotFoundException("Rebuilt FSB file not found", newFsbPath);

            using (FileStream sourceFs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream newFsbFs = new FileStream(newFsbPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream destFs = new FileStream(finalSavePath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                // A. [Prefix] Copy from source start to FSB offset
                if (fsbOffset > 0)
                {
                    await CopyStreamRangeAsync(sourceFs, destFs, fsbOffset);
                }

                // B. [Replacement] Copy new FSB data
                await newFsbFs.CopyToAsync(destFs);

                // C. [Suffix] Copy from end of old FSB to end of source file
                long oldFsbLength = await CalculateFsbLengthAsync(sourceFs, fsbOffset);
                long suffixStart = fsbOffset + oldFsbLength;

                if (suffixStart < sourceFs.Length)
                {
                    sourceFs.Seek(suffixStart, SeekOrigin.Begin);
                    await sourceFs.CopyToAsync(destFs);
                }
            }
        }

        private async Task CopyStreamRangeAsync(Stream input, Stream output, long bytesToCopy)
        {
            byte[] buffer = new byte[AppConstants.BufferSizeXLarge];
            long totalRead = 0;
            int read;

            while (totalRead < bytesToCopy)
            {
                int toRead = (int)Math.Min(buffer.Length, bytesToCopy - totalRead);
                read = await input.ReadAsync(buffer, 0, toRead);
                if (read == 0) break;
                await output.WriteAsync(buffer, 0, read);
                totalRead += read;
            }
        }

        #endregion

        #region 5. Private Helper Methods

        private async Task<long> BuildAndGetSizeAsync(string sourceAudioPath, string outputPath, RebuildOptions options, int quality, IProgress<ProgressReport> progress)
        {
            var tempOptions = new RebuildOptions
            {
                EncodingFormat = options.EncodingFormat,
                Quality = quality
            };

            try
            {
                bool success = await RunFsBankClAsync(sourceAudioPath, outputPath, tempOptions, progress);
                if (success && File.Exists(outputPath))
                {
                    long size = new FileInfo(outputPath).Length;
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

            return -1;
        }

        /// <summary>
        /// Asynchronously reads lines from a stream reader and reports progress updates.
        /// </summary>
        /// <param name="reader">The stream reader to consume output from.</param>
        /// <param name="totalFiles">The total number of files being processed, used for percentage calculation.</param>
        /// <param name="progress">The progress reporter to update the UI.</param>
        /// <param name="fullOutput">A string builder to capture the full log output.</param>
        private async Task ConsumeStreamReaderAsync(StreamReader reader, int totalFiles, IProgress<ProgressReport> progress, StringBuilder fullOutput)
        {
            string line;

            // Read the stream line by line until the end is reached.
            while ((line = await reader.ReadLineAsync()) != null)
            {
                // Capture the raw output for the full log.
                fullOutput.AppendLine(line);

                // Skip UI updates if no progress reporter is provided or total files is invalid.
                if (progress == null || totalFiles <= 0)
                {
                    continue;
                }

                line = line.Trim();

                // Parse the specific output format of fsbankcl.exe (e.g., "[1/10]: Compressing...").
                if (line.StartsWith("[") && line.Contains("]:"))
                {
                    try
                    {
                        // Extract the current file index from the brackets.
                        int endIndex = line.IndexOf("]:");
                        string numberStr = line.Substring(1, endIndex - 1);

                        // Parse the index and calculate the progress percentage.
                        if (int.TryParse(numberStr, out int currentIndex))
                        {
                            int percentage = (int)(((double)currentIndex + 1) / totalFiles * 100);
                            string status = $"[{currentIndex + 1}/{totalFiles}] {line.Substring(endIndex + 2).Trim()}";
                            progress.Report(new ProgressReport(status, percentage));
                        }
                    }
                    catch
                    {
                        // Fallback to reporting the raw line if parsing fails.
                        progress.Report(new ProgressReport(line, -1));
                    }
                }
                else
                {
                    // Report standard output lines without updating the percentage.
                    progress.Report(new ProgressReport(line, -1));
                }

                // Introduce a tiny delay to allow the UI thread to process the update message.
                // This prevents the UI message pump from being flooded, ensuring smooth text updates
                // instead of chunked rendering.
                await Task.Delay(1);
            }
        }

        private async Task<bool> RunFsBankClAsync(string sourceAudioPath, string outputPath, RebuildOptions options, IProgress<ProgressReport> progress)
        {
            string formatArg;
            switch (options.EncodingFormat)
            {
                case SOUND_TYPE.VORBIS: formatArg = "vorbis"; break;
                case SOUND_TYPE.FADPCM: formatArg = "fadpcm"; break;
                default: formatArg = "pcm"; break;
            }

            string qualityArg = options.EncodingFormat == SOUND_TYPE.VORBIS ? $"-q {options.Quality}" : "";

            try
            {
                var totalFiles = File.ReadLines(sourceAudioPath).Count();

                using (var process = new Process())
                {
                    process.StartInfo.FileName = AppConstants.FsBankExecutable;
                    process.StartInfo.Arguments = $"-o \"{outputPath}\" -format {formatArg} {qualityArg} \"{sourceAudioPath}\"";
                    process.StartInfo.RedirectStandardOutput = true;
                    process.StartInfo.RedirectStandardError = true;
                    process.StartInfo.UseShellExecute = false;
                    process.StartInfo.CreateNoWindow = true;
                    process.StartInfo.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;

                    var processOutput = new StringBuilder();
                    var processError = new StringBuilder();

                    process.Start();

                    var outputTask = ConsumeStreamReaderAsync(process.StandardOutput, totalFiles, progress, processOutput);
                    var errorTask = ConsumeStreamReaderAsync(process.StandardError, -1, null, processError);

                    await Task.WhenAll(outputTask, errorTask);
                    await Task.Run(() => process.WaitForExit());

                    if (process.ExitCode != 0)
                    {
                        throw new Exception($"fsbankcl.exe failed with Exit Code {process.ExitCode}.\n[STDERR]: {processError}\n[STDOUT]: {processOutput}");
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

        /// <summary>
        /// Calculates the accurate length of an FSB chunk within a stream.
        /// If header parsing fails, it scans for the next 'FSB5' signature to find the boundary.
        /// </summary>
        private async Task<long> CalculateFsbLengthAsync(FileStream stream, long startOffset)
        {
            if (startOffset >= stream.Length) return 0;

            stream.Seek(startOffset, SeekOrigin.Begin);
            byte[] header = new byte[AppConstants.BufferSizeLarge];
            int read = await stream.ReadAsync(header, 0, header.Length);

            if (read < 24) return stream.Length - startOffset; // Not enough data for header

            // Try standard header parsing first
            try
            {
                uint totalChunkSize = BitConverter.ToUInt32(header, 8);
                uint sampleHeadersSize = BitConverter.ToUInt32(header, 12);
                uint dataSize = BitConverter.ToUInt32(header, 16);

                if (totalChunkSize > 0 &&
                    totalChunkSize >= FsbSpecs.HeaderSize_FSB5 + sampleHeadersSize + dataSize &&
                    startOffset + totalChunkSize <= stream.Length)
                {
                    return totalChunkSize;
                }
            }
            catch { }

            // Fallback: Scan for the next FSB5 header
            long currentPos = startOffset + FsbSpecs.SignatureLength; // Start scanning after the current "FSB5" signature
            byte[] buffer = new byte[AppConstants.BufferSizeLarge]; // 64KB buffer
            byte[] signature = { 0x46, 0x53, 0x42, 0x35 }; // "FSB5"

            stream.Seek(currentPos, SeekOrigin.Begin);

            while (currentPos < stream.Length)
            {
                int bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length);
                if (bytesRead == 0) break;

                // Scan the buffer
                for (int i = 0; i < bytesRead - (int)(FsbSpecs.SignatureLength - 1); i++)
                {
                    if (buffer[i] == signature[0] &&
                        buffer[i + 1] == signature[1] &&
                        buffer[i + 2] == signature[2] &&
                        buffer[i + 3] == signature[3])
                    {
                        // Found next header! The length is from start to here.
                        long nextHeaderOffset = currentPos + i;
                        return nextHeaderOffset - startOffset;
                    }
                }

                // Handle boundary overlap: seek back 3 bytes so we don't miss a split signature
                if (bytesRead == buffer.Length)
                {
                    currentPos += bytesRead - (long)(FsbSpecs.SignatureLength - 1);
                    stream.Seek(currentPos, SeekOrigin.Begin);
                }
                else
                {
                    currentPos += bytesRead;
                }
            }

            // No next header found, assume it goes to the end of the file
            return stream.Length - startOffset;
        }

        #endregion
    }
}