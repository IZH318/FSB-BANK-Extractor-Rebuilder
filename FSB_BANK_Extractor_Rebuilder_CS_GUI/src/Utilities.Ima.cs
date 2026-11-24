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
 * Block layout (the IMA ADPCM multichannel layout, verified against the real 8-channel
 * bank): one block covers 36 * channels bytes and starts with a planar header area. The
 * header holds every channel's int16 predictor (2 bytes each, so 2 * channels bytes), then
 * every channel's step-index byte in its own two-byte slot (so another 2 * channels bytes). The remaining
 * 32 * channels bytes are the data area. Data bytes are interleaved in two-byte groups per
 * channel (nibble n of channel c lives at 4 * channels + (n / 4) * 2 * channels + c * 2 +
 * ((n % 4) / 2)). Each block yields exactly 64 PCM frames per channel: the header predictor
 * plus the block's first 63 nibbles.
 * For a mono stream this reduces to the familiar 4-byte header + 32 data bytes layout, which
 * is why the previous per-channel 36-byte model matched FMOD on mono banks.
 *
 * The code is a standalone addition; the former single-file Utilities.cs and the other
 * partials are untouched by it. The IMA block layout was checked against vgmstream's
 * <c>decode_fsb_ima</c>; that is a format and behaviour reference for an implementation written
 * here, not copied source. vgmstream is distributed under the ISC license; see
 * LICENSES\VGMSTREAM_LICENSE.txt.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-25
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
        /// The per-nibble step-index adjustment table, indexed by the low three bits of the nibble.
        /// </summary>
        private static readonly int[] IMA_INDEX_ADJUST = { -1, -1, -1, -1, 2, 4, 6, 8 };

        /// <summary>
        /// The highest legal IMA ADPCM step index (the step table has 89 entries).
        /// </summary>
        internal const int IMA_MAX_STEP_INDEX = 88;

        /// <summary>
        /// The upper bound on the channel count the managed decoder accepts, so a corrupt header can
        /// never make it size a buffer from an absurd channel count.
        /// </summary>
        internal const int IMA_MAX_CHANNELS = 32;

        /// <summary>
        /// Header bytes one channel occupies at the start of a block: the int16 predictor plus the step-index
        /// byte in its own two-byte slot.
        /// </summary>
        internal const int IMA_HEADER_BYTES_PER_CHANNEL = 4;

        /// <summary>
        /// The PCM frames one block yields per channel: the header predictor plus 63 decoded nibbles.
        /// </summary>
        internal const int IMA_FRAMES_PER_BLOCK = 64;

        /// <summary>
        /// The number of nibbles decoded per block and channel (63 of the 64 nibbles in the 32 data bytes).
        /// </summary>
        internal const int IMA_NIBBLES_PER_BLOCK = IMA_FRAMES_PER_BLOCK - 1; // 63

        /// <summary>
        /// The data bytes one channel occupies inside a block.
        /// </summary>
        internal const int IMA_DATA_BYTES_PER_BLOCK = 32;

        /// <summary>
        /// The number of bytes a block spans for the given channel count: the per-channel header bytes
        /// plus 32 data bytes per channel.
        /// </summary>
        private static int GetImaBlockSize(int channels)
        {
            return IMA_HEADER_BYTES_PER_CHANNEL * channels + IMA_DATA_BYTES_PER_BLOCK * channels;
        }

        /// <summary>
        /// Decodes raw FSB IMA ADPCM bytes into interleaved 16-bit little-endian PCM.
        /// </summary>
        /// <param name="imaData">The raw IMA ADPCM block data (no RIFF header). Must not be <c>null</c>.</param>
        /// <param name="channels">The number of channels the block layout is interleaved for (1..32).</param>
        /// <param name="declaredSampleCount">The number of PCM frames per channel the container declares
        /// (the sub-sound's <c>LengthPcm</c>). The result is trimmed to this count when the data holds more
        /// frames, and is shorter when the data holds fewer.</param>
        /// <param name="planar">Whether the payload stores every channel's blocks in one contiguous run instead of
        /// interleaving the channels. Channel <c>c</c> then occupies <c>blocksPerChannel * 36</c> bytes starting at
        /// <c>c * blocksPerChannel * 36</c>, which is the layout FSB marks with its non-interleaved flag.</param>
        /// <returns>
        /// The interleaved PCM16 payload (frame-interleaved, <paramref name="channels"/> samples per frame),
        /// or <c>null</c> when the arguments make a decode impossible (null data, a channel count outside 1..32).
        /// </returns>
        /// <remarks>
        /// The block layout is <c>36 * channels</c> bytes: a planar header followed by the data area.
        /// Header: every channel's int16 predictor at <c>blockBase + c * 2</c>, then every channel's step index
        /// at <c>blockBase + 2 * channels + c * 2</c>. Data area starts at <c>blockBase + 4 * channels</c> and
        /// interleaves two bytes per channel in each four-sample group: nibble <c>n</c> of channel <c>c</c> is
        /// carried by data byte <c>(n / 4) * 2 * channels + c * 2 + ((n % 4) / 2)</c>, low nibble first.
        /// Both halves match vgmstream's <c>decode_fsb_ima</c>. Every read is bounded by the actual array
        /// length, so a truncated final block cannot index past the end.
        /// With <paramref name="planar"/> each channel decodes its own run of mono blocks, so both the header and
        /// the data area of a block describe a single channel. Only whole blocks are decoded in that layout: bytes
        /// past the last complete block of a channel are ignored.
        /// </remarks>
        public static byte[] DecodeImaAdpcmToPcm16(byte[] imaData, int channels, int declaredSampleCount, bool planar = false)
        {
            if (imaData == null || channels < 1 || channels > IMA_MAX_CHANNELS || declaredSampleCount < 0)
            {
                return null;
            }

            int blockSize = GetImaBlockSize(channels);
            int fullBlocks = imaData.Length / blockSize;

            // A non-interleaved payload stores channel 0's whole block run first, then channel 1's, and so on, with
            // every block being a mono block: 4 header bytes plus 32 data bytes. The run length therefore follows the
            // mono block size rather than the interleaved one, exactly as the VAG and GC-ADPCM decoders derive their
            // planar stride. Only whole blocks are decoded in that layout, because a trailing partial block would
            // belong to the last channel's run alone.
            int planarBlockSize = GetImaBlockSize(1);
            int blocksPerChannel = planar ? imaData.Length / planarBlockSize / channels : fullBlocks;
            int partialFrames = planar ? 0 : CountPartialBlockFrames(imaData, blockSize, channels, fullBlocks);
            int blockStride = planar ? planarBlockSize : blockSize;

            long producedFrames = (long)(planar ? blocksPerChannel : fullBlocks) * IMA_FRAMES_PER_BLOCK + partialFrames;
            long outputFrames = Math.Min(declaredSampleCount, producedFrames);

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
            int totalBlocks = planar ? blocksPerChannel : fullBlocks + (partialFrames > 0 ? 1 : 0);
            int planarStride = blocksPerChannel * planarBlockSize;

            for (int block = 0; block < totalBlocks; block++)
            {
                int firstFrame = block * IMA_FRAMES_PER_BLOCK;
                if (firstFrame >= maxFrames)
                {
                    break;
                }

                DecodeImaBlock(imaData, block * blockStride, planar, planarStride, channels, firstFrame, maxFrames, pcm);
            }

            return pcm;
        }

        /// <summary>
        /// Counts the PCM frames a trailing partial block can still supply, using the channel that can
        /// supply the fewest frames so the interleaved output never exposes a frame one channel lacks.
        /// </summary>
        private static int CountPartialBlockFrames(byte[] imaData, int blockSize, int channels, int fullBlocks)
        {
            int remainder = imaData.Length - (fullBlocks * blockSize);
            if (remainder < 4 * channels)
            {
                return 0;
            }

            int minFrames = int.MaxValue;
            for (int channel = 0; channel < channels; channel++)
            {
                int availableNibbles = 0;
                for (int n = 0; n < IMA_NIBBLES_PER_BLOCK; n++)
                {
                    int byteIndex = 4 * channels + GetImaDataByteIndex(channels, channel, n);
                    if (byteIndex >= remainder)
                    {
                        break;
                    }
                    availableNibbles++;
                }

                int frames = 1 + availableNibbles; // predictor frame + the nibbles the bytes still hold
                if (frames < minFrames)
                {
                    minFrames = frames;
                }
            }

            return minFrames == int.MaxValue ? 0 : minFrames;
        }

        /// <summary>
        /// Returns the offset of the data byte that carries nibble <paramref name="nibbleIndex"/> for
        /// <paramref name="channel"/>, relative to the start of the block's data area.
        /// </summary>
        /// <remarks>
        /// The block interleaves two bytes per channel in each four-sample group, which is the layout the
        /// official FSB IMA decoder uses: group <c>g = nibbleIndex / 4</c> spans <c>2 * channels</c> bytes and
        /// channel <c>c</c> occupies its bytes <c>c * 2</c> and <c>c * 2 + 1</c> (low nibble first).
        /// </remarks>
        private static int GetImaDataByteIndex(int channels, int channel, int nibbleIndex)
        {
            int group = nibbleIndex >> 2;
            int withinGroup = (nibbleIndex & 3) >> 1;
            return (group * 2 * channels) + (channel * 2) + withinGroup;
        }

        /// <summary>
        /// Decodes one IMA ADPCM block (or the trailing partial block) into the interleaved output buffer.
        /// </summary>
        /// <param name="imaData">The payload the block belongs to.</param>
        /// <param name="blockBase">Byte offset of the block inside <paramref name="imaData"/>.</param>
        /// <param name="planar">Whether the payload stores one contiguous block run per channel.</param>
        /// <param name="planarStride">Distance between two channels' runs in the non-interleaved layout.</param>
        /// <param name="channels">Channel count of the sample.</param>
        /// <param name="firstFrame">First output frame the block fills.</param>
        /// <param name="maxFrames">Number of frames the output buffer holds.</param>
        /// <param name="pcm">The interleaved PCM16 output buffer.</param>
        /// <remarks>
        /// In the non-interleaved layout a block describes a single channel, so the header and data offsets are those
        /// of a mono block inside that channel's run; <paramref name="planarStride"/> only moves the run into place.
        /// </remarks>
        private static void DecodeImaBlock(byte[] imaData, int blockBase, bool planar, int planarStride, int channels,
            int firstFrame, int maxFrames, byte[] pcm)
        {
            for (int channel = 0; channel < channels; channel++)
            {
                int channelBase = planar ? channel * planarStride + blockBase : blockBase;
                int layoutChannels = planar ? 1 : channels;
                int layoutChannel = planar ? 0 : channel;
                int dataBase = channelBase + 4 * layoutChannels;

                // The header is planar, not one 4-byte slot per channel: every channel's int16 predictor comes
                // first, then every channel's step index. vgmstream's decode_fsb_ima reads it as
                // hist at 2*c and step at 2*c + 2*channels, and decoding Manhunt 2's 14-channel IMA with the
                // per-channel slot layout produced noise (RMS ~26,000, click ~7,600) where this layout yields
                // the real waveform (RMS ~1,081, click ~362).
                int predictorOffset = channelBase + layoutChannel * 2;
                int indexOffset = channelBase + layoutChannel * 2 + 2 * layoutChannels;
                if (indexOffset >= imaData.Length || predictorOffset + 1 >= imaData.Length)
                {
                    continue;
                }

                int predictor = (short)(imaData[predictorOffset] | (imaData[predictorOffset + 1] << 8));
                int stepIndex = imaData[indexOffset];
                if (stepIndex > IMA_MAX_STEP_INDEX)
                {
                    stepIndex = IMA_MAX_STEP_INDEX;
                }

                int frame = firstFrame;
                WriteInterleavedSample(pcm, frame, channel, channels, maxFrames, predictor);
                frame++;

                for (int n = 0; n < IMA_NIBBLES_PER_BLOCK; n++)
                {
                    int position = dataBase + GetImaDataByteIndex(layoutChannels, layoutChannel, n);
                    if (position >= imaData.Length)
                    {
                        break;
                    }

                    byte packed = imaData[position];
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
        private static int DecodeImaSample(int predictor, ref int stepIndex, int nibble)
        {
            int step = IMA_STEP_TABLE[stepIndex];

            int delta = step >> 3;
            if ((nibble & 1) != 0) delta += step >> 2;
            if ((nibble & 2) != 0) delta += step >> 1;
            if ((nibble & 4) != 0) delta += step;

            predictor = (nibble & 8) != 0 ? predictor - delta : predictor + delta;
            if (predictor > 32767) predictor = 32767;
            else if (predictor < -32768) predictor = -32768;

            stepIndex += IMA_INDEX_ADJUST[nibble & 0x07];
            if (stepIndex < 0) stepIndex = 0;
            else if (stepIndex > IMA_MAX_STEP_INDEX) stepIndex = IMA_MAX_STEP_INDEX;

            return predictor;
        }

        /// <summary>
        /// Writes one PCM16 sample into the interleaved output buffer, skipping frames beyond the buffer.
        /// </summary>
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
