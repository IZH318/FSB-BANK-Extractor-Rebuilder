/**
 * @file Utilities.Tools.cs
 * @brief Partial of the Utilities helper class: external tool discovery and decoding delegation.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. Legacy FSB3/4 payloads flagged as Ogg Vorbis or CELT have no
 * decoder in the FMOD build it links against; legacy CELT is decoded in-process with libcelt first, and
 * what that cannot cover is handed to the optional vgmstream command-line decoder next to the executable:
 *   vgmstream\vgmstream-cli.exe   (vgmstream r2168)
 *   ffmpeg\ffmpeg.exe             (FFmpeg 7.1.1 essentials build)
 *   runtime\fmod\fsbank\fsbankcl.exe (FSBank build tool, shared by both architectures)
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API, vgmstream-cli, ffmpeg
 *  - Last Update: 2026-11-23
 */

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using FMOD;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region External Tool Discovery & Delegation

        /// <summary>
        /// Folder, next to the executable, where an optional vgmstream build may be placed.
        /// </summary>
        private const string VGMSTREAM_FOLDER_NAME = "vgmstream";

        /// <summary>
        /// File name of the vgmstream command-line decoder inside <see cref="VGMSTREAM_FOLDER_NAME"/>.
        /// </summary>
        private const string VGMSTREAM_EXE_NAME = "vgmstream-cli.exe";

        /// <summary>
        /// vgmstream release the application is prepared for.
        /// </summary>
        private const string VGMSTREAM_EXPECTED_VERSION = "r2168";

        /// <summary>
        /// Folder, next to the executable, that holds the bundled FFmpeg build.
        /// </summary>
        private const string FFMPEG_FOLDER_NAME = "ffmpeg";

        /// <summary>
        /// File name of the FFmpeg command-line encoder inside <see cref="FFMPEG_FOLDER_NAME"/>.
        /// </summary>
        private const string FFMPEG_EXE_NAME = "ffmpeg.exe";

        /// <summary>
        /// FFmpeg release the application is prepared for.
        /// </summary>
        private const string FFMPEG_EXPECTED_VERSION = "7.1.1";

        /// <summary>
        /// Sub-folder of <see cref="RUNTIME_FOLDER_NAME"/> that holds all FMOD-provided files.
        /// </summary>
        private const string FMOD_FOLDER_NAME = "fmod";

        /// <summary>
        /// Folder under <see cref="FMOD_FOLDER_NAME"/> that holds the bundled FSBank build tool.
        /// </summary>
        private const string FSBANK_FOLDER_NAME = "fsbank";

        /// <summary>
        /// Timeout applied to a single external decode so a stuck tool cannot block the caller forever.
        /// </summary>
        private const int EXTERNAL_DECODE_TIMEOUT_MS = 120000;

        /// <summary>
        /// Per-sample flag (FSOUND_OGG / FSOUND_CELT) marking a compressed Ogg Vorbis or CELT payload.
        /// </summary>
        private const uint LEGACY_FLAG_OGG_CELT = 0x08000000;

        /// <summary>
        /// Gets the full path of the optional vgmstream command-line decoder.
        /// </summary>
        /// <returns><c>&lt;application folder&gt;\vgmstream\vgmstream-cli.exe</c>.</returns>
        public static string GetVgmstreamToolPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, VGMSTREAM_FOLDER_NAME, VGMSTREAM_EXE_NAME);
        }

        /// <summary>
        /// Gets the full path of the bundled FSBank command-line build tool.
        /// </summary>
        /// <returns><c>&lt;application folder&gt;\runtime\fmod\fsbank\fsbankcl.exe</c>.</returns>
        /// <remarks>
        /// The FSBank tool is started as its own process, so one copy serves both architectures: the 2.03.11 SDK
        /// ships it for x64 only, and an x86 build can run it exactly like the x86 vgmstream build is run by the
        /// x64 one. The old <c>fsbank\fsbankcl.exe</c> location is still accepted as a fallback.
        /// </remarks>
        public static string GetFsBankToolPath()
        {
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string primary = Path.Combine(
                baseDirectory,
                RUNTIME_FOLDER_NAME,
                FMOD_FOLDER_NAME,
                FSBANK_FOLDER_NAME,
                AppConstants.FsBankExecutable);

            if (File.Exists(primary))
            {
                return primary;
            }

            return Path.Combine(baseDirectory, FSBANK_FOLDER_NAME, AppConstants.FsBankExecutable);
        }

        /// <summary>
        /// Reports whether the FSBank build tool could be located.
        /// </summary>
        /// <returns><c>true</c> when <see cref="GetFsBankToolPath"/> exists on disk.</returns>
        public static bool IsFsBankAvailable()
        {
            return File.Exists(GetFsBankToolPath());
        }

        /// <summary>
        /// Gets the full path of the bundled FFmpeg executable.
        /// </summary>
        /// <returns><c>&lt;application folder&gt;\ffmpeg\ffmpeg.exe</c>.</returns>
        /// <remarks>
        /// FFmpeg keeps its own folder because it is an independent backend, not a dependency of vgmstream: the
        /// vgmstream build links its own FFmpeg libraries, and this executable is only used when this application
        /// needs a decoder or encoder of its own.
        /// </remarks>
        public static string GetFfmpegToolPath()
        {
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FFMPEG_FOLDER_NAME, FFMPEG_EXE_NAME);
        }

        /// <summary>
        /// Reports whether the vgmstream decoder is present.
        /// </summary>
        /// <returns><c>true</c> when <c>vgmstream\vgmstream-cli.exe</c> exists next to the executable.</returns>
        public static bool IsVgmstreamAvailable()
        {
            return File.Exists(GetVgmstreamToolPath());
        }

        /// <summary>
        /// Reports whether the bundled FFmpeg executable is present.
        /// </summary>
        /// <returns><c>true</c> when <c>ffmpeg\ffmpeg.exe</c> exists next to the executable.</returns>
        public static bool IsFfmpegAvailable()
        {
            return File.Exists(GetFfmpegToolPath());
        }

        /// <summary>
        /// Describes the expected external tool versions, for diagnostics and user guidance.
        /// </summary>
        /// <returns>A human readable summary of the tool folders, expected versions and whether they were found.</returns>
        public static string DescribeExternalTools()
        {
            return string.Format(
                "vgmstream {0}: {1} ({2}); FFmpeg {3}: {4} ({5})",
                VGMSTREAM_EXPECTED_VERSION,
                IsVgmstreamAvailable() ? "found" : "missing",
                GetVgmstreamToolPath(),
                FFMPEG_EXPECTED_VERSION,
                IsFfmpegAvailable() ? "found" : "missing",
                GetFfmpegToolPath());
        }

        /// <summary>
        /// Reports whether the sample carries the legacy Ogg Vorbis / CELT codec flag.
        /// </summary>
        /// <param name="info">The sub-sound metadata.</param>
        /// <returns><c>true</c> for Ogg Vorbis / CELT bitstreams, which are tried in-process first and then through vgmstream.</returns>
        public static bool RequiresExternalDecoding(AudioInfo info)
        {
            return ((uint)info.Mode & LEGACY_FLAG_OGG_CELT) != 0;
        }

        /// <summary>
        /// Decodes one sub-sound through the vgmstream command-line decoder when it is available.
        /// </summary>
        /// <param name="info">The sub-sound to decode.</param>
        /// <returns>The decoded WAV bytes, or <c>null</c> when the tool is missing or the decode failed.</returns>
        /// <remarks>
        /// vgmstream expects a container file at offset 0, so sub-sounds that live inside a bank are carved out to a
        /// temporary file first. The subsong index is one-based, while <see cref="AudioInfo.Index"/> is zero-based.
        /// Temporary files are always removed, and a non-zero exit code or a missing output file is reported as a
        /// failure so the caller keeps its existing error path.
        /// </remarks>
        public static byte[] TryDecodeWithVgmstream(AudioInfo info, CancellationToken token = default(CancellationToken))
        {
            if (token.IsCancellationRequested)
            {
                return null;
            }

            string toolPath = GetVgmstreamToolPath();
            if (!File.Exists(toolPath) || !File.Exists(info.SourcePath))
            {
                // The tool is not shipped with this application, so this is the normal state of a build without it.
                // The reason is recorded through the shared diagnostic channel as well, because Debug.WriteLine is a
                // no-op in a release build and the extraction would otherwise fail with no explanation at all.
                string reason = !File.Exists(toolPath)
                    ? $"The vgmstream external decoder is missing ({toolPath}). This codec cannot be extracted without vgmstream\\{VGMSTREAM_EXE_NAME}."
                    : $"The source file could not be found: {info.SourcePath}";
                Utilities.RecordDiagnostic(reason);
                System.Diagnostics.Debug.WriteLine($"vgmstream delegation skipped for '{info.Name}': {reason}");
                return null;
            }

            // During a batch extraction the whole container is converted once and every sub-sound is served from
            // that output, so a file with hundreds of delegated sub-sounds costs a single external process.
            if (ExternalDecodeBatchMode && TryDecodeFromContainerCache(info, out byte[] batchedWav, token))
            {
                return batchedWav;
            }

            string tempRoot = Path.Combine(Path.GetTempPath(), "fsbvgm_" + Guid.NewGuid().ToString("N"));
            string containerPath = info.SourcePath;
            bool carved = false;

            try
            {
                Directory.CreateDirectory(tempRoot);

                if (info.FileOffset > 0)
                {
                    // The sub-sound belongs to an embedded FSB chunk; vgmstream only inspects the start of the file,
                    // so the chunk is copied from its offset to the end of that chunk (or of the file when the size is unknown).
                    containerPath = Path.Combine(tempRoot, "chunk.fsb");
                    using (FileStream source = new FileStream(info.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (FileStream target = new FileStream(containerPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        long chunkLength = CalculateFsbChunkLength(source, info.FileOffset);
                        source.Seek(info.FileOffset, SeekOrigin.Begin);
                        CopyStreamSegment(source, target, chunkLength);
                    }
                    carved = true;
                }

                string outputPath = Path.Combine(tempRoot, "decoded.wav");
                string arguments = string.Format(
                    "-s {0} -o \"{1}\" \"{2}\"",
                    info.Index + 1,
                    outputPath,
                    containerPath);

                ProcessStartInfo startInfo = new ProcessStartInfo(toolPath, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(toolPath)
                };

                using (Process process = new Process())
                {
                    process.StartInfo = startInfo;
                    process.Start();

                    // Both pipes are drained at the same time. Reading them one after the other lets a decoder that
                    // writes to the second pipe fill it and block forever, which also made the timeout below
                    // unreachable: the read of the first pipe never returned.
                    System.Threading.Tasks.Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
                    System.Threading.Tasks.Task<string> stderrTask = process.StandardError.ReadToEndAsync();

                    using (token.Register(() =>
                    {
                        try
                        {
                            if (!process.HasExited)
                            {
                                process.Kill();
                            }
                        }
                        catch
                        {
                        }
                    }))
                    {
                        if (token.IsCancellationRequested)
                        {
                            try { if (!process.HasExited) process.Kill(); } catch { }
                            return null;
                        }

                        if (!process.WaitForExit(EXTERNAL_DECODE_TIMEOUT_MS))
                        {
                            try { if (!process.HasExited) process.Kill(); } catch (Exception) { }

                            // The readers are given a moment to end before the process is disposed, so they cannot fault
                            // against a stream that is being closed under them.
                            try
                            {
                                System.Threading.Tasks.Task.WaitAll(
                                    new System.Threading.Tasks.Task[] { stdoutTask, stderrTask }, 2000);
                            }
                            catch (Exception)
                            {
                                // A reader that ends with an error after the kill has nothing left to report.
                            }

                            System.Diagnostics.Debug.WriteLine($"vgmstream timed out decoding '{info.Name}'.");
                            return null;
                        }
                    }

                    if (token.IsCancellationRequested)
                    {
                        return null;
                    }

                    // The process has ended, so the pipes are closed and both reads complete.
                    string stdout = stdoutTask.Result;
                    string stderr = stderrTask.Result;

                    if (process.ExitCode != 0 || !File.Exists(outputPath))
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"vgmstream failed for '{info.Name}' (exit {process.ExitCode}): {stderr}{stdout}");
                        return null;
                    }

                    byte[] wav = File.ReadAllBytes(outputPath);
                    return wav.Length > 44 ? wav : null;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"vgmstream delegation failed for '{info.Name}': {ex.Message}");
                return null;
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempRoot))
                    {
                        Directory.Delete(tempRoot, true);
                    }
                }
                catch (Exception)
                {
                    // A leftover temp folder is harmless; the OS cleans the temp directory.
                }

                if (carved)
                {
                    System.Diagnostics.Debug.WriteLine($"vgmstream: removed temporary container for '{info.Name}'.");
                }
            }
        }

        /// <summary>
        /// Enables container-at-once decoding for the duration of a batch extraction.
        /// </summary>
        public static bool ExternalDecodeBatchMode { get; set; }

        private static readonly object ExternalDecodeCacheLock = new object();
        private static readonly System.Collections.Generic.Dictionary<string, string> ExternalDecodeFolders =
            new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static bool _externalDecodeCleanupRegistered;

        private static bool TryDecodeFromContainerCache(AudioInfo info, out byte[] wavBytes, CancellationToken token = default(CancellationToken))
        {
            wavBytes = null;
            string key = info.SourcePath + "|" + info.FileOffset;
            string folder;

            lock (ExternalDecodeCacheLock)
            {
                if (!ExternalDecodeFolders.TryGetValue(key, out folder) || !Directory.Exists(folder))
                {
                    folder = DecodeWholeContainer(info, token);
                    if (folder == null)
                    {
                        return false;
                    }

                    ExternalDecodeFolders[key] = folder;
                    RegisterExternalDecodeCleanup();
                }
            }

            string decodedPath = Path.Combine(folder, (info.Index + 1).ToString("D4") + ".wav");
            if (!File.Exists(decodedPath))
            {
                return false;
            }

            wavBytes = File.ReadAllBytes(decodedPath);
            return wavBytes.Length > 44;
        }

        /// <summary>
        /// Reads the FSB header at the specified offset to determine the container chunk length.
        /// Returns the exact chunk size if valid, or the remaining stream length if unknown.
        /// </summary>
        internal static long CalculateFsbChunkLength(Stream stream, long offset)
        {
            long remaining = stream.Length - offset;
            if (remaining < 16)
            {
                return Math.Max(0, remaining);
            }

            long originalPos = stream.Position;
            try
            {
                stream.Seek(offset, SeekOrigin.Begin);
                byte[] header = new byte[64];
                int bytesRead = stream.Read(header, 0, (int)Math.Min(header.Length, remaining));
                if (bytesRead < 16)
                {
                    return Math.Max(0, remaining);
                }

                if (header[0] == 'F' && header[1] == 'S' && header[2] == 'B')
                {
                    byte ver = header[3];
                    if (ver == '5' && bytesRead >= 0x18)
                    {
                        uint version = BitConverter.ToUInt32(header, 4);
                        int headerSize = FsbSpecs.GetFsb5HeaderSize(version);
                        uint sampleHeadersSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x0C);
                        uint nameTableSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x10);
                        uint dataSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x14);
                        long totalSize = (long)headerSize + sampleHeadersSize + nameTableSize + dataSize;
                        if (totalSize > 0 && totalSize <= remaining)
                        {
                            return totalSize;
                        }
                    }
                    else if (ver == '4' && bytesRead >= 0x10)
                    {
                        uint shdrSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_FSB4_SHdrSize);
                        uint dataSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_FSB4_DataSize);
                        long totalSize = (long)FsbSpecs.HeaderSize_FSB4 + shdrSize + dataSize;
                        if (totalSize > 0 && totalSize <= remaining)
                        {
                            return totalSize;
                        }
                    }
                    else if (ver == '3' && bytesRead >= 0x10)
                    {
                        uint shdrSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_FSB3_SHdrSize);
                        uint dataSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_FSB3_DataSize);
                        long totalSize = (long)FsbSpecs.HeaderSize_FSB3 + shdrSize + dataSize;
                        if (totalSize > 0 && totalSize <= remaining)
                        {
                            return totalSize;
                        }
                    }
                    else if (ver == '2' && bytesRead >= 16)
                    {
                        uint shdrSize = BitConverter.ToUInt32(header, 8);
                        uint dataSize = BitConverter.ToUInt32(header, 12);
                        long totalSize = (long)FsbSpecs.HeaderSize_FSB2 + shdrSize + dataSize;
                        if (totalSize > 0 && totalSize <= remaining)
                        {
                            return totalSize;
                        }
                    }
                    else if (ver == '1' && bytesRead >= 12)
                    {
                        int numSamples = BitConverter.ToInt32(header, 4);
                        uint dataSize = BitConverter.ToUInt32(header, 8);
                        if (numSamples > 0)
                        {
                            long totalSize = (long)FsbSpecs.HeaderSize_FSB1 + (long)numSamples * FsbSpecs.Fsb1SampleHeaderSize + dataSize;
                            if (totalSize > 0 && totalSize <= remaining)
                            {
                                return totalSize;
                            }
                        }
                    }
                }

                return Math.Max(0, remaining);
            }
            finally
            {
                stream.Seek(originalPos, SeekOrigin.Begin);
            }
        }

        internal static void CopyStreamSegment(Stream source, Stream destination, long length)
        {
            byte[] buffer = new byte[81920];
            long remaining = length;
            while (remaining > 0)
            {
                int toRead = (int)Math.Min(buffer.Length, remaining);
                int read = source.Read(buffer, 0, toRead);
                if (read <= 0)
                {
                    break;
                }
                destination.Write(buffer, 0, read);
                remaining -= read;
            }
        }
        #endregion
    }
}
