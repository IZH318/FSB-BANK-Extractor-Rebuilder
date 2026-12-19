/**
 * @file Utilities.Opus.cs
 * @brief Partial of the Utilities helper class: in-house decoding of FSB5 Opus (codec 17) audio.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * FSB5 stores Opus as a sequence of 2-byte little-endian packet lengths followed by the packet payload, so the
 * packets can be handed straight to libopus. The architecture-specific copy is preferred
 * (runtime\opus\<arch>\opus.dll) because the FSBank tool only ships an x64 library; the FSBank copy
 * (runtime\fmod\fsbank\opus.dll) remains as a fallback for x64 builds. libopus is BSD 3-Clause;
 * see LICENSES\OPUS_LICENSE.txt.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: libopus
 *  - Last Update: 2026-12-15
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
        /// <summary>
        /// Set once the "libopus could not be loaded" message has been reported, so retrying the load on each
        /// sub-sound does not add one identical line per sample to the failure list.
        /// </summary>
        private static bool _opusFailureReported;
        private static readonly object OpusLibraryLock = new object();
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

            // A payload this large is a corrupt header rather than an Opus sub-sound, and it is held in one buffer,
            // so it is rejected before anything is allocated - same limit the other decoders apply.
            const long MaxPayload = 512L * 1024 * 1024;
            if (info.DataLength > MaxPayload)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Opus: '{info.Name}' declares a {info.DataLength}-byte payload, above the {MaxPayload}-byte limit.");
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

                // The decoded length is bounded as well. The declared length is the intended audio and the only
                // surplus libopus emits is the encoder pre-skip, so the ceiling allows two maximum-length frames of
                // that slack. A stream that declares nothing is bounded by what its packets can physically expand to:
                // every packet costs at least its two-byte length prefix, and one packet decodes to at most
                // OpusMaxFrameSamples frames per channel. Both bounds are clamped to what a single List<short> can
                // hold, so a declared length is never truncated by an arbitrary cap.
                long declaredSampleCeiling = info.LengthPcm > 0
                    ? (long)info.LengthPcm * sampleRate / (info.Frequency > 0 ? info.Frequency : sampleRate)
                        + 2L * OpusMaxFrameSamples
                    : (long)(payload.Length / 2 + 1) * OpusMaxFrameSamples;
                long sampleCeiling = Math.Min(declaredSampleCeiling * channels, int.MaxValue);
                sampleCeiling = Math.Max(sampleCeiling, (long)OpusMaxFrameSamples * channels);

                int position = layout.HeaderBytes;
                int silentFrameSamples = Math.Min(OpusMaxFrameSamples, sampleRate * OpusDefaultFrameMilliseconds / 1000);
                int invalidPackets = 0;
                while (position + 2 <= payload.Length && samples.Count < sampleCeiling)
                {
                    int packetLength = payload[position] | (payload[position + 1] << 8);
                    position += 2;
                    if (position + packetLength > payload.Length)
                    {
                        // The declared packet runs past the payload: the stream is truncated, not a clean end.
                        invalidPackets++;
                        break;
                    }

                    if (packetLength == 0)
                    {
                        // FSB5 pads each sub-sound's data window to a 32-byte boundary with zero bytes. Those
                        // trailing bytes also parse as zero-length packets, but they are alignment padding, not
                        // DTX: synthesising them adds silence at the end, and ResolveOpusPreSkip then trims the
                        // same number of real frames from the front. Stop when only padding remains.
                        if (IsAllZero(payload, position, payload.Length - position))
                        {
                            break;
                        }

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
                        // A decoder error means the rest of the stream cannot be trusted; the partial buffer must
                        // not be returned as a successful WAV (CELT applies the same rule).
                        invalidPackets++;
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

                if (invalidPackets > 0)
                {
                    RecordDiagnostic(string.Format(
                        "Opus decode stopped after {0} invalid packet(s) for '{1}'; the WAV was not written.",
                        invalidPackets,
                        info.Name));
                    return null;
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

                // Keep the container's loop points: without the smpl chunk a rebuilt Opus sound plays once and stops.
                // The points are stored in the container's rate domain while the decoded frames are in the decoder's,
                // so they are converted the same way the declared length and the pre-skip are.
                frames = samples.Count / channels;
                int loopContainerRate = info.Frequency;
                int loopDecodeRate = sampleRate;
                uint loopStartSample = ScaleOpusLoopPoint(info.LoopStartSamples, loopContainerRate, loopDecodeRate);
                uint loopEndSample = ScaleOpusLoopPoint(info.LoopEndSamples, loopContainerRate, loopDecodeRate);

                var loopInfo = info;
                loopInfo.LoopStartSamples = loopStartSample;
                loopInfo.LoopEndSamples = loopEndSample;
                ResolveWavLoopSamples(loopInfo, frames, out uint? loopStart, out uint? loopEnd);

                short[] pcmSamples = samples.ToArray();
                int pcmBytesLength = pcmSamples.Length * 2;
                byte[] header = CreateWavHeader(pcmBytesLength, sampleRate, channels, 16, false, loopStart, loopEnd);
                byte[] wav = new byte[header.Length + pcmBytesLength];
                Buffer.BlockCopy(header, 0, wav, 0, header.Length);
                Buffer.BlockCopy(pcmSamples, 0, wav, header.Length, pcmBytesLength);
                return wav;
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
        /// Reports whether a byte range contains only zero bytes.
        /// </summary>
        /// <param name="data">Buffer to inspect. Must not be <c>null</c>.</param>
        /// <param name="offset">First byte to inspect.</param>
        /// <param name="count">Number of bytes to inspect.</param>
        /// <returns><c>true</c> when every byte in the range is zero.</returns>
        /// <remarks>
        /// FSB5 stores each sub-sound's data in a 32-byte aligned window and pads the tail with zeroes.
        /// A zero-length Opus packet and the alignment padding have the same two-byte shape, so the decoder
        /// treats a zero-length packet as padding only when every byte after it is zero as well; a real DTX
        /// packet in the middle of the stream is followed by actual packet data.
        /// </remarks>
        private static bool IsAllZero(byte[] data, int offset, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (data[offset + i] != 0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Converts one loop point from the container's sample rate to the decoder's.
        /// </summary>
        /// <param name="sample">Loop point in the container's rate domain.</param>
        /// <param name="containerRate">Sample rate the container declares, or 0 when it declares none.</param>
        /// <param name="decodeRate">Sample rate the decoder runs at.</param>
        /// <returns>The loop point in the decoder's rate domain.</returns>
        /// <remarks>
        /// A container that declares no rate carries its points in the decode domain already, so the conversion is the
        /// identity. The result is clamped to the uint range, and the caller clamps it to the produced audio.
        /// </remarks>
        private static uint ScaleOpusLoopPoint(uint sample, int containerRate, int decodeRate)
        {
            if (sample == 0 || containerRate <= 0 || decodeRate <= 0 || containerRate == decodeRate)
            {
                return sample;
            }

            long scaled = (long)sample * decodeRate / containerRate;
            if (scaled < 0)
            {
                return 0;
            }

            return scaled > uint.MaxValue ? uint.MaxValue : (uint)scaled;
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
        #region Native Library Loading
        /// <summary>
        /// Loads libopus and resolves its decoder entry points, once per process.
        /// </summary>
        /// <returns><c>true</c> when the decoder is available.</returns>
        /// <remarks>
        /// The architecture-specific folder is tried first: the FSBank tool ships an x64 library only, and a
        /// 32-bit process cannot load it (LoadLibraryW fails with ERROR_BAD_EXE_FORMAT). A candidate whose PE
        /// header declares the other bitness is skipped with a diagnostic instead of being handed to the loader.
        /// </remarks>
        private static bool EnsureOpusDecoder()
        {
            // Two worker threads can decode the first Opus sub-sound at the same time; without the lock one of
            // them can observe _opusProbed set but the delegates still null and report the decoder as missing.
            lock (OpusLibraryLock)
            {
                if (_opusProbed)
                {
                    return _opusCreate != null;
                }

                _opusProbed = true;

                string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
                string archFolder = ArchFolderNameForOpus();
                string[] candidates =
                {
                    Path.Combine(baseDirectory, "runtime", "opus", archFolder, "opus.dll"),
                    Path.Combine(baseDirectory, "runtime", "fmod", "fsbank", "opus.dll"),
                    Path.Combine(baseDirectory, "runtime", "fsbank", "opus.dll"),
                    Path.Combine(baseDirectory, "opus.dll")
                };

                bool sawForeignArchitecture = false;
                foreach (string candidate in candidates)
                {
                    if (!File.Exists(candidate))
                    {
                        continue;
                    }

                    if (!IsOpusLibraryArchitectureCompatible(candidate))
                    {
                        sawForeignArchitecture = true;
                        System.Diagnostics.Debug.WriteLine(
                            $"Opus: '{candidate}' does not match the {archFolder} process and is skipped.");
                        continue;
                    }

                    IntPtr module = LoadLibraryW(candidate);
                    if (module == IntPtr.Zero)
                    {
                        continue;
                    }

                    IntPtr createPtr = GetProcAddress(module, "opus_decoder_create");
                    IntPtr decodePtr = GetProcAddress(module, "opus_decode");
                    IntPtr destroyPtr = GetProcAddress(module, "opus_decoder_destroy");
                    if (createPtr == IntPtr.Zero || decodePtr == IntPtr.Zero || destroyPtr == IntPtr.Zero)
                    {
                        // A candidate without the required entry points must be released: the old code published it
                        // to the static field and continued, keeping one HMODULE per bad candidate for the process.
                        System.Diagnostics.Debug.WriteLine($"Opus: '{candidate}' lacks a required entry point and is released.");
                        FreeLibrary(module);
                        continue;
                    }

                    _opusModule = module;
                    _opusCreate = (OpusDecoderCreate)Marshal.GetDelegateForFunctionPointer(createPtr, typeof(OpusDecoderCreate));
                    _opusDecode = (OpusDecode)Marshal.GetDelegateForFunctionPointer(decodePtr, typeof(OpusDecode));
                    _opusDestroy = (OpusDecoderDestroy)Marshal.GetDelegateForFunctionPointer(destroyPtr, typeof(OpusDecoderDestroy));

                    // The multistream entry points are optional: without them the caller reports a diagnostic for a
                    // multichannel payload instead of decoding it as if it were one or two streams.
                    IntPtr multistreamCreatePtr = GetProcAddress(module, "opus_multistream_decoder_create");
                    IntPtr multistreamDecodePtr = GetProcAddress(module, "opus_multistream_decode");
                    IntPtr multistreamDestroyPtr = GetProcAddress(module, "opus_multistream_decoder_destroy");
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

                // The probe flag is cleared again on failure so a transient cause (the DLL momentarily locked by a
                // copy or a scanner, or a file that appears later in the session) is retried instead of disabling
                // Opus for the whole process. The message itself is reported once per process: retrying the load
                // must not add one identical line to the failure list per sub-sound.
                if (!_opusFailureReported)
                {
                    _opusFailureReported = true;
                    RecordDiagnostic(string.Format(
                        "libopus could not be loaded: no {0} opus.dll was found. Place it at runtime\\opus\\{0}\\opus.dll " +
                        "(FMOD install: api\\fsbank\\lib\\{0}\\opus.dll).{1}",
                        archFolder,
                        sawForeignArchitecture ? " A candidate was present but targeted the other architecture." : string.Empty));
                }

                _opusProbed = false;
                return false;
            }
        }

        #endregion
        #region Library Architecture Compatibility
        /// <summary>
        /// Returns whether a native library's PE header matches the bitness of this process.
        /// </summary>
        /// <param name="path">The candidate library.</param>
        /// <returns>
        /// <c>false</c> only when the file is a PE image whose machine field declares the other architecture;
        /// a file that cannot be read as a PE image is left to <c>LoadLibraryW</c> to judge.
        /// </returns>
        private static bool IsOpusLibraryArchitectureCompatible(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader reader = new BinaryReader(fs))
                {
                    if (fs.Length < 0x40)
                    {
                        return true;
                    }

                    fs.Position = 0x3C;
                    int peOffset = reader.ReadInt32();
                    if (peOffset <= 0 || peOffset + 6 > fs.Length)
                    {
                        return true;
                    }

                    fs.Position = peOffset;
                    if (reader.ReadUInt32() != 0x00004550) // "PE\0\0"
                    {
                        return true;
                    }

                    ushort machine = reader.ReadUInt16();
                    bool libraryIs64Bit = machine == 0x8664 || machine == 0xAA64; // AMD64 / ARM64
                    bool libraryIs32Bit = machine == 0x014C;                     // I386
                    if (!libraryIs64Bit && !libraryIs32Bit)
                    {
                        return true;
                    }

                    return libraryIs64Bit == Environment.Is64BitProcess;
                }
            }
            catch (Exception)
            {
                return true;
            }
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
