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
 *  - Last Update: 2026-12-11
 */

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region Container-at-once External Decoding

        /// <summary>
        /// Converts every sub-sound of one container through vgmstream and returns the folder that holds the WAVs.
        /// </summary>
        /// <param name="info">A sub-sound of the container to convert.</param>
        /// <param name="token">Cancellation token to terminate the external process early.</param>
        /// <returns>The temporary folder with the decoded files, or <c>null</c> when the conversion failed.</returns>
        private static string DecodeWholeContainer(AudioInfo info, CancellationToken token = default(CancellationToken))
        {
            string toolPath = GetVgmstreamToolPath();
            if (!File.Exists(toolPath) || !File.Exists(info.SourcePath))
            {
                return null;
            }

            string tempRoot = Path.Combine(AppSettings.EffectiveTempFolder, "fsbvgmb_" + Guid.NewGuid().ToString("N"));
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
                        long chunkLength = CalculateFsbChunkLength(source, info.FileOffset);
                        source.Seek(info.FileOffset, SeekOrigin.Begin);
                        CopyStreamSegment(source, target, chunkLength);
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

                    // Both pipes are drained at the same time. Reading them one after the other lets a decoder that
                    // keeps writing to the second pipe fill it and block forever, which also made the timeout below
                    // unreachable: the read of the first pipe would never return.
                    System.Threading.Tasks.Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
                    System.Threading.Tasks.Task<string> stderrTask = process.StandardError.ReadToEndAsync();

                    // Converting a large container takes longer than a single sub-sound.
                    if (token.IsCancellationRequested)
                    {
                        try { if (!process.HasExited) process.Kill(); } catch (Exception) { }
                        TryDeleteDirectory(tempRoot);
                        return null;
                    }

                    var tcs = new System.Threading.Tasks.TaskCompletionSource<bool>();
                    process.EnableRaisingEvents = true;
                    process.Exited += (s, e) => tcs.TrySetResult(true);
                    if (process.HasExited)
                    {
                        tcs.TrySetResult(true);
                    }

                    bool completed = false;
                    using (token.Register(() =>
                    {
                        try
                        {
                            if (!process.HasExited)
                            {
                                process.Kill();
                            }
                        }
                        catch (Exception) { }
                        tcs.TrySetCanceled();
                    }))
                    {
                        try
                        {
                            completed = tcs.Task.Wait(EXTERNAL_DECODE_TIMEOUT_MS * 5, token);
                        }
                        catch (OperationCanceledException)
                        {
                            completed = false;
                        }
                    }

                    if (!completed || token.IsCancellationRequested || !process.HasExited)
                    {
                        try { if (!process.HasExited) process.Kill(); } catch (Exception) { }

                        // Give the readers a moment to end before the process is disposed, so they cannot fault
                        // against a stream that is being closed under them.
                        try
                        {
                            System.Threading.Tasks.Task.WaitAll(
                                new System.Threading.Tasks.Task[] { stdoutTask, stderrTask }, 1000);
                        }
                        catch (Exception)
                        {
                            // A reader that ends with an error after the kill has nothing left to report.
                        }

                        Debug.WriteLine("vgmstream batch decode timed out or was cancelled for " + info.SourcePath);
                        TryDeleteDirectory(tempRoot);
                        return null;
                    }

                    // The process has ended, so the pipes are closed and both reads complete.
                    string stdout = stdoutTask.Result;
                    string stderr = stderrTask.Result;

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

        #endregion
    }
}
