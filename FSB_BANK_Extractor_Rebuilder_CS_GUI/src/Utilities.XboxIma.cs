/**
 * @file Utilities.XboxIma.cs
 * @brief Partial of the Utilities helper class: managed Xbox IMA ADPCM decoding and encoding.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. FSB3/4 mark IMA ADPCM with FSOUND_IMAADPCM, but the
 * payload layout depends on the channel count:
 *
 *  - 1-2 channels (and no FSOUND_MULTICHANNEL flag) use the Xbox IMA layout: one 0x24-byte frame per
 *    channel, holding an int16 predictor, a step index, a reserved byte and 32 data bytes. The header
 *    sample is written to the output and the last nibble of the frame is unused.
 *  - More than two channels, the multichannel flag, or the non-interleaved flag, use the
 *    interleaved-header FSB IMA layout that
 *    <see cref="Utilities.Ima"/> already handles.
 *
 * The Xbox layout differs from the FSB layout only in how the data bytes are grouped: for stereo, a
 * four-byte group belongs to one channel before the next channel's group starts, whereas FSB IMA
 * interleaves two bytes per channel inside every four-sample group. Encoding stereo with the FSB
 * layout therefore produces a stream FMOD decodes with swapped sample positions, which is why this
 * encoder exists.
 *
 * The 0x24-byte Xbox IMA frame layout (header sample, step index, reserved byte, 32 data bytes) and
 * the stereo four-byte group interleave were checked against Fmod5Sharp's published IMA layouts and
 * vgmstream's Xbox IMA decoder. That is a format and behaviour reference for an implementation written
 * here, not copied source. Fmod5Sharp is MIT licensed (LICENSES\FMOD5SHARP_LICENSE.txt); vgmstream is
 * ISC licensed (LICENSES\VGMSTREAM_LICENSE.txt).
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
        #region Xbox IMA ADPCM

        /// <summary>
        /// Bytes one Xbox IMA frame occupies per channel.
        /// </summary>
        internal const int XboxImaFrameBytes = 0x24;

        /// <summary>
        /// PCM frames one Xbox IMA frame yields per channel: the header sample plus 63 nibbles.
        /// </summary>
        internal const int XboxImaSamplesPerFrame = 64;

        /// <summary>
        /// Nibbles decoded per frame per channel; the final nibble slot is unused.
        /// </summary>
        internal const int XboxImaNibblesPerFrame = XboxImaSamplesPerFrame - 1; // 63

        /// <summary>
        /// Returns whether the sample uses the interleaved-header FSB IMA layout instead of Xbox IMA.
        /// </summary>
        private static bool UsesFsbImaLayout(AudioInfo info)
        {
            return info.Channels > 2 || ((uint)info.Mode & (uint)FsbModeFlags.Multichannel) != 0 || info.NonInterleaved;
        }

        /// <summary>
        /// Decodes Xbox IMA ADPCM payload bytes into interleaved 16-bit little-endian PCM.
        /// </summary>
        /// <param name="data">Raw Xbox IMA frames (no header). Must not be <c>null</c>.</param>
        /// <param name="channels">Channel count; 1 or 2.</param>
        /// <param name="declaredSampleCount">PCM frames the container declares, or 0 to decode every
        /// complete frame in the payload.</param>
        /// <returns>The interleaved PCM16 payload, or <c>null</c> when the arguments cannot be decoded.</returns>
        /// <remarks>
        /// Mono frames are 0x24 bytes and stereo frames are 0x48 bytes with both channel headers in the
        /// first eight bytes. Data bytes for channel <c>c</c> occupy one four-byte group per eight
        /// samples: <c>dataBase + 4*c + 8*((n-1)/8) + ((n-1)%8)/2</c>, low nibble first.
        /// </remarks>
        internal static byte[] DecodeXboxImaToPcm16(byte[] data, int channels, int declaredSampleCount)
        {
            if (data == null || channels < 1 || channels > 2 || declaredSampleCount < 0)
            {
                return null;
            }

            int frameBytes = XboxImaFrameBytes * channels;
            int fullFrames = data.Length / frameBytes;
            long producedFrames = (long)fullFrames * XboxImaSamplesPerFrame;
            long outputFrames = declaredSampleCount > 0
                ? Math.Min(declaredSampleCount, producedFrames)
                : producedFrames;

            if (outputFrames <= 0 || outputFrames > int.MaxValue / (channels * 2L))
            {
                return null;
            }

            byte[] pcm = new byte[(int)outputFrames * channels * 2];
            int maxFrames = (int)outputFrames;

            for (int frame = 0; frame < fullFrames; frame++)
            {
                int firstFrame = frame * XboxImaSamplesPerFrame;
                if (firstFrame >= maxFrames)
                {
                    break;
                }

                int frameBase = frame * frameBytes;
                for (int channel = 0; channel < channels; channel++)
                {
                    int headerOffset = frameBase + 4 * channel;
                    int predictor = (short)(data[headerOffset] | (data[headerOffset + 1] << 8));
                    int stepIndex = data[headerOffset + 2];
                    if (stepIndex > 88)
                    {
                        stepIndex = 88;
                    }

                    WriteXboxImaSample(pcm, firstFrame, channel, channels, maxFrames, predictor);

                    for (int n = 1; n < XboxImaSamplesPerFrame; n++)
                    {
                        int position = frameBase + GetXboxImaDataByteOffset(channels, channel, n);
                        int nibble = ((n - 1) & 1) == 0 ? (data[position] & 0x0F) : (data[position] >> 4);
                        predictor = DecodeImaSample(predictor, ref stepIndex, nibble);
                        WriteXboxImaSample(pcm, firstFrame + n, channel, channels, maxFrames, predictor);
                    }
                }
            }

            return pcm;
        }

        /// <summary>
        /// Returns the byte offset of sample <paramref name="sampleIndex"/> for one channel inside a frame.
        /// </summary>
        private static int GetXboxImaDataByteOffset(int channels, int channel, int sampleIndex)
        {
            int index = sampleIndex - 1; // the header supplies sample 0
            if (channels == 1)
            {
                // Mono frames store the 63 nibbles back to back after the four-byte header.
                return 4 + index / 2;
            }

            // Stereo frames alternate four-byte groups per channel: channel c owns a four-byte
            // group in every eight-sample span.
            return 4 * channels + 4 * channel + 4 * channels * (index / 8) + (index % 8) / 2;
        }

        /// <summary>
        /// Writes one interleaved PCM16 sample, skipping frames beyond the output.
        /// </summary>
        private static void WriteXboxImaSample(byte[] pcm, int frame, int channel, int channels, int maxFrames, int sample)
        {
            if (frame >= maxFrames)
            {
                return;
            }

            int offset = (frame * channels + channel) * 2;
            pcm[offset] = (byte)(sample & 0xFF);
            pcm[offset + 1] = (byte)((sample >> 8) & 0xFF);
        }

        /// <summary>
        /// Encodes interleaved PCM16 audio as Xbox IMA ADPCM using the source payload to keep re-encodes
        /// byte-identical.
        /// </summary>
        /// <param name="pcm">Interleaved PCM16 samples.</param>
        /// <param name="channels">Channel count; 1 or 2.</param>
        /// <param name="originalPayload">The sample's original payload, or <c>null</c> for a fresh encode.</param>
        /// <returns>The encoded Xbox IMA payload.</returns>
        private static byte[] EncodeXboxIma(short[] pcm, int channels, byte[] originalPayload)
        {
            int frames = pcm.Length / channels;
            int frameCount = (frames + XboxImaSamplesPerFrame - 1) / XboxImaSamplesPerFrame;
            int frameBytes = XboxImaFrameBytes * channels;
            byte[] output = new byte[frameCount * frameBytes];

            int[] predictors = new int[channels];
            int[] stepIndexes = new int[channels];

            for (int frame = 0; frame < frameCount; frame++)
            {
                int frameBase = frame * frameBytes;
                int start = frame * XboxImaSamplesPerFrame;

                // Slots the encoder never writes (the frame's trailing nibble and any reserved byte) keep
                // the source value, which is what makes a re-encode byte-identical to the original.
                if (originalPayload != null)
                {
                    int copy = Math.Min(frameBytes, Math.Max(0, originalPayload.Length - frameBase));
                    if (copy > 0)
                    {
                        Buffer.BlockCopy(originalPayload, frameBase, output, frameBase, copy);
                    }
                }

                for (int channel = 0; channel < channels; channel++)
                {
                    int headerOffset = frameBase + 4 * channel;

                    if (start < frames)
                    {
                        predictors[channel] = pcm[start * channels + channel];
                    }

                    if (originalPayload != null && headerOffset + 2 < originalPayload.Length)
                    {
                        int seed = originalPayload[headerOffset + 2];
                        stepIndexes[channel] = seed > 88 ? 88 : seed;
                    }

                    int predictor = predictors[channel];
                    int stepIndex = stepIndexes[channel];

                    output[headerOffset] = (byte)(predictor & 0xFF);
                    output[headerOffset + 1] = (byte)((predictor >> 8) & 0xFF);
                    output[headerOffset + 2] = (byte)stepIndex;

                    for (int n = 1; n < XboxImaSamplesPerFrame; n++)
                    {
                        int targetFrame = start + n;
                        int target = targetFrame < frames ? pcm[targetFrame * channels + channel] : 0;
                        int position = frameBase + GetXboxImaDataByteOffset(channels, channel, n);
                        int step = ImaStepTable[stepIndex];

                        int nibbleShift = ((n - 1) & 1) == 0 ? 0 : 4;
                        int originalNibble = -1;
                        if (originalPayload != null && position < originalPayload.Length)
                        {
                            byte packed = originalPayload[position];
                            originalNibble = nibbleShift == 0 ? (packed & 0x0F) : (packed >> 4);
                        }

                        int bestNibble = 0;
                        int bestSample = predictor;
                        int bestError = int.MaxValue;

                        // Keep the original nibble whenever it reconstructs the target, so re-encoding the
                        // sample's own audio reproduces the stream instead of re-picking a tie-broken nibble.
                        if (originalNibble >= 0)
                        {
                            int reconstructed = ReconstructImaSample(predictor, step, originalNibble);
                            if (reconstructed == target)
                            {
                                bestNibble = originalNibble;
                                bestSample = reconstructed;
                                bestError = 0;
                            }
                        }

                        for (int nibble = 0; nibble < 16 && bestError != 0; nibble++)
                        {
                            int reconstructed = ReconstructImaSample(predictor, step, nibble);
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
                        if (stepIndex > 88) stepIndex = 88;

                        if (nibbleShift == 0)
                        {
                            output[position] = (byte)((output[position] & 0xF0) | (bestNibble & 0x0F));
                        }
                        else
                        {
                            output[position] = (byte)((output[position] & 0x0F) | ((bestNibble & 0x0F) << 4));
                        }
                    }

                    predictors[channel] = predictor;
                    stepIndexes[channel] = stepIndex;
                }
            }

            return output;
        }

        /// <summary>
        /// Reconstructs the PCM value the decoder will produce for one nibble.
        /// </summary>
        private static int ReconstructImaSample(int predictor, int step, int nibble)
        {
            int delta = step >> 3;
            if ((nibble & 4) != 0) delta += step;
            if ((nibble & 2) != 0) delta += step >> 1;
            if ((nibble & 1) != 0) delta += step >> 2;

            int sample = (nibble & 8) != 0 ? predictor - delta : predictor + delta;
            if (sample > short.MaxValue) sample = short.MaxValue;
            if (sample < short.MinValue) sample = short.MinValue;
            return sample;
        }

        #endregion
    }
}
