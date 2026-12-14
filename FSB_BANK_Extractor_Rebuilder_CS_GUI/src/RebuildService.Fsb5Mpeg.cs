/**
 * @file RebuildService.Fsb5Mpeg.cs
 * @brief Partial of the RebuildService class: same-codec rebuild path for FSB5 MPEG containers.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * fsbankcl has no MPEG encoder, so an FSB5 MPEG container cannot be rebuilt through the generic FSB5
 * workspace. This path re-encodes each replacement with the bundled LAME (MPEG Layer III) or TwoLAME (MPEG
 * Layer II) encoder, chosen from the source frame header, and splices the resulting
 * MPEG frame stream into the original sample data window. The window is zero-padded when the new stream is
 * shorter, so the sample table and loop points stay valid without rewriting the container.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API, libmp3lame, TwoLAME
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
        #region MPEG Container Rebuild
        /// <summary>
        /// Rebuilds an FSB5 MPEG container by re-encoding and splicing each replacement payload.
        /// </summary>
        /// <param name="targetNode">Selected FSB container or sub-sound node.</param>
        /// <param name="batchReplacements">Sub-sound index to replacement file mapping.</param>
        /// <param name="finalSavePath">Destination container path.</param>
        /// <param name="progress">Optional progress sink.</param>
        /// <param name="options">Rebuild configuration options.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the rebuild operation.</param>
        /// <returns>
        /// The result, or <c>null</c> when the source is not an FSB5 MPEG container or the target is not MPEG
        /// (so another FSB5 path handles it).
        /// </returns>
        private RebuildResult TryRebuildFsb5MpegContainer(AudioDataNode targetNode, List<BatchItem> batchReplacements,
            string finalSavePath, IProgress<ProgressReport> progress, RebuildOptions options,
            CancellationToken cancellationToken)
        {
            if (targetNode == null || options == null || options.EncodingFormat != SOUND_TYPE.MPEG)
            {
                return null;
            }

            AudioInfo container = targetNode.CachedAudio;
            if (Utilities.GetFsbVersion(container.SourcePath, targetNode.FsbChunkOffset) != '5')
            {
                return null;
            }

            if (Utilities.ReadFsb5Codec(container.SourcePath, targetNode.FsbChunkOffset) != Utilities.Fsb5CodecMpeg)
            {
                return null;
            }

            if (batchReplacements == null || batchReplacements.Count == 0)
            {
                return LegacyNoChangesResult(container.SourcePath, finalSavePath);
            }

            OnLogReceived?.Invoke("[mpeg] An FSB5 MPEG source is rebuilt with the same codec (MPEG).");

            if (targetNode.FsbChunkOffset < 0 || targetNode.FsbChunkOffset > uint.MaxValue)
            {
                return Fsb5MpegFailure("The FSB5 chunk offset is outside the supported range.");
            }

        #endregion
            #region Sample Table & Monotonic Offset Validation
            List<Utilities.Fsb5SampleEntry> entries =
                Utilities.ParseFsb5SampleTable(container.SourcePath, targetNode.FsbChunkOffset);
            if (entries == null || entries.Count == 0)
            {
                return Fsb5MpegFailure("The FSB5 MPEG sample table could not be parsed.");
            }

            for (int i = 1; i < entries.Count; i++)
            {
                if (entries[i].DataOffset < entries[i - 1].DataOffset)
                {
                    return Fsb5MpegFailure("The data offsets in the FSB5 sample table are not monotonically increasing.");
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
                return Fsb5MpegFailure("The output file could not be created: " + ex.Message);
            }

            try
            {
            #endregion
                #region Per-Sample Encode & Splice Loop
                int replaced = 0;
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
                        return Fsb5MpegFailure(string.Format("The target index {0} was specified more than once.", item.TargetIndex));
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
                        OnLogReceived?.Invoke(string.Format("[mpeg] Target index {0} was not found and is skipped.", item.TargetIndex));
                        continue;
                    }

                    if (entry.SampleCount <= 0)
                    {
                        return Fsb5MpegFailure(string.Format("The original sample count of '{0}' could not be read.", entry.Name));
                    }

                    if (entry.DataLength == 0)
                    {
                        return Fsb5MpegFailure(string.Format("The MPEG data length of '{0}' is zero.", entry.Name));
                    }

                    if (entry.DataLength > int.MaxValue)
                    {
                        return Fsb5MpegFailure(string.Format("The MPEG data length of '{0}' ({1} bytes) exceeds the encoder limit.",
                            entry.Name, entry.DataLength));
                    }

                    AudioInfo target = CreateFsb5MpegSampleInfo(entry, container.SourcePath, (uint)targetNode.FsbChunkOffset);

                    progress?.Report(new ProgressReport(
                        string.Format("Encoding: {0} ({1})", target.Name, item.TargetIndex), 50));

                    if (!Utilities.CanEncodeLegacyPayload(target, out string supportReason))
                    {
                        return Fsb5MpegFailure(string.Format("The codec of '{0}' cannot be rebuilt in this build: {1}",
                            target.Name, supportReason));
                    }

                    if (!Utilities.TryDecodeReplacementToPcm16(_coreSystem, _coreSystemLock, item.NewFilePath, out short[] pcm,
                            out int channels, out int frequency, out string decodeReason))
                    {
                        return Fsb5MpegFailure("The replacement audio could not be decoded: " + decodeReason);
                    }

                    if (!Utilities.TryPrepareLegacyPcm(target, pcm, channels, frequency, out short[] prepared,
                            out int preparedChannels, out string prepareReason))
                    {
                        return Fsb5MpegFailure("The replacement audio could not be adapted to the container format: " + prepareReason);
                    }

                    if (!TryFitPcmToSampleCount(prepared, preparedChannels, entry.SampleCount, out short[] fitted,
                            out string fitReason))
                    {
                        return Fsb5MpegFailure("The replacement audio length could not be matched: " + fitReason);
                    }

                    if (!Utilities.TryEncodeLegacyPayload(target, fitted, preparedChannels, target.Frequency,
                            (int)entry.DataLength, out Utilities.LegacyEncodedPayload encoded, out string encodeReason))
                    {
                        return Fsb5MpegFailure(string.Format("The encoding of '{0}' failed: {1}", target.Name, encodeReason));
                    }

                    if (encoded.SampleCount < (uint)entry.SampleCount)
                    {
                        return Fsb5MpegFailure(string.Format("The encoded sample count of '{0}' is lower than the original ({1} < {2}).",
                            target.Name, encoded.SampleCount, entry.SampleCount));
                    }

                    if (cancellationToken.IsCancellationRequested)
                    {
                        return new RebuildResult
                        {
                            Status = RebuildStatus.CancelledByUser,
                            Message = "Rebuild cancelled by user."
                        };
                    }

                    if (!TrySpliceFsb5MpegSample(workPath, targetNode.FsbChunkOffset, entry, encoded.Payload,
                            out string spliceReason))
                    {
                        return Fsb5MpegFailure(string.Format("Patching '{0}' failed: {1}", target.Name, spliceReason));
                    }

                    replaced++;
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    return new RebuildResult
                    {
                        Status = RebuildStatus.CancelledByUser,
                        Message = "Rebuild cancelled by user."
                    };
                }

                #endregion
                #region Result Verification, Publishing & Temp Cleanup
                if (replaced == 0)
                {
                    return Fsb5MpegFailure("The sub-sound to replace was not found.");
                }

                try
                {
                    ValidateRebuiltFsb(workPath, targetNode.FsbChunkOffset);
                }
                catch (InvalidDataException ex)
                {
                    return Fsb5MpegFailure("Verification of the rebuild result failed: " + ex.Message);
                }

                try
                {
                    ReplaceOutputFile(workPath, finalSavePath);
                }
                catch (Exception ex)
                {
                    return Fsb5MpegFailure("The output file could not be created: " + ex.Message);
                }

                progress?.Report(new ProgressReport("Completed", 100));
                OnLogReceived?.Invoke(string.Format("[mpeg] {0}: rebuilt {1} sub-sounds as FSB5 MPEG.",
                    Path.GetFileName(finalSavePath), replaced));

                return new RebuildResult
                {
                    Status = RebuildStatus.Success,
                    Message = string.Format("Replaced {0} sub-sounds while keeping the FSB5 MPEG container.", replaced)
                };
            }
            finally
            {
                Utilities.TryDeleteFile(workPath);
            }
        }

                #endregion
        #region MPEG Sample Metadata
        /// <summary>
        /// Builds the metadata the MPEG encoder needs from one FSB5 sample-table entry.
        /// </summary>
        private static AudioInfo CreateFsb5MpegSampleInfo(Utilities.Fsb5SampleEntry entry, string path, uint fsbOffset)
        {
            return new AudioInfo
            {
                Name = string.IsNullOrEmpty(entry.Name) ? "mpeg_" + entry.Index : entry.Name,
                SourcePath = path,
                OriginalSourcePath = Utilities.GetOriginalSourcePath(path),
                FileOffset = fsbOffset,
                Index = entry.Index,
                DataOffset = entry.DataOffset,
                DataLength = entry.DataLength,
                Channels = Math.Max(1, entry.Channels),
                Frequency = entry.Frequency > 0 ? entry.Frequency : 44100,
                Bits = 16,
                Format = SOUND_FORMAT.BITSTREAM,
                Fsb5Codec = Utilities.Fsb5CodecMpeg,
                ModeIsFsbSample = false,
                LengthPcm = 0,
                Type = SOUND_TYPE.MPEG
            };
        }

        #endregion
        #region MPEG Data Window Splice
        /// <summary>
        /// Writes one re-encoded MPEG payload into its original FSB5 data window, zero-padding the remainder.
        /// </summary>
        private static bool TrySpliceFsb5MpegSample(string path, long fsbOffset, Utilities.Fsb5SampleEntry entry,
            byte[] payload, out string reason)
        {
            reason = null;

            if (payload == null || payload.Length < 4)
            {
                reason = "The encoded MPEG payload is empty or too short.";
                return false;
            }

            if (entry.DataLength == 0 || payload.Length > entry.DataLength)
            {
                reason = string.Format("The encoded result is larger than the original data ({0} > {1} bytes).",
                    payload.Length, entry.DataLength);
                return false;
            }

            if (payload[0] != 0xFF || (payload[1] & 0xE0) != 0xE0)
            {
                reason = "The encoded MPEG stream does not start with a frame sync.";
                return false;
            }

            if (fsbOffset < 0 || fsbOffset > long.MaxValue - entry.DataOffset)
            {
                reason = "The FSB5 data offset is outside the supported range.";
                return false;
            }

            long start = fsbOffset + entry.DataOffset;
            long end = start + entry.DataLength;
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
                    int first = stream.ReadByte();
                    int second = stream.ReadByte();
                    if (first != 0xFF || second < 0 || (second & 0xE0) != 0xE0)
                    {
                        reason = "The original data window does not start with an MPEG frame sync.";
                        return false;
                    }

                    stream.Seek(start, SeekOrigin.Begin);
                    stream.Write(payload, 0, payload.Length);

                    if (padding > 0)
                    {
                        byte[] zeros = new byte[(int)Math.Min(8192L, padding)];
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
        #region MPEG Failure Result
        /// <summary>
        /// Builds a failed FSB5 MPEG result and logs the reason.
        /// </summary>
        private RebuildResult Fsb5MpegFailure(string message)
        {
            OnLogReceived?.Invoke("[mpeg] " + message);
            return new RebuildResult { Status = RebuildStatus.Failed, Message = message };
        }
        #endregion
    }
}
