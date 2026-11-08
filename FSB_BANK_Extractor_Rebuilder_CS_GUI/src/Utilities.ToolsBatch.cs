/**
 * @file Utilities.ToolsBatch.cs
 * @brief Partial of the Utilities helper class: container-at-once external decoding.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. During a batch extraction the delegated decoder is asked to convert
 * a whole container in one process (`-S 0`) instead of once per sub-sound, and the produced WAV files are cached for
 * the lifetime of the process. Temporary folders are deleted on process exit.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: vgmstream-cli
 *  - Last Update: 2026-11-09
 */

using System;
using System.Diagnostics;
using System.IO;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region Container-at-once External Decoding

        /// <summary>
        /// Converts every sub-sound of one container through vgmstream and returns the folder that holds the WAVs.
        /// </summary>
        /// <param name="info">A sub-sound of the container to convert.</param>
        /// <returns>The temporary folder with the decoded files, or <c>null</c> when the conversion failed.</returns>
        private static string DecodeWholeContainer(AudioInfo info)
        {
            string toolPath = GetVgmstreamToolPath();
            if (!File.Exists(toolPath) || !File.Exists(info.SourcePath))
            {
                return null;
            }

            string tempRoot = Path.Combine(Path.GetTempPath(), "fsbvgmb_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempRoot);

                string containerPath = info.SourcePath;
                if (info.FileOffset > 0)
                {
                    containerPath = Path.Combine(tempRoot, "chunk.fsb");
                    using (FileStream source = new FileStream(info.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (FileStream target = new FileStream(containerPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        source.Seek(info.FileOffset, SeekOrigin.Begin);
                        source.CopyTo(target);
                    }
                }

                string outputPattern = Path.Combine(tempRoot, "?04s.wav");
                ProcessStartInfo startInfo = new ProcessStartInfo(
                    toolPath,
                    string.Format("-S 0 -o \"{0}\" \"{1}\"", outputPattern, containerPath))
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

                    // Read stdout to the end and then stderr: a decoder that fills the stderr pipe while stdout is
                    // still open blocks the child and this read never returns, so the timeout below is never reached.
                    string stdout = process.StandardOutput.ReadToEnd();
                    string stderr = process.StandardError.ReadToEnd();

                    // Converting a large container takes longer than a single sub-sound.
                    if (!process.WaitForExit(EXTERNAL_DECODE_TIMEOUT_MS * 5))
                    {
                        try { process.Kill(); } catch (Exception) { }
                        Debug.WriteLine("vgmstream batch decode timed out for " + info.SourcePath);
                        TryDeleteDirectory(tempRoot);
                        return null;
                    }

                    if (process.ExitCode != 0)
                    {
                        Debug.WriteLine("vgmstream batch decode failed (exit " + process.ExitCode + "): " + stderr + stdout);
                        TryDeleteDirectory(tempRoot);
                        return null;
                    }
                }

                return tempRoot;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("vgmstream batch decode failed for " + info.SourcePath + ": " + ex.Message);
                TryDeleteDirectory(tempRoot);
                return null;
            }
        }

        /// <summary>
        /// Registers the process-exit cleanup that removes the cached decode folders.
        /// </summary>
        private static void RegisterExternalDecodeCleanup()
        {
            if (_externalDecodeCleanupRegistered)
            {
                return;
            }

            _externalDecodeCleanupRegistered = true;
            AppDomain.CurrentDomain.ProcessExit += (sender, args) => ClearExternalDecodeCache();
        }

        /// <summary>
        /// Deletes every temporary folder created for container-at-once decoding.
        /// </summary>
        public static void ClearExternalDecodeCache()
        {
            lock (ExternalDecodeCacheLock)
            {
                foreach (string folder in ExternalDecodeFolders.Values)
                {
                    TryDeleteDirectory(folder);
                }

                ExternalDecodeFolders.Clear();
            }
        }

        /// <summary>
        /// Deletes a directory and swallows failures, which only leave harmless files in the temp folder.
        /// </summary>
        /// <param name="path">The directory to delete. Can be <c>null</c>.</param>
        private static void TryDeleteDirectory(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path))
                {
                    Directory.Delete(path, true);
                }
            }
            catch (Exception)
            {
                // A leftover folder in the temp directory is harmless.
            }
        }

        #endregion
    }
}
