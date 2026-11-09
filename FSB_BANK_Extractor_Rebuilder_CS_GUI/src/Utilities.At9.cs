/**
 * @file Utilities.At9.cs
 * @brief Partial of the Utilities helper class: managed ATRAC9 (FSB5) decoding.
 *
 * @details
 * One part of the partial <c>Utilities</c> class. FSB5 stores ATRAC9 samples as raw superframes and keeps
 * the four-byte ATRAC9 configuration in a type-9 extra flag. The decoder itself is the managed
 * LibAtrac9 implementation (MIT, Alex Barney), vendored under <c>src\Atrac9</c>; this file only turns an
 * FSB5 sample entry into a WAV.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: LibAtrac9
 *  - Last Update: 2026-11-10
 */

using System;
using LibAtrac9;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region ATRAC9 Decoding

        /// <summary>
        /// PCM frames the ATRAC9 encoder writes before the first real sample. FSB does not store this in
        /// the sample header, but every ATRAC9 stream uses the same 256-sample delay.
        /// </summary>
        private const int Atrac9EncoderDelay = 256;

        /// <summary>
        /// Decodes an FSB5 ATRAC9 sub-sound into a PCM16 WAV.
        /// </summary>
        /// <param name="info">The sub-sound to decode; supplies the payload window, channel count and
        /// <see cref="AudioInfo.At9ConfigData"/>.</param>
        /// <returns>The complete WAV file, or <c>null</c> when the payload cannot be decoded.</returns>
        public static byte[] TryDecodeAt9ToWav(AudioInfo info)
        {
            if (info.At9ConfigData == 0)
            {
                System.Diagnostics.Debug.WriteLine($"ATRAC9: sample '{info.Name}' carries no configuration word.");
                return null;
            }

            // A single ATRAC9 configuration is four bytes (optionally preceded by a frame size). More than
            // two words means the sample is stored as several independent layers, which this decoder does
            // not combine; report it instead of producing a misaligned channel layout.
            if (info.At9ConfigSize > 8)
            {
                System.Diagnostics.Debug.WriteLine($"ATRAC9: layered stream ({info.At9ConfigSize} configuration bytes) is not supported for '{info.Name}'.");
                return null;
            }

            byte[] payload = ReadContainerPayload(info);
            if (payload == null || payload.Length == 0)
            {
                return null;
            }

            byte[] configBytes =
            {
                (byte)(info.At9ConfigData >> 24),
                (byte)(info.At9ConfigData >> 16),
                (byte)(info.At9ConfigData >> 8),
                (byte)info.At9ConfigData
            };

            Atrac9Config config;
            Atrac9Decoder decoder = new Atrac9Decoder();
            try
            {
                decoder.Initialize(configBytes);
                config = decoder.Config;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"ATRAC9: invalid configuration for '{info.Name}': {ex.Message}");
                return null;
            }

            int channels = config.ChannelCount;
            if (channels < 1 || channels > 8)
            {
                System.Diagnostics.Debug.WriteLine($"ATRAC9: unsupported channel count {channels} for '{info.Name}'.");
                return null;
            }

            if (info.Channels > 0 && info.Channels != channels)
            {
                System.Diagnostics.Debug.WriteLine($"ATRAC9: channel count mismatch for '{info.Name}' (header {info.Channels}, config {channels}); using the configuration.");
            }

            int superframeBytes = config.SuperframeBytes;
            int superframeSamples = config.SuperframeSamples;
            if (superframeBytes <= 0 || superframeSamples <= 0)
            {
                return null;
            }

            int superframeCount = payload.Length / superframeBytes;
            if (superframeCount <= 0)
            {
                return null;
            }

            long decodedSamples = (long)superframeCount * superframeSamples;
            int skip = (int)Math.Min(Atrac9EncoderDelay, decodedSamples);
            long available = decodedSamples - skip;
            long framesLong = info.LengthPcm > 0 ? Math.Min((long)info.LengthPcm, available) : available;

            if (framesLong <= 0 || framesLong > int.MaxValue / (channels * 2L))
            {
                return null;
            }

            int framesToWrite = (int)framesLong;

            short[][] output = new short[channels][];
            for (int channel = 0; channel < channels; channel++)
            {
                output[channel] = new short[framesToWrite];
            }

            short[][] framePcm = new short[channels][];
            for (int channel = 0; channel < channels; channel++)
            {
                framePcm[channel] = new short[superframeSamples];
            }

            byte[] frame = new byte[superframeBytes];
            long decodedPosition = 0;

            for (int index = 0; index < superframeCount && decodedPosition < skip + framesToWrite; index++)
            {
                Buffer.BlockCopy(payload, index * superframeBytes, frame, 0, superframeBytes);
                try
                {
                    decoder.Decode(frame, framePcm);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"ATRAC9: superframe {index} failed for '{info.Name}': {ex.Message}");
                    return null;
                }

                // The first 256 samples are the ATRAC9 encoder delay; the FSB sample count is the
                // intended output length after that delay.
                int copyStart = (int)Math.Max(0, skip - decodedPosition);
                int copyEnd = (int)Math.Min(superframeSamples, skip + framesToWrite - decodedPosition);
                if (copyEnd > copyStart)
                {
                    int destination = (int)(decodedPosition + copyStart - skip);
                    for (int channel = 0; channel < channels; channel++)
                    {
                        Array.Copy(framePcm[channel], copyStart, output[channel], destination, copyEnd - copyStart);
                    }
                }

                decodedPosition += superframeSamples;
            }

            int frames = framesToWrite;
            int bytes = frames * channels * 2;
            byte[] pcm = new byte[bytes];
            int offset = 0;
            for (int frameIndex = 0; frameIndex < frames; frameIndex++)
            {
                for (int channel = 0; channel < channels; channel++)
                {
                    short sample = output[channel][frameIndex];
                    pcm[offset++] = (byte)(sample & 0xFF);
                    pcm[offset++] = (byte)((sample >> 8) & 0xFF);
                }
            }

            int rate = config.SampleRate > 0 ? config.SampleRate : info.Frequency;
            byte[] header = CreateWavHeader(pcm.Length, rate, channels, 16, false);
            byte[] wav = new byte[header.Length + pcm.Length];
            Buffer.BlockCopy(header, 0, wav, 0, header.Length);
            Buffer.BlockCopy(pcm, 0, wav, header.Length, pcm.Length);
            return wav;
        }

        /// <summary>
        /// Reads the sub-sound's declared payload from its container.
        /// </summary>
        /// <param name="info">The sub-sound whose <see cref="AudioInfo.DataOffset"/> and
        /// <see cref="AudioInfo.DataLength"/> describe the payload.</param>
        /// <returns>The payload bytes, or <c>null</c> when the window lies outside the file.</returns>
        internal static byte[] ReadContainerPayload(AudioInfo info)
        {
            const long MAX_PAYLOAD = 512L * 1024 * 1024;
            if (string.IsNullOrEmpty(info.SourcePath) || info.DataLength == 0 || info.DataLength > MAX_PAYLOAD)
            {
                return null;
            }

            try
            {
                using (var stream = new System.IO.FileStream(info.SourcePath, System.IO.FileMode.Open,
                    System.IO.FileAccess.Read, System.IO.FileShare.Read))
                {
                    long start = info.FileOffset + info.DataOffset;
                    if (start < 0 || start >= stream.Length)
                    {
                        return null;
                    }

                    int length = (int)Math.Min((long)info.DataLength, stream.Length - start);
                    byte[] buffer = new byte[length];
                    stream.Seek(start, System.IO.SeekOrigin.Begin);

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

                    if (read != buffer.Length)
                    {
                        Array.Resize(ref buffer, read);
                    }

                    return buffer;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"ReadContainerPayload: {info.Name}: {ex.Message}");
                return null;
            }
        }

        #endregion
    }
}
