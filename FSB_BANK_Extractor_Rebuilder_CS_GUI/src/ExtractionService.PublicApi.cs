/**
 * @file ExtractionService.PublicApi.cs
 * @brief Partial of the extraction service: the extraction entry points.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>ExtractionService</c> class (the FMOD container-to-WAV
 * extraction engine). It holds the public entry points <c>SetTotalFilesForSession</c>,
 * <c>ExtractAsync</c> and <c>ExtractSingleWavAsync</c>: the container-reuse batch loop (with its
 * try/finally session-log cleanup) and the single-stream decoder the batch loop falls back to.
 * The code is a verbatim move from the former single-file ExtractionService.cs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-14
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class ExtractionService
    {
        #region 4. Public Methods

        #region Session Setup
        /// <summary>
        /// Sets the total number of files for the current batch extraction session.
        /// </summary>
        /// <param name="total">The total count of files to be processed. Must be a non-negative number.</param>
        public void SetTotalFilesForSession(int total)
        {
            _totalFilesForSession = total >= 0 ? total : 0;
        }

        #endregion
        #region Batch Extraction Session Pipeline
        /// <summary>
        /// Extracts a list of audio nodes asynchronously to the specified location.
        /// </summary>
        /// <remarks>
        /// Processing steps:
        ///  1) Group nodes by their source FSB container to enable reuse.
        ///  2) Iterate through each container group.
        ///  3) Open the parent FSB container once per group.
        ///  4) For each audio item in the group, determine output path and initialize logger.
        ///  5) Extract the sub-sound using the open container handle.
        ///  6) Fallback to individual file extraction if container reuse fails.
        ///  7) Log the result and handle exceptions.
        /// </remarks>
        /// <param name="extractList">The list of TreeNodes containing AudioDataNode tags to extract. Must not be null.</param>
        /// <param name="userSelectedPath">The base output path. Can be a specific folder or the "##SAME_AS_SOURCE##" flag. Must not be null or empty.</param>
        /// <param name="enableVerboseLog">A flag to indicate whether detailed logging should be enabled.</param>
        /// <param name="progress">An IProgress instance to report progress back to the UI. Can be null if progress reporting is not required.</param>
        /// <param name="cancellationToken">
        /// Cancels the run, including the item in flight. A cancelled run returns the counts of the work that did
        /// finish, and no output is left partial.
        /// </param>
        /// <returns>
        /// A task that represents the asynchronous operation. The task result contains the count of successful
        /// extractions, the count of failed extractions, the total bytes written to disk, and one line per failure
        /// naming the item and the cause.
        /// </returns>
        public async Task<(int SuccessCount, int FailCount, long TotalBytes, IReadOnlyList<string> Failures)> ExtractAsync(
            List<TreeNode> extractList,
            string userSelectedPath,
            bool enableVerboseLog,
            IProgress<ProgressReport> progress,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            long totalExtractedBytes = 0;
            var failedExtractions = new ConcurrentBag<(string Context, Exception ex)>();
            int cancelledCount = 0;

            // Reset state for the new extraction session. Any writer retained from a previous run is
            // disposed before the map is cleared so its file handle is never leaked.
            DisposeLoggers();
            _loggers.Clear();
            _reservedOutputPaths.Clear();
            int totalFiles = extractList.Count;
            int processedCount = 0;

            // Step 1: Group nodes by their source FSB container to enable reuse.
            // This is a key optimization: by opening a container once, we avoid repeated file I/O
            // and header parsing for every single sub-sound within it.
            var groupedNodes = extractList
                .Where(n => n.Tag is AudioDataNode)
                .GroupBy(n =>
                {
                    var data = (AudioDataNode)n.Tag;
                    return (SourcePath: data.CachedAudio.SourcePath, Offset: data.CachedAudio.FileOffset);
                })
                .ToList();

            try
            {
                // Ask the delegated decoder for one conversion per container instead of one per sub-sound.
                Utilities.ExternalDecodeBatchMode = true;

                // A skipped external decoder or a similar recoverable fallback is reported only through
                // Debug.WriteLine by the helper layer, which a release build discards. Subscribing here turns the
                // reason into a visible failure line, so a delegated codec that cannot be decoded says why.
                _diagnosticHandler = message => failedExtractions.Add(("External decoder", new InvalidOperationException(message)));
                Utilities.DiagnosticReported += _diagnosticHandler;

                // This entire block is executed on a background thread.
                await Task.Run(async () =>
                {
                    // Step 2: Iterate through each container group.
                    foreach (var group in groupedNodes)
                    {
                        // Cancellation is honoured between items and between groups, so the item in flight always
                        // finishes and no output file is left half written.
                        if (cancellationToken.IsCancellationRequested)
                        {
                            break;
                        }

                        string containerPath = group.Key.SourcePath;
                        long containerOffset = group.Key.Offset;
                        Sound parentFsbSound = new Sound();
                        bool parentLoaded = false;

                        // FMOD stores the container offset in a 32-bit field. A bank larger than 4 GiB would wrap
                        // here and silently open a different chunk, so the whole group is refused instead.
                        if (containerOffset < 0 || containerOffset > uint.MaxValue)
                        {
                            foreach (TreeNode skipped in group)
                            {
                                failedExtractions.Add((containerPath,
                                    new NotSupportedException($"Container offset {containerOffset} exceeds the FMOD 32-bit file offset range.")));
                            }
                            System.Diagnostics.Debug.WriteLine($"Container offset {containerOffset} of '{containerPath}' exceeds the FMOD 32-bit file offset range.");
                            continue;
                        }

                        try
                        {
                            // Step 3: Open the parent FSB container once per group.
                            lock (_coreSystemLock)
                            {
                                CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO
                                {
                                    cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                                    fileoffset = (uint)containerOffset
                                };

                                RESULT res = _coreSystem.createSound(containerPath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out parentFsbSound);
                                if (res == RESULT.OK)
                                {
                                    parentLoaded = true;
                                }
                            }

                            // Iterate through all items belonging to this container.
                            foreach (var treeNode in group)
                            {
                                // A cancelled run skips this and every remaining item of the shard.
                                if (cancellationToken.IsCancellationRequested)
                                {
                                    Interlocked.Increment(ref cancelledCount);
                                    continue;
                                }

                                var audioNode = (AudioDataNode)treeNode.Tag;
                                var audioInfo = audioNode.CachedAudio;
                                int currentFileIndex = Interlocked.Increment(ref processedCount);

                                try
                                {
                                    // Step 4: For each audio item, determine output path and initialize logger.
                                    string finalDir, logDirectory;
                                    bool isStandaloneFsb = treeNode.Parent?.Parent == null;

                                    // Determine the final output directory and log file path based on user settings.
                                    if (userSelectedPath == PATH_FLAG_SAME_AS_SOURCE)
                                    {
                                        string sourceDir = Path.GetDirectoryName(audioInfo.SourcePath);
                                        if (isStandaloneFsb)
                                        {
                                            string fsbFolderName = Utilities.SanitizeFileName(Path.GetFileNameWithoutExtension(audioInfo.SourcePath));
                                            finalDir = Path.Combine(sourceDir, fsbFolderName);
                                            logDirectory = finalDir;
                                        }
                                        else
                                        {
                                            string bankFileName = Utilities.SanitizeFileName(Path.GetFileNameWithoutExtension(treeNode.Parent.Parent.Text));
                                            string fsbNodeName = Utilities.SanitizeFileName(Path.GetFileNameWithoutExtension(treeNode.Parent.Text));
                                            string bankFolder = Path.Combine(sourceDir, bankFileName);
                                            finalDir = Path.Combine(bankFolder, fsbNodeName);
                                            logDirectory = bankFolder;
                                        }
                                    }
                                    else
                                    {
                                        if (isStandaloneFsb)
                                        {
                                            string fsbFolderName = Utilities.SanitizeFileName(Path.GetFileNameWithoutExtension(audioInfo.SourcePath));
                                            finalDir = Path.Combine(userSelectedPath, fsbFolderName);
                                            logDirectory = finalDir;
                                        }
                                        else
                                        {
                                            string bankFileName = Utilities.SanitizeFileName(Path.GetFileNameWithoutExtension(treeNode.Parent.Parent.Text));
                                            string fsbNodeName = Utilities.SanitizeFileName(Path.GetFileNameWithoutExtension(treeNode.Parent.Text));
                                            string bankFolder = Path.Combine(userSelectedPath, bankFileName);
                                            finalDir = Path.Combine(bankFolder, fsbNodeName);
                                            logDirectory = bankFolder;
                                        }
                                    }
                                    // Sub-sounds can share a name, so a unique base name is required to avoid
                                    // overwriting a previously extracted file in the same directory.
                                    string outputBaseName = string.IsNullOrWhiteSpace(audioInfo.Name)
                                        ? $"Sub_{audioInfo.Index}"
                                        : Utilities.SanitizeFileName(audioInfo.Name);
                                    Directory.CreateDirectory(finalDir);
                                    string outputPath = ReserveUniqueOutputPath(finalDir, outputBaseName);

                                    // Initialize a logger for the target directory if verbose logging is enabled.
                                    if (enableVerboseLog)
                                    {
                                        _loggers.GetOrAdd(logDirectory, path =>
                                        {
                                            // The name used to be second-precision, but two runs started within the same second
                                            // opened the same file; the milliseconds suffix keeps each run's log separate.
                                            string logFileName = $"{LOG_FILE_PREFIX}{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}{LOG_FILE_EXTENSION}";
                                            string logFile = Path.Combine(path, logFileName);
                                            var newLogger = new LogWriter(logFile);
                                            newLogger.WriteRaw(LOG_HEADER_SEPARATOR);
                                            newLogger.WriteRaw($"[SESSION] Extraction Log Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
                                            newLogger.WriteRaw(LOG_HEADER_SEPARATOR);
                                            newLogger.WriteRaw($"[TOOL]    App Version:     {FSB_BANK_Extractor_Rebuilder_CS_GUI.AppVersion} ({FSB_BANK_Extractor_Rebuilder_CS_GUI.AppLastUpdate})");
                                            newLogger.WriteRaw($"[TOOL]    Developer:       {FSB_BANK_Extractor_Rebuilder_CS_GUI.AppDeveloper}");
                                            newLogger.WriteRaw($"[ENGINE]  FMOD API:        {FSB_BANK_Extractor_Rebuilder_CS_GUI.FmodFullVersion}");
                                            newLogger.WriteRaw($"[SYSTEM]  OS Version:      {Environment.OSVersion}");
                                            newLogger.WriteRaw($"[SYSTEM]  Processor Count: {Environment.ProcessorCount} Cores");
                                            newLogger.WriteRaw($"[PATH]    Exec Path:       {AppDomain.CurrentDomain.BaseDirectory}");
                                            newLogger.WriteRaw($"[TARGET]  Output Root:     {path}");
                                            newLogger.WriteRaw($"[QUEUE]   Total Files:     {_totalFilesForSession}");
                                            newLogger.WriteRaw(LOG_HEADER_SEPARATOR);
                                            newLogger.WriteRaw("");
                                            newLogger.WriteRaw(LOG_TSV_HEADER);
                                            return newLogger;
                                        });
                                    }

                                    Stopwatch sw = Stopwatch.StartNew();
                                    long writtenBytes = -1;

                                    // Create a progress handler to scale sub-progress to the overall progress range.
                                    var singleFileProgressHandler = new Progress<ProgressReport>(report =>
                                    {
                                        double fileProgressStart = ((double)(currentFileIndex - 1) / totalFiles) * 100.0;
                                        double fileProgressRange = 100.0 / totalFiles;
                                        int overallProgress = (int)(fileProgressStart + (report.Percentage / 100.0 * fileProgressRange));
                                        string statusText = $"[EXTRACTING] [{currentFileIndex}/{totalFiles}] {audioInfo.Name} | {report.Status}";
                                        progress?.Report(new ProgressReport(statusText, overallProgress));
                                    });

                                    // Step 5: Extract the sub-sound using the open container handle.
                                    // Legacy/IMA items must use the same in-memory strategy as single-item
                                    // extraction (Utilities.RequiresInMemoryDecoding); streaming them through the shared
                                    // container handle would write truncated PCM, so they fall through to
                                    // ExtractSingleWavAsync below instead. An FSB5 MPEG sample is not selected by
                                    // that helper and stays on the streaming path.
                                    if (parentLoaded && !Utilities.RequiresInMemoryDecoding(audioInfo))
                                    {
                                        Sound subSound = new Sound();
                                        bool subRetrieved = false;

                                        lock (_coreSystemLock)
                                        {
                                            if (parentFsbSound.getSubSound(audioInfo.Index, out subSound) == RESULT.OK)
                                            {
                                                subRetrieved = true;
                                            }
                                        }

                                        if (subRetrieved)
                                        {
                                            try
                                            {
                                                writtenBytes = await ExtractSoundDataAsync(subSound, audioInfo, outputPath, singleFileProgressHandler, false);
                                            }
                                            finally
                                            {
                                                lock (_coreSystemLock)
                                                {
                                                    // 'subSound' is a borrowed child of the parent container, so only its
                                                    // wrapper handle is cleared; the parent is released after the group.
                                                    Utilities.SafeClearHandle(ref subSound);
                                                }
                                            }
                                        }
                                    }

                                    // Step 6: Fallback to individual file extraction if container reuse fails.
                                    if (writtenBytes < 0)
                                    {
                                        // The streaming attempt writes only its .partial scratch file and leaves outputPath
                                        // untouched; this clears any file already at the reserved path before the fallback writes there.
                                        Utilities.TryDeleteFile(outputPath);
                                        writtenBytes = await ExtractSingleWavAsync(audioInfo, outputPath, singleFileProgressHandler, false);
                                    }

                                    sw.Stop();

                                    // Count the bytes of every successful extraction, independently of the log option,
                                    // so the reported total is correct even when verbose logging is disabled.
                                    if (writtenBytes >= 0)
                                    {
                                        Interlocked.Add(ref totalExtractedBytes, writtenBytes);
                                    }

                                    // Step 7: Log the result of the operation.
                                    if (writtenBytes >= 0 && enableVerboseLog && _loggers.TryGetValue(logDirectory, out var logger))
                                    {
                                        // Log detailed information about the successful extraction.
                                        var details = audioNode.GetDetails();

                                        string encoding = Utilities.GetDetailValue(details, "Format", "Encoding");
                                        if (string.IsNullOrEmpty(encoding))
                                        {
                                            encoding = audioInfo.Type.ToString();
                                        }
                                        string container = Utilities.GetDetailValue(details, "Format", "Container");
                                        if (string.IsNullOrEmpty(container))
                                        {
                                            container = audioInfo.Format.ToString();
                                        }
                                        string frequency = Utilities.GetDetailValue(details, "Format", "Frequency").Replace(" Hz", "");
                                        if (string.IsNullOrEmpty(frequency))
                                        {
                                            frequency = audioInfo.Frequency.ToString();
                                        }
                                        string duration = Utilities.GetDetailValue(details, "Time", "Duration (ms)");
                                        if (string.IsNullOrEmpty(duration))
                                        {
                                            duration = audioInfo.LengthMs.ToString();
                                        }
                                        string loopRange = $"{audioInfo.LoopStart} - {audioInfo.LoopEnd}";

                                        logger.LogTSV(LogWriter.LogLevel.INFO,
                                            Path.GetFileName(audioInfo.SourcePath),
                                            audioInfo.Name,
                                            "OK",
                                            encoding,
                                            container,
                                            audioInfo.Channels.ToString(),
                                            audioInfo.Bits.ToString(),
                                            frequency,
                                            duration,
                                            loopRange,
                                            $"0x{audioInfo.DataOffset:X}",
                                            outputPath,
                                            sw.ElapsedMilliseconds.ToString());
                                    }
                                }
                                catch (Exception ex)
                                {
                                    // Keep the item and the cause together: a bare count left the user with no way to
                                    // tell a locked file from a corrupt header. The message is also written to the TSV
                                    // log when verbose logging is on, where every successful row already goes.
                                    failedExtractions.Add((audioInfo.Name, ex));
                                    if (enableVerboseLog)
                                    {
                                        foreach (LogWriter failureLogger in _loggers.Values)
                                        {
                                            failureLogger.LogTSV(LogWriter.LogLevel.ERROR,
                                                Path.GetFileName(audioInfo.SourcePath),
                                                audioInfo.Name,
                                                "FAIL",
                                                audioInfo.Type.ToString(),
                                                audioInfo.Format.ToString(),
                                                audioInfo.Channels.ToString(),
                                                audioInfo.Bits.ToString(),
                                                audioInfo.Frequency.ToString(),
                                                audioInfo.LengthMs.ToString(),
                                                $"{audioInfo.LoopStart} - {audioInfo.LoopEnd}",
                                                $"0x{audioInfo.DataOffset:X}",
                                                string.Empty,
                                                "0",
                                                ex.Message);
                                        }
                                    }
                                }
                            }
                        }
                        finally
                        {
                            // Clean up the parent container after processing all items in the group.
                            lock (_coreSystemLock)
                            {
                                Utilities.SafeRelease(ref parentFsbSound);
                            }
                        }
                    }
                });
            }
            finally
            {
                // This runs on every exit path, including exception and cancellation, so that
                // no session log file handle is leaked; the map is then cleared so a later
                // session starts empty.
                DisposeLoggers();
                _loggers.Clear();
                Utilities.ExternalDecodeBatchMode = false;

                if (_diagnosticHandler != null)
                {
                    Utilities.DiagnosticReported -= _diagnosticHandler;
                    _diagnosticHandler = null;
                }
            }

            // One readable line per failure, so the caller can show what actually went wrong instead of only how many
            // items failed. The order of a ConcurrentBag is arbitrary, so it is sorted for a stable report.
            List<string> failures = failedExtractions
                .Select(f => $"{f.Context}: {f.ex.Message}")
                .OrderBy(line => line, StringComparer.OrdinalIgnoreCase)
                .ToList();

            int failCount = failures.Count;
            return (totalFiles - failCount - cancelledCount, failCount, totalExtractedBytes, failures);
        }

        #endregion
        #region Single-Stream WAV Extraction
        /// <summary>
        /// Extracts a single audio stream asynchronously to a .wav file.
        /// </summary>
        /// <remarks>
        /// This method serves as the core extraction unit and is also used as a fallback by the batch processor.
        /// It determines the optimal extraction strategy (streaming vs. in-memory) based on the audio format.
        /// A fallback to in-memory decoding is used for legacy formats (e.g., MPEG, IMA ADPCM) that may not
        /// stream correctly via FMOD's file-to-file API, ensuring maximum compatibility.
        /// </remarks>
        /// <param name="info">The <see cref="AudioInfo"/> value describing the audio to extract.</param>
        /// <param name="outputPath">The full path of the output .wav file. Must not be null or empty.</param>
        /// <param name="progress">An optional IProgress instance to report sub-progress. Can be null.</param>
        /// <param name="overwriteExisting">
        /// <c>true</c> to overwrite an existing file at <paramref name="outputPath"/>; <c>false</c> to fail when the file already exists.
        /// </param>
        /// <returns>A task that represents the asynchronous operation. The task result contains the total number of bytes written to the file.</returns>
        /// <exception cref="Exception">
        /// Thrown when extraction cannot produce a WAV with PCM audio, including when the MPEG plan refuses the sample.
        /// </exception>
        public async Task<long> ExtractSingleWavAsync(AudioInfo info, string outputPath, IProgress<ProgressReport> progress = null, bool overwriteExisting = true)
        {
            long bytesWritten = -1;

            await Task.Run(async () =>
            {
                Sound s = new Sound();
                Sound sub = new Sound();
                bool streamSuccess = false;

                // Determine the extraction strategy. This decision is shared with playback and with the
                // batch processor: non-FSB5 containers and IMA ADPCM are decoded in memory, while an
                // FSB5 MPEG sample stays on the direct streaming path.
                bool useInMemoryFallback = Utilities.RequiresInMemoryDecoding(info);

                // FMOD's fileoffset field is 32-bit, so a container beyond 4 GiB would wrap and open a different
                // chunk. The streaming path is consequently unavailable for such a container; the in-memory
                // decoder reads the offset as a 64-bit value and remains correct.
                if (!useInMemoryFallback && (info.FileOffset < 0 || info.FileOffset > uint.MaxValue))
                {
                    System.Diagnostics.Debug.WriteLine($"Sub-sound '{info.Name}' sits beyond the FMOD 32-bit file offset range; using the in-memory decoder.");
                    useInMemoryFallback = true;
                }

                // Attempt the primary, high-performance stream-to-disk method first.
                if (!useInMemoryFallback)
                {
                    try
                    {
                        // Lock the FMOD Core System to ensure thread-safe API calls from this background task.
                        lock (_coreSystemLock)
                        {
                            CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO
                            {
                                cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                                fileoffset = (uint)info.FileOffset
                            };
                            RESULT res = _coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out s);

                            if (res == RESULT.OK)
                            {
                                s.getNumSubSounds(out int num);
                                if (info.Index < num)
                                {
                                    s.getSubSound(info.Index, out sub);
                                }
                                else
                                {
                                    sub = s;
                                }
                            }
                        }

                        if (sub.hasHandle())
                        {
                            bytesWritten = await ExtractSoundDataAsync(sub, info, outputPath, progress, overwriteExisting);
                            streamSuccess = (bytesWritten >= 0);
                        }
                    }
                    catch (Exception ex)
                    {
                        // Log the failure and allow the process to continue to the fallback method.
                        System.Diagnostics.Debug.WriteLine($"Synchronous extraction failed: {ex.Message}");
                        streamSuccess = false;
                    }
                    finally
                    {
                        // Ensure FMOD resources are always released safely.
                        lock (_coreSystemLock)
                        {
                            if (sub.hasHandle() && sub.handle != s.handle)
                            {
                                // 'sub' is a borrowed child of 's' (from getSubSound); releasing it would free the
                                // parent's child twice, so only the wrapper handle is cleared. 's' is released below.
                                sub.clearHandle();
                            }
                            Utilities.SafeRelease(ref s);
                        }
                    }
                }

                // If the primary streaming method failed or was bypassed, attempt the in-memory fallback.
                if (!streamSuccess)
                {
                    try
                    {
                        progress?.Report(new ProgressReport("Using fallback decoder...", 30));

                        // The fallback method decodes the entire audio stream into a byte array first.
                        byte[] wavData = Utilities.GetDecodedWavBytes(_coreSystem, _coreSystemLock, info);

                        if (wavData != null)
                        {
                            double sizeMb = wavData.Length / AppConstants.BytesToMegabytes;
                            progress?.Report(new ProgressReport($"Writing {sizeMb:F2} MB to disk...", 80));

                            // Write to a scratch file first so a failure here cannot destroy an existing output.
                            string fallbackPartialPath = outputPath + PARTIAL_FILE_SUFFIX;
                            try
                            {
                                using (var fs = new FileStream(fallbackPartialPath, FileMode.Create, FileAccess.Write, FileShare.None, AppConstants.BufferSizeSmall, FileOptions.Asynchronous))
                                {
                                    await fs.WriteAsync(wavData, 0, wavData.Length);
                                    fs.Flush(true);
                                }
                                PublishExtractedFile(fallbackPartialPath, outputPath, overwriteExisting);
                            }
                            finally
                            {
                                Utilities.TryDeleteFile(fallbackPartialPath);
                            }
                            bytesWritten = wavData.Length;
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"Fallback extraction failed: {ex.Message}");
                        bytesWritten = -1;
                    }
                }
            });

            progress?.Report(new ProgressReport("Complete", 100));
            if (bytesWritten <= 0)
            {
                string truncation = Utilities.DescribeTruncatedFsb5(info);
                throw new Exception(truncation == null
                    ? $"Failed to extract audio: {info.Name}"
                    : $"Failed to extract audio: {info.Name} ({truncation})");
            }
            return bytesWritten;
        }

        #endregion
        #endregion
    }
}