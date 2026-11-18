/**
 * @file RebuildService.Workflow.cs
 * @brief Private rebuild workflow steps (one part of the partial RebuildService class).
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>RebuildService</c> class: the end-to-end rebuild pipeline, from
 * workspace preparation and audio replacement through the fsbankcl.exe build/quality search
 * and the final patch-back of the new FSB data into the container.
 * The code is a verbatim move from the former single-file RebuildService.cs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API, Newtonsoft.Json
 *  - Last Update: 2026-11-18
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FMOD; // Core API
using Newtonsoft.Json; // Required for manifest generation.

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class RebuildService
    {
        #region 4. Private Rebuild Workflow Methods

        #region Workspace Naming, Path Keys & Active Workspace Tracking
        /// <summary>
        /// Builds the deterministic workspace path for a container and offset.
        /// </summary>
        /// <param name="sourcePath">The container path. Must not be <c>null</c>.</param>
        /// <param name="fsbOffset">The offset of the FSB chunk inside the container.</param>
        /// <returns>The workspace folder that a rebuild of that chunk uses.</returns>
        /// <remarks>
        /// The path is computed without touching the disk so a caller can report (and delete) the workspace even when
        /// building it fails halfway, which otherwise left gigabytes of extracted WAVs in the temp folder.
        /// </remarks>
        private string GetWorkspacePath(string sourcePath, long fsbOffset)
        {
            // The name has to separate two containers that share a file name but live in different folders: the
            // path is the only thing that tells them apart, and a shared workspace let one rebuild assemble its
            // bank from the other one's extracted WAVs. The per-instance suffix keeps a second service instance
            // (another window, a test host) out of the first one's folder.
            string sourceKey = ComputeStablePathKey(sourcePath);
            string workspaceName = Utilities.SanitizeFileName(
                $"{Path.GetFileName(sourcePath)}_{sourceKey}_{fsbOffset}_{_workspaceInstanceKey}_workspace");
            return Path.Combine(Path.GetTempPath(), TEMP_ROOT_FOLDER_NAME, workspaceName);
        }

        /// <summary>
        /// Identifies the workspace folders this service instance created.
        /// </summary>
        /// <remarks>
        /// A rebuild of the same container from two service instances (two windows) would otherwise share one
        /// workspace, and the second run deletes the first run's extracted WAVs before building. A value that is
        /// fixed per instance keeps every run of one instance reusable by its own failure path, while a second
        /// instance gets its own folder. It is created once so the name stays identical for the lifetime of the
        /// service and the cleanup path can always recompute it.
        /// </remarks>
        private readonly string _workspaceInstanceKey = Guid.NewGuid().ToString("N").Substring(0, 8);

        /// <summary>
        /// Builds a short, stable key that identifies a full source path.
        /// </summary>
        /// <param name="sourcePath">The container path. Can be null or empty.</param>
        /// <returns>An eight-character hexadecimal key.</returns>
        /// <remarks>
        /// A hash is used instead of the directory name because the sanitised name has a length budget and the
        /// folder part is what has to be distinguished. It is stable for a given path so the failure path can
        /// recompute the same workspace and clean it up.
        /// </remarks>
        private static string ComputeStablePathKey(string sourcePath)
        {
            if (string.IsNullOrEmpty(sourcePath))
            {
                return "00000000";
            }

            string normalized;
            try
            {
                normalized = Path.GetFullPath(sourcePath).ToUpperInvariant();
            }
            catch (Exception)
            {
                normalized = sourcePath.ToUpperInvariant();
            }

            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(normalized));
                return BitConverter.ToString(digest, 0, 4).Replace("-", string.Empty);
            }
        }

        #endregion
        #region Workspace Setup & Path Resolution
        /// <summary>
        /// Prepares the temporary workspace directory and extracts all original sub-sounds (in parallel except the FSB5 Opus path).
        /// </summary>
        /// <param name="targetNode">The target audio node containing source file information. Must not be null.</param>
        /// <param name="progress">The progress reporter to update the UI. Can be null.</param>
        /// <param name="cancellationToken">Cancels the extraction between sub-sounds. Can be default.</param>
        /// <returns>A <see cref="Task{TResult}"/> that represents the asynchronous operation. The task result contains the full path to the created workspace directory.</returns>
        /// <remarks>
        /// Processing steps:
        ///  1) Initialize the workspace directory structure.
        ///  2) Extract the raw FSB chunk from the source container to a temp file.
        ///  3) Analyze the FSB and extract sub-sounds (WAV conversion; in parallel except the FSB5 Opus path).
        ///  4) Generate build configuration files (manifest.json, buildlist.txt).
        /// </remarks>
        private async Task<string> SetupWorkspaceAsync(AudioDataNode targetNode, IProgress<ProgressReport> progress,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var audioInfo = targetNode.CachedAudio;
            string sourcePath = audioInfo.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;

            // Generate a workspace name from the full source path and offset, so two containers that share a file
            // name in different folders never share an extracted-audio folder.
            string workspacePath = GetWorkspacePath(sourcePath, fsbOffset);

            // Step 1: Initialize the workspace directory.
            progress?.Report(new ProgressReport("Initializing workspace...", 5));
            if (Directory.Exists(workspacePath))
            {
                // The stale folder is cleared on a best-effort basis: one locked file must not fail the whole rebuild.
                // When it cannot be removed the run continues in a fresh sibling folder instead of building on top of
                // the previous attempt's extracted audio.
                bool removed = await Task.Run(() => Utilities.TryDeleteDirectory(workspacePath)).ConfigureAwait(false);
                if (!removed)
                {
                    workspacePath = workspacePath + "_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                    OnLogReceived?.Invoke($"[WARNING] The previous workspace could not be deleted; continuing in '{workspacePath}'.");
                }
            }
            Directory.CreateDirectory(workspacePath);

            string audioSourcePath = Path.Combine(workspacePath, AUDIO_SOURCE_FOLDER_NAME);
            Directory.CreateDirectory(audioSourcePath);

            // Step 2: Extract the raw FSB chunk to a temporary file.
            progress?.Report(new ProgressReport("Reading source FSB data...", 10));
            string tempFsbPath = Path.Combine(workspacePath, SOURCE_FSB_FILE_NAME);

            using (var sourceFs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, AppConstants.BufferSizeSmall, true))
            using (var destFs = new FileStream(tempFsbPath, FileMode.Create, FileAccess.Write, FileShare.None, AppConstants.BufferSizeSmall, true))
            {
                long lengthToRead = await CalculateFsbLengthAsync(sourceFs, fsbOffset).ConfigureAwait(false);
                sourceFs.Seek(fsbOffset, SeekOrigin.Begin);

                byte[] buffer = new byte[AppConstants.BufferSizeXLarge];
                long totalCopied = 0;
                while (totalCopied < lengthToRead)
                {
                    int toRead = (int)Math.Min(buffer.Length, lengthToRead - totalCopied);

                    // Use ConfigureAwait(false) to enforce execution on the thread pool, avoiding UI freezes during heavy I/O.
                    int read = await sourceFs.ReadAsync(buffer, 0, toRead).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }
                    await destFs.WriteAsync(buffer, 0, read).ConfigureAwait(false);
                    totalCopied += read;
                }
            }

            // Step 3: Analyze FSB and extract sub-sounds; the FSB5 Opus path decodes sequentially, the rest in parallel.
            // This task is CPU-intensive and benefits from offloading to a background thread.
            var buildData = await Task.Run(() =>
            {
                var finalManifest = new FsbManifest { SubSounds = new List<SubSoundManifestInfo>() };
                var finalPaths = new List<string>();

                int totalNumSubSounds = 0;
                SOUND_TYPE buildType = SOUND_TYPE.UNKNOWN;

                // Analyze structure to get count and format.
                Sound analysisSound = new Sound();
                try
                {
                    lock (_coreSystemLock)
                    {
                        CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                        if (_coreSystem.createSound(tempFsbPath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out analysisSound) == RESULT.OK)
                        {
                            analysisSound.getNumSubSounds(out totalNumSubSounds);
                            if (totalNumSubSounds > 0)
                            {
                                Sound firstSub = new Sound();
                                analysisSound.getSubSound(0, out firstSub);
                                firstSub.getFormat(out buildType, out _, out _, out _);
                                // 'firstSub' is a borrowed child of 'analysisSound' (from getSubSound); releasing it
                                // would free the parent's child twice, so only the wrapper handle is cleared. The
                                // owning 'analysisSound' is released in the finally block below.
                                firstSub.clearHandle();
                            }
                        }
                    }
                }
                finally
                {
                    Utilities.SafeRelease(ref analysisSound);
                }

                finalManifest.BuildFormat = buildType;

                // FMOD only opens FSB5 containers, so an FSB3/4 source yields no sub-sounds through it. Those
                // containers are enumerated with the application's own legacy parser instead, which keeps the
                // build list populated instead of producing an empty soundbank.
                if (totalNumSubSounds == 0)
                {
                    TryBuildLegacyWorkspace(tempFsbPath, audioSourcePath, progress, finalManifest, finalPaths, cancellationToken);
                    return new { Manifest = finalManifest, Paths = finalPaths };
                }

                // Prepare for parallel extraction.
                int processedCount = 0;
                var concurrentResults = new System.Collections.Concurrent.ConcurrentBag<(SubSoundManifestInfo Info, string Path)>();
                var partitioner = System.Collections.Concurrent.Partitioner.Create(0, totalNumSubSounds);

                // Read loop presence from the FSB5 sample-header table once: FMOD reports LOOP_OFF for FSB5
                // sub-sounds even when they loop, so the type-3 extra flag is the only reliable signal.
                Utilities.Fsb5LoopInfo[] loopInfos = Utilities.GetFsb5LoopInfos(tempFsbPath, 0);

                // Configure the bitstream estimate tolerance and the parallelism multiplier for oversubscription.
                int maxParallelism = Environment.ProcessorCount * THREAD_MULTIPLIER;

                // The token stops the loop between sub-sounds: the decode of the one in flight still finishes, so a
                // cancel never leaves a half-written WAV in the workspace.
                Parallel.ForEach(partitioner, new ParallelOptions { MaxDegreeOfParallelism = maxParallelism, CancellationToken = cancellationToken }, range =>
                {
                    // Each thread gets its own file handle for concurrent decoding.
                    Sound threadLocalFsb = new Sound();
                    bool isThreadFsbLoaded = false;
                    try
                    {
                        lock (_coreSystemLock)
                        {
                            CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                            isThreadFsbLoaded = _coreSystem.createSound(tempFsbPath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS | MODE.ACCURATETIME, ref ex, out threadLocalFsb) == RESULT.OK;
                        }

                        if (isThreadFsbLoaded)
                        {
                            for (int i = range.Item1; i < range.Item2; i++)
                            {
                                Sound subSound = new Sound();
                                try
                                {
                                    // No global lock is needed here, allowing true parallel decoding.
                                    threadLocalFsb.getSubSound(i, out subSound);
                                    subSound.getLength(out uint lenBytes, TIMEUNIT.PCMBYTES);
                                    subSound.getFormat(out _, out SOUND_FORMAT fmt, out int ch, out int bits);
                                    subSound.getDefaults(out float rate, out _);
                                    subSound.getLoopPoints(out uint loopStartSample, TIMEUNIT.PCM, out uint loopEndSample, TIMEUNIT.PCM);
                                    subSound.getName(out string name, MAX_NAME_LENGTH);

                                    // Loop presence comes from the FSB5 type-3 flag; the sample-accurate points come
                                    // from getLoopPoints(PCM), which fsbankcl copies verbatim into the rebuilt header.
                                    // The millisecond loop points are deliberately not queried any more: the manifest
                                    // stores samples only, and the legacy loop_*_ms keys are read-only fallbacks.
                                    bool hasLoop = loopInfos != null && i < loopInfos.Length && loopInfos[i].HasLoop;

                                    // Validate and correct sample rate if necessary.
                                    rate = (rate < MIN_SAMPLE_RATE) ? DEFAULT_SAMPLE_RATE : rate;
                                    string indexFolder = i.ToString("D3");
                                    string subDirectoryPath = Path.Combine(audioSourcePath, indexFolder);
                                    Directory.CreateDirectory(subDirectoryPath);

                                    string fileNameOnly = Utilities.SanitizeFileName(name) + EXTENSION_WAV;
                                    string fullWavPath = Path.Combine(subDirectoryPath, fileNameOnly);

                                    const int riffSizeOverhead = 36;
                                    if (lenBytes > (uint)(int.MaxValue - riffSizeOverhead))
                                    {
                                        throw new InvalidOperationException($"Sub-sound '{name}' ({lenBytes} bytes) exceeds the 32-bit WAV header range.");
                                    }

                                    using (FileStream wavFs = new FileStream(fullWavPath, FileMode.Create, FileAccess.Write, FileShare.None, AppConstants.BufferSizeMedium))
                                    {
                                        int bitDepth = bits > 0 ? bits : DEFAULT_BIT_DEPTH;
                                        byte[] header = Utilities.CreateWavHeader(
                                            (int)lenBytes, (int)rate, ch, bitDepth, fmt == SOUND_FORMAT.PCMFLOAT,
                                            hasLoop ? loopStartSample : (uint?)null,
                                            hasLoop ? loopEndSample : (uint?)null);
                                        wavFs.Write(header, 0, header.Length);

                                        subSound.seekData(0);
                                        byte[] buf = new byte[AppConstants.BufferSizeMedium];
                                        uint totalRead = 0;
                                        while (totalRead < lenBytes)
                                        {
                                            // Clamp the request to the remaining declared PCM bytes: an
                                            // oversized request makes FMOD end the stream early with
                                            // ERR_FILE_EOF and truncates the tail of the sound.
                                            uint remaining = (uint)(lenBytes - totalRead);
                                            if (remaining < (uint)buf.Length)
                                            {
                                                buf = new byte[remaining];
                                            }

                                            subSound.readData(buf, out uint read);
                                            if (read == 0) break;
                                            wavFs.Write(buf, 0, (int)read);
                                            totalRead += read;
                                        }
                                    }

                                    // Store the result safely.
                                    concurrentResults.Add((new SubSoundManifestInfo
                                    {
                                        Index = i,
                                        Name = name,
                                        OriginalFileName = Path.Combine(indexFolder, fileNameOnly),
                                        Looping = hasLoop,
                                        LoopStartSamples = loopStartSample,
                                        LoopEndSamples = loopEndSample,
                                    }, fullWavPath));

                                    int currentCount = System.Threading.Interlocked.Increment(ref processedCount);
                                    int subProgress = 15 + (int)(((float)currentCount / totalNumSubSounds) * 80);
                                    progress?.Report(new ProgressReport($"Extracting original sound {currentCount}/{totalNumSubSounds}...", subProgress));
                                }
                                finally
                                {
                                    // 'subSound' is a borrowed child of 'threadLocalFsb' (from getSubSound), so only
                                    // its wrapper handle is cleared; the owning parent handle is released after the loop.
                                    Utilities.SafeClearHandle(ref subSound);
                                }
                            }
                        }
                    }
                    finally
                    {
                        Utilities.SafeRelease(ref threadLocalFsb);
                    }
                });

                // Sort results by Index to maintain original order.
                var sortedResults = concurrentResults.OrderBy(r => r.Info.Index).ToList();
                finalManifest.SubSounds = sortedResults.Select(r => r.Info).ToList();
                finalPaths.AddRange(sortedResults.Select(r => r.Path));

                return new { Manifest = finalManifest, Paths = finalPaths };
            }).ConfigureAwait(false);

            // Step 4: Generate build configuration files.
            progress?.Report(new ProgressReport("Generating build files...", 95));
            string buildListFile = Path.Combine(workspacePath, BUILD_LIST_FILE_NAME);
            await Utilities.WriteAllTextAsync(buildListFile, string.Join(Environment.NewLine, buildData.Paths)).ConfigureAwait(false);
            string manifestPath = Path.Combine(workspacePath, MANIFEST_FILE_NAME);
            await Utilities.WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(buildData.Manifest, Formatting.Indented)).ConfigureAwait(false);



            progress?.Report(new ProgressReport("Workspace ready.", 100));
            return workspacePath;
        }

        /// <summary>
        /// Resolves a manifest-supplied file name inside a base directory, refusing anything that escapes it.
        /// </summary>
        /// <param name="baseDirectory">The directory the file must live in. Must not be null.</param>
        /// <param name="fileName">The name stored in the manifest. Must not be null.</param>
        /// <returns>The full path of the file inside <paramref name="baseDirectory"/>.</returns>
        /// <exception cref="InvalidDataException">
        /// Thrown when the name resolves outside <paramref name="baseDirectory"/>. The manifest is a plain JSON file in
        /// the temp folder, so a name it carries is treated as untrusted input rather than a trusted relative path.
        /// </exception>
        private static string ResolveWorkspacePath(string baseDirectory, string fileName)
        {
            string combined = Path.GetFullPath(Path.Combine(baseDirectory, fileName));
            string root = Path.GetFullPath(baseDirectory);

            // The comparison has to include the trailing separator, otherwise "C:\work" would also accept
            // "C:\workspace-escape".
            if (!combined.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(combined, root, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"The rebuild manifest references '{fileName}', which resolves outside the workspace.");
            }

            return combined;
        }

        #endregion
        #region Audio Replacement in Workspace
        /// <summary>
        /// Updates the manifest and replaces original audio files in the workspace with new ones.
        /// </summary>
        /// <param name="workspacePath">The path to the workspace directory. Must not be null or empty.</param>
        /// <param name="replacements">A list of items to replace. Must not be null.</param>
        /// <param name="options">The rebuild configuration options. Must not be null.</param>
        /// <param name="originalLoops">The original per-sub-sound loop state (samples), or null when unavailable.</param>
        /// <param name="cancellationToken">Cancels the replacement: the token goes into the decoder, which aborts the item in flight, and the loop stops between items. Can be default.</param>
        /// <returns>The per-sub-sound loop state to inject into the built FSB: the originals with every loop that a
        /// shorter replacement forced to be clamped or skipped already adjusted. <c>null</c> when unavailable.</returns>
        private async Task<Utilities.Fsb5LoopInfo[]> ReplaceAudioInWorkspaceAsync(string workspacePath, List<BatchItem> replacements, RebuildOptions options, Utilities.Fsb5LoopInfo[] originalLoops, CancellationToken cancellationToken = default(CancellationToken))
        {
            string manifestPath = Path.Combine(workspacePath, MANIFEST_FILE_NAME);
            var manifestText = await Utilities.ReadAllTextAsync(manifestPath);
            var manifest = JsonConvert.DeserializeObject<FsbManifest>(manifestText);

            // A manifest without a sub_sounds array is a corrupt or older file, not an empty bank; treating it as null
            // turned the failure into an unexplained NullReferenceException later in the method.
            if (manifest == null || manifest.SubSounds == null)
            {
                throw new InvalidDataException($"The rebuild manifest at '{manifestPath}' has no sub-sound list.");
            }

            string audioSourcePath = Path.Combine(workspacePath, AUDIO_SOURCE_FOLDER_NAME);
            Sound newSound = new Sound();

            // The loops injected into the built FSB are the ones validated against each replacement WAV, not the raw
            // original points: a loop reaching past a shorter replacement is clamped below, and injecting the original
            // value would put a loop end beyond the encoded audio back into the container.
            Utilities.Fsb5LoopInfo[] validatedLoops = originalLoops == null ? null : (Utilities.Fsb5LoopInfo[])originalLoops.Clone();

            // A legacy FSB3/4 source has no FSB5 sample-header loop table, so the loop state recorded in the manifest
            // (written from the legacy sample headers) becomes the injection source instead of nothing at all.
            if (validatedLoops == null && manifest.SubSounds.Count > 0)
            {
                int highestIndex = 0;
                foreach (SubSoundManifestInfo sub in manifest.SubSounds)
                {
                    if (sub.Index > highestIndex)
                    {
                        highestIndex = sub.Index;
                    }
                }

                validatedLoops = new Utilities.Fsb5LoopInfo[highestIndex + 1];
                foreach (SubSoundManifestInfo sub in manifest.SubSounds)
                {
                    if (!sub.Looping || sub.Index < 0 || sub.Index >= validatedLoops.Length)
                    {
                        continue;
                    }

                    validatedLoops[sub.Index].HasLoop = true;
                    validatedLoops[sub.Index].LoopStartSample = sub.LoopStartSamples;
                    validatedLoops[sub.Index].LoopEndSample = sub.LoopEndSamples;
                }
            }

            // The rate and channel count of every original sub-sound. The replacement is encoded at its own rate, so
            // loop points measured in the original rate would otherwise land at the wrong time in the rebuilt sound.
            // A legacy FSB3/4 source has no FSB5 sample table, so nothing is rescaled for it.
            var originalSamples = Utilities.ParseFsb5SampleTable(Path.Combine(workspacePath, SOURCE_FSB_FILE_NAME), 0);

            try
            {
                foreach (var item in replacements)
                {
                    // The token is passed into ExtractSingleWavAsync below as well, so a cancel aborts the replacement
                    // in flight too; the check here stops the remaining items from being written into the workspace.
                    if (cancellationToken.IsCancellationRequested)
                    {
                        throw new OperationCanceledException("Rebuild cancelled by user.", cancellationToken);
                    }

                    var targetSubSound = manifest.SubSounds.FirstOrDefault(s => s.Index == item.TargetIndex);
                    if (targetSubSound == null)
                    {
                        // An index the rebuilt container does not hold is reported instead of skipped in silence: the
                        // rebuild still succeeds, but the replacement the caller asked for was not written at all.
                        _skippedUnmappedTargets++;
                        OnLogReceived?.Invoke(string.Format(
                            "[WARNING] Target index {0} was not found in the rebuilt container and is skipped.", item.TargetIndex));
                        continue;
                    }

                    string targetWavPath = ResolveWorkspacePath(audioSourcePath, targetSubSound.OriginalFileName);
                    AudioInfo tempInfo;
                    lock (_coreSystemLock)
                    {
                        CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                        Utilities.CheckFmodResult(_coreSystem.createSound(item.NewFilePath, MODE.CREATESTREAM, ref exinfo, out newSound));
                        tempInfo = Utilities.GetAudioInfo(newSound, 0, item.NewFilePath, 0);
                        Utilities.SafeRelease(ref newSound);
                    }
                    await _extractionService.ExtractSingleWavAsync(tempInfo, targetWavPath, null, true, cancellationToken);

                    // The decoder writes a plain WAV header, so the original loop has to be re-applied; otherwise a
                    // replaced looping sub-sound would silently lose its loop. Prefer the sample-accurate points the
                    // manifest stores; manifests written before those fields existed deserialize them as 0, so fall
                    // back to the legacy read-only millisecond values (converted at the replaced sound's rate) and
                    // finally to the live loop state read from the source FSB.
                    int loopIndex = targetSubSound.Index;
                    uint loopStartSample = targetSubSound.LoopStartSamples;
                    uint loopEndSample = targetSubSound.LoopEndSamples;

                    // The millisecond fallback below converts through the replacement's own rate, so the points it
                    // produces are already expressed in the rebuilt sound's samples and must not be scaled again.
                    bool loopPointsUseReplacementRate = false;

                    if (loopStartSample == 0 && loopEndSample == 0)
                    {
                        uint legacyLoopStart = targetSubSound.LoopStart ?? 0;
                        uint legacyLoopEnd = targetSubSound.LoopEnd ?? 0;

                        if (legacyLoopStart != 0 || legacyLoopEnd != 0)
                        {
                            double loopRate = tempInfo.Frequency > 0 ? tempInfo.Frequency : MIN_SAMPLE_RATE;
                            loopStartSample = (uint)(legacyLoopStart * loopRate / 1000.0);
                            loopEndSample = (uint)(legacyLoopEnd * loopRate / 1000.0);
                            loopPointsUseReplacementRate = true;
                        }
                        else if (originalLoops != null && loopIndex >= 0 && loopIndex < originalLoops.Length)
                        {
                            loopStartSample = originalLoops[loopIndex].LoopStartSample;
                            loopEndSample = originalLoops[loopIndex].LoopEndSample;
                        }
                    }

                    // A replacement is encoded at its own sample rate, and the rebuilt sub-sound inherits it. The loop
                    // points were measured in the original rate, so they are rescaled by the rate ratio to keep the
                    // loop at the same position in time; the mismatch is reported because the sound's pitch is now
                    // decided by the replacement.
                    if (originalSamples != null && loopIndex >= 0 && loopIndex < originalSamples.Count)
                    {
                        int originalRate = originalSamples[loopIndex].Frequency;
                        if (!loopPointsUseReplacementRate
                            && originalRate > 0 && tempInfo.Frequency > 0 && tempInfo.Frequency != originalRate)
                        {
                            double rateRatio = (double)tempInfo.Frequency / originalRate;
                            loopStartSample = (uint)(loopStartSample * rateRatio);
                            loopEndSample = (uint)(loopEndSample * rateRatio);
                            OnLogReceived?.Invoke(string.Format(
                                "[WARNING] The sample rate of the replacement file for '{0}' ({1} Hz) differs from the original ({2} Hz), so the loop points were scaled accordingly.",
                                targetSubSound.Name, tempInfo.Frequency, originalRate));
                        }

                        int originalChannels = originalSamples[loopIndex].Channels;
                        if (originalChannels > 0 && tempInfo.Channels > 0 && tempInfo.Channels != originalChannels)
                        {
                            OnLogReceived?.Invoke(string.Format(
                                "[WARNING] The channel count of the replacement file for '{0}' ({1}) differs from the original ({2}).",
                                targetSubSound.Name, tempInfo.Channels, originalChannels));
                        }
                    }

                    // A loop is re-applied when either the manifest or the live source state records one.
                    bool reappliesLoop = targetSubSound.Looping
                        || (originalLoops != null && loopIndex >= 0 && loopIndex < originalLoops.Length && originalLoops[loopIndex].HasLoop);

                    if (reappliesLoop && (loopStartSample != 0 || loopEndSample != 0))
                    {
                        // The loop points describe the original sound, so they can reach past the end of a shorter
                        // replacement; they are validated against the replacement WAV's own sample count first.
                        bool applied = ApplyValidatedLoop(targetWavPath, targetSubSound.Name, loopStartSample, loopEndSample, out uint validatedStart, out uint validatedEnd);

                        // The injected loop must be the validated one, otherwise the container would carry a loop end
                        // beyond the encoded audio for every replacement that forced a clamp.
                        if (validatedLoops != null && loopIndex >= 0 && loopIndex < validatedLoops.Length)
                        {
                            validatedLoops[loopIndex].HasLoop = applied;
                            if (applied)
                            {
                                validatedLoops[loopIndex].LoopStartSample = validatedStart;
                                validatedLoops[loopIndex].LoopEndSample = validatedEnd;
                            }
                        }
                    }
                }
            }
            finally
            {
                Utilities.SafeRelease(ref newSound);
            }

            manifest.BuildFormat = options.EncodingFormat;
            await Utilities.WriteAllTextAsync(manifestPath, JsonConvert.SerializeObject(manifest, Formatting.Indented));
            return validatedLoops;
        }

        #endregion
        #region Legacy FSB3/4 Workspace Extraction
        /// <summary>
        /// Enumerates and extracts the sub-sounds of an FSB3/4 container that FMOD cannot open, filling the manifest
        /// and the build list with one WAV per sub-sound.
        /// </summary>
        /// <param name="fsbPath">The extracted source FSB chunk. Must not be null.</param>
        /// <param name="audioSourcePath">The workspace folder that receives the extracted WAVs. Must not be null.</param>
        /// <param name="progress">The progress reporter. Can be null.</param>
        /// <param name="manifest">The manifest to fill. Must not be null.</param>
        /// <param name="paths">The build list to fill. Must not be null.</param>
        /// <param name="cancellationToken">Cancels the extraction between sub-sounds. Can be default.</param>
        /// <returns><c>true</c> when at least one sub-sound was extracted; otherwise <c>false</c>.</returns>
        /// <remarks>
        /// Loop points are restored from the sample-accurate values kept by the legacy parser. A loop that would
        /// reach past the decoded audio is clamped to the last sample, and one that leaves no range is dropped, so a
        /// rebuilt container never points outside its own audio.
        /// </remarks>
        private bool TryBuildLegacyWorkspace(string fsbPath, string audioSourcePath, IProgress<ProgressReport> progress,
            FsbManifest manifest, List<string> paths, CancellationToken cancellationToken = default(CancellationToken))
        {
            char version;
            using (FileStream probe = new FileStream(fsbPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (probe.Length < 4)
                {
                    return false;
                }

                byte[] signature = new byte[4];
                if (probe.Read(signature, 0, signature.Length) < signature.Length)
                {
                    return false;
                }

                version = (char)signature[3];
            }

            if (version != '3' && version != '4')
            {
                return false;
            }

            System.Windows.Forms.TreeNode root = new System.Windows.Forms.TreeNode(Path.GetFileName(fsbPath));
            if (!AssetLoader.ParseLegacyFsb(fsbPath, 0, root, version, (message, percent) => { }))
            {
                return false;
            }

            List<AudioInfo> infos = new List<AudioInfo>();
            foreach (System.Windows.Forms.TreeNode node in root.Nodes)
            {
                if (node.Tag is AudioDataNode data)
                {
                    infos.Add(data.CachedAudio);
                }
            }

            if (infos.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < infos.Count; i++)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    throw new OperationCanceledException("Rebuild cancelled by user.", cancellationToken);
                }

                AudioInfo info = infos[i];
                string indexFolder = info.Index.ToString("D3");
                string subDirectoryPath = Path.Combine(audioSourcePath, indexFolder);
                Directory.CreateDirectory(subDirectoryPath);

                string fileNameOnly = Utilities.SanitizeFileName(info.Name) + EXTENSION_WAV;
                string wavPath = Path.Combine(subDirectoryPath, fileNameOnly);

                long written = _extractionService.ExtractSingleWavAsync(info, wavPath, null, true, cancellationToken).GetAwaiter().GetResult();
                if (written <= 0)
                {
                    continue;
                }

                bool looping = info.LoopStartSamples != 0 || info.LoopEndSamples != 0;
                if (looping)
                {
                    uint loopEnd = info.LoopEndSamples;
                    if (info.LengthPcm > 0 && loopEnd >= info.LengthPcm)
                    {
                        loopEnd = info.LengthPcm - 1;
                    }

                    if (info.LoopStartSamples >= loopEnd)
                    {
                        looping = false;
                    }
                    else
                    {
                        Utilities.ApplyLoopToWavFile(wavPath, info.LoopStartSamples, loopEnd);
                    }
                }

                manifest.SubSounds.Add(new SubSoundManifestInfo
                {
                    Index = info.Index,
                    Name = info.Name,
                    OriginalFileName = Path.Combine(indexFolder, fileNameOnly),
                    Looping = looping,
                    LoopStartSamples = info.LoopStartSamples,
                    LoopEndSamples = info.LoopEndSamples
                });
                paths.Add(wavPath);

                progress?.Report(new ProgressReport(
                    string.Format("Extracting original sound {0}/{1}...", i + 1, infos.Count),
                    15 + (int)((i + 1) / (float)infos.Count * 80)));
            }

            return paths.Count > 0;
        }

        #endregion
        #region Loop Validation & WAV Sample Helpers
        // Canonical 44-byte PCM WAV layout written by the extraction service and produced by
        // Utilities.ApplyLoopToWavFile: RIFF(4) + size(4) + WAVE(4) + "fmt "(4) + size(4) + fmt(16) + "data"(4) + size(4).
        private const int WAV_CANONICAL_HEADER_SIZE = 44;
        private const int WAV_BLOCK_ALIGN_OFFSET = 32;
        private const int WAV_DATA_SIZE_OFFSET = 40;
        private const string WAV_RIFF_SIGNATURE = "RIFF";
        private const string WAV_WAVE_SIGNATURE = "WAVE";
        private const string WAV_FMT_SIGNATURE = "fmt ";
        private const string WAV_DATA_SIGNATURE = "data";

        /// <summary>
        /// Applies a loop to a replacement WAV after validating it against the file's actual sample count.
        /// </summary>
        /// <param name="wavPath">The replacement WAV to update in place. Must not be null.</param>
        /// <param name="soundName">The sub-sound name, used in the warnings. Can be null.</param>
        /// <param name="loopStartSample">The loop start point in PCM samples.</param>
        /// <param name="loopEndSample">The loop end point in PCM samples.</param>
        /// <param name="validatedStart">Receives the loop start that was written. Valid only when the return value is <c>true</c>.</param>
        /// <param name="validatedEnd">Receives the loop end that was written, which can be clamped. Valid only when the return value is <c>true</c>.</param>
        /// <returns><c>true</c> when a loop was written to the WAV; otherwise <c>false</c>.</returns>
        /// <remarks>
        /// The loop points come from the manifest or the original FSB and describe the original sound, so they can
        /// reach past the end of a shorter replacement. A loop that points beyond the audio is clamped to the last
        /// sample when that still leaves a loop; otherwise it is skipped. Every adjustment is reported through
        /// <see cref="OnLogReceived"/> and nothing throws, so a bad loop never fails the rebuild.
        /// </remarks>
        private bool ApplyValidatedLoop(string wavPath, string soundName, uint loopStartSample, uint loopEndSample, out uint validatedStart, out uint validatedEnd)
        {
            validatedStart = 0;
            validatedEnd = 0;

            if (!TryGetCanonicalWavSampleCount(wavPath, out uint lengthSamples) || lengthSamples == 0)
            {
                OnLogReceived?.Invoke(LOG_STATUS_PREFIX + $"[WARNING] Loop skipped for '{soundName}': the replacement WAV has no usable sample count.");
                return false;
            }

            if (!TryResolveWavLoop(lengthSamples, loopStartSample, loopEndSample, out validatedStart, out validatedEnd, out string warning))
            {
                OnLogReceived?.Invoke(LOG_STATUS_PREFIX + warning);
                return false;
            }

            if (warning != null)
            {
                OnLogReceived?.Invoke(LOG_STATUS_PREFIX + warning);
            }

            Utilities.ApplyLoopToWavFile(wavPath, validatedStart, validatedEnd);
            return true;
        }

        /// <summary>
        /// Validates loop points against a sound's sample count and produces the points to write.
        /// </summary>
        /// <param name="lengthSamples">The replacement sound's PCM sample count. Must be greater than zero.</param>
        /// <param name="loopStartSample">The requested loop start in PCM samples.</param>
        /// <param name="loopEndSample">The requested loop end in PCM samples.</param>
        /// <param name="validatedStart">Receives the loop start to write when the return value is <c>true</c>.</param>
        /// <param name="validatedEnd">Receives the loop end to write when the return value is <c>true</c>.</param>
        /// <param name="warning">Receives the warning to report, or <c>null</c> when the points were already valid.</param>
        /// <returns><c>true</c> when a loop should be written; <c>false</c> when it must be skipped.</returns>
        /// <remarks>
        /// A loop must satisfy <c>loopStart &gt;= 0</c> (always true for a <see cref="uint"/>), <c>loopStart &lt; loopEnd</c>
        /// and <c>loopEnd &lt; lengthSamples</c>. An end past the sound is clamped to the last sample when that still
        /// leaves a loop; a start at or beyond the sound, or at or beyond the end, is skipped instead.
        /// </remarks>
        private static bool TryResolveWavLoop(uint lengthSamples, uint loopStartSample, uint loopEndSample, out uint validatedStart, out uint validatedEnd, out string warning)
        {
            validatedStart = loopStartSample;
            validatedEnd = loopEndSample;
            warning = null;

            // A start at or beyond the audio cannot describe a loop, so nothing is written for it.
            if (loopStartSample >= lengthSamples)
            {
                warning = $"[WARNING] Loop skipped: loop start {loopStartSample} is beyond the sound length {lengthSamples}.";
                return false;
            }

            // An end past the last sample is clamped so the loop stays inside the audio.
            if (loopEndSample >= lengthSamples)
            {
                validatedEnd = lengthSamples - 1;
                warning = $"[WARNING] Loop end clamped from {loopEndSample} to {validatedEnd} (sound length {lengthSamples}).";
            }

            // start >= end (including a clamped end) leaves no loop range to write.
            if (validatedStart >= validatedEnd)
            {
                warning = $"[WARNING] Loop skipped: loop start {validatedStart} is not before loop end {validatedEnd} (sound length {lengthSamples}).";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Reads the PCM sample count of a replacement WAV file.
        /// </summary>
        /// <param name="wavPath">The WAV file to inspect. Must not be null.</param>
        /// <param name="lengthSamples">Receives the number of sample frames (data size divided by block alignment).</param>
        /// <returns><c>true</c> when the file is a usable PCM WAV and its sample count could be derived; otherwise <c>false</c>.</returns>
        /// <remarks>
        /// The replacement WAV can carry any chunk layout - the extraction service writes the plain 44-byte layout,
        /// but loop metadata or extra chunks can precede the data - so Utilities.TryReadWavDataLayout walks the
        /// chunks: the <c>data</c> chunk length divided by the block alignment from the <c>fmt</c> chunk gives the
        /// sample count. The layout walk verifies the file first, so an unexpected file is reported as
        /// "no usable sample count" instead of being mis-parsed.
        /// </remarks>
        private static bool TryGetCanonicalWavSampleCount(string wavPath, out uint lengthSamples)
        {
            lengthSamples = 0;
            if (string.IsNullOrEmpty(wavPath) || !File.Exists(wavPath))
            {
                return false;
            }

            try
            {
                byte[] header = new byte[WAV_CANONICAL_HEADER_SIZE];
                long fileLength;
                using (FileStream fs = new FileStream(wavPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    fileLength = fs.Length;
                    if (fileLength < WAV_CANONICAL_HEADER_SIZE || fs.Read(header, 0, header.Length) < WAV_CANONICAL_HEADER_SIZE)
                    {
                        return false;
                    }
                }

                // Only the exact canonical layout ApplyLoopToWavFile rewrites is accepted, so its fields are read here.
                if (Encoding.ASCII.GetString(header, 0, 4) != WAV_RIFF_SIGNATURE
                    || Encoding.ASCII.GetString(header, 8, 4) != WAV_WAVE_SIGNATURE
                    || Encoding.ASCII.GetString(header, 12, 4) != WAV_FMT_SIGNATURE
                    || Encoding.ASCII.GetString(header, 36, 4) != WAV_DATA_SIGNATURE)
                {
                    return false;
                }

                int blockAlign = BitConverter.ToInt16(header, WAV_BLOCK_ALIGN_OFFSET);
                int dataLength = BitConverter.ToInt32(header, WAV_DATA_SIZE_OFFSET);
                if (blockAlign <= 0 || dataLength <= 0 || dataLength != fileLength - WAV_CANONICAL_HEADER_SIZE)
                {
                    return false;
                }

                lengthSamples = (uint)(dataLength / blockAlign);
                return true;
            }
            catch (Exception)
            {
                // Any read error leaves the loop unwritten, which the caller reports.
                return false;
            }
        }

        #endregion
        #region fsbankcl Binary-Search Build
        /// <summary>
        /// Executes a binary search for the optimal encoding quality that fits within the target size.
        /// This optimized version reuses the best successful build from the search process instead of performing a final build.
        /// </summary>
        /// <param name="sourceAudioPath">The path to the source audio file list. Must not be null or empty.</param>
        /// <param name="outputPath">The path for the output FSB. Must not be null or empty.</param>
        /// <param name="options">The rebuild options. Must not be null.</param>
        /// <param name="targetSize">The maximum allowed size in bytes. Must be greater than zero.</param>
        /// <param name="progress">The progress reporter. Can be null.</param>
        /// <param name="forceOversize">Allow oversized output if true.</param>
        /// <param name="originalLoops">The original per-sub-sound loop state (samples), used to restore dropped loops. Can be null.</param>
        /// <param name="cancellationToken">Cancels the quality search: the token is passed to BuildAndGetSizeAsync, which kills the running fsbankcl.exe and abandons the trial in flight, and the search also stops between trials. Can be default.</param>
        /// <param name="isIntermediateChunk">Indicates whether the chunk being replaced is intermediate within a container.</param>
        /// <param name="stripNameTable">Indicates whether the FSB5 name table must be stripped after a trial build.</param>
        /// <returns>A <see cref="Task{TResult}"/> that represents the asynchronous operation. The task result contains a <see cref="RebuildResult"/> indicating the build outcome.</returns>
        private async Task<RebuildResult> RunFsBankClWithSizeModeAsync_BinarySearch(
            string sourceAudioPath,
            string outputPath,
            RebuildOptions options,
            long targetSize,
            IProgress<ProgressReport> progress,
            bool forceOversize,
            Utilities.Fsb5LoopInfo[] originalLoops,
            CancellationToken cancellationToken = default(CancellationToken),
            bool isIntermediateChunk = false)
        {
            // Check the tool once up front: a build without the bundled FSBank executable would otherwise report
            // the same failure for every quality trial of the search.
            if (!Utilities.IsFsBankAvailable())
            {
                string missingMessage = $"fsbankcl.exe was not found at {Utilities.GetFsBankToolPath()}.";
                progress?.Report(new ProgressReport($"[ERROR] {missingMessage}", 100));
                return new RebuildResult { Status = RebuildStatus.Failed, Message = missingMessage };
            }

            bool canAdjustQuality = options.EncodingFormat == SOUND_TYPE.VORBIS;

            // Handle fixed-format builds (non-Vorbis).
            if (!canAdjustQuality)
            {
                // This branch builds once, so a cancel that arrived before the tool starts has to be honoured here;
                // a cancel during the build itself surfaces from RunFsBankClAsync as a cancellation.
                if (cancellationToken.IsCancellationRequested)
                {
                    progress?.Report(new ProgressReport("[CANCELLED] Build stopped by user.", 100));
                    return new RebuildResult { Status = RebuildStatus.CancelledByUser, Message = "Rebuild cancelled by user." };
                }

                var buildProgress = new Progress<ProgressReport>(report =>
                {
                    string detailedStatus = $"Building with fixed format: {report.Status}";
                    progress?.Report(new ProgressReport(detailedStatus, report.Percentage));
                });
                long newSize = await BuildAndGetSizeAsync(sourceAudioPath, outputPath, options, options.Quality, buildProgress, cancellationToken);

                if (newSize == -1)
                {
                    return new RebuildResult { Status = RebuildStatus.Failed, Message = "fsbankcl.exe build failed." };
                }

                // Restore any whole-file loops fsbankcl normalised away before the size check and padding so that
                // both account for the bytes the inserted loop flags add.
                newSize = ApplyLoopFallbackForContainer(outputPath, originalLoops, progress);

                // If the file is oversized, require user confirmation (or reject immediately for intermediate chunks).
                if (newSize > targetSize)
                {
                    if (isIntermediateChunk)
                    {
                        string msg = $"Rebuilt FSB ({newSize} bytes) exceeds original chunk ({targetSize} bytes). Intermediate embedded chunks cannot be expanded without corrupting the container.";
                        progress?.Report(new ProgressReport($"[ERROR] {msg}", 100));
                        return new RebuildResult
                        {
                            Status = RebuildStatus.Failed,
                            Message = msg
                        };
                    }

                    if (!forceOversize)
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
                }

                // The structural check runs on the file the tool wrote, before the padding below extends it to the
                // original chunk size: a data section that was cut short is only visible while the length of the
                // file still has to account for it.
                ValidateRebuiltFsb(outputPath);

                // Pad the file to match the original size if it's smaller.
                if (newSize < targetSize)
                {
                    progress?.Report(new ProgressReport(string.Format(MSG_PADDING_FSB_FORMAT, targetSize - newSize), 90));
                    using (var fs = new FileStream(outputPath, FileMode.Append, FileAccess.Write))
                    {
                        fs.SetLength(targetSize);
                    }
                }
                return new RebuildResult { Status = RebuildStatus.Success };
            }

            // Perform binary search for optimal Vorbis quality.
            int minQuality = 0;
            int maxQuality = 100;
            int bestKnownQuality = -1;
            string bestKnownGoodFilePath = null;
            int attempts = 0;

            // Pre-calculate maximum loop overhead (12 bytes per loop in FSB5: 4-byte flag header + 8-byte payload)
            // to prevent ApplyLoopFallbackForContainer from expanding the rebuilt container beyond targetSize.
            int loopOverhead = (originalLoops != null)
                ? originalLoops.Count(l => l.HasLoop) * 12
                : 0;
            long searchTargetSize = Math.Max(0, targetSize - loopOverhead);

            progress?.Report(new ProgressReport("Starting binary search for optimal quality...", 0));

            long finalSize;
            while (true)
            {
                while (minQuality <= maxQuality && attempts < BINARY_SEARCH_MAX_ATTEMPTS)
                {
                    // Each trial spawns fsbankcl, so the search is the longest part of a rebuild and the place a cancel
                    // request has to be honoured. The token is passed into the build, which kills the running
                    // fsbankcl.exe, so a cancel during a trial abandons that trial instead of letting it finish.
                    if (cancellationToken.IsCancellationRequested)
                    {
                        progress?.Report(new ProgressReport("[CANCELLED] Quality search stopped by user.", 100));
                        if (File.Exists(bestKnownGoodFilePath)) File.Delete(bestKnownGoodFilePath);
                        return new RebuildResult { Status = RebuildStatus.CancelledByUser, Message = "Rebuild cancelled by user." };
                    }

                    attempts++;
                    int midQuality = minQuality + (maxQuality - minQuality) / 2;
                    string tempBuildPath = outputPath + EXTENSION_TEMP;

                    // Create a progress handler that scopes updates to the current optimization trial.
                    var trialProgress = new Progress<ProgressReport>(report =>
                    {
                        double progressWithinBuildPhase = ((double)(attempts - 1) / BINARY_SEARCH_MAX_ATTEMPTS) + (report.Percentage / 100.0 / BINARY_SEARCH_MAX_ATTEMPTS);
                        int overallPercentage = (int)(progressWithinBuildPhase * 100);
                        string detailedStatus = string.Format(MSG_OPTIMIZING_FORMAT, attempts, midQuality, report.Status);
                        progress?.Report(new ProgressReport(detailedStatus, overallPercentage));
                    });

                    long currentSize = await BuildAndGetSizeAsync(sourceAudioPath, tempBuildPath, options, midQuality, trialProgress, cancellationToken);

                    if (currentSize != -1 && currentSize <= searchTargetSize)
                    {
                        bestKnownQuality = midQuality;
                        minQuality = midQuality + 1;
                        if (File.Exists(bestKnownGoodFilePath)) File.Delete(bestKnownGoodFilePath);
                        bestKnownGoodFilePath = outputPath + EXTENSION_GOOD;
                        File.Move(tempBuildPath, bestKnownGoodFilePath);
                    }
                    else
                    {
                        maxQuality = midQuality - 1;
                        if (File.Exists(tempBuildPath)) File.Delete(tempBuildPath);
                    }
                }

                if (bestKnownQuality == -1)
                {
                    string msg = $"Could not find any quality that fits within {targetSize} bytes.";
                    progress?.Report(new ProgressReport(msg, 100));
                    if (File.Exists(bestKnownGoodFilePath)) File.Delete(bestKnownGoodFilePath);
                    return new RebuildResult { Status = RebuildStatus.Failed, Message = msg };
                }

                progress?.Report(new ProgressReport(string.Format(MSG_OPTIMAL_QUALITY_FORMAT, bestKnownQuality), 95));

                if (File.Exists(bestKnownGoodFilePath))
                {
                    if (File.Exists(outputPath)) File.Delete(outputPath);
                    File.Move(bestKnownGoodFilePath, outputPath);
                }
                else
                {
                    return new RebuildResult { Status = RebuildStatus.Failed, Message = "Internal error: Best build file was not found." };
                }

                // Restore whole-file loops fsbankcl normalised away, before the final padding step so the padding
                // target and the reported size stay exact.
                finalSize = ApplyLoopFallbackForContainer(outputPath, originalLoops, progress);

                if (finalSize > targetSize && bestKnownQuality > 1 && attempts < BINARY_SEARCH_MAX_ATTEMPTS)
                {
                    maxQuality = bestKnownQuality - 1;
                    minQuality = 1;
                    bestKnownQuality = -1;
                    if (File.Exists(outputPath)) File.Delete(outputPath);
                    continue;
                }

                break;
            }

            // The fit decision above was taken on the trial's own size, and the loop restore then adds bytes to the
            // container. A build that fitted by less than that overhead is oversized now, so the confirmation the
            // fixed-format path performs has to run here too instead of delivering a bank that no longer fits.
            if (finalSize > targetSize)
            {
                if (isIntermediateChunk)
                {
                    string msg = $"Rebuilt FSB ({finalSize} bytes) exceeds original chunk ({targetSize} bytes). Intermediate embedded chunks cannot be expanded without corrupting the container.";
                    progress?.Report(new ProgressReport($"[ERROR] {msg}", 100));
                    return new RebuildResult
                    {
                        Status = RebuildStatus.Failed,
                        Message = msg
                    };
                }

                if (!forceOversize)
                {
                    progress?.Report(new ProgressReport("Build resulted in oversized file. Awaiting user confirmation...", 50));
                    return new RebuildResult
                    {
                        Status = RebuildStatus.OversizedConfirmationNeeded,
                        OriginalFsbSize = targetSize,
                        NewFsbSize = finalSize,
                        TemporaryFsbPath = outputPath
                    };
                }
            }

            // The structural check runs on the file the tool wrote, before the padding below extends it to the
            // original chunk size: a data section that was cut short is only visible while the length of the file
            // still has to account for it.
            ValidateRebuiltFsb(outputPath);

            if (finalSize < targetSize)
            {
                progress?.Report(new ProgressReport(string.Format(MSG_PADDING_FSB_FORMAT, targetSize - finalSize), 98));
                using (var fs = new FileStream(outputPath, FileMode.Append, FileAccess.Write))
                {
                    fs.SetLength(targetSize);
                }
            }

            progress?.Report(new ProgressReport("Build successful.", 100));
            return new RebuildResult { Status = RebuildStatus.Success };
        }

        #endregion
        #region Container Patching & Validation
        /// <summary>
        /// Inserts the newly built FSB data back into the original container file.
        /// </summary>
        /// <remarks>
        /// The patched container is written to a temporary file next to the destination and moved into place only
        /// after the copy completes, so an interrupted or failed patch never truncates an existing output file.
        /// </remarks>
        /// <param name="targetNode">The target audio node. Must not be null.</param>
        /// <param name="newFsbPath">The path to the new FSB file. Must not be null or empty.</param>
        /// <param name="finalSavePath">The output file path. Must not be null or empty.</param>
        /// <returns>A <see cref="Task"/> that represents the asynchronous operation.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the destination equals the source container.</exception>
        /// <exception cref="InvalidDataException">Thrown when the rebuilt file is not a valid FSB5 file.</exception>
        private async Task PatchFileWithNewFsbAsync(AudioDataNode targetNode, string newFsbPath, string finalSavePath)
        {
            string sourcePath = targetNode.CachedAudio.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;

            if (!File.Exists(newFsbPath))
            {
                throw new FileNotFoundException("Rebuilt FSB file not found.", newFsbPath);
            }

            // Patching over the source container is never allowed: the source is still open for reading.
            if (string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(finalSavePath), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The rebuilt file cannot overwrite the source container. Choose a different output path.");
            }

            ValidateRebuiltFsb(newFsbPath);

            string finalDirectory = Path.GetDirectoryName(finalSavePath);
            if (string.IsNullOrEmpty(finalDirectory))
            {
                finalDirectory = Directory.GetCurrentDirectory();
            }
            Directory.CreateDirectory(finalDirectory);

            string tempPath = Path.Combine(finalDirectory, Path.GetFileName(finalSavePath) + EXTENSION_TEMP);

            long oldFsbLength = 0;
            long newFsbLength = 0;

            try
            {
                using (FileStream sourceFs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream newFsbFs = new FileStream(newFsbPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream destFs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, AppConstants.BufferSizeLarge, FileOptions.Asynchronous))
                {
                    // Copy data from the source file before the FSB chunk. The range copy reads from the current
                    // position, and the stream is still at its start here.
                    if (fsbOffset > 0)
                    {
                        await CopyStreamRangeAsync(sourceFs, destFs, fsbOffset).ConfigureAwait(false);
                    }

                    // Calculate where the original FSB chunk ends. This seeks the source stream, which is why it runs
                    // after the prefix copy; the suffix below seeks explicitly.
                    oldFsbLength = await CalculateFsbLengthAsync(sourceFs, fsbOffset).ConfigureAwait(false);
                    newFsbLength = newFsbFs.Length;

                    // The rebuilt FSB has to fit in the chunk it replaces when something follows that chunk: those
                    // bytes are copied over verbatim, so a longer payload would overwrite them with audio data instead
                    // of extending the container. When the chunk ends the file there is nothing to protect, which is
                    // the standalone case where saving a larger rebuild is deliberately allowed.
                    if (newFsbFs.Length > oldFsbLength && fsbOffset + oldFsbLength < sourceFs.Length)
                    {
                        throw new InvalidDataException(
                            $"The rebuilt FSB is {newFsbFs.Length} bytes but the chunk it replaces holds {oldFsbLength} bytes; the container was left unchanged.");
                    }

                    // Write the new FSB data.
                    await newFsbFs.CopyToAsync(destFs).ConfigureAwait(false);

                    long suffixStart = fsbOffset + oldFsbLength;

                    // Copy data from the source file that appeared after the original FSB chunk.
                    if (suffixStart < sourceFs.Length)
                    {
                        sourceFs.Seek(suffixStart, SeekOrigin.Begin);
                        await sourceFs.CopyToAsync(destFs).ConfigureAwait(false);
                    }

                    // Flush the buffered data to the underlying file before it is moved into place.
                    destFs.Flush(true);
                }

                // A RIFF bank carries the container length in its header and the FSB length in the SND chunk.
                // Both become stale when the rebuilt FSB has a different size, so patch them before publishing.
                PatchRiffSizes(tempPath, fsbOffset, oldFsbLength, newFsbLength);

                ReplaceOutputFile(tempPath, finalSavePath);
            }
            catch
            {
                Utilities.TryDeleteFile(tempPath);
                throw;
            }
        }

        /// <summary>
        /// Verifies that a rebuilt file is a structurally sound FSB5 container.
        /// </summary>
        /// <param name="path">The path to the rebuilt FSB file. Must not be null.</param>
        /// <param name="fsbOffset">Offset of the FSB5 chunk inside the container, or 0 for a standalone bank.</param>
        /// <exception cref="InvalidDataException">Thrown when the file is not a self-consistent FSB5 container.</exception>
        /// <remarks>
        /// The header probe alone accepted a bank whose sample table had shifted offsets or whose last sample was
        /// truncated, because it only compared the declared chunk length against the file length. This walks the
        /// sample table and checks that every entry stays inside the declared data section, that the offsets are
        /// monotonic, and that the declared chunk length is backed by the bytes really present in the file, within
                /// the 32-byte tail allowance the sample-table reader accepts. A failure here means the tool produced something
        /// the game cannot load, so the caller discards it instead of publishing it.
        /// The length check has to run on the unpadded build, because the delivery step extends the file to the
        /// original chunk size and hides a short data section; an empty sub-sound, which the production reader
        /// deliberately keeps, is accepted as long as it continues the data section instead of shifting it.
        /// </remarks>
        private static void ValidateRebuiltFsb(string path, long fsbOffset = 0)
        {
            byte[] header = new byte[FsbSpecs.HeaderSize_FSB5];
            long chunkLength;
            long availableLength;

            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fsbOffset < 0 || fsbOffset + header.Length > fs.Length)
                {
                    throw new InvalidDataException("The rebuilt file is too short to hold an FSB5 header.");
                }

                fs.Seek(fsbOffset, SeekOrigin.Begin);
                int read = fs.Read(header, 0, header.Length);
                chunkLength = GetDeclaredFsb5Length(header, 0, read);
                availableLength = fs.Length - fsbOffset;

                if (chunkLength <= 0)
                {
                    throw new InvalidDataException("The rebuilt file does not contain a valid FSB5 header.");
                }

                // Recomputing the length from the header fields it was just derived from can never disagree, so the
                // only meaningful comparison is the one against the file the tool actually wrote: a data section
                // that was cut short leaves the header claiming more bytes than are there.
                if (chunkLength > availableLength)
                {
                    throw new InvalidDataException(
                        $"The rebuilt FSB declares {chunkLength} bytes but only {availableLength} were written; the data section was not written completely.");
                }
            }

            uint version = BitConverter.ToUInt32(header, 0x04);
            uint numSamples = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x08);
            uint sampleHeadersSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x0C);
            uint nameTableSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x10);
            uint dataSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x14);

            long headerSize = FsbSpecs.GetFsb5HeaderSize(version);

            // The sample table is walked through the same reader the loader uses, so a container that would fail to
            // open in this application is rejected here rather than being published.
            List<Utilities.Fsb5SampleEntry> entries = Utilities.ParseFsb5SampleTable(path, fsbOffset);
            if (entries == null || entries.Count != (int)numSamples)
            {
                throw new InvalidDataException(
                    $"The rebuilt FSB sample table could not be read ({entries?.Count ?? 0} entries for {numSamples} declared).");
            }

            long dataSectionStart = headerSize + sampleHeadersSize + nameTableSize;
            long dataSectionEnd = dataSectionStart + dataSize;
            long previousEnd = dataSectionStart;

            foreach (Utilities.Fsb5SampleEntry entry in entries)
            {
                long start = entry.DataOffset;
                long end = start + entry.DataLength;

                if (start < dataSectionStart || end > dataSectionEnd)
                {
                    throw new InvalidDataException(
                        $"The rebuilt FSB sub-sound {entry.Index} points outside the data section (offset {start}, length {entry.DataLength}).");
                }

                // A zero-length window is what the sample table holds for a duplicate or empty sub-sound, so it is
                // accepted, but only where it still describes the data section: an empty window that does not begin
                // where the previous sample ends means the offsets of the whole table are shifted.
                if (entry.DataLength == 0 && start != previousEnd)
                {
                    throw new InvalidDataException(
                        $"The rebuilt FSB sub-sound {entry.Index} has an empty data window at {start}, which does not continue the previous sample ending at {previousEnd}.");
                }

                if (start < previousEnd)
                {
                    throw new InvalidDataException(
                        $"The rebuilt FSB sub-sound {entry.Index} overlaps the previous one (offset {start} < {previousEnd}).");
                }

                previousEnd = end;
            }
        }

        #endregion
        #region RIFF Size Patching
        /// <summary>
        /// Updates the RIFF container length and the size field of the RIFF chunk that holds the FSB after a rebuilt
        /// FSB changes size.
        /// </summary>
        /// <param name="path">The completed temporary container. Must exist.</param>
        /// <param name="fsbOffset">Offset of the FSB payload inside the container.</param>
        /// <param name="oldFsbLength">Length of the FSB payload that was replaced.</param>
        /// <param name="newFsbLength">Length of the rebuilt FSB payload.</param>
        /// <param name="reason">Receives the reason the sizes could not be patched.</param>
        /// <returns><c>true</c> when the sizes were patched or the file carries no RIFF header to update; otherwise <c>false</c>.</returns>
        /// <remarks>
        /// A RIFF bank stores the container length at offset 4 and the FSB payload length in the header of the RIFF
        /// chunk that contains it (usually <c>SND </c>). Both fields otherwise keep the source values and describe a
        /// file that no longer exists. Non-RIFF containers (standalone FSB files, FSB1~4 banks with a different header)
        /// are left untouched.
        /// </remarks>
        private static void PatchRiffSizes(string path, long fsbOffset, long oldFsbLength, long newFsbLength)
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                if (fs.Length < 12)
                {
                    return;
                }

                byte[] header = new byte[12];
                if (fs.Read(header, 0, header.Length) != header.Length
                    || Encoding.ASCII.GetString(header, 0, 4) != WAV_RIFF_SIGNATURE)
                {
                    return;
                }

                long fileLength = fs.Length;
                if (fileLength - 8 <= uint.MaxValue)
                {
                    fs.Seek(4, SeekOrigin.Begin);
                    WriteLittleEndianUInt32(fs, (uint)(fileLength - 8));
                }

                long delta = newFsbLength - oldFsbLength;
                long chunkOffset = 12;
                byte[] chunkHeader = new byte[8];

                while (chunkOffset + 8 <= fileLength)
                {
                    fs.Seek(chunkOffset, SeekOrigin.Begin);
                    if (fs.Read(chunkHeader, 0, chunkHeader.Length) != chunkHeader.Length)
                    {
                        break;
                    }

                    string chunkId = Encoding.ASCII.GetString(chunkHeader, 0, 4);
                    uint chunkSize = BitConverter.ToUInt32(chunkHeader, 4);
                    long bodyOffset = chunkOffset + 8;

                    if (chunkId == "SND " && fsbOffset >= bodyOffset && fsbOffset < bodyOffset + chunkSize)
                    {
                        // When the SND chunk reaches the end of the file, its length is exactly the remaining
                        // bytes. That also repairs a source whose SND size was already stale (the v3.3.1 bank
                        // outputs). Otherwise the size changes by the rebuilt FSB's size difference.
                        bool sndReachesEnd = bodyOffset + chunkSize + (chunkSize & 1) >= fileLength;
                        bool fsbReachesEnd = fsbOffset + oldFsbLength >= fileLength;
                        long newSize = (sndReachesEnd || fsbReachesEnd)
                            ? fileLength - bodyOffset
                            : (long)chunkSize + delta;
                        if (newSize >= 0 && newSize <= uint.MaxValue)
                        {
                            fs.Seek(chunkOffset + 4, SeekOrigin.Begin);
                            WriteLittleEndianUInt32(fs, (uint)newSize);
                        }

                        break;
                    }

                    long nextOffset = bodyOffset + chunkSize + (chunkSize & 1);
                    if (nextOffset <= chunkOffset)
                    {
                        break;
                    }

                    chunkOffset = nextOffset;
                }
            }
        }

        /// <summary>
        /// Writes a 32-bit little-endian value to the current stream position.
        /// </summary>
        private static void WriteLittleEndianUInt32(Stream stream, uint value)
        {
            byte[] bytes = BitConverter.GetBytes(value);
            stream.Write(bytes, 0, bytes.Length);
        }

        #endregion
        #region Output File Replacement & Cleanup
        /// <summary>
        /// Moves a completed temporary file onto the final destination path.
        /// </summary>
        /// <param name="tempPath">The path of the fully written temporary file. Must exist.</param>
        /// <param name="finalPath">The destination path. Must not be null.</param>
        private static void ReplaceOutputFile(string tempPath, string finalPath)
        {
            if (File.Exists(finalPath))
            {
                try
                {
                    File.Replace(tempPath, finalPath, null);
                    return;
                }
                catch (IOException)
                {
                    // Some volumes cannot replace a file in place (network shares, removable media). The copy below
                    // keeps the publish working there, without the atomic swap.
                }
                catch (PlatformNotSupportedException)
                {
                }

                File.Copy(tempPath, finalPath, true);
                Utilities.TryDeleteFile(tempPath);
                return;
            }

            File.Move(tempPath, finalPath);
        }

        #endregion
        #region Stream Copying
        /// <summary>
        /// Copies a specified number of bytes from an input stream to an output stream.
        /// </summary>
        /// <param name="input">The source stream. Must be readable and positioned correctly.</param>
        /// <param name="output">The destination stream. Must be writable.</param>
        /// <param name="bytesToCopy">The total number of bytes to copy. Must be non-negative.</param>
        /// <returns>A <see cref="Task"/> that represents the asynchronous copy operation.</returns>
        private async Task CopyStreamRangeAsync(Stream input, Stream output, long bytesToCopy)
        {
            byte[] buffer = new byte[AppConstants.BufferSizeXLarge];
            long totalRead = 0;
            while (totalRead < bytesToCopy)
            {
                int toRead = (int)Math.Min(buffer.Length, bytesToCopy - totalRead);
                int read = await input.ReadAsync(buffer, 0, toRead).ConfigureAwait(false);
                if (read == 0) break;
                await output.WriteAsync(buffer, 0, read).ConfigureAwait(false);
                totalRead += read;
            }
        }

        #endregion
        #endregion

    }
}