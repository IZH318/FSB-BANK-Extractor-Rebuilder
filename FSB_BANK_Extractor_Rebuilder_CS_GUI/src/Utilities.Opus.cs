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
 *  - Last Update: 2026-11-14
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

        /// <summary>
        /// Frame duration assumed for a zero-length (DTX) packet seen before any packet has been decoded: 20 ms,
        /// the duration of nearly every FSB5 Opus frame.
        /// </summary>
        private const int OpusDefaultFrameMilliseconds = 20;

        /// <summary>Rate the Opus pre-skip is expressed at, independent of the decode rate.</summary>
        private const int OpusPreSkipRate = 48000;

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr OpusDecoderCreate(int sampleRate, int channels, out int error);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OpusDecode(IntPtr decoder, byte[] data, int length, short[] pcm, int frameSize, int decodeFec);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void OpusDecoderDestroy(IntPtr decoder);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr OpusMultistreamDecoderCreate(int sampleRate, int channels, int streams,
            int coupledStreams, byte[] mapping, out int error);

        private static IntPtr _opusModule;
        private static bool _opusProbed;
        private static OpusDecoderCreate _opusCreate;
        private static OpusDecode _opusDecode;
        private static OpusDecoderDestroy _opusDestroy;
        private static OpusMultistreamDecoderCreate _opusMultistreamCreate;
        private static OpusDecode _opusMultistreamDecode;
        private static OpusDecoderDestroy _opusMultistreamDestroy;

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

            OpusStreamLayout layout = new OpusStreamLayout();
            if (channels > 2)
            {
                // A multistream payload cannot be handed to the single-stream entry points: libopus would either
                // reject it or return one stream's channels as if they were the whole layout, which is silent
                // garbage rather than audio. Both failure paths below therefore stop the decode and say why.
                if (_opusMultistreamCreate == null || _opusMultistreamDecode == null || _opusMultistreamDestroy == null)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"Opus: '{info.Name}' has {channels} channels but the loaded libopus exports no multistream decoder.");
                    return null;
                }

                layout = ResolveOpusStreamLayout(payload, channels, sampleRate);
                if (layout.Mapping == null)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"Opus: '{info.Name}' needs a multistream mapping for {channels} channels, but {layout.Problem}.");
                    return null;
                }
            }

            IntPtr decoder = IntPtr.Zero;
            OpusDecode decode = _opusDecode;
            OpusDecoderDestroy destroy = _opusDestroy;
            int error;
            try
            {
                if (channels > 2)
                {
                    decoder = _opusMultistreamCreate(sampleRate, channels, layout.Streams, layout.CoupledStreams,
                        layout.Mapping, out error);
                    decode = _opusMultistreamDecode;
                    destroy = _opusMultistreamDestroy;
                }
                else
                {
                    decoder = _opusCreate(sampleRate, channels, out error);
                }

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

                int position = layout.HeaderBytes;
                int silentFrameSamples = Math.Min(OpusMaxFrameSamples, sampleRate * OpusDefaultFrameMilliseconds / 1000);
                while (position + 2 <= payload.Length)
                {
                    int packetLength = payload[position] | (payload[position + 1] << 8);
                    position += 2;
                    if (position + packetLength > payload.Length)
                    {
                        break;
                    }

                    if (packetLength == 0)
                    {
                        // A zero-length packet is discontinuous transmission, not the end of the stream: it stands
                        // for one silent frame of the stream's own duration. libopus synthesises that frame when it
                        // is handed no data, which keeps its state consistent; the samples are then zeroed so the
                        // output is the silence the packet actually means.
                        int concealed = decode(decoder, null, 0, frame, silentFrameSamples, 0);
                        if (concealed <= 0)
                        {
                            concealed = silentFrameSamples;
                        }

                        Array.Clear(frame, 0, concealed * channels);
                        for (int i = 0; i < concealed * channels; i++)
                        {
                            samples.Add(frame[i]);
                        }

                        continue;
                    }

                    if (packet.Length < packetLength)
                    {
                        packet = new byte[packetLength];
                    }

                    Buffer.BlockCopy(payload, position, packet, 0, packetLength);
                    position += packetLength;

                    int decoded = decode(decoder, packet, packetLength, frame, OpusMaxFrameSamples, 0);
                    if (decoded <= 0)
                    {
                        break;
                    }

                    // The next silent packet is as long as the packets around it, so this is the duration to use.
                    silentFrameSamples = decoded;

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
                int skip = ResolveOpusPreSkip(info, sampleRate, frames, layout.PreSkip);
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
                    destroy(decoder);
                }
            }
        }

        #endregion
        #region OpusHead Layout, Payload Probing & Decoder Helpers
        /// <summary>
        /// Returns the number of frames to drop from the front of the decoded audio so it starts where the container
        /// says it does.
        /// </summary>
        /// <param name="info">Sub-sound metadata supplying the declared length and the container rate.</param>
        /// <param name="sampleRate">Rate the audio was decoded at.</param>
        /// <param name="frames">Frames per channel that were decoded.</param>
        /// <param name="headerPreSkip">Pre-skip read from an <c>OpusHead</c> header, already in the decode domain, or 0.</param>
        /// <returns>The frames to drop, never more than were decoded.</returns>
        /// <remarks>
        /// <c>LengthPcm</c> is expressed at the container's rate while the decode runs at
        /// <paramref name="sampleRate"/>, which is 48 kHz whenever the container names a rate libopus cannot
        /// produce. The declared length is therefore converted into the decode domain first; comparing it with the
        /// decoded frame count directly treated a 44.1 kHz declaration as if it were 48 kHz audio and discarded
        /// roughly nine percent of the real audio. With both sides in the same domain the surplus over the
        /// declaration is exactly the encoder pre-skip, and it is removed once, here.
        /// </remarks>
        private static int ResolveOpusPreSkip(AudioInfo info, int sampleRate, int frames, int headerPreSkip)
        {
            if (headerPreSkip > 0)
            {
                return Math.Min(headerPreSkip, frames);
            }

            long declared = info.LengthPcm;
            if (declared <= 0)
            {
                return 0;
            }

            // A container cannot declare a rate, so a zero rate can only mean "unknown": the decode rate is then the
            // best available domain and the conversion is the identity.
            int containerRate = info.Frequency > 0 ? info.Frequency : sampleRate;
            long declaredInDecodeDomain = declared * sampleRate / containerRate;
            if (declaredInDecodeDomain <= 0 || frames <= declaredInDecodeDomain)
            {
                return 0;
            }

            return (int)(frames - declaredInDecodeDomain);
        }

        /// <summary>
        /// Multistream layout libopus needs to decode a packet stream with more than two channels.
        /// </summary>
        private sealed class OpusStreamLayout
        {
            /// <summary>
            /// Bytes of identification header in front of the first packet, or 0 when the stream has none.
            /// </summary>
            public int HeaderBytes;

            /// <summary>
            /// Total number of streams in a packet, coupled and uncoupled together.
            /// </summary>
            public int Streams;

            /// <summary>
            /// Number of those streams that carry two channels.
            /// </summary>
            public int CoupledStreams;

            /// <summary>
            /// One stream index per channel, or <c>null</c> when no layout could be derived.
            /// </summary>
            public byte[] Mapping;

            /// <summary>
            /// Pre-skip declared by the header, converted into the decode domain, or 0.
            /// </summary>
            public int PreSkip;

            /// <summary>
            /// Why the layout could not be derived, or <c>null</c>.
            /// </summary>
            public string Problem;
        }

        /// <summary>
        /// Derives the multistream layout of a payload with more than two channels.
        /// </summary>
        /// <param name="payload">The sub-sound payload.</param>
        /// <param name="channels">Channel count the container declares.</param>
        /// <param name="sampleRate">Rate the packets will be decoded at.</param>
        /// <returns>The layout; <see cref="OpusStreamLayout.Mapping"/> is <c>null</c> when none applies.</returns>
        /// <remarks>
        /// The mapping has to come from the stream: an Opus packet carries no layout of its own, so a multistream
        /// payload is only decodable when it starts with the <c>OpusHead</c> identification header that describes it.
        /// FSB5 stores bare length-prefixed packets, so a multichannel sample usually has no such header; the caller
        /// then reports the missing mapping instead of guessing one and producing garbage.
        /// </remarks>
        private static OpusStreamLayout ResolveOpusStreamLayout(byte[] payload, int channels, int sampleRate)
        {
            var layout = new OpusStreamLayout();
            if (!HasOpusHead(payload))
            {
                layout.Problem = "its payload carries no OpusHead identification header to describe the mapping";
                return layout;
            }

            TryReadOpusHead(payload, channels, sampleRate, layout);
            return layout;
        }

        /// <summary>
        /// Returns whether a payload starts with an <c>OpusHead</c> identification header.
        /// </summary>
        /// <param name="payload">The sub-sound payload.</param>
        /// <returns><c>true</c> when the payload is at least 19 bytes and starts with the
        /// eight-byte OpusHead magic.</returns>
        private static bool HasOpusHead(byte[] payload)
        {
            return payload.Length >= 19
                && payload[0] == (byte)'O' && payload[1] == (byte)'p' && payload[2] == (byte)'u' && payload[3] == (byte)'s'
                && payload[4] == (byte)'H' && payload[5] == (byte)'e' && payload[6] == (byte)'a' && payload[7] == (byte)'d';
        }

        /// <summary>
        /// Reads an <c>OpusHead</c> identification header into <paramref name="layout"/>.
        /// </summary>
        /// <param name="payload">The sub-sound payload; <see cref="HasOpusHead"/> must have matched.</param>
        /// <param name="channels">Channel count the container declares.</param>
        /// <param name="sampleRate">Rate the packets will be decoded at.</param>
        /// <param name="layout">Layout to fill in.</param>
        /// <returns><c>true</c> when the header yields a usable layout.</returns>
        private static bool TryReadOpusHead(byte[] payload, int channels, int sampleRate, OpusStreamLayout layout)
        {
            const int FixedHeaderSize = 19;
            const int MinimumHeaderSize = 21;

            int headerChannels = payload[9];
            int mappingFamily = payload[18];
            if (headerChannels < 1 || headerChannels > 255)
            {
                layout.Problem = "its OpusHead header declares no channels";
                return false;
            }

            int headerBytes = mappingFamily == 0 ? FixedHeaderSize : MinimumHeaderSize + headerChannels;
            if (headerChannels != channels || payload.Length < headerBytes)
            {
                layout.Problem = "its OpusHead header disagrees with the container's channel count";
                return false;
            }

            if (mappingFamily == 0)
            {
                layout.Problem = $"its OpusHead header declares the single-stream mapping family for {channels} channels";
                return false;
            }

            int streams = payload[19];
            int coupledStreams = payload[20];
            if (streams < 1 || coupledStreams > streams || streams + coupledStreams > 255)
            {
                layout.Problem = "its OpusHead header declares an impossible stream layout";
                return false;
            }

            // A mapping value names a half-stream: a coupled stream s owns the values 2s and 2s + 1, an uncoupled
            // one owns coupled + s, so the legal range is 0..streams + coupled - 1 (255 marks a muted channel).
            int mappingLimit = streams + coupledStreams;
            var mapping = new byte[headerChannels];
            for (int channel = 0; channel < headerChannels; channel++)
            {
                int stream = payload[MinimumHeaderSize + channel];
                if (stream >= mappingLimit && stream != 255)
                {
                    layout.Problem = "its OpusHead header maps a channel to a stream that does not exist";
                    return false;
                }

                mapping[channel] = (byte)stream;
            }

            // A mapping family 1 header must describe exactly the channels its streams can carry.
            if (mappingFamily == 1 && headerChannels != streams + coupledStreams)
            {
                layout.Problem = "its OpusHead mapping family 1 header has a channel count no stream layout can carry";
                return false;
            }

            // The header states the pre-skip at 48 kHz whatever rate the packets are decoded at.
            int headerPreSkip = payload[10] | (payload[11] << 8);
            layout.HeaderBytes = headerBytes;
            layout.Streams = streams;
            layout.CoupledStreams = coupledStreams;
            layout.Mapping = mapping;
            layout.PreSkip = (int)((long)headerPreSkip * sampleRate / OpusPreSkipRate);
            return true;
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

                // The multistream entry points are optional: without them the caller reports a diagnostic for a
                // multichannel payload instead of decoding it as if it were one or two streams.
                IntPtr multistreamCreatePtr = GetProcAddress(_opusModule, "opus_multistream_decoder_create");
                IntPtr multistreamDecodePtr = GetProcAddress(_opusModule, "opus_multistream_decode");
                IntPtr multistreamDestroyPtr = GetProcAddress(_opusModule, "opus_multistream_decoder_destroy");
                if (multistreamCreatePtr != IntPtr.Zero && multistreamDecodePtr != IntPtr.Zero && multistreamDestroyPtr != IntPtr.Zero)
                {
                    _opusMultistreamCreate = (OpusMultistreamDecoderCreate)Marshal.GetDelegateForFunctionPointer(
                        multistreamCreatePtr, typeof(OpusMultistreamDecoderCreate));
                    _opusMultistreamDecode = (OpusDecode)Marshal.GetDelegateForFunctionPointer(
                        multistreamDecodePtr, typeof(OpusDecode));
                    _opusMultistreamDestroy = (OpusDecoderDestroy)Marshal.GetDelegateForFunctionPointer(
                        multistreamDestroyPtr, typeof(OpusDecoderDestroy));
                }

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
