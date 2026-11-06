/**
 * @file Utilities.Ima.cs
 * @brief Partial of the Utilities helper class: managed IMA ADPCM decoding.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. It holds a self-contained IMA ADPCM
 * (DVI4) decoder that turns the raw FSB IMA blocks into interleaved 16-bit PCM without
 * going through FMOD. This exists for the one case FMOD cannot serve: an FSB whose IMA
 * sample has more than two channels. FMOD decodes the synthetic IMA-ADPCM WAV header this
 * app builds for mono/stereo content, but rejects the same header for a >2-channel sample
 * with ERR_FORMAT (measured on Manhunt 2's 8-channel STREAMS.fsb), so the decode has to be
 * done here.
 *
 * The code is a standalone addition; the former single-file Utilities.cs and the other
 * partials are untouched by it.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-07
 */

using System;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region IMA ADPCM Managed Decoding

        /// <summary>
        /// The IMA ADPCM quantizer step-size table (89 entries, indexed by the step index).
        /// </summary>
        /// <remarks>
        /// These are the exact step sizes FMOD's IMA decoder uses, measured sample by sample by feeding
        /// synthetic single-nibble blocks through <c>Utilities.AddImaAdpcmHeader</c> + <c>createSound</c>.
        /// The measured values are the canonical Intel/DVI IMA table for all 89 entries: from index 64 they
        /// continue the ~1.1x progression out of 3024 (3327, 3660, 4026, ...) and end at 29794, 32767, exactly
        /// like the standard table. Using these values is what makes this managed decoder bit-exact with FMOD on
        /// the stereo reference banks.
        /// </remarks>
        private static readonly int[] IMA_STEP_TABLE =
        {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31,
            34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143,
            157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658,
            724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024,
            3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
            15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767
        };

        /// <summary>
        /// The per-nibble step-index adjustment table, indexed by the low three bits of the nibble
        /// (the sign bit does not affect the index).
        /// </summary>
        private static readonly int[] IMA_INDEX_ADJUST = { -1, -1, -1, -1, 2, 4, 6, 8 };

        /// <summary>
        /// The highest legal IMA ADPCM step index (the step table has 89 entries).
        /// </summary>
        private const int IMA_MAX_STEP_INDEX = 88;

        /// <summary>
        /// The upper bound on the channel count the managed decoder accepts, so a corrupt header can
        /// never make it size a buffer from an absurd channel count.
        /// </summary>
        private const int IMA_MAX_CHANNELS = 32;

        /// <summary>
        /// The compressed bytes one channel occupies per block: a 4-byte block header (int16 predictor,
        /// byte step index, 1 pad byte) followed by 32 data bytes (64 nibbles).
        /// </summary>
        private const int IMA_BLOCK_BYTES_PER_CHANNEL = IMA_ADPCM_BLOCK_HEADER_SIZE + 32; // 36

        /// <summary>
        /// The number of PCM frames one full block yields per channel, as FMOD produces them.
        /// </summary>
        /// <remarks>
        /// FMOD emits 64 frames per block: frame 0 is the header's predictor and frames 1..63 come from the
        /// block's first 63 nibbles, so the very last nibble of the 32 data bytes is not played. This is the
        /// FSB/FMOD convention (it is also why a declared length is always an exact multiple of 64 per block),
        /// not the 65-per-block "+1 for the predictor" reading; it was confirmed sample-for-sample against
        /// FMOD on the stereo reference banks.
        /// </remarks>
        private const int IMA_FRAMES_PER_BLOCK = 64;

        /// <summary>
        /// The number of compressed nibbles one block actually decodes per channel (all but the last one).
        /// </summary>
        private const int IMA_NIBBLES_PER_BLOCK = IMA_FRAMES_PER_BLOCK - 1; // 63

        /// <summary>
        /// Decodes raw FSB IMA ADPCM bytes into interleaved 16-bit little-endian PCM.
        /// </summary>
        /// <param name="imaData">The raw IMA ADPCM block data (no RIFF header). Must not be <c>null</c>.</param>
        /// <param name="channels">The number of channels the block layout is interleaved for (1..32).</param>
        /// <param name="declaredSampleCount">The number of PCM frames per channel the container declares (the
        /// sub-sound's <c>LengthPcm</c>). The result is trimmed to this count when the data holds more frames.</param>
        /// <returns>
        /// The interleaved PCM16 payload (frame-interleaved, <paramref name="channels"/> samples per frame),
        /// or <c>null</c> when the arguments make a decode impossible (null data, a channel count outside 1..32).
        /// </returns>
        /// <remarks>
        /// Block layout: each block spans <c>36 * channels</c> bytes and stores the channels back to back,
        /// channel <c>c</c> occupying the 36-byte window at <c>blockBase + c * 36</c> (4-byte header, then
        /// 32 data bytes). Per channel a block yields exactly 64 frames - the header predictor followed by
        /// the first 63 nibbles - which is what FMOD emits and what the container lengths are computed from.
        /// A trailing partial block (fewer than <paramref name="channels"/> complete per-channel windows,
        /// e.g. the 4-byte header-only remainder seen in some bank files) is decoded only as far as its bytes
        /// allow and never indexed out of range. The output is truncated to
        /// <paramref name="declaredSampleCount"/> frames, so a declared length shorter than the block
        /// geometry produces still yields exactly the declared number of frames. The 16-bit predictor, step
        /// and delta arithmetic matches FMOD exactly (verified sample-for-sample on the stereo reference
        /// banks), so this decoder is a drop-in replacement for FMOD's own IMA decode.
        /// </remarks>
        public static byte[] DecodeImaAdpcmToPcm16(byte[] imaData, int channels, int declaredSampleCount)
        {
            if (imaData == null || channels < 1 || channels > IMA_MAX_CHANNELS || declaredSampleCount < 0)
            {
                return null;
            }

            // 36 * channels is at most 1152 for the accepted channel range, so this cannot overflow.
            int blockSize = IMA_BLOCK_BYTES_PER_CHANNEL * channels;
            int fullBlocks = imaData.Length / blockSize;

            // Frames the complete blocks can supply, plus any frames a trailing partial block adds.
            long framesFromFullBlocks = (long)fullBlocks * IMA_FRAMES_PER_BLOCK;
            int partialFrames = CountPartialBlockFrames(imaData, blockSize, channels, fullBlocks);

            // Trim to the declared frame count. When the data declares fewer frames than it carries the
            // extra frames are dropped; when it carries fewer than it declares, only the produced frames
            // are returned (there is nothing to pad with that would not be fabricated audio).
            long producedFrames = framesFromFullBlocks + partialFrames;
            long outputFrames = Math.Min(declaredSampleCount, producedFrames);

            // Guard the allocation: frames * channels * 2 bytes must stay representable as an int.
            long outputBytes = outputFrames * channels * 2L;
            if (outputBytes > int.MaxValue)
            {
                return null;
            }

            byte[] pcm = new byte[(int)outputBytes];
            if (outputFrames == 0)
            {
                return pcm;
            }

            int maxFrames = (int)outputFrames;

            // Decode every complete block, then the optional trailing partial block. Each block is fully
            // self-contained (its channels carry their own predictor/step state), so blocks are independent.
            for (int block = 0; ; block++)
            {
                int blockBase = block * blockSize;
                bool isPartial = block >= fullBlocks;
                if (isPartial && partialFrames == 0)
                {
                    break;
                }

                int firstFrame = block * IMA_FRAMES_PER_BLOCK;
                if (firstFrame >= maxFrames)
                {
                    break;
                }

                DecodeImaBlock(imaData, blockBase, channels, firstFrame, maxFrames, pcm);

                if (isPartial)
                {
                    break;
                }
            }

            return pcm;
        }

        /// <summary>
        /// Counts the PCM frames a trailing partial block can still supply across all channels.
        /// </summary>
        /// <param name="imaData">The raw IMA ADPCM block data.</param>
        /// <param name="blockSize">The size of one complete block in bytes.</param>
        /// <param name="channels">The channel count.</param>
        /// <param name="fullBlocks">The number of complete blocks that precede the partial block.</param>
        /// <returns>
        /// The smallest number of frames every channel of the partial block can decode, or 0 when the
        /// remainder cannot even hold one full header per channel.
        /// </returns>
        private static int CountPartialBlockFrames(byte[] imaData, int blockSize, int channels, int fullBlocks)
        {
            int remainder = imaData.Length - (fullBlocks * blockSize);
            if (remainder < IMA_ADPCM_BLOCK_HEADER_SIZE)
            {
                return 0;
            }

            int blockBase = fullBlocks * blockSize;

            // The smallest per-channel frame yield wins, because interleaved output can only expose frames
            // that every channel can supply. Channel c owns the window at [c * 36, c * 36 + 36); a window
            // missing its header, or cut short, lowers the common count. A partial block yields the
            // predictor frame plus one frame per available nibble (capped at the 63 a full block uses).
            int minFrames = int.MaxValue;
            for (int channel = 0; channel < channels; channel++)
            {
                int availableBytes = remainder - (channel * IMA_BLOCK_BYTES_PER_CHANNEL);
                if (availableBytes < IMA_ADPCM_BLOCK_HEADER_SIZE)
                {
                    return 0;
                }

                int dataBytes = availableBytes - IMA_ADPCM_BLOCK_HEADER_SIZE;
                if (dataBytes > 32)
                {
                    dataBytes = 32;
                }

                int frames = 0;
                if (dataBytes > 0)
                {
                    int nibbles = dataBytes * 2;
                    if (nibbles > IMA_NIBBLES_PER_BLOCK)
                    {
                        nibbles = IMA_NIBBLES_PER_BLOCK;
                    }

                    frames = 1 + nibbles; // predictor frame + decoded nibbles
                }

                if (frames < minFrames)
                {
                    minFrames = frames;
                }
            }

            return minFrames == int.MaxValue ? 0 : minFrames;
        }

        /// <summary>
        /// Decodes one IMA ADPCM block (or the trailing partial block) into the interleaved output buffer.
        /// </summary>
        /// <param name="imaData">The raw IMA ADPCM block data.</param>
        /// <param name="blockBase">The byte offset of the block inside <paramref name="imaData"/>.</param>
        /// <param name="channels">The channel count.</param>
        /// <param name="firstFrame">The absolute output frame index the block starts at.</param>
        /// <param name="maxFrames">The number of output frames the buffer can hold.</param>
        /// <param name="pcm">The interleaved PCM16 little-endian output buffer.</param>
        /// <remarks>
        /// Every read is bounded by the actual array length, so a truncated final block cannot index past
        /// the end; channels whose per-channel window is incomplete simply stop early.
        /// </remarks>
        private static void DecodeImaBlock(byte[] imaData, int blockBase, int channels, int firstFrame, int maxFrames, byte[] pcm)
        {
            for (int channel = 0; channel < channels; channel++)
            {
                int channelBase = blockBase + (channel * IMA_BLOCK_BYTES_PER_CHANNEL);

                // Read the 4-byte header; a partial block may not even hold it, in which case this channel
                // contributes nothing.
                if (channelBase + IMA_ADPCM_BLOCK_HEADER_SIZE > imaData.Length)
                {
                    continue;
                }

                int predictor = (short)(imaData[channelBase] | (imaData[channelBase + 1] << 8));
                int stepIndex = imaData[channelBase + 2];
                if (stepIndex > IMA_MAX_STEP_INDEX)
                {
                    stepIndex = IMA_MAX_STEP_INDEX;
                }

                int dataStart = channelBase + IMA_ADPCM_BLOCK_HEADER_SIZE;

                int frame = firstFrame;

                // Frame 0 of the block is the header predictor itself, emitted verbatim.
                WriteInterleavedSample(pcm, frame, channel, channels, maxFrames, predictor);
                frame++;

                // Frames 1..63 come from the block's first 63 nibbles (low nibble first). The 64th nibble of
                // the 32 data bytes is not played: FMOD stops one nibble short, which is what holds the block
                // to exactly 64 frames and makes a full decode bit-exact with FMOD.
                for (int n = 0; n < IMA_NIBBLES_PER_BLOCK; n++)
                {
                    int byteIndex = dataStart + (n >> 1);
                    if (byteIndex >= imaData.Length)
                    {
                        break;
                    }

                    byte packed = imaData[byteIndex];
                    int nibble = (n & 1) == 0 ? (packed & 0x0F) : (packed >> 4);
                    predictor = DecodeImaSample(predictor, ref stepIndex, nibble);
                    WriteInterleavedSample(pcm, frame, channel, channels, maxFrames, predictor);
                    frame++;
                }
            }
        }

        /// <summary>
        /// Advances the IMA ADPCM predictor by one nibble and updates the step index.
        /// </summary>
        /// <param name="predictor">The current predictor sample value.</param>
        /// <param name="stepIndex">The current step index; updated in place and clamped to 0..88.</param>
        /// <param name="nibble">The 4-bit nibble to decode (0..15).</param>
        /// <returns>The new predictor sample value, clamped to the signed 16-bit range.</returns>
        private static int DecodeImaSample(int predictor, ref int stepIndex, int nibble)
        {
            int step = IMA_STEP_TABLE[stepIndex];

            // Accumulate the quantized delta with a truncating shift per set bit, which is the reference
            // IMA (DVI4) reconstruction FMOD uses; the alternative "((2k+1)*step)/8" form differs by the
            // truncation and would drift from FMOD.
            int delta = step >> 3;
            if ((nibble & 1) != 0)
            {
                delta += step >> 2;
            }
            if ((nibble & 2) != 0)
            {
                delta += step >> 1;
            }
            if ((nibble & 4) != 0)
            {
                delta += step;
            }

            if ((nibble & 8) != 0)
            {
                predictor -= delta;
            }
            else
            {
                predictor += delta;
            }

            if (predictor > 32767)
            {
                predictor = 32767;
            }
            else if (predictor < -32768)
            {
                predictor = -32768;
            }

            stepIndex += IMA_INDEX_ADJUST[nibble & 0x07];
            if (stepIndex < 0)
            {
                stepIndex = 0;
            }
            else if (stepIndex > IMA_MAX_STEP_INDEX)
            {
                stepIndex = IMA_MAX_STEP_INDEX;
            }

            return predictor;
        }

        /// <summary>
        /// Writes one PCM16 sample into the interleaved output buffer, skipping frames beyond the buffer.
        /// </summary>
        /// <param name="pcm">The interleaved PCM16 little-endian output buffer.</param>
        /// <param name="frame">The absolute frame index of the sample.</param>
        /// <param name="channel">The channel index of the sample within the frame.</param>
        /// <param name="channels">The total channel count.</param>
        /// <param name="maxFrames">The number of frames the buffer can hold.</param>
        /// <param name="sample">The sample value to store.</param>
        private static void WriteInterleavedSample(byte[] pcm, int frame, int channel, int channels, int maxFrames, int sample)
        {
            if (frame >= maxFrames)
            {
                return;
            }

            int offset = ((frame * channels) + channel) * 2;
            pcm[offset] = (byte)(sample & 0xFF);
            pcm[offset + 1] = (byte)((sample >> 8) & 0xFF);
        }

        #endregion
    }
}
