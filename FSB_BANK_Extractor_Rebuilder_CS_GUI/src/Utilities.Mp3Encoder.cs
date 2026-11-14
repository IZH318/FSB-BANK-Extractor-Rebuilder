/**
 * @file Utilities.Mp3Encoder.cs
 * @brief Partial of the Utilities helper class: MPEG Layer III encoding for legacy FSB rebuilds.
 *
 * @details
 * Some FSB3/4 banks store MPEG Layer III samples. A LAME build bundled in runtime\mp3\x86|x64 is called in-process
 * for both architectures. LAME writes the encoded bytes into the output buffer it is handed during the call and
 * reports the count through its return value, so every encode and flush call is given its own buffer. The same bitrate ladder used
 * for MP2 keeps the replacement inside the original sample window.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: libmp3lame
 *  - Last Update: 2026-11-14
 */

using System;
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

        private static IntPtr _lameModule;
        private static bool _lameProbed;

        #endregion
        #region LAME Module Loading & Availability
        /// <summary>
        /// Loads the bundled LAME library for the running architecture.
        /// </summary>
        /// <returns><c>true</c> when the encoder is available.</returns>
        private static bool EnsureLameModule()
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

                _lameModule = LoadLibraryW(candidate);
                if (_lameModule != IntPtr.Zero)
                {
                    break;
                }
            }

            return _lameModule != IntPtr.Zero;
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
        #region MP3 Encoding Entry Point
        /// <summary>
        /// Encodes interleaved PCM16 audio as MPEG Layer III frames.
        /// </summary>
        /// <param name="pcm">Interleaved PCM16 samples.</param>
        /// <param name="channels">Channel count (1 or 2).</param>
        /// <param name="sampleRate">Sample rate.</param>
        /// <param name="maxBytes">Largest payload the container can take.</param>
        /// <param name="payload">Receives the MP3 frames.</param>
        /// <param name="sampleCount">Receives the sample count per channel.</param>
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
                reason = "The MP3 encoder (libmp3lame) was not found. Check the mp3\\" + NativeFmod.ArchFolderName + " folder.";
                return false;
            }

            var lameInit = ResolveLameExport<LameInit>("lame_init");
            var setBitrate = ResolveLameExport<LameSetInt>("lame_set_brate");
            var setRate = ResolveLameExport<LameSetInt>("lame_set_in_samplerate");
            var setChannels = ResolveLameExport<LameSetInt>("lame_set_num_channels");
            var setMode = ResolveLameExport<LameSetInt>("lame_set_mode");
            var initParams = ResolveLameExport<LameInitParams>("lame_init_params");
            var encode = ResolveLameExport<LameEncodeInterleaved>("lame_encode_buffer_interleaved");
            var flush = ResolveLameExport<LameEncodeFlush>("lame_encode_flush");
            var close = ResolveLameExport<LameClose>("lame_close");
            if (lameInit == null || setBitrate == null || setRate == null || setChannels == null || setMode == null
                || initParams == null || encode == null || flush == null || close == null)
            {
                reason = "The LAME symbols were not found.";
                return false;
            }

            int frames = pcm.Length / channels;
            int[] bitrates = { 320, 256, 192, 160, 128, 112, 96, 80, 64, 56, 48, 32 };

            foreach (int bitrate in bitrates)
            {
                IntPtr state = lameInit();
                if (state == IntPtr.Zero)
                {
                    reason = "The LAME initialisation failed.";
                    return false;
                }

                byte[] encoded = null;
                bool initialized = false;
                try
                {
                    setRate(state, sampleRate);
                    setChannels(state, channels);
                    setMode(state, channels == 1 ? 3 : 0);
                    setBitrate(state, bitrate);

                    if (initParams(state) < 0)
                    {
                        // LAME must not be closed after a failed init_params; skip to the next bitrate.
                        continue;
                    }

                    initialized = true;
                    var output = new MemoryStream();
                    int offset = 0;
                    bool failed = false;
                    while (offset < frames)
                    {
                        int block = Math.Min(1152, frames - offset);
                        short[] chunk = new short[block * channels];
                        Buffer.BlockCopy(pcm, offset * channels * 2, chunk, 0, chunk.Length * 2);

                        // A fresh buffer per call: LAME writes the encoded bytes into the buffer it is handed and
                        // reports the count through its return value, so the array does not have to outlive the call.
                        byte[] buffer = new byte[16384];
                        int written = encode(state, chunk, block, buffer, buffer.Length);
                        if (written < 0)
                        {
                            failed = true;
                            break;
                        }

                        if (written > 0)
                        {
                            output.Write(buffer, 0, written);
                        }

                        offset += block;
                    }

                    if (failed)
                    {
                        continue;
                    }

                    byte[] tailBuffer = new byte[16384];
                    int tail = flush(state, tailBuffer, tailBuffer.Length);
                    if (tail > 0)
                    {
                        output.Write(tailBuffer, 0, tail);
                    }

                    encoded = output.ToArray();
                }
                finally
                {
                    if (initialized)
                    {
                        close(state);
                    }
                }

                if (encoded != null && encoded.Length <= maxBytes)
                {
                    payload = encoded;
                    sampleCount = (uint)frames;
                    return true;
                }
            }

            reason = "The MP3 encoding does not fit in the original size (" + maxBytes + " bytes).";
            return false;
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
