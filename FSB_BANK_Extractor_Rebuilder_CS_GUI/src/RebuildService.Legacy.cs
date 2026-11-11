/**
 * @file RebuildService.Legacy.cs
 * @brief Partial of the RebuildService class: rebuild path for legacy FSB1/2/3/4 containers.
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
 *  - Last Update: 2026-11-12
 */

using System;
using System.Collections.Generic;
using System.IO;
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
        /// <returns>The result, or <c>null</c> when the container is not a legacy FSB.</returns>
        private RebuildResult TryRebuildLegacyContainer(AudioDataNode targetNode, List<BatchItem> batchReplacements,
            string finalSavePath, IProgress<ProgressReport> progress)
        {
            if (targetNode == null || batchReplacements == null || batchReplacements.Count == 0)
            {
                return null;
            }

            AudioInfo container = targetNode.CachedAudio;
            char version = Utilities.GetFsbVersion(container.SourcePath, targetNode.FsbChunkOffset);
            if (version != '1' && version != '2' && version != '3' && version != '4')
            {
                return null;
            }

            if (targetNode.FsbChunkOffset < 0 || targetNode.FsbChunkOffset > uint.MaxValue)
            {
                return LegacyFailure("FSB 청크 오프셋이 지원 범위를 벗어났습니다.");
            }

            var root = new TreeNode(Path.GetFileName(container.SourcePath));
        #endregion
            #region Legacy FSB Structure Parsing & Sample Collection
            if (!AssetLoader.ParseLegacyFsb(container.SourcePath, (uint)targetNode.FsbChunkOffset, root, version, (message, percent) => { }))
            {
                return LegacyFailure("레거시 FSB 구조를 해석하지 못했습니다.");
            }

            var samples = new List<AudioInfo>();
            CollectLegacySamples(root, samples);
            if (samples.Count == 0)
            {
                return LegacyFailure("서브사운드를 찾지 못했습니다.");
            }

            #endregion
            #region Work Copy Preparation
            // Work on a temporary copy so a refused codec or a failed splice never leaves a partial
            // container at the destination; the finished file is published only after every replacement.
            string workPath = finalSavePath + ".rebuild-" + Guid.NewGuid().ToString("N");
            try
            {
                File.Copy(container.SourcePath, workPath, true);
            }
            catch (Exception ex)
            {
                DeleteQuietly(workPath);
                return LegacyFailure("출력 파일을 만들지 못했습니다: " + ex.Message);
            }

            #endregion
            #region Per-Sample Encode & Splice Loop
            int replaced = 0;
            foreach (BatchItem item in batchReplacements)
            {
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
                    continue;
                }

                progress?.Report(new ProgressReport(
                    string.Format("인코딩 중: {0} ({1})", target.Name, item.TargetIndex), 50));

                if (!Utilities.CanEncodeLegacyPayload(target, out string supportReason))
                {
                    DeleteQuietly(workPath);
                    return LegacyFailure(string.Format("'{0}' 코덱은 이 빌드에서 리빌드할 수 없습니다: {1}", target.Name, supportReason));
                }

                short[] pcm;
                int channels;
                int frequency;
                if (!Utilities.TryDecodeReplacementToPcm16(_coreSystem, _coreSystemLock, item.NewFilePath, out pcm, out channels,
                        out frequency, out string decodeReason))
                {
                    DeleteQuietly(workPath);
                    return LegacyFailure("대체 오디오를 디코딩하지 못했습니다: " + decodeReason);
                }

                if (!Utilities.TryPrepareLegacyPcm(target, pcm, channels, frequency, out short[] prepared, out int preparedChannels,
                        out string prepareReason))
                {
                    DeleteQuietly(workPath);
                    return LegacyFailure("대체 오디오를 컨테이너 규격에 맞추지 못했습니다: " + prepareReason);
                }

                if (!Utilities.TryEncodeLegacyPayload(target, prepared, preparedChannels, target.Frequency, (int)target.DataLength,
                        out Utilities.LegacyEncodedPayload encoded, out string encodeReason))
                {
                    DeleteQuietly(workPath);
                    return LegacyFailure(string.Format("'{0}' 인코딩에 실패했습니다: {1}", target.Name, encodeReason));
                }

                uint loopStart = target.LoopStartSamples;
                uint loopEnd = target.LoopEndSamples;
                if (encoded.SampleCount > 0 && loopEnd >= encoded.SampleCount)
                {
                    loopEnd = encoded.SampleCount - 1;
                }

                if (loopStart >= loopEnd)
                {
                    loopStart = 0;
                    loopEnd = 0;
                }

                if (!Utilities.TrySpliceLegacySample(workPath, target, encoded.Payload, encoded.SampleCount,
                        loopStart, loopEnd, out string spliceReason))
                {
                    DeleteQuietly(workPath);
                    return LegacyFailure(string.Format("'{0}' 패치에 실패했습니다: {1}", target.Name, spliceReason));
                }

                replaced++;
            }

            #endregion
            #region Completion Check & Result
            if (replaced == 0)
            {
                DeleteQuietly(workPath);
                return LegacyFailure("교체할 서브사운드를 찾지 못했습니다.");
            }

            try
            {
            #endregion
                #region Result Publishing & Temp Cleanup
                File.Copy(workPath, finalSavePath, true);
            }
            catch (Exception ex)
            {
                DeleteQuietly(workPath);
                return LegacyFailure("출력 파일을 만들지 못했습니다: " + ex.Message);
            }

            DeleteQuietly(workPath);

            progress?.Report(new ProgressReport("완료", 100));
            OnLogReceived?.Invoke(string.Format("[legacy] {0}: {1}개 서브사운드를 원본 컨테이너(FSB{2})에 반영했습니다.",
                Path.GetFileName(finalSavePath), replaced, version));

            return new RebuildResult
            {
                Status = RebuildStatus.Success,
                Message = string.Format("FSB{0} 컨테이너를 유지한 채 {1}개 서브사운드를 교체했습니다.", version, replaced)
            };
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
        #region Temporary File Cleanup
        /// <summary>
        /// Deletes a temporary file, ignoring any failure so cleanup never masks the real result.
        /// </summary>
        /// <param name="path">File to remove; a missing or empty path is ignored.</param>
        private static void DeleteQuietly(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
            }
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
