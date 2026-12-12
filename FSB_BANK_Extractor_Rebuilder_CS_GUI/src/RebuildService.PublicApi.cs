/**
 * @file RebuildService.PublicApi.cs
 * @brief Public API of the rebuild service (one part of the partial RebuildService class).
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>RebuildService</c> class: the public surface that other
 * components call, namely <c>ForceKillChildProcess</c> and <c>RebuildAsync</c>, together
 * with the private helpers they rely on (<c>RunRebuildCoreAsync</c>, <c>CollectGarbageAsync</c>,
 * <c>CreateSuccessResult</c> and <c>IsChildProcessStarted</c>).
 * The code is a verbatim move from the former single-file RebuildService.cs.
 *
 * <c>RebuildAsync</c> is a thin wrapper around the rebuild workflow (<c>RunRebuildCoreAsync</c>):
 * it releases the temporary workspace of a run that ended in a terminal status from its own
 * <c>finally</c>, once the result is known. The decision itself lives in
 * <c>RebuildService.Workflow.cs</c> (<c>EvaluateWorkspaceRelease</c>), which keeps a successful
 * build and an oversize confirmation in place for their owners.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-12
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class RebuildService
    {
        #region 3. Public Methods

        #region Child Process Termination & Liveness Check
        /// <summary>
        /// Forces the termination of the currently active child process (fsbankcl.exe), if any.
        /// </summary>
        /// <remarks>
        /// This method is primarily used during application shutdown to ensure no orphaned processes remain.
        /// It tolerates every lifecycle state: a null reference, an instance that was never started, a process that
        /// has already exited, and a running process. After <see cref="Process.Kill()"/> it waits up to
        /// <see cref="KILL_WAIT_TIMEOUT_MS"/> milliseconds for the process to actually exit. Every outcome except the
        /// null reference, which returns without anything to report, is reported through
        /// <see cref="OnLogReceived"/> instead of being silently swallowed, and no exception is allowed to
        /// escape so that shutdown is never interrupted. Termination is limited to the direct child because
        /// <see cref="Process.Kill()"/> has no entire-process-tree overload on .NET Framework 4.8.
        /// </remarks>
        public void ForceKillChildProcess()
        {
            // Capture the reference locally to avoid races with the build loop clearing the field.
            var proc = Volatile.Read(ref _activeChildProcess);
            if (proc == null)
            {
                // Nothing is tracked, so there is nothing to terminate.
                return;
            }

            try
            {
                // A Process instance that has never been started cannot be inspected via HasExited, so the
                // state is detected explicitly rather than letting a swallowed exception decide the outcome.
                if (!IsChildProcessStarted(proc))
                {
                    OnLogReceived?.Invoke(LOG_KILL_PREFIX + "Child process was never started; nothing to terminate.");
                    return;
                }

                if (proc.HasExited)
                {
                    OnLogReceived?.Invoke(LOG_KILL_PREFIX + "Child process had already exited; nothing to terminate.");
                    return;
                }

                proc.Kill();
                OnLogReceived?.Invoke(LOG_KILL_PREFIX + "Termination signal sent to fsbankcl.exe.");

                // Bounded, best-effort poll so a slow exit never stalls shutdown indefinitely.
                if (proc.WaitForExit(KILL_WAIT_TIMEOUT_MS))
                {
                    OnLogReceived?.Invoke(LOG_KILL_PREFIX + "fsbankcl.exe terminated.");
                }
                else
                {
                    OnLogReceived?.Invoke(LOG_KILL_PREFIX + "fsbankcl.exe did not exit within the wait window; continuing shutdown.");
                }
            }
            catch (Exception ex)
            {
                // Report the failure but never rethrow, so shutdown is guaranteed to proceed.
                OnLogReceived?.Invoke(LOG_KILL_PREFIX + "Failed to terminate fsbankcl.exe: " + ex.Message);
            }
        }

        /// <summary>
        /// Determines whether the supplied <see cref="Process"/> instance has actually been started.
        /// </summary>
        /// <param name="proc">The process instance to inspect. Must not be null.</param>
        /// <returns><c>true</c> if a process id is associated with the instance; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// Accessing <see cref="Process.Id"/> throws <see cref="InvalidOperationException"/> for an instance that has
        /// not been started, which is the reliable way to detect that state on .NET Framework 4.8.
        /// </remarks>
        private static bool IsChildProcessStarted(Process proc)
        {
            try
            {
                return proc.Id != 0;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }

        #endregion
        #region Rebuild Entry Point
        /// <summary>
        /// Asynchronously rebuilds the FSB container by replacing specified audio files.
        /// </summary>
        /// <param name="targetNode">The audio data node representing the target FSB container. Must not be null.</param>
        /// <param name="batchReplacements">A list of batch items containing replacement details. Must not be null and should contain at least one item.</param>
        /// <param name="finalSavePath">The full path where the rebuilt file will be saved. Must be a valid and writable file path.</param>
        /// <param name="options">Configuration options for the rebuild process. Must not be null.</param>
        /// <param name="progress">An object to report progress updates to the UI. Can be null if not needed.</param>
        /// <param name="forceOversize">If set to <c>true</c>, proceeds even if the file size exceeds the original; otherwise, requires user confirmation.</param>
        /// <param name="previousResult">The result of a previous attempt to allow workspace reuse. Can be null on the first attempt.</param>
        /// <returns>A <see cref="Task{TResult}"/> that represents the asynchronous operation. The task result contains a <see cref="RebuildResult"/> indicating success or failure.</returns>
        /// <remarks>
        /// Processing steps:
        ///  1) Calculate the exact size of the original FSB chunk.
        ///  2) Initialize the temporary workspace and extract original audio assets if not reusing a previous build.
        ///  3) Run the build tool, using binary search optimization for Vorbis.
        ///  4) Patch the newly built FSB data back into the final container file.
        ///  5) Finalize the operation and perform cleanup.
        ///
        /// The temporary workspace of a run that ended in <see cref="RebuildStatus.Failed"/> or
        /// <see cref="RebuildStatus.CancelledByUser"/> - or that produced no result at all - is released by this method
        /// itself, from a <c>finally</c> once the result is known, so a caller that never receives a usable result no
        /// longer has to remember to delete the folder. <see cref="RebuildStatus.Success"/> and
        /// <see cref="RebuildStatus.OversizedConfirmationNeeded"/> keep their folder: the first is owned by the caller
        /// that takes the delivered file from it, the second still has to supply <c>previousResult.TemporaryFsbPath</c>
        /// to the confirmation retry. A run that reused a previous result leaves that folder alone for the same reason.
        /// The release is idempotent, so the caller's own <see cref="ReleaseWorkspaceAsync"/> after this method returned
        /// is a no-op for a folder that is already gone.
        /// </remarks>
        /// <param name="cancellationToken">
        /// Cancels the rebuild. The token is bound to the running fsbankcl.exe through a kill registration, so the
        /// build in flight is terminated as well instead of finishing; the workflow also stops between phases and
        /// between quality trials, and the destination file is only written after those checks, so a cancelled run
        /// publishes no output file.
        /// </param>
        public async Task<RebuildResult> RebuildAsync(
            AudioDataNode targetNode,
            List<BatchItem> batchReplacements,
            string finalSavePath,
            RebuildOptions options,
            IProgress<ProgressReport> progress,
            bool forceOversize = false,
            RebuildResult previousResult = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            // A run that is retried from a previous result builds its container from the FSB that result left in the
            // workspace, so it works inside the caller's folder instead of one of its own. The release step below has to
            // know that: deleting that folder would invalidate the very result this run was started from.
            bool reusedPreviousWorkspace = previousResult != null
                && !string.IsNullOrEmpty(previousResult.TemporaryFsbPath);

            RebuildResult result = null;
            try
            {
                result = await RunRebuildCoreAsync(
                    targetNode,
                    batchReplacements,
                    finalSavePath,
                    options,
                    progress,
                    forceOversize,
                    previousResult,
                    cancellationToken).ConfigureAwait(false);

                return result;
            }
            finally
            {
                // The release runs from a finally after the result is known, because every exit path of the workflow
                // reaches it: an early refusal, a failed or cancelled build, and the run that threw out of the workflow
                // and left no result at all. That is what stops the extracted audio of a dead run from staying in the
                // temp folder until the next rebuild of the same container. A result that still owns its folder -
                // Success for the caller that takes the delivered file from it, OversizedConfirmationNeeded for the
                // confirmation retry that reads previousResult.TemporaryFsbPath - is kept by the decision table, and
                // cleanup can never mask the outcome the rebuild already produced.
                try
                {
                    await ReleaseTerminalWorkspaceAsync(result, reusedPreviousWorkspace).ConfigureAwait(false);
                }
                catch (Exception cleanupEx)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to release the rebuild workspace: {cleanupEx.Message}");
                }

                // Cleared only after the release: a result that names no folder is resolved through the workspace this
                // service tracked for the run, which is gone once this field is cleared.
                _activeWorkspacePath = null;
            }
        }

        #endregion
        #region Rebuild Workflow Core
        /// <summary>
        /// Runs one blocking garbage collection on the thread pool.
        /// </summary>
        /// <returns>A task that completes when the collection and finalizer drain finish.</returns>
        /// <remarks>
        /// The rebuild allocates multi-megabyte WAV and FSB buffers. The collection is only a reclaim hint, but it
        /// must not run on the captured UI context: the finalizer drain can take seconds on a large heap.
        /// </remarks>
        private static Task CollectGarbageAsync()
        {
            return Task.Run(() =>
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            });
        }

        /// <summary>
        /// Runs the rebuild workflow and returns its result without releasing the workspace it used.
        /// </summary>
        /// <param name="targetNode">The audio data node representing the target FSB container. Must not be null.</param>
        /// <param name="batchReplacements">The replacement items to write into the container. Must not be null.</param>
        /// <param name="finalSavePath">The full path where the rebuilt file is saved. Must not be null.</param>
        /// <param name="options">Configuration options for the rebuild process. Must not be null.</param>
        /// <param name="progress">An object to report progress updates to the UI. Can be null if not needed.</param>
        /// <param name="forceOversize">If set to <c>true</c>, proceeds even if the file size exceeds the original.</param>
        /// <param name="previousResult">The result of a previous attempt to allow workspace reuse. Can be null on the first attempt.</param>
        /// <param name="cancellationToken">Cancels the rebuild: the token also kills the running fsbankcl.exe build, and the workflow stops between phases and between quality trials.</param>
        /// <returns>The <see cref="RebuildResult"/> of the run.</returns>
        /// <remarks>
        /// This is the rebuild workflow itself, split out of <see cref="RebuildAsync"/> so that method can release the
        /// workspace from its <c>finally</c> with the finished result in hand. Nothing here deletes the folder the run
        /// worked in, because the result that names it is what the caller may still read the delivered file from.
        /// </remarks>
        private async Task<RebuildResult> RunRebuildCoreAsync(
            AudioDataNode targetNode,
            List<BatchItem> batchReplacements,
            string finalSavePath,
            RebuildOptions options,
            IProgress<ProgressReport> progress,
            bool forceOversize,
            RebuildResult previousResult,
            CancellationToken cancellationToken)
        {
            string workspacePath = previousResult?.WorkspacePath;

            // A fresh attempt clears the loop-restoration warning of an earlier run, so a delivered result only ever
            // reports its own build. A confirmation retry reuses the build that already recorded the rejection, so the
            // recorded warning is deliberately kept for it.
            if (previousResult == null)
            {
                _loopInjectionRejected = false;
                _skippedUnmappedTargets = 0;
            }

            // Define a local helper for logging and reporting to centralize the logic.
            void LogAndReport(string status, int percentage)
            {
                OnLogReceived?.Invoke(LOG_STATUS_PREFIX + status);
                progress?.Report(new ProgressReport(status, percentage));
            }

            try
            {
                string rebuiltFsbPath;
                long originalFsbSize = 0;

                // Honour a cancel that arrived before the workspace was built, so no temporary files are created at
                // all for a run the user already stopped.
                if (cancellationToken.IsCancellationRequested)
                {
                    return new RebuildResult { Status = RebuildStatus.CancelledByUser, Message = "Rebuild cancelled by user.", WorkspacePath = workspacePath };
                }

                // Fail fast when the destination is the source container; the patch step refuses this later anyway.
                // The comparison uses the container the user loaded: for an encrypted source the read path is a
                // decrypted temporary copy, and comparing that would let the original be overwritten.
                if (string.Equals(
                    Path.GetFullPath(Utilities.GetDisplaySourcePath(targetNode.CachedAudio)),
                    Path.GetFullPath(finalSavePath),
                    StringComparison.OrdinalIgnoreCase))
                {
                    return new RebuildResult { Status = RebuildStatus.Failed, Message = "The rebuilt file cannot overwrite the source container. Choose a different output path.", WorkspacePath = workspacePath };
                }

                // Legacy FSB1/2/3/4 containers must keep their own format to stay loadable by the game's FMOD build, so
                // they are patched in place instead of going through the FSB5 pipeline below.
                RebuildResult legacyResult = await Task.Run(
                    () => TryRebuildLegacyContainer(targetNode, batchReplacements, finalSavePath, progress, cancellationToken),
                    cancellationToken);
                if (legacyResult != null)
                {
                    return legacyResult;
                }

                // FSB5 CELT also keeps its own container: the bundled fsbankcl has no CELT encoder and FMOD cannot
                // enumerate the bank, so the generic FSB5 workspace would be empty. The payload is the same framed
                // libcelt stream used by FSB3/4, so it is re-encoded and spliced in place instead.
                RebuildResult fsb5CeltResult = await Task.Run(
                    () => TryRebuildFsb5CeltContainer(targetNode, batchReplacements, finalSavePath, progress, options, cancellationToken),
                    cancellationToken);
                if (fsb5CeltResult != null)
                {
                    return fsb5CeltResult;
                }

                // FSB5 IMA ADPCM has no fsbankcl target and FMOD cannot enumerate the bank. The managed IMA
                // encoder re-encodes each replacement and splices it into the original data window.
                RebuildResult fsb5ImaResult = await Task.Run(
                    () => TryRebuildFsb5ImaContainer(targetNode, batchReplacements, finalSavePath, progress, options, cancellationToken),
                    cancellationToken);
                if (fsb5ImaResult != null)
                {
                    return fsb5ImaResult;
                }

                // FSB5 GC-ADPCM has the same constraint; its managed encoder uses the coefficient table
                // stored in the FSB5 sample entry and splices the result into the original window.
                RebuildResult fsb5GcAdpcmResult = await Task.Run(
                    () => TryRebuildFsb5GcAdpcmContainer(targetNode, batchReplacements, finalSavePath, progress, options, cancellationToken),
                    cancellationToken);
                if (fsb5GcAdpcmResult != null)
                {
                    return fsb5GcAdpcmResult;
                }

                // FSB5 MPEG has no fsbankcl encoder. When the user asks to keep MPEG, the replacement is
                // re-encoded with LAME (Layer III) or TwoLAME (Layer II) and spliced into the original MPEG data
                // window; other targets still use the generic fsbankcl path below.
                RebuildResult fsb5MpegResult = await Task.Run(
                    () => TryRebuildFsb5MpegContainer(targetNode, batchReplacements, finalSavePath, progress, options, cancellationToken),
                    cancellationToken);
                if (fsb5MpegResult != null)
                {
                    return fsb5MpegResult;
                }

                // FSB5 in-house codecs that FMOD cannot enumerate and fsbankcl cannot encode have no workspace.
                // Reject them with a concrete reason instead of letting the generic build fail obscurely.
                RebuildResult unsupportedFsb5 = RejectUnsupportedFsb5Rebuild(targetNode);
                if (unsupportedFsb5 != null)
                {
                    return unsupportedFsb5;
                }

                // Step 1: Calculate the exact size of the original FSB chunk.
                bool isIntermediateChunk = false;
                using (var fs = new FileStream(targetNode.CachedAudio.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, AppConstants.BufferSizeSmall, true))
                {
                    originalFsbSize = await CalculateFsbLengthAsync(fs, targetNode.FsbChunkOffset);
                    isIntermediateChunk = HasDataAfterChunk(fs, targetNode.FsbChunkOffset + originalFsbSize, originalFsbSize);
                }

                // Step 2: Initialize workspace and build, or reuse a previous result.
                if (previousResult == null || string.IsNullOrEmpty(previousResult.TemporaryFsbPath))
                {
                    LogAndReport(PHASE_PREPARING + " " + MSG_WORKSPACE_INIT, 0);

                    // Create a progress handler that scopes updates to the "Preparing" phase.
                    var prepareProgressHandler = new Progress<ProgressReport>(report =>
                    {
                        string phaseStatus = $"{PHASE_PREPARING} {report.Status}";

                        // A status-only report (-1) must not advance the bar, and scaling it would produce a negative
                        // percentage that the UI then clamps back to zero, which looked like progress jumping back.
                        int overallProgress = report.Percentage < 0
                            ? -1
                            : (int)(report.Percentage * PROGRESS_WEIGHT_PREPARE);
                        LogAndReport(phaseStatus, overallProgress);
                    });

                    workspacePath = await SetupWorkspaceAsync(targetNode, prepareProgressHandler, cancellationToken);

                    // Read the original loop state (in samples) from the extracted source FSB once. It drives both
                    // re-applying loops to replacement WAVs and restoring whole-file loops that fsbankcl drops.
                    Utilities.Fsb5LoopInfo[] originalLoops = Utilities.GetFsb5LoopInfos(
                        Path.Combine(workspacePath, SOURCE_FSB_FILE_NAME), 0);

                    // A walk that aborts yields no loop state at all, and every loop the container carried is then
                    // dropped from the delivered file without a trace. A failed read cannot be told apart from "this
                    // container has no loops", so the loss is reported whenever the source really is an FSB5 container.
                    if (originalLoops == null
                        && Utilities.ReadFsb5Codec(Path.Combine(workspacePath, SOURCE_FSB_FILE_NAME), 0) >= 0)
                    {
                        LogAndReport("[WARNING] The loop information of the original container could not be read, so loop restoration is skipped.", PROGRESS_OFFSET_BUILD);
                    }

                    string replaceMsg = string.Format(MSG_REPLACING_FILES_FORMAT, batchReplacements.Count);
                    LogAndReport($"{PHASE_PREPARING} {replaceMsg}", PROGRESS_OFFSET_BUILD);
                    // Loops that a shorter replacement forced to be clamped or skipped come back adjusted, so the
                    // injection step restores points the encoded audio can actually hold.
                    Utilities.Fsb5LoopInfo[] effectiveLoops = await ReplaceAudioInWorkspaceAsync(workspacePath, batchReplacements, options, originalLoops, cancellationToken);

                    rebuiltFsbPath = Path.Combine(workspacePath, REBUILT_FSB_FILE_NAME);
                    string buildListPath = Path.Combine(workspacePath, BUILD_LIST_FILE_NAME);

                    // Release the extracted WAV buffers before starting the build. This runs on the pool: a full
                    // blocking collection and finalizer drain on the captured UI context froze the window.
                    await CollectGarbageAsync().ConfigureAwait(false);

                    if (originalFsbSize <= 0)
                    {
                        LogAndReport(MSG_ERROR_FSB_SIZE, PROGRESS_OFFSET_BUILD);
                        return new RebuildResult { Status = RebuildStatus.Failed, Message = "Could not determine original FSB size.", WorkspacePath = workspacePath };
                    }

                    // Step 3: Run the build tool with optimization.
                    var buildProgressHandler = new Progress<ProgressReport>(report =>
                    {
                        string phaseStatus = $"{PHASE_BUILDING} {report.Status}";
                        int overallProgress = -1;
                        if (report.Percentage >= 0)
                        {
                            overallProgress = PROGRESS_OFFSET_BUILD + (int)(report.Percentage / 100.0 * (PROGRESS_WEIGHT_BUILD * 100));
                        }
                        LogAndReport(phaseStatus, overallProgress);
                    });

                    string sourceFsbPath = Path.Combine(workspacePath, SOURCE_FSB_FILE_NAME);
                    bool isFsb5 = Utilities.GetFsbVersion(sourceFsbPath, 0) == '5';
                    bool originalHadNameTable = isFsb5 && Utilities.HasFsb5NameTable(sourceFsbPath, 0);
                    bool stripNameTable = isFsb5 && !originalHadNameTable;

                    var buildResult = await RunFsBankClWithSizeModeAsync_BinarySearch(
                        buildListPath,
                        rebuiltFsbPath,
                        options,
                        originalFsbSize,
                        buildProgressHandler,
                        forceOversize,
                        effectiveLoops,
                        cancellationToken,
                        isIntermediateChunk,
                        stripNameTable
                    );

                    buildResult.WorkspacePath = workspacePath;

                    // If the build failed or requires user confirmation, return immediately.
                    if (!buildResult.Success)
                    {
                        return buildResult;
                    }
                }
                else
                {
                    LogAndReport(MSG_REUSING_FILE, PROGRESS_OFFSET_BUILD);
                    rebuiltFsbPath = previousResult.TemporaryFsbPath;
                    workspacePath = previousResult.WorkspacePath;
                }

                // Verify that the rebuilt FSB declares the same number of sub-sounds as the original chunk,
                // so a silently dropped sub-sound cannot shift every later index.
                if (!string.IsNullOrEmpty(workspacePath))
                {
                    string sourceChunkPath = Path.Combine(workspacePath, SOURCE_FSB_FILE_NAME);
                    int originalSampleCount = GetFsb5SampleCount(sourceChunkPath);
                    int rebuiltSampleCount = GetFsb5SampleCount(rebuiltFsbPath);

                    if (originalSampleCount > 0 && rebuiltSampleCount != originalSampleCount)
                    {
                        LogAndReport($"[ERROR] Sub-sound count mismatch: rebuilt {rebuiltSampleCount}, original {originalSampleCount}.", 100);
                        return new RebuildResult
                        {
                            Status = RebuildStatus.Failed,
                            Message = $"Rebuilt FSB sub-sound count mismatch ({rebuiltSampleCount} != {originalSampleCount}).",
                            WorkspacePath = workspacePath
                        };
                    }
                }

                // A cancel is honoured one last time before the container is written, so a run the user stopped
                // never publishes an output file.
                if (cancellationToken.IsCancellationRequested)
                {
                    LogAndReport("[CANCELLED] Rebuild cancelled by user.", 100);
                    return new RebuildResult { Status = RebuildStatus.CancelledByUser, Message = "Rebuild cancelled by user.", WorkspacePath = workspacePath };
                }

                // Step 4: Patch the newly built FSB data back into the final container file.
                LogAndReport(PHASE_PATCHING + " " + MSG_PATCHING_FILE, PROGRESS_OFFSET_PATCH);
                await PatchFileWithNewFsbAsync(targetNode, rebuiltFsbPath, finalSavePath);

                // Step 5: Finalize the operation and perform cleanup.
                LogAndReport(PHASE_CLEANUP + " " + MSG_FINALIZING, PROGRESS_OFFSET_CLEANUP);
                await CollectGarbageAsync().ConfigureAwait(false);

                return CreateSuccessResult(workspacePath);
            }
            catch (Exception ex)
            {
                // A cancel kills fsbankcl or stops a workflow step, and both surface here as a cancellation exception.
                // The token alone is not enough to call it a cancel: a real I/O failure that happened to race a cancel
                // was reported as a user cancel and lost its message, which is the whole point of validating before
                // publishing. Only a cancellation raised by the workflow itself is reported as cancelled.
                bool cancelled = ex is OperationCanceledException;

                // An AggregateException only names the container; the reason the rebuild failed is its inner
                // exception, which the report below has to carry or the failure looks unexplained.
                if (ex is AggregateException aggregate)
                {
                    AggregateException flat = aggregate.Flatten();
                    var details = new List<string>();
                    foreach (Exception inner in flat.InnerExceptions)
                    {
                        details.Add(inner.GetType().Name + ": " + inner.Message);
                    }

                    OnLogReceived?.Invoke(LOG_STATUS_PREFIX + "[ERROR] " + string.Join(" | ", details));
                }

                // A failure that races a cancel keeps its own status and message, but names the concurrency so it
                // cannot be mistaken for an ordinary failure of a run the user never stopped.
                string failureMessage = cancellationToken.IsCancellationRequested && !cancelled
                    ? ex.Message + " (the operation was cancelled concurrently)"
                    : ex.Message;

                LogAndReport(cancelled ? "[CANCELLED] Rebuild cancelled by user." : $"[ERROR] {failureMessage}", 100);

                // SetupWorkspaceAsync may have failed after creating (and partly filling) the workspace. The local
                // variable is only assigned when the method returns, so the path the method actually created is
                // kept in a field; it can be the GUID-suffixed sibling chosen when the old folder was locked.
                if (string.IsNullOrEmpty(workspacePath))
                {
                    workspacePath = _activeWorkspacePath ?? GetWorkspacePath(
                        Utilities.GetDisplaySourcePath(targetNode.CachedAudio), targetNode.FsbChunkOffset);
                }

                if (cancelled)
                {
                    return new RebuildResult { Status = RebuildStatus.CancelledByUser, Message = "Rebuild cancelled by user.", WorkspacePath = workspacePath };
                }

                return new RebuildResult { Status = RebuildStatus.Failed, Message = failureMessage, WorkspacePath = workspacePath };
            }
        }

        #endregion
        #region Result Construction
        /// <summary>
        /// Builds the result of a rebuild that completed, carrying any warning recorded while it ran.
        /// </summary>
        /// <param name="workspacePath">The temporary workspace used during the rebuild. Can be null.</param>
        /// <returns>A successful <see cref="RebuildResult"/> whose <see cref="RebuildResult.Message"/> holds the
        /// warnings recorded while the rebuild ran when a loop patch was rejected or a replacement targeted an unmapped
        /// sub-sound index, so the caller can surface the loss even though the rebuild itself succeeded. The message is
        /// null whenever nothing had to be reported.</returns>
        private RebuildResult CreateSuccessResult(string workspacePath)
        {
            var warnings = new List<string>();
            if (_loopInjectionRejected)
            {
                warnings.Add(MSG_LOOP_INJECTION_REJECTED);
            }

            if (_skippedUnmappedTargets > 0)
            {
                warnings.Add(string.Format(MSG_SKIPPED_UNMAPPED_TARGETS_FORMAT, _skippedUnmappedTargets));
            }

            return new RebuildResult
            {
                Status = RebuildStatus.Success,
                Message = warnings.Count == 0 ? null : string.Join(" ", warnings),
                WorkspacePath = workspacePath
            };
        }

        #endregion
        #endregion

    }
}