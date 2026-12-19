/**
 * @file Utilities.Dsp.cs
 * @brief Partial of the Utilities helper class: in-house decoding of legacy FSB GC-ADPCM (Nintendo DSP) audio.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. GameCube/Wii DSP-ADPCM payloads in FSB3/FSB4 containers are plain
 * 8-byte frames (one header byte and 14 four-bit samples) that predict from 16 coefficients stored in the sample's
 * extra data, so they can be decoded here without FMOD or an external tool. Frames of a multi-channel sample are
 * byte-interleaved per channel at two-byte granularity, which is the layout FSB writes by default; containers marked
 * as non-interleaved store each channel's frames in one contiguous run instead.
 *
 * The frame layout, the 16-coefficient prediction and the channel interleave handled here were checked against
 * vgmstream's GC-ADPCM (Nintendo DSP) decoder. That is a format and behaviour reference for an implementation
 * written here, not copied source. vgmstream is distributed under the ISC license; see
 * LICENSES\VGMSTREAM_LICENSE.txt.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-15
 */

using System;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region Legacy GC-ADPCM (Nintendo DSP) Decoding

        /// <summary>
        /// Size of one DSP-ADPCM frame in bytes.
        /// </summary>
        internal const int DSP_FRAME_SIZE = 8;

        /// <summary>
        /// Samples stored in one DSP frame.
        /// </summary>
        internal const int DSP_SAMPLES_PER_FRAME = 14;

        /// <summary>
        /// Coefficients stored per channel.
        /// </summary>
        internal const int DSP_COEFS_PER_CHANNEL = 16;

        /// <summary>
        /// Rounding bias added before the Q11 shift in the prediction accumulation, which rounds the
        /// fixed-point result to nearest instead of truncating it.
        /// </summary>
        internal const int DSP_ROUNDING_BIAS = 1024;

        /// <summary>
        /// Maximum audio channels supported for GC-ADPCM (Nintendo DSP) decoding.
        /// </summary>
        private const int DSP_MAX_CHANNELS = 8;

        /// <summary>
        /// Decodes a GC-ADPCM payload into a PCM16 WAV file.
        /// </summary>
        /// <param name="rawData">Raw DSP frames of one sub-sound.</param>
        /// <param name="info">Sub-sound metadata (channels, rate, declared length, coefficients, interleave).</param>
        /// <returns>The decoded WAV bytes, or <c>null</c> when the payload or its coefficients cannot be used.</returns>
        public static byte[] DecodeGcAdpcmToWav(byte[] rawData, AudioInfo info)
        {
            if (rawData == null || rawData.Length < DSP_FRAME_SIZE)
            {
                return null;
            }

            int channels = info.Channels;
            if (channels < 1 || channels > DSP_MAX_CHANNELS)
            {
                return null;
            }

            short[] coefficients = info.DspCoefficients;
            if (coefficients == null || coefficients.Length < channels * DSP_COEFS_PER_CHANNEL)
            {
                // Without coefficients the predictor cannot be reconstructed; the caller keeps its failure path.
                return null;
            }

            int bytesPerChannel = rawData.Length / channels;
            int framesPerChannel = bytesPerChannel / DSP_FRAME_SIZE;
            if (framesPerChannel <= 0)
            {
                return null;
            }

            int availableFrames = framesPerChannel * DSP_SAMPLES_PER_FRAME;
            int totalFrames = info.LengthPcm > 0 ? (int)info.LengthPcm : availableFrames;
            if (totalFrames > availableFrames)
            {
                totalFrames = availableFrames;
            }

            if (totalFrames <= 0)
            {
                return null;
            }

            if (totalFrames > int.MaxValue / (channels * 2L))
            {
                System.Diagnostics.Debug.WriteLine(
                    $"GC-ADPCM: '{info.Name}' declares {totalFrames} PCM frames, which exceeds the supported output size.");
                return null;
            }

            short[] pcm = new short[totalFrames * channels];
            int[] previous1 = new int[channels];
            int[] previous2 = new int[channels];
            // One 8-byte staging frame for the whole decode: DecodeDspFrame reads it synchronously, so the
            // interleaved gather and the planar copy can share it.
            byte[] frameBytes = new byte[DSP_FRAME_SIZE];

            int interleavedStride = DSP_FRAME_SIZE * channels;
            int planarStride = framesPerChannel * DSP_FRAME_SIZE;

            for (int frame = 0; frame < framesPerChannel; frame++)
            {
                int frameOffset = frame * DSP_SAMPLES_PER_FRAME;
                if (frameOffset >= totalFrames)
                {
                    break;
                }

                for (int channel = 0; channel < channels; channel++)
                {
                    if (info.NonInterleaved || channels == 1)
                    {
                        // One contiguous run per channel (or a single channel, where both layouts are the same).
                        int start = info.NonInterleaved
                            ? channel * planarStride + frame * DSP_FRAME_SIZE
                            : frame * DSP_FRAME_SIZE;
                        if (start < 0 || start + DSP_FRAME_SIZE > rawData.Length)
                        {
                            return null;
                        }

                        Buffer.BlockCopy(rawData, start, frameBytes, 0, DSP_FRAME_SIZE);
                    }
                    else if (!TryExtractInterleavedFrame(rawData, frame * interleavedStride, channel, channels, frameBytes))
                    {
                        // The interleaved view of the payload is shorter than the planar one here, and both
                        // layouts must fail the same way for the same damaged file.
                        return null;
                    }

                    if (!DecodeDspFrame(frameBytes, channel, coefficients, previous1, previous2, pcm, frameOffset, totalFrames, channels))
                    {
                        return null;
                    }
                }
            }

            byte[] pcmBytes = new byte[totalFrames * channels * 2];
            Buffer.BlockCopy(pcm, 0, pcmBytes, 0, pcmBytes.Length);

            int rate = info.Frequency > 0 ? info.Frequency : 32000;

            // Keep the container's loop points so a rebuilt GC-ADPCM sound still loops.
            ResolveWavLoopSamples(info, totalFrames, out uint? loopStart, out uint? loopEnd);
            byte[] header = CreateWavHeader(pcmBytes.Length, rate, channels, 16, false, loopStart, loopEnd);
            byte[] wav = new byte[header.Length + pcmBytes.Length];
            Buffer.BlockCopy(header, 0, wav, 0, header.Length);
            Buffer.BlockCopy(pcmBytes, 0, wav, header.Length, pcmBytes.Length);
            return wav;
        }

        /// <summary>
        /// Reassembles one channel's 8-byte frame from the byte-interleaved layout FSB uses for stereo DSP.
        /// </summary>
        /// <param name="rawData">The payload.</param>
        /// <param name="frameStart">Offset of the interleaved frame group.</param>
        /// <param name="channel">Channel to extract.</param>
        /// <param name="channels">Channel count.</param>
        /// <param name="frame">Caller-owned DSP_FRAME_SIZE scratch buffer to fill.</param>
        /// <returns><c>true</c> when the whole frame fit in the payload.</returns>
        private static bool TryExtractInterleavedFrame(byte[] rawData, int frameStart, int channel, int channels, byte[] frame)
        {
            // Two-byte units alternate between the channels: (unit, channel) pairs per frame.
            for (int i = 0; i < DSP_FRAME_SIZE; i++)
            {
                int source = frameStart + (i / 2) * 2 * channels + (i % 2) + 2 * channel;
                if (source < 0 || source >= rawData.Length)
                {
                    return false;
                }

                frame[i] = rawData[source];
            }
            return true;
        }

        /// <summary>
        /// Decodes one 8-byte DSP frame into the interleaved output buffer.
        /// </summary>
        /// <param name="frame">The frame bytes.</param>
        /// <param name="channel">Channel the frame belongs to.</param>
        /// <param name="coefficients">Coefficient table (16 per channel).</param>
        /// <param name="previous1">Per-channel first history sample.</param>
        /// <param name="previous2">Per-channel second history sample.</param>
        /// <param name="pcm">Destination buffer.</param>
        /// <param name="frameOffset">First destination frame for this block.</param>
        /// <param name="frameCount">Total destination frames.</param>
        /// <param name="channels">Channel count of the destination.</param>
        /// <returns><c>true</c> in every case; the frame is decoded with clamped values, so no
        /// failure reaches the caller.</returns>
        private static bool DecodeDspFrame(byte[] frame, int channel, short[] coefficients, int[] previous1,
            int[] previous2, short[] pcm, int frameOffset, int frameCount, int channels)
        {
            int scale = 1 << (frame[0] & 0x0F);
            int coefIndex = (frame[0] >> 4) & 0x0F;
            if (coefIndex > 7)
            {
                coefIndex = 7;
            }

            int baseIndex = channel * DSP_COEFS_PER_CHANNEL + coefIndex * 2;
            int coefficient1 = coefficients[baseIndex];
            int coefficient2 = coefficients[baseIndex + 1];
            int history1 = previous1[channel];
            int history2 = previous2[channel];

            int frameIndex = frameOffset;
            for (int i = 0; i < DSP_SAMPLES_PER_FRAME; i++)
            {
                int packed = frame[1 + i / 2];
                int nibble = (i & 1) == 0 ? ((packed >> 4) & 0x0F) : (packed & 0x0F);
                if (nibble >= 8)
                {
                    nibble -= 16;
                }

                // The accumulation runs in long: a valid pair of Q11 coefficients cannot overflow, but a corrupt
                // coefficient table can push the products past int range and wrap silently in unchecked int
                // arithmetic. Long keeps the output identical for valid input and bounded for the rest.
                long accumulator = ((long)nibble * scale) << 11;
                accumulator = (accumulator + DSP_ROUNDING_BIAS + coefficient1 * (long)history1
                    + coefficient2 * (long)history2) >> 11;
                int sample = accumulator > int.MaxValue ? int.MaxValue
                    : accumulator < int.MinValue ? int.MinValue
                    : (int)accumulator;
                if (sample > short.MaxValue)
                {
                    sample = short.MaxValue;
                }
                else if (sample < short.MinValue)
                {
                    sample = short.MinValue;
                }

                history2 = history1;
                history1 = sample;

                if (frameIndex < frameCount)
                {
                    pcm[frameIndex * channels + channel] = (short)sample;
                }

                frameIndex++;
            }

            previous1[channel] = history1;
            previous2[channel] = history2;
            return true;
        }

        #endregion
    }
}
