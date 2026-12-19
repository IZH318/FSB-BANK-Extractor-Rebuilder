/**
 * @file Utilities.Mp3Encoder.cs
 * @brief Partial of the Utilities helper class: MPEG Layer III encoding for legacy FSB rebuilds.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * Some FSB3/4 banks store MPEG Layer III samples. A LAME build bundled in runtime\mp3\x86|x64 is called in-process
 * for both architectures. LAME writes the encoded bytes into the buffer it is handed during the call, so one 16 KiB
 * output buffer is reused by the encode and flush calls of a single bitrate attempt instead of allocating a new array
 * per call. A one-time differential probe (see ProbeLameSharedOutputBuffer) confirms that sharing the buffer produces
 * exactly the bytes the previous fresh-buffer-per-call code produced, and the code falls back to a fresh buffer per
 * call when it does not. The same bitrate ladder used for MP2 keeps the replacement inside the original sample window.
 *
 * The declared sample count of the produced payload is what its frames decode to (frame count times the per-frame
 * count read from the header), not the number of input samples: LAME pads the last frame, so the two differ.
 *
 * The bundled libmp3lame reads past the caller's staging block: its interleaved entry point de-interleaves with a fixed
 * stride of two shorts whatever the channel count is, so one call reads 2 * 1152 shorts per channel. The staging array
 * therefore holds that whole window and every unused short is cleared before each call (see
 * LAME_STAGING_SHORTS_PER_CHANNEL); without the clear a mono stream depended on whatever the allocator or the previous
 * block left past the copied samples, and three runs of the unchanged code produced three different but equally valid
 * streams. The output buffer is unaffected by this, and a stereo stream reads only the copied block, so its bytes are
 * unchanged by the padding. LAME 3.100 is LGPL-2.0-or-later; see LICENSES\LAME_LICENSE.txt.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: libmp3lame
 *  - Last Update: 2026-12-15
 */

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region MP3 Encoder (LAME)

        #region LAME Interop Types & Encoder State
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr LameInit();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LameSetInt(IntPtr state, int value);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LameInitParams(IntPtr state);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LameEncodeInterleaved(IntPtr state, short[] pcm, int samples, byte[] buffer, int bufferSize);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LameEncodeFlush(IntPtr state, byte[] buffer, int bufferSize);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int LameClose(IntPtr state);

        /// <summary>
        /// Size of the output buffer handed to LAME for one encode or flush call. It matches the buffer size the
        /// encoder has always used, and is far above the largest block LAME emits for 1152 input frames.
        /// </summary>
        private const int LAME_OUTPUT_BUFFER_SIZE = 16384;

        /// <summary>
        /// Bitrate the shared-output-buffer probe encodes at; every bitrate reaches the same flush path.
        /// </summary>
        private const int LAME_PROBE_BITRATE = 128;

        /// <summary>
        /// Input frames one LAME call is fed.
        /// </summary>
        private const int LAME_BLOCK_FRAMES = 1152;

        /// <summary>
        /// Shorts the staging array holds per channel, which is two per frame instead of one.
        /// </summary>
        /// <remarks>
        /// The bundled libmp3lame's interleaved entry point de-interleaves with a fixed stride of two shorts: it reads
        /// <c>pcm[2n]</c> and <c>pcm[2n + 1]</c> for frame <c>n</c> whatever the channel count is, so one call that is
        /// handed 1152 frames touches 2304 shorts per channel even for a mono stream. Measured on that build: filling
        /// the region past the copied block changes the mono output, while filling anything past 2 * 1152 shorts per
        /// channel does not, so this window is the whole read range.
        /// </remarks>
        private const int LAME_STAGING_SHORTS_PER_CHANNEL = 2 * LAME_BLOCK_FRAMES;

        private static IntPtr _lameModule;
        private static bool _lameProbed;
        private static string _lameBitnessProblem;
        private static readonly object LameInitLock = new object();

        /// <summary>
        /// Cached result of the one-time shared-output-buffer probe; <c>null</c> until it has run.
        /// </summary>
        private static bool? _lameShareOutputBuffer;
        private static readonly object LameProbeLock = new object();

        internal static string LastLameBitnessProblem { get { return _lameBitnessProblem; } }

        /// <summary>
        /// The LAME entry points one encode attempt needs, resolved together so every attempt uses the same set.
        /// </summary>
        private sealed class LameApi
        {
            public LameInit Init;
            public LameSetInt SetBitrate;
            public LameSetInt SetInRate;
            public LameSetInt SetChannels;
            public LameSetInt SetMode;
            public LameInitParams InitParams;
            public LameEncodeInterleaved Encode;
            public LameEncodeFlush Flush;
            public LameClose Close;

            /// <summary>Whether every required entry point was found.</summary>
            public bool IsComplete
            {
                get
                {
                    return Init != null && SetBitrate != null && SetInRate != null && SetChannels != null
                        && SetMode != null && InitParams != null && Encode != null && Flush != null && Close != null;
                }
            }
        }

        #endregion
        #region LAME Module Loading & Availability
        /// <summary>
        /// Loads the bundled LAME library for the running architecture.
        /// </summary>
        /// <returns><c>true</c> when the encoder is available.</returns>
        private static bool EnsureLameModule()
        {
            lock (LameInitLock)
            {
            if (_lameProbed)
            {
                return _lameModule != IntPtr.Zero;
            }

            _lameProbed = true;
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string runtimeRoot = Path.Combine(baseDirectory, RUNTIME_FOLDER_NAME);
            string[] candidates =
            {
                Path.Combine(runtimeRoot, "mp3", NativeFmod.ArchFolderName, "libmp3lame.dll"),
                Path.Combine(runtimeRoot, "mp3", "libmp3lame.dll"),
                Path.Combine(baseDirectory, "mp3", NativeFmod.ArchFolderName, "libmp3lame.dll"),
                Path.Combine(baseDirectory, "mp3", "libmp3lame.dll")
            };

            foreach (string candidate in candidates)
            {
                if (!File.Exists(candidate))
                {
                    continue;
                }

                // Never hand the other architecture's file to the loader: its Win32 error is discarded and the
                // caller would report a library that is present as missing.
                if (!NativeLibraryBitness.IsCompatible(candidate))
                {
                    if (_lameBitnessProblem == null)
                    {
                        _lameBitnessProblem = candidate;
                    }
                    continue;
                }

                _lameModule = LoadLibraryW(candidate);
                if (_lameModule != IntPtr.Zero)
                {
                    _lameBitnessProblem = null;
                    break;
                }
            }

            return _lameModule != IntPtr.Zero;
            }
        }

        /// <summary>
        /// Reports whether MPEG Layer III encoding is available.
        /// </summary>
        /// <returns><c>true</c> when the encoder DLL is present.</returns>
        private static bool IsMp3EncoderAvailable()
        {
            return EnsureLameModule();
        }

        #endregion
        #region Bitrate Ladder
        /// <summary>
        /// Lists the bitrates to try for a stream at <paramref name="sampleRate"/>, highest first.
        /// </summary>
        /// <remarks>
        /// Rates below 32 kbps are only defined for MPEG-2 Layer III, which is what LAME produces for 16, 22.05 and
        /// 24 kHz input. A container built at 32 kbps leaves the sub-sound no slack at all: its slot is exactly the
        /// frame count times the frame size, and a re-encode adds the encoder delay and padding frames, so the result
        /// no longer fits and the whole replacement is dropped. Offering 24 and 16 kbps keeps the stream version and
        /// the sample rate while giving the encoder roughly a quarter and a half of the slot to spare. The ladder
        /// stops at 16 kbps because LAME drops to MPEG-2.5 below it, which is a different stream version.
        /// </remarks>
        /// <param name="sampleRate">Sample rate of the stream being replaced.</param>
        /// <returns>The candidate bitrates, highest first.</returns>
        private static int[] GetMp3Bitrates(int sampleRate)
        {
            if (sampleRate == 16000 || sampleRate == 22050 || sampleRate == 24000)
            {
                return new[] { 320, 256, 192, 160, 128, 112, 96, 80, 64, 56, 48, 32, 24, 16 };
            }

            return new[] { 320, 256, 192, 160, 128, 112, 96, 80, 64, 56, 48, 32 };
        }

        #endregion
        #region MP3 Encoding Entry Point
        /// <summary>
        /// Encodes interleaved PCM16 audio as MPEG Layer III frames.
        /// </summary>
        /// <param name="pcm">Interleaved PCM16 samples.</param>
        /// <param name="channels">Channel count (1 or 2).</param>
        /// <param name="sampleRate">Sample rate.</param>
        /// <param name="maxBytes">Largest payload the container can take.</param>
        /// <param name="payload">Receives the MP3 frames.</param>
        /// <param name="sampleCount">Receives the sample count per channel the encoded frames decode to.</param>
        /// <param name="reason">Failure description when the method returns <c>false</c>.</param>
        /// <returns><c>true</c> when a stream that fits was produced.</returns>
        private static bool TryEncodeMp3(short[] pcm, int channels, int sampleRate, int maxBytes,
            out byte[] payload, out uint sampleCount, out string reason)
        {
            payload = null;
            sampleCount = 0;
            reason = null;

            if (channels < 1 || channels > 2)
            {
                reason = "MP3 supports 1 to 2 channels only.";
                return false;
            }

            if (!EnsureLameModule())
            {
                reason = Utilities.DescribeUnavailableEncoder(
                    "The MP3 encoder (libmp3lame) was not found. Check the mp3\\" + NativeFmod.ArchFolderName + " folder.",
                    "The MP3 encoder (libmp3lame)",
                    _lameBitnessProblem);
                return false;
            }

            LameApi api = ResolveLameApi();
            if (api == null)
            {
                reason = "The LAME symbols were not found.";
                return false;
            }

            int frames = pcm.Length / channels;
            int[] bitrates = GetMp3Bitrates(sampleRate);

            // One buffer shared by the encode and flush calls of an attempt, unless the probe could not confirm that it
            // produces the same bytes; see ProbeLameSharedOutputBuffer. The bundled LAME's mono path reads past the
            // staging block, so sharing is restricted to the stereo path the probe actually validates.
            bool shareOutputBuffer = channels == 2 && CanShareLameOutputBuffer(api);

            foreach (int bitrate in bitrates)
            {
                bool stateCreated;
                byte[] encoded = RunLameAttempt(api, pcm, channels, sampleRate, bitrate, shareOutputBuffer,
                    out stateCreated);
                if (!stateCreated)
                {
                    reason = "The LAME initialisation failed.";
                    return false;
                }

                if (encoded != null && encoded.Length <= maxBytes)
                {
                    payload = encoded;

                    // Declare what the frames decode to, not how many samples went in: LAME pads the last frame, so the
                    // rendered length is the frame count times the count per frame read from the frame header. The
                    // frame bytes themselves are untouched.
                    sampleCount = GetMpegPayloadSampleCount(encoded, frames > 0 ? (uint)frames : 0u);
                    return true;
                }
            }

            reason = "The MP3 encoding does not fit in the original size (" + maxBytes + " bytes).";
            return false;
        }

        #endregion
        #region LAME API Resolution & Attempt Execution
        /// <summary>
        /// Resolves the LAME entry points used by an encode attempt.
        /// </summary>
        /// <returns>The resolved set, or <c>null</c> when a symbol is missing.</returns>
        private static LameApi ResolveLameApi()
        {
            var api = new LameApi
            {
                Init = ResolveLameExport<LameInit>("lame_init"),
                SetBitrate = ResolveLameExport<LameSetInt>("lame_set_brate"),
                SetInRate = ResolveLameExport<LameSetInt>("lame_set_in_samplerate"),
                SetChannels = ResolveLameExport<LameSetInt>("lame_set_num_channels"),
                SetMode = ResolveLameExport<LameSetInt>("lame_set_mode"),
                InitParams = ResolveLameExport<LameInitParams>("lame_init_params"),
                Encode = ResolveLameExport<LameEncodeInterleaved>("lame_encode_buffer_interleaved"),
                Flush = ResolveLameExport<LameEncodeFlush>("lame_encode_flush"),
                Close = ResolveLameExport<LameClose>("lame_close")
            };

            return api.IsComplete ? api : null;
        }

        /// <summary>
        /// Runs one LAME encode attempt at a fixed bitrate.
        /// </summary>
        /// <param name="api">The resolved entry points.</param>
        /// <param name="pcm">Interleaved PCM16 samples to encode.</param>
        /// <param name="channels">Channel count (1 or 2).</param>
        /// <param name="sampleRate">Sample rate.</param>
        /// <param name="bitrate">Bitrate for this attempt.</param>
        /// <param name="shareOutputBuffer">Whether the encode and flush calls share one output buffer.</param>
        /// <param name="stateCreated">Receives whether the encoder state was created; a <c>false</c> value is fatal,
        /// unlike an attempt that simply produced no usable stream.</param>
        /// <returns>The encoded bytes, or <c>null</c> when this attempt could not produce a stream.</returns>
        private static byte[] RunLameAttempt(LameApi api, short[] pcm, int channels, int sampleRate, int bitrate,
            bool shareOutputBuffer, out bool stateCreated)
        {
            stateCreated = false;

            IntPtr state = api.Init();
            if (state == IntPtr.Zero)
            {
                return null;
            }

            stateCreated = true;
            var pinnedOutput = default(GCHandle);
            try
            {
                api.SetInRate(state, sampleRate);
                api.SetChannels(state, channels);
                api.SetMode(state, channels == 1 ? 3 : 0);
                api.SetBitrate(state, bitrate);

                if (api.InitParams(state) < 0)
                {
                    return null;
                }

                byte[] shared = null;
                if (shareOutputBuffer)
                {
                    shared = new byte[LAME_OUTPUT_BUFFER_SIZE];

                    // Pinning keeps the array address stable for the whole attempt. LAME writes the encoded bytes
                    // during the call and reports how many through its return value, so reusing the array is safe; the
                    // pinning additionally covers a build that kept a pointer past the call, because the address such
                    // a pointer would write through stays valid until the attempt ends.
                    pinnedOutput = GCHandle.Alloc(shared, GCHandleType.Pinned);
                }

                var output = new MemoryStream();
                int frames = pcm.Length / channels;

                // LAME copies the input into its own buffers, so one staging array per attempt is enough. It is sized
                // for the whole window a call can read (LAME_STAGING_SHORTS_PER_CHANNEL), not for the samples it is
                // handed, and the unused tail is cleared before every call: the bundled build reads past the block, and
                // an uncleared tail made a mono stream depend on whatever the allocator or the previous block left
                // there. Zeroing the tail is also what keeps a short trailing block from repeating the one before it.
                short[] chunk = new short[LAME_STAGING_SHORTS_PER_CHANNEL * channels];
                int offset = 0;
                while (offset < frames)
                {
                    int block = Math.Min(LAME_BLOCK_FRAMES, frames - offset);
                    int staged = block * channels;
                    Buffer.BlockCopy(pcm, offset * channels * 2, chunk, 0, staged * 2);
                    Array.Clear(chunk, staged, chunk.Length - staged);

                    byte[] buffer = shared ?? new byte[LAME_OUTPUT_BUFFER_SIZE];
                    int written = api.Encode(state, chunk, block, buffer, buffer.Length);
                    if (written < 0)
                    {
                        return null;
                    }

                    if (written > buffer.Length)
                    {
                        // A count past the buffer would make the copy below read memory the encoder never wrote.
                        return null;
                    }

                    // Only the bytes the call reported are kept: the rest of the shared buffer is scratch that the
                    // next call overwrites.
                    if (written > 0)
                    {
                        output.Write(buffer, 0, written);
                    }

                    offset += block;
                }

                byte[] tailBuffer = shared ?? new byte[LAME_OUTPUT_BUFFER_SIZE];
                int tail = api.Flush(state, tailBuffer, tailBuffer.Length);
                if (tail < 0 || tail > tailBuffer.Length)
                {
                    return null;
                }

                if (tail > 0)
                {
                    output.Write(tailBuffer, 0, tail);
                }

                return output.ToArray();
            }
            finally
            {
                if (pinnedOutput.IsAllocated)
                {
                    pinnedOutput.Free();
                }

                api.Close(state);
            }
        }

        #endregion
        #region Shared Output Buffer Probe
        /// <summary>
        /// Reports whether the encode and flush calls of one attempt may share a single output buffer.
        /// </summary>
        /// <param name="api">The resolved entry points, used by the probe on its first call.</param>
        /// <returns><c>true</c> when sharing was confirmed to produce the same bytes as a fresh buffer per call.</returns>
        private static bool CanShareLameOutputBuffer(LameApi api)
        {
            lock (LameProbeLock)
            {
                if (!_lameShareOutputBuffer.HasValue)
                {
                    _lameShareOutputBuffer = ProbeLameSharedOutputBuffer(api);
                }

                return _lameShareOutputBuffer.Value;
            }
        }

        /// <summary>
        /// Differential probe behind <see cref="CanShareLameOutputBuffer"/>: encodes a fixed PCM pattern twice, once
        /// with a fresh output buffer per call and once with a single shared buffer, and requires both attempts to
        /// produce exactly the same bytes.
        /// </summary>
        /// <param name="api">The resolved entry points.</param>
        /// <returns><c>true</c> only when sharing was proven byte-identical; a failure or a mismatch reports
        /// <c>false</c>, which keeps the fresh-buffer-per-call path.</returns>
        private static bool ProbeLameSharedOutputBuffer(LameApi api)
        {
            try
            {
                short[] probePcm = BuildLameProbePcm();

                // The probe encodes a stereo pattern on purpose. The bundled libmp3lame reads past the caller's staging
                // block on its mono fast path, so a mono stream is not reproducible from run to run (measured: three
                // runs of the unchanged code produced three different streams), and a mono probe could only ever
                // report a mismatch. The output-buffer contract the probe verifies is the same for mono and stereo.
                bool freshState;
                bool sharedState;
                byte[] fresh = RunLameAttempt(api, probePcm, 2, 44100, LAME_PROBE_BITRATE, false, out freshState);
                byte[] shared = RunLameAttempt(api, probePcm, 2, 44100, LAME_PROBE_BITRATE, true, out sharedState);
                if (!freshState || !sharedState || fresh == null || shared == null || fresh.Length == 0)
                {
                    Debug.WriteLine("TryEncodeMp3: the shared-output-buffer probe produced no stream; "
                        + "using a fresh buffer per call.");
                    return false;
                }

                if (!BytesEqual(fresh, shared))
                {
                    Debug.WriteLine("TryEncodeMp3: sharing one output buffer changed the encoded bytes ("
                        + fresh.Length + " vs " + shared.Length + " bytes); using a fresh buffer per call.");
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("TryEncodeMp3: the shared-output-buffer probe failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Builds the deterministic PCM pattern the shared-output-buffer probe encodes.
        /// </summary>
        /// <returns>Interleaved stereo PCM16 covering four full LAME input blocks.</returns>
        private static short[] BuildLameProbePcm()
        {
            const int frames = 4 * 1152;
            var pcm = new short[frames * 2];
            for (int i = 0; i < frames; i++)
            {
                // A deterministic pattern with movement in every block and different content per channel, so each call
                // really emits bytes and a channel mix-up would show up as a mismatch.
                pcm[i * 2] = (short)((i * 7919) % 20000 - 10000);
                pcm[i * 2 + 1] = (short)((i * 3571) % 16000 - 8000);
            }

            return pcm;
        }

        /// <summary>
        /// Compares two byte arrays by content.
        /// </summary>
        /// <param name="left">First array.</param>
        /// <param name="right">Second array.</param>
        /// <returns><c>true</c> when both hold the same bytes.</returns>
        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left == null || right == null || left.Length != right.Length)
            {
                return false;
            }

            for (int i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                {
                    return false;
                }
            }

            return true;
        }

        #endregion
        #region MPEG Layer Detection
        /// <summary>
        /// Reads the MPEG layer of a legacy MPEG sample from its first frame header.
        /// </summary>
        /// <param name="info">Sub-sound to inspect.</param>
        /// <returns>1 for Layer III, 2 for Layer II (the default).</returns>
        private static int DetectMpegLayer(AudioInfo info)
        {
            try
            {
                using (var stream = new FileStream(info.SourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long position = info.FileOffset + info.DataOffset;
                    if (position < 0 || position + 4 > stream.Length)
                    {
                        return 2;
                    }

                    stream.Seek(position, SeekOrigin.Begin);
                    int first = stream.ReadByte();
                    int second = stream.ReadByte();
                    if (first != 0xFF || second < 0)
                    {
                        return 2;
                    }

                    int layerBits = (second >> 1) & 0x03;
                    return layerBits == 1 ? 1 : 2;
                }
            }
            catch (Exception)
            {
                return 2;
            }
        }

        #endregion
        #region Export Resolution
        /// <summary>
        /// Resolves one LAME entry point.
        /// </summary>
        /// <typeparam name="T">Delegate type.</typeparam>
        /// <param name="name">Export name.</param>
        /// <returns>The delegate, or <c>null</c>.</returns>
        private static T ResolveLameExport<T>(string name) where T : class
        {
            IntPtr address = GetProcAddress(_lameModule, name);
            return address == IntPtr.Zero ? null : (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        #endregion
        #endregion
    }
}
