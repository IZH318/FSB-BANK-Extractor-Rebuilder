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
 *  - Last Update: 2026-12-12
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
            string sourceStem = Utilities.SanitizeFileName(
                Path.GetFileNameWithoutExtension(sourcePath), WORKSPACE_STEM_MAX_UNITS);
            string workspaceName = Utilities.TruncateComponent(
                $"{sourceStem}_{sourceKey}_{fsbOffset}_{_workspaceInstanceKey}_workspace",
                WORKSPACE_NAME_MAX_UNITS);
            return Path.Combine(AppSettings.RebuildRoot, workspaceName);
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
        /// The workspace folder the most recent rebuild prepared, kept after the run cleared
        /// <c>_activeWorkspacePath</c>.
        /// </summary>
        /// <remarks>
        /// <see cref="RebuildAsync"/> clears the active folder when it returns, so a caller that has to release a
        /// result which carries no folder of its own - a run that failed before the workspace path was assigned to it -
        /// would otherwise leave that folder in the temp directory. The value is only ever produced by this service
        /// instance, so it cannot name another window's workspace, and
        /// <see cref="ReleaseWorkspaceAsync"/> still refuses to delete anything outside this tool's temp root.
        /// </remarks>
        private string _lastWorkspacePath;

        /// <summary>
        /// The temporary workspace this service is using, or the one its most recent rebuild prepared.
        /// </summary>
        /// <remarks>
        /// A rebuild result normally names its own workspace, but a run that threw before the path was assigned
        /// returns one without it. The caller resolves that case through this property instead of falling back to a
        /// path of its own.
        /// </remarks>
        internal string ActiveWorkspacePath
        {
            get { return _activeWorkspacePath ?? _lastWorkspacePath; }
        }

        private const int WORKSPACE_STEM_MAX_UNITS = 48;
        private const int WORKSPACE_NAME_MAX_UNITS = 120;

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
        #region Workspace Release & Lifetime
        /// <summary>
        /// Why the workspace of a finished rebuild is or is not released.
        /// </summary>
        /// <remarks>
        /// The four statuses a rebuild can end in - plus the run that produced no result at all - are mapped onto these
        /// values by <see cref="EvaluateWorkspaceRelease"/>. That mapping is the single decision table behind both the
        /// caller's cleanup (<see cref="ReleaseWorkspaceAsync"/> is what the UI calls) and the automatic release
        /// <see cref="RebuildAsync"/> performs once its result is known, so the two can never disagree.
        /// </remarks>
        internal enum WorkspaceReleaseReason
        {
            /// <summary>
            /// <see cref="RebuildStatus.Failed"/>: a failed run can never be reused, so its folder is released.
            /// </summary>
            ReleaseFailed,

            /// <summary>
            /// <see cref="RebuildStatus.CancelledByUser"/>: a cancelled run can never be reused, so its folder is released.
            /// </summary>
            ReleaseCancelled,

            /// <summary>
            /// The run produced no result at all (an exception escaped the workflow), so nothing can reference the
            /// folder it prepared and it is released through the workspace this service tracked for the run.
            /// </summary>
            ReleaseNoResult,

            /// <summary>
            /// <see cref="RebuildStatus.Success"/> together with a caller that reports it is finished with the build, so
            /// its folder is released.
            /// </summary>
            ReleaseCallerFinishedSuccess,

            /// <summary>
            /// <see cref="RebuildStatus.Success"/> while the caller still owns the build: the delivered file is taken
            /// from that folder, so it must survive until the caller has finished with it.
            /// </summary>
            KeepCallerOwnedSuccess,

            /// <summary>
            /// <see cref="RebuildStatus.OversizedConfirmationNeeded"/>: the confirmation retry reads the FSB left in
            /// that folder through <c>previousResult.TemporaryFsbPath</c>, so it is never released here.
            /// </summary>
            KeepForOversizeConfirmation,

            /// <summary>
            /// The run built from <c>previousResult.TemporaryFsbPath</c> instead of preparing its own workspace. That
            /// folder is the caller's result, not this run's, so it is left to the caller even when this run ended in a
            /// terminal status: releasing it here would invalidate a result the caller may still retry from.
            /// </summary>
            KeepForPreviousResultReuse
        }

        /// <summary>
        /// Decides whether the workspace of a finished rebuild is released.
        /// </summary>
        /// <param name="result">
        /// The result of the run, or <c>null</c> when the run ended without producing one. The path itself is
        /// deliberately not part of the decision, so the table stays deterministic for a given status.
        /// </param>
        /// <param name="releaseSuccessful">
        /// <c>true</c> when the caller reports it is finished with a successful build.
        /// </param>
        /// <param name="reusedPreviousResult">
        /// <c>true</c> when the run built from <c>previousResult.TemporaryFsbPath</c>, which makes the folder the
        /// caller's to release.
        /// </param>
        /// <returns>The reason the folder is released or kept.</returns>
        /// <remarks>
        /// <para>
        /// The table is exhaustive and side-effect free, so it can be probed without touching the file system:
        /// </para>
        /// <list type="table">
        /// <item><term><c>null</c> result</term><description><see cref="WorkspaceReleaseReason.ReleaseNoResult"/></description></item>
        /// <item><term><see cref="RebuildStatus.Failed"/></term><description><see cref="WorkspaceReleaseReason.ReleaseFailed"/></description></item>
        /// <item><term><see cref="RebuildStatus.CancelledByUser"/></term><description><see cref="WorkspaceReleaseReason.ReleaseCancelled"/></description></item>
        /// <item><term><see cref="RebuildStatus.OversizedConfirmationNeeded"/></term><description><see cref="WorkspaceReleaseReason.KeepForOversizeConfirmation"/></description></item>
        /// <item><term><see cref="RebuildStatus.Success"/>, caller finished</term><description><see cref="WorkspaceReleaseReason.ReleaseCallerFinishedSuccess"/></description></item>
        /// <item><term><see cref="RebuildStatus.Success"/>, caller still owns it</term><description><see cref="WorkspaceReleaseReason.KeepCallerOwnedSuccess"/></description></item>
        /// <item><term><c>null</c> result, <see cref="RebuildStatus.Failed"/> or <see cref="RebuildStatus.CancelledByUser"/> while a previous result was reused</term><description><see cref="WorkspaceReleaseReason.KeepForPreviousResultReuse"/>; a successful run still follows the caller-owned row and an oversize confirmation stays kept for the retry</description></item>
        /// </list>
        /// </remarks>
        internal static WorkspaceReleaseReason EvaluateWorkspaceRelease(RebuildResult result, bool releaseSuccessful, bool reusedPreviousResult)
        {
            if (result == null)
            {
                // Nothing was returned, so no result can reference the folder any more. A run that reused a previous
                // result still did not create that folder, so it stays the caller's to release.
                return reusedPreviousResult
                    ? WorkspaceReleaseReason.KeepForPreviousResultReuse
                    : WorkspaceReleaseReason.ReleaseNoResult;
            }

            switch (result.Status)
            {
                case RebuildStatus.Success:
                    // The finished successful build is released only once the caller says it is done with it; a run
                    // that reused a previous result follows the same rule, because that folder now holds the output.
                    return releaseSuccessful
                        ? WorkspaceReleaseReason.ReleaseCallerFinishedSuccess
                        : WorkspaceReleaseReason.KeepCallerOwnedSuccess;

                case RebuildStatus.OversizedConfirmationNeeded:
                    // The retry reads the FSB from this folder, so it is kept even when the caller reports it is done:
                    // the caller only reports that after the confirmation was answered, and a declined confirmation
                    // rewrites the status before asking for the release.
                    return WorkspaceReleaseReason.KeepForOversizeConfirmation;

                case RebuildStatus.CancelledByUser:
                    return reusedPreviousResult
                        ? WorkspaceReleaseReason.KeepForPreviousResultReuse
                        : WorkspaceReleaseReason.ReleaseCancelled;

                case RebuildStatus.Failed:
                default:
                    return reusedPreviousResult
                        ? WorkspaceReleaseReason.KeepForPreviousResultReuse
                        : WorkspaceReleaseReason.ReleaseFailed;
            }
        }

        /// <summary>
        /// Reports whether a decision asks for the workspace folder to be deleted.
        /// </summary>
        /// <param name="reason">The decision taken by <see cref="EvaluateWorkspaceRelease"/>.</param>
        /// <returns><c>true</c> for every <c>Release</c> reason.</returns>
        private static bool IsReleaseReason(WorkspaceReleaseReason reason)
        {
            return reason == WorkspaceReleaseReason.ReleaseFailed
                || reason == WorkspaceReleaseReason.ReleaseCancelled
                || reason == WorkspaceReleaseReason.ReleaseNoResult
                || reason == WorkspaceReleaseReason.ReleaseCallerFinishedSuccess;
        }

        /// <summary>
        /// Deletes the temporary workspace of a finished rebuild unless the result still needs it.
        /// </summary>
        /// <param name="result">The result <see cref="RebuildAsync"/> returned, or <c>null</c> when the run ended without one.</param>
        /// <param name="releaseSuccessful">
        /// <c>true</c> when the caller has finished with a successful build, so its workspace is released as well.
        /// </param>
        /// <returns><c>true</c> when a workspace folder was deleted.</returns>
        /// <remarks>
        /// This is the caller-facing entry point (the rebuild form calls it again after a rebuild returned), and it is
        /// idempotent: a folder that is already gone is a no-op, so the automatic release <see cref="RebuildAsync"/>
        /// performed for the same result cannot turn this second call into an error. The decision itself comes from
        /// <see cref="EvaluateWorkspaceRelease"/>; a caller that reaches this point owns its result, so a run that
        /// reused a previous result is released here just like one that prepared its own folder.
        /// </remarks>
        internal async Task<bool> ReleaseWorkspaceAsync(RebuildResult result, bool releaseSuccessful)
        {
            return await ReleaseWorkspaceCoreAsync(result, releaseSuccessful, reusedPreviousResult: false).ConfigureAwait(false);
        }

        /// <summary>
        /// Releases the workspace of a rebuild that has ended, from the service that ran it.
        /// </summary>
        /// <param name="result">The result of the run, or <c>null</c> when the run produced none.</param>
        /// <param name="reusedPreviousResult">
        /// <c>true</c> when the run built from <c>previousResult.TemporaryFsbPath</c> and therefore worked in the
        /// caller's folder.
        /// </param>
        /// <returns><c>true</c> when a workspace folder was deleted.</returns>
        /// <remarks>
        /// <see cref="RebuildAsync"/> calls this from its own <c>finally</c> once the result is known, so a failed or
        /// cancelled rebuild no longer depends on the caller remembering to clean up. A successful build and an
        /// oversize confirmation are never released here: the first is caller-owned for the final output, the second
        /// still has to supply <c>previousResult.TemporaryFsbPath</c> to the confirmation retry. A run that reused a
        /// previous result is kept as well, because the folder it worked in is the caller's result.
        /// </remarks>
        internal async Task<bool> ReleaseTerminalWorkspaceAsync(RebuildResult result, bool reusedPreviousResult)
        {
            return await ReleaseWorkspaceCoreAsync(result, releaseSuccessful: false, reusedPreviousResult).ConfigureAwait(false);
        }

        /// <summary>
        /// Applies the release decision table and deletes the workspace when the decision asks for it.
        /// </summary>
        /// <param name="result">The result of the run, or <c>null</c> when the run produced none.</param>
        /// <param name="releaseSuccessful"><c>true</c> when the caller has finished with a successful build.</param>
        /// <param name="reusedPreviousResult"><c>true</c> when the folder belongs to a reused previous result.</param>
        /// <returns><c>true</c> when a workspace folder was deleted.</returns>
        /// <remarks>
        /// A result that names no folder is resolved through the workspace this service tracked for the run, which is
        /// what makes the <c>null</c> result path clean up as well. Only a folder inside this tool's rebuild root
        /// (the <c>FsbRebuildTool</c> folder under the configured temporary folder, <c>%TEMP%</c> by default) is ever
        /// deleted, and no exception escapes: a folder that is still locked is reported and leaves the rebuild's
        /// outcome untouched.
        /// </remarks>
        private async Task<bool> ReleaseWorkspaceCoreAsync(RebuildResult result, bool releaseSuccessful, bool reusedPreviousResult)
        {
            string workspacePath = result != null && !string.IsNullOrEmpty(result.WorkspacePath)
                ? result.WorkspacePath
                : ActiveWorkspacePath;

            WorkspaceReleaseReason reason = EvaluateWorkspaceRelease(result, releaseSuccessful, reusedPreviousResult);
            if (!IsReleaseReason(reason))
            {
                if (reason == WorkspaceReleaseReason.KeepForPreviousResultReuse && !string.IsNullOrEmpty(workspacePath))
                {
                    // The folder holds the previous build this run was retried from, so it is the caller's to release
                    // once that result is finished with. Saying so keeps a kept folder explainable in the log.
                    OnLogReceived?.Invoke(LOG_STATUS_PREFIX + $"The temporary workspace '{workspacePath}' is kept: it belongs to the previous build this run reused.");
                }

                return false;
            }

            if (string.IsNullOrEmpty(workspacePath) || !IsOwnedWorkspacePath(workspacePath))
            {
                return false;
            }

            try
            {
                if (!Directory.Exists(workspacePath))
                {
                    return false;
                }

                bool removed = await Task.Run(() => Utilities.TryDeleteDirectory(workspacePath)).ConfigureAwait(false);
                if (!removed)
                {
                    // A folder that cannot be removed now (a locked WAV, a denied permission) is reported instead of
                    // failing the run: the rebuild already succeeded or failed on its own terms, and the next rebuild
                    // of the same source clears the folder again.
                    OnLogReceived?.Invoke(LOG_STATUS_PREFIX + $"[WARNING] The temporary workspace '{workspacePath}' could not be removed.");
                }
                else if (string.Equals(_lastWorkspacePath, workspacePath, StringComparison.OrdinalIgnoreCase))
                {
                    // The released folder is the one the tracked path named, so holding on to it would let a later
                    // run that failed before creating its own workspace resolve back to this deleted one.
                    _lastWorkspacePath = null;
                }

                return removed;
            }
            catch (Exception ex)
            {
                // An unexpected failure while releasing the folder is reported and never rethrown, so cleanup can
                // not mask the outcome the rebuild already produced.
                OnLogReceived?.Invoke(LOG_STATUS_PREFIX + $"[WARNING] The temporary workspace '{workspacePath}' could not be removed: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Determines whether a folder is one of the workspaces this tool creates under the temp root.
        /// </summary>
        /// <param name="workspacePath">The folder to test. Can be null or empty.</param>
        /// <returns><c>true</c> when the folder lies inside this tool's temp root.</returns>
        /// <remarks>
        /// The path being deleted comes from a result, and a result is data: only the folder
        /// <see cref="GetWorkspacePath"/> builds under the tool's own temp root is ever removed, so an unexpected
        /// value can never turn the cleanup into a delete of an unrelated directory.
        /// </remarks>
        private static bool IsOwnedWorkspacePath(string workspacePath)
        {
            try
            {
                string root = Path.GetFullPath(AppSettings.RebuildRoot)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return Path.GetFullPath(workspacePath).StartsWith(root, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        #endregion
        #region Workspace Setup & Path Resolution
        private sealed class WorkspaceBuildResult
        {
            public FsbManifest Manifest { get; set; }
            public List<string> Paths { get; set; }
        }

        /// <summary>
        /// Builds the rebuild workspace for an FSB5 Opus source using the in-house libopus decoder.
        /// </summary>
        /// <remarks>
        /// The generic workspace path enumerates sub-sounds through FMOD, which cannot open FSB5 Opus. The
        /// sample table and the in-house decoder already describe every sub-sound, so this path decodes each
        /// one to a WAV and writes the same manifest/build list the generic path produces.
        /// </remarks>
        private WorkspaceBuildResult BuildFsb5OpusWorkspace(string tempFsbPath, string audioSourcePath,
            IProgress<ProgressReport> progress, CancellationToken cancellationToken)
        {
            List<Utilities.Fsb5SampleEntry> entries = Utilities.ParseFsb5SampleTable(tempFsbPath, 0);
            if (entries == null || entries.Count == 0)
            {
                throw new InvalidDataException("The FSB5 Opus sample table could not be parsed.");
            }

            Utilities.Fsb5LoopInfo[] loopInfos = Utilities.GetFsb5LoopInfos(tempFsbPath, 0);
            var manifest = new FsbManifest
            {
                BuildFormat = SOUND_TYPE.OPUS,
                SubSounds = new List<SubSoundManifestInfo>()
            };
            var paths = new List<string>();
            int total = entries.Count;
            int processed = 0;

            foreach (Utilities.Fsb5SampleEntry entry in entries.OrderBy(e => e.Index))
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (entry.DataLength == 0)
                {
                    throw new InvalidDataException(
                        string.Format("The FSB5 Opus sub-sound '{0}' has no payload.", entry.Name));
                }

                var info = new AudioInfo
                {
                    Name = string.IsNullOrEmpty(entry.Name) ? "opus_" + entry.Index : entry.Name,
                    SourcePath = tempFsbPath,
                    OriginalSourcePath = tempFsbPath,
                    FileOffset = 0,
                    Index = entry.Index,
                    DataOffset = entry.DataOffset,
                    DataLength = entry.DataLength,
                    Channels = Math.Max(1, entry.Channels),
                    Frequency = entry.Frequency > 0 ? entry.Frequency : 48000,
                    Bits = 16,
                    Format = SOUND_FORMAT.BITSTREAM,
                    Fsb5Codec = Utilities.Fsb5CodecOpus,
                    Type = SOUND_TYPE.OPUS,
                    LengthPcm = (uint)Math.Max(0, entry.SampleCount)
                };

                bool hasLoop = loopInfos != null && entry.Index >= 0 && entry.Index < loopInfos.Length
                    && loopInfos[entry.Index].HasLoop;
                if (hasLoop)
                {
                    int rate = info.Frequency;
                    info.LoopStartSamples = loopInfos[entry.Index].LoopStartSample;
                    info.LoopEndSamples = loopInfos[entry.Index].LoopEndSample;
                    info.LoopStart = Utilities.SamplesToMs(info.LoopStartSamples, rate);
                    info.LoopEnd = Utilities.SamplesToMs(info.LoopEndSamples, rate);
                }

                byte[] wav = Utilities.TryDecodeOpusToWav(info);
                if (wav == null || wav.Length <= 44)
                {
                    throw new InvalidDataException(
                        string.Format("The FSB5 Opus sub-sound '{0}' could not be decoded.", info.Name));
                }

                string indexFolder = entry.Index.ToString("D3");
                string subDirectoryPath = Path.Combine(audioSourcePath, indexFolder);
                Directory.CreateDirectory(subDirectoryPath);
                string wavStem = Utilities.SanitizeFileName(
                    info.Name, Utilities.AvailableStemUnits(subDirectoryPath, EXTENSION_WAV, 0));
                string fileNameOnly = wavStem + EXTENSION_WAV;
                string fullWavPath = Path.Combine(subDirectoryPath, fileNameOnly);
                File.WriteAllBytes(fullWavPath, wav);

                manifest.SubSounds.Add(new SubSoundManifestInfo
                {
                    Index = entry.Index,
                    Name = info.Name,
                    OriginalFileName = Path.Combine(indexFolder, fileNameOnly),
                    Looping = hasLoop,
                    LoopStartSamples = hasLoop ? info.LoopStartSamples : 0,
                    LoopEndSamples = hasLoop ? info.LoopEndSamples : 0
                });
                paths.Add(fullWavPath);

                processed++;
                int subProgress = 15 + (int)(((float)processed / total) * 80);
                progress?.Report(new ProgressReport(
                    string.Format("Extracting original sound {0}/{1}...", processed, total), subProgress));
            }

            return new WorkspaceBuildResult { Manifest = manifest, Paths = paths };
        }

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

            // Two paths on purpose: the workspace NAME follows the container the user loaded, while every read
            // uses the path the loader actually parsed. For an encrypted container those differ - the read path
            // is the decrypted copy - and reading the original here would copy ciphertext into the build.
            string ioSourcePath = audioInfo.SourcePath;
            string displaySourcePath = Utilities.GetDisplaySourcePath(audioInfo);
            long fsbOffset = targetNode.FsbChunkOffset;

            // Generate a workspace name from the full source path and offset, so two containers that share a file
            // name in different folders never share an extracted-audio folder.
            string workspacePath = GetWorkspacePath(displaySourcePath, fsbOffset);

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
                    workspacePath = Path.Combine(Path.GetDirectoryName(workspacePath),
                        Utilities.TruncateComponent(
                            Path.GetFileName(workspacePath) + "_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                            WORKSPACE_NAME_MAX_UNITS));
                    OnLogReceived?.Invoke($"[WARNING] The previous workspace could not be deleted; continuing in '{workspacePath}'.");
                }
            }
            _activeWorkspacePath = workspacePath;
            _lastWorkspacePath = workspacePath;
            Directory.CreateDirectory(workspacePath);

            string audioSourcePath = Path.Combine(workspacePath, AUDIO_SOURCE_FOLDER_NAME);
            Directory.CreateDirectory(audioSourcePath);

            // Step 2: Extract the raw FSB chunk to a temporary file.
            progress?.Report(new ProgressReport("Reading source FSB data...", 10));
            string tempFsbPath = Path.Combine(workspacePath, SOURCE_FSB_FILE_NAME);

            using (var sourceFs = new FileStream(ioSourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, AppConstants.BufferSizeSmall, true))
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
            WorkspaceBuildResult buildData;
            if (Utilities.ReadFsb5Codec(tempFsbPath, 0) == Utilities.Fsb5CodecOpus)
            {
                buildData = await Task.Run(
                    () => BuildFsb5OpusWorkspace(tempFsbPath, audioSourcePath, progress, cancellationToken),
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                buildData = await Task.Run(() =>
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

                // If there are no sub-sounds in the container, return the empty manifest.
                if (totalNumSubSounds <= 0)
                {
                    return new WorkspaceBuildResult { Manifest = finalManifest, Paths = finalPaths };
                }

                // Prepare for parallel extraction.
                int processedCount = 0;
                var concurrentResults = new System.Collections.Concurrent.ConcurrentBag<(SubSoundManifestInfo Info, string Path)>();
                var partitioner = System.Collections.Concurrent.Partitioner.Create(0, totalNumSubSounds);

                // Read loop presence from the FSB5 sample-header table once: FMOD reports LOOP_OFF for FSB5
                // sub-sounds even when they loop, so the type-3 extra flag is the only reliable signal.
                Utilities.Fsb5LoopInfo[] loopInfos = Utilities.GetFsb5LoopInfos(tempFsbPath, 0);

                // Configure the bitstream estimate tolerance and the parallelism multiplier for oversubscription.
                // Largest gap between a bitstream sub-sound's declared PCM length and the bytes it really decodes
                // to that is still treated as an estimate rather than a truncated stream. The sample table rounds a
                // bitstream duration up to whole frames, so a container can declare a length the frames do not
                // reach: measured on the Hard Reset corpus the shortfall is whole MPEG Layer III frames (1152
                // samples per channel), two of them in the worst case. Eight 16-bit stereo frames are well inside
                // this bound, while a genuinely truncated stream loses far more and stays refused.
                const uint maxBitstreamLengthSlack = 8 * 1152 * 2 * 2;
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

                                    // fsbankcl.exe and FMOD are native and do not understand long paths, so the
                                    // workspace WAV name is clamped against the actual directory budget.
                                    string wavStem = Utilities.SanitizeFileName(
                                        name, Utilities.AvailableStemUnits(subDirectoryPath, EXTENSION_WAV, 0));
                                    string fileNameOnly = wavStem + EXTENSION_WAV;
                                    string fullWavPath = Path.Combine(subDirectoryPath, fileNameOnly);

                                    const int riffSizeOverhead = 36;
                                    if (lenBytes > (uint)(int.MaxValue - riffSizeOverhead))
                                    {
                                        throw new InvalidOperationException($"Sub-sound '{name}' ({lenBytes} bytes) exceeds the 32-bit WAV header range.");
                                    }

                                    // A zero declaration would write a header-only WAV and hand fsbankcl a silent sample.
                                    if (lenBytes == 0)
                                    {
                                        throw new InvalidOperationException($"Sub-sound '{name}' reports zero PCM bytes; the rebuild input would contain no audio.");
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

                                            RESULT readResult = subSound.readData(buf, out uint read);
                                            if (read == 0)
                                            {
                                                // Only the end of the data may end the loop quietly; any other result
                                                // would otherwise become a silently short workspace WAV.
                                                if (readResult != RESULT.OK && readResult != RESULT.ERR_FILE_EOF)
                                                {
                                                    throw new InvalidOperationException($"Sub-sound '{name}' could not be read ({readResult}).");
                                                }
                                                break;
                                            }
                                            wavFs.Write(buf, 0, (int)read);
                                            totalRead += read;
                                        }

                                        if (totalRead < lenBytes)
                                        {
                                            // The declared PCM length is an estimate: the sample table rounds a bitstream
                                            // duration up to whole frames, and FMOD decodes that stream into signed PCM16
                                            // for this container. Either way a container can declare more PCM bytes than
                                            // its frames produce. Rewrite the header from what was really read when the
                                            // shortfall is only a few frames; a larger gap means the stream is genuinely
                                            // truncated and must still be refused.
                                            if (totalRead > 0 && lenBytes - totalRead <= maxBitstreamLengthSlack)
                                            {
                                                int bitDepthShort = bits > 0 ? bits : DEFAULT_BIT_DEPTH;
                                                byte[] corrected = Utilities.CreateWavHeader(
                                                    (int)totalRead, (int)rate, ch, bitDepthShort, false,
                                                    hasLoop ? loopStartSample : (uint?)null,
                                                    hasLoop ? loopEndSample : (uint?)null);
                                                wavFs.Position = 0;
                                                wavFs.Write(corrected, 0, corrected.Length);
                                                wavFs.SetLength(corrected.Length + totalRead);
                                            }
                                            else
                                            {
                                                // The header already declares lenBytes; publishing a shorter data chunk
                                                // would hand fsbankcl a contradictory WAV.
                                                throw new InvalidOperationException($"Sub-sound '{name}' produced {totalRead} of {lenBytes} PCM bytes.");
                                            }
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

                return new WorkspaceBuildResult { Manifest = finalManifest, Paths = finalPaths };
            }).ConfigureAwait(false);
            }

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

            // Normalize trailing separator on root to prevent duplicate separators (e.g., "C:\dir\\")
            // which causes false positive traversal detection when baseDirectory has a trailing slash or is a drive root.
            string rootWithSeparator = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string rootWithoutSeparator = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            // The comparison has to include the trailing separator, otherwise "C:\work" would also accept
            // "C:\workspace-escape".
            if (!combined.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(combined, rootWithoutSeparator, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(combined, rootWithSeparator, StringComparison.OrdinalIgnoreCase))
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

                    // Replacements produced by this application are already canonical WAV files. Re-decoding one
                    // through FMOD is unnecessary and can deadlock for large multichannel samples, so copy it
                    // directly into the workspace. Non-WAV replacements keep the decoding path.
                    if (string.Equals(Path.GetExtension(item.NewFilePath), ".wav", StringComparison.OrdinalIgnoreCase))
                    {
                        File.Copy(item.NewFilePath, targetWavPath, true);
                    }
                    else
                    {
                        await _extractionService.ExtractSingleWavAsync(tempInfo, targetWavPath, null, true, cancellationToken);
                    }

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
                    bool hasUsableLoopPoints = reappliesLoop && (loopStartSample != 0 || loopEndSample != 0);

                    if (hasUsableLoopPoints)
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

                        if (!applied)
                        {
                            // No usable loop was produced, so the replacement's own loop metadata must not reach the
                            // encoder: it would loop a sub-sound whose manifest now records none.
                            Utilities.StripLoopsFromWavFile(targetWavPath);
                        }
                    }
                    else
                    {
                        // No loop can be applied here: either the source records none, or it records one but no usable
                        // sample points were resolved (an old manifest without them). In both cases a replacement that
                        // already carries loop metadata must not hand it to the encoder, which used to publish a
                        // looping sound for a target whose manifest and source both say it does not loop.
                        Utilities.StripLoopsFromWavFile(targetWavPath);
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
        #region Loop Validation & WAV Sample Helpers
        // The plain 44-byte PCM WAV layout the extraction service writes and Utilities.ApplyLoopToWavFile produces:
        // RIFF(4) + size(4) + WAVE(4) + "fmt "(4) + size(4) + fmt(16) + "data"(4) + size(4). The loop reader no longer
        // relies on this layout - TryGetCanonicalWavSampleCount takes its sample count from
        // Utilities.TryReadWavDataLayout, which walks the chunks - so only WAV_RIFF_SIGNATURE is still referenced
        // (by PatchRiffSizes) and the six other constants below are unused.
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
            if (!Utilities.TryReadWavDataLayout(wavPath, out Utilities.WavDataLayout layout)
                || layout.BlockAlign <= 0
                || layout.DataLength <= 0)
            {
                return false;
            }

            lengthSamples = (uint)(layout.DataLength / layout.BlockAlign);
            return true;
        }

        #endregion
        #region fsbankcl Binary-Search Build
        /// <summary>
        /// Suffix of the best build kept aside while a lower quality is retried, so a retry that finds nothing cannot
        /// lose it.
        /// </summary>
        private const string EXTENSION_KEEP = ".keep";

        /// <summary>
        /// Maximum number of quality trials over the whole search: each round gets its own budget, and this total caps the search.
        /// </summary>
        /// <remarks>
        /// The quality search is repeated once when the loop restoration pushes the delivered file past the target
        /// size. A single shared counter let that retry run out of trials before it could test the lower qualities, so
        /// the rounds are counted separately; this total is what keeps the whole search bounded.
        /// </remarks>
        private const int BINARY_SEARCH_TOTAL_MAX_ATTEMPTS = BINARY_SEARCH_MAX_ATTEMPTS * 2;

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
        /// <remarks>
        /// The search never ends in a dead end that hides an available build. A search that fits nothing is followed by
        /// one build at quality 0 measured against the chunk itself, and a build that still does not fit is offered
        /// through the oversize confirmation instead of being discarded. When the loop restoration pushes the delivered
        /// file past the target size, the next round keeps the candidate it replaces in a <c>.keep</c> file and restores
        /// it if the round finds nothing. Progress percentages only ever advance, because the caller's bar must not
        /// jump back when a round is repeated.
        /// </remarks>
        private async Task<RebuildResult> RunFsBankClWithSizeModeAsync_BinarySearch(
            string sourceAudioPath,
            string outputPath,
            RebuildOptions options,
            long targetSize,
            IProgress<ProgressReport> progress,
            bool forceOversize,
            Utilities.Fsb5LoopInfo[] originalLoops,
            CancellationToken cancellationToken = default(CancellationToken),
            bool isIntermediateChunk = false,
            bool stripNameTable = false)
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
                var fixedBuild = await BuildAndGetSizeAsync(sourceAudioPath, outputPath, options, options.Quality, buildProgress, cancellationToken, stripNameTable);
                long newSize = fixedBuild.Size;

                if (newSize == -1)
                {
                    return new RebuildResult
                    {
                        Status = RebuildStatus.Failed,
                        Message = fixedBuild.StripFailure ?? "fsbankcl.exe build failed."
                    };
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

            // A caller that only needs the bank rebuilt encodes once at the requested quality: the search range
            // collapses to that one value, so the loop below runs a single trial and the size check, loop
            // restoration and padding that follow still apply.
            if (options.SkipQualitySearch)
            {
                int fixedQuality = options.Quality < 0 ? 0 : (options.Quality > 100 ? 100 : options.Quality);
                minQuality = fixedQuality;
                maxQuality = fixedQuality;
            }
            int bestKnownQuality = -1;
            string bestKnownGoodFilePath = null;

            // The search is repeated once when the loop restoration pushes the delivered file past the target size.
            // Each round gets its own trial budget, so the retry cannot eat the trials of the round before it, while
            // the total keeps the whole search bounded however often a round is repeated.
            int roundAttempts = 0;
            int totalAttempts = 0;

            // Pre-calculate maximum loop overhead (12 bytes per loop in FSB5: 4-byte flag header + 8-byte payload)
            // to prevent ApplyLoopFallbackForContainer from expanding the rebuilt container beyond targetSize.
            int loopOverhead = (originalLoops != null)
                ? originalLoops.Count(l => l.HasLoop) * 12
                : 0;
            long searchTargetSize = Math.Max(0, targetSize - loopOverhead);

            // The candidate that a retry round replaces. It is only removed once the file that is really delivered has
            // been chosen, so a retry that finds nothing can put it back instead of failing with nothing at all.
            string keptCandidatePath = null;

            long finalSize = 0;
            bool deliveredFromKeptCandidate = false;

            // Every report of this search goes through the one place that knows the highest percentage handed to the
            // caller so far, so a retry round, the lowest-quality build and the closing messages can only advance the
            // bar. A status-only report (-1) passes through untouched and does not move the watermark.
            int lastPercentage = 0;
            void ReportSearch(string status, int percentage)
            {
                if (percentage >= 0)
                {
                    if (percentage < lastPercentage)
                    {
                        percentage = lastPercentage;
                    }
                    lastPercentage = percentage;
                }

                progress?.Report(new ProgressReport(status, percentage));
            }

            ReportSearch("Starting binary search for optimal quality...", 0);

            while (true)
            {
                while (minQuality <= maxQuality
                    && roundAttempts < BINARY_SEARCH_MAX_ATTEMPTS
                    && totalAttempts < BINARY_SEARCH_TOTAL_MAX_ATTEMPTS)
                {
                    // Each trial spawns fsbankcl, so the search is the longest part of a rebuild and the place a cancel
                    // request has to be honoured. The token is passed into the build, which kills the running
                    // fsbankcl.exe, so a cancel during a trial abandons that trial instead of letting it finish.
                    if (cancellationToken.IsCancellationRequested)
                    {
                        ReportSearch("[CANCELLED] Quality search stopped by user.", 100);
                        Utilities.TryDeleteFile(bestKnownGoodFilePath);
                        Utilities.TryDeleteFile(keptCandidatePath);
                        return new RebuildResult { Status = RebuildStatus.CancelledByUser, Message = "Rebuild cancelled by user." };
                    }

                    roundAttempts++;
                    totalAttempts++;
                    int trialAttempt = roundAttempts;
                    int midQuality = minQuality + (maxQuality - minQuality) / 2;
                    string tempBuildPath = outputPath + EXTENSION_TEMP;

                    // Create a progress handler that scopes updates to the current optimization trial. The trial
                    // number and its quality are captured, so a report that arrives late still describes its own trial
                    // instead of whichever one happens to be running by then.
                    int trialQuality = midQuality;
                    var trialProgress = new Progress<ProgressReport>(report =>
                    {
                        double progressWithinBuildPhase = ((double)(trialAttempt - 1) / BINARY_SEARCH_MAX_ATTEMPTS) + (report.Percentage / 100.0 / BINARY_SEARCH_MAX_ATTEMPTS);
                        int overallPercentage = (int)(progressWithinBuildPhase * 100);
                        string detailedStatus = string.Format(MSG_OPTIMIZING_FORMAT, trialAttempt, trialQuality, report.Status);
                        ReportSearch(detailedStatus, overallPercentage);
                    });

                    var trialBuild = await BuildAndGetSizeAsync(sourceAudioPath, tempBuildPath, options, midQuality, trialProgress, cancellationToken, stripNameTable);
                    long currentSize = trialBuild.Size;

                    if (trialBuild.StripFailure != null)
                    {
                        // Every remaining quality would hit the same storage failure; report the real cause instead
                        // of exhausting the search and claiming no quality fits.
                        Utilities.TryDeleteFile(tempBuildPath);
                        Utilities.TryDeleteFile(keptCandidatePath);
                        return new RebuildResult { Status = RebuildStatus.Failed, Message = trialBuild.StripFailure };
                    }

                    if (currentSize != -1 && currentSize <= searchTargetSize)
                    {
                        bestKnownQuality = midQuality;
                        minQuality = midQuality + 1;
                        Utilities.TryDeleteFile(bestKnownGoodFilePath);
                        bestKnownGoodFilePath = outputPath + EXTENSION_GOOD;
                        File.Move(tempBuildPath, bestKnownGoodFilePath);
                    }
                    else
                    {
                        maxQuality = midQuality - 1;
                        Utilities.TryDeleteFile(tempBuildPath);
                    }
                }

                if (bestKnownQuality == -1)
                {
                    // An intermediate embedded chunk cannot grow at all: the bytes that follow it are copied over
                    // verbatim, so the oversize confirmation is not open to it and a search without a fit stays a
                    // failure instead of producing a bank that would corrupt the container.
                    if (isIntermediateChunk)
                    {
                        string msg = $"Could not find any quality that fits within {targetSize} bytes.";
                        ReportSearch(msg, 100);
                        Utilities.TryDeleteFile(bestKnownGoodFilePath);
                        Utilities.TryDeleteFile(keptCandidatePath);
                        return new RebuildResult { Status = RebuildStatus.Failed, Message = msg };
                    }

                    // The search can end without ever having tried the lowest quality, and every trial was measured
                    // against the size reserved for the loop flags rather than the chunk itself. A build at quality 0
                    // against the real chunk size is therefore made before the run gives up: when it fits it is
                    // delivered, and when it does not it becomes the candidate the oversize decision can offer.
                    const int lowestQuality = 0;
                    string lowestBuildPath = outputPath + EXTENSION_TEMP;
                    ReportSearch("No quality fitted the reserved size; building at the lowest quality...", lastPercentage);

                    var lowestProgress = new Progress<ProgressReport>(report =>
                    {
                        string detailedStatus = string.Format(MSG_OPTIMIZING_FORMAT, roundAttempts, lowestQuality, report.Status);
                        ReportSearch(detailedStatus, lastPercentage);
                    });

                    var lowestBuild = await BuildAndGetSizeAsync(sourceAudioPath, lowestBuildPath, options, lowestQuality, lowestProgress, cancellationToken, stripNameTable);

                    long lowestSize = -1;
                    if (lowestBuild.StripFailure != null)
                    {
                        // A storage failure is deterministic, so no quality can produce a usable bank here. It is
                        // reported and the kept candidate, when there is one, decides the outcome below.
                        OnLogReceived?.Invoke("[ERROR] " + lowestBuild.StripFailure);
                        Utilities.TryDeleteFile(lowestBuildPath);
                    }
                    else if (lowestBuild.Size >= 0)
                    {
                        lowestSize = lowestBuild.Size;
                    }
                    else
                    {
                        Utilities.TryDeleteFile(lowestBuildPath);
                    }

                    // A candidate kept by a retry round is the result of a fit search, so an oversized lowest-quality
                    // build must not replace a smaller one; a build that fits the chunk always wins. Without a kept
                    // candidate the lowest-quality build is the only candidate there is.
                    long keptSize = File.Exists(keptCandidatePath) ? new FileInfo(keptCandidatePath).Length : -1;

                    if (lowestSize >= 0 && (keptSize < 0 || lowestSize <= targetSize || lowestSize <= keptSize))
                    {
                        bestKnownGoodFilePath = outputPath + EXTENSION_GOOD;
                        Utilities.TryDeleteFile(bestKnownGoodFilePath);
                        File.Move(lowestBuildPath, bestKnownGoodFilePath);
                        bestKnownQuality = lowestQuality;
                        ReportSearch(string.Format(
                            "The lowest quality produced {0} bytes for a {1}-byte chunk.", lowestSize, targetSize), lastPercentage);
                    }
                    else if (keptSize >= 0)
                    {
                        // Nothing was built, or the lowest quality came out larger than the candidate the retry round
                        // put aside. That candidate is the best result this run has, so it is restored and delivered
                        // through the oversize decision instead of being lost.
                        Utilities.TryDeleteFile(lowestBuildPath);
                        Utilities.TryDeleteFile(outputPath);
                        File.Move(keptCandidatePath, outputPath);
                        deliveredFromKeptCandidate = true;
                        ReportSearch(string.Format(
                            "The retry found no quality that fits; the best build produced so far is kept ({0} bytes).",
                            keptSize), lastPercentage);
                    }
                    else
                    {
                        string msg = $"Could not find any quality that fits within {targetSize} bytes.";
                        ReportSearch(msg, 100);
                        Utilities.TryDeleteFile(bestKnownGoodFilePath);
                        Utilities.TryDeleteFile(keptCandidatePath);
                        return new RebuildResult { Status = RebuildStatus.Failed, Message = msg };
                    }
                }

                if (!deliveredFromKeptCandidate)
                {
                    ReportSearch(string.Format(MSG_OPTIMAL_QUALITY_FORMAT, bestKnownQuality), 95);

                    if (File.Exists(bestKnownGoodFilePath))
                    {
                        Utilities.TryDeleteFile(outputPath);
                        File.Move(bestKnownGoodFilePath, outputPath);
                        bestKnownGoodFilePath = null;
                    }
                    else
                    {
                        return new RebuildResult { Status = RebuildStatus.Failed, Message = "Internal error: Best build file was not found." };
                    }

                    // Restore whole-file loops fsbankcl normalised away, before the final padding step so the padding
                    // target and the reported size stay exact.
                    finalSize = ApplyLoopFallbackForContainer(outputPath, originalLoops, progress);
                }
                else
                {
                    // The restored candidate was measured together with its loop restoration before it was put aside.
                    finalSize = new FileInfo(outputPath).Length;
                }

                // The loop restoration can grow the delivered file past the target even though its own trial fitted.
                // One more round below this quality can still fit, but the candidate this round produced is kept
                // first: deleting it here is what left the search with nothing to deliver when the retry that follows
                // found no fit either. The retry round gets its own trial budget; the total attempt limit is what
                // bounds the whole search.
                if (finalSize > targetSize
                    && bestKnownQuality > 1
                    && totalAttempts < BINARY_SEARCH_TOTAL_MAX_ATTEMPTS)
                {
                    ReportSearch(string.Format(
                        "Loops restored: {0} bytes. Retrying below {1}% quality...", finalSize, bestKnownQuality), lastPercentage);

                    Utilities.TryDeleteFile(keptCandidatePath);
                    keptCandidatePath = outputPath + EXTENSION_KEEP;
                    File.Move(outputPath, keptCandidatePath);

                    maxQuality = bestKnownQuality - 1;
                    // The retry round may use quality 0: it is the last chance to fit, and the candidate kept above
                    // makes a round that finds nothing harmless.
                    minQuality = 0;
                    bestKnownQuality = -1;
                    roundAttempts = 0;
                    continue;
                }

                break;
            }

            // The file that is delivered has been chosen, so a candidate kept for a retry is not needed any more.
            // Restoring it above moved it away already, which makes this a no-op for that path.
            Utilities.TryDeleteFile(keptCandidatePath);

            // The fit decision above was taken on the trial's own size, and the loop restore then adds bytes to the
            // container. A build that fitted by less than that overhead is oversized now, so the confirmation the
            // fixed-format path performs has to run here too instead of delivering a bank that no longer fits.
            if (finalSize > targetSize)
            {
                if (isIntermediateChunk)
                {
                    string msg = $"Rebuilt FSB ({finalSize} bytes) exceeds original chunk ({targetSize} bytes). Intermediate embedded chunks cannot be expanded without corrupting the container.";
                    ReportSearch($"[ERROR] {msg}", 100);
                    return new RebuildResult
                    {
                        Status = RebuildStatus.Failed,
                        Message = msg
                    };
                }

                if (!forceOversize)
                {
                    ReportSearch("Build resulted in oversized file. Awaiting user confirmation...", 50);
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
                ReportSearch(string.Format(MSG_PADDING_FSB_FORMAT, targetSize - finalSize), 98);
                using (var fs = new FileStream(outputPath, FileMode.Append, FileAccess.Write))
                {
                    fs.SetLength(targetSize);
                }
            }

            ReportSearch("Build successful.", 100);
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
            // Reading uses the parsed path; the overwrite guard uses the container the user loaded.
            string sourcePath = targetNode.CachedAudio.SourcePath;
            long fsbOffset = targetNode.FsbChunkOffset;

            if (!File.Exists(newFsbPath))
            {
                throw new FileNotFoundException("Rebuilt FSB file not found.", newFsbPath);
            }

            // Patching over the source container is never allowed: the source is still open for reading.
            if (string.Equals(
                Path.GetFullPath(Utilities.GetDisplaySourcePath(targetNode.CachedAudio)),
                Path.GetFullPath(finalSavePath),
                StringComparison.OrdinalIgnoreCase))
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

            string tempPath = Path.Combine(finalDirectory,
                Path.GetFileName(finalSavePath) + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + EXTENSION_TEMP);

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
                    if (newFsbFs.Length > oldFsbLength && HasDataAfterChunk(sourceFs, fsbOffset + oldFsbLength, oldFsbLength))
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

                // A RIFF bank carries the container length in its header and the FSB length in the chunk that
                // holds it. Both become stale when the rebuilt FSB has a different size, so patch them before
                // publishing. A container whose size field cannot be updated is not published as a success.
                if (!PatchRiffSizes(tempPath, fsbOffset, oldFsbLength, newFsbLength, out string riffReason))
                {
                    throw new InvalidDataException(
                        "The rebuilt FSB was written, but the container's size field could not be updated: " +
                        riffReason + ". The output was left unchanged.");
                }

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
                // The FSB5 sample-table reader accepts a declared data section that is up to 32 bytes longer
                // than the file (the Hard Reset access-hack tail), so validation must use the same allowance;
                // a larger shortfall still means the data section was not written completely.
                const int fsb5TailPaddingSlack = 32;
                if (chunkLength > availableLength + fsb5TailPaddingSlack)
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
        private static bool PatchRiffSizes(string path, long fsbOffset, long oldFsbLength, long newFsbLength, out string reason)
        {
            reason = null;

            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                if (fs.Length < 12)
                {
                    // Not a RIFF container (a standalone FSB is longer than 12 bytes), so no size field exists.
                    return true;
                }

                byte[] header = new byte[12];
                if (fs.Read(header, 0, header.Length) != header.Length
                    || Encoding.ASCII.GetString(header, 0, 4) != WAV_RIFF_SIGNATURE)
                {
                    // A standalone FSB carries no RIFF header to update.
                    return true;
                }

                long fileLength = fs.Length;
                if (fileLength - 8 > uint.MaxValue)
                {
                    reason = "the RIFF size exceeds the 32-bit field";
                    return false;
                }

                fs.Seek(4, SeekOrigin.Begin);
                WriteLittleEndianUInt32(fs, (uint)(fileLength - 8));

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

                    // The rebuilt FSB can sit in the SND chunk, in another RIFF chunk, or at the start of a
                    // standalone FSB. Patch the size field of whichever chunk actually contains it; the old
                    // shape only looked at "SND " and silently left any other layout with a stale length.
                    if (fsbOffset >= bodyOffset && fsbOffset < bodyOffset + chunkSize)
                    {
                        // When the containing chunk reaches the end of the file, its length is exactly the
                        // remaining bytes. That also repairs a source whose chunk size was already stale (the
                        // v3.3.1 bank outputs). Otherwise it changes by the rebuilt FSB's size difference.
                        bool chunkReachesEnd = bodyOffset + chunkSize + (chunkSize & 1) >= fileLength;
                        bool fsbReachesEnd = fsbOffset + oldFsbLength >= fileLength;
                        long newSize = (chunkReachesEnd || fsbReachesEnd)
                            ? fileLength - bodyOffset
                            : (long)chunkSize + delta;
                        if (newSize < 0 || newSize > uint.MaxValue)
                        {
                            reason = string.Format(
                                "the rebuilt size {0} does not fit the '{1}' chunk's 32-bit size field",
                                newSize,
                                chunkId.Trim());
                            return false;
                        }

                        fs.Seek(chunkOffset + 4, SeekOrigin.Begin);
                        WriteLittleEndianUInt32(fs, (uint)newSize);
                        return true;
                    }

                    long nextOffset = bodyOffset + chunkSize + (chunkSize & 1);
                    if (nextOffset <= chunkOffset)
                    {
                        break;
                    }

                    chunkOffset = nextOffset;
                }

                reason = string.Format(
                    "no RIFF chunk contains the rebuilt FSB at offset 0x{0:X}", fsbOffset);
                return false;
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
        /// Win32 <c>MoveFileEx</c> P/Invoke used as the atomic replace fallback.
        /// </summary>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool MoveFileEx(string existingFileName, string newFileName, uint flags);

        private const uint MOVEFILE_REPLACE_EXISTING = 0x00000001;
        private const uint MOVEFILE_WRITE_THROUGH = 0x00000008;

        /// <summary>
        /// Moves a completed temporary file onto the final destination path.
        /// </summary>
        /// <param name="tempPath">The path of the fully written temporary file. Must exist.</param>
        /// <param name="finalPath">The destination path. Must not be null.</param>
        private static void ReplaceOutputFile(string tempPath, string finalPath)
        {
            if (!File.Exists(finalPath))
            {
                File.Move(tempPath, finalPath);
                return;
            }

            try
            {
                File.Replace(tempPath, finalPath, null);
                return;
            }
            catch (IOException)
            {
                // Some volumes cannot replace a file in place (network shares, removable media).
            }
            catch (PlatformNotSupportedException)
            {
            }

            // Stage a complete copy first. Copying directly over the destination truncates it before the new bytes
            // are written, so an interrupted copy destroyed the previous good build; a failed move now leaves the
            // old file untouched and reports the Win32 error instead.
            string stagedPath = finalPath + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + EXTENSION_GOOD;
            try
            {
                File.Copy(tempPath, stagedPath, true);
                if (!MoveFileEx(stagedPath, finalPath, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
                {
                    throw new IOException(
                        $"The rebuilt file could not be moved into place (Win32 error {Marshal.GetLastWin32Error()}). The previous file was left unchanged.");
                }
            }
            finally
            {
                Utilities.TryDeleteFile(stagedPath);
            }

            Utilities.TryDeleteFile(tempPath);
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
        /// <exception cref="IOException">
        /// The source ended before <paramref name="bytesToCopy"/> bytes were read. Treating that as a normal
        /// end-of-input assembled the rebuilt container from a truncated prefix and published it as a success, so the
        /// shortfall has to fail the patch instead.
        /// </exception>
        private async Task CopyStreamRangeAsync(Stream input, Stream output, long bytesToCopy)
        {
            byte[] buffer = new byte[AppConstants.BufferSizeXLarge];
            long totalRead = 0;
            while (totalRead < bytesToCopy)
            {
                int toRead = (int)Math.Min(buffer.Length, bytesToCopy - totalRead);
                int read = await input.ReadAsync(buffer, 0, toRead).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }
                await output.WriteAsync(buffer, 0, read).ConfigureAwait(false);
                totalRead += read;
            }

            if (totalRead != bytesToCopy)
            {
                throw new IOException($"The source stream ended after {totalRead} of {bytesToCopy} bytes; the container changed while it was being patched.");
            }
        }

        #endregion
        #endregion

    }
}