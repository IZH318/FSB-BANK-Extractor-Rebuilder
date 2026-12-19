/**
 * @file RebuildService.Fsb5Ima.cs
 * @brief Partial of the RebuildService class: same-codec rebuild path for FSB5 IMA ADPCM containers.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * fsbankcl has no IMA ADPCM target and FMOD cannot enumerate an FSB5 IMA bank, so the generic FSB5
 * workspace cannot be used. The application already carries a managed IMA encoder for the legacy
 * containers; this path decodes the replacement, fits it to the original sample count, re-encodes it in
 * the source sample's IMA layout and splices it into the original data window. The sample table and loop
 * points are left untouched.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-15
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using FMOD;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class RebuildService
    {
        #region IMA ADPCM Rebuild Constants
        private const int Fsb5ImaDefaultSampleRate = 44100;

        /// <summary>
        /// Upper bound for the PCM buffer one IMA sample may require. A corrupt header can otherwise request
        /// gigabytes of memory even when the encoded data is small.
        /// </summary>
        private const long Fsb5ImaMaxPcmBytes = 1024L * 1024 * 1024;

        /// <summary>
        /// Size of the zero-filled buffer used to pad the remainder of a data window the re-encoded payload
        /// does not fill, so a large window is not covered by one allocation.
        /// </summary>
        private const int Fsb5ImaZeroFillChunkBytes = 8192;

        #endregion
        #region IMA ADPCM Container Rebuild
        /// <summary>
        /// Rebuilds an FSB5 container whose codec is IMA ADPCM by re-encoding and splicing each replacement
        /// payload into its original data window.
        /// </summary>
        /// <param name="targetNode">Selected FSB container or sub-sound node.</param>
        /// <param name="batchReplacements">Sub-sound index to replacement file mapping.</param>
        /// <param name="finalSavePath">Destination container path.</param>
        /// <param name="progress">Optional progress sink.</param>
        /// <param name="options">Rebuild configuration options.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the rebuild operation.</param>
        /// <returns>
        /// The result, or <c>null</c> when the container is not an FSB5 IMA bank (so the generic FSB5
        /// pipeline handles it).
        /// </returns>
        private RebuildResult TryRebuildFsb5ImaContainer(AudioDataNode targetNode, List<BatchItem> batchReplacements,
            string finalSavePath, IProgress<ProgressReport> progress, RebuildOptions options,
            CancellationToken cancellationToken)
        {
            if (targetNode == null)
            {
                return null;
            }

            AudioInfo container = targetNode.CachedAudio;
            if (Utilities.GetFsbVersion(container.SourcePath, targetNode.FsbChunkOffset) != '5')
            {
                return null;
            }

            if (Utilities.ReadFsb5Codec(container.SourcePath, targetNode.FsbChunkOffset) != Utilities.Fsb5CodecImaAdpcm)
            {
                return null;
            }

            if (batchReplacements == null || batchReplacements.Count == 0)
            {
                return LegacyNoChangesResult(container.SourcePath, finalSavePath);
            }

            OnLogReceived?.Invoke("[ima] An FSB5 IMA ADPCM source is rebuilt with the same codec (IMA ADPCM).");

            if (targetNode.FsbChunkOffset < 0 || targetNode.FsbChunkOffset > uint.MaxValue)
            {
                return Fsb5ImaFailure("The FSB5 chunk offset is outside the supported range.");
            }

        #endregion
            #region Sample Table & Monotonic Offset Validation
            List<Utilities.Fsb5SampleEntry> entries =
                Utilities.ParseFsb5SampleTable(container.SourcePath, targetNode.FsbChunkOffset);
            if (entries == null || entries.Count == 0)
            {
                return Fsb5ImaFailure("The FSB5 IMA ADPCM sample table could not be parsed.");
            }

            Utilities.Fsb5LoopInfo[] loopInfos =
                Utilities.GetCachedFsb5LoopInfos(container.SourcePath, targetNode.FsbChunkOffset);

            // A non-monotonic data-offset table makes one entry's window span the previous sample's audio. The
            // splice writes the whole window, so such a table must be rejected instead of overwriting a
            // sub-sound that was never selected.
            for (int i = 1; i < entries.Count; i++)
            {
                if (entries[i].DataOffset < entries[i - 1].DataOffset)
                {
                    return Fsb5ImaFailure("The data offsets in the FSB5 sample table are not monotonically increasing.");
                }
            }

            #endregion
            #region Work Copy Preparation
            string workPath = finalSavePath + ".rebuild-" + Guid.NewGuid().ToString("N");
            try
            {
                File.Copy(container.SourcePath, workPath, true);
            }
            catch (Exception ex)
            {
                Utilities.TryDeleteFile(workPath);
                return Fsb5ImaFailure("The output file could not be created: " + ex.Message);
            }

            try
            {
            #endregion
                #region Per-Sample Encode & Splice Loop
                int replaced = 0;
                int skipped = 0;
                var seenTargets = new HashSet<int>();
                foreach (BatchItem item in batchReplacements)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return new RebuildResult
                        {
                            Status = RebuildStatus.CancelledByUser,
                            Message = "Rebuild cancelled by user."
                        };
                    }

                    if (!seenTargets.Add(item.TargetIndex))
                    {
                        return Fsb5ImaFailure(string.Format("The target index {0} was specified more than once.", item.TargetIndex));
                    }

                    Utilities.Fsb5SampleEntry entry = default(Utilities.Fsb5SampleEntry);
                    bool found = false;
                    foreach (Utilities.Fsb5SampleEntry candidate in entries)
                    {
                        if (candidate.Index == item.TargetIndex)
                        {
                            entry = candidate;
                            found = true;
                            break;
                        }
                    }

                    if (!found)
                    {
                        OnLogReceived?.Invoke(string.Format("[ima] Target index {0} was not found and is skipped.", item.TargetIndex));
                        continue;
                    }

                    if (entry.SampleCount <= 0)
                    {
                        return Fsb5ImaFailure(string.Format("The original sample count of '{0}' could not be read.", entry.Name));
                    }

                    if (entry.DataLength == 0)
                    {
                        return Fsb5ImaFailure(string.Format("The IMA ADPCM data length of '{0}' is zero.", entry.Name));
                    }

                    if (entry.DataLength > int.MaxValue)
                    {
                        return Fsb5ImaFailure(string.Format("The IMA ADPCM data length of '{0}' ({1} bytes) exceeds the encoder limit.",
                            entry.Name, entry.DataLength));
                    }

                    long pcmBytes = (long)entry.SampleCount * Math.Max(1, entry.Channels) * sizeof(short);
                    if (pcmBytes > Fsb5ImaMaxPcmBytes)
                    {
                        return Fsb5ImaFailure(string.Format(
                            "The PCM buffer of '{0}' ({1} bytes) exceeds the safety limit ({2} bytes).",
                            entry.Name, pcmBytes, Fsb5ImaMaxPcmBytes));
                    }

                    AudioInfo target = CreateFsb5ImaSampleInfo(entry, container.SourcePath,
                        (uint)targetNode.FsbChunkOffset, loopInfos);

                    if (!Utilities.CanEncodeLegacyPayload(target, out string supportReason))
                    {
                        return Fsb5ImaFailure(string.Format("The codec of '{0}' cannot be rebuilt in this build: {1}",
                            target.Name, supportReason));
                    }

                    progress?.Report(new ProgressReport(
                        string.Format("Encoding: {0} ({1})", target.Name, item.TargetIndex), 50));

                    if (!Utilities.TryDecodeReplacementToPcm16(_coreSystem, _coreSystemLock, item.NewFilePath, out short[] pcm,
                            out int channels, out int frequency, out string decodeReason))
                    {
                        return Fsb5ImaFailure("The replacement audio could not be decoded: " + decodeReason);
                    }

                    if (!Utilities.TryPrepareLegacyPcm(target, pcm, channels, frequency, out short[] prepared,
                            out int preparedChannels, out string prepareReason))
                    {
                        return Fsb5ImaFailure("The replacement audio could not be adapted to the container format: " + prepareReason);
                    }

                    int sourceFrames = prepared.Length / preparedChannels;
                    if (sourceFrames < entry.SampleCount)
                    {
                        OnLogReceived?.Invoke(string.Format(
                            "[ima] The replacement audio of '{0}' is short, so the remaining {1} samples are filled with silence.",
                            target.Name, entry.SampleCount - sourceFrames));
                    }
                    else if (sourceFrames > entry.SampleCount)
                    {
                        OnLogReceived?.Invoke(string.Format(
                            "[ima] The replacement audio of '{0}' is long, so {1} samples are trimmed.",
                            target.Name, sourceFrames - entry.SampleCount));
                    }

                    if (!TryFitPcmToSampleCount(prepared, preparedChannels, entry.SampleCount, out short[] fitted,
                            out string fitReason))
                    {
                        return Fsb5ImaFailure("The replacement audio length could not be matched: " + fitReason);
                    }

                    if (!Utilities.TryEncodeLegacyPayload(target, fitted, preparedChannels, target.Frequency,
                            int.MaxValue, out Utilities.LegacyEncodedPayload encoded, out string encodeReason))
                    {
                        return Fsb5ImaFailure(string.Format("The encoding of '{0}' failed: {1}", target.Name, encodeReason));
                    }

                    // A few real FSB5 IMA samples declare a data window that is a few bytes shorter than the
                    // complete trailing block (Hard Reset 'character_lucio_swish_03' is 4 bytes short). The
                    // original payload is itself truncated there, so a full re-encode cannot fit without
                    // repacking the container. Keep that sample untouched and report it instead of failing the
                    // whole bank; at least one other selected sample must still rebuild.
                    if (encoded.Payload.Length > entry.DataLength)
                    {
                        skipped++;
                        OnLogReceived?.Invoke(string.Format(
                            "[ima] The encoded payload of '{0}' is larger than the original data window ({1} > {2} bytes); the original sample is left unchanged.",
                            target.Name, encoded.Payload.Length, entry.DataLength));
                        continue;
                    }

                    if (encoded.SampleCount < (uint)entry.SampleCount)
                    {
                        return Fsb5ImaFailure(string.Format("The encoded sample count of '{0}' is lower than the original ({1} < {2}).",
                            target.Name, encoded.SampleCount, entry.SampleCount));
                    }

                    if (encoded.SampleCount != (uint)entry.SampleCount)
                    {
                        OnLogReceived?.Invoke(string.Format(
                            "[ima] '{0}': header sample count {1}, encoded sample count {2}.",
                            target.Name, entry.SampleCount, encoded.SampleCount));
                    }

                    if (cancellationToken.IsCancellationRequested)
                    {
                        return new RebuildResult
                        {
                            Status = RebuildStatus.CancelledByUser,
                            Message = "Rebuild cancelled by user."
                        };
                    }

                    if (!TrySpliceFsb5ImaSample(workPath, targetNode.FsbChunkOffset, entry, encoded.Payload,
                            out string spliceReason))
                    {
                        return Fsb5ImaFailure(string.Format("Patching '{0}' failed: {1}", target.Name, spliceReason));
                    }

                    replaced++;
                }

                #endregion
                #region Result Verification, Publishing & Temp Cleanup
                if (replaced == 0)
                {
                    return Fsb5ImaFailure("The sub-sound to replace was not found or could not be encoded.");
                }

                try
                {
                    // The splice writes into the original data window, so a mismatch between the encoded payload
                    // and the declared window leaves a container whose table no longer describes its data. The
                    // same structural check the fsbankcl path runs rejects it before it can be published.
                    ValidateRebuiltFsb(workPath, targetNode.FsbChunkOffset);
                }
                catch (InvalidDataException ex)
                {
                    return Fsb5ImaFailure("Verification of the rebuild result failed: " + ex.Message);
                }

                try
                {
                    ReplaceOutputFile(workPath, finalSavePath);
                }
                catch (Exception ex)
                {
                    return Fsb5ImaFailure("The output file could not be created: " + ex.Message);
                }

                progress?.Report(new ProgressReport("Completed", 100));
                OnLogReceived?.Invoke(string.Format("[ima] {0}: rebuilt {1} sub-sounds as FSB5 IMA ADPCM; {2} left unchanged.",
                    Path.GetFileName(finalSavePath), replaced, skipped));

                return new RebuildResult
                {
                    Status = RebuildStatus.Success,
                    Message = string.Format("Replaced {0} sub-sounds while keeping the FSB5 IMA ADPCM container; {1} left unchanged.",
                        replaced, skipped)
                };
            }
            finally
            {
                // Any exception (including OOM from a corrupt header) must not leave a full-size temporary copy
                // next to the destination.
                Utilities.TryDeleteFile(workPath);
            }
        }

                #endregion
        #region IMA ADPCM Sample Metadata
        /// <summary>
        /// Builds the metadata the IMA ADPCM encoder needs from one FSB5 sample-table entry.
        /// </summary>
        private static AudioInfo CreateFsb5ImaSampleInfo(Utilities.Fsb5SampleEntry entry, string path, uint fsbOffset,
            Utilities.Fsb5LoopInfo[] loopInfos)
        {
            var info = new AudioInfo
            {
                Name = string.IsNullOrEmpty(entry.Name) ? "ima_" + entry.Index : entry.Name,
                SourcePath = path,
                OriginalSourcePath = Utilities.GetOriginalSourcePath(path),
                FileOffset = fsbOffset,
                Index = entry.Index,
                DataOffset = entry.DataOffset,
                DataLength = entry.DataLength,
                Channels = Math.Max(1, entry.Channels),
                Frequency = entry.Frequency > 0 ? entry.Frequency : Fsb5ImaDefaultSampleRate,
                Bits = 16,
                Format = SOUND_FORMAT.BITSTREAM,
                NonInterleaved = entry.NonInterleaved,
                Fsb5Codec = Utilities.Fsb5CodecImaAdpcm,
                Mode = (MODE)(uint)FsbModeFlags.ImaAdpcm,
                ModeIsFsbSample = true,
                LengthPcm = (uint)Math.Max(0, entry.SampleCount),
                Type = SOUND_TYPE.RAW
            };

            if (loopInfos != null && entry.Index >= 0 && entry.Index < loopInfos.Length && loopInfos[entry.Index].HasLoop)
            {
                Utilities.Fsb5LoopInfo loop = loopInfos[entry.Index];
                int loopRate = entry.Frequency > 0 ? entry.Frequency : Fsb5ImaDefaultSampleRate;
                info.LoopStartSamples = loop.LoopStartSample;
                info.LoopEndSamples = loop.LoopEndSample;
                info.LoopStart = Utilities.SamplesToMs(loop.LoopStartSample, loopRate);
                info.LoopEnd = Utilities.SamplesToMs(loop.LoopEndSample, loopRate);
            }

            return info;
        }

        #endregion
        #region IMA ADPCM Data Window Splice
        /// <summary>
        /// Writes one re-encoded IMA ADPCM payload into its original FSB5 data window, zero-padding the
        /// remainder.
        /// </summary>
        private static bool TrySpliceFsb5ImaSample(string path, long fsbOffset, Utilities.Fsb5SampleEntry entry,
            byte[] payload, out string reason)
        {
            reason = null;

            if (payload == null || payload.Length == 0)
            {
                reason = "The encoded IMA ADPCM payload is empty.";
                return false;
            }

            if (entry.DataLength == 0 || payload.Length > entry.DataLength)
            {
                reason = string.Format("The encoded result is larger than the original data ({0} > {1} bytes).",
                    payload.Length, entry.DataLength);
                return false;
            }

            if (fsbOffset < 0 || fsbOffset > long.MaxValue - entry.DataOffset)
            {
                reason = "The FSB5 data offset is outside the supported range.";
                return false;
            }

            long start = fsbOffset + entry.DataOffset;
            long end = start + entry.DataLength;

            // AudioInfo stores the window as 32-bit values; a >4 GiB position would be truncated by that
            // contract and the splice would land in an unrelated region. Refuse it instead.
            if (start > uint.MaxValue || end > uint.MaxValue)
            {
                reason = "The FSB5 data window is outside the 4 GiB supported range.";
                return false;
            }

            long padding = (long)entry.DataLength - payload.Length;

            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                {
                    if (start < 0 || end > stream.Length)
                    {
                        reason = "The FSB5 data window lies outside the file.";
                        return false;
                    }

                    stream.Seek(start, SeekOrigin.Begin);
                    stream.Write(payload, 0, payload.Length);

                    if (padding > 0)
                    {
                        byte[] zeros = new byte[(int)Math.Min((long)Fsb5ImaZeroFillChunkBytes, padding)];
                        while (padding > 0)
                        {
                            int count = (int)Math.Min(zeros.Length, padding);
                            stream.Write(zeros, 0, count);
                            padding -= count;
                        }
                    }

                    stream.Flush();
                }
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return false;
            }

            return true;
        }

        #endregion
        #region IMA ADPCM Failure Result
        /// <summary>
        /// Builds a failed FSB5 IMA ADPCM result and logs the reason.
        /// </summary>
        private RebuildResult Fsb5ImaFailure(string message)
        {
            OnLogReceived?.Invoke("[ima] " + message);
            return new RebuildResult { Status = RebuildStatus.Failed, Message = message };
        }
        #endregion
    }
}
