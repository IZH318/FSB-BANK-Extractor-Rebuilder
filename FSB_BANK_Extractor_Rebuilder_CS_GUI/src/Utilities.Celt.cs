/**
 * @file Utilities.Celt.cs
 * @brief Partial of the Utilities helper class: in-house decoding of legacy FSB3/FSB4 CELT sub-sounds.
 *
 * @details
 * One part of the partial <c>Utilities</c> class. FMOD cannot open FSB3/FSB4 containers at all, and its current
 * build carries no CELT decoder, so legacy CELT payloads used to be handed to the bundled vgmstream build. Those
 * payloads are a simple framed stream (frame magic, length, raw libcelt block) and the shipped libcelt builds -
 * the same libraries vgmstream itself links - can be driven directly, so the payload is decoded in-process here and
 * vgmstream remains the fallback for anything this cannot cover.
 *
 * The bitstream comes in two flavours that are not interchangeable, and a decoder built for the other one can
 * crash, so the version always comes from the container (<see cref="AudioInfo.CeltLibVersion"/>) and no guessing is
 * done: 0x80000009 = libcelt 0.6.1 (older FSB4), 0x80000010 = libcelt 0.11.0 (newer FSB4/FSB5).
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: libcelt
 *  - Last Update: 2026-11-13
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
        private const uint CELT_FRAME_MAGIC = 0x17C30DF3;

        /// <summary>
        /// Samples produced by one libcelt block. The libcelt mode is created at the container's declared rate
        /// (32-96 kHz), or at CELT_INTERNAL_RATE when the container declares none.
        /// </summary>
        private const int CELT_FRAME_SAMPLES = 512;

        /// <summary>
        /// Rate used for the libcelt mode when the container declares no rate; otherwise the container's own rate
        /// is used for both the decode mode and the WAV header.
        /// </summary>
        private const int CELT_INTERNAL_RATE = 44100;

        /// <summary>
        /// Largest block seen in practice; a length field beyond this means the stream is not a CELT stream.
        /// </summary>
        private const int CELT_MAX_FRAME_BYTES = 0x200;

        /// <summary>
        /// Largest CELT payload accepted from one sub-sound; a longer one is treated as unreadable metadata.
        /// </summary>
        private const int CELT_MAX_PAYLOAD_BYTES = 64 * 1024 * 1024;

        #endregion
        #region libcelt Bitstream Version Constants
        /// <summary>
        /// libcelt bitstream version 0.6.1 (older FSB4 containers).
        /// </summary>
        private const uint CELT_LIB_VERSION_0_6_1 = 0x80000009;

        /// <summary>
        /// libcelt bitstream version 0.11.0 (newer FSB4 containers and FSB5).
        /// </summary>
        private const uint CELT_LIB_VERSION_0_11_0 = 0x80000010;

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

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryW(string lpFileName);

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

        #endregion
        #region Public Decode Entry Point
        /// <summary>
        /// Decodes a legacy FSB3/FSB4 CELT sub-sound with the bundled libcelt build.
        /// </summary>
        /// <param name="info">The sub-sound to decode. Its container must state a known libcelt version.</param>
        /// <returns>The decoded WAV bytes, or <c>null</c> when the sample is not CELT, the library is missing or the
        /// decode failed - the caller then keeps its external-tool fallback.</returns>
        /// <remarks>
        /// Only the mono/stereo layouts FSB CELT uses are handled, and the container's own playback rate is written
        /// into the WAV header exactly as the previous external decode did.
        /// </remarks>
        public static byte[] TryDecodeLegacyCeltToWav(AudioInfo info)
        {
            if (info.SourcePath == null || info.DataLength == 0)
            {
                return null;
            }

            uint version = info.CeltLibVersion;
            if (version != CELT_LIB_VERSION_0_6_1 && version != CELT_LIB_VERSION_0_11_0)
            {
                // No stated version: let the external decoder deal with it rather than risking a wrong bitstream.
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

                short[] pcm = DecodeCeltFrames(module, version, channels, payload, (int)info.LengthPcm);
                if (pcm == null || pcm.Length == 0)
                {
                    return null;
                }

                byte[] pcmBytes = new byte[pcm.Length * 2];
                Buffer.BlockCopy(pcm, 0, pcmBytes, 0, pcmBytes.Length);
                int rate = info.Frequency > 0 ? info.Frequency : CELT_INTERNAL_RATE;
                byte[] header = CreateWavHeader(pcmBytes.Length, rate, channels, 16, false);

                byte[] wav = new byte[header.Length + pcmBytes.Length];
                Buffer.BlockCopy(header, 0, wav, 0, header.Length);
                Buffer.BlockCopy(pcmBytes, 0, wav, header.Length, pcmBytes.Length);
                return wav;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"GetDecodedWavBytes: in-house CELT decode failed for '{info.Name}': {ex.Message}");
                return null;
            }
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
        /// <param name="declaredFrames">Sample frames the container declares, or 0 when unknown.</param>
        /// <returns>The decoded samples, or <c>null</c> when the stream or the library could not be used.</returns>
        private static short[] DecodeCeltFrames(IntPtr module, uint version, int channels, byte[] payload, int declaredFrames)
        {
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

            int error;
            IntPtr mode;
            if (isNewLibrary)
            {
                // 0.11.0 takes no channel argument when the mode is built and needs the custom decoder factory.
                if (modeCreate == null || decoderCreateCustom == null)
                {
                    return null;
                }
                mode = modeCreate(CELT_INTERNAL_RATE, CELT_FRAME_SAMPLES, out error);
            }
            else
            {
                // 0.6.1 builds the mode for a fixed channel layout and uses the plain decoder factory.
                if (modeCreateWithChannels == null || decoderCreate == null)
                {
                    return null;
                }
                mode = modeCreateWithChannels(CELT_INTERNAL_RATE, channels, CELT_FRAME_SAMPLES, out error);
            }

            if (mode == IntPtr.Zero)
            {
                return null;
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

                // The declared frame count is header-controlled, so the preallocation is capped: an oversized value
                // reserved - or overflowed - far more memory than the payload can decode to. The count itself still
                // bounds the decode loop below.
                const int MaxPreallocatedFrames = 1 << 20;
                int frameCapacity = declaredFrames > 0 ? declaredFrames : int.MaxValue;
                int sampleCapacity = frameCapacity == int.MaxValue
                    ? 0
                    : (int)Math.Min((long)frameCapacity * channels, MaxPreallocatedFrames);
                var samples = sampleCapacity > 0 ? new List<short>(sampleCapacity) : new List<short>();
                short[] framePcm = new short[CELT_FRAME_SAMPLES * 2];

                int offset = 0;
                int producedFrames = 0;
                while (offset + 8 <= payload.Length && producedFrames < frameCapacity)
                {
                    uint magic = ((uint)payload[offset] << 24) | ((uint)payload[offset + 1] << 16)
                        | ((uint)payload[offset + 2] << 8) | payload[offset + 3];
                    if (magic != CELT_FRAME_MAGIC)
                    {
                        Debug.WriteLine("GetDecodedWavBytes: CELT frame marker missing at payload offset " + offset + ".");
                        break;
                    }

                    int frameSize = BitConverter.ToInt32(payload, offset + 4);
                    if (frameSize <= 0 || frameSize > CELT_MAX_FRAME_BYTES || offset + 8 + frameSize > payload.Length)
                    {
                        Debug.WriteLine("GetDecodedWavBytes: CELT block length " + frameSize + " is not usable at offset " + offset + ".");
                        break;
                    }

                    byte[] block = new byte[frameSize];
                    Buffer.BlockCopy(payload, offset + 8, block, 0, frameSize);

                    // The two libraries disagree on this call: 0.11.0 expects the frame size as a fifth argument.
                    int status = isNewLibrary
                        ? decodeWithFrameSize(decoder, block, frameSize, framePcm, CELT_FRAME_SAMPLES)
                        : decode(decoder, block, frameSize, framePcm);
                    if (status != 0)
                    {
                        Debug.WriteLine("GetDecodedWavBytes: CELT block at offset " + offset + " failed to decode.");
                        break;
                    }

                    int count = CELT_FRAME_SAMPLES * channels;
                    for (int i = 0; i < count; i++)
                    {
                        samples.Add(framePcm[i]);
                    }

                    producedFrames += CELT_FRAME_SAMPLES;
                    offset += 8 + frameSize;
                }

                // The block count is rounded up to whole frames, so trim back to the declared length when known.
                if (declaredFrames > 0 && producedFrames > declaredFrames)
                {
                    int keep = declaredFrames * channels;
                    if (keep < samples.Count)
                    {
                        samples.RemoveRange(keep, samples.Count - keep);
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

                    IntPtr module = LoadLibraryW(candidate);
                    if (module != IntPtr.Zero)
                    {
                        cached = module;
                        return module;
                    }

                    Debug.WriteLine($"GetDecodedWavBytes: '{candidate}' could not be loaded ({Marshal.GetLastWin32Error()}).");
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
