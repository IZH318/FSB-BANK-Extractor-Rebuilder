/**
 * @file Utilities.VorbisEncoder.cs
 * @brief Partial of the Utilities helper class: in-process Ogg Vorbis encoding for legacy FSB rebuilds.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * FSB3/4 Vorbis samples store a complete Ogg stream, so a replacement can be produced with the bundled libvorbis
 * build. Only the encoder side of libvorbis and libogg is used; both are loaded from the architecture folder under
 * runtime\vorbis, which keeps x86 and x64 builds working with the same code.
 *
 * The encoder tries a descending quality ladder until the produced stream fits the original sample window, because
 * the container is patched in place and every following sample must stay where it is. libvorbis and libogg are
 * BSD 3-Clause; see LICENSES\LIBVORBIS_LICENSE.txt and LICENSES\LIBOGG_LICENSE.txt.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: libvorbis, libogg
 *  - Last Update: 2026-12-15
 */

using System;
using System.IO;
using System.Runtime.InteropServices;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region Ogg Vorbis Encoder

        #region Vorbis Interop Types & Encoder State
        /// <summary>LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR: search the module's own directory for its dependencies.</summary>
        private const uint LoadLibrarySearchDllLoadDir = 0x00000100;

        /// <summary>LOAD_LIBRARY_SEARCH_DEFAULT_DIRS: keep the standard application and system directories.</summary>
        private const uint LoadLibrarySearchDefaultDirs = 0x00001000;

        /// <summary>Dependency search policy used when loading libogg / libvorbis.</summary>
        private const uint LoadLibrarySearchFlags = LoadLibrarySearchDllLoadDir | LoadLibrarySearchDefaultDirs;

        /// <summary>
        /// Loads a native module with an explicit dependency search policy.
        /// </summary>
        /// <param name="fileName">Full path of the module.</param>
        /// <param name="file">Reserved; must be <see cref="IntPtr.Zero"/>.</param>
        /// <param name="flags">Search flags.</param>
        /// <returns>The module handle, or <see cref="IntPtr.Zero"/> when the load fails.</returns>
        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibraryExW(string fileName, IntPtr file, uint flags);

        /// <summary>
        /// libvorbis encoder info block.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct VorbisInfo
        {
            public int Version;
            public int Channels;
            public int Rate;
            public int BitrateUpper;
            public int BitrateNominal;
            public int BitrateLower;
            public int BitrateWindow;
            public IntPtr CodecSetup;
        }

        /// <summary>
        /// libvorbis comment block.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct VorbisComment
        {
            public IntPtr UserComments;
            public IntPtr CommentLengths;
            public int Comments;
            public IntPtr Vendor;
        }

        /// <summary>
        /// libogg packet description.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct OggPacket
        {
            public IntPtr Packet;
            public int Bytes;
            public int BOS;
            public int EOS;
            public long GranulePos;
            public long PacketNo;
        }

        /// <summary>
        /// libogg page description.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct OggPage
        {
            public IntPtr Header;
            public int HeaderLength;
            public IntPtr Body;
            public int BodyLength;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]

        private delegate void VorbisInfoInit(IntPtr info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int VorbisEncodeInitVbr(IntPtr info, int channels, int rate, float quality);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void VorbisInfoClear(IntPtr info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void VorbisCommentInit(IntPtr comment);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void VorbisCommentClear(IntPtr comment);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int VorbisAnalysisInit(IntPtr state, IntPtr info);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int VorbisBlockInit(IntPtr state, IntPtr block);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int VorbisAnalysisHeaderOut(IntPtr state, IntPtr comment, IntPtr packet1, IntPtr packet2, IntPtr packet3);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate IntPtr VorbisAnalysisBuffer(IntPtr state, int samples);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int VorbisAnalysisWrote(IntPtr state, int samples);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int VorbisAnalysisBlockOut(IntPtr state, IntPtr block);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int VorbisAnalysis(IntPtr block, IntPtr packet);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int VorbisBitrateAddBlock(IntPtr block);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int VorbisBitrateFlushPacket(IntPtr state, IntPtr packet);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void VorbisDspClear(IntPtr state);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void VorbisBlockClear(IntPtr block);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OggStreamInit(IntPtr state, int serial);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OggStreamPacketIn(IntPtr state, IntPtr packet);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OggStreamPageOut(IntPtr state, IntPtr page);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OggStreamFlush(IntPtr state, IntPtr page);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OggStreamClear(IntPtr state);

        private static IntPtr _vorbisModule;
        private static IntPtr _oggModule;
        private static bool _vorbisProbed;
        private static string _vorbisBitnessProblem;
        private static readonly object VorbisInitLock = new object();
        internal static string LastVorbisBitnessProblem { get { return _vorbisBitnessProblem; } }

        #endregion
        #region Vorbis Module Loading & Availability
        /// <summary>
        /// Loads the bundled libogg and libvorbis builds for the running architecture.
        /// </summary>
        /// <returns><c>true</c> when both modules and the encoder entry points are available.</returns>
        private static bool EnsureVorbisModules()
        {
            lock (VorbisInitLock)
            {
            if (_vorbisProbed)
            {
                return _vorbisModule != IntPtr.Zero && _oggModule != IntPtr.Zero;
            }

            _vorbisProbed = true;
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string runtimeRoot = Path.Combine(baseDirectory, RUNTIME_FOLDER_NAME);
            string[] folders =
            {
                Path.Combine(runtimeRoot, "vorbis", NativeFmod.ArchFolderName),
                Path.Combine(runtimeRoot, "vorbis"),
                Path.Combine(baseDirectory, "vorbis", NativeFmod.ArchFolderName),
                Path.Combine(baseDirectory, "vorbis")
            };

            foreach (string folder in folders)
            {
                // The x64 libvorbis build imports libogg64.dll while the x86 one imports libogg.dll, so the module
                // that is loaded has to be the one libvorbis itself resolves. Loading only libogg.dll left the x64
                // encoder unable to find its dependency, which surfaced as "encoder not found" on every rebuild.
                string oggPath = ResolveOggModulePath(folder);
                string vorbisPath = Path.Combine(folder, "libvorbis.dll");
                if (oggPath == null || !File.Exists(vorbisPath))
                {
                    continue;
                }

                if (!NativeLibraryBitness.IsCompatible(oggPath) || !NativeLibraryBitness.IsCompatible(vorbisPath))
                {
                    if (_vorbisBitnessProblem == null)
                    {
                        _vorbisBitnessProblem = !NativeLibraryBitness.IsCompatible(oggPath) ? oggPath : vorbisPath;
                    }
                    continue;
                }

                // libvorbis links against libogg by name (the x64 build imports libogg64.dll), so its own folder
                // must take part in the dependency search. Plain LoadLibraryW only searches the application and
                // system directories and fails with "module not found".
                _oggModule = LoadLibraryExW(oggPath, IntPtr.Zero, LoadLibrarySearchFlags);
                _vorbisModule = LoadLibraryExW(vorbisPath, IntPtr.Zero, LoadLibrarySearchFlags);
                if (_oggModule != IntPtr.Zero && _vorbisModule != IntPtr.Zero)
                {
                    _vorbisBitnessProblem = null;
                    break;
                }

                _vorbisModule = IntPtr.Zero;
                _oggModule = IntPtr.Zero;
            }

            return _vorbisModule != IntPtr.Zero && _oggModule != IntPtr.Zero;
            }
        }

        /// <summary>
        /// Finds the libogg module that the libvorbis build in a folder imports.
        /// </summary>
        /// <param name="folder">Folder that holds the Vorbis build. Must not be null.</param>
        /// <returns>The module path to load, or <c>null</c> when the folder holds no usable libogg.</returns>
        /// <remarks>
        /// The 32-bit libvorbis was linked against <c>libogg.dll</c> and the 64-bit one against <c>libogg64.dll</c>.
        /// A 64-bit process therefore prefers <c>libogg64.dll</c> and falls back to <c>libogg.dll</c> for a build
        /// linked the other way round; a 32-bit process looks only for <c>libogg.dll</c>, so a folder that carries
        /// only <c>libogg64.dll</c> yields no usable module for it.
        /// </remarks>
        private static string ResolveOggModulePath(string folder)
        {
            string archPath = Path.Combine(folder, "libogg64.dll");
            if (Environment.Is64BitProcess && File.Exists(archPath))
            {
                return archPath;
            }

            string plainPath = Path.Combine(folder, "libogg.dll");
            if (File.Exists(plainPath))
            {
                return plainPath;
            }

            return Environment.Is64BitProcess && File.Exists(archPath) ? archPath : null;
        }

        /// <summary>
        /// Reports whether an Ogg Vorbis replacement can be produced in this build.
        /// </summary>
        /// <returns><c>true</c> when the bundled encoder is available.</returns>
        private static bool IsVorbisEncoderAvailable()
        {
            return EnsureVorbisModules();
        }

        #endregion
        #region Vorbis Encoding Entry Points
        /// <summary>
        /// Encodes interleaved PCM16 audio as a complete Ogg Vorbis stream.
        /// </summary>
        /// <param name="pcm">Interleaved PCM16 samples.</param>
        /// <param name="channels">Channel count (1 or 2).</param>
        /// <param name="sampleRate">Sample rate.</param>
        /// <param name="maxBytes">Largest payload the container can take.</param>
        /// <param name="payload">Receives the Ogg stream.</param>
        /// <param name="sampleCount">Receives the sample count per channel.</param>
        /// <param name="reason">Failure description when the method returns <c>false</c>.</param>
        /// <returns><c>true</c> when a stream that fits was produced.</returns>
        private static bool TryEncodeOggVorbis(short[] pcm, int channels, int sampleRate, int maxBytes,
            out byte[] payload, out uint sampleCount, out string reason)
        {
            payload = null;
            sampleCount = 0;
            reason = null;

            if (channels < 1 || channels > 2)
            {
                reason = "Ogg Vorbis supports 1 to 2 channels only.";
                return false;
            }

            if (!EnsureVorbisModules())
            {
                reason = Utilities.DescribeUnavailableEncoder(
                    "The libvorbis/libogg encoder was not found (vorbis\\" + NativeFmod.ArchFolderName + ").",
                    "The libvorbis/libogg encoder",
                    _vorbisBitnessProblem);
                return false;
            }

            float[] qualities = { 0.5f, 0.4f, 0.3f, 0.2f, 0.1f, 0.05f, 0.02f, 0f };
            foreach (float quality in qualities)
            {
                byte[] encoded = EncodeVorbisAtQuality(pcm, channels, sampleRate, quality, out reason);
                if (encoded == null)
                {
                    return false;
                }

                if (encoded.Length <= maxBytes)
                {
                    payload = encoded;
                    sampleCount = (uint)(pcm.Length / channels);
                    return true;
                }
            }

            reason = "The Ogg Vorbis encoding does not fit in the original size (" + maxBytes + " bytes).";
            return false;
        }

        /// <summary>
        /// Encodes one complete Ogg Vorbis stream at the requested VBR quality.
        /// </summary>
        /// <param name="pcm">Interleaved PCM16 samples.</param>
        /// <param name="channels">Channel count.</param>
        /// <param name="sampleRate">Sample rate.</param>
        /// <param name="quality">VBR quality from 0 to 1.</param>
        /// <param name="reason">Failure description when encoding fails.</param>
        /// <returns>The stream bytes, or <c>null</c>.</returns>
        private static byte[] EncodeVorbisAtQuality(short[] pcm, int channels, int sampleRate, float quality, out string reason)
        {
            reason = null;
            IntPtr infoPtr = IntPtr.Zero;
            IntPtr commentPtr = IntPtr.Zero;
            IntPtr dspPtr = IntPtr.Zero;
            IntPtr blockPtr = IntPtr.Zero;
            IntPtr streamPtr = IntPtr.Zero;
            IntPtr packetPtr = IntPtr.Zero;
            IntPtr pagePtr = IntPtr.Zero;
            var headerPackets = new IntPtr[3];

            try
            {
                var infoInit = ResolveVorbisExport<VorbisInfoInit>("vorbis_info_init");
                var encodeInit = ResolveVorbisExport<VorbisEncodeInitVbr>("vorbis_encode_init_vbr");
                var infoClear = ResolveVorbisExport<VorbisInfoClear>("vorbis_info_clear");
                var commentInit = ResolveVorbisExport<VorbisCommentInit>("vorbis_comment_init");
                var commentClear = ResolveVorbisExport<VorbisCommentClear>("vorbis_comment_clear");
                var analysisInit = ResolveVorbisExport<VorbisAnalysisInit>("vorbis_analysis_init");
                var blockInit = ResolveVorbisExport<VorbisBlockInit>("vorbis_block_init");
                var headerOut = ResolveVorbisExport<VorbisAnalysisHeaderOut>("vorbis_analysis_headerout");
                var analysisBuffer = ResolveVorbisExport<VorbisAnalysisBuffer>("vorbis_analysis_buffer");
                var analysisWrote = ResolveVorbisExport<VorbisAnalysisWrote>("vorbis_analysis_wrote");
                var blockOut = ResolveVorbisExport<VorbisAnalysisBlockOut>("vorbis_analysis_blockout");
                var analysis = ResolveVorbisExport<VorbisAnalysis>("vorbis_analysis");
                var addBlock = ResolveVorbisExport<VorbisBitrateAddBlock>("vorbis_bitrate_addblock");
                var flushPacket = ResolveVorbisExport<VorbisBitrateFlushPacket>("vorbis_bitrate_flushpacket");
                var dspClear = ResolveVorbisExport<VorbisDspClear>("vorbis_dsp_clear");
                var blockClear = ResolveVorbisExport<VorbisBlockClear>("vorbis_block_clear");
                var streamInit = ResolveOggExport<OggStreamInit>("ogg_stream_init");
                var packetIn = ResolveOggExport<OggStreamPacketIn>("ogg_stream_packetin");
                var pageOut = ResolveOggExport<OggStreamPageOut>("ogg_stream_pageout");
                var streamFlush = ResolveOggExport<OggStreamFlush>("ogg_stream_flush");
                var streamClear = ResolveOggExport<OggStreamClear>("ogg_stream_clear");

                if (infoInit == null || encodeInit == null || commentInit == null || analysisInit == null
                    || blockInit == null || headerOut == null || analysisBuffer == null || analysisWrote == null
                    || blockOut == null || analysis == null || addBlock == null || flushPacket == null
                    || streamInit == null || packetIn == null || pageOut == null || streamFlush == null)
                {
                    reason = "The libvorbis/libogg encoder symbols were not found.";
                    return null;
                }

                // The C structures are allocated unmanaged so libvorbis owns their layout; only info/comment are
                // written from here.
                infoPtr = Marshal.AllocHGlobal(256);
                commentPtr = Marshal.AllocHGlobal(256);
                dspPtr = Marshal.AllocHGlobal(64 * 1024);
                blockPtr = Marshal.AllocHGlobal(64 * 1024);
                streamPtr = Marshal.AllocHGlobal(64 * 1024);
                packetPtr = Marshal.AllocHGlobal(128);
                pagePtr = Marshal.AllocHGlobal(128);
                for (int i = 0; i < 3; i++) headerPackets[i] = Marshal.AllocHGlobal(128);
                ZeroMemory(infoPtr, 256);
                ZeroMemory(commentPtr, 256);
                ZeroMemory(dspPtr, 64 * 1024);
                ZeroMemory(blockPtr, 64 * 1024);
                ZeroMemory(streamPtr, 64 * 1024);
                ZeroMemory(packetPtr, 128);
                ZeroMemory(pagePtr, 128);

                infoInit(infoPtr);
                int result = encodeInit(infoPtr, channels, sampleRate, quality);
                if (result != 0)
                {
                    reason = "vorbis_encode_init_vbr failed (code " + result + ").";
                    return null;
                }

                commentInit(commentPtr);
                result = analysisInit(dspPtr, infoPtr);
                if (result != 0)
                {
                    reason = "vorbis_analysis_init failed (code " + result + ").";
                    return null;
                }

                result = blockInit(dspPtr, blockPtr);
                if (result != 0)
                {
                    reason = "vorbis_block_init failed (code " + result + ").";
                    return null;
                }

                result = streamInit(streamPtr, 0x4F6767);
                if (result != 0)
                {
                    reason = "ogg_stream_init failed (code " + result + ").";
                    return null;
                }

                result = headerOut(dspPtr, commentPtr, headerPackets[0], headerPackets[1], headerPackets[2]);
                if (result != 0)
                {
                    reason = "vorbis_analysis_headerout failed (code " + result + ").";
                    return null;
                }

                var output = new MemoryStream();
                for (int i = 0; i < 3; i++)
                {
                    packetIn(streamPtr, headerPackets[i]);

                    // Each header packet is emitted as its own page, which is what the Vorbis encapsulation
                    // requires; a plain pageout can hold them back until the first audio pages are full.
                    DrainPages(streamPtr, pagePtr, pageOut, streamFlush, true, output);
                }

                int frames = pcm.Length / channels;
                var floatBuffer = new float[2048];
                int offset = 0;
                while (offset < frames)
                {
                    int block = Math.Min(1024, frames - offset);
                    IntPtr channelsPtr = analysisBuffer(dspPtr, block);
                    if (channelsPtr == IntPtr.Zero)
                    {
                        reason = "vorbis_analysis_buffer failed.";
                        return null;
                    }

                    for (int channel = 0; channel < channels; channel++)
                    {
                        IntPtr target = Marshal.ReadIntPtr(channelsPtr, channel * IntPtr.Size);
                        for (int i = 0; i < block; i++)
                        {
                            floatBuffer[i] = pcm[(offset + i) * channels + channel] / 32768f;
                        }

                        Marshal.Copy(floatBuffer, 0, target, block);
                    }

                    analysisWrote(dspPtr, block);
                    offset += block;
                }

                analysisWrote(dspPtr, 0);

                while (blockOut(dspPtr, blockPtr) == 1)
                {
                    analysis(blockPtr, IntPtr.Zero);
                    addBlock(blockPtr);
                    while (flushPacket(dspPtr, packetPtr) == 1)
                    {
                        packetIn(streamPtr, packetPtr);
                        DrainPages(streamPtr, pagePtr, pageOut, streamFlush, false, output);
                    }
                }

                // Final drain: flush the held-back pages so the tail of the audio and the EOS page are written.
                DrainPages(streamPtr, pagePtr, pageOut, streamFlush, true, output);
                return output.ToArray();
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return null;
            }
            finally
            {
                // The order matters: vorbis_dsp_clear reads vi->channels to release the per-channel PCM buffers,
                // so the info block must stay intact until the dsp state has been torn down.
                if (blockPtr != IntPtr.Zero) { var clear = ResolveVorbisExport<VorbisBlockClear>("vorbis_block_clear"); clear?.Invoke(blockPtr); }
                if (dspPtr != IntPtr.Zero) { var clear = ResolveVorbisExport<VorbisDspClear>("vorbis_dsp_clear"); clear?.Invoke(dspPtr); }
                if (infoPtr != IntPtr.Zero) { var clear = ResolveVorbisExport<VorbisInfoClear>("vorbis_info_clear"); clear?.Invoke(infoPtr); }
                if (commentPtr != IntPtr.Zero) { var clear = ResolveVorbisExport<VorbisCommentClear>("vorbis_comment_clear"); clear?.Invoke(commentPtr); }
                if (streamPtr != IntPtr.Zero) { var clear = ResolveOggExport<OggStreamClear>("ogg_stream_clear"); clear?.Invoke(streamPtr); }

                foreach (IntPtr pointer in new[] { infoPtr, commentPtr, dspPtr, blockPtr, streamPtr, packetPtr, pagePtr, headerPackets[0], headerPackets[1], headerPackets[2] })
                {
                    if (pointer != IntPtr.Zero)
                    {
                        Marshal.FreeHGlobal(pointer);
                    }
                }
            }
        }

        #endregion
        #region Ogg Page Drain & Output
        /// <summary>
        /// Copies every complete Ogg page currently queued in the stream to the output.
        /// </summary>
        /// <param name="stream">Ogg stream state.</param>
        /// <param name="page">Scratch page block.</param>
        /// <param name="pageOut">Page writer.</param>
        /// <param name="flush">Page flusher, used only when <paramref name="flushPending"/> is set.</param>
        /// <param name="flushPending">
        /// <c>true</c> to also emit the partially filled pages still held by the stream. <c>ogg_stream_pageout</c>
        /// only returns pages that are full, so the tail of the stream is otherwise never written.
        /// </param>
        /// <param name="output">Destination stream.</param>
        private static void DrainPages(IntPtr stream, IntPtr page, OggStreamPageOut pageOut, OggStreamFlush flush,
            bool flushPending, MemoryStream output)
        {
            while (pageOut(stream, page) == 1)
            {
                WritePage(page, output);
            }

            // A flush writes the pages that are completed but not yet full, including the EOS page on the final
            // call. Without it the last partial page of audio and the end-of-stream marker are dropped.
            if (flushPending && flush != null)
            {
                while (flush(stream, page) == 1)
                {
                    WritePage(page, output);
                }
            }
        }

        /// <summary>
        /// Appends one Ogg page to the output stream.
        /// </summary>
        /// <param name="page">Page block filled by libogg.</param>
        /// <param name="output">Destination stream.</param>
        private static void WritePage(IntPtr page, MemoryStream output)
        {
            OggPage value = (OggPage)Marshal.PtrToStructure(page, typeof(OggPage));
            if (value.HeaderLength > 0 && value.Header != IntPtr.Zero)
            {
                byte[] header = new byte[value.HeaderLength];
                Marshal.Copy(value.Header, header, 0, header.Length);
                output.Write(header, 0, header.Length);
            }

            if (value.BodyLength > 0 && value.Body != IntPtr.Zero)
            {
                byte[] body = new byte[value.BodyLength];
                Marshal.Copy(value.Body, body, 0, body.Length);
                output.Write(body, 0, body.Length);
            }
        }

        #endregion
        #region Export Resolution & Memory Helpers
        /// <summary>
        /// Resolves one libvorbis entry point.
        /// </summary>
        /// <typeparam name="T">Delegate type.</typeparam>
        /// <param name="name">Export name.</param>
        /// <returns>The delegate, or <c>null</c>.</returns>
        private static T ResolveVorbisExport<T>(string name) where T : class
        {
            IntPtr address = GetProcAddress(_vorbisModule, name);
            return address == IntPtr.Zero ? null : (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        /// <summary>
        /// Resolves one libogg entry point.
        /// </summary>
        /// <typeparam name="T">Delegate type.</typeparam>
        /// <param name="name">Export name.</param>
        /// <returns>The delegate, or <c>null</c>.</returns>
        private static T ResolveOggExport<T>(string name) where T : class
        {
            IntPtr address = GetProcAddress(_oggModule, name);
            return address == IntPtr.Zero ? null : (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        /// <summary>
        /// Clears a native buffer.
        /// </summary>
        /// <param name="pointer">Buffer start.</param>
        /// <param name="bytes">Buffer size.</param>
        private static void ZeroMemory(IntPtr pointer, int bytes)
        {
            byte[] zero = new byte[bytes];
            Marshal.Copy(zero, 0, pointer, bytes);
        }

        #endregion
        #endregion
    }
}
