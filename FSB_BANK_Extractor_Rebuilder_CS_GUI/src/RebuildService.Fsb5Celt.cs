/**
 * @file RebuildService.Fsb5Celt.cs
 * @brief Partial of the RebuildService class: same-codec rebuild path for FSB5 CELT containers.
 *
 * @details
 * FSB5 CELT cannot use the fsbankcl pipeline: the bundled tool has no CELT encoder, and FMOD does not enumerate
 * the container, so the rebuild workspace would contain no sub-sounds. The payload is the same framed libcelt
 * stream used by FSB3/4, so this path re-encodes each replacement with libcelt 0.6.1 or 0.11.0 and splices it into the
 * existing FSB5 data window. The original sample count is preserved by padding or trimming the replacement PCM,
 * which keeps the sample-table offsets and loop points valid without rewriting the table.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API, libcelt
 *  - Last Update: 2026-11-14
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

        #endregion
        #region CELT Container Rebuild
        /// <summary>
        /// Rebuilds an FSB5 container whose codec is CELT by re-encoding and splicing each replacement payload.
        /// </summary>
        /// <param name="targetNode">Selected FSB container or sub-sound node.</param>
        /// <param name="batchReplacements">Sub-sound index to replacement file mapping.</param>
        /// <param name="finalSavePath">Destination container path.</param>
        /// <param name="progress">Optional progress sink.</param>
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
            OnLogReceived?.Invoke("[celt] FSB5 CELT 소스는 같은 코덱(CELT)으로 리빌드합니다.");

            if (targetNode.FsbChunkOffset < 0 || targetNode.FsbChunkOffset > uint.MaxValue)
            {
                return Fsb5CeltFailure("FSB5 청크 오프셋이 지원 범위를 벗어났습니다.");
            }

        #endregion
            #region Sample Table & libcelt Version Resolution
            List<Utilities.Fsb5SampleEntry> entries =
                Utilities.ParseFsb5SampleTable(container.SourcePath, targetNode.FsbChunkOffset);
            if (entries == null || entries.Count == 0)
            {
                return Fsb5CeltFailure("FSB5 CELT 샘플 테이블을 해석하지 못했습니다.");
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
                OnLogReceived?.Invoke("[celt] 사용자 지정 libcelt 버전을 사용합니다: " +
                    (celtVersion == 0x80000009 ? "0.6.1" : "0.11.0"));
            }
            else if (hasProbeEntry)
            {
                AudioInfo probeInfo = CreateFsb5CeltSampleInfo(probeEntry, container.SourcePath,
                    (uint)targetNode.FsbChunkOffset, loopInfos, Utilities.DefaultCeltLibVersion);
                celtVersion = Utilities.DetectCeltLibVersion(probeInfo, 64, out string detectReason,
                    out bool detectConclusive);
                OnLogReceived?.Invoke("[celt] " + detectReason);

                // Encoding under the wrong revision silently mixes bitstreams and cannot be recovered by the
                // caller. An inconclusive probe requires an explicit user override; otherwise refuse.
                if (!detectConclusive)
                {
                    return Fsb5CeltFailure("libcelt 0.6.1/0.11.0 버전을 판정하지 못했습니다. " +
                        "UI에서 0.6.1/0.11.0을 지정하거나 오디오가 있는 표본으로 다시 시도하세요.");
                }
            }

            // A non-monotonic data-offset table makes one entry's window span the previous sample's audio. The
            // splice writes the whole window, so such a table must be rejected instead of silently overwriting
            // a sub-sound that was never selected.
            for (int i = 1; i < entries.Count; i++)
            {
                if (entries[i].DataOffset < entries[i - 1].DataOffset)
                {
                    return Fsb5CeltFailure("FSB5 샘플 테이블의 데이터 오프셋이 단조 증가하지 않습니다.");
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
                return Fsb5CeltFailure("출력 파일을 만들지 못했습니다: " + ex.Message);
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
                        return Fsb5CeltFailure(string.Format("대상 인덱스 {0}이(가) 중복 지정되었습니다.", item.TargetIndex));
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
                        OnLogReceived?.Invoke(string.Format("[celt] 대상 인덱스 {0}을(를) 찾지 못해 건너뜁니다.", item.TargetIndex));
                        continue;
                    }

                    if (entry.SampleCount <= 0)
                    {
                        return Fsb5CeltFailure(string.Format("'{0}'의 원본 샘플 수를 읽지 못했습니다.", entry.Name));
                    }

                    if (entry.DataLength == 0)
                    {
                        return Fsb5CeltFailure(string.Format("'{0}'의 CELT 데이터 길이가 0입니다.", entry.Name));
                    }

                    if (entry.DataLength > int.MaxValue)
                    {
                        return Fsb5CeltFailure(string.Format("'{0}'의 CELT 데이터 길이({1} bytes)가 인코더 상한을 넘습니다.",
                            entry.Name, entry.DataLength));
                    }

                    // One CELT frame is an 8-byte header plus at least one data byte. A sample count that cannot
                    // fit that many frames is a corrupt or hostile header; reject it before allocating PCM.
                    long maxFrames = (entry.DataLength / 9L) + 1;
                    if ((long)entry.SampleCount > maxFrames * 512L)
                    {
                        return Fsb5CeltFailure(string.Format(
                            "'{0}'의 샘플 수({1})가 데이터 길이({2} bytes)와 맞지 않습니다.",
                            entry.Name, entry.SampleCount, entry.DataLength));
                    }

                    long pcmBytes = (long)entry.SampleCount * Math.Max(1, entry.Channels) * sizeof(short);
                    if (pcmBytes > Fsb5CeltMaxPcmBytes)
                    {
                        return Fsb5CeltFailure(string.Format(
                            "'{0}'의 PCM 버퍼({1} bytes)가 안전 상한({2} bytes)을 넘습니다.",
                            entry.Name, pcmBytes, Fsb5CeltMaxPcmBytes));
                    }

                    AudioInfo target = CreateFsb5CeltSampleInfo(entry, container.SourcePath,
                        (uint)targetNode.FsbChunkOffset, loopInfos, celtVersion);

                    int containerRate = entry.Frequency > 0 ? entry.Frequency : Fsb5CeltDefaultSampleRate;
                    if (containerRate < 32000 || containerRate > 96000)
                    {
                        return Fsb5CeltFailure(string.Format(
                            "'{0}'은 {1}Hz CELT라 리빌드할 수 없습니다. 컨테이너 레이트 범위는 32000~96000Hz입니다.",
                            target.Name, containerRate));
                    }

                    progress?.Report(new ProgressReport(
                        string.Format("인코딩 중: {0} ({1})", target.Name, item.TargetIndex), 50));

                    if (!Utilities.CanEncodeLegacyPayload(target, out string supportReason))
                    {
                        return Fsb5CeltFailure(string.Format("'{0}' 코덱은 이 빌드에서 리빌드할 수 없습니다: {1}",
                            target.Name, supportReason));
                    }

                    short[] pcm;
                    int channels;
                    int frequency;
                    if (!Utilities.TryDecodeReplacementToPcm16(_coreSystem, _coreSystemLock, item.NewFilePath, out pcm,
                            out channels, out frequency, out string decodeReason))
                    {
                        return Fsb5CeltFailure("대체 오디오를 디코딩하지 못했습니다: " + decodeReason);
                    }

                    if (!Utilities.TryPrepareLegacyPcm(target, pcm, channels, frequency, out short[] prepared,
                            out int preparedChannels, out string prepareReason))
                    {
                        return Fsb5CeltFailure("대체 오디오를 컨테이너 규격에 맞추지 못했습니다: " + prepareReason);
                    }

                    int sourceFrames = prepared.Length / preparedChannels;
                    if (sourceFrames < entry.SampleCount)
                    {
                        OnLogReceived?.Invoke(string.Format(
                            "[celt] '{0}' 대체 오디오가 짧아 나머지 {1}샘플을 무음으로 채웁니다.",
                            target.Name, entry.SampleCount - sourceFrames));
                    }
                    else if (sourceFrames > entry.SampleCount)
                    {
                        OnLogReceived?.Invoke(string.Format(
                            "[celt] '{0}' 대체 오디오가 길어 {1}샘플을 잘라냅니다.",
                            target.Name, sourceFrames - entry.SampleCount));
                    }

                    if (!TryFitPcmToSampleCount(prepared, preparedChannels, entry.SampleCount, out short[] fitted,
                            out string fitReason))
                    {
                        return Fsb5CeltFailure("대체 오디오 길이를 맞추지 못했습니다: " + fitReason);
                    }

                    if (!Utilities.TryEncodeLegacyPayload(target, fitted, preparedChannels, target.Frequency,
                            (int)entry.DataLength, out Utilities.LegacyEncodedPayload encoded, out string encodeReason))
                    {
                        return Fsb5CeltFailure(string.Format("'{0}' 인코딩에 실패했습니다: {1}", target.Name, encodeReason));
                    }

                    if (encoded.SampleCount < (uint)entry.SampleCount)
                    {
                        return Fsb5CeltFailure(string.Format("'{0}' 인코딩 샘플 수가 원본보다 적습니다 ({1} < {2}).",
                            target.Name, encoded.SampleCount, entry.SampleCount));
                    }

                    if (encoded.SampleCount != (uint)entry.SampleCount)
                    {
                        OnLogReceived?.Invoke(string.Format(
                            "[celt] '{0}' 헤더 샘플 수 {1}, 인코딩 프레임 디코드 {2}샘플(512 단위 올림).",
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

                    if (!TrySpliceFsb5CeltSample(workPath, targetNode.FsbChunkOffset, entry, encoded.Payload,
                            out string spliceReason))
                    {
                        return Fsb5CeltFailure(string.Format("'{0}' 패치에 실패했습니다: {1}", target.Name, spliceReason));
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
                    return Fsb5CeltFailure("교체할 서브사운드를 찾지 못했습니다.");
                }

                try
                {
                    ReplaceOutputFile(workPath, finalSavePath);
                }
                catch (Exception ex)
                {
                    return Fsb5CeltFailure("출력 파일을 만들지 못했습니다: " + ex.Message);
                }

                progress?.Report(new ProgressReport("완료", 100));
                OnLogReceived?.Invoke(string.Format("[celt] {0}: {1}개 서브사운드를 FSB5 CELT(libcelt {2})로 리빌드했습니다.",
                    Path.GetFileName(finalSavePath), replaced,
                    celtVersion == 0x80000009 ? "0.6.1" : "0.11.0"));

                return new RebuildResult
                {
                    Status = RebuildStatus.Success,
                    Message = string.Format("FSB5 CELT 컨테이너를 유지한 채 {0}개 서브사운드를 교체했습니다.", replaced)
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
                default:
                    return null;
            }

            string message = "FSB5 " + codecName + "는 현재 리빌드할 수 없습니다: " +
                "FMOD가 이 뱅크를 열거하지 못하고 fsbankcl에 해당 인코더/워크스페이스가 없습니다.";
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
                reason = "오디오 또는 샘플 수가 비어 있습니다.";
                return false;
            }

            if (sampleCount > int.MaxValue / channels)
            {
                reason = "샘플 수가 지원 범위를 벗어났습니다.";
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
                reason = "인코딩된 CELT 페이로드가 비어 있습니다.";
                return false;
            }

            if (entry.DataLength == 0 || payload.Length > entry.DataLength)
            {
                reason = string.Format("인코딩 결과가 원본 데이터보다 큽니다 ({0} > {1} bytes).",
                    payload.Length, entry.DataLength);
                return false;
            }

            if (payload.Length < 4 || payload[0] != 0x17 || payload[1] != 0xC3
                || payload[2] != 0x0D || payload[3] != 0xF3)
            {
                reason = "인코딩된 CELT 스트림이 프레임 매직으로 시작하지 않습니다.";
                return false;
            }

            if (fsbOffset < 0 || fsbOffset > long.MaxValue - entry.DataOffset)
            {
                reason = "FSB5 데이터 오프셋이 지원 범위를 벗어났습니다.";
                return false;
            }

            long start = fsbOffset + entry.DataOffset;
            long end = start + entry.DataLength;

            // AudioInfo stores the window as 32-bit values; a >4 GiB position would be truncated by that contract
            // and the splice would land in an unrelated region. Refuse it instead.
            if (start > uint.MaxValue || end > uint.MaxValue)
            {
                reason = "FSB5 데이터 창이 4GiB 지원 범위를 벗어났습니다.";
                return false;
            }

            long padding = (long)entry.DataLength - payload.Length;

            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                {
                    if (start < 0 || end > stream.Length)
                    {
                        reason = "FSB5 데이터 창이 파일 범위를 벗어났습니다.";
                        return false;
                    }

                    // The window must begin with the CELT frame marker. This catches a sample-table parse that
                    // landed on the wrong offset before the replacement overwrites another sample.
                    stream.Seek(start, SeekOrigin.Begin);
                    byte[] marker = new byte[4];
                    int markerRead = stream.Read(marker, 0, marker.Length);
                    if (markerRead != marker.Length || marker[0] != 0x17 || marker[1] != 0xC3
                        || marker[2] != 0x0D || marker[3] != 0xF3)
                    {
                        reason = "원본 데이터 창이 CELT 프레임 매직으로 시작하지 않습니다.";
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
