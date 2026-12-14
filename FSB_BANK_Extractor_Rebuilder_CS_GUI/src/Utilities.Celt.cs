/**
 * @file Utilities.Celt.cs
 * @brief Partial of the Utilities helper class: in-house decoding of legacy FSB3/FSB4 CELT sub-sounds.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. FMOD cannot open FSB3/FSB4 containers at all, and its current
 * build carries no CELT decoder, so legacy CELT payloads used to be handed to the bundled vgmstream build. Those
 * payloads are a simple framed stream (frame magic, length, raw libcelt block) and the shipped libcelt builds -
 * the same libraries vgmstream itself links - can be driven directly, so the payload is decoded in-process here and
 * vgmstream remains the fallback for anything this cannot cover.
 *
 * The bitstream comes in two flavours that are not interchangeable, and a decoder built for the other one can
 * crash. FSB3/4 store the revision in the container (<see cref="AudioInfo.CeltLibVersion"/>); FSB5 stores only
 * codec id 12, so its revision is identified once per container by bounded trial decoding:
 * 0x80000009 = libcelt 0.6.1, 0x80000010 = libcelt 0.11.0.
 *
 * The framed stream layout (marker 0x17C30DF3, 512-sample blocks, revision words
 * 0x80000009/0x80000010) was checked against vgmstream r2168. That is a format and behaviour
 * reference for an implementation written here, not copied source. vgmstream is distributed under
 * the ISC license (LICENSES\VGMSTREAM_LICENSE.txt); libcelt is covered by
 * LICENSES\LIBCELT-0061_LICENSE.txt and LICENSES\LIBCELT-0110_LICENSE.txt.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: libcelt
 *  - Last Update: 2026-12-15
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region Legacy CELT Decoding

        #region Frame Constants & Limits
        /// <summary>
        /// Frame marker (big-endian) that precedes every libcelt block of a legacy FSB CELT stream.
        /// </summary>
        internal const uint CELT_FRAME_MAGIC = 0x17C30DF3;

        /// <summary>
        /// Samples produced by one libcelt block. The libcelt mode is created at the container's declared rate
        /// (32-96 kHz), or at CELT_INTERNAL_RATE when the container declares none.
        /// </summary>
        internal const int CELT_FRAME_SAMPLES = 512;

        /// <summary>
        /// Smallest complete framed block: the 8-byte frame header (marker plus length) and at least one payload
        /// byte. A payload of this length therefore holds at most one CELT frame.
        /// </summary>
        internal const int CELT_MIN_FRAME_BYTES = 9;

        /// <summary>
        /// Rate used for the libcelt mode when the container declares no rate; otherwise the container's own rate
        /// is used for both the decode mode and the WAV header.
        /// </summary>
        private const int CELT_INTERNAL_RATE = 44100;

        /// <summary>
        /// Lowest sample rate a libcelt mode can be created at; anything below it is not a CELT stream.
        /// </summary>
        internal const int CELT_MIN_SAMPLE_RATE = 32000;

        /// <summary>
        /// Highest sample rate a libcelt mode can be created at; anything above it is not a CELT stream.
        /// </summary>
        internal const int CELT_MAX_SAMPLE_RATE = 96000;

        /// <summary>
        /// Largest block seen in practice; a length field beyond this means the stream is not a CELT stream.
        /// </summary>
        private const int CELT_MAX_FRAME_BYTES = 0x200;

        /// <summary>PCM16 output ceiling that keeps a hostile/corrupt payload from requesting gigabytes.</summary>
        /// <remarks>
        /// The caller that wraps the decoded PCM in a WAV holds up to two further copies of the same size, so this
        /// value also bounds that pipeline: 128 MiB here means a few hundred MiB at peak, which the shipping x86 build
        /// can still satisfy for a legitimate sample.
        /// </remarks>
        private const long CELT_MAX_OUTPUT_BYTES = 128L * 1024 * 1024;

        /// <summary>
        /// Largest CELT payload accepted from one sub-sound; a longer one is treated as unreadable metadata.
        /// </summary>
        private const int CELT_MAX_PAYLOAD_BYTES = 64 * 1024 * 1024;

        #endregion
        #region libcelt Bitstream Version Constants
        /// <summary>
        /// libcelt bitstream version 0.6.1 (older FSB4 containers).
        /// </summary>
        internal const uint CELT_LIB_VERSION_0_6_1 = 0x80000009;

        /// <summary>
        /// libcelt bitstream version 0.11.0 (newer FSB4 containers and FSB5).
        /// </summary>
        internal const uint CELT_LIB_VERSION_0_11_0 = 0x80000010;

        /// <summary>
        /// Frames one revision probe decodes per candidate before it decides; bounds the trial decode of a payload
        /// whose revision the container does not store.
        /// </summary>
        internal const int CELT_PROBE_MAX_FRAMES = 64;

        #endregion
        #region Decode Statistics & Revision Helpers
        /// <summary>
        /// Statistics from a bounded CELT decode, used to identify the bitstream revision when FSB5 does not store one.
        /// </summary>
        private struct CeltDecodeStats
        {
            /// <summary>Frames that reached the decoder.</summary>
            public int FramesAttempted;

            /// <summary>Frames the decoder accepted.</summary>
            public int FramesDecoded;

            /// <summary>Frames that failed before a complete decode.</summary>
            public int ErrorFrames;

            /// <summary>Interleaved PCM16 samples produced.</summary>
            public long Samples;

            /// <summary>Sum of squared PCM16 samples.</summary>
            public double SumSquares;

            /// <summary>Largest absolute PCM16 sample.</summary>
            public double Peak;

            /// <summary>RMS of the decoded PCM16 samples, or 0 when nothing decoded.</summary>
            public double Rms
            {
                get { return Samples > 0 ? Math.Sqrt(SumSquares / Samples) : 0; }
            }
        }

        /// <summary>
        /// Reports whether a value is one of the libcelt bitstream revisions this build understands.
        /// </summary>
        public static bool IsCeltLibVersionKnown(uint version)
        {
            return version == CELT_LIB_VERSION_0_6_1 || version == CELT_LIB_VERSION_0_11_0;
        }

        /// <summary>
        /// The revision used when an FSB5 probe cannot decide; 0.11.0 fails more loudly than 0.6.1 when wrong.
        /// </summary>
        public static uint DefaultCeltLibVersion
        {
            get { return CELT_LIB_VERSION_0_11_0; }
        }

        #endregion
        #region Library State & Native Interop
        /// <summary>
        /// Folder under <see cref="RUNTIME_FOLDER_NAME"/> that is searched first for the libcelt builds this
        /// decoder loads.
        /// </summary>
        private const string CELT_FOLDER_NAME = "celt";

        /// <summary>
        /// Folder of the bundled vgmstream build, which also ships libcelt and is used when no dedicated copy exists.
        /// </summary>
        private const string CELT_SHARED_LIBRARY_FOLDER_NAME = "vgmstream";

        private static readonly object CeltLibraryLock = new object();
        private static IntPtr _celtModule0061;
        private static IntPtr _celtModule0110;

        /// <summary>
        /// Set once the arity guard has reported a plain build whose mode-create signature disagrees with the
        /// container, so a whole bank of such samples produces one diagnostic instead of one per sub-sound.
        /// </summary>
        private static bool _celtArityMismatchReported;

        internal static string LastCeltLoadProblem { get; private set; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string lpFileName);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr hModule);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
        private static extern IntPtr GetProcAddress(IntPtr hModule, string lpProcName);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CeltModeCreateWithChannels(int frequency, int channels, int frameSize, out int error);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CeltModeCreate(int frequency, int frameSize, out int error);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CeltDecoderCreate(IntPtr mode);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr CeltDecoderCreateCustom(IntPtr mode, int channels, out int error);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int CeltDecode(IntPtr decoder, byte[] data, int length, short[] pcm);

        /// <summary>
        /// 0.11.0 decode signature: the frame size is part of the call, unlike 0.6.1. Confirmed against the 0.11.0
        /// header (<c>celt_decode(st, data, len, pcm, frame_size)</c>); calling it with four arguments would read a
        /// missing fifth one and crash the process.
        /// </summary>
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int CeltDecodeWithFrameSize(IntPtr decoder, byte[] data, int length, short[] pcm, int frameSize);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void CeltDestroy(IntPtr handle);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int CeltModeInfo(IntPtr mode, int request, out int value);

        /// <summary>
        /// libcelt request id that reports the library's bitstream revision.
        /// </summary>
        private const int CELT_GET_BITSTREAM_VERSION = 2000;

        #endregion
        #region Public Decode Entry Point
        /// <summary>
        /// Decodes a legacy FSB3/FSB4 CELT sub-sound with the bundled libcelt build.
        /// </summary>
        /// <param name="info">The CELT sub-sound to decode. A missing or non-conclusive revision is probed here.</param>
        /// <returns>The decoded WAV bytes, or <c>null</c> when the sample is not CELT, the library is missing or the
        /// decode failed - the caller then keeps its external-tool fallback.</returns>
        /// <remarks>
        /// Only the mono/stereo layouts FSB CELT uses are handled, and the container's own playback rate is written
        /// into the WAV header exactly as the previous external decode did. When the container's revision is not
        /// conclusive, the same libcelt probe used by the parser chooses the decoder before any audio is emitted.
        /// </remarks>
        public static byte[] TryDecodeLegacyCeltToWav(AudioInfo info)
        {
            if (info.SourcePath == null || info.DataLength == 0)
            {
                return null;
            }

            uint version = ResolveCeltDecodeVersion(info);
            if (version != CELT_LIB_VERSION_0_6_1 && version != CELT_LIB_VERSION_0_11_0)
            {
                // Neither the container nor the probe identified a usable bitstream revision.
                return null;
            }

            int channels = info.Channels;
            if (channels < 1 || channels > 2)
            {
                return null;
            }

            try
            {
                byte[] payload = ReadLegacyCeltPayload(info);
                if (payload == null)
                {
                    return null;
                }

                IntPtr module = GetCeltModule(version);
                if (module == IntPtr.Zero)
                {
                    return null;
                }

                int rate = info.Frequency > 0 ? info.Frequency : CELT_INTERNAL_RATE;

                // The declared length is a 32-bit container field, so it is passed as-is instead of being narrowed
                // here: DecodeCeltFrames bounds it by the payload itself, which a wrapped value could not be.
                short[] pcm = DecodeCeltFrames(module, version, channels, payload, info.LengthPcm, rate, 0,
                    out CeltDecodeStats stats);
                if (pcm == null || pcm.Length == 0 || stats.ErrorFrames > 0)
                {
                    // A truncated or zero-length frame must not be delivered as a normal partial WAV. Returning
                    // null lets the caller use its normal failure/fallback path instead of silently shortening audio.
                    return null;
                }

                byte[] pcmBytes = new byte[pcm.Length * 2];
                Buffer.BlockCopy(pcm, 0, pcmBytes, 0, pcmBytes.Length);
                int frameCount = channels > 0 ? pcm.Length / channels : 0;
                ResolveWavLoopSamples(info, frameCount, out uint? loopStart, out uint? loopEnd);
                byte[] header = CreateWavHeader(pcmBytes.Length, rate, channels, 16, false, loopStart, loopEnd);

                byte[] wav = new byte[header.Length + pcmBytes.Length];
                Buffer.BlockCopy(header, 0, wav, 0, header.Length);
                Buffer.BlockCopy(pcmBytes, 0, wav, header.Length, pcmBytes.Length);
                return wav;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"TryDecodeLegacyCeltToWav: in-house CELT decode failed for '{info.Name}': {ex.Message}");
                return null;
            }
        }

        #endregion
        #region Decode Version Resolution
        /// <summary>
        /// Selects the libcelt revision used for one decode.
        /// </summary>
        /// <param name="info">Sub-sound being decoded.</param>
        /// <returns>The known revision, or zero when neither the container nor the probe identifies one.</returns>
        /// <remarks>
        /// A conclusive parser result is trusted. Otherwise the bounded 0.6.1/0.11.0 probe runs here, so a caller
        /// that supplied a stale or missing revision still receives the matching decoder instead of audio decoded by
        /// the wrong library revision.
        /// </remarks>
        private static uint ResolveCeltDecodeVersion(AudioInfo info)
        {
            uint stated = info.CeltLibVersion;
            bool known = stated == CELT_LIB_VERSION_0_6_1 || stated == CELT_LIB_VERSION_0_11_0;

            if (known && info.CeltLibVersionConclusive)
            {
                return stated;
            }

            string reason;
            bool conclusive;
            uint detected = DetectCeltLibVersion(info, CELT_PROBE_MAX_FRAMES, out reason, out conclusive);
            if (conclusive && (detected == CELT_LIB_VERSION_0_6_1 || detected == CELT_LIB_VERSION_0_11_0))
            {
                if (detected != stated)
                {
                    Debug.WriteLine($"ResolveCeltDecodeVersion: CELT revision corrected from 0x{stated:X8} to " +
                        $"0x{detected:X8}: {reason}");
                }

                return detected;
            }

            return known ? stated : 0;
        }

        #endregion
        #region Legacy Payload Reading
        /// <summary>
        /// Reads the sub-sound's CELT payload, clamped to the bytes the file actually holds.
        /// </summary>
        private static byte[] ReadLegacyCeltPayload(AudioInfo info)
        {
            using (var stream = new FileStream(info.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                long start = info.FileOffset + info.DataOffset;
                if (start < 0 || start >= stream.Length)
                {
                    return null;
                }

                long available = stream.Length - start;
                long wanted = Math.Min(info.DataLength, available);
                if (wanted < 8)
                {
                    return null;
                }

                if (wanted > CELT_MAX_PAYLOAD_BYTES)
                {
                    wanted = CELT_MAX_PAYLOAD_BYTES;
                }

                stream.Seek(start, SeekOrigin.Begin);
                byte[] payload = new byte[wanted];
                int read = 0;
                while (read < payload.Length)
                {
                    int chunk = stream.Read(payload, read, payload.Length - read);
                    if (chunk <= 0)
                    {
                        break;
                    }
                    read += chunk;
                }

                if (read != payload.Length)
                {
                    Array.Resize(ref payload, read);
                }

                return payload.Length > 0 ? payload : null;
            }
        }

        #endregion
        #region Framed Block Decoding
        /// <summary>
        /// Walks the framed libcelt blocks and returns the decoded interleaved PCM16 samples.
        /// </summary>
        /// <param name="module">Loaded libcelt module for <paramref name="version"/>.</param>
        /// <param name="version">The bitstream version read from the container.</param>
        /// <param name="channels">Channel count of the sub-sound.</param>
        /// <param name="payload">The framed CELT stream.</param>
        /// <param name="declaredFrames">Sample frames (per channel, not interleaved samples) the container declares,
        /// or 0 when unknown.</param>
        /// <param name="sampleRate">CELT mode rate: the container's declared rate (32–96 kHz).</param>
        /// <param name="maxFrames">Maximum frames to decode, or 0 for the whole payload.</param>
        /// <param name="stats">Receives frame/error/energy statistics for version probing.</param>
        /// <returns>The decoded samples, or <c>null</c> when the stream or the library could not be used.</returns>
        private static short[] DecodeCeltFrames(IntPtr module, uint version, int channels, byte[] payload, long declaredFrames,
            int sampleRate, int maxFrames, out CeltDecodeStats stats)
        {
            stats = default(CeltDecodeStats);
            if (sampleRate < CELT_MIN_SAMPLE_RATE || sampleRate > CELT_MAX_SAMPLE_RATE)
            {
                return null;
            }

            bool isNewLibrary = version == CELT_LIB_VERSION_0_11_0;
            string suffix = isNewLibrary ? "_0110" : "_0061";

            // The bundled builds rename every export with the version suffix so both versions can share a process.
            // A standard (unrenamed) libcelt build is accepted too: each version is loaded from its own module, so
            // plain names are unambiguous there.
            var modeCreateWithChannels = ResolveCeltExport<CeltModeCreateWithChannels>(module, "celt_mode_create", suffix);
            var modeCreate = ResolveCeltExport<CeltModeCreate>(module, "celt_mode_create", suffix);
            var decoderCreate = ResolveCeltExport<CeltDecoderCreate>(module, "celt_decoder_create", suffix);
            var decoderCreateCustom = ResolveCeltExport<CeltDecoderCreateCustom>(module, "celt_decoder_create_custom", suffix);
            var decode = ResolveCeltExport<CeltDecode>(module, "celt_decode", suffix);
            var decodeWithFrameSize = ResolveCeltExport<CeltDecodeWithFrameSize>(module, "celt_decode", suffix);
            if (isNewLibrary ? decodeWithFrameSize == null : decode == null)
            {
                return null;
            }

            // A plain (unsuffixed) libcelt build carries no revision marker of its own, and the two revisions do not
            // agree on the celt_mode_create signature: 0.6.1 takes (rate, channels, frameSize, error) while 0.11.0
            // takes (rate, frameSize, error). Calling the wrong arity corrupts the stack before any later check can
            // run, so the arity of such a build is identified here - from the 0.11.0-only celt_decoder_create_custom
            // export - and refused when it disagrees with the container's bitstream version. The bundled builds rename
            // every export with the version suffix, which states the arity in the export name, so they are untouched.
            if (!UsesVersionSuffixedCeltExports(module, suffix))
            {
                bool plainBuildIs0110 = GetProcAddress(module, "celt_decoder_create_custom") != IntPtr.Zero;
                if (plainBuildIs0110 != isNewLibrary)
                {
                    string arityProblem = string.Format(
                        "DecodeCeltFrames: the plain libcelt build exposes the {0} celt_mode_create arity but the " +
                        "container declares bitstream version 0x{1:X8}; refusing the mismatched call.",
                        plainBuildIs0110 ? "0.11.0" : "0.6.1", version);
                    Debug.WriteLine(arityProblem);
                    if (!_celtArityMismatchReported)
                    {
                        _celtArityMismatchReported = true;
                        RecordDiagnostic(arityProblem);
                    }

                    return null;
                }
            }

            int error;
            IntPtr mode;
            if (isNewLibrary)
            {
                // 0.11.0 takes no channel argument when the mode is built and needs the custom decoder factory.
                if (modeCreate == null || decoderCreateCustom == null)
                {
                    return null;
                }
                mode = modeCreate(sampleRate, CELT_FRAME_SAMPLES, out error);
            }
            else
            {
                // 0.6.1 builds the mode for a fixed channel layout and uses the plain decoder factory.
                if (modeCreateWithChannels == null || decoderCreate == null)
                {
                    return null;
                }
                mode = modeCreateWithChannels(sampleRate, channels, CELT_FRAME_SAMPLES, out error);
            }

            if (mode == IntPtr.Zero)
            {
                return null;
            }

            // The bundled DLLs are the vgmstream decode builds and should report the revision they implement.
            // A mismatched/renamed DLL would make the 4-arg/5-arg decode choice unsafe, so refuse it before decoding.
            var modeInfo = ResolveCeltExport<CeltModeInfo>(module, "celt_mode_info", suffix);
            if (modeInfo != null)
            {
                int libraryVersion;
                if (modeInfo(mode, CELT_GET_BITSTREAM_VERSION, out libraryVersion) != 0
                    || (uint)libraryVersion != version)
                {
                    DestroyCeltHandle(module, "celt_mode_destroy", suffix, mode);
                    return null;
                }
            }

            IntPtr decoder = IntPtr.Zero;
            try
            {
                decoder = isNewLibrary
                    ? decoderCreateCustom(mode, channels, out error)
                    : decoderCreate(mode);
                if (decoder == IntPtr.Zero)
                {
                    return null;
                }

                // The payload is the only real bound on the stream: one framed block carries an 8-byte header plus
                // at least one payload byte (CELT_MIN_FRAME_BYTES), and every block yields CELT_FRAME_SAMPLES sample
                // frames. A declared length of 0 (unknown) or one above that ceiling therefore bounds nothing and is
                // replaced by the ceiling itself, which is always finite - the decode loop is never left unbounded.
                long payloadFrames = ((long)payload.Length / CELT_MIN_FRAME_BYTES + 1) * CELT_FRAME_SAMPLES;
                long boundedFrames = declaredFrames > 0 ? Math.Min(declaredFrames, payloadFrames) : payloadFrames;

                // A probe decodes at most maxFrames blocks, and maxFrames counts blocks while boundedFrames counts
                // sample frames, so the limit has to be converted before it is applied. Without this a probe over a
                // large payload would be rejected by the ceiling below even though it only ever decodes a few blocks.
                if (maxFrames > 0 && boundedFrames > (long)maxFrames * CELT_FRAME_SAMPLES)
                {
                    boundedFrames = (long)maxFrames * CELT_FRAME_SAMPLES;
                }

                // PCM16 output needs 2 bytes per sample frame per channel. The frame-size constant deliberately does
                // not appear here: dividing by it capped the output at 1/512 of the intended ceiling, which rejected
                // every stereo CELT sample longer than about two seconds at the supported rates and made
                // the version probe inconclusive.
                long memoryCapFrames = CELT_MAX_OUTPUT_BYTES / (2L * channels);
                if (boundedFrames > memoryCapFrames)
                {
                    // A hostile payload can claim gigabytes of PCM. Refusing is safer than a partial WAV that the
                    // decoder would report as failed anyway. The ceiling bounds this decoder's own PCM buffer; the
                    // caller that wraps it in a WAV holds up to two further copies of the same size, so a maximum
                    // sample still needs a few times CELT_MAX_OUTPUT_BYTES and the x86 build relies on the caller's
                    // OutOfMemory handling instead of being kept safe here.
                    Debug.WriteLine($"DecodeCeltFrames: CELT payload implies {boundedFrames} frames " +
                        $"(cap {memoryCapFrames} for {channels}ch/{CELT_MAX_OUTPUT_BYTES} bytes); refusing.");
                    return null;
                }

                int frameCapacity = (int)Math.Min(boundedFrames, int.MaxValue);

                // The preallocation is capped as well: even the payload-derived ceiling reserves far more memory
                // than a normal sample needs, so the list grows on demand past that point.
                const int MaxPreallocatedFrames = 1 << 20;
                int preallocFrames = maxFrames > 0 ? Math.Min(frameCapacity, maxFrames) : frameCapacity;
                int sampleCapacity = (int)Math.Min((long)preallocFrames * channels, MaxPreallocatedFrames);
                var samples = new List<short>(sampleCapacity);
                short[] framePcm = new short[CELT_FRAME_SAMPLES * 2];
                // One frame-sized scratch for the whole walk; libcelt reads exactly 'frameSize' bytes and keeps
                // nothing, and frameSize is bounded by CELT_MAX_FRAME_BYTES above.
                byte[] block = new byte[CELT_MAX_FRAME_BYTES];

                int offset = 0;
                long producedFrames = 0;
                while (offset + 8 <= payload.Length && producedFrames < frameCapacity
                    && (maxFrames <= 0 || stats.FramesDecoded < maxFrames))
                {
                    uint magic = ((uint)payload[offset] << 24) | ((uint)payload[offset + 1] << 16)
                        | ((uint)payload[offset + 2] << 8) | payload[offset + 3];
                    if (magic != CELT_FRAME_MAGIC)
                    {
                        // Zero fill after the last complete frame is normal padding, not a damaged frame.
                        if (stats.FramesDecoded > 0 && IsAllZero(payload, offset))
                        {
                            break;
                        }

                        stats.ErrorFrames++;
                        Debug.WriteLine("DecodeCeltFrames: CELT frame marker missing at payload offset " + offset + ".");
                        break;
                    }

                    int frameSize = BitConverter.ToInt32(payload, offset + 4);
                    if (frameSize <= 0 || frameSize > CELT_MAX_FRAME_BYTES || offset + 8 + frameSize > payload.Length)
                    {
                        stats.ErrorFrames++;
                        Debug.WriteLine("DecodeCeltFrames: CELT block length " + frameSize + " is not usable at offset " + offset + ".");
                        break;
                    }

                    stats.FramesAttempted++;
                    Buffer.BlockCopy(payload, offset + 8, block, 0, frameSize);

                    // The two libraries disagree on this call: 0.11.0 expects the frame size as a fifth argument.
                    int status = isNewLibrary
                        ? decodeWithFrameSize(decoder, block, frameSize, framePcm, CELT_FRAME_SAMPLES)
                        : decode(decoder, block, frameSize, framePcm);
                    if (status != 0)
                    {
                        stats.ErrorFrames++;
                        Debug.WriteLine("DecodeCeltFrames: CELT block at offset " + offset + " failed to decode.");
                        break;
                    }

                    int count = CELT_FRAME_SAMPLES * channels;
                    for (int i = 0; i < count; i++)
                    {
                        short sample = framePcm[i];
                        samples.Add(sample);
                        stats.SumSquares += (double)sample * sample;
                        double magnitude = Math.Abs((double)sample);
                        if (magnitude > stats.Peak)
                        {
                            stats.Peak = magnitude;
                        }
                    }

                    stats.Samples += count;
                    stats.FramesDecoded++;
                    producedFrames += CELT_FRAME_SAMPLES;
                    offset += 8 + frameSize;
                }

                // The block count is rounded up to whole frames, so trim back to the declared length when known.
                // Only a declaration that really is shorter than the decoded audio may shorten the output: the
                // comparison is against the declared value, never against the clamped frame capacity.
                if (declaredFrames > 0 && producedFrames > declaredFrames)
                {
                    long keep = declaredFrames * channels;
                    if (keep < samples.Count)
                    {
                        samples.RemoveRange((int)keep, samples.Count - (int)keep);
                    }
                }

                return samples.Count > 0 ? samples.ToArray() : null;
            }
            finally
            {
                DestroyCeltHandle(module, "celt_decoder_destroy", suffix, decoder);
                DestroyCeltHandle(module, "celt_mode_destroy", suffix, mode);
            }
        }

        /// <summary>
        /// Reports whether every byte from <paramref name="offset"/> to the end of the buffer is zero.
        /// </summary>
        private static bool IsAllZero(byte[] data, int offset)
        {
            for (int i = offset; i < data.Length; i++)
            {
                if (data[i] != 0)
                {
                    return false;
                }
            }

            return true;
        }

        #endregion
        #region Bitstream Version Probing
        /// <summary>
        /// Identifies the libcelt bitstream revision of an FSB5 CELT sample by bounded trial decoding.
        /// </summary>
        /// <param name="info">CELT sample whose payload is probed.</param>
        /// <param name="maxFrames">Maximum frames decoded per candidate, or 0 for the default (16).</param>
        /// <param name="reason">Receives the probe scores or failure reason.</param>
        /// <param name="conclusive">Receives whether the result is a real detection rather than the 0.11.0 fallback.</param>
        /// <returns>The detected revision, or <see cref="DefaultCeltLibVersion"/> when the probe is inconclusive.</returns>
        /// <remarks>
        /// FSB5 stores only codec id 12, not the libcelt revision. A 0.11.0 decoder rejects most 0.6.1 frames
        /// loudly, while a 0.6.1 decoder is permissive. The detector therefore prefers the candidate with fewer
        /// frame errors, then the candidate with materially higher RMS. Ties default to 0.11.0 because a wrong
        /// 0.11.0 choice fails visibly and can fall back, while a wrong 0.6.1 choice can silently decode noise.
        /// </remarks>
        public static uint DetectCeltLibVersion(AudioInfo info, int maxFrames, out string reason, out bool conclusive)
        {
            reason = null;
            conclusive = false;
            uint fallback = DefaultCeltLibVersion;

            if (info.SourcePath == null || info.DataLength == 0)
            {
                reason = "The CELT payload is empty.";
                return fallback;
            }

            int channels = info.Channels;
            if (channels < 1 || channels > 2)
            {
                reason = "The CELT channel count is outside the detectable range: " + channels;
                return fallback;
            }

            int rate = info.Frequency > 0 ? info.Frequency : CELT_INTERNAL_RATE;
            if (rate < CELT_MIN_SAMPLE_RATE || rate > CELT_MAX_SAMPLE_RATE)
            {
                reason = "The CELT sample rate is outside the supported range: " + rate;
                return fallback;
            }

            byte[] payload;
            try
            {
                payload = ReadLegacyCeltPayload(info);
            }
            catch (Exception ex)
            {
                reason = "The CELT payload could not be read: " + ex.Message;
                return fallback;
            }

            if (payload == null || payload.Length < 8)
            {
                reason = "The CELT payload could not be read.";
                return fallback;
            }

            // A missing DLL must not be mistaken for "the other revision decoded the stream". Without both
            // candidates the comparison is meaningless, so report an inconclusive probe.
            if (GetCeltModule(CELT_LIB_VERSION_0_6_1) == IntPtr.Zero
                || GetCeltModule(CELT_LIB_VERSION_0_11_0) == IntPtr.Zero)
            {
                reason = "Neither libcelt 0.6.1 nor 0.11.0 could be loaded, so the version is unknown.";
                return fallback;
            }

            int frames = maxFrames > 0 ? maxFrames : 16;
            bool ok61 = TryProbeCelt(CELT_LIB_VERSION_0_6_1, channels, rate, payload, frames, out CeltDecodeStats stats61);
            bool ok11 = TryProbeCelt(CELT_LIB_VERSION_0_11_0, channels, rate, payload, frames, out CeltDecodeStats stats11);

            uint detected;
            if (ok61 && !ok11)
            {
                detected = CELT_LIB_VERSION_0_6_1;
                conclusive = true;
            }
            else if (ok11 && !ok61)
            {
                detected = CELT_LIB_VERSION_0_11_0;
                conclusive = true;
            }
            else if (!ok61 && !ok11)
            {
                reason = "Both the 0.6.1 and 0.11.0 probes failed, so the default 0.11.0 is used.";
                return fallback;
            }
            else
            {
                int errors61 = stats61.ErrorFrames;
                int errors11 = stats11.ErrorFrames;
                if (errors61 < errors11)
                {
                    detected = CELT_LIB_VERSION_0_6_1;
                    conclusive = true;
                }
                else if (errors11 < errors61)
                {
                    detected = CELT_LIB_VERSION_0_11_0;
                    conclusive = true;
                }
                else
                {
                    double rms61 = stats61.Rms;
                    double rms11 = stats11.Rms;
                    bool silent61 = rms61 < 32;
                    bool silent11 = rms11 < 32;

                    if (silent61 != silent11)
                    {
                        detected = silent61 ? CELT_LIB_VERSION_0_11_0 : CELT_LIB_VERSION_0_6_1;
                        conclusive = true;
                    }
                    else if (Math.Abs(rms61 - rms11) < 100)
                    {
                        // Near-silent or near-identical decodes carry no reliable revision evidence.
                        detected = CELT_LIB_VERSION_0_11_0;
                    }
                    else if (rms61 > rms11 * 1.02)
                    {
                        detected = CELT_LIB_VERSION_0_6_1;
                        conclusive = true;
                    }
                    else if (rms11 > rms61 * 1.02)
                    {
                        detected = CELT_LIB_VERSION_0_11_0;
                        conclusive = true;
                    }
                    else
                    {
                        detected = CELT_LIB_VERSION_0_11_0;
                    }
                }
            }

            reason = string.Format(
                "CELT probe: 0.6.1 frames={0} err={1} rms={2:F0}; 0.11.0 frames={3} err={4} rms={5:F0} -> {6}",
                stats61.FramesDecoded, stats61.ErrorFrames, stats61.Rms,
                stats11.FramesDecoded, stats11.ErrorFrames, stats11.Rms,
                detected == CELT_LIB_VERSION_0_6_1 ? "0.6.1" : "0.11.0")
                + (conclusive ? "" : " (inconclusive -> default 0.11.0)");
            return detected;
        }

        /// <summary>
        /// Decodes a bounded number of frames with one libcelt revision and returns its statistics.
        /// </summary>
        private static bool TryProbeCelt(uint version, int channels, int sampleRate, byte[] payload, int maxFrames,
            out CeltDecodeStats stats)
        {
            stats = default(CeltDecodeStats);
            IntPtr module = GetCeltModule(version);
            if (module == IntPtr.Zero)
            {
                return false;
            }

            short[] pcm = DecodeCeltFrames(module, version, channels, payload, 0, sampleRate, maxFrames, out stats);
            return pcm != null && pcm.Length > 0 && stats.FramesDecoded > 0;
        }

        #endregion
        #region Module Loading & Search Paths
        /// <summary>
        /// Loads the libcelt module of the requested bitstream version, remembering it for later sub-sounds.
        /// </summary>
        private static IntPtr GetCeltModule(uint version)
        {
            bool isNewLibrary = version == CELT_LIB_VERSION_0_11_0;
            string fileName = isNewLibrary ? "libcelt-0110.dll" : "libcelt-0061.dll";

            lock (CeltLibraryLock)
            {
                ref IntPtr cached = ref (isNewLibrary ? ref _celtModule0110 : ref _celtModule0061);
                if (cached != IntPtr.Zero)
                {
                    return cached;
                }

                foreach (string candidate in GetCeltLibraryCandidates(fileName))
                {
                    if (!File.Exists(candidate))
                    {
                        continue;
                    }

                    if (!NativeLibraryBitness.IsCompatible(candidate))
                    {
                        if (LastCeltLoadProblem == null)
                        {
                            LastCeltLoadProblem = candidate;
                        }
                        Debug.WriteLine($"GetCeltModule: '{candidate}' is the wrong bitness for {NativeLibraryBitness.ProcessArchitectureName}.");
                        continue;
                    }

                    IntPtr module = LoadLibraryW(candidate);
                    if (module != IntPtr.Zero)
                    {
                        LastCeltLoadProblem = null;
                        cached = module;
                        return module;
                    }

                    Debug.WriteLine($"GetCeltModule: '{candidate}' could not be loaded ({Marshal.GetLastWin32Error()}).");
                }

                return IntPtr.Zero;
            }
        }

        /// <summary>
        /// Returns the paths a libcelt build may live at, most specific first.
        /// </summary>
        /// <remarks>
        /// A dedicated <c>runtime\celt\&lt;arch&gt;</c> folder wins, so the decoder can be moved out of the vgmstream
        /// folder without a code change. Otherwise the copies vgmstream ships are used: the x86 files sit in its
        /// folder root and the x64 ones in its architecture sub-folder. Older layouts next to the executable are
        /// still accepted as a fallback.
        /// </remarks>
        private static IEnumerable<string> GetCeltLibraryCandidates(string fileName)
        {
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string architecture = NativeFmod.ArchFolderName;
            string runtimeRoot = Path.Combine(baseDirectory, RUNTIME_FOLDER_NAME);

            string dedicatedRoot = Path.Combine(runtimeRoot, CELT_FOLDER_NAME);
            yield return Path.Combine(dedicatedRoot, architecture, fileName);
            yield return Path.Combine(dedicatedRoot, fileName);

            string sharedRoot = Path.Combine(runtimeRoot, CELT_SHARED_LIBRARY_FOLDER_NAME);
            yield return Path.Combine(sharedRoot, architecture, fileName);
            yield return Path.Combine(sharedRoot, fileName);

            string legacyDedicatedRoot = Path.Combine(baseDirectory, CELT_FOLDER_NAME);
            yield return Path.Combine(legacyDedicatedRoot, architecture, fileName);
            yield return Path.Combine(legacyDedicatedRoot, fileName);

            string legacySharedRoot = Path.Combine(baseDirectory, CELT_SHARED_LIBRARY_FOLDER_NAME);
            yield return Path.Combine(legacySharedRoot, architecture, fileName);
            yield return Path.Combine(legacySharedRoot, fileName);
        }

        #endregion
        #region Export Binding & Handle Cleanup Helpers
        /// <summary>
        /// Resolves one libcelt entry point, or <c>null</c> when the build does not export it.
        /// </summary>
        private static T GetDelegate<T>(IntPtr module, string name) where T : class
        {
            IntPtr address = GetProcAddress(module, name);
            return address == IntPtr.Zero ? null : (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        /// <summary>
        /// Resolves a libcelt export, preferring the version-suffixed name and falling back to the standard one.
        /// </summary>
        /// <param name="module">Loaded libcelt module.</param>
        /// <param name="baseName">Export name without the version suffix, for example <c>celt_mode_create</c>.</param>
        /// <param name="suffix"><c>_0061</c> or <c>_0110</c>, as used by the bundled builds.</param>
        /// <returns>The callable export, or <c>null</c> when neither naming scheme is present.</returns>
        private static T ResolveCeltExport<T>(IntPtr module, string baseName, string suffix) where T : class
        {
            return GetDelegate<T>(module, baseName + suffix) ?? GetDelegate<T>(module, baseName);
        }

        /// <summary>
        /// Reports whether a module exposes the version-suffixed exports the bundled libcelt builds are renamed with.
        /// </summary>
        /// <param name="module">Loaded libcelt module.</param>
        /// <param name="suffix"><c>_0061</c> or <c>_0110</c>.</param>
        /// <returns><c>true</c> for a bundled (renamed) build; <c>false</c> for a plain libcelt build, whose exports
        /// carry no revision in their names and whose call arities therefore have to be identified separately.</returns>
        private static bool UsesVersionSuffixedCeltExports(IntPtr module, string suffix)
        {
            return GetProcAddress(module, "celt_mode_create" + suffix) != IntPtr.Zero
                || GetProcAddress(module, "celt_decode" + suffix) != IntPtr.Zero;
        }

        /// <summary>
        /// Releases a mode or decoder handle when the library offers the matching destroy entry point.
        /// </summary>
        private static void DestroyCeltHandle(IntPtr module, string baseName, string suffix, IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var destroy = ResolveCeltExport<CeltDestroy>(module, baseName, suffix);
            if (destroy != null)
            {
                destroy(handle);
            }
        }

        #endregion
        #endregion
    }
}
