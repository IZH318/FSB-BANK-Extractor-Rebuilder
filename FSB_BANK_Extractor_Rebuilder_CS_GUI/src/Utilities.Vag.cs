/**
 * @file Utilities.Vag.cs
 * @brief Partial of the Utilities helper class: in-house decoding of legacy FSB VAG (PlayStation ADPCM) audio.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. SONY/PS2 VAG payloads in FSB3/FSB4 containers are plain 16-byte
 * ADPCM blocks (the FSB stores no VAG file header), so they can be decoded here without FMOD or an external tool.
 * Each block starts with one byte that selects a coefficient pair and a shift and a second byte carrying the SPU
 * flag, followed by 28 four-bit samples.
 * Blocks of a stereo sample alternate between the channels (16-byte interleave), unless the container marks the
 * payload as non-interleaved, in which case each channel occupies one contiguous run.
 *
 * The 16-byte block layout, the coefficient/shift header byte, the SPU flag handling and the channel interleave
 * handled here were checked against vgmstream's PS-ADPCM (VAG) decoder. That is a format and behaviour reference for
 * an implementation written here, not copied source. vgmstream is distributed under the ISC license; see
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
        #region Legacy VAG (PlayStation ADPCM) Decoding

        /// <summary>
        /// Size of one ADPCM block in bytes: a shift/predictor byte, a flag byte, and 28 four-bit samples.
        /// </summary>
        internal const int VAG_BLOCK_SIZE = 16;

        /// <summary>
        /// Offset of the first nibble byte inside a block: byte 0 is the header and byte 1 holds the SPU flag.
        /// </summary>
        private const int VAG_NIBBLE_OFFSET = 2;

        /// <summary>
        /// Flag value that marks an end marker; the block carries no audio and must decode to silence.
        /// </summary>
        private const int VAG_FLAG_END_NO_DECODE = 0x07;

        /// <summary>
        /// Returns whether a block's SPU flag marks it as an end marker rather than audio.
        /// </summary>
        /// <param name="flag">The low nibble of the block's flag byte.</param>
        /// <returns><c>true</c> when the block terminates the run and carries no audio.</returns>
        /// <remarks>
        /// The SPU flag bits are bit 0 loop end, bit 1 loop repeat and bit 2 loop start, so <c>0x07</c> is the only
        /// combination that means "end of stream, do not decode". <c>0x06</c> (loop start) and <c>0x03</c> (loop end)
        /// mark loop boundaries on blocks that still carry audio; silencing them dropped the samples at every loop
        /// point. The reference decoders decode every flag below <c>0x07</c>.
        /// </remarks>
        private static bool IsVagEndMarker(int flag)
        {
            return flag == VAG_FLAG_END_NO_DECODE;
        }

        /// <summary>
        /// Samples stored in one ADPCM block.
        /// </summary>
        internal const int VAG_SAMPLES_PER_BLOCK = 28;

        /// <summary>
        /// Largest shift an ADPCM block header may carry; a bigger value is not encodable and is replaced
        /// by <see cref="VAG_FALLBACK_SHIFT"/> the way the reference decoders do.
        /// </summary>
        internal const int VAG_MAX_SHIFT = 12;

        /// <summary>
        /// Shift substituted for an out-of-range header shift, which keeps a corrupt block decodable.
        /// </summary>
        internal const int VAG_FALLBACK_SHIFT = 9;

        /// <summary>
        /// Bounds the per-sample predictor history. A valid block keeps the history inside roughly 2^20, so 2^24
        /// leaves every valid stream untouched while keeping the value well away from the int range limit.
        /// </summary>
        private const int VAG_HISTORY_LIMIT = 1 << 24;

        /// <summary>
        /// Converts the scaled float prediction sum into an int without invoking the unspecified float-to-int
        /// conversion for out-of-range values.
        /// </summary>
        /// <param name="prediction">The prediction sum scaled by 256.</param>
        /// <returns>The sum clamped to the int range.</returns>
        private static int ClampVagPrediction(float prediction)
        {
            if (prediction >= int.MaxValue) return int.MaxValue;
            if (prediction <= int.MinValue) return int.MinValue;
            return (int)prediction;
        }

        /// <summary>
        /// Predictor coefficient pairs as exact fractions of 64, matching the specification. The reference decoders
        /// multiply the history by these floats, so using them here keeps the output free of integer truncation drift.
        /// </summary>
        private static readonly float[][] VagCoefficientsFloat =
        {
            new[] { 0.0f, 0.0f },
            new[] { 0.9375f, 0.0f },
            new[] { 1.796875f, -0.8125f },
            new[] { 1.53125f, -0.859375f },
            new[] { 1.90625f, -0.9375f }
        };

        /// <summary>
        /// Decodes a VAG payload into a PCM16 WAV file.
        /// </summary>
        /// <param name="rawData">The raw ADPCM blocks of one sub-sound.</param>
        /// <param name="info">Sub-sound metadata (channel count, rate, declared length, interleave layout).</param>
        /// <returns>The decoded WAV bytes, or <c>null</c> when the payload cannot be decoded.</returns>
        /// <remarks>
        /// The declared sample count from the container is authoritative for the output length: the final block of a
        /// stream is padded to whole blocks, so stopping there keeps the decoded length equal to the original.
        /// </remarks>
        public static byte[] DecodeVagToWav(byte[] rawData, AudioInfo info)
        {
            if (rawData == null || rawData.Length < VAG_BLOCK_SIZE)
            {
                return null;
            }

            int channels = info.Channels;
            if (channels < 1 || channels > 2)
            {
                // More than two channels carry per-channel extras this decoder does not model.
                return null;
            }

            int totalFrames = (int)info.LengthPcm;
            int blocksPerChannel = rawData.Length / VAG_BLOCK_SIZE / channels;
            if (totalFrames <= 0)
            {
                totalFrames = blocksPerChannel * VAG_SAMPLES_PER_BLOCK;
            }

            int maxFrames = blocksPerChannel * VAG_SAMPLES_PER_BLOCK;
            if (totalFrames > maxFrames)
            {
                totalFrames = maxFrames;
            }

            if (totalFrames <= 0)
            {
                return null;
            }

            if (totalFrames > int.MaxValue / (channels * 2L))
            {
                System.Diagnostics.Debug.WriteLine(
                    $"VAG: '{info.Name}' declares {totalFrames} PCM frames, which exceeds the supported output size.");
                return null;
            }

            short[] pcm = new short[totalFrames * channels];
            int[] previous1 = new int[channels];
            int[] previous2 = new int[channels];

            // Non-interleaved payloads store channel 0's whole block run first, so the stride differs per channel.
            int interleavedStride = VAG_BLOCK_SIZE * channels;
            int planarStride = blocksPerChannel * VAG_BLOCK_SIZE;

            int written = 0;
            for (int block = 0; block < blocksPerChannel && written < totalFrames; block++)
            {
                for (int channel = 0; channel < channels; channel++)
                {
                    int offset = info.NonInterleaved
                        ? channel * planarStride + block * VAG_BLOCK_SIZE
                        : block * interleavedStride + channel * VAG_BLOCK_SIZE;

                    if (offset < 0 || offset + VAG_BLOCK_SIZE > rawData.Length)
                    {
                        return null;
                    }

                    if (!DecodeVagBlock(rawData, offset, channel, previous1, previous2, pcm, written, totalFrames, channels))
                    {
                        return null;
                    }
                }

                written += VAG_SAMPLES_PER_BLOCK;
            }

            int pcmBytesLength = totalFrames * channels * 2;
            int rate = info.Frequency > 0 ? info.Frequency : 44100;
            // Keep the loop in the WAV: fsbankcl converts a smpl chunk back into the container's loop flags, so a
            // missing chunk silently dropped the loop of every rebuilt VAG sample.
            ResolveWavLoopSamples(info, totalFrames, out uint? loopStart, out uint? loopEnd);
            byte[] header = CreateWavHeader(pcmBytesLength, rate, channels, 16, false, loopStart, loopEnd);
            byte[] wav = new byte[header.Length + pcmBytesLength];
            Buffer.BlockCopy(header, 0, wav, 0, header.Length);
            Buffer.BlockCopy(pcm, 0, wav, header.Length, pcmBytesLength);
            return wav;
        }

        /// <summary>
        /// Decodes one 16-byte ADPCM block into the interleaved output buffer.
        /// </summary>
        /// <param name="data">The payload the block belongs to.</param>
        /// <param name="offset">Byte offset of the block.</param>
        /// <param name="channel">Channel the block decodes into.</param>
        /// <param name="previous1">Per-channel first history sample.</param>
        /// <param name="previous2">Per-channel second history sample.</param>
        /// <param name="pcm">Destination buffer.</param>
        /// <param name="frameOffset">First destination frame for this block.</param>
        /// <param name="frameCount">Total destination frames.</param>
        /// <param name="channels">Channel count of the destination.</param>
        /// <returns><c>true</c> in every case; the block is decoded with clamped values, so no
        /// failure reaches the caller.</returns>
        private static bool DecodeVagBlock(byte[] data, int offset, int channel, int[] previous1, int[] previous2,
            short[] pcm, int frameOffset, int frameCount, int channels)
        {
            int header = data[offset];
            int predictor = (header >> 4) & 0x0F;
            int shift = header & 0x0F;
            if (predictor >= VagCoefficientsFloat.Length)
            {
                // The four-bit predictor field has 16 values but the specification defines only 0-4. vgmstream's
                // psx_decoder.c resets an out-of-range coefficient index to 0 (the unfiltered pair) rather than
                // clamping to the last one, which is the most resonant pair in the table. Using 0 keeps one corrupt
                // nibble from producing loud ringing while still decoding the sample.
                predictor = 0;
            }

            // Byte 1 is the SPU flag, not audio. The end-marker flags mean the block decodes to silence, and a shift
            // above the encodable maximum is not representable, so it falls back the way the reference decoders do.
            int flag = data[offset + 1] & 0x0F;
            bool decodeSamples = !IsVagEndMarker(flag);
            if (shift > VAG_MAX_SHIFT)
            {
                shift = VAG_FALLBACK_SHIFT;
            }

            float coefficient1 = VagCoefficientsFloat[predictor][0];
            float coefficient2 = VagCoefficientsFloat[predictor][1];
            int shiftFactor = 20 - shift;
            int history1 = previous1[channel];
            int history2 = previous2[channel];

            int frame = frameOffset;
            for (int byteIndex = VAG_NIBBLE_OFFSET; byteIndex < VAG_BLOCK_SIZE; byteIndex++)
            {
                int packed = data[offset + byteIndex];
                for (int half = 0; half < 2; half++)
                {
                    int nibble = (packed >> (half * 4)) & 0x0F;
                    if (nibble >= 8)
                    {
                        nibble -= 16;
                    }

                    int sample = 0;
                    if (decodeSamples)
                    {
                        // The reference decoders scale the nibble into a 20-bit range and mix the prediction at
                        // 1/256 precision, which reproduces the hardware's fixed-point arithmetic. The sum is
                        // accumulated in 64 bits: the prediction can reach int.MaxValue and adding the nibble term
                        // in an int wrapped it negative, turning positive saturation into a sign-flipped click.
                        long combined = (long)(nibble << shiftFactor)
                            + ClampVagPrediction((coefficient1 * history1 + coefficient2 * history2) * 256.0f);
                        combined >>= 8;
                        sample = combined > int.MaxValue ? int.MaxValue
                            : combined < int.MinValue ? int.MinValue
                            : (int)combined;
                    }

                    int clamped = sample;
                    if (clamped > short.MaxValue)
                    {
                        clamped = short.MaxValue;
                    }
                    else if (clamped < short.MinValue)
                    {
                        clamped = short.MinValue;
                    }

                    // The history keeps the unclamped value, as the reference decoders do, bounded to the envelope a
                    // real stream can reach so a corrupt block cannot latch a bogus value for the rest of the channel.
                    history2 = history1;
                    history1 = sample > VAG_HISTORY_LIMIT ? VAG_HISTORY_LIMIT
                        : sample < -VAG_HISTORY_LIMIT ? -VAG_HISTORY_LIMIT
                        : sample;

                    if (frame < frameCount)
                    {
                        pcm[frame * channels + channel] = (short)clamped;
                    }

                    frame++;
                }
            }

            previous1[channel] = history1;
            previous2[channel] = history2;
            return true;
        }

        #endregion
    }
}
