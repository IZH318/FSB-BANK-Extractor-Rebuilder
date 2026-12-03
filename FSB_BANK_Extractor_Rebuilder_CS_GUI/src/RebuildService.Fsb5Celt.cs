/**
 * @file RebuildService.Fsb5Celt.cs
 * @brief Partial of the RebuildService class: same-codec rebuild path for FSB5 CELT containers.
 *
 * @details
 * FSB5 CELT cannot use the fsbankcl pipeline: the bundled tool has no CELT encoder, and FMOD does not enumerate
 * the container, so the rebuild workspace would contain no sub-sounds. The payload is the same framed libcelt
 * stream used by FSB3/4, so this path re-encodes each replacement with libcelt 0.6.1 or 0.11.0 and splices it into the
 * existing FSB5 data window. The original sample count is preserved by padding or trimming the replacement PCM,
 * which keeps the sample-table offsets and loop points valid without rewriting the table. libcelt covers both
 * revisions; see LICENSES\LIBCELT-0061_LICENSE.txt and LICENSES\LIBCELT-0110_LICENSE.txt.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API, libcelt
 *  - Last Update: 2026-12-03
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
        #region CELT Rebuild Constants
        /// <summary>
        /// Raw FSB sample-mode flag that marks a CELT payload. FSB5 CELT samples carry this value in
        /// <see cref="AudioInfo.Mode"/> with <see cref="AudioInfo.ModeIsFsbSample"/> set, matching the legacy parser.
        /// </summary>
        private const uint Fsb5CeltModeFlag = 0x08000000;

        /// <summary>
        /// CELT mode rate assumed when the container omits its frequency.
        /// </summary>
        private const int Fsb5CeltDefaultSampleRate = 44100;

        /// <summary>
        /// Upper bound for the PCM buffer one CELT sample may require. A corrupt header can otherwise request
        /// gigabytes of memory even when the encoded data is small.
        /// </summary>
        private const long Fsb5CeltMaxPcmBytes = 1024L * 1024 * 1024;

        /// <summary>
        /// Size of the zero-filled buffer used to pad the remainder of a data window the re-encoded payload does not
        /// fill, so a large window is not covered by one allocation.
        /// </summary>
        private const int Fsb5CeltZeroFillChunkBytes = 8192;

        #endregion
        #region CELT Container Rebuild
        /// <summary>
        /// Rebuilds an FSB5 container whose codec is CELT by re-encoding and splicing each replacement payload.
        /// </summary>
        /// <param name="targetNode">Selected FSB container or sub-sound node.</param>
        /// <param name="batchReplacements">Sub-sound index to replacement file mapping.</param>
        /// <param name="finalSavePath">Destination container path.</param>
        /// <param name="progress">Optional progress sink.</param>
        /// <param name="options">Rebuild configuration options.</param>
        /// <param name="cancellationToken">Cancellation token to cancel the rebuild operation.</param>
        /// <returns>
        /// The result, or <c>null</c> when the container is not an FSB5 CELT bank (so the generic FSB5 pipeline handles it).
        /// </returns>
        private RebuildResult TryRebuildFsb5CeltContainer(AudioDataNode targetNode, List<BatchItem> batchReplacements,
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

            if (Utilities.ReadFsb5Codec(container.SourcePath, targetNode.FsbChunkOffset) != Utilities.Fsb5CodecCelt)
            {
                return null;
            }

            if (batchReplacements == null || batchReplacements.Count == 0)
            {
                return LegacyNoChangesResult(container.SourcePath, finalSavePath);
            }

            // The UI's format selector has no CELT entry, and fsbankcl has no CELT encoder, so the selected target
            // format is deliberately ignored for this container.
            OnLogReceived?.Invoke("[celt] An FSB5 CELT source is rebuilt with the same codec (CELT).");

            if (targetNode.FsbChunkOffset < 0 || targetNode.FsbChunkOffset > uint.MaxValue)
            {
                return Fsb5CeltFailure("The FSB5 chunk offset is outside the supported range.");
            }

        #endregion
            #region Sample Table & libcelt Version Resolution
            List<Utilities.Fsb5SampleEntry> entries =
                Utilities.ParseFsb5SampleTable(container.SourcePath, targetNode.FsbChunkOffset);
            if (entries == null || entries.Count == 0)
            {
                return Fsb5CeltFailure("The FSB5 CELT sample table could not be parsed.");
            }

            Utilities.Fsb5LoopInfo[] loopInfos =
                Utilities.GetCachedFsb5LoopInfos(container.SourcePath, targetNode.FsbChunkOffset);

            // FSB5 does not store the libcelt revision; probe once per container and use the same value for the
            // encoder, exactly as the parser does for extraction and playback.
            Utilities.Fsb5SampleEntry probeEntry = default(Utilities.Fsb5SampleEntry);
            bool hasProbeEntry = false;
            foreach (Utilities.Fsb5SampleEntry candidate in entries)
            {
                if (candidate.DataLength > 0)
                {
                    probeEntry = candidate;
                    hasProbeEntry = true;
                    break;
                }
            }

            uint celtVersion = Utilities.DefaultCeltLibVersion;
            if (options != null && Utilities.IsCeltLibVersionKnown(options.ForcedCeltLibVersion))
            {
                celtVersion = options.ForcedCeltLibVersion;
                OnLogReceived?.Invoke("[celt] Using the specified libcelt version: " +
                    (celtVersion == Utilities.CELT_LIB_VERSION_0_6_1 ? "0.6.1" : "0.11.0"));
            }
            else if (hasProbeEntry)
            {
                AudioInfo probeInfo = CreateFsb5CeltSampleInfo(probeEntry, container.SourcePath,
                    (uint)targetNode.FsbChunkOffset, loopInfos, Utilities.DefaultCeltLibVersion);
                celtVersion = Utilities.DetectCeltLibVersion(probeInfo, Utilities.CELT_PROBE_MAX_FRAMES,
                    out string detectReason, out bool detectConclusive);
                OnLogReceived?.Invoke("[celt] " + detectReason);

                // Encoding under the wrong revision silently mixes bitstreams and cannot be recovered by the
                // caller. An inconclusive probe requires an explicit user override; otherwise refuse.
                if (!detectConclusive)
                {
                    return Fsb5CeltFailure("The libcelt 0.6.1/0.11.0 version could not be determined. " +
                        "Specify 0.6.1/0.11.0 in the UI, or retry with a sample that contains audio.");
                }
            }

            // A non-monotonic data-offset table makes one entry's window span the previous sample's audio. The
            // splice writes the whole window, so such a table must be rejected instead of silently overwriting
            // a sub-sound that was never selected.
            for (int i = 1; i < entries.Count; i++)
            {
                if (entries[i].DataOffset < entries[i - 1].DataOffset)
                {
                    return Fsb5CeltFailure("The data offsets in the FSB5 sample table are not monotonically increasing.");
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
                return Fsb5CeltFailure("The output file could not be created: " + ex.Message);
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
                        return Fsb5CeltFailure(string.Format("The target index {0} was specified more than once.", item.TargetIndex));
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
                        OnLogReceived?.Invoke(string.Format("[celt] Target index {0} was not found and is skipped.", item.TargetIndex));
                        continue;
                    }

                    if (entry.SampleCount <= 0)
                    {
                        return Fsb5CeltFailure(string.Format("The original sample count of '{0}' could not be read.", entry.Name));
                    }

                    if (entry.DataLength == 0)
                    {
                        return Fsb5CeltFailure(string.Format("The CELT data length of '{0}' is zero.", entry.Name));
                    }

                    if (entry.DataLength > int.MaxValue)
                    {
                        return Fsb5CeltFailure(string.Format("The CELT data length of '{0}' ({1} bytes) exceeds the encoder limit.",
                            entry.Name, entry.DataLength));
                    }

                    // One CELT frame is an 8-byte header plus at least one data byte (CELT_MIN_FRAME_BYTES). A sample
                    // count that cannot fit that many frames is a corrupt or hostile header; reject it before
                    // allocating PCM.
                    long maxFrames = (entry.DataLength / Utilities.CELT_MIN_FRAME_BYTES) + 1;
                    if ((long)entry.SampleCount > maxFrames * Utilities.CELT_FRAME_SAMPLES)
                    {
                        return Fsb5CeltFailure(string.Format(
                            "The sample count of '{0}' ({1}) does not match the data length ({2} bytes).",
                            entry.Name, entry.SampleCount, entry.DataLength));
                    }

                    long pcmBytes = (long)entry.SampleCount * Math.Max(1, entry.Channels) * sizeof(short);
                    if (pcmBytes > Fsb5CeltMaxPcmBytes)
                    {
                        return Fsb5CeltFailure(string.Format(
                            "The PCM buffer of '{0}' ({1} bytes) exceeds the safety limit ({2} bytes).",
                            entry.Name, pcmBytes, Fsb5CeltMaxPcmBytes));
                    }

                    AudioInfo target = CreateFsb5CeltSampleInfo(entry, container.SourcePath,
                        (uint)targetNode.FsbChunkOffset, loopInfos, celtVersion);

                    int containerRate = entry.Frequency > 0 ? entry.Frequency : Fsb5CeltDefaultSampleRate;
                    if (containerRate < Utilities.CELT_MIN_SAMPLE_RATE || containerRate > Utilities.CELT_MAX_SAMPLE_RATE)
                    {
                        return Fsb5CeltFailure(string.Format(
                            "'{0}' is {1} Hz CELT and cannot be rebuilt. The container rate range is {2}-{3} Hz.",
                            target.Name, containerRate, Utilities.CELT_MIN_SAMPLE_RATE, Utilities.CELT_MAX_SAMPLE_RATE));
                    }

                    progress?.Report(new ProgressReport(
                        string.Format("Encoding: {0} ({1})", target.Name, item.TargetIndex), 50));

                    if (!Utilities.CanEncodeLegacyPayload(target, out string supportReason))
                    {
                        return Fsb5CeltFailure(string.Format("The codec of '{0}' cannot be rebuilt in this build: {1}",
                            target.Name, supportReason));
                    }

                    short[] pcm;
                    int channels;
                    int frequency;
                    if (!Utilities.TryDecodeReplacementToPcm16(_coreSystem, _coreSystemLock, item.NewFilePath, out pcm,
                            out channels, out frequency, out string decodeReason))
                    {
                        return Fsb5CeltFailure("The replacement audio could not be decoded: " + decodeReason);
                    }

                    if (!Utilities.TryPrepareLegacyPcm(target, pcm, channels, frequency, out short[] prepared,
                            out int preparedChannels, out string prepareReason))
                    {
                        return Fsb5CeltFailure("The replacement audio could not be adapted to the container format: " + prepareReason);
                    }

                    int sourceFrames = prepared.Length / preparedChannels;
                    if (sourceFrames < entry.SampleCount)
                    {
                        OnLogReceived?.Invoke(string.Format(
                            "[celt] The replacement audio of '{0}' is short, so the remaining {1} samples are filled with silence.",
                            target.Name, entry.SampleCount - sourceFrames));
                    }
                    else if (sourceFrames > entry.SampleCount)
                    {
                        OnLogReceived?.Invoke(string.Format(
                            "[celt] The replacement audio of '{0}' is long, so {1} samples are trimmed.",
                            target.Name, sourceFrames - entry.SampleCount));
                    }

                    if (!TryFitPcmToSampleCount(prepared, preparedChannels, entry.SampleCount, out short[] fitted,
                            out string fitReason))
                    {
                        return Fsb5CeltFailure("The replacement audio length could not be matched: " + fitReason);
                    }

                    if (!Utilities.TryEncodeLegacyPayload(target, fitted, preparedChannels, target.Frequency,
                            (int)entry.DataLength, out Utilities.LegacyEncodedPayload encoded, out string encodeReason))
                    {
                        return Fsb5CeltFailure(string.Format("The encoding of '{0}' failed: {1}", target.Name, encodeReason));
                    }

                    if (encoded.SampleCount < (uint)entry.SampleCount)
                    {
                        return Fsb5CeltFailure(string.Format("The encoded sample count of '{0}' is lower than the original ({1} < {2}).",
                            target.Name, encoded.SampleCount, entry.SampleCount));
                    }

                    if (encoded.SampleCount != (uint)entry.SampleCount)
                    {
                        OnLogReceived?.Invoke(string.Format(
                            "[celt] '{0}': header sample count {1}, encoded frame decode {2} samples (rounded up to {3}).",
                            target.Name, entry.SampleCount, encoded.SampleCount, Utilities.CELT_FRAME_SAMPLES));
                    }

                    if (cancellationToken.IsCancellationRequested)
                    {
                        return new RebuildResult
                        {
                            Status = RebuildStatus.CancelledByUser,
                            Message = "Rebuild cancelled by user."
                        };
                    }

                    if (!TrySpliceFsb5CeltSample(workPath, targetNode.FsbChunkOffset, entry, encoded.Payload,
                            out string spliceReason))
                    {
                        return Fsb5CeltFailure(string.Format("Patching '{0}' failed: {1}", target.Name, spliceReason));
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
                    return Fsb5CeltFailure("The sub-sound to replace was not found.");
                }

                try
                {
                    // The splice writes into the original data window, so a mismatch between the encoded payload and
                    // the declared window leaves a container whose table no longer describes its data. The same
                    // structural check the fsbankcl path runs rejects it before it can be published.
                    ValidateRebuiltFsb(workPath, targetNode.FsbChunkOffset);
                }
                catch (InvalidDataException ex)
                {
                    return Fsb5CeltFailure("Verification of the rebuild result failed: " + ex.Message);
                }

                try
                {
                    ReplaceOutputFile(workPath, finalSavePath);
                }
                catch (Exception ex)
                {
                    return Fsb5CeltFailure("The output file could not be created: " + ex.Message);
                }

                progress?.Report(new ProgressReport("Completed", 100));
                OnLogReceived?.Invoke(string.Format("[celt] {0}: rebuilt {1} sub-sounds as FSB5 CELT (libcelt {2}).",
                    Path.GetFileName(finalSavePath), replaced,
                    celtVersion == Utilities.CELT_LIB_VERSION_0_6_1 ? "0.6.1" : "0.11.0"));

                return new RebuildResult
                {
                    Status = RebuildStatus.Success,
                    Message = string.Format("Replaced {0} sub-sounds while keeping the FSB5 CELT container.", replaced)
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
        #region Unsupported FSB5 Codec Rejection
        /// <summary>
        /// Rejects FSB5 codecs that have no encoder and no enumerable rebuild workspace with a concrete reason.
        /// </summary>
        /// <param name="targetNode">Container or sub-sound node being rebuilt.</param>
        /// <returns>A failed result for an unsupported codec, or <c>null</c> for a supported/unknown codec.</returns>
        private RebuildResult RejectUnsupportedFsb5Rebuild(AudioDataNode targetNode)
        {
            if (targetNode == null)
            {
                return null;
            }

            AudioInfo info = targetNode.CachedAudio;
            if (Utilities.GetFsbVersion(info.SourcePath, targetNode.FsbChunkOffset) != '5')
            {
                return null;
            }

            int codec = Utilities.ReadFsb5Codec(info.SourcePath, targetNode.FsbChunkOffset);
            string codecName;
            switch (codec)
            {
                case Utilities.Fsb5CodecGcadpcm:
                    codecName = "GC-ADPCM";
                    break;
                case Utilities.Fsb5CodecXma:
                    codecName = "XMA";
                    break;
                case Utilities.Fsb5CodecAt9:
                    codecName = "ATRAC9";
                    break;
                case Utilities.Fsb5CodecOpus:
                    codecName = "Opus";
                    break;
                case Utilities.Fsb5CodecImaAdpcm:
                    codecName = "IMA ADPCM";
                    break;
                case Utilities.Fsb5CodecVag:
                    codecName = "VAG";
                    break;
                default:
                    return null;
            }

            string message = "FSB5 " + codecName + " cannot be rebuilt at present: " +
                "FMOD cannot enumerate this bank, so the rebuild workspace cannot be built for it.";
            OnLogReceived?.Invoke("[rebuild] " + message);
            return new RebuildResult { Status = RebuildStatus.Failed, Message = message };
        }

        #endregion
        #region CELT Sample Metadata
        /// <summary>
        /// Builds the metadata the CELT encoder needs from one FSB5 sample-table entry.
        /// </summary>
        private static AudioInfo CreateFsb5CeltSampleInfo(Utilities.Fsb5SampleEntry entry, string path, uint fsbOffset,
            Utilities.Fsb5LoopInfo[] loopInfos, uint celtVersion)
        {
            var info = new AudioInfo
            {
                Name = string.IsNullOrEmpty(entry.Name) ? "celt_" + entry.Index : entry.Name,
                SourcePath = path,
                OriginalSourcePath = Utilities.GetOriginalSourcePath(path),
                FileOffset = fsbOffset,
                Index = entry.Index,
                DataOffset = entry.DataOffset,
                DataLength = entry.DataLength,
                Channels = Math.Max(1, entry.Channels),
                Frequency = entry.Frequency > 0 ? entry.Frequency : Fsb5CeltDefaultSampleRate,
                Bits = 16,
                Format = SOUND_FORMAT.BITSTREAM,
                Fsb5Codec = Utilities.Fsb5CodecCelt,
                Mode = (MODE)Fsb5CeltModeFlag,
                ModeIsFsbSample = true,
                LengthPcm = 0,
                Type = SOUND_TYPE.RAW,
                CeltLibVersion = celtVersion
            };

            if (loopInfos != null && entry.Index >= 0 && entry.Index < loopInfos.Length && loopInfos[entry.Index].HasLoop)
            {
                Utilities.Fsb5LoopInfo loop = loopInfos[entry.Index];
                int loopRate = entry.Frequency > 0 ? entry.Frequency : Fsb5CeltDefaultSampleRate;
                info.LoopStartSamples = loop.LoopStartSample;
                info.LoopEndSamples = loop.LoopEndSample;
                info.LoopStart = Utilities.SamplesToMs(loop.LoopStartSample, loopRate);
                info.LoopEnd = Utilities.SamplesToMs(loop.LoopEndSample, loopRate);
            }

            return info;
        }

        #endregion
        #region Shared PCM Sample-Count Fitting (Same-Codec Rebuild Paths)
        /// <summary>
        /// Pads or trims interleaved PCM16 so it decodes to exactly the original sample count.
        /// </summary>
        private static bool TryFitPcmToSampleCount(short[] source, int channels, int sampleCount, out short[] fitted,
            out string reason)
        {
            fitted = null;
            reason = null;

            if (source == null || channels < 1 || sampleCount < 1)
            {
                reason = "The audio or the sample count is empty.";
                return false;
            }

            if (sampleCount > int.MaxValue / channels)
            {
                reason = "The sample count is outside the supported range.";
                return false;
            }

            int frames = source.Length / channels;
            if (frames == sampleCount)
            {
                fitted = source;
                return true;
            }

            fitted = new short[sampleCount * channels];
            int copyFrames = Math.Min(frames, sampleCount);
            Array.Copy(source, 0, fitted, 0, copyFrames * channels);
            return true;
        }

        #endregion
        #region CELT Data Window Splice
        /// <summary>
        /// Writes one re-encoded CELT payload into its original FSB5 data window, zero-padding the remainder.
        /// </summary>
        private static bool TrySpliceFsb5CeltSample(string path, long fsbOffset, Utilities.Fsb5SampleEntry entry,
            byte[] payload, out string reason)
        {
            reason = null;

            if (payload == null || payload.Length == 0)
            {
                reason = "The encoded CELT payload is empty.";
                return false;
            }

            if (entry.DataLength == 0 || payload.Length > entry.DataLength)
            {
                reason = string.Format("The encoded result is larger than the original data ({0} > {1} bytes).",
                    payload.Length, entry.DataLength);
                return false;
            }

            // The framed stream starts with CELT_FRAME_MAGIC written big-endian, so its bytes are compared in that
            // order instead of repeating the marker as four literals.
            if (payload.Length < 4 || payload[0] != (byte)((Utilities.CELT_FRAME_MAGIC >> 24) & 0xFF)
                || payload[1] != (byte)((Utilities.CELT_FRAME_MAGIC >> 16) & 0xFF)
                || payload[2] != (byte)((Utilities.CELT_FRAME_MAGIC >> 8) & 0xFF)
                || payload[3] != (byte)(Utilities.CELT_FRAME_MAGIC & 0xFF))
            {
                reason = "The encoded CELT stream does not start with the frame magic.";
                return false;
            }

            if (fsbOffset < 0 || fsbOffset > long.MaxValue - entry.DataOffset)
            {
                reason = "The FSB5 data offset is outside the supported range.";
                return false;
            }

            long start = fsbOffset + entry.DataOffset;
            long end = start + entry.DataLength;

            // AudioInfo stores the window as 32-bit values; a >4 GiB position would be truncated by that contract
            // and the splice would land in an unrelated region. Refuse it instead.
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

                    // The window must begin with the CELT frame marker. This catches a sample-table parse that
                    // landed on the wrong offset before the replacement overwrites another sample.
                    stream.Seek(start, SeekOrigin.Begin);
                    byte[] marker = new byte[4];
                    int markerRead = stream.Read(marker, 0, marker.Length);
                    if (markerRead != marker.Length || marker[0] != (byte)((Utilities.CELT_FRAME_MAGIC >> 24) & 0xFF)
                        || marker[1] != (byte)((Utilities.CELT_FRAME_MAGIC >> 16) & 0xFF)
                        || marker[2] != (byte)((Utilities.CELT_FRAME_MAGIC >> 8) & 0xFF)
                        || marker[3] != (byte)(Utilities.CELT_FRAME_MAGIC & 0xFF))
                    {
                        reason = "The original data window does not start with the CELT frame magic.";
                        return false;
                    }

                    stream.Seek(start, SeekOrigin.Begin);
                    stream.Write(payload, 0, payload.Length);

                    if (padding > 0)
                    {
                        byte[] zeros = new byte[(int)Math.Min((long)Fsb5CeltZeroFillChunkBytes, padding)];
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
        #region CELT Failure Result
        /// <summary>
        /// Builds a failed FSB5 CELT result and logs the reason.
        /// </summary>
        private RebuildResult Fsb5CeltFailure(string message)
        {
            OnLogReceived?.Invoke("[celt] " + message);
            return new RebuildResult { Status = RebuildStatus.Failed, Message = message };
        }
        #endregion
    }
}
