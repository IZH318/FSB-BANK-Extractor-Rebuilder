/**
 * @file Utilities.Opus.cs
 * @brief Partial of the Utilities helper class: in-house decoding of FSB5 Opus (codec 17) audio.
 *
 * @details
 * FSB5 stores Opus as a sequence of 2-byte little-endian packet lengths followed by the packet payload, so the
 * packets can be handed straight to libopus. The bundled FSBank tool ships libopus (runtime\fmod\fsbank\opus.dll),
 * which exports the decoder entry points alongside the encoder, so the decoder is loaded from there at runtime.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: libopus
 *  - Last Update: 2026-11-13
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region FSB5 Opus Decoding

        #region Constants, Delegates & Decoder State
        /// <summary>Sample rates libopus can decode at.</summary>
        private static readonly int[] OpusDecoderRates = { 8000, 12000, 16000, 24000, 48000 };

        /// <summary>Largest frame libopus emits per channel (120 ms at 48 kHz).</summary>
        private const int OpusMaxFrameSamples = 5760;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr OpusDecoderCreate(int sampleRate, int channels, out int error);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OpusDecode(IntPtr decoder, byte[] data, int length, short[] pcm, int frameSize, int decodeFec);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void OpusDecoderDestroy(IntPtr decoder);

        private static IntPtr _opusModule;
        private static bool _opusProbed;
        private static OpusDecoderCreate _opusCreate;
        private static OpusDecode _opusDecode;
        private static OpusDecoderDestroy _opusDestroy;

        #endregion
        #region Public WAV Decode Entry
        /// <summary>
        /// Decodes an FSB5 Opus payload into a PCM16 WAV file.
        /// </summary>
        /// <param name="info">Sub-sound metadata (source window, channels, sample rate).</param>
        /// <returns>The decoded WAV bytes, or <c>null</c> when libopus is unavailable or the payload cannot be read.</returns>
        public static byte[] TryDecodeOpusToWav(AudioInfo info)
        {
            if (string.IsNullOrEmpty(info.SourcePath) || info.DataLength == 0)
            {
                return null;
            }

            if (!EnsureOpusDecoder())
            {
                return null;
            }

            byte[] payload;
            try
            {
                using (FileStream fs = new FileStream(info.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    long start = info.FileOffset + info.DataOffset;
                    if (start < 0 || start >= fs.Length)
                    {
                        return null;
                    }

                    int available = (int)Math.Min((long)info.DataLength, fs.Length - start);
                    if (available <= 0)
                    {
                        return null;
                    }

                    payload = new byte[available];
                    fs.Seek(start, SeekOrigin.Begin);
                    int read = 0;
                    while (read < available)
                    {
                        int n = fs.Read(payload, read, available - read);
                        if (n <= 0)
                        {
                            return null;
                        }

                        read += n;
                    }
                }
            }
            catch (Exception ex)
            {
                // A read failure used to be indistinguishable from "libopus is missing" and from a malformed payload;
                // the message is what tells them apart when a user reports a silent Opus sample.
                System.Diagnostics.Debug.WriteLine($"Opus: cannot read payload of '{info.Name}': {ex.Message}");
                return null;
            }

            int channels = info.Channels > 0 ? info.Channels : 1;
            int sampleRate = NormalizeOpusRate(info.Frequency);

            IntPtr decoder = IntPtr.Zero;
            int error;
            try
            {
                decoder = _opusCreate(sampleRate, channels, out error);
                if (decoder == IntPtr.Zero || error != 0)
                {
                    return null;
                }

                // The decoded length is not known in advance. Sizing the list from the payload assumed four samples per
                // byte, which overflowed for a large payload and reserved far more than the audio needs, so the
                // preallocation is capped and the list grows on demand.
                const int MaxPreallocatedSamples = 1 << 20;
                int initialCapacity = (int)Math.Min((long)payload.Length * 4, MaxPreallocatedSamples);
                var samples = new List<short>(initialCapacity);
                var frame = new short[OpusMaxFrameSamples * channels];
                var packet = new byte[0];

                int position = 0;
                while (position + 2 <= payload.Length)
                {
                    int packetLength = payload[position] | (payload[position + 1] << 8);
                    position += 2;
                    if (packetLength <= 0 || position + packetLength > payload.Length)
                    {
                        break;
                    }

                    if (packet.Length < packetLength)
                    {
                        packet = new byte[packetLength];
                    }

                    Buffer.BlockCopy(payload, position, packet, 0, packetLength);
                    position += packetLength;

                    int decoded = _opusDecode(decoder, packet, packetLength, frame, OpusMaxFrameSamples, 0);
                    if (decoded <= 0)
                    {
                        break;
                    }

                    int values = decoded * channels;
                    for (int i = 0; i < values; i++)
                    {
                        samples.Add(frame[i]);
                    }
                }

                if (samples.Count == 0)
                {
                    return null;
                }

                // Opus carries an encoder pre-skip at the start. The container declares the real playback length,
                // so the surplus frames are dropped from the front to line the audio up with the declaration.
                int frames = samples.Count / channels;
                int declared = (int)Math.Min(int.MaxValue, info.LengthPcm);
                int skip = declared > 0 && frames > declared ? frames - declared : 0;
                if (skip > 0)
                {
                    samples.RemoveRange(0, skip * channels);
                }

                if (samples.Count == 0)
                {
                    return null;
                }

                return CreateOpusWav(samples.ToArray(), channels, sampleRate);
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                if (decoder != IntPtr.Zero)
                {
                    _opusDestroy(decoder);
                }
            }
        }

        #endregion
        #region Sample Rate Normalization
        /// <summary>
        /// Returns the FSB sample rate when libopus accepts it, otherwise 48 kHz (Opus' native rate).
        /// </summary>
        /// <param name="rate">Rate declared by the container.</param>
        /// <returns>A rate libopus can decode at.</returns>
        private static int NormalizeOpusRate(int rate)
        {
            for (int i = 0; i < OpusDecoderRates.Length; i++)
            {
                if (OpusDecoderRates[i] == rate)
                {
                    return rate;
                }
            }

            return 48000;
        }

        #endregion
        #region Opus WAV Output Helper
        /// <summary>
        /// Builds a PCM16 WAV file from decoded interleaved samples.
        /// </summary>
        /// <param name="samples">Interleaved PCM16 samples.</param>
        /// <param name="channels">Channel count.</param>
        /// <param name="sampleRate">Sample rate in hertz.</param>
        /// <returns>Complete WAV bytes.</returns>
        private static byte[] CreateOpusWav(short[] samples, int channels, int sampleRate)
        {
            int dataBytes = samples.Length * 2;
            byte[] wav = new byte[44 + dataBytes];
            using (var ms = new MemoryStream(wav, true))
            using (var writer = new BinaryWriter(ms))
            {
                writer.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
                writer.Write(36 + dataBytes);
                writer.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
                writer.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                writer.Write(16);
                writer.Write((short)1);
                writer.Write((short)channels);
                writer.Write(sampleRate);
                writer.Write(sampleRate * channels * 2);
                writer.Write((short)(channels * 2));
                writer.Write((short)16);
                writer.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
                writer.Write(dataBytes);

                for (int i = 0; i < samples.Length; i++)
                {
                    writer.Write(samples[i]);
                }
            }

            return wav;
        }

        #endregion
        #region Native Library Loading
        /// <summary>
        /// Loads libopus and resolves its decoder entry points, once per process.
        /// </summary>
        /// <returns><c>true</c> when the decoder is available.</returns>
        private static bool EnsureOpusDecoder()
        {
            if (_opusProbed)
            {
                return _opusCreate != null;
            }

            _opusProbed = true;

            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDirectory, "runtime", "fmod", "fsbank", "opus.dll"),
                Path.Combine(baseDirectory, "runtime", "fsbank", "opus.dll"),
                Path.Combine(baseDirectory, "runtime", "opus", ArchFolderNameForOpus(), "opus.dll"),
                Path.Combine(baseDirectory, "opus.dll")
            };

            foreach (string candidate in candidates)
            {
                if (!File.Exists(candidate))
                {
                    continue;
                }

                _opusModule = LoadLibraryW(candidate);
                if (_opusModule == IntPtr.Zero)
                {
                    continue;
                }

                IntPtr createPtr = GetProcAddress(_opusModule, "opus_decoder_create");
                IntPtr decodePtr = GetProcAddress(_opusModule, "opus_decode");
                IntPtr destroyPtr = GetProcAddress(_opusModule, "opus_decoder_destroy");
                if (createPtr == IntPtr.Zero || decodePtr == IntPtr.Zero || destroyPtr == IntPtr.Zero)
                {
                    continue;
                }

                _opusCreate = (OpusDecoderCreate)Marshal.GetDelegateForFunctionPointer(createPtr, typeof(OpusDecoderCreate));
                _opusDecode = (OpusDecode)Marshal.GetDelegateForFunctionPointer(decodePtr, typeof(OpusDecode));
                _opusDestroy = (OpusDecoderDestroy)Marshal.GetDelegateForFunctionPointer(destroyPtr, typeof(OpusDecoderDestroy));
                return true;
            }

            return false;
        }

        #endregion
        #region Module Folder Helper
        /// <summary>
        /// Returns the architecture folder name libopus builds are stored under.
        /// </summary>
        /// <returns>"x64" or "x86".</returns>
        private static string ArchFolderNameForOpus()
        {
            return Environment.Is64BitProcess ? "x64" : "x86";
        }

        #endregion
        #endregion
    }
}
