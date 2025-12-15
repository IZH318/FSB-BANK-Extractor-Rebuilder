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
using FMOD.Studio;
using Newtonsoft.Json;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI
    {
        /// <summary>
        /// Handles the Click event of the RebuildManagerContextMenuItem control.
        /// Verifies that the selected item is an FSB5 container before opening the Rebuild Manager.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private async void RebuildManagerContextMenuItem_Click(object sender, EventArgs e)
        {
            TreeNode selectedNode = treeViewInfo.SelectedNode;
            if (selectedNode == null) return;

            if (!File.Exists(FsBankClExecutable))
            {
                MessageBox.Show($"Rebuild tool '{FsBankClExecutable}' not found in the application directory.\nPlease place it alongside the extractor.", "Tool Not Found", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // Collect all audio items based on the user's selection (single audio or a container).
            List<AudioInfo> audioList = new List<AudioInfo>();
            AudioDataNode refNodeData = null;

            if (selectedNode.Tag is AudioDataNode singleAudio)
            {
                // The user selected a single audio file.
                audioList.Add(singleAudio.CachedAudio);
                refNodeData = singleAudio;
            }
            else if (selectedNode.Tag is NodeData)
            {
                // The user selected a container, so collect all child audio nodes recursively.
                void CollectAudio(TreeNode parent)
                {
                    foreach (TreeNode child in parent.Nodes)
                    {
                        if (child.Tag is AudioDataNode aNode)
                        {
                            audioList.Add(aNode.CachedAudio);
                            if (refNodeData == null) refNodeData = aNode;
                        }
                        if (child.Nodes.Count > 0) CollectAudio(child);
                    }
                }
                CollectAudio(selectedNode);
            }

            if (audioList.Count == 0 || refNodeData == null)
            {
                MessageBox.Show("No audio files found in selection to rebuild.", "Info", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            // Verify that the target FSB is version 5 before proceeding.
            char fsbVersion = GetFsbVersion(refNodeData.CachedAudio.SourcePath, refNodeData.FsbChunkOffset);
            if (fsbVersion != '5')
            {
                MessageBox.Show($"Rebuilding is only supported for FSB5 format files.\nThe selected container appears to be FSB version '{fsbVersion}'.", "Unsupported Format", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Construct a display name for the target to show in the Rebuild Manager.
            string bankName = Path.GetFileName(refNodeData.CachedAudio.SourcePath);
            string fsbName = "";

            // Find the parent FSB node to get the internal container name for a more detailed title.
            TreeNode parentNode = selectedNode;
            if (selectedNode.Tag is AudioDataNode) parentNode = selectedNode.Parent;

            if (parentNode != null && parentNode.Tag is FsbFileNode)
            {
                fsbName = parentNode.Text;
            }
            else if (selectedNode.Tag is FsbFileNode)
            {
                fsbName = selectedNode.Text;
            }

            string displayTargetName = string.IsNullOrEmpty(fsbName) ? bankName : $"{bankName} / {fsbName}";

            // Open the Rebuild Manager dialog with the collected audio items and shared FMOD system.
            using (var mgr = new RebuildManagerForm(displayTargetName, audioList, _coreSystem))
            {
                if (mgr.ShowDialog(this) == DialogResult.OK)
                {
                    // Retrieve the replacement batch and encoding options from the dialog.
                    var batchList = mgr.ResultBatchItems;
                    var options = mgr.ResultOptions;

                    if (batchList.Count == 0) return;

                    // Prompt the user for a save location for the new file.
                    SaveFileDialog sfd = new SaveFileDialog
                    {
                        Filter = "FMOD Files|*.bank;*.fsb",
                        FileName = bankName
                    };
                    if (sfd.ShowDialog(this) != DialogResult.OK) return;

                    // Execute the main rebuild and repack process.
                    ExecuteBatchRebuild(refNodeData, batchList, sfd.FileName, options);
                }
            }
        }

        /// <summary>
        /// Handles the Click event of the rebuildSoundContextMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void rebuildSoundContextMenuItem_Click(object sender, EventArgs e)
        {
            if (!(_currentSelection is AudioDataNode audioNode))
            {
                MessageBox.Show("Please select an audio file.", "Invalid Selection", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (!File.Exists(FsBankClExecutable))
            {
                MessageBox.Show($"Rebuild tool '{FsBankClExecutable}' not found.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // Verify that the target FSB is version 5 before proceeding.
            char fsbVersion = GetFsbVersion(audioNode.CachedAudio.SourcePath, audioNode.FsbChunkOffset);
            if (fsbVersion != '5')
            {
                MessageBox.Show($"Rebuilding is only supported for FSB5 format files.\nThe selected audio is from an FSB version '{fsbVersion}' container.", "Unsupported Format", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // Create a list containing only the selected audio item.
            var audioList = new List<AudioInfo> { audioNode.CachedAudio };
            string containerName = Path.GetFileName(audioNode.CachedAudio.SourcePath);

            // Open the Rebuild Manager in single-file mode using the shared FMOD system.
            using (var mgr = new RebuildManagerForm(containerName, audioList, _coreSystem))
            {
                if (mgr.ShowDialog(this) != DialogResult.OK) return;

                var batchList = mgr.ResultBatchItems;
                var options = mgr.ResultOptions;

                if (batchList.Count == 0) return;

                // Prompt the user for a save location.
                SaveFileDialog sfd = new SaveFileDialog
                {
                    Filter = "FMOD Files|*.bank;*.fsb",
                    FileName = containerName
                };

                if (sfd.ShowDialog(this) != DialogResult.OK) return;

                // Execute the rebuild process using the batch logic.
                ExecuteBatchRebuild(audioNode, batchList, sfd.FileName, options);
            }
        }

        /// <summary>
        /// Executes the batch rebuild process asynchronously.
        /// </summary>
        /// <param name="refNode">A reference audio node used to get source file information.</param>
        /// <param name="batchList">A list of items to be replaced.</param>
        /// <param name="savePath">The final output file path.</param>
        /// <param name="options">The encoding options for the rebuild.</param>
        private async void ExecuteBatchRebuild(AudioDataNode refNode, List<BatchItem> batchList, string savePath, RebuildOptions options)
        {
            SetUiState(false);
            _isWorking = true;
            _isScanning = false;
            progressBar.Style = ProgressBarStyle.Blocks; // Change from Marquee to Blocks.
            progressBar.Value = 0;
            lblStatus.Text = "[INITIALIZING] Starting rebuild process...";
            StopAudio();
            _scanStopwatch.Restart();

            // The logger is now only initialized if the verbose checkbox is checked.
            if (chkVerboseLog.Checked)
            {
                // ... (logging setup is unchanged) ...
            }

            bool success = false;
            string workspacePath = null;

            try
            {
                // Perform the core rebuild and repack operation.
                var (rebuildSuccess, path) = await PerformRebuildAndRepackAsync(refNode, batchList, savePath, options, (status, progress) =>
                {
                    // The UI status label and progress bar are always updated.
                    if (InvokeRequired)
                    {
                        BeginInvoke(new Action(() =>
                        {
                            lblStatus.Text = status;
                            progressBar.Value = Math.Min(progress, 100);
                        }));
                    }
                    else
                    {
                        lblStatus.Text = status;
                        progressBar.Value = Math.Min(progress, 100);
                    }

                    // Log the status update if logging is enabled.
                    _logger?.WriteRaw($"[STATUS] {status}");
                });

                success = rebuildSuccess;
                workspacePath = path;
            }
            catch (Exception ex)
            {
                // Unconditionally log critical errors, regardless of the checkbox state.
                await LogOperationErrorAsync("Rebuild Process", new[] { ("Batch Operation", ex) });
                MessageBox.Show($"Error during rebuild: {ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _isWorking = false;
                _scanStopwatch.Stop();

                // Clean up the temporary workspace directory.
                if (workspacePath != null && Directory.Exists(workspacePath))
                {
                    try { await Task.Run(() => Directory.Delete(workspacePath, true)); } catch { }
                }

                // Safely dispose the logger only if it was created.
                if (_logger != null) { _logger.Dispose(); _logger = null; }

                // Restore the UI to an idle state and show the result.
                progressBar.Style = ProgressBarStyle.Blocks;
                progressBar.Value = success ? 100 : 0;
                SetUiState(true);

                lblStatus.Text = success ? "[COMPLETE] Rebuild successful." : "[ERROR] Rebuild failed.";

                if (success)
                {
                    MessageBox.Show($"Rebuild Complete!\n\nSaved to: {savePath}", "Success", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    lblStatus.Text = "[READY] -> Waiting for next operation.";
                    progressBar.Value = 0;
                }
            }
        }

        #region Rebuild Helpers (Binary Search Implementation)

        /// <summary>
        /// Builds an FSB with a specified quality and returns its size.
        /// </summary>
        /// <param name="sourceAudioPath">The path to the source audio file or build list.</param>
        /// <param name="outputPath">The path for the output FSB file.</param>
        /// <param name="options">The rebuild options, excluding quality.</param>
        /// <param name="quality">The quality level (0-100) to use for the build.</param>
        /// <param name="progressReporter">A callback to report detailed progress updates with percentage.</param>
        /// <returns>The size of the built FSB in bytes, or -1 on failure.</returns>
        private async Task<long> BuildAndGetSizeAsync(string sourceAudioPath, string outputPath, RebuildOptions options, int quality, Action<string, int> progressReporter)
        {
            var tempOptions = new RebuildOptions
            {
                EncodingFormat = options.EncodingFormat,
                Quality = quality
            };

            // Report the current attempt to the user.
            progressReporter($"Optimizing quality (trial at {quality}%)", -1); // -1 indicates progress bar should not change.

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
                // If it's a critical tool failure, propagate the exception to stop the process and log it.
                if (ex.Message.Contains("fsbankcl.exe failed") || ex.Message.Contains("Failed to execute"))
                {
                    throw;
                }
                // Otherwise, treat this as a build failure for this specific quality setting.
                Debug.WriteLine($"Build attempt failed: {ex.Message}");
            }

            progressReporter($"Build failed at quality {quality}%", -1);
            return -1;
        }

        /// <summary>
        /// Finds the optimal quality to build an FSB that fits a target size using a binary search.
        /// </summary>
        /// <param name="sourceAudioPath">The path to the source audio file or build list.</param>
        /// <param name="outputPath">The path for the final output FSB file.</param>
        /// <param name="options">The rebuild options.</param>
        /// <param name="targetSize">The maximum allowed size for the output FSB.</param>
        /// <param name="progressReporter">A callback to report detailed progress updates with percentage.</param>
        /// <returns>true if a successful build matching the size constraint was created; otherwise, false.</returns>
        private async Task<bool> RunFsBankClWithSizeModeAsync_BinarySearch(string sourceAudioPath, string outputPath, RebuildOptions options, long targetSize, Action<string, int> progressReporter)
        {
            // The quality parameter is only supported for VORBIS format in fsbankcl.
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

                // If the new file is larger, confirm with the user before proceeding.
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
                int searchProgress = (int)((float)attempts / 7 * 100); // Binary search on 0-100 takes max 7-8 steps.

                int midQuality = minQuality + (maxQuality - minQuality) / 2;
                string tempBuildPath = outputPath + ".tmp";

                long currentSize = await BuildAndGetSizeAsync(sourceAudioPath, tempBuildPath, options, midQuality, (s, p) => {
                    progressReporter(s, searchProgress); // Pass through the status message and calculated progress.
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
                progressReporter($"Final build with quality {bestKnownQuality} failed or exceeded size.", 95);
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

        #endregion

        /// <summary>
        /// Manages the entire process of rebuilding an FSB and patching it back into the source file for single or batch replacements.
        /// </summary>
        /// <param name="targetNode">The node containing information about the original file.</param>
        /// <param name="batchReplacements">A list of audio files to replace within the FSB.</param>
        /// <param name="finalSavePath">The path where the final modified file will be saved.</param>
        /// <param name="options">The encoding options for the new FSB.</param>
        /// <param name="progressReporter">A callback to report detailed progress updates with percentage.</param>
        /// <returns>A tuple containing a success flag and the path to the temporary workspace.</returns>
        private async Task<(bool Success, string WorkspacePath)> PerformRebuildAndRepackAsync(
            AudioDataNode targetNode,
            List<BatchItem> batchReplacements,
            string finalSavePath,
            RebuildOptions options,
            Action<string, int> progressReporter)
        {
            string workspacePath = null;

            try
            {
                // Phase 1: Workspace Setup (0% -> 30%).
                progressReporter("[1/4 PREPARING] Creating temporary workspace...", 0);
                workspacePath = await SetupWorkspaceAsync(targetNode, (subStatus, subProgress) =>
                {
                int overallProgress = (int)(subProgress * 0.30); // Maps 0-100% of this phase to 0-30% of total.
                    progressReporter($"[1/4 PREPARING] {subStatus}", overallProgress);
                });
                _tempDirectories.Add(workspacePath);

                progressReporter($"[1/4 PREPARING] Replacing {batchReplacements.Count} audio files in workspace...", 30);
                await ReplaceAudioInWorkspaceAsync(workspacePath, batchReplacements, options);

                // Phase 2: Building FSB and Optimizing Size (30% -> 90%).
                string rebuiltFsbPath = Path.Combine(workspacePath, "rebuilt.fsb");
                string buildListPath = Path.Combine(workspacePath, "buildlist.txt");
                byte[] originalBankData = await ReadAllBytesAsync(targetNode.CachedAudio.SourcePath);
                long originalFsbSize = GetOriginalFsbLength(originalBankData, targetNode.FsbChunkOffset);
                if (originalFsbSize <= 0)
                {
                    progressReporter("[ERROR] Could not determine original FSB size.", 30);
                    return (false, workspacePath);
                }

                bool buildSuccess = await RunFsBankClWithSizeModeAsync_BinarySearch(buildListPath, rebuiltFsbPath, options, originalFsbSize, (subStatus, subProgress) =>
                {
                    int overallProgress = 30 + (int)(subProgress * 0.60); // Maps 0-100% of this phase to 30-90% of total.
                    progressReporter($"[2/4 BUILDING] {subStatus}", overallProgress);
                });
                if (!buildSuccess)
                {
                    progressReporter("[ERROR] Failed to build new FSB within size constraints.", 90);
                    return (false, workspacePath);
                }

                // Phase 3: Patching File (90% -> 99%).
                progressReporter("[3/4 PATCHING] Writing new FSB data into the final file...", 95);
                await PatchFileWithNewFsbAsync(targetNode, rebuiltFsbPath, finalSavePath, originalBankData);

                // Phase 4: Cleanup (99% -> 100%).
                progressReporter("[4/4 CLEANUP] Finalizing operation...", 99);

                return (true, workspacePath);
            }
            catch (Exception ex)
            {
                progressReporter($"[ERROR] {ex.Message}", 100);
                throw;
            }
        }

        /// <summary>
        /// Sets up a temporary workspace by extracting all sub-sounds from the target FSB.
        /// This method uses a stream-based copy to avoid loading the entire source file into RAM.
        /// To prevent potential memory leaks with certain codecs (e.g., Vorbis, FADPCM), it opens and closes a new FMOD Sound handle for each sub-sound being extracted.
        /// </summary>
        private async Task<string> SetupWorkspaceAsync(AudioDataNode targetNode, Action<string, int> progressReporter)
        {
            var audioInfo = targetNode.CachedAudio;
            string sourcePath = audioInfo.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;

            string workspaceName = FileHelper.SanitizeFileName($"{Path.GetFileName(sourcePath)}_{fsbOffset}");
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

            // 1. Copy the target FSB chunk to a temporary file using a stream to avoid high RAM usage.
            string tempFsbPath = Path.Combine(workspacePath, "source.fsb");
            using (var sourceFs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true))
            using (var destFs = new FileStream(tempFsbPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true))
            {
                // Calculate the exact size of the FSB chunk.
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

            // 2. Extract each sub-sound using a fresh FMOD handle per file to clear internal decoder caches.
            var manifest = await Task.Run(async () =>
            {
                var localManifest = new FsbManifest();
                var subSoundInfos = new List<SubSoundManifestInfo>();

                // Get the total number of subsounds and the build format with a quick initial read.
                int numSubSounds = 0;
                SOUND_TYPE buildType = SOUND_TYPE.UNKNOWN;
                {
                    Sound tempSound = new Sound();
                    try
                    {
                        lock (_coreSystemLock)
                        {
                            CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                            if (_coreSystem.createSound(tempFsbPath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out tempSound) == RESULT.OK)
                            {
                                tempSound.getNumSubSounds(out numSubSounds);
                                if (numSubSounds == 0) numSubSounds = 1;

                                // Get build format from the first sub-sound.
                                Sound firstSub = new Sound();
                                if (numSubSounds > 1) tempSound.getSubSound(0, out firstSub);
                                else firstSub = tempSound;

                                firstSub.getFormat(out buildType, out _, out _, out _);

                                // Clean up the temporary handles.
                                if (firstSub.hasHandle() && firstSub.handle != tempSound.handle) firstSub.release();
                            }
                        }
                    }
                    finally
                    {
                        SafeRelease(ref tempSound);
                    }
                }

                localManifest.BuildFormat = buildType;

                // Loop through and extract each sub-sound.
                for (int i = 0; i < numSubSounds; i++)
                {
                    if (_isClosing) break;

                    int subProgress = 15 + (int)(((float)(i + 1) / numSubSounds) * 80);
                    progressReporter($"Extracting original sound {i + 1}/{numSubSounds}...", subProgress);

                    Sound currentFsb = new Sound();
                    Sound subSound = new Sound();

                    try
                    {
                        lock (_coreSystemLock)
                        {
                            CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                            RESULT res = _coreSystem.createSound(
                                tempFsbPath,
                                MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS,
                                ref exinfo,
                                out currentFsb);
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

                                if (rate < 100) rate = 44100; // Safety check for frequency.

                                // Prepare the output directory and file path.
                                string indexFolder = i.ToString("D3");
                                string subDirectoryPath = Path.Combine(audioSourcePath, indexFolder);
                                Directory.CreateDirectory(subDirectoryPath);

                                string fileNameOnly = FileHelper.SanitizeFileName($"{name}.wav");
                                string fullWavPath = Path.Combine(subDirectoryPath, fileNameOnly);

                                using (FileStream wavFs = new FileStream(fullWavPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096))
                                {
                                    byte[] header = CreateWavHeader((int)lenBytes, (int)rate, ch, bits > 0 ? bits : 16, fmt == SOUND_FORMAT.PCMFLOAT);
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
                        // Release all handles for this iteration to force FMOD to dump all decode buffers.
                        lock (_coreSystemLock)
                        {
                            if (subSound.hasHandle() && subSound.handle != currentFsb.handle) subSound.release();
                            SafeRelease(ref currentFsb);
                        }
                    }
                }

                localManifest.SubSounds = subSoundInfos;
                return localManifest;
            });

            progressReporter("Generating build files...", 95);

            string buildListFile = Path.Combine(workspacePath, "buildlist.txt");
            await WriteAllTextAsync(buildListFile, string.Join(Environment.NewLine, buildListPaths));

            string manifestPath = Path.Combine(workspacePath, "manifest.json");
            await WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(manifest, Formatting.Indented));

            progressReporter("Workspace ready.", 100);
            return workspacePath;
        }

        /// <summary>
        /// Replaces multiple audio files in the workspace based on the provided batch list.
        /// </summary>
        /// <param name="workspacePath">The path to the temporary workspace directory.</param>
        /// <param name="replacements">A list of items to replace.</param>
        /// <param name="options">The rebuild options, used to update the manifest.</param>
        private async Task ReplaceAudioInWorkspaceAsync(string workspacePath, List<BatchItem> replacements, RebuildOptions options)
        {
            string manifestPath = Path.Combine(workspacePath, "manifest.json");
            var manifestText = await ReadAllTextAsync(manifestPath);
            var manifest = JsonConvert.DeserializeObject<FsbManifest>(manifestText);

            string audioSourcePath = Path.Combine(workspacePath, "AudioSource");

            // Initialize a reusable FMOD Sound object for efficiency.
            Sound newSound = new Sound();
            CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };

            try
            {
                foreach (var item in replacements)
                {
                    // Find the sub-sound in the manifest by its index.
                    var targetSubSound = manifest.SubSounds.FirstOrDefault(s => s.Index == item.TargetIndex);
                    if (targetSubSound == null) continue;

                    string targetWavPath = Path.Combine(audioSourcePath, targetSubSound.OriginalFileName);

                    // Open the user's replacement file using FMOD to ensure format compatibility.
                    lock (_coreSystemLock)
                    {
                        CheckFmodResult(_coreSystem.createSound(item.NewFilePath, MODE.CREATESTREAM, ref exinfo, out newSound));
                    }

                    // Extract the new audio as a standard WAV file, overwriting the original in the workspace.
                    var tempInfo = GetAudioInfo(newSound, 0, item.NewFilePath, 0);
                    await ExtractSingleWavAsync(tempInfo, targetWavPath);

                    lock (_coreSystemLock)
                    {
                        SafeRelease(ref newSound);
                    }
                }
            }
            finally
            {
                SafeRelease(ref newSound);
            }

            // Update the manifest with the new build format.
            manifest.BuildFormat = options.EncodingFormat;
            await WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(manifest, Formatting.Indented));
        }

        /// <summary>
        /// Executes the fsbankcl.exe command-line tool with the specified arguments.
        /// </summary>
        /// <param name="sourceAudioPath">The path to the source audio or build list.</param>
        /// <param name="outputPath">The path for the output FSB file.</param>
        /// <param name="options">The rebuild options containing format and quality.</param>
        /// <returns>true if the process completes successfully; otherwise, throws an exception.</returns>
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

                    string output = outputTask.Result;
                    string error = errorTask.Result;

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
                Debug.WriteLine($"An exception occurred while running fsbankcl.exe: {ex.Message}");
                throw new Exception($"Failed to execute build tool: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Patches a source file (.bank or .fsb) with the newly generated FSB data.
        /// </summary>
        /// <param name="targetNode">The node containing information about the original file.</param>
        /// <param name="newFsbPath">The path to the newly built FSB file.</param>
        /// <param name="finalSavePath">The path where the final modified file will be saved.</param>
        /// <param name="originalBankData">The byte array of the original source file.</param>
        private async Task PatchFileWithNewFsbAsync(
            AudioDataNode targetNode,
            string newFsbPath,
            string finalSavePath,
            byte[] originalBankData)
        {
            string sourcePath = targetNode.CachedAudio.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;
            byte[] newFsbData = await ReadAllBytesAsync(newFsbPath);

            if (fsbOffset == 0 && Path.GetExtension(sourcePath).Equals(".fsb", StringComparison.OrdinalIgnoreCase))
            {
                await WriteAllBytesAsync(finalSavePath, newFsbData);
                return;
            }

            long oldFsbLength = GetOriginalFsbLength(originalBankData, fsbOffset);

            using (var fs = new FileStream(finalSavePath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, true))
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

        /// <summary>
        /// Gets the length of the original FSB data chunk from the FSB header.
        /// </summary>
        /// <param name="bankData">The byte array of the source file.</param>
        /// <param name="fsbOffset">The starting offset of the FSB chunk.</param>
        /// <returns>The length of the FSB chunk in bytes.</returns>
        private long GetOriginalFsbLength(byte[] bankData, long fsbOffset)
        {
            if (fsbOffset + 0x14 > bankData.Length)
            {
                return FallbackGetFsbLength(bankData, fsbOffset);
            }

            try
            {
                uint totalChunkSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + FsbSpecs.Offset_0x08));
                if (totalChunkSize > 0 && fsbOffset + totalChunkSize <= bankData.Length)
                {
                    uint sampleHeadersSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + FsbSpecs.Offset_0x0C));
                    uint dataSize = BitConverter.ToUInt32(bankData, (int)(fsbOffset + FsbSpecs.Offset_0x10));
                    if (totalChunkSize >= FsbSpecs.HeaderSize_FSB5 + sampleHeadersSize + dataSize)
                    {
                        return totalChunkSize;
                    }
                }
            }
            catch
            {
                // ignore and fall back
            }

            return FallbackGetFsbLength(bankData, fsbOffset);
        }

        /// <summary>
        /// Provides a fallback method to determine FSB length by searching for the next FSB signature.
        /// </summary>
        /// <param name="bankData">The byte array of the source file.</param>
        /// <param name="fsbOffset">The starting offset of the FSB chunk.</param>
        /// <returns>The calculated length of the FSB chunk.</returns>
        private long FallbackGetFsbLength(byte[] bankData, long fsbOffset)
        {
            byte[] signature = { 0x46, 0x53, 0x42, 0x35 }; // "FSB5"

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
    }
}


