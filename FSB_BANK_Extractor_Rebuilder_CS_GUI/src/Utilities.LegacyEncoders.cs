/**
 * @file Utilities.LegacyEncoders.cs
 * @brief Partial of the Utilities helper class: encoders that produce payloads for legacy FSB1/2/3/4 codecs.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. A legacy container must keep the codec each sample was stored with,
 * because the FMOD runtime the game shipped with can only decode the formats that existed when the bank was built.
 * The encoders here therefore produce payloads in the sample's own codec, using only managed code plus the native
 * libraries the application already ships (libcelt for CELT, TwoLAME for MP2, libmp3lame for MP3 and
 * libvorbis/libogg for Ogg Vorbis).
 *
 * Every encoder writes blocks in the exact layout the corresponding decoder expects, so an encoded payload can be
 * spliced into the original container without touching anything else.
 *
 * The IMA, VAG and GC-ADPCM frame layouts written here were checked against vgmstream's corresponding
 * decoders (r2168). That is a format and behaviour reference for an implementation written here, not copied
 * source. vgmstream is ISC licensed (LICENSES\VGMSTREAM_LICENSE.txt). libcelt is covered by
 * LICENSES\LIBCELT-0061_LICENSE.txt and LICENSES\LIBCELT-0110_LICENSE.txt; TwoLAME is LGPL-2.1-or-later
 * (LICENSES\TWOLAME_LICENSE.txt).
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API, libcelt, TwoLAME, libmp3lame, libvorbis, libogg
 *  - Last Update: 2026-12-15
 */

using System;
using System.Collections.Generic;
using System.IO;
using FMOD;
using System.Runtime.InteropServices;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region Legacy Payload Encoders

        #region Encoder Constants, Tables & Result Types
        /// <summary>
        /// Mode flag FSB3/FSB4 use for Ogg Vorbis and CELT payloads.
        /// </summary>
        private const uint LegacyFlagCelt = 0x08000000;

        /// <summary>
        /// Result of one legacy payload encoding.
        /// </summary>
        public struct LegacyEncodedPayload
        {
            /// <summary>Encoded bytes to splice into the container.</summary>
            public byte[] Payload;

            /// <summary>Sample count the payload decodes to, written to the sample header.</summary>
            public uint SampleCount;
        }

        /// <summary>
        /// IMA ADPCM step table used by the encoders here; the decoder has its own
        /// IMA_STEP_TABLE in Utilities.Ima.cs.
        /// </summary>
        private static readonly int[] ImaStepTable =
        {
            7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88,
            97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658,
            724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660,
            4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818,
            18500, 20350, 22385, 24623, 27086, 29794, 32767
        };

        /// <summary>
        /// Step index adjustment table used by the IMA ADPCM encoders; it is indexed by the whole nibble,
        /// unlike the decoder's eight-entry IMA_INDEX_ADJUST in Utilities.Ima.cs.
        /// </summary>
        private static readonly int[] ImaIndexTable = { -1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8 };

        /// <summary>
        /// PlayStation ADPCM predictor coefficients, matching the decoder's table.
        /// </summary>
        private static readonly double[,] VagCoefficients =
        {
            { 0.0, 0.0 }, { 60.0 / 64.0, 0.0 }, { 115.0 / 64.0, -52.0 / 64.0 },
            { 98.0 / 64.0, -55.0 / 64.0 }, { 122.0 / 64.0, -60.0 / 64.0 }
        };

        #endregion
        #region Encoder Capability Checks
        /// <summary>
        /// Reports whether the current build can encode a payload for the given sub-sound.
        /// </summary>
        /// <param name="info">Sub-sound to replace.</param>
        /// <param name="reason">Explanation when the codec cannot be encoded.</param>
        /// <returns><c>true</c> when <see cref="TryEncodeLegacyPayload"/> can produce a payload.</returns>
        public static bool CanEncodeLegacyPayload(AudioInfo info, out string reason)
        {
            reason = null;

            // XMA and ATRAC9 have no public encoder, so a legacy rebuild cannot keep their codec.
            if (info.Type == FMOD.SOUND_TYPE.XMA || info.Type == FMOD.SOUND_TYPE.AT9)
            {
                reason = "No encoder: " + info.Type + " is decode-only.";
                return false;
            }

            // The raw sample-mode flags are only meaningful for a legacy FSB3/4 container, which is the only parser
            // that stores a raw mode word. An FSB5 sample carries an FMOD MODE value whose bits collide with these
            // flags (MODE.IGNORETAGS == FsbModeFlags.GcAdpcm, MODE.CREATECOMPRESSEDSAMPLE == FsbModeFlags.Mpeg), so
            // every test below is gated on this.
            uint sampleMode = info.ModeIsFsbSample ? (uint)info.Mode : 0u;

            if ((sampleMode & (uint)FsbModeFlags.Mpeg) != 0 || info.Type == FMOD.SOUND_TYPE.MPEG)
            {
                // The encoding step picks the library from the stream's MPEG layer, so the capability check has to
                // follow the same split. Requiring TwoLAME for a Layer III sample (or LAME for Layer II) reported a
                // missing encoder for content the bundled libraries could actually produce.
                int mpegLayer = DetectMpegLayer(info);
                if (mpegLayer == 1)
                {
                    if (!IsMp3EncoderAvailable())
                    {
                        reason = Utilities.DescribeUnavailableEncoder(
                            "The MP3 encoder (LAME) was not found. Check runtime\\mp3\\" + NativeFmod.ArchFolderName + "\\libmp3lame.dll.",
                            "The MP3 encoder (LAME)",
                            LastLameBitnessProblem);
                        return false;
                    }

                    // LAME produces the standard MPEG Layer III rates: 8, 11.025, 12, 16, 22.05, 24, 32, 44.1 and 48 kHz.
                    if (info.Frequency != 8000 && info.Frequency != 11025 && info.Frequency != 12000
                        && info.Frequency != 16000 && info.Frequency != 22050 && info.Frequency != 24000
                        && info.Frequency != 32000 && info.Frequency != 44100 && info.Frequency != 48000)
                    {
                        reason = "The sample rate cannot be encoded as MP3 (" + info.Frequency + " Hz).";
                        return false;
                    }

                    return true;
                }

                if (!IsTwoLameAvailable())
                {
                    reason = "The MP2 encoder (TwoLAME) was not found. Check runtime\\mp2\\" + NativeFmod.ArchFolderName + "\\twolame.dll.";
                    return false;
                }

                // The encoder only produces the MPEG frame rates, so a sample at any other rate cannot be re-encoded
                // even though the library is present. Without this the check promised a payload that the encoder then
                // refused to produce, and the failure surfaced as a generic encode error instead of a clear reason.
                if (info.Frequency != 16000 && info.Frequency != 22050 && info.Frequency != 24000
                    && info.Frequency != 32000 && info.Frequency != 44100 && info.Frequency != 48000)
                {
                    reason = "The sample rate cannot be encoded as MP2 (" + info.Frequency + " Hz).";
                    return false;
                }

                return true;
            }

            if ((sampleMode & (uint)FsbModeFlags.GcAdpcm) != 0)
            {
                if (info.DspCoefficients == null || info.DspCoefficients.Length < info.Channels * DSP_COEFS_PER_CHANNEL)
                {
                    reason = "The GC-ADPCM coefficient table is missing, so it cannot be encoded.";
                    return false;
                }

                return true;
            }

            if ((sampleMode & (uint)FsbModeFlags.Vag) != 0)
            {
                return true;
            }

            if ((sampleMode & (uint)FsbModeFlags.ImaAdpcm) != 0)
            {
                return true;
            }

            if ((sampleMode & LegacyFlagCelt) != 0)
            {
                // FSB3/4 use the same mode bit for Ogg Vorbis and CELT; only CELT records a libcelt revision.
                if (info.CeltLibVersion == 0)
                {
                    if (!IsVorbisEncoderAvailable())
                    {
                        reason = Utilities.DescribeUnavailableEncoder(
                            "The Ogg Vorbis encoder (libvorbis/libogg) was not found. Check the vorbis\\" + NativeFmod.ArchFolderName + " folder.",
                            "The Ogg Vorbis encoder (libvorbis/libogg)",
                            LastVorbisBitnessProblem);
                        return false;
                    }

                    return true;
                }

                if (!IsCeltEncoderAvailable(info.CeltLibVersion))
                {
                    reason = Utilities.DescribeUnavailableEncoder(
                        "The libcelt encoder was not found. Check the celt\\" + NativeFmod.ArchFolderName + " folder.",
                        "The libcelt encoder",
                        LastCeltLoadProblem);
                    return false;
                }

                return true;
            }

            if (info.Format == FMOD.SOUND_FORMAT.PCM16 || info.Format == FMOD.SOUND_FORMAT.PCM8
                || info.Format == FMOD.SOUND_FORMAT.PCM24 || info.Format == FMOD.SOUND_FORMAT.PCM32
                || info.Format == FMOD.SOUND_FORMAT.PCMFLOAT)
            {
                return true;
            }

            reason = "There is no legacy encoder for this codec (" + info.Format + ").";
            return false;
        }

        #endregion
        #region Planar Layout Sizing
        /// <summary>
        /// Returns the number of payload bytes one block occupies for a single channel of the sample's codec.
        /// </summary>
        /// <param name="info">The sub-sound whose payload layout decides the block size.</param>
        /// <returns>The per-channel block size in bytes, or <c>0</c> for a codec that has no planar block layout.</returns>
        /// <remarks>
        /// The value matches what the decoders use to derive their channel stride: 36 bytes for FSB IMA (4 header plus
        /// 32 data), 16 for VAG and 8 for a GC-ADPCM frame.
        /// </remarks>
        private static int GetPlanarBlockBytes(AudioInfo info)
        {
            uint sampleMode = info.ModeIsFsbSample ? (uint)info.Mode : 0u;

            if (info.Format == FMOD.SOUND_FORMAT.PCM8
                || info.Format == FMOD.SOUND_FORMAT.PCM16
                || info.Format == FMOD.SOUND_FORMAT.PCM24
                || info.Format == FMOD.SOUND_FORMAT.PCM32
                || info.Format == FMOD.SOUND_FORMAT.PCMFLOAT)
            {
                return 0;
            }

            if ((sampleMode & (uint)FsbModeFlags.ImaAdpcm) != 0)
            {
                return IMA_HEADER_BYTES_PER_CHANNEL + IMA_DATA_BYTES_PER_BLOCK;
            }

            if ((sampleMode & (uint)FsbModeFlags.Vag) != 0)
            {
                return VAG_BLOCK_SIZE;
            }

            if ((sampleMode & (uint)FsbModeFlags.GcAdpcm) != 0)
            {
                return DSP_FRAME_SIZE;
            }

            return 0;
        }

        /// <summary>
        /// Returns how many blocks one channel of a non-interleaved replacement occupies.
        /// </summary>
        /// <param name="info">The sub-sound being rebuilt.</param>
        /// <param name="frames">Frames per channel in the replacement audio.</param>
        /// <returns>The block count the payload will be written with.</returns>
        /// <remarks>
        /// Mirrors the block rounding of the encoders themselves: a partial trailing block is still a whole block in
        /// the payload, so the count has to include it or the comparison against the container's blocks is off by one.
        /// </remarks>
        private static long GetPlanarReplacementBlocks(AudioInfo info, int frames)
        {
            uint sampleMode = info.ModeIsFsbSample ? (uint)info.Mode : 0u;

            if ((sampleMode & (uint)FsbModeFlags.ImaAdpcm) != 0)
            {
                return (frames + IMA_FRAMES_PER_BLOCK - 1) / IMA_FRAMES_PER_BLOCK;
            }

            if ((sampleMode & (uint)FsbModeFlags.Vag) != 0)
            {
                return (frames + VAG_SAMPLES_PER_BLOCK - 1) / VAG_SAMPLES_PER_BLOCK;
            }

            if ((sampleMode & (uint)FsbModeFlags.GcAdpcm) != 0)
            {
                return (frames + DSP_SAMPLES_PER_FRAME - 1) / DSP_SAMPLES_PER_FRAME;
            }

            return 0;
        }

        #endregion
        #region Payload Encoding Dispatch
        /// <summary>
        /// Encodes interleaved PCM16 audio into the payload layout of the sub-sound's own codec.
        /// </summary>
        /// <param name="info">Sub-sound being replaced; supplies the codec, rate, channel count and tables.</param>
        /// <param name="pcm">Interleaved PCM16 samples of the replacement audio.</param>
        /// <param name="channels">Channel count of <paramref name="pcm"/>.</param>
        /// <param name="sampleRate">Sample rate of <paramref name="pcm"/>.</param>
        /// <param name="maxBytes">Largest payload the container can take.</param>
        /// <param name="encoded">Receives the payload and its decoded sample count.</param>
        /// <param name="reason">Failure description when the method returns <c>false</c>.</param>
        /// <returns><c>true</c> when a payload that fits was produced.</returns>
        public static bool TryEncodeLegacyPayload(AudioInfo info, short[] pcm, int channels, int sampleRate,
            int maxBytes, out LegacyEncodedPayload encoded, out string reason)
        {
            encoded = new LegacyEncodedPayload();
            reason = null;

            if (pcm == null || pcm.Length == 0 || channels < 1)
            {
                reason = "The replacement audio is empty or its channel count is out of range.";
                return false;
            }

            if (info.Channels != channels)
            {
                reason = string.Format("The channel count differs from the original (original {0}, replacement {1}).", info.Channels, channels);
                return false;
            }

            if (info.Type == FMOD.SOUND_TYPE.XMA || info.Type == FMOD.SOUND_TYPE.AT9)
            {
                reason = "No encoder: " + info.Type + " is decode-only.";
                return false;
            }

            bool planar = info.NonInterleaved;
            byte[] payload;
            uint sampleCount;

            // A non-interleaved payload has no per-channel block count field: every reader derives the channel stride
            // from the payload length the container declares. The splice pads the new payload back to that declared
            // length, so a replacement that encodes to a different number of blocks leaves the encoder writing one
            // stride while the decoder reads another, and every channel after the first lands on the wrong bytes
            // (measured: VAG channel 1 RMS 256 against an expected 5660). Such a replacement is refused instead of
            // being written as a corrupt bank.
            if (planar && info.Channels > 1 && info.DataLength > 0)
            {
                int blockBytes = GetPlanarBlockBytes(info);
                if (blockBytes > 0)
                {
                    long originalBlocks = info.DataLength / ((long)blockBytes * info.Channels);
                    long replacementBlocks = GetPlanarReplacementBlocks(info, pcm.Length / channels);
                    if (originalBlocks > 0 && replacementBlocks != originalBlocks)
                    {
                        reason = string.Format(
                            "A non-interleaved (planar) {0} sample can only be rebuilt with audio of the same length: the container holds {1} blocks per channel and the replacement encodes to {2}.",
                            info.Type, originalBlocks, replacementBlocks);
                        return false;
                    }
                }
            }

            // Same gating as CanEncodeLegacyPayload: these mode bits only mean a codec in a legacy container mode word,
            // and collide with FMOD MODE bits otherwise.
            uint payloadSampleMode = info.ModeIsFsbSample ? (uint)info.Mode : 0u;

            if (info.Format == FMOD.SOUND_FORMAT.PCM16)
            {
                int frames = pcm.Length / channels;
                payload = new byte[pcm.Length * 2];
                if (planar && channels > 1)
                {
                    for (int channel = 0; channel < channels; channel++)
                    {
                        for (int frame = 0; frame < frames; frame++)
                        {
                            int destination = (channel * frames + frame) * 2;
                            payload[destination] = (byte)(pcm[frame * channels + channel] & 0xFF);
                            payload[destination + 1] = (byte)((pcm[frame * channels + channel] >> 8) & 0xFF);
                        }
                    }
                }
                else
                {
                    Buffer.BlockCopy(pcm, 0, payload, 0, payload.Length);
                }

                sampleCount = (uint)frames;
            }
            else if (info.Format == FMOD.SOUND_FORMAT.PCM8)
            {
                payload = EncodeRawPcm(pcm, channels, planar, 1, (sample, output, offset) =>
                {
                    output[offset] = info.Pcm8Unsigned
                        ? (byte)((sample >> 8) + 128)
                        : (byte)(sample >> 8);
                });
                sampleCount = (uint)(pcm.Length / channels);
            }
            else if (info.Format == FMOD.SOUND_FORMAT.PCM24)
            {
                payload = EncodeRawPcm(pcm, channels, planar, 3, (sample, output, offset) =>
                {
                    output[offset] = 0;
                    output[offset + 1] = (byte)(sample & 0xFF);
                    output[offset + 2] = (byte)((sample >> 8) & 0xFF);
                });
                sampleCount = (uint)(pcm.Length / channels);
            }
            else if (info.Format == FMOD.SOUND_FORMAT.PCM32)
            {
                payload = EncodeRawPcm(pcm, channels, planar, 4, (sample, output, offset) =>
                {
                    output[offset] = 0;
                    output[offset + 1] = 0;
                    output[offset + 2] = (byte)(sample & 0xFF);
                    output[offset + 3] = (byte)((sample >> 8) & 0xFF);
                });
                sampleCount = (uint)(pcm.Length / channels);
            }
            else if (info.Format == FMOD.SOUND_FORMAT.PCMFLOAT)
            {
                payload = EncodeRawPcm(pcm, channels, planar, 4, (sample, output, offset) =>
                {
                    float value = sample / 32768f;
                    byte[] bytes = BitConverter.GetBytes(value);
                    output[offset] = bytes[0];
                    output[offset + 1] = bytes[1];
                    output[offset + 2] = bytes[2];
                    output[offset + 3] = bytes[3];
                });
                sampleCount = (uint)(pcm.Length / channels);
            }
            else if ((payloadSampleMode & (uint)FsbModeFlags.ImaAdpcm) != 0)
            {
                // Up to two channels without the multichannel flag or a non-interleaved layout use the Xbox IMA
                // frame layout; every other IMA sample takes the interleaved-header FSB layout the managed decoder
                // already covers.
                payload = UsesFsbImaLayout(info)
                    ? EncodeImaAdpcm(pcm, channels, planar, ReadOriginalImaPayload(info))
                    : EncodeXboxIma(pcm, channels, ReadOriginalImaPayload(info));
                sampleCount = (uint)(pcm.Length / channels);
            }
            else if ((payloadSampleMode & (uint)FsbModeFlags.Vag) != 0)
            {
                payload = EncodeVag(pcm, channels, planar);
                sampleCount = (uint)(pcm.Length / channels);
            }
            else if ((payloadSampleMode & (uint)FsbModeFlags.GcAdpcm) != 0)
            {
                payload = EncodeGcAdpcm(info, pcm, channels, planar);
                sampleCount = (uint)(pcm.Length / channels);
            }
            else if ((payloadSampleMode & LegacyFlagCelt) != 0)
            {
                if (channels > 2)
                {
                    reason = "CELT/Ogg Vorbis supports 1 to 2 channels only.";
                    return false;
                }

                bool encodedOk = info.CeltLibVersion == 0
                    ? TryEncodeOggVorbis(pcm, channels, sampleRate, maxBytes, out payload, out sampleCount, out reason)
                    : TryEncodeCelt(info, pcm, channels, sampleRate, out payload, out sampleCount, out reason);
                if (!encodedOk)
                {
                    return false;
                }
            }
            else if (info.Type == FMOD.SOUND_TYPE.MPEG)
            {
                if (channels > 2)
                {
                    bool mpegOk = TryEncodeMultichannelMpeg(info, pcm, channels, sampleRate, maxBytes,
                        out payload, out sampleCount, out reason);
                    if (!mpegOk)
                    {
                        return false;
                    }
                }
                else
                {
                    bool mpegOk = DetectMpegLayer(info) == 1
                        ? TryEncodeMp3(pcm, channels, sampleRate, maxBytes, out payload, out sampleCount, out reason)
                        : TryEncodeMp2(pcm, channels, sampleRate, info.LengthPcm, maxBytes, out payload, out sampleCount, out reason);
                    if (!mpegOk)
                    {
                        return false;
                    }
                }
            }
            else
            {
                reason = "There is no legacy encoder for this codec (" + info.Format + ").";
                return false;
            }

            if (payload.Length > maxBytes)
            {
                reason = string.Format("The encoded result is larger than the original ({0} > {1} bytes).", payload.Length, maxBytes);
                return false;
            }

            encoded.Payload = payload;
            encoded.SampleCount = sampleCount;
            return true;
        }

        #endregion
        #region IMA ADPCM Encoder
        /// <summary>
        /// Encodes interleaved PCM16 audio as IMA ADPCM, 36-byte blocks of 64 samples per channel, supporting either
        /// interleaved or planar block layout according to <paramref name="planar"/>.
        /// </summary>
        /// <param name="pcm">Interleaved PCM16 samples.</param>
        /// <param name="channels">Channel count; more than two channels take the
        /// interleaved-header FSB layout.</param>
        /// <param name="planar">Whether to write planar channel blocks (<c>true</c>) or interleaved blocks (<c>false</c>).</param>
        /// <param name="originalPayload">Optional original encoded payload used to preserve trailing nibbles and step indices for byte-exact re-encoding.</param>
        /// <returns>The encoded payload.</returns>
        private static byte[] EncodeImaAdpcm(short[] pcm, int channels, bool planar, byte[] originalPayload)
        {
            // One block occupies the per-channel header area plus the per-channel data area, i.e. 36 bytes.
            const int blockBytes = IMA_HEADER_BYTES_PER_CHANNEL + IMA_DATA_BYTES_PER_BLOCK;
            int frames = pcm.Length / channels;
            int blocks = (frames + IMA_FRAMES_PER_BLOCK - 1) / IMA_FRAMES_PER_BLOCK;
            byte[] output = new byte[blocks * blockBytes * channels];

            int[] predictors = new int[channels];
            int[] stepIndexes = new int[channels];

            for (int block = 0; block < blocks; block++)
            {
                int start = block * IMA_FRAMES_PER_BLOCK;

                // Slots the encoder does not write (the unused trailing nibble of each channel) keep the source
                // value, which is what makes re-encoding byte-identical to the original payload. The copy runs once
                // per block, before any channel is encoded: it covers whole 36-byte zones, so performing it inside
                // the channel loop overwrote the bytes already encoded for the channels before it.
                if (originalPayload != null)
                {
                    int copyCount = planar ? channels : 1;
                    int copyLength = planar ? blockBytes : blockBytes * channels;
                    for (int copyIndex = 0; copyIndex < copyCount; copyIndex++)
                    {
                        int copyBase = planar ? copyIndex * (blocks * blockBytes) + block * blockBytes : block * blockBytes * channels;
                        for (int k = 0; k < copyLength; k++)
                        {
                            int sourceIndex = copyBase + k;
                            if (sourceIndex < originalPayload.Length && copyBase + k < output.Length)
                            {
                                output[copyBase + k] = originalPayload[sourceIndex];
                            }
                        }
                    }
                }

                for (int channel = 0; channel < channels; channel++)
                {
                    int blockBase = planar ? channel * (blocks * blockBytes) + block * blockBytes : block * blockBytes * channels;
                    // The interleaved (multi-channel) form keeps the same planar header as the planar form:
                    // every channel's predictor first, then every channel's step index. The decoder reads it that
                    // way (see Utilities.Ima.DecodeImaBlock), so an encoder that wrote one 4-byte slot per channel
                    // produced a stream no decoder could read back.
                    int predictorOffset = planar ? blockBase : blockBase + channel * 2;
                    int headerIndexOffset = planar ? blockBase + 2 : blockBase + channel * 2 + 2 * channels;
                    int dataBase = blockBase + (planar ? IMA_HEADER_BYTES_PER_CHANNEL : IMA_HEADER_BYTES_PER_CHANNEL * channels);

                    // The header holds each channel's first sample and the data area holds the following 63 deltas
                    // per channel in four-nibble groups, which is the layout the decoder (and FMOD) expects.
                    if (start < frames)
                    {
                        predictors[channel] = pcm[start * channels + channel];
                    }

                    if (originalPayload != null && headerIndexOffset < originalPayload.Length)
                    {
                        int originalSeed = originalPayload[headerIndexOffset];
                        stepIndexes[channel] = originalSeed > IMA_MAX_STEP_INDEX ? IMA_MAX_STEP_INDEX : originalSeed;
                    }

                    int predictor = predictors[channel];
                    int stepIndex = stepIndexes[channel];

                    output[predictorOffset] = (byte)(predictor & 0xFF);
                    output[predictorOffset + 1] = (byte)((predictor >> 8) & 0xFF);
                    output[headerIndexOffset] = (byte)stepIndex;

                    for (int i = 0; i < IMA_FRAMES_PER_BLOCK - 1; i++)
                    {
                        int frame = start + 1 + i;
                        int target = frame < frames ? pcm[frame * channels + channel] : 0;
                        int step = ImaStepTable[stepIndex];

                        int packedOffset = planar
                            ? dataBase + (i >> 1)
                            : dataBase + ((i >> 2) * 2 * channels) + channel * 2 + ((i & 3) >> 1);

                        int originalNibble = -1;
                        int originalPackedOffset = packedOffset;
                        if (originalPayload != null && originalPackedOffset < originalPayload.Length)
                        {
                            byte originalPacked = originalPayload[originalPackedOffset];
                            originalNibble = (i & 1) == 0 ? (originalPacked & 0x0F) : (originalPacked >> 4);
                        }

                        int bestNibble = 0;
                        int bestSample = predictor;
                        int bestError = int.MaxValue;

                        // Re-encoding the sample's own audio keeps the original nibble whenever it reproduces the
                        // target, which makes the stream byte-identical instead of re-picking a tie-broken nibble.
                        if (originalNibble >= 0)
                        {
                            int delta = step >> 3;
                            if ((originalNibble & 4) != 0) delta += step;
                            if ((originalNibble & 2) != 0) delta += step >> 1;
                            if ((originalNibble & 1) != 0) delta += step >> 2;
                            int reconstructed = (originalNibble & 8) != 0 ? predictor - delta : predictor + delta;
                            if (reconstructed > short.MaxValue) reconstructed = short.MaxValue;
                            if (reconstructed < short.MinValue) reconstructed = short.MinValue;
                            if (reconstructed == target)
                            {
                                bestNibble = originalNibble;
                                bestSample = reconstructed;
                                bestError = 0;
                            }
                        }

                        for (int nibble = 0; nibble < 16 && bestError != 0; nibble++)
                        {
                            int delta = step >> 3;
                            if ((nibble & 4) != 0) delta += step;
                            if ((nibble & 2) != 0) delta += step >> 1;
                            if ((nibble & 1) != 0) delta += step >> 2;
                            int reconstructed = (nibble & 8) != 0 ? predictor - delta : predictor + delta;
                            if (reconstructed > short.MaxValue) reconstructed = short.MaxValue;
                            if (reconstructed < short.MinValue) reconstructed = short.MinValue;

                            int error = Math.Abs(target - reconstructed);
                            if (error < bestError)
                            {
                                bestError = error;
                                bestNibble = nibble;
                                bestSample = reconstructed;
                            }
                        }

                        predictor = bestSample;
                        stepIndex += ImaIndexTable[bestNibble];
                        if (stepIndex < 0) stepIndex = 0;
                        if (stepIndex > IMA_MAX_STEP_INDEX) stepIndex = IMA_MAX_STEP_INDEX;

                        if ((i & 1) == 0)
                        {
                            // Keep the high nibble the block pre-copy already stored: the decoder ignores the
                            // unused trailing nibble, but clearing it would break byte-identical re-encodes.
                            output[packedOffset] = (byte)((output[packedOffset] & 0xF0) | (bestNibble & 0x0F));
                        }
                        else
                        {
                            // Both nibbles of this byte are written by the encoder, so the stale value the block
                            // pre-copy left here must be cleared. OR-ing the new nibble in kept whichever bits the
                            // original payload happened to have, which corrupted every other sample of a
                            // replacement that was not the sample's own audio.
                            output[packedOffset] = (byte)((output[packedOffset] & 0x0F) | (bestNibble << 4));
                        }
                    }

                    predictors[channel] = predictor;
                    stepIndexes[channel] = stepIndex;
                }
            }

            return output;
        }

        #endregion
        #region Original IMA Payload Reading
        /// <summary>
        /// Reads the original IMA payload of a sample so its per-block step seeds can be reused.
        /// </summary>
        /// <param name="info">Sub-sound whose payload is read.</param>
        /// <returns>The original payload, or <c>null</c> when it cannot be read.</returns>
        private static byte[] ReadOriginalImaPayload(AudioInfo info)
        {
            try
            {
                int length = (int)info.DataLength;
                long position = (long)info.FileOffset + info.DataOffset;
                if (length <= 0 || position < 0)
                {
                    return null;
                }

                using (var stream = new FileStream(info.SourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (position + length > stream.Length)
                    {
                        return null;
                    }

                    byte[] buffer = new byte[length];
                    stream.Seek(position, SeekOrigin.Begin);
                    int read = 0;
                    while (read < buffer.Length)
                    {
                        int chunk = stream.Read(buffer, read, buffer.Length - read);
                        if (chunk <= 0)
                        {
                            break;
                        }

                        read += chunk;
                    }

                    return read == buffer.Length ? buffer : null;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        #endregion
        #region VAG ADPCM Encoder
        /// <summary>
        /// Encodes interleaved PCM16 audio as PlayStation ADPCM, 16-byte blocks of 28 samples per channel, supporting
        /// either interleaved or planar block layout according to <paramref name="planar"/>.
        /// </summary>
        /// <param name="pcm">Interleaved PCM16 samples.</param>
        /// <param name="channels">Channel count (1 or 2).</param>
        /// <param name="planar">Whether to write planar channel blocks (<c>true</c>) or interleaved blocks (<c>false</c>).</param>
        /// <returns>The encoded payload.</returns>
        private static byte[] EncodeVag(short[] pcm, int channels, bool planar)
        {
            int frames = pcm.Length / channels;
            int blocks = (frames + VAG_SAMPLES_PER_BLOCK - 1) / VAG_SAMPLES_PER_BLOCK;
            byte[] output = new byte[blocks * VAG_BLOCK_SIZE * channels];
            int[] nibbles = new int[VAG_SAMPLES_PER_BLOCK];
            int[] bestNibbles = new int[VAG_SAMPLES_PER_BLOCK];

            for (int channel = 0; channel < channels; channel++)
            {
                double history1 = 0;
                double history2 = 0;
                int outPos = planar ? channel * (blocks * VAG_BLOCK_SIZE) : channel * VAG_BLOCK_SIZE;

                for (int block = 0; block < blocks; block++)
                {
                    int start = block * VAG_SAMPLES_PER_BLOCK;
                    int bestPredictor = 0;
                    int bestShift = 0;
                    long bestError = long.MaxValue;

                    for (int predictor = 0; predictor <= 1; predictor++)
                    {
                        double c1 = VagCoefficients[predictor, 0];
                        double c2 = VagCoefficients[predictor, 1];

                        for (int shift = 0; shift <= VAG_MAX_SHIFT; shift++)
                        {
                            // The decoder builds the sample in a 20-bit domain: (nibble << (20 - shift) + pred * 256)
                            // then shifts back down by 8. The step seen by the quantiser is 2^(12 - shift).
                            int stepShift = VAG_MAX_SHIFT - shift;
                            int sampleShift = 20 - shift;
                            double h1 = history1;
                            double h2 = history2;
                            long error = 0;

                            for (int i = 0; i < VAG_SAMPLES_PER_BLOCK; i++)
                            {
                                int frame = start + i;
                                int target = frame < frames ? pcm[frame * channels + channel] : 0;
                                double predicted = c1 * h1 + c2 * h2;
                                int nibble = QuantiseVagNibble((target - predicted) / (1 << stepShift));

                                int reconstructed = ((nibble << sampleShift) + SafeDoubleToInt(predicted * 256.0)) >> 8;

                                // The reconstruction is the next step's predictor input, so it has to stay inside the
                                // 16-bit range the decoder produces. Unbounded it grew with every block, and the next
                                // quantisation then worked from a prediction no decoder can reproduce.
                                int audible = ClampToInt16(reconstructed);

                                long vagDiff = (long)target - audible;
                                error += vagDiff * vagDiff;
                                nibbles[i] = nibble & 0x0F;
                                h2 = h1;
                                h1 = audible;
                            }

                            if (error < bestError)
                            {
                                bestError = error;
                                bestPredictor = predictor;
                                bestShift = shift;
                                Array.Copy(nibbles, bestNibbles, nibbles.Length);
                            }
                        }
                    }

                    double outH1 = history1;
                    double outH2 = history2;
                    double oc1 = VagCoefficients[bestPredictor, 0];
                    double oc2 = VagCoefficients[bestPredictor, 1];
                    int outSampleShift = 20 - bestShift;

                    output[outPos] = (byte)((bestPredictor << 4) | bestShift);

                    // Every block written here carries audio, including the last one. The end-marker flag makes a
                    // decoder treat the block as silence, so it must not be set here: the container's compressed
                    // length already delimits the payload.
                    output[outPos + 1] = 0x00;

                    for (int i = 0; i < VAG_SAMPLES_PER_BLOCK; i++)
                    {
                        int nibble = bestNibbles[i];
                        if ((i & 1) == 0)
                        {
                            output[outPos + 2 + i / 2] = (byte)nibble;
                        }
                        else
                        {
                            output[outPos + 2 + i / 2] |= (byte)(nibble << 4);
                        }

                        int signed = nibble >= 8 ? nibble - 16 : nibble;
                        int reconstructed = ((signed << outSampleShift)
                            + SafeDoubleToInt((oc1 * outH1 + oc2 * outH2) * 256.0)) >> 8;
                        outH2 = outH1;
                        outH1 = ClampToInt16(reconstructed);
                    }

                    history1 = outH1;
                    history2 = outH2;
                    outPos += planar ? VAG_BLOCK_SIZE : VAG_BLOCK_SIZE * channels;
                }
            }

            return output;
        }

        #endregion
        #region VAG Quantisation & Numeric Helpers
        /// <summary>
        /// Quantises a VAG predictor residual to the 4-bit nibble range.
        /// </summary>
        /// <param name="residual">Residual divided by the block's step size.</param>
        /// <returns>The nibble (-8..7) to write.</returns>
        /// <remarks>
        /// This is the rounding and clamping the encoder always used, but performed on the double itself instead of
        /// after an unchecked narrowing cast: a cast of an out-of-range (or NaN) double yields an unspecified value,
        /// which used to turn a large positive residual into the most negative nibble.
        /// </remarks>
        private static int QuantiseVagNibble(double residual)
        {
            double rounded = Math.Round(residual);
            if (double.IsNaN(rounded))
            {
                return 0;
            }

            if (rounded > 7.0)
            {
                return 7;
            }

            if (rounded < -8.0)
            {
                return -8;
            }

            return (int)rounded;
        }

        /// <summary>
        /// Converts a double to <see cref="int"/>, truncating like a narrowing cast but clamping out-of-range and NaN
        /// input instead of relying on the undefined result of the cast.
        /// </summary>
        /// <param name="value">Value to convert.</param>
        /// <returns>The truncated value, saturated to the <see cref="int"/> range.</returns>
        private static int SafeDoubleToInt(double value)
        {
            if (double.IsNaN(value))
            {
                return 0;
            }

            if (value >= int.MaxValue)
            {
                return int.MaxValue;
            }

            if (value <= int.MinValue)
            {
                return int.MinValue;
            }

            return (int)value;
        }

        /// <summary>
        /// Clamps a value to the 16-bit PCM range the VAG decoder reconstructs into.
        /// </summary>
        /// <param name="value">Reconstructed sample.</param>
        /// <returns>The value clamped to <see cref="short"/>'s range.</returns>
        private static int ClampToInt16(int value)
        {
            if (value > short.MaxValue)
            {
                return short.MaxValue;
            }

            if (value < short.MinValue)
            {
                return short.MinValue;
            }

            return value;
        }

        #endregion
        #region GC-ADPCM Encoder
        /// <summary>
        /// Encodes interleaved PCM16 audio as GameCube DSP-ADPCM using the coefficient table of the original sample.
        /// </summary>
        /// <param name="info">Sub-sound being replaced; supplies the coefficient table.</param>
        /// <param name="pcm">Interleaved PCM16 samples.</param>
        /// <param name="channels">Channel count (1 or 2).</param>
        /// <param name="planar">Whether to write planar channel blocks (<c>true</c>) or interleaved blocks (<c>false</c>).</param>
        /// <returns>The encoded payload.</returns>
        private static byte[] EncodeGcAdpcm(AudioInfo info, short[] pcm, int channels, bool planar)
        {
            int frames = pcm.Length / channels;
            int frameCount = (frames + DSP_SAMPLES_PER_FRAME - 1) / DSP_SAMPLES_PER_FRAME;
            byte[] output = new byte[frameCount * DSP_FRAME_SIZE * channels];
            int[] nibbles = new int[DSP_SAMPLES_PER_FRAME];
            int[] bestNibbles = new int[DSP_SAMPLES_PER_FRAME];

            for (int channel = 0; channel < channels; channel++)
            {
                int history1 = 0;
                int history2 = 0;
                int coefBase = channel * DSP_COEFS_PER_CHANNEL;

                for (int frame = 0; frame < frameCount; frame++)
                {
                    int start = frame * DSP_SAMPLES_PER_FRAME;
                    long bestError = long.MaxValue;
                    int bestCoef = 0;
                    int bestScale = 0;
                    int bestH1 = history1;
                    int bestH2 = history2;

                    for (int coefIndex = 0; coefIndex < 8; coefIndex++)
                    {
                        int c1 = info.DspCoefficients[coefBase + coefIndex * 2];
                        int c2 = info.DspCoefficients[coefBase + coefIndex * 2 + 1];

                        for (int scaleExp = 0; scaleExp <= 12; scaleExp++)
                        {
                            int scale = 1 << scaleExp;
                            int h1 = history1;
                            int h2 = history2;
                            long error = 0;

                            for (int i = 0; i < DSP_SAMPLES_PER_FRAME; i++)
                            {
                                int absolute = start + i;
                                int target = absolute < frames ? pcm[absolute * channels + channel] : 0;
                                long predicted = (long)c1 * h1 + (long)c2 * h2;
                                int nibble = (int)Math.Round((target - (predicted + DSP_ROUNDING_BIAS) / 2048.0) / scale);
                                if (nibble > 7) nibble = 7;
                                if (nibble < -8) nibble = -8;

                                long reconstructed = (((long)nibble * scale) << 11) + DSP_ROUNDING_BIAS + predicted;
                                reconstructed >>= 11;
                                if (reconstructed > short.MaxValue) reconstructed = short.MaxValue;
                                if (reconstructed < short.MinValue) reconstructed = short.MinValue;

                                long dspDiff = (long)target - reconstructed;
                                error += dspDiff * dspDiff;
                                nibbles[i] = nibble & 0x0F;
                                h2 = h1;
                                h1 = (int)reconstructed;
                            }

                            if (error < bestError)
                            {
                                bestError = error;
                                bestCoef = coefIndex;
                                bestScale = scaleExp;
                                Array.Copy(nibbles, bestNibbles, nibbles.Length);
                                bestH1 = h1;
                                bestH2 = h2;
                            }
                        }
                    }

                    if (planar)
                    {
                        // One contiguous run per channel.
                        int planarPos = channel * (frameCount * DSP_FRAME_SIZE) + frame * DSP_FRAME_SIZE;
                        output[planarPos] = (byte)((bestCoef << 4) | bestScale);
                        for (int i = 0; i < DSP_SAMPLES_PER_FRAME; i++)
                        {
                            int byteIndex = planarPos + 1 + i / 2;
                            if ((i & 1) == 0)
                            {
                                output[byteIndex] = (byte)(bestNibbles[i] << 4);
                            }
                            else
                            {
                                output[byteIndex] |= (byte)bestNibbles[i];
                            }
                        }
                    }
                    else
                    {
                        // The interleaved layout alternates two-byte units between the channels
                        // (see Utilities.TryExtractInterleavedFrame), so byte b of this channel's frame lives at
                        // (frame * 8 * channels) + ((b / 2) * 2 * channels) + (channel * 2) + (b % 2).
                        int frameBase = frame * DSP_FRAME_SIZE * channels;
                        for (int b = 0; b < DSP_FRAME_SIZE; b++)
                        {
                            int target = frameBase + ((b / 2) * 2 * channels) + (channel * 2) + (b % 2);

                            byte value;
                            if (b == 0)
                            {
                                // Header: predictor in the high nibble, scale exponent in the low nibble.
                                value = (byte)((bestCoef << 4) | bestScale);
                            }
                            else
                            {
                                // Each remaining byte carries two samples: the earlier one in the high nibble.
                                int high = bestNibbles[(b - 1) * 2];
                                int low = bestNibbles[(b - 1) * 2 + 1];
                                value = (byte)((high << 4) | low);
                            }

                            output[target] = value;
                        }
                    }

                    history1 = bestH1;
                    history2 = bestH2;
                }
            }

            return output;
        }

        #endregion
        #endregion

        #region Raw PCM Encoding
        /// <summary>
        /// Writes one sample into a raw PCM payload.
        /// </summary>
        /// <param name="sample">PCM16 sample.</param>
        /// <param name="output">Destination payload.</param>
        /// <param name="offset">Byte offset of the sample.</param>
        private delegate void RawPcmWriter(short sample, byte[] output, int offset);

        /// <summary>
        /// Encodes interleaved PCM16 audio into a raw PCM payload of 1, 3 or 4 bytes per sample.
        /// </summary>
        /// <param name="pcm">Interleaved PCM16 samples.</param>
        /// <param name="channels">Channel count.</param>
        /// <param name="planar">Whether to lay the channels out one after another.</param>
        /// <param name="bytesPerSample">Bytes written per sample.</param>
        /// <param name="write">Sample writer for the target bit depth.</param>
        /// <returns>The encoded payload.</returns>
        private static byte[] EncodeRawPcm(short[] pcm, int channels, bool planar, int bytesPerSample, RawPcmWriter write)
        {
            int frames = pcm.Length / channels;
            byte[] output = new byte[pcm.Length * bytesPerSample];

            if (planar && channels > 1)
            {
                for (int channel = 0; channel < channels; channel++)
                {
                    for (int frame = 0; frame < frames; frame++)
                    {
                        write(pcm[frame * channels + channel], output, (channel * frames + frame) * bytesPerSample);
                    }
                }
            }
            else
            {
                for (int i = 0; i < pcm.Length; i++)
                {
                    write(pcm[i], output, i * bytesPerSample);
                }
            }

            return output;
        }

        #endregion
        #region CELT Encoder & Replacement Audio Input

        #region CELT Encoder Interop Bindings
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CeltModeCreateNew(int frequency, int frameSize, out int error);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CeltModeCreateOld(int frequency, int channels, int frameSize, out int error);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CeltEncoderCreateCustom(IntPtr mode, int channels, out int error);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CeltEncoderCreateSimple(IntPtr mode);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int CeltEncode(IntPtr state, short[] pcm, int frameSize, byte[] compressed, int maxBytes);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int CeltEncodeOld(IntPtr state, short[] pcm, IntPtr synthesis, byte[] compressed, int maxBytes);

        #endregion
        #region CELT Encoder Probe State
        /// <summary>
        /// Set once the encoder-side arity guard has reported a plain build, so a whole bank of such samples produces
        /// one diagnostic instead of one per sub-sound.
        /// </summary>
        private static bool _celtEncoderArityMismatchReported;

        #endregion
        #region CELT Encoder Availability
        /// <summary>
        /// Reports whether the bundled libcelt build can encode the container's CELT revision.
        /// </summary>
        /// <param name="celtLibVersion">Bitstream version recorded by the container.</param>
        /// <returns><c>true</c> when an encoder module is available.</returns>
        private static bool IsCeltEncoderAvailable(uint celtLibVersion)
        {
            if (celtLibVersion != CELT_LIB_VERSION_0_11_0 && celtLibVersion != CELT_LIB_VERSION_0_6_1)
            {
                return false;
            }

            return GetCeltModule(celtLibVersion) != IntPtr.Zero;
        }

        #endregion
        #region CELT Frame Encoding
        /// <summary>
        /// Encodes interleaved PCM16 audio into FSB CELT frames.
        /// </summary>
        /// <param name="info">Sub-sound being replaced; supplies the library revision and rate.</param>
        /// <param name="pcm">Interleaved PCM16 samples.</param>
        /// <param name="channels">Channel count (1 or 2).</param>
        /// <param name="sampleRate">Sample rate of the replacement audio.</param>
        /// <param name="payload">Receives the framed payload.</param>
        /// <param name="sampleCount">Receives the decoded sample count.</param>
        /// <param name="reason">Failure description when the method returns <c>false</c>.</param>
        /// <returns><c>true</c> when the payload was produced.</returns>
        private static bool TryEncodeCelt(AudioInfo info, short[] pcm, int channels, int sampleRate, out byte[] payload,
            out uint sampleCount, out string reason)
        {
            payload = null;
            sampleCount = 0;
            reason = null;

            bool useOldApi = info.CeltLibVersion == CELT_LIB_VERSION_0_6_1;
            if (!useOldApi && info.CeltLibVersion != CELT_LIB_VERSION_0_11_0)
            {
                reason = "The CELT library version is unknown.";
                return false;
            }

            const int frameSamples = CELT_FRAME_SAMPLES;
            string suffix = useOldApi ? "_0061" : "_0110";
            int frames = pcm.Length / channels;
            int frameCount = (frames + frameSamples - 1) / frameSamples;

            IntPtr module = GetCeltModule(info.CeltLibVersion);
            if (module == IntPtr.Zero)
            {
                reason = "The libcelt encoder module was not found.";
                return false;
            }

            int modeError;
            IntPtr mode;
            IntPtr encoder;
            CeltEncode encode;
            CeltEncodeOld encodeOld = null;

            if (useOldApi)
            {
                // 0.6.1: mode takes the channel count, the encoder takes only the mode and encode takes an optional
                // synthesis buffer before the output.
                var modeCreateOld = ResolveCeltExport<CeltModeCreateOld>(module, "celt_mode_create", suffix);
                var encoderCreateOld = ResolveCeltExport<CeltEncoderCreateSimple>(module, "celt_encoder_create", suffix);
                encodeOld = ResolveCeltExport<CeltEncodeOld>(module, "celt_encode", suffix);
                if (modeCreateOld == null || encoderCreateOld == null || encodeOld == null)
                {
                    reason = "The libcelt 0.6.1 encoder symbols were not found.";
                    return false;
                }

                // The same arity hazard the decoder guards against: a plain (unsuffixed) build states no revision, and
                // 0.11.0's celt_mode_create takes one argument fewer than the 0.6.1 signature called below. Its
                // 0.11.0-only celt_encoder_create_custom export identifies such a build, so the encode is refused
                // before the mismatched call instead of corrupting the stack. Version-suffixed builds keep their path.
                if (!UsesVersionSuffixedCeltExports(module, suffix)
                    && GetProcAddress(module, "celt_encoder_create_custom") != IntPtr.Zero)
                {
                    reason = "The plain libcelt build exposes the 0.11.0 celt_mode_create arity but the sample declares "
                        + "bitstream version 0.6.1, so it cannot be encoded without a mismatched call.";
                    if (!_celtEncoderArityMismatchReported)
                    {
                        _celtEncoderArityMismatchReported = true;
                        RecordDiagnostic("TryEncodeCelt: " + reason);
                    }

                    return false;
                }

                mode = modeCreateOld(sampleRate, channels, frameSamples, out modeError);
                if (mode == IntPtr.Zero)
                {
                    reason = "The libcelt 0.6.1 mode could not be created.";
                    return false;
                }

                encoder = encoderCreateOld(mode);
                encode = null;
            }
            else
            {
                var modeCreate = ResolveCeltExport<CeltModeCreateNew>(module, "celt_mode_create", suffix);
                var encoderCreate = ResolveCeltExport<CeltEncoderCreateCustom>(module, "celt_encoder_create_custom", suffix);
                encode = ResolveCeltExport<CeltEncode>(module, "celt_encode", suffix);
                if (modeCreate == null || encoderCreate == null || encode == null)
                {
                    reason = "The libcelt encoder symbols were not found (0.11.0).";
                    return false;
                }

                mode = modeCreate(sampleRate, frameSamples, out modeError);
                if (mode == IntPtr.Zero)
                {
                    reason = "The libcelt mode could not be created (0.11.0).";
                    return false;
                }

                encoder = encoderCreate(mode, channels, out modeError);
            }

            if (encoder == IntPtr.Zero)
            {
                var destroyModeOnFailure = ResolveCeltExport<CeltModeDestroy>(module, "celt_mode_destroy", suffix);
                if (destroyModeOnFailure != null)
                {
                    destroyModeOnFailure(mode);
                }

                reason = "The libcelt encoder could not be created.";
                return false;
            }

            // libcelt rejects a requested frame larger than MAX_PACKET (1275 bytes), and the target rate has to be set
            // before celt_encode produces data (request 6 = CELT_SET_BITRATE).
            int frameBudget = 0;
            if (info.DataLength > 0 && frameCount > 0)
            {
                frameBudget = (int)(info.DataLength / (uint)frameCount) - 8;
            }

            if (frameBudget <= 0 || frameBudget > CELT_MAX_FRAME_BYTES)
            {
                frameBudget = CELT_MAX_FRAME_BYTES;
            }

            var setEncoderCtl = ResolveCeltExport<CeltEncoderCtl>(module, "celt_encoder_ctl", suffix);
            if (setEncoderCtl != null)
            {
                int bitrate = frameBudget * 8 * sampleRate / frameSamples;
                setEncoderCtl(encoder, 6, bitrate > 0 ? bitrate : 64000 * channels);
                setEncoderCtl(encoder, 2, 10);
            }

            short[] framePcm = new short[frameSamples * 2];
            byte[] frameBytes = new byte[frameBudget];
            var output = new MemoryStream();

            try
            {
                for (int frame = 0; frame < frameCount; frame++)
                {
                    Array.Clear(framePcm, 0, framePcm.Length);
                    int start = frame * frameSamples;
                    int available = Math.Min(frameSamples, Math.Max(0, frames - start));
                    if (available > 0)
                    {
                        Buffer.BlockCopy(pcm, start * channels * 2, framePcm, 0, available * channels * 2);
                    }

                    int written = useOldApi
                        ? encodeOld(encoder, framePcm, IntPtr.Zero, frameBytes, frameBytes.Length)
                        : encode(encoder, framePcm, frameSamples, frameBytes, frameBytes.Length);
                    if (written <= 0)
                    {
                        reason = "The libcelt encoding failed (frame " + frame + ").";
                        return false;
                    }

                    // FSB stores CELT as a big-endian frame marker, a little-endian size and the frame itself. The
                    // marker is CELT_FRAME_MAGIC, written most significant byte first.
                    output.WriteByte((byte)((CELT_FRAME_MAGIC >> 24) & 0xFF));
                    output.WriteByte((byte)((CELT_FRAME_MAGIC >> 16) & 0xFF));
                    output.WriteByte((byte)((CELT_FRAME_MAGIC >> 8) & 0xFF));
                    output.WriteByte((byte)(CELT_FRAME_MAGIC & 0xFF));
                    output.Write(BitConverter.GetBytes(written), 0, 4);
                    output.Write(frameBytes, 0, written);
                }
            }
            finally
            {
                var destroy = ResolveCeltExport<CeltEncoderDestroy>(module, "celt_encoder_destroy", suffix);
                if (destroy != null)
                {
                    destroy(encoder);
                }

                var destroyMode = ResolveCeltExport<CeltModeDestroy>(module, "celt_mode_destroy", suffix);
                if (destroyMode != null)
                {
                    destroyMode(mode);
                }
            }

            payload = output.ToArray();
            sampleCount = (uint)(frameCount * frameSamples);
            return true;
        }

        #endregion
        #region CELT Cleanup Bindings
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void CeltEncoderDestroy(IntPtr encoder);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void CeltModeDestroy(IntPtr mode);
        #endregion
        #region CELT Encoder Control Binding
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int CeltEncoderCtl(IntPtr encoder, int request, int value);

        #endregion
        #region WAV Reader & Chunk Tags
        /// <summary>Little-endian "RIFF" chunk tag.</summary>
        private const uint WavTagRiff = 0x46464952;
        /// <summary>Little-endian "WAVE" form tag.</summary>
        private const uint WavTagWave = 0x45564157;
        /// <summary>Little-endian "fmt " chunk tag.</summary>
        private const uint WavTagFmt = 0x20746D66;
        /// <summary>Little-endian "data" chunk tag.</summary>
        private const uint WavTagData = 0x61746164;

        /// <summary>
        /// Reads a plain PCM RIFF/WAVE file into interleaved PCM16 without going through FMOD.
        /// </summary>
        /// <remarks>
        /// A replacement is usually this tool's own extraction, i.e. a standard PCM WAV, so its channel count comes
        /// from the fmt chunk. FMOD reports at most 8 channels, which would reject the multichannel samples legacy
        /// banks can contain, so WAV input is read here and everything else falls back to the FMOD decoder.
        /// </remarks>
        /// <param name="path">WAV file to read.</param>
        /// <param name="pcm">Receives interleaved PCM16 samples.</param>
        /// <param name="channels">Receives the channel count.</param>
        /// <param name="frequency">Receives the sample rate.</param>
        /// <returns><c>true</c> when the file is a PCM WAV this method can read.</returns>
        private static bool TryReadPcm16Wav(string path, out short[] pcm, out int channels, out int frequency)
        {
            pcm = null;
            channels = 0;
            frequency = 0;

            byte[] data;
            try
            {
                data = File.ReadAllBytes(path);
            }
            catch (Exception)
            {
                return false;
            }

            if (data.Length < 44
                || BitConverter.ToUInt32(data, 0) != WavTagRiff
                || BitConverter.ToUInt32(data, 8) != WavTagWave)
            {
                return false;
            }

            int formatTag = 0;
            int channelCount = 0;
            int sampleRate = 0;
            int bitsPerSample = 0;
            int dataStart = -1;
            int dataLength = 0;

            int cursor = 12;
            while (cursor + 8 <= data.Length)
            {
                uint chunkTag = BitConverter.ToUInt32(data, cursor);
                int chunkSize = BitConverter.ToInt32(data, cursor + 4);
                int chunkStart = cursor + 8;
                if (chunkSize < 0 || chunkSize > data.Length - chunkStart)
                {
                    break;
                }

                if (chunkTag == WavTagFmt && chunkSize >= 16)
                {
                    formatTag = BitConverter.ToUInt16(data, chunkStart);
                    channelCount = BitConverter.ToUInt16(data, chunkStart + 2);
                    sampleRate = BitConverter.ToInt32(data, chunkStart + 4);
                    bitsPerSample = BitConverter.ToUInt16(data, chunkStart + 14);
                }
                else if (chunkTag == WavTagData)
                {
                    dataStart = chunkStart;
                    dataLength = chunkSize;
                }

                // Chunks are word aligned.
                cursor = chunkStart + chunkSize + (chunkSize & 1);
            }

            if (channelCount < 1 || sampleRate <= 0 || dataStart < 0 || dataLength <= 0)
            {
                return false;
            }

            int bytesPerSample;
            if (formatTag == 1 && bitsPerSample == 8) bytesPerSample = 1;
            else if (formatTag == 1 && bitsPerSample == 16) bytesPerSample = 2;
            else if (formatTag == 1 && bitsPerSample == 24) bytesPerSample = 3;
            else if (formatTag == 1 && bitsPerSample == 32) bytesPerSample = 4;
            else if (formatTag == 3 && bitsPerSample == 32) bytesPerSample = 4;
            else return false;

            int sampleCount = dataLength / bytesPerSample;
            if (sampleCount == 0)
            {
                return false;
            }

            var samples = new short[sampleCount];
            for (int i = 0; i < sampleCount; i++)
            {
                int at = dataStart + i * bytesPerSample;
                if (bytesPerSample == 1)
                {
                    samples[i] = (short)((data[at] - 128) << 8);
                }
                else if (bytesPerSample == 2)
                {
                    samples[i] = BitConverter.ToInt16(data, at);
                }
                else if (bytesPerSample == 3)
                {
                    int value = data[at] | (data[at + 1] << 8) | (data[at + 2] << 16);
                    if ((value & 0x800000) != 0)
                    {
                        value |= unchecked((int)0xFF000000);
                    }

                    samples[i] = (short)(value >> 8);
                }
                else if (formatTag == 3)
                {
                    float value = BitConverter.ToSingle(data, at) * 32767f;
                    if (value > short.MaxValue) value = short.MaxValue;
                    if (value < short.MinValue) value = short.MinValue;
                    samples[i] = (short)value;
                }
                else
                {
                    samples[i] = (short)(BitConverter.ToInt32(data, at) >> 16);
                }
            }

            pcm = samples;
            channels = channelCount;
            frequency = sampleRate;
            return true;
        }

        #endregion
        #region Replacement Audio Decoding
        /// <summary>
        /// Decodes a replacement audio file (WAV/MP3/OGG) to interleaved PCM16: a plain PCM WAV is read directly by
        /// <see cref="TryReadPcm16Wav"/>, everything else through FMOD, so legacy rebuilds can encode it into the
        /// container's own codec.
        /// </summary>
        /// <param name="system">Open FMOD system.</param>
        /// <param name="syncLock">Lock that serialises FMOD calls.</param>
        /// <param name="path">Replacement file to decode.</param>
        /// <param name="pcm">Receives interleaved PCM16 samples.</param>
        /// <param name="channels">Receives the channel count.</param>
        /// <param name="frequency">Receives the sample rate.</param>
        /// <param name="reason">Failure description when the method returns <c>false</c>.</param>
        /// <returns><c>true</c> when the file was decoded.</returns>
        public static bool TryDecodeReplacementToPcm16(FMOD.System system, object syncLock, string path,
            out short[] pcm, out int channels, out int frequency, out string reason)
        {
            pcm = null;
            channels = 0;
            frequency = 0;
            reason = null;

            // Prefer a direct WAV read: it keeps the container's real channel count, which FMOD caps at 8.
            if (TryReadPcm16Wav(path, out pcm, out channels, out frequency))
            {
                return true;
            }

            Sound sound = new Sound();
            try
            {
                lock (syncLock)
                {
                    var createInfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)) };
                    RESULT result = system.createSound(path, MODE.CREATESAMPLE | MODE.IGNORETAGS, ref createInfo, out sound);
                    if (result != RESULT.OK)
                    {
                        reason = "The replacement audio could not be opened: " + result;
                        return false;
                    }

                    SOUND_TYPE type;
                    SOUND_FORMAT format;
                    int bits;
                    result = sound.getFormat(out type, out format, out channels, out bits);
                    if (result != RESULT.OK || channels < 1 || channels > 8)
                    {
                        reason = "The channel information of the replacement audio could not be read.";
                        return false;
                    }

                    int priority;
                    float defaultFrequency;
                    sound.getDefaults(out defaultFrequency, out priority);
                    frequency = (int)Math.Round(defaultFrequency);

                    uint length;
                    result = sound.getLength(out length, TIMEUNIT.PCMBYTES);
                    if (result != RESULT.OK || length == 0)
                    {
                        reason = "The length of the replacement audio could not be read.";
                        return false;
                    }

                    IntPtr part1, part2;
                    uint part1Length, part2Length;
                    result = sound.@lock(0, length, out part1, out part2, out part1Length, out part2Length);
                    if (result != RESULT.OK)
                    {
                        reason = "The replacement audio could not be locked: " + result;
                        return false;
                    }

                    try
                    {
                        int bytesPerSample = format == SOUND_FORMAT.PCMFLOAT ? 4 : (format == SOUND_FORMAT.PCM8 ? 1 : 2);
                        int sampleCount = (int)(part1Length + part2Length) / bytesPerSample;
                        pcm = new short[sampleCount];

                        if (format == SOUND_FORMAT.PCMFLOAT)
                        {
                            float[] floats = new float[sampleCount];
                            Marshal.Copy(part1, floats, 0, (int)part1Length / 4);
                            if (part2Length > 0)
                            {
                                float[] tail = new float[part2Length / 4];
                                Marshal.Copy(part2, tail, 0, tail.Length);
                                Buffer.BlockCopy(tail, 0, floats, (int)part1Length / 4 * 4, (int)part2Length);
                            }

                            for (int i = 0; i < sampleCount; i++)
                            {
                                float value = floats[i] * 32767f;
                                if (value > short.MaxValue) value = short.MaxValue;
                                if (value < short.MinValue) value = short.MinValue;
                                pcm[i] = (short)value;
                            }
                        }
                        else if (format == SOUND_FORMAT.PCM8)
                        {
                            byte[] bytes = new byte[sampleCount];
                            Marshal.Copy(part1, bytes, 0, (int)part1Length);
                            if (part2Length > 0)
                            {
                                byte[] tail = new byte[part2Length];
                                Marshal.Copy(part2, tail, 0, tail.Length);
                                Buffer.BlockCopy(tail, 0, bytes, (int)part1Length, (int)part2Length);
                            }

                            for (int i = 0; i < sampleCount; i++)
                            {
                                pcm[i] = (short)((bytes[i] - 128) << 8);
                            }
                        }
                        else if (format == SOUND_FORMAT.PCM16)
                        {
                            Marshal.Copy(part1, pcm, 0, (int)part1Length / 2);
                            if (part2Length > 0)
                            {
                                short[] tail = new short[part2Length / 2];
                                Marshal.Copy(part2, tail, 0, tail.Length);
                                Buffer.BlockCopy(tail, 0, pcm, (int)part1Length, (int)part2Length);
                            }
                        }
                        else
                        {
                            reason = "Unsupported replacement audio format: " + format;
                            pcm = null;
                            return false;
                        }
                    }
                    finally
                    {
                        sound.unlock(part1, part2, part1Length, part2Length);
                    }
                }

                return pcm != null && pcm.Length > 0;
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                pcm = null;
                return false;
            }
            finally
            {
                if (sound.hasHandle())
                {
                    sound.release();
                }
            }
        }

        #endregion
        #region Legacy PCM Preparation & Resampling
        /// <summary>
        /// Converts replacement audio to the container's channel count and sample rate before encoding.
        /// </summary>
        /// <param name="target">Sub-sound being replaced; supplies the channel count and rate.</param>
        /// <param name="source">Decoded replacement audio.</param>
        /// <param name="sourceChannels">Channel count of <paramref name="source"/>.</param>
        /// <param name="sourceRate">Sample rate of <paramref name="source"/>.</param>
        /// <param name="pcm">Receives audio that matches the container.</param>
        /// <param name="channels">Receives the container's channel count.</param>
        /// <param name="reason">Failure description when the method returns <c>false</c>.</param>
        /// <returns><c>true</c> when the audio was converted.</returns>
        public static bool TryPrepareLegacyPcm(AudioInfo target, short[] source, int sourceChannels, int sourceRate,
            out short[] pcm, out int channels, out string reason)
        {
            pcm = null;
            channels = target.Channels;
            reason = null;

            if (source == null || source.Length == 0)
            {
                reason = "The replacement audio is empty.";
                return false;
            }

            if (channels < 1 || sourceChannels < 1)
            {
                reason = "The channel information could not be interpreted.";
                return false;
            }

            short[] converted;
            if (sourceChannels == channels)
            {
                converted = source;
            }
            else if (sourceChannels == 2 && channels == 1)
            {
                // Downmix stereo to mono by averaging, which keeps the original level instead of dropping a channel.
                int frames = source.Length / 2;
                converted = new short[frames];
                for (int i = 0; i < frames; i++)
                {
                    converted[i] = (short)((source[i * 2] + source[i * 2 + 1]) / 2);
                }
            }
            else if (sourceChannels == 1 && channels == 2)
            {
                int frames = source.Length;
                converted = new short[frames * 2];
                for (int i = 0; i < frames; i++)
                {
                    converted[i * 2] = source[i];
                    converted[i * 2 + 1] = source[i];
                }
            }
            else
            {
                reason = string.Format("The channel count cannot be converted (original {0}, replacement {1}).", channels, sourceChannels);
                return false;
            }

            int targetRate = target.Frequency > 0 ? target.Frequency : sourceRate;
            if (sourceRate > 0 && targetRate > 0 && targetRate != sourceRate)
            {
                converted = ResampleCubic(converted, channels, sourceRate, targetRate);
            }

            pcm = converted;
            return true;
        }

        /// <summary>
        /// Resamples interleaved PCM16 audio with a Catmull-Rom cubic filter.
        /// </summary>
        /// <param name="input">Interleaved source samples.</param>
        /// <param name="channels">Channel count.</param>
        /// <param name="fromRate">Source rate.</param>
        /// <param name="toRate">Destination rate.</param>
        /// <returns>Interleaved resampled samples.</returns>
        private static short[] ResampleCubic(short[] input, int channels, int fromRate, int toRate)
        {
            int inFrames = input.Length / channels;
            if (inFrames <= 1 || channels < 1)
            {
                return input;
            }

            int outFrames = (int)Math.Round((double)inFrames * toRate / fromRate);
            if (outFrames < 1)
            {
                outFrames = 1;
            }

            var output = new short[outFrames * channels];
            double step = (double)fromRate / toRate;

            for (int i = 0; i < outFrames; i++)
            {
                double position = i * step;
                int index = (int)position;
                double t = position - index;

                for (int channel = 0; channel < channels; channel++)
                {
                    double p0 = SampleAt(input, inFrames, channels, index - 1, channel);
                    double p1 = SampleAt(input, inFrames, channels, index, channel);
                    double p2 = SampleAt(input, inFrames, channels, index + 1, channel);
                    double p3 = SampleAt(input, inFrames, channels, index + 2, channel);

                    double value = p1 + 0.5 * t * (p2 - p0 + t * (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3
                        + t * (3.0 * (p1 - p2) + p3 - p0)));
                    if (value > short.MaxValue) value = short.MaxValue;
                    if (value < short.MinValue) value = short.MinValue;
                    output[i * channels + channel] = (short)Math.Round(value);
                }
            }

            return output;
        }

        /// <summary>
        /// Reads one channel sample, clamping the frame index at the buffer edges.
        /// </summary>
        /// <param name="input">Interleaved samples.</param>
        /// <param name="frames">Frame count.</param>
        /// <param name="channels">Channel count.</param>
        /// <param name="frame">Requested frame.</param>
        /// <param name="channel">Channel to read.</param>
        /// <returns>The sample value.</returns>
        private static double SampleAt(short[] input, int frames, int channels, int frame, int channel)
        {
            if (frame < 0) frame = 0;
            if (frame >= frames) frame = frames - 1;
            return input[frame * channels + channel];
        }

        #endregion
        #endregion

        #region MP2 Encoder (TwoLAME)

        #region TwoLAME Interop Bindings & Module State
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr TwoLameInit();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int TwoLameSetInt(IntPtr options, int value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int TwoLameInitParams(IntPtr options);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int TwoLameEncodeInterleaved(IntPtr options, short[] pcm, int numSamples, byte[] buffer, int bufferSize);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int TwoLameFlush(IntPtr options, byte[] buffer, int bufferSize);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void TwoLameClose(ref IntPtr options);

        private static IntPtr _twoLameModule;
        private static bool _twoLameProbed;
        private static readonly object TwoLameInitLock = new object();

        /// <summary>
        /// Input frames one TwoLAME call is fed.
        /// </summary>
        private const int TWOLAME_BLOCK_FRAMES = 1152;

        /// <summary>
        /// Shorts the TwoLAME staging array holds per channel: two per frame, the same window the LAME staging array
        /// keeps clear (see LAME_STAGING_SHORTS_PER_CHANNEL).
        /// </summary>
        /// <remarks>
        /// TwoLAME takes interleaved input and reads the whole block, so one short per frame per channel would be
        /// enough for it; the array is sized and cleared like the LAME one because a bundled encoder reading past the
        /// block turned the tail into a source of run-to-run differences once already, and the two staging paths are
        /// kept identical rather than one being protected and the other not. Measured: the padded, cleared array
        /// produces exactly the bytes the previous exactly-sized array produced for every MP2 case.
        /// </remarks>
        private const int TWOLAME_STAGING_SHORTS_PER_CHANNEL = 2 * TWOLAME_BLOCK_FRAMES;

        #endregion
        #region TwoLAME Module Loading & Availability
        /// <summary>
        /// Loads the bundled TwoLAME encoder for the running architecture.
        /// </summary>
        /// <returns>The module handle, or <see cref="IntPtr.Zero"/> when unavailable.</returns>
        private static IntPtr GetTwoLameModule()
        {
            lock (TwoLameInitLock)
            {
            if (_twoLameProbed)
            {
                return _twoLameModule;
            }

            _twoLameProbed = true;
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string runtimeRoot = Path.Combine(baseDirectory, RUNTIME_FOLDER_NAME);
            string[] candidates =
            {
                Path.Combine(runtimeRoot, "mp2", NativeFmod.ArchFolderName, "twolame.dll"),
                Path.Combine(runtimeRoot, "mp2", "twolame.dll"),
                Path.Combine(baseDirectory, "mp2", NativeFmod.ArchFolderName, "twolame.dll"),
                Path.Combine(baseDirectory, "mp2", "twolame.dll"),
                Path.Combine(baseDirectory, "twolame.dll")
            };

            foreach (string candidate in candidates)
            {
                if (!File.Exists(candidate))
                {
                    continue;
                }

                _twoLameModule = LoadLibraryW(candidate);
                if (_twoLameModule != IntPtr.Zero)
                {
                    break;
                }
            }

            return _twoLameModule;
            }
        }

        /// <summary>
        /// Reports whether the TwoLAME encoder is available for this build.
        /// </summary>
        /// <returns><c>true</c> when MP2 payloads can be produced.</returns>
        private static bool IsTwoLameAvailable()
        {
            return GetTwoLameModule() != IntPtr.Zero;
        }

        #endregion
        #region Multichannel MPEG Assembly
        /// <summary>
        /// Encodes PCM with an even channel count of at least 4, one stereo MPEG frame per channel
        /// pair, interleaved frame by frame
        /// with the 16-byte padding FSB4 uses for multichannel MPEG samples.
        /// </summary>
        private static bool TryEncodeMultichannelMpeg(AudioInfo info, short[] pcm, int channels, int sampleRate,
            int maxBytes, out byte[] payload, out uint sampleCount, out string reason)
        {
            payload = null;
            sampleCount = 0;
            reason = null;

            if ((channels & 1) != 0 || channels < 4)
            {
                reason = "Multichannel MPEG requires an even channel count of at least 4.";
                return false;
            }

            int streamCount = channels / 2;
            int frames = pcm.Length / channels;
            if (frames <= 0 || maxBytes < streamCount)
            {
                reason = "The replacement audio is empty or too small for the multichannel MPEG layout.";
                return false;
            }

            // Leave 64 KiB of headroom per stream (maxBytes / streamCount - 65536) for the 16-byte frame
            // padding, which is part of the container payload but not of the encoder's byte budget.
            int perStreamMax = Math.Max(1, maxBytes / streamCount - 65536);
            int layer = DetectMpegLayer(info);
            var pair = new short[frames * 2];
            var pairFrames = new List<byte[]>[streamCount];
            int minFrames = int.MaxValue;

            for (int stream = 0; stream < streamCount; stream++)
            {
                for (int frame = 0; frame < frames; frame++)
                {
                    pair[frame * 2] = pcm[frame * channels + stream * 2];
                    pair[frame * 2 + 1] = pcm[frame * channels + stream * 2 + 1];
                }

                byte[] streamPayload;
                uint streamSampleCount;
                string streamReason;
                bool ok = layer == 1
                    ? TryEncodeMp3(pair, 2, sampleRate, perStreamMax, out streamPayload, out streamSampleCount, out streamReason)
                    : TryEncodeMp2(pair, 2, sampleRate, (uint)frames, perStreamMax, out streamPayload, out streamSampleCount, out streamReason);
                if (!ok)
                {
                    reason = "MPEG stream " + stream + " could not be encoded: " + streamReason;
                    return false;
                }

                List<byte[]> framesForPair = SplitMpegFrames(streamPayload);
                if (framesForPair == null || framesForPair.Count == 0)
                {
                    reason = "MPEG stream " + stream + " produced no readable frames.";
                    return false;
                }

                pairFrames[stream] = framesForPair;
                minFrames = Math.Min(minFrames, framesForPair.Count);
                if (stream == 0)
                {
                    sampleCount = streamSampleCount;
                }
            }

            if (minFrames <= 0 || minFrames == int.MaxValue)
            {
                reason = "The multichannel MPEG streams have no common frames.";
                return false;
            }

            // The per-stream reserve of 64 KiB already covers the 16-byte frame
            // padding, which is part of the container payload but not of the encoder's byte budget. If the
            // assembled payload still exceeds the original, trailing frame sets are dropped until the padded
            // stream fits; the source layout specifies that the shortest pair wins, and a few milliseconds at the
            // tail are preferable to rejecting the whole sample.
            int outputFrames = minFrames;
            byte[] builtPayload = BuildMultichannelMpegPayload(pairFrames, outputFrames, streamCount);
            while (builtPayload.Length > maxBytes && outputFrames > 1)
            {
                outputFrames--;
                builtPayload = BuildMultichannelMpegPayload(pairFrames, outputFrames, streamCount);
            }

            payload = builtPayload;

            // The per-frame sample count comes from the first pair's first frame, but not from its first byte: the
            // header is located instead of assumed to start at offset 0. A frame that holds no readable header (the
            // helper reports -1) keeps the Layer II length (1152) rather than reading the count out of unrelated
            // bytes.
            int samplesPerFrame = MPEG_LAYER2_FRAME_SAMPLES;
            if (pairFrames[0].Count > 0)
            {
                int headerOffset = FindMpegHeaderOffset(pairFrames[0][0]);
                if (headerOffset >= 0)
                {
                    samplesPerFrame = GetMpegFrameSamples(pairFrames[0][0], headerOffset);
                }
            }

            long declaredSamples = (long)outputFrames * samplesPerFrame;
            if (declaredSamples <= 0 || declaredSamples > int.MaxValue)
            {
                reason = "The encoded multichannel MPEG length is out of range.";
                return false;
            }
            sampleCount = (uint)declaredSamples;
            if (payload.Length > maxBytes)
            {
                reason = string.Format("The encoded multichannel result is larger than the original ({0} > {1} bytes).", payload.Length, maxBytes);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Builds the round-robin MPEG payload from the per-pair frame lists, padding every frame to the
        /// 16-byte boundary used by multichannel FSB4 MPEG.
        /// </summary>
        private static byte[] BuildMultichannelMpegPayload(List<byte[]>[] pairFrames, int frameCount, int streamCount)
        {
            using (var output = new MemoryStream())
            {
                for (int frame = 0; frame < frameCount; frame++)
                {
                    for (int stream = 0; stream < streamCount; stream++)
                    {
                        byte[] frameBytes = pairFrames[stream][frame];
                        output.Write(frameBytes, 0, frameBytes.Length);
                        while ((output.Length % MPEG_FRAME_ALIGNMENT) != 0)
                        {
                            output.WriteByte(0);
                        }
                    }
                }

                return output.ToArray();
            }
        }

        /// <summary>
        /// Splits a contiguous MPEG payload into its individual frames.
        /// </summary>
        private static List<byte[]> SplitMpegFrames(byte[] payload)
        {
            var frames = new List<byte[]>();
            int position = 0;
            while (position + 4 <= payload.Length)
            {
                if (payload[position] != 0xFF || (payload[position + 1] & MPEG_SYNC_MASK) != MPEG_SYNC_MASK)
                {
                    return null;
                }

                int frameLength;
                if (!TryGetMpegFrameLength(payload, position, out frameLength) || position + frameLength > payload.Length)
                {
                    return null;
                }

                byte[] frame = new byte[frameLength];
                Buffer.BlockCopy(payload, position, frame, 0, frameLength);
                frames.Add(frame);
                position += frameLength;
            }

            return position == payload.Length ? frames : null;
        }

        /// <summary>
        /// Locates the first valid MPEG frame header inside one frame's bytes.
        /// </summary>
        /// <param name="frame">Bytes of one MPEG frame.</param>
        /// <returns>The offset of the first sync word whose header fields parse, or <c>-1</c> when the frame holds no
        /// readable header.</returns>
        /// <remarks>
        /// A frame normally starts with its header, but nothing here guarantees it: leading padding would push it
        /// further in, and a 0xFF byte inside audio data can look like a sync word. Requiring the rest of the header to
        /// parse (version, layer, bitrate index and sample-rate index all valid, which is what TryGetMpegFrameLength
        /// checks) keeps the derived sample count from being read out of a coincidental byte pair. The frame bytes are
        /// only inspected, never changed.
        /// </remarks>
        private static int FindMpegHeaderOffset(byte[] frame)
        {
            if (frame == null)
            {
                return -1;
            }

            for (int offset = 0; offset + 4 <= frame.Length; offset++)
            {
                if (frame[offset] != 0xFF || (frame[offset + 1] & MPEG_SYNC_MASK) != MPEG_SYNC_MASK)
                {
                    continue;
                }

                int frameLength;
                if (TryGetMpegFrameLength(frame, offset, out frameLength))
                {
                    return offset;
                }
            }

            return -1;
        }

        #endregion
        #region MP2 Encoding
        /// <summary>
        /// Encodes interleaved PCM16 audio as MP2 frames with TwoLAME, lowering the bitrate until it fits.
        /// </summary>
        /// <param name="pcm">Interleaved PCM16 samples.</param>
        /// <param name="channels">Channel count (1 or 2).</param>
        /// <param name="sampleRate">Sample rate of the replacement audio.</param>
        /// <param name="originalSampleCount">Sample count of the original sample, used to estimate the bitrate.</param>
        /// <param name="maxBytes">Largest payload the container can take.</param>
        /// <param name="payload">Receives the MP2 frames.</param>
        /// <param name="sampleCount">Receives the decoded sample count.</param>
        /// <param name="reason">Failure description when the method returns <c>false</c>.</param>
        /// <returns><c>true</c> when a payload that fits was produced.</returns>
        private static bool TryEncodeMp2(short[] pcm, int channels, int sampleRate, uint originalSampleCount,
            int maxBytes, out byte[] payload, out uint sampleCount, out string reason)
        {
            payload = null;
            sampleCount = 0;
            reason = null;

            IntPtr module = GetTwoLameModule();
            if (module == IntPtr.Zero)
            {
                reason = "The MP2 encoder (TwoLAME) was not found.";
                return false;
            }

            IntPtr initPtr = GetProcAddress(module, "twolame_init");
            IntPtr setChannelsPtr = GetProcAddress(module, "twolame_set_num_channels");
            IntPtr setInRatePtr = GetProcAddress(module, "twolame_set_in_samplerate");
            IntPtr setOutRatePtr = GetProcAddress(module, "twolame_set_out_samplerate");
            IntPtr setBitratePtr = GetProcAddress(module, "twolame_set_bitrate");
            IntPtr setModePtr = GetProcAddress(module, "twolame_set_mode");
            IntPtr initParamsPtr = GetProcAddress(module, "twolame_init_params");
            IntPtr encodePtr = GetProcAddress(module, "twolame_encode_buffer_interleaved");
            IntPtr flushPtr = GetProcAddress(module, "twolame_encode_flush");
            IntPtr closePtr = GetProcAddress(module, "twolame_close");

            string missingSymbol = null;
            if (initPtr == IntPtr.Zero) missingSymbol = "twolame_init";
            else if (setChannelsPtr == IntPtr.Zero) missingSymbol = "twolame_set_num_channels";
            else if (setInRatePtr == IntPtr.Zero) missingSymbol = "twolame_set_in_samplerate";
            else if (setOutRatePtr == IntPtr.Zero) missingSymbol = "twolame_set_out_samplerate";
            else if (setBitratePtr == IntPtr.Zero) missingSymbol = "twolame_set_bitrate";
            else if (setModePtr == IntPtr.Zero) missingSymbol = "twolame_set_mode";
            else if (initParamsPtr == IntPtr.Zero) missingSymbol = "twolame_init_params";
            else if (encodePtr == IntPtr.Zero) missingSymbol = "twolame_encode_buffer_interleaved";
            else if (flushPtr == IntPtr.Zero) missingSymbol = "twolame_encode_flush";
            else if (closePtr == IntPtr.Zero) missingSymbol = "twolame_close";

            if (missingSymbol != null)
            {
                reason = "The TwoLAME symbol was not found: " + missingSymbol + ".";
                return false;
            }

            var init = (TwoLameInit)Marshal.GetDelegateForFunctionPointer(initPtr, typeof(TwoLameInit));
            var setInt = (TwoLameSetInt)Marshal.GetDelegateForFunctionPointer(setInRatePtr, typeof(TwoLameSetInt));
            var setChannels = (TwoLameSetInt)Marshal.GetDelegateForFunctionPointer(setChannelsPtr, typeof(TwoLameSetInt));
            var setOutRate = (TwoLameSetInt)Marshal.GetDelegateForFunctionPointer(setOutRatePtr, typeof(TwoLameSetInt));
            var setBitrate = (TwoLameSetInt)Marshal.GetDelegateForFunctionPointer(setBitratePtr, typeof(TwoLameSetInt));
            var setMode = (TwoLameSetInt)Marshal.GetDelegateForFunctionPointer(setModePtr, typeof(TwoLameSetInt));
            var initParams = (TwoLameInitParams)Marshal.GetDelegateForFunctionPointer(initParamsPtr, typeof(TwoLameInitParams));
            var encode = (TwoLameEncodeInterleaved)Marshal.GetDelegateForFunctionPointer(encodePtr, typeof(TwoLameEncodeInterleaved));
            var flush = (TwoLameFlush)Marshal.GetDelegateForFunctionPointer(flushPtr, typeof(TwoLameFlush));
            var close = (TwoLameClose)Marshal.GetDelegateForFunctionPointer(closePtr, typeof(TwoLameClose));

            int frames = pcm.Length / channels;
            double seconds = sampleRate > 0 ? (double)frames / sampleRate : 0;
            int estimated = seconds > 0 ? (int)(maxBytes * 8 / seconds / 1000) : 192;

            int[] bitrates = { 384, 320, 256, 192, 160, 128, 112, 96, 80, 64, 56, 48, 32, 24, 16 };
            foreach (int bitrate in bitrates)
            {
                if (bitrate > estimated && bitrate != 384)
                {
                    continue;
                }

                IntPtr options = init();
                if (options == IntPtr.Zero)
                {
                    reason = "The TwoLAME initialisation failed.";
                    return false;
                }

                byte[] result = null;
                try
                {
                    setChannels(options, channels);
                    setInt(options, sampleRate);
                    setOutRate(options, sampleRate);
                    setBitrate(options, bitrate);
                    setMode(options, channels == 1 ? 3 : 0);

                    if (initParams(options) != 0)
                    {
                        continue;
                    }

                    var output = new MemoryStream();
                    byte[] buffer = new byte[4096];
                    short[] chunk = new short[TWOLAME_STAGING_SHORTS_PER_CHANNEL * channels];
                    int offset = 0;
                    while (offset < frames)
                    {
                        // TwoLAME takes a pointer to the block start, so the block is copied out instead of offsetting
                        // the array (a P/Invoke array argument always points at element zero). One staging array per
                        // attempt is enough; TwoLAME copies the input into its own buffers. The array is sized for the
                        // whole window an encoder can read past the block (TWOLAME_STAGING_SHORTS_PER_CHANNEL) and the
                        // unused tail is cleared before every call, so the tail neither exposes the previous block's
                        // samples nor whatever the allocator handed out.
                        int block = Math.Min(TWOLAME_BLOCK_FRAMES, frames - offset);
                        int staged = block * channels;
                        Buffer.BlockCopy(pcm, offset * channels * 2, chunk, 0, staged * 2);
                        Array.Clear(chunk, staged, chunk.Length - staged);

                        int written = encode(options, chunk, block, buffer, buffer.Length);
                        if (written < 0)
                        {
                            output = null;
                            break;
                        }

                        if (written > 0)
                        {
                            output.Write(buffer, 0, written);
                        }

                        offset += block;
                    }

                    if (output == null)
                    {
                        continue;
                    }

                    if (flush != null)
                    {
                        int written = flush(options, buffer, buffer.Length);
                        if (written < 0)
                        {
                            output = null;
                            continue;
                        }

                        if (written > 0)
                        {
                            output.Write(buffer, 0, written);
                        }
                    }

                    result = output != null ? output.ToArray() : null;
                }
                finally
                {
                    close(ref options);
                }

                if (result != null && result.Length <= maxBytes)
                {
                    payload = result;

                    // The declared length is what the encoded frames themselves decode to, not the number of input
                    // samples: every MPEG frame renders its full sample count, so a bitstream whose last frame is only
                    // partly filled still decodes to that frame's whole length. GetMpegFrameSamples reads the count from
                    // the frame header, so a Layer II/III or MPEG-1/2 difference is followed instead of assumed, and
                    // the fallback covers a payload whose first frame header cannot be read.
                    sampleCount = GetMpegPayloadSampleCount(result,
                        frames > 0 ? (uint)frames : originalSampleCount);
                    return true;
                }
            }

            reason = "The MP2 encoding does not fit in the original size (" + maxBytes + " bytes).";
            return false;
        }

        #endregion
        #endregion
    }
}
