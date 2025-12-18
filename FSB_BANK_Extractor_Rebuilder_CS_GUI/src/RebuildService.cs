/**
* @file RebuildService.cs
* @brief Provides core logic for rebuilding FMOD Sound Bank (.fsb) containers.
* @author (Github) IZH38 (https://github.com/IZH318)
*
* @details
* This service class orchestrates the entire FSB rebuilding process. It manages a temporary
* workspace, extracts original audio data, replaces specified files, and integrates with the
* external 'fsbankcl.exe' tool to generate a new FSB file. A key feature is the binary search
* algorithm used to optimize Vorbis compression quality to fit the new FSB within the original
* file's size constraints.
*
* Key Features:
*  - Workspace Management: Creates and manages a temporary directory for all rebuilding operations.
*  - Audio Extraction and Replacement: Extracts all sub-sounds from the source FSB and replaces them with user-provided files.
*  - External Tool Integration: Securely executes 'fsbankcl.exe' to perform the actual FSB build process.
*  - Binary Search for Quality Optimization: Automatically finds the highest possible Vorbis quality that meets the original file size limit.
*  - File Patching: Replaces the original FSB data chunk within a larger .bank file with the newly generated FSB data.
*  - Robust Progress Reporting: Provides detailed progress updates throughout the multi-stage rebuild process.
*
* Technical Environment:
*  - Target Framework: .NET Framework 4.8
*  - Key Dependencies: Newtonsoft.Json, FMOD Core API
*  - External Tools: fsbankcl.exe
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
    /// <summary>
    /// Provides services for rebuilding FMOD Sound Bank (FSB) files.
    /// </summary>
    public class RebuildService
    {
        #region 1. Constants and Fields

        /// <summary>
        /// The executable name for the FMOD sound bank generation tool.
        /// </summary>
        private const string FsBankClExecutable = "fsbankcl.exe";

        /// <summary>
        /// A reference to the FMOD Core API system object.
        /// </summary>
        private readonly FMOD.System _coreSystem;

        /// <summary>
        /// A lock object to ensure thread-safe access to the FMOD Core API.
        /// </summary>
        private readonly object _coreSystemLock;

        /// <summary>
        /// A flag to indicate if a closing operation is in progress, used to gracefully cancel tasks.
        /// </summary>
        private volatile bool _isClosing = false;

        /// <summary>
        /// A reference to the extraction service for handling audio data extraction.
        /// </summary>
        private readonly ExtractionService _extractionService;

        #endregion

        #region 2. Initialization

        /// <summary>
        /// Initializes a new instance of the <see cref="RebuildService"/> class.
        /// </summary>
        /// <param name="coreSystem">The shared FMOD Core system instance.</param>
        /// <param name="syncLock">The lock object for synchronizing FMOD API calls.</param>
        /// <param name="extractionService">The service responsible for audio extraction tasks.</param>
        public RebuildService(FMOD.System coreSystem, object syncLock, ExtractionService extractionService)
        {
            _coreSystem = coreSystem;
            _coreSystemLock = syncLock;
            _extractionService = extractionService;
        }

        #endregion

        #region 3. Public Rebuild Method

        /// <summary>
        /// Asynchronously rebuilds an FSB container with specified audio replacements.
        /// </summary>
        /// <param name="targetNode">The <see cref="AudioDataNode"/> representing the target FSB to rebuild.</param>
        /// <param name="batchReplacements">A list of <see cref="BatchItem"/> objects specifying which sounds to replace.</param>
        /// <param name="finalSavePath">The file path to save the final rebuilt .bank or .fsb file.</param>
        /// <param name="options">The <see cref="RebuildOptions"/> for the new FSB, such as encoding format.</param>
        /// <param name="progress">An <see cref="IProgress{T}"/> instance to report progress updates.</param>
        /// <param name="forceOversize">A flag to allow saving the file even if it's larger than the original.</param>
        /// <param name="previousResult">An optional previous result to resume an oversized build without rebuilding.</param>
        /// <returns>A <see cref="RebuildResult"/> object containing the status and outcome of the operation.</returns>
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
            byte[] originalBankData = null;

            try
            {
                string rebuiltFsbPath;

                if (previousResult == null || string.IsNullOrEmpty(previousResult.TemporaryFsbPath))
                {
                    // Stage 1: Prepare the temporary workspace.
                    progress?.Report(new ProgressReport("[1/4 PREPARING] Creating temporary workspace...", 0));

                    var prepareProgressHandler = new Progress<ProgressReport>(report =>
                    {
                        int overallProgress = (int)(report.Percentage * 0.30);
                        progress?.Report(new ProgressReport($"[1/4 PREPARING] {report.Status}", overallProgress));
                    });

                    workspacePath = await SetupWorkspaceAsync(targetNode, prepareProgressHandler);

                    // Replace audio files in the workspace as specified by the user.
                    progress?.Report(new ProgressReport($"[1/4 PREPARING] Replacing {batchReplacements.Count} audio files in workspace...", 30));
                    await ReplaceAudioInWorkspaceAsync(workspacePath, batchReplacements, options);

                    rebuiltFsbPath = Path.Combine(workspacePath, "rebuilt.fsb");
                    string buildListPath = Path.Combine(workspacePath, "buildlist.txt");

                    // Pre-load original bank data into memory to free up file handles and prepare for patching.
                    progress?.Report(new ProgressReport("[OPTIMIZING] Preparing memory for build process...", 32));
                    originalBankData = await Utilities.ReadAllBytesAsync(targetNode.CachedAudio.SourcePath);

                    // Force garbage collection to ensure maximum available memory before starting the external process.
                    GC.Collect();
                    GC.WaitForPendingFinalizers();

                    // Determine the size of the original FSB chunk to use as a target for the new build.
                    long originalFsbSize = GetOriginalFsbLength(originalBankData, targetNode.FsbChunkOffset);
                    if (originalFsbSize <= 0)
                    {
                        progress?.Report(new ProgressReport("[ERROR] Could not determine original FSB size.", 30));
                        return new RebuildResult { Status = RebuildStatus.Failed, Message = "Could not determine original FSB size.", WorkspacePath = workspacePath };
                    }

                    // Stage 2: Build the new FSB file using fsbankcl.exe.
                    var buildProgressHandler = new Progress<ProgressReport>(report =>
                    {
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

                    originalBankData = await Utilities.ReadAllBytesAsync(targetNode.CachedAudio.SourcePath);
                }

                // Stage 3: Patch the original .bank file with the newly created FSB data.
                progress?.Report(new ProgressReport("[3/4 PATCHING] Writing new FSB data into the final file...", 95));
                await PatchFileWithNewFsbAsync(targetNode, rebuiltFsbPath, finalSavePath, originalBankData);

                // The original bank data is no longer needed; release the memory reference.
                originalBankData = null;

                // Stage 4: Finalize and clean up.
                progress?.Report(new ProgressReport("[4/4 CLEANUP] Finalizing operation...", 99));

                // Force another garbage collection cycle to clean up any remaining objects from the build process.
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
                // Ensure the memory reference is cleared even if an exception occurs.
                originalBankData = null;
            }
        }

        #endregion

        #region 4. Private Rebuild Workflow Methods

        /// <summary>
        /// Sets up a temporary workspace directory for the rebuild process.
        /// </summary>
        /// <param name="targetNode">The node containing information about the source FSB.</param>
        /// <param name="progress">An interface for reporting progress updates.</param>
        /// <returns>The path to the created workspace directory.</returns>
        private async Task<string> SetupWorkspaceAsync(AudioDataNode targetNode, IProgress<ProgressReport> progress)
        {
            var audioInfo = targetNode.CachedAudio;
            string sourcePath = audioInfo.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;

            // Create a unique, sanitized name for the workspace directory.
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

            // Copy the original FSB data from the source file into a temporary file in the workspace.
            string tempFsbPath = Path.Combine(workspacePath, "source.fsb");

            using (var sourceFs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true))
            using (var destFs = new FileStream(tempFsbPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true))
            {
                sourceFs.Seek(fsbOffset, SeekOrigin.Begin);
                byte[] headerBuffer = new byte[64];
                await sourceFs.ReadAsync(headerBuffer, 0, headerBuffer.Length);

                // Determine the full length of the FSB chunk.
                long lengthToRead = GetOriginalFsbLength(headerBuffer, 0);
                if (lengthToRead <= 64 || fsbOffset + lengthToRead > sourceFs.Length)
                {
                    lengthToRead = sourceFs.Length - fsbOffset;
                }

                sourceFs.Seek(fsbOffset, SeekOrigin.Begin);

                // Copy the FSB data in chunks to handle large files efficiently.
                byte[] buffer = new byte[81920];
                long totalCopied = 0;
                while (totalCopied < lengthToRead)
                {
                    int toRead = (int)Math.Min(buffer.Length, lengthToRead - totalCopied);
                    int read = await sourceFs.ReadAsync(buffer, 0, toRead);
                    if (read == 0)
                    {
                        break;
                    }
                    await destFs.WriteAsync(buffer, 0, read);
                    totalCopied += read;
                }
            }

            // Extract all original audio files and generate metadata in a background thread to keep the UI responsive.
            var buildData = await Task.Run(() =>
            {
                var localManifest = new FsbManifest();
                localManifest.SubSounds = new List<SubSoundManifestInfo>();
                var localBuildListPaths = new List<string>();

                int numSubSounds = 0;
                SOUND_TYPE buildType = SOUND_TYPE.UNKNOWN;

                // First, open the temporary FSB file to get the number of sub-sounds and format.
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

                // Loop through each sub-sound, extract it to a WAV file, and record its metadata.
                for (int i = 0; i < numSubSounds; i++)
                {
                    if (_isClosing)
                    {
                        break;
                    }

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

                                // Get all necessary metadata from the FMOD Sound object.
                                subSound.getLength(out uint lenBytes, TIMEUNIT.PCMBYTES);
                                subSound.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                                subSound.getDefaults(out float rate, out _);
                                subSound.getLoopPoints(out uint loopStart, TIMEUNIT.MS, out uint loopEnd, TIMEUNIT.MS);
                                subSound.getMode(out MODE mode);
                                subSound.getName(out string name, 256);

                                if (rate < 100)
                                {
                                    rate = 44100;
                                }

                                // Create a subdirectory for each sound to keep files organized.
                                string indexFolder = i.ToString("D3");
                                string subDirectoryPath = Path.Combine(audioSourcePath, indexFolder);
                                Directory.CreateDirectory(subDirectoryPath);

                                string fileNameOnly = Utilities.SanitizeFileName($"{name}.wav");
                                string fullWavPath = Path.Combine(subDirectoryPath, fileNameOnly);

                                // Write the decoded audio data to a WAV file.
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
                                        if (read == 0)
                                        {
                                            break;
                                        }
                                        wavFs.Write(buf, 0, (int)read);
                                        totalRead += read;
                                    }
                                }

                                localBuildListPaths.Add(fullWavPath);

                                // Add the sound's metadata to the manifest.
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
                        // Release FMOD handles immediately to prevent memory leaks in the loop.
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

            // Write the list of WAV file paths for fsbankcl.exe.
            string buildListFile = Path.Combine(workspacePath, "buildlist.txt");
            await Utilities.WriteAllTextAsync(buildListFile, string.Join(Environment.NewLine, buildData.Paths));

            // Write the metadata manifest to a JSON file.
            string manifestPath = Path.Combine(workspacePath, "manifest.json");
            await Utilities.WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(buildData.Manifest, Formatting.Indented));

            progress?.Report(new ProgressReport("Workspace ready.", 100));
            return workspacePath;
        }

        /// <summary>
        /// Replaces original audio files in the workspace with new user-provided files.
        /// </summary>
        /// <param name="workspacePath">The path to the workspace directory.</param>
        /// <param name="replacements">A list of items to replace.</param>
        /// <param name="options">The rebuild options, used to update the manifest.</param>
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
                    // Find the corresponding sound in the manifest.
                    var targetSubSound = manifest.SubSounds.FirstOrDefault(s => s.Index == item.TargetIndex);
                    if (targetSubSound == null)
                    {
                        continue;
                    }

                    // Determine the path where the original WAV was stored.
                    string targetWavPath = Path.Combine(audioSourcePath, targetSubSound.OriginalFileName);

                    // Get info from the new replacement file.
                    AudioInfo tempInfo;
                    lock (_coreSystemLock)
                    {
                        CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                        Utilities.CheckFmodResult(_coreSystem.createSound(item.NewFilePath, MODE.CREATESTREAM, ref exinfo, out newSound));
                        tempInfo = Utilities.GetAudioInfo(newSound, 0, item.NewFilePath, 0);
                        Utilities.SafeRelease(ref newSound);
                    }

                    // Overwrite the original WAV file with the new audio data.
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

            // Update the manifest with the new build format and save it.
            manifest.BuildFormat = options.EncodingFormat;
            await Utilities.WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(manifest, Formatting.Indented));
        }

        /// <summary>
        /// Runs fsbankcl.exe, using a binary search to find the optimal quality for a target file size.
        /// </summary>
        /// <param name="sourceAudioPath">Path to the buildlist.txt file.</param>
        /// <param name="outputPath">Path to save the final FSB file.</param>
        /// <param name="options">Rebuild options, including the encoding format.</param>
        /// <param name="targetSize">The target size in bytes for the new FSB.</param>
        /// <param name="progress">An interface for reporting progress updates.</param>
        /// <param name="forceOversize">If true, allows the final file to be larger than the target size.</param>
        /// <returns>A <see cref="RebuildResult"/> indicating the outcome.</returns>
        private async Task<RebuildResult> RunFsBankClWithSizeModeAsync_BinarySearch(
            string sourceAudioPath,
            string outputPath,
            RebuildOptions options,
            long targetSize,
            IProgress<ProgressReport> progress,
            bool forceOversize)
        {
            // Quality adjustment is only applicable for Vorbis encoding.
            bool canAdjustQuality = options.EncodingFormat == SOUND_TYPE.VORBIS;

            // If quality cannot be adjusted, perform a single build and check the size.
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
                    progress?.Report(new ProgressReport("Build failed. fsbankcl.exe may have encountered an error.", 10));
                    return new RebuildResult { Status = RebuildStatus.Failed, Message = "fsbankcl.exe build failed." };
                }

                // If the new file is too large and oversize is not forced, return a confirmation request.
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

                // If the file is smaller, pad it with null bytes to match the original size.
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

            // Perform a binary search to find the best quality that fits the target size.
            int minQuality = 0;
            int maxQuality = 100;
            int bestKnownQuality = -1;
            int attempts = 0;
            const int maxAttempts = 8; // Limit attempts to prevent infinite loops.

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

                // Build a temporary FSB with the current quality setting.
                long currentSize = await BuildAndGetSizeAsync(sourceAudioPath, tempBuildPath, options, midQuality, trialProgress);

                if (File.Exists(tempBuildPath))
                {
                    try
                    {
                        File.Delete(tempBuildPath);
                    }
                    catch
                    {
                        // Ignore deletion errors for the temp file.
                    }
                }

                // Adjust the search range based on the result.
                if (currentSize != -1 && currentSize <= targetSize)
                {
                    bestKnownQuality = midQuality;
                    minQuality = midQuality + 1; // Try for higher quality.
                }
                else
                {
                    maxQuality = midQuality - 1; // Quality is too high, reduce it.
                }
            }

            // If no suitable quality was found, the rebuild fails.
            if (bestKnownQuality == -1)
            {
                string msg = $"Could not find any quality that fits within {targetSize} bytes.";
                progress?.Report(new ProgressReport(msg, 100));
                return new RebuildResult { Status = RebuildStatus.Failed, Message = msg };
            }

            // Perform the final build using the best quality found.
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

            // Pad the final file if it is smaller than the target size.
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

        /// <summary>
        /// Patches a .bank file by replacing the old FSB data chunk with the new one.
        /// </summary>
        /// <param name="targetNode">The node containing original FSB information.</param>
        /// <param name="newFsbPath">The path to the newly built FSB file.</param>
        /// <param name="finalSavePath">The path to save the patched file.</param>
        /// <param name="originalBankData">The byte array of the original .bank or .fsb file.</param>
        private async Task PatchFileWithNewFsbAsync(AudioDataNode targetNode, string newFsbPath, string finalSavePath, byte[] originalBankData)
        {
            string sourcePath = targetNode.CachedAudio.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;
            byte[] newFsbData = await Utilities.ReadAllBytesAsync(newFsbPath);

            // If the source was a standalone FSB file, just save the new FSB data.
            if (fsbOffset == 0 && Path.GetExtension(sourcePath).ToLower() == ".fsb")
            {
                await Utilities.WriteAllBytesAsync(finalSavePath, newFsbData);
                return;
            }

            // Determine the length of the original FSB to know how much data to replace.
            long oldFsbLength = GetOriginalFsbLength(originalBankData, fsbOffset);

            // Construct the new file by combining the prefix, new FSB, and suffix from the original data.
            using (var fs = new FileStream(finalSavePath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096, useAsync: true))
            {
                // Write the part of the file before the FSB chunk.
                await fs.WriteAsync(originalBankData, 0, (int)fsbOffset);

                // Write the new FSB data.
                await fs.WriteAsync(newFsbData, 0, newFsbData.Length);

                // Write the part of the file after the original FSB chunk, if any.
                long suffixStart = fsbOffset + oldFsbLength;
                if (suffixStart < originalBankData.Length)
                {
                    await fs.WriteAsync(originalBankData, (int)suffixStart, (int)(originalBankData.Length - suffixStart));
                }
            }
        }

        #endregion

        #region 5. Private Helper Methods

        /// <summary>
        /// Builds an FSB file with a specific quality setting and returns its size.
        /// </summary>
        /// <param name="sourceAudioPath">The path to the buildlist.txt.</param>
        /// <param name="outputPath">The path for the output FSB.</param>
        /// <param name="options">The rebuild options.</param>
        /// <param name="quality">The quality setting to use for the build.</param>
        /// <param name="progress">An interface for reporting progress.</param>
        /// <returns>The size of the built file in bytes, or -1 if the build failed.</returns>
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
                // Rethrow critical execution failures.
                if (ex.Message.Contains("fsbankcl.exe failed") || ex.Message.Contains("Failed to execute"))
                {
                    throw;
                }
                // Log other exceptions for debugging but treat as a build failure.
                System.Diagnostics.Debug.WriteLine($"Build attempt failed: {ex.Message}");
            }

            return -1;
        }

        /// <summary>
        /// Asynchronously consumes the output stream of a process and reports progress.
        /// </summary>
        /// <param name="reader">The StreamReader for the process's output.</param>
        /// <param name="totalFiles">The total number of files being processed, for progress calculation.</param>
        /// <param name="progress">The progress reporting interface.</param>
        /// <param name="fullOutput">A StringBuilder to capture the full process output.</param>
        private async Task ConsumeStreamReaderAsync(StreamReader reader, int totalFiles, IProgress<ProgressReport> progress, StringBuilder fullOutput)
        {
            string line;
            while ((line = await reader.ReadLineAsync()) != null)
            {
                fullOutput.AppendLine(line);
                if (progress == null || totalFiles <= 0)
                {
                    continue;
                }

                line = line.Trim();
                // Parse progress from fsbankcl.exe output lines like "[1]: processing file.wav".
                if (line.StartsWith("[") && line.Contains("]:"))
                {
                    try
                    {
                        int endIndex = line.IndexOf("]:");
                        string numberStr = line.Substring(1, endIndex - 1);
                        if (int.TryParse(numberStr, out int currentIndex))
                        {
                            int percentage = (int)(((double)currentIndex + 1) / totalFiles * 100);
                            string status = $"[{currentIndex + 1}/{totalFiles}] {line.Substring(endIndex + 2).Trim()}";
                            progress.Report(new ProgressReport(status, percentage));
                        }
                    }
                    catch
                    {
                        // Fallback for unparsable lines.
                        progress.Report(new ProgressReport(line, -1));
                    }
                }
                else
                {
                    progress.Report(new ProgressReport(line, -1));
                }
            }
        }

        /// <summary>
        /// Executes the fsbankcl.exe tool with the specified arguments.
        /// </summary>
        /// <param name="sourceAudioPath">Path to the buildlist.txt file.</param>
        /// <param name="outputPath">Path to save the generated FSB file.</param>
        /// <param name="options">Rebuild options, including format and quality.</param>
        /// <param name="progress">An interface for reporting progress from the tool's output.</param>
        /// <returns>True if the process completed successfully; otherwise, false.</returns>
        private async Task<bool> RunFsBankClAsync(string sourceAudioPath, string outputPath, RebuildOptions options, IProgress<ProgressReport> progress)
        {
            // Determine the format argument for the command line tool.
            string formatArg;
            switch (options.EncodingFormat)
            {
                case SOUND_TYPE.VORBIS:
                    formatArg = "vorbis";
                    break;
                case SOUND_TYPE.FADPCM:
                    formatArg = "fadpcm";
                    break;
                case SOUND_TYPE.USER:
                default:
                    formatArg = "pcm";
                    break;
            }

            // Add the quality argument only if using Vorbis format.
            string qualityArg = "";
            if (options.EncodingFormat == SOUND_TYPE.VORBIS)
            {
                qualityArg = $"-q {options.Quality}";
            }

            try
            {
                var totalFiles = File.ReadLines(sourceAudioPath).Count();

                using (var process = new Process())
                {
                    // Configure the process start information.
                    process.StartInfo.FileName = FsBankClExecutable;
                    process.StartInfo.Arguments = $"-o \"{outputPath}\" -format {formatArg} {qualityArg} \"{sourceAudioPath}\"";
                    process.StartInfo.RedirectStandardOutput = true;
                    process.StartInfo.RedirectStandardError = true;
                    process.StartInfo.UseShellExecute = false;
                    process.StartInfo.CreateNoWindow = true;
                    process.StartInfo.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;

                    var processOutput = new StringBuilder();
                    var processError = new StringBuilder();

                    process.Start();

                    // Asynchronously read the standard output and standard error streams.
                    var outputTask = ConsumeStreamReaderAsync(process.StandardOutput, totalFiles, progress, processOutput);
                    var errorTask = ConsumeStreamReaderAsync(process.StandardError, -1, null, processError);

                    await Task.WhenAll(outputTask, errorTask);
                    await Task.Run(() => process.WaitForExit());

                    // If the process did not exit cleanly, throw an exception with the error details.
                    if (process.ExitCode != 0)
                    {
                        throw new Exception($"fsbankcl.exe failed with Exit Code {process.ExitCode}.\n[STDERR]: {processError}\n[STDOUT]: {processOutput}");
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                // Re-throw critical failures to be handled by the caller.
                if (ex.Message.Contains("fsbankcl.exe failed"))
                {
                    throw;
                }
                // Wrap other exceptions for context.
                System.Diagnostics.Debug.WriteLine($"An exception occurred while running fsbankcl.exe: {ex.Message}");
                throw new Exception($"Failed to execute build tool: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Gets the length of an FSB data chunk from its header within a larger byte array.
        /// </summary>
        /// <param name="bankData">The byte array of the container file (e.g., a .bank file).</param>
        /// <param name="fsbOffset">The starting offset of the FSB header within the byte array.</param>
        /// <returns>The total length of the FSB chunk in bytes.</returns>
        private long GetOriginalFsbLength(byte[] bankData, long fsbOffset)
        {
            // Ensure there is enough data to read the FSB header.
            if (fsbOffset + 0x14 > bankData.Length)
            {
                return FallbackGetFsbLength(bankData, fsbOffset);
            }

            try
            {
                // The total size of the FSB5 chunk is stored at offset 0x08 from the start of the header.
                uint totalChunkSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + 8));

                if (totalChunkSize > 0 && fsbOffset + totalChunkSize <= bankData.Length)
                {
                    // Perform a sanity check using other header fields.
                    uint sampleHeadersSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + 12));
                    uint dataSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + 16));

                    // The total size must be at least the size of headers and data combined.
                    if (totalChunkSize >= FsbSpecs.HeaderSize_FSB5 + sampleHeadersSize + dataSize)
                    {
                        return totalChunkSize;
                    }
                }
            }
            catch (Exception)
            {
                // If header parsing fails, fall back to scanning.
            }

            return FallbackGetFsbLength(bankData, fsbOffset);
        }

        /// <summary>
        /// A fallback method to determine FSB length by scanning for the next FSB header.
        /// </summary>
        /// <param name="bankData">The byte array of the container file.</param>
        /// <param name="fsbOffset">The starting offset of the FSB chunk.</param>
        /// <returns>The calculated length of the FSB chunk in bytes.</returns>
        private long FallbackGetFsbLength(byte[] bankData, long fsbOffset)
        {
            // The signature for an FSB5 header ("FSB5").
            byte[] signature = { 0x46, 0x53, 0x42, 0x35 };

            // Scan through the data to find the next occurrence of the FSB5 signature.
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

                // If the next signature is found, the length is the distance between the two headers.
                if (found)
                {
                    return i - fsbOffset;
                }
            }
            // If no subsequent header is found, assume the FSB extends to the end of the file.
            return bankData.Length - fsbOffset;
        }

        #endregion
    }
}