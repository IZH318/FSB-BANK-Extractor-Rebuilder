/**
 * @file RebuildService.Legacy.cs
 * @brief Partial of the RebuildService class: rebuild path for legacy FSB1/2/3/4 containers.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * FSB5 containers keep using their own FSB5 output paths - the fsbankcl pipeline for the formats it encodes, and a
 * same-codec splice path for CELT, IMA ADPCM, GC-ADPCM and MPEG - which patch a valid FSB5 bank into the source window.
 * Legacy containers (FSB1..FSB4) cannot take that output: the FMOD runtime that shipped with the game may
 * only understand the older format, so the container itself has to survive the rebuild.
 *
 * This path therefore never rebuilds the bank. It copies the original container, encodes each replacement into the
 * sub-sound's own codec, and splices the payload into the untouched layout, which keeps the version, sample count,
 * names and every other sample where they were.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-15
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class RebuildService
    {
        #region Legacy Container Rebuild
        /// <summary>
        /// Rebuilds a legacy FSB1/2/3/4 container in place.
        /// </summary>
        /// <param name="targetNode">Container node being rebuilt.</param>
        /// <param name="batchReplacements">Sub-sound index to replacement file mapping.</param>
        /// <param name="finalSavePath">Destination container path.</param>
        /// <param name="progress">Optional progress sink.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the rebuild operation.</param>
        /// <returns>
        /// The result, or <c>null</c> when the container is not a legacy FSB (so the FSB5 pipeline handles it).
        /// </returns>
        /// <remarks>
        /// A legacy container is always handled here, even with no replacements selected: the FSB5 pipeline would
        /// rewrite it into a format the original game build cannot load.
        /// </remarks>
        private RebuildResult TryRebuildLegacyContainer(AudioDataNode targetNode, List<BatchItem> batchReplacements,
            string finalSavePath, IProgress<ProgressReport> progress,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            if (targetNode == null)
            {
                return null;
            }

            AudioInfo container = targetNode.CachedAudio;
            char version = Utilities.GetFsbVersion(container.SourcePath, targetNode.FsbChunkOffset);
            if (version != '1' && version != '2' && version != '3' && version != '4')
            {
                return null;
            }

            // The container is legacy, so the FSB5 pipeline is wrong for it regardless of whether any replacement was
            // selected. Falling through with an empty list rebuilt an FSB3/4 container as FSB5, which the game's FMOD
            // build cannot load; an empty list now means "nothing to change" and succeeds by copying the container
            // path the loader read. That path is the decrypted temporary copy when the source was encrypted, so the
            // delivered file holds decrypted bytes rather than the original file's own bytes.
            if (batchReplacements == null || batchReplacements.Count == 0)
            {
                return LegacyNoChangesResult(container.SourcePath, finalSavePath);
            }

            if (targetNode.FsbChunkOffset < 0 || targetNode.FsbChunkOffset > uint.MaxValue)
            {
                return LegacyFailure("The FSB chunk offset is outside the supported range.");
            }

            var samples = new List<AudioInfo>();
        #endregion
            #region Legacy FSB Structure Parsing & Sample Collection
            if (!AssetLoader.ParseLegacyFsbSamples(container.SourcePath, (uint)targetNode.FsbChunkOffset, version, samples, (message, percent) => { }))
            {
                return LegacyFailure("The legacy FSB structure could not be parsed.");
            }
            if (samples.Count == 0)
            {
                return LegacyFailure("No sub-sound was found.");
            }

            #endregion
            #region Work Copy Preparation
            // Work on a temporary copy so a refused codec or a failed splice never leaves a partial
            // container at the destination; the finished file is published only after every replacement.
            // The copy is removed on every exit path, including an unexpected throw from the decode or splice
            // helpers, because a full-size leftover next to the user's destination is not a recoverable state.
            string workPath = finalSavePath + ".rebuild-" + Guid.NewGuid().ToString("N");
            try
            {
                try
                {
                    File.Copy(container.SourcePath, workPath, true);
                }
                catch (Exception ex)
                {
                    return LegacyFailure("The output file could not be created: " + ex.Message);
                }

            #endregion
                #region Per-Sample Encode & Splice Loop
                int replaced = 0;
                int skippedDuplicates = 0;
                foreach (BatchItem item in batchReplacements)
                {
                    // The encode of one sub-sound is the long part of this path and cannot be interrupted, but the
                    // loop must still honour a cancel between items instead of running the whole batch out.
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return new RebuildResult
                        {
                            Status = RebuildStatus.CancelledByUser,
                            Message = "Rebuild cancelled by user."
                        };
                    }

                    AudioInfo target = default(AudioInfo);
                    bool found = false;
                    foreach (AudioInfo candidate in samples)
                    {
                        if (candidate.Index == item.TargetIndex)
                        {
                            target = candidate;
                            found = true;
                            break;
                        }
                    }

                    if (!found)
                    {
                        // The container has no sub-sound with this index, so the replacement the caller asked for is
                        // not written at all. Reporting it keeps a partial rebuild from looking like a full one.
                        OnLogReceived?.Invoke(string.Format(
                            "[WARNING] Target index {0} was not found in the rebuilt container and is skipped.", item.TargetIndex));
                        continue;
                    }

                    progress?.Report(new ProgressReport(
                        string.Format("Encoding: {0} ({1})", target.Name, item.TargetIndex), 50));

                    if (!Utilities.CanEncodeLegacyPayload(target, out string supportReason))
                    {
                        return LegacyFailure(string.Format("The codec of '{0}' cannot be rebuilt in this build: {1}", target.Name, supportReason));
                    }

                    short[] pcm;
                    int channels;
                    int frequency;
                    if (!Utilities.TryDecodeReplacementToPcm16(_coreSystem, _coreSystemLock, item.NewFilePath, out pcm, out channels,
                            out frequency, out string decodeReason))
                    {
                        return LegacyFailure("The replacement audio could not be decoded: " + decodeReason);
                    }

                    if (!Utilities.TryPrepareLegacyPcm(target, pcm, channels, frequency, out short[] prepared, out int preparedChannels,
                            out string prepareReason))
                    {
                        return LegacyFailure("The replacement audio could not be adapted to the container format: " + prepareReason);
                    }

                    if (target.DataLength > int.MaxValue)
                    {
                        return LegacyFailure(string.Format("The target audio '{0}' data length ({1} bytes) exceeds the supported 2 GB limit for legacy encoding.", target.Name, target.DataLength));
                    }

                    if (!Utilities.TryEncodeLegacyPayload(target, prepared, preparedChannels, target.Frequency, (int)target.DataLength,
                            out Utilities.LegacyEncodedPayload encoded, out string encodeReason))
                    {
                        if (encodeReason != null && encodeReason.IndexOf("does not fit", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            OnLogReceived?.Invoke(string.Format("[legacy] keeping original '{0}': {1}", target.Name, encodeReason));
                            continue;
                        }
                        return LegacyFailure(string.Format("The encoding of '{0}' failed: {1}", target.Name, encodeReason));
                    }

                    uint loopStart = target.LoopStartSamples;
                    uint loopEnd = target.LoopEndSamples;
                    if (encoded.SampleCount > 0 && loopEnd >= encoded.SampleCount)
                    {
                        OnLogReceived?.Invoke(string.Format(
                            "[legacy] [WARNING] '{0}': the replacement is shorter than the original loop end; loop end clamped from {1} to {2}.",
                            target.Name, loopEnd, encoded.SampleCount - 1));
                        loopEnd = encoded.SampleCount - 1;
                    }

                    if (loopStart >= loopEnd)
                    {
                        if (loopStart != 0 || loopEnd != 0)
                        {
                            OnLogReceived?.Invoke(string.Format(
                                "[legacy] [WARNING] '{0}': the original loop cannot be expressed in the replacement, so the sub-sound no longer loops.",
                                target.Name));
                        }
                        loopStart = 0;
                        loopEnd = 0;
                    }

                    if (!Utilities.TrySpliceLegacySample(workPath, target, encoded.Payload, encoded.SampleCount,
                            loopStart, loopEnd, out string spliceReason, out bool skippedDuplicate))
                    {
                        return LegacyFailure(string.Format("Patching '{0}' failed: {1}", target.Name, spliceReason));
                    }

                    if (skippedDuplicate)
                    {
                        skippedDuplicates++;
                        if (!string.IsNullOrEmpty(spliceReason))
                        {
                            OnLogReceived?.Invoke("[legacy] [WARNING] " + spliceReason);
                        }
                        continue;
                    }

                    if (!string.IsNullOrEmpty(spliceReason))
                    {
                        OnLogReceived?.Invoke("[legacy] " + spliceReason);
                    }

                    replaced++;
                }

                #endregion
                #region Completion Check & Result
                if (replaced == 0)
                {
                    // The empty-batch case returned above, so reaching this with a non-empty batch means every
                    // requested replacement was skipped (missing index, duplicate data, or a payload that does
                    // not fit). Reporting that as success with "nothing to replace" told the user the opposite
                    // of what happened; the container is left untouched and the run fails with the reason.
                    // The batch-count test in the failure message below therefore cannot be true here: only the
                    // "none of the requested replacements" wording is reachable, the other branch is dead code.
                    return LegacyFailure(batchReplacements.Count == 0
                        ? "There was nothing to replace, so the original container is kept unchanged."
                        : "None of the requested replacements could be applied; the original container is kept unchanged.");
                }

                try
                {
                #endregion
                    #region Result Publishing & Temp Cleanup
                    // Published like the FSB5 path: an existing output is replaced atomically, so an interrupted copy
                    // never leaves a half-written file where the previous rebuild used to be.
                    ReplaceOutputFile(workPath, finalSavePath);
                }
                catch (Exception ex)
                {
                    return LegacyFailure("The output file could not be created: " + ex.Message);
                }

                progress?.Report(new ProgressReport("Completed", 100));
                OnLogReceived?.Invoke(string.Format("[legacy] {0}: applied {1} sub-sounds to the original container (FSB{2}).",
                    Path.GetFileName(finalSavePath), replaced, version));

                string resultMessage = string.Format(
                    "Replaced {0} sub-sounds while keeping the FSB{1} container.", replaced, version);
                if (skippedDuplicates > 0)
                {
                    resultMessage += string.Format(
                        " {0} sub-sound(s) were skipped because they share their data with the previous sub-sound; modify that sub-sound to change them.",
                        skippedDuplicates);
                }

                return new RebuildResult
                {
                    Status = RebuildStatus.Success,
                    Message = resultMessage
                };
            }
            finally
            {
                Utilities.TryDeleteFile(workPath);
            }
        }

                    #endregion
        #region Legacy Failure Result
        /// <summary>
        /// Builds a failed legacy result and logs the reason.
        /// </summary>
        /// <param name="message">Failure description.</param>
        /// <returns>A failed <see cref="RebuildResult"/>.</returns>
        private RebuildResult LegacyFailure(string message)
        {
            OnLogReceived?.Invoke("[legacy] " + message);
            return new RebuildResult { Status = RebuildStatus.Failed, Message = message };
        }

        #endregion
        #region No-Changes Copy Result
        /// <summary>
        /// Produces the result for a legacy container rebuild that was asked to change nothing.
        /// </summary>
        /// <param name="sourcePath">Path of the container that was read. Must not be null.</param>
        /// <param name="finalSavePath">The requested destination. Must not be null.</param>
        /// <returns>
        /// A success result whose message states that the container was copied. The copy is taken from
        /// <paramref name="sourcePath"/>, which is the decrypted temporary copy when the loaded container was encrypted.
        /// </returns>
        /// <remarks>
        /// The container keeps its own format on purpose. Re-encoding a legacy FSB1-4 container into FSB5 would produce
        /// a bank the original game build cannot open, which is worse than delivering the container as it was read.
        /// The copy comes from the path the loader read, so an encrypted source is delivered decrypted. A destination
        /// equal to the source needs no copy at all.
        /// </remarks>
        private static RebuildResult LegacyNoChangesResult(string sourcePath, string finalSavePath)
        {
            const string NoChangesMessage = "There was nothing to replace, so the original container is kept unchanged.";

            try
            {
                bool samePath = string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(finalSavePath),
                    StringComparison.OrdinalIgnoreCase);
                if (!samePath)
                {
                    // A no-op rebuild still must not be able to truncate a file the user already has: the copy goes
                    // to a temporary sibling and is moved into place only once it is complete.
                    string copyPath = finalSavePath + ".rebuild-" + Guid.NewGuid().ToString("N");
                    try
                    {
                        File.Copy(sourcePath, copyPath, true);
                        ReplaceOutputFile(copyPath, finalSavePath);
                    }
                    finally
                    {
                        Utilities.TryDeleteFile(copyPath);
                    }
                }
            }
            catch (Exception ex)
            {
                return new RebuildResult
                {
                    Status = RebuildStatus.Failed,
                    Message = $"The original container could not be copied: {ex.Message}"
                };
            }

            return new RebuildResult { Status = RebuildStatus.Success, Message = NoChangesMessage };
        }

        #endregion
        #region Legacy Sample Node Collection
        /// <summary>
        /// Collects the audio nodes of a parsed legacy container.
        /// </summary>
        /// <param name="node">Tree node to walk.</param>
        /// <param name="samples">Receives the sub-sound metadata.</param>
        private static void CollectLegacySamples(TreeNode node, List<AudioInfo> samples)
        {
            if (node.Tag is AudioDataNode data)
            {
                samples.Add(data.CachedAudio);
                return;
            }

            foreach (TreeNode child in node.Nodes)
            {
                CollectLegacySamples(child, samples);
            }
        }
        #endregion
    }
}
