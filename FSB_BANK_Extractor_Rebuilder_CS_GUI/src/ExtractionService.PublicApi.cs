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
 *  - Last Update: 2026-12-15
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
        #region Extraction Constants
        /// <summary>
        /// Context label attached to every message reported through <see cref="Utilities.RecordDiagnostic"/>.
        /// </summary>
        /// <remarks>
        /// The DiagnosticReported handler adds each such message to the failure list under this single label, even
        /// when it comes from an internal helper rather than an external decoder. Such a line is not an item, so the
        /// item count that subtracts from the reported success total excludes these entries.
        /// </remarks>
        private const string DiagnosticFailureContext = "External decoder";

        /// <summary>
        /// The size of a canonical WAV header, i.e. a WAV file that carries no PCM at all.
        /// </summary>
        private const int MIN_DECODED_WAV_LENGTH = 44;

        #endregion
        #region Batch Extraction Node Entry
        /// <summary>
        /// Extracts a list of audio nodes asynchronously to the specified location.
        /// </summary>
        /// <remarks>
        /// Processing steps:
        ///  1) Group nodes by their source FSB container to enable reuse, then split each group into shards.
        ///  2) Process the shards concurrently, up to the configured shard limit.
        ///  3) Open the parent FSB container once per shard.
        ///  4) For each audio item in the shard, determine output path and initialize logger.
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
        /// extractions, the count of failed extractions, the count of items skipped because the target already
        /// existed, the total bytes written to disk, and one line per failure naming the item and the cause.
        /// </returns>
        public Task<(int SuccessCount, int FailCount, int SkippedCount, long TotalBytes, IReadOnlyList<string> Failures)> ExtractAsync(
            List<TreeNode> extractList,
            string userSelectedPath,
            bool enableVerboseLog,
            IProgress<ProgressReport> progress,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            var snapshotItems = extractList?
                .Select(AudioNodeInfo.FromTreeNode)
                .Where(dto => dto != null)
                .ToList() ?? new List<AudioNodeInfo>();

            return ExtractAsync(snapshotItems, userSelectedPath, enableVerboseLog, progress, cancellationToken);
        }

        #endregion
        #region Batch Extraction Session Pipeline
        public async Task<(int SuccessCount, int FailCount, int SkippedCount, long TotalBytes, IReadOnlyList<string> Failures)> ExtractAsync(
            IReadOnlyList<AudioNodeInfo> extractList,
            string userSelectedPath,
            bool enableVerboseLog,
            IProgress<ProgressReport> progress,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            long totalExtractedBytes = 0;
            var failedExtractions = new ConcurrentBag<(string Context, Exception ex)>();
            int cancelledCount = 0;
            int skippedCount = 0;

            // Reset state for the new extraction session. Any writer retained from a previous run is
            // disposed before the map is cleared so its file handle is never leaked.
            DisposeLoggers();
            _loggers.Clear();
            _reservedOutputPaths.Clear();
            int totalFiles = extractList.Count;
            int processedCount = 0;

            // Overwrite is the only policy that needs the publish step to replace an existing file; the other
            // policies always write to a path this session reserved, which does not exist yet.
            bool overwriteExisting = AppSettings.DuplicatePolicy == "overwrite";

            // Group snapshot items by their source FSB container to enable reuse, then split each group
            // into shards. Every shard opens its own parent Sound handle, which lets the shards process
            // their items concurrently without sharing a native stream handle.
            var groupedNodes = new List<ContainerShard>();
            foreach (var containerGroup in extractList
                .GroupBy(dto => (SourcePath: dto.Audio.SourcePath, Offset: dto.Audio.FileOffset)))
            {
                var containerItems = containerGroup.ToList();
                int shardCount = Math.Min(MaxParallelContainerShards, containerItems.Count);
                for (int shardIndex = 0; shardIndex < shardCount; shardIndex++)
                {
                    var shardItems = new List<AudioNodeInfo>();
                    for (int itemIndex = shardIndex; itemIndex < containerItems.Count; itemIndex += shardCount)
                    {
                        shardItems.Add(containerItems[itemIndex]);
                    }

                    groupedNodes.Add(new ContainerShard(
                        containerGroup.Key.SourcePath,
                        containerGroup.Key.Offset,
                        shardItems));
                }
            }

            try
            {
                // Ask the delegated decoder for one conversion per container instead of one per sub-sound.
                Utilities.ExternalDecodeBatchMode = true;

                // The helper layer reports recoverable failures through Utilities.RecordDiagnostic, whose
                // DiagnosticReported event is subscribed here; every recorded message becomes a visible failure
                // line under the shared External decoder context, including messages from internal helpers.
                _diagnosticHandler = message => failedExtractions.Add((DiagnosticFailureContext, new InvalidOperationException(message)));
                Utilities.DiagnosticReported += _diagnosticHandler;

                // This entire block is executed on a background thread.
                await Task.Run(async () =>
                {
                    // Step 2: Process every shard concurrently. Each shard owns its parent Sound handle, while
                    // the shared FMOD lock still serializes the native calls themselves.
                    var shardTasks = new List<Task>();
                    using (var shardGate = new SemaphoreSlim(MaxParallelContainerShards))
                    {
                        for (int groupIndex = 0; groupIndex < groupedNodes.Count; groupIndex++)
                        {
                            int capturedGroupIndex = groupIndex;
                            shardTasks.Add(Task.Run(async () =>
                            {
                                await shardGate.WaitAsync().ConfigureAwait(false);
                                try
                                {
                                    await ProcessContainerShardAsync(capturedGroupIndex).ConfigureAwait(false);
                                }
                                finally
                                {
                                    shardGate.Release();
                                }
                            }));
                        }

                        await Task.WhenAll(shardTasks).ConfigureAwait(false);
                    }

                    async Task ProcessContainerShardAsync(int groupIndex)
                    {
                        var group = groupedNodes[groupIndex];

                        // Cancellation is honoured between items and between shards, and the token passed into the
                        // decoder aborts the item in flight too, so no output file is left half written.
                        if (cancellationToken.IsCancellationRequested)
                        {
                            Interlocked.Add(ref cancelledCount, group.Items.Count);
                            return;
                        }

                        // Opening the container uses the path the loader parsed; the user-facing failure lines use
                        // the container the user loaded, which differs for a decrypted copy.
                        string containerPath = group.SourcePath;
                        string displayContainerPath = Utilities.GetOriginalSourcePath(containerPath);
                        long containerOffset = group.Offset;
                        Sound parentFsbSound = new Sound();
                        bool parentLoaded = false;

                        // FMOD stores the container offset in a 32-bit field (CREATESOUNDEXINFO.fileoffset).
                        // Negative offsets are invalid; offsets > 4 GiB cannot be streamed via the parent FMOD sound,
                        // so they bypass parent container loading and delegate directly to individual in-memory extraction.
                        if (containerOffset < 0)
                        {
                            foreach (AudioNodeInfo skipped in group.Items)
                            {
                                failedExtractions.Add((displayContainerPath,
                                    new ArgumentOutOfRangeException(nameof(containerOffset), $"Container offset {containerOffset} is negative.")));
                            }
                            System.Diagnostics.Debug.WriteLine($"Container offset {containerOffset} of '{containerPath}' is negative.");
                            return;
                        }

                        bool canStreamParent = containerOffset <= uint.MaxValue;
                        if (!canStreamParent)
                        {
                            System.Diagnostics.Debug.WriteLine($"Container offset {containerOffset} of '{containerPath}' exceeds 32-bit range; delegating items to individual fallback.");
                        }

                        try
                        {
                            if (canStreamParent)
                            {
                                // Step 3: Open the parent FSB container once per shard.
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
                            }

                            // Iterate through all items belonging to this shard.
                            foreach (AudioNodeInfo item in group.Items)
                            {
                                // A cancelled run skips this and every remaining item of the shard.
                                if (cancellationToken.IsCancellationRequested)
                                {
                                    Interlocked.Increment(ref cancelledCount);
                                    continue;
                                }

                                var audioNode = item.AudioNode;
                                var audioInfo = item.Audio;
                                int currentFileIndex = Interlocked.Increment(ref processedCount);

                                try
                                {
                                    // Step 4: For each audio item, determine output path and initialize logger.
                                    string finalDir;
                                    bool isStandaloneFsb = item.IsStandaloneFsb;

                                    // The output folder follows the container the user loaded, not the decrypted temporary
                                    // copy the loader had to read. Otherwise a same-as-source extraction would write its
                                    // WAVs into the temp folder and name them after "fsbdec_??.
                                    string displaySourcePath = Utilities.GetDisplaySourcePath(audioInfo);

                                    // Determine the final output directory based on user settings. The log location no
                                    // longer depends on it: every log goes to the "logs" folder beside the executable.
                                    if (userSelectedPath == PATH_FLAG_SAME_AS_SOURCE)
                                    {
                                        string sourceDir = Path.GetDirectoryName(displaySourcePath);
                                        if (isStandaloneFsb)
                                        {
                                            string fsbFolderName = Utilities.SanitizeFileName(
                                                Path.GetFileNameWithoutExtension(displaySourcePath),
                                                Utilities.AvailableStemUnits(sourceDir, string.Empty, 0));
                                            finalDir = Path.Combine(sourceDir, fsbFolderName);
                                        }
                                        else
                                        {
                                            string bankFileName = Utilities.SanitizeFileName(
                                                Path.GetFileNameWithoutExtension(item.BankNodeText),
                                                Utilities.AvailableStemUnits(sourceDir, string.Empty, 0));
                                            string bankFolder = Path.Combine(sourceDir, bankFileName);
                                            string fsbNodeName = Utilities.SanitizeFileName(
                                                Path.GetFileNameWithoutExtension(item.FsbNodeText),
                                                Utilities.AvailableStemUnits(bankFolder, string.Empty, 0));
                                            finalDir = Path.Combine(bankFolder, fsbNodeName);
                                        }
                                    }
                                    else
                                    {
                                        if (isStandaloneFsb)
                                        {
                                            string fsbFolderName = Utilities.SanitizeFileName(
                                                Path.GetFileNameWithoutExtension(displaySourcePath),
                                                Utilities.AvailableStemUnits(userSelectedPath, string.Empty, 0));
                                            finalDir = Path.Combine(userSelectedPath, fsbFolderName);
                                        }
                                        else
                                        {
                                            string bankFileName = Utilities.SanitizeFileName(
                                                Path.GetFileNameWithoutExtension(item.BankNodeText),
                                                Utilities.AvailableStemUnits(userSelectedPath, string.Empty, 0));
                                            string bankFolder = Path.Combine(userSelectedPath, bankFileName);
                                            string fsbNodeName = Utilities.SanitizeFileName(
                                                Path.GetFileNameWithoutExtension(item.FsbNodeText),
                                                Utilities.AvailableStemUnits(bankFolder, string.Empty, 0));
                                            finalDir = Path.Combine(bankFolder, fsbNodeName);
                                        }
                                    }
                                    // Sub-sounds can share a name, so a unique base name is required to avoid
                                    // overwriting a previously extracted file in the same directory.
                                    string outputBaseName = string.IsNullOrWhiteSpace(audioInfo.Name)
                                        ? $"Sub_{audioInfo.Index}"
                                        : Utilities.SanitizeFileName(audioInfo.Name,
                                            Utilities.AvailableStemUnits(finalDir, ".wav", Utilities.OUTPUT_NAME_RESERVED_TAIL_UNITS));
                                    Directory.CreateDirectory(finalDir);
                                    bool skipDuplicate;
                                    string outputPath = ReserveUniqueOutputPath(finalDir, outputBaseName, out skipDuplicate);
                                    if (skipDuplicate)
                                    {
                                        // The saved policy keeps the file that is already there, so this item is
                                        // neither extracted nor counted as a failure.
                                        Interlocked.Increment(ref skippedCount);
                                        continue;
                                    }

                                    // Initialize a logger for the session if verbose logging is enabled. Every log lives
                                    // in the single "logs" folder beside the executable, so one report collects them
                                    // all; the output folder is recorded inside the log instead.
                                    if (enableVerboseLog)
                                    {
                                        // The key must be stable for the whole session and must never be null: a null
                                        // key would make GetOrAdd throw. The primary folder is the key even when the
                                        // writer itself falls back, so every lookup below finds the same entry.
                                        string logRoot = Utilities.GetLogDirectory() ?? Utilities.GetFallbackLogDirectory();

                                        // A read-only installation folder must not turn every item into a failure: the
                                        // writer falls back on its own when the folder it is given cannot be opened.
                                        if (!string.IsNullOrEmpty(logRoot))
                                        {
                                            lock (_loggerCreationLock)
                                            {
                                                _loggers.GetOrAdd(logRoot, _ =>
                                                {
                                                    // The name carries milliseconds so two runs started within the same
                                                    // second cannot open the same file.
                                                    string logFileName = $"{LOG_FILE_PREFIX}{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}{LOG_FILE_EXTENSION}";
                                                    LogWriter newLogger = Utilities.CreateLogWriter(logFileName, out _);
                                                    newLogger.WriteTimestamped(LOG_HEADER_SEPARATOR);
                                                    newLogger.WriteTimestamped($"[SESSION] Extraction Log Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
                                                    newLogger.WriteTimestamped(LOG_HEADER_SEPARATOR);
                                                    newLogger.WriteTimestamped($"[TOOL]    App Version:     {FSB_BANK_Extractor_Rebuilder_CS_GUI.AppVersion} ({FSB_BANK_Extractor_Rebuilder_CS_GUI.AppLastUpdate})");
                                                    newLogger.WriteTimestamped($"[TOOL]    Developer:       {FSB_BANK_Extractor_Rebuilder_CS_GUI.AppDeveloper}");
                                                    newLogger.WriteTimestamped($"[ENGINE]  FMOD API:        {FSB_BANK_Extractor_Rebuilder_CS_GUI.FmodFullVersion}");
                                                    newLogger.WriteTimestamped($"[SYSTEM]  OS Version:      {Environment.OSVersion}");
                                                    newLogger.WriteTimestamped($"[SYSTEM]  Processor Count: {Environment.ProcessorCount} Cores");
                                                    newLogger.WriteTimestamped($"[PATH]    Exec Path:       {AppDomain.CurrentDomain.BaseDirectory}");
                                                    newLogger.WriteTimestamped($"[TARGET]  Output Root:     {(userSelectedPath == PATH_FLAG_SAME_AS_SOURCE ? "same as source" : userSelectedPath)}");
                                                    newLogger.WriteTimestamped($"[QUEUE]   Total Files:     {_totalFilesForSession}");
                                                    newLogger.WriteTimestamped(LOG_HEADER_SEPARATOR);
                                                    newLogger.WriteTimestamped("");
                                                    newLogger.WriteVerbatim(LOG_TSV_HEADER);
                                                    return newLogger;
                                                });
                                            }
                                        }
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
                                    // Legacy/IMA items - and an MPEG sample whose decoded length cannot be verified from
                                    // its payload but whose payload is small enough to decode in memory - must use the
                                    // same in-memory strategy as single-item extraction
                                    // (Utilities.RequiresInMemoryExtraction); streaming them through the shared container
                                    // handle would write an empty, truncated or unverified-length WAV, so they fall
                                    // through to ExtractSingleWavAsync below instead.
                                    if (parentLoaded && !Utilities.RequiresInMemoryExtraction(audioInfo))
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
                                                writtenBytes = await ExtractSoundDataAsync(subSound, audioInfo, outputPath, singleFileProgressHandler, overwriteExisting, cancellationToken);
                                            }
                                            finally
                                            {
                                                lock (_coreSystemLock)
                                                {
                                                    // 'subSound' is a borrowed child of the parent container, so only its
                                                    // wrapper handle is cleared; the parent is released after the shard.
                                                    Utilities.SafeClearHandle(ref subSound);
                                                }
                                            }
                                        }
                                    }

                                    // Step 6: Fallback to individual file extraction if container reuse fails.
                                    if (writtenBytes < 0)
                                    {
                                        // The streaming attempt writes only its .partial scratch file and leaves outputPath
                                        // untouched; this deletes any file already at the reserved path before the fallback
                                        // starts, so that file is gone if the fallback then fails or the run is cancelled.
                                        Utilities.TryDeleteFile(outputPath);

                                        // The in-memory decoders share native state, so only one shard may run one at a time.
                                        await _inMemoryFallbackGate.WaitAsync().ConfigureAwait(false);
                                        try
                                        {
                                            writtenBytes = await ExtractSingleWavAsync(audioInfo, outputPath, singleFileProgressHandler, overwriteExisting, cancellationToken);
                                        }
                                        finally
                                        {
                                            _inMemoryFallbackGate.Release();
                                        }
                                    }

                                    if (writtenBytes < 0)
                                    {
                                        if (cancellationToken.IsCancellationRequested)
                                        {
                                            Interlocked.Increment(ref cancelledCount);
                                        }
                                        continue;
                                    }

                                    sw.Stop();

                                    // Count the bytes of every successful extraction, independently of the log option,
                                    // so the reported total is correct even when verbose logging is disabled.
                                    if (writtenBytes >= 0)
                                    {
                                        Interlocked.Add(ref totalExtractedBytes, writtenBytes);
                                    }

                                    // Step 7: Log the result of the operation.
                                    if (writtenBytes >= 0 && enableVerboseLog
                                        && (Utilities.GetLogDirectory() ?? Utilities.GetFallbackLogDirectory()) is string successLogRoot
                                        && _loggers.TryGetValue(successLogRoot, out var logger))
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
                                            SanitizeLogValue(Path.GetFileName(Utilities.GetDisplaySourcePath(audioInfo))),
                                            SanitizeLogValue(audioInfo.Name),
                                            "OK",
                                            SanitizeLogValue(encoding),
                                            SanitizeLogValue(container),
                                            SanitizeLogValue(audioInfo.Channels.ToString()),
                                            SanitizeLogValue(audioInfo.Bits.ToString()),
                                            SanitizeLogValue(frequency),
                                            SanitizeLogValue(duration),
                                            SanitizeLogValue(loopRange),
                                            $"0x{audioInfo.DataOffset:X}",
                                            SanitizeLogValue(outputPath),
                                            sw.ElapsedMilliseconds.ToString());
                                    }
                                }
                                catch (Exception ex)
                                {
                                    if (IsDiskFullException(ex))
                                    {
                                        throw;
                                    }

                                    // Keep the item and the cause together: a bare count left the user with no way to
                                    // tell a locked file from a corrupt header. The message is also written to the TSV
                                    // log when verbose logging is on, where every successful row already goes.
                                    failedExtractions.Add((audioInfo.Name, ex));

                                    // There is at most one writer for the session; a failure row goes into it like
                                    // every other row, so one log file holds the whole run.
                                    if (enableVerboseLog
                                        && (Utilities.GetLogDirectory() ?? Utilities.GetFallbackLogDirectory()) is string failureLogRoot
                                        && _loggers.TryGetValue(failureLogRoot, out LogWriter failureLogger))
                                    {
                                        // Exactly the thirteen values the success row above emits, so the row keeps the
                                        // column count of LOG_TSV_HEADER. The message goes in the free-text Result
                                        // column and the elapsed time keeps its numeric column.
                                        failureLogger.LogTSV(LogWriter.LogLevel.ERROR,
                                            SanitizeLogValue(Path.GetFileName(Utilities.GetDisplaySourcePath(audioInfo))),
                                            SanitizeLogValue(audioInfo.Name),
                                            SanitizeLogValue($"FAIL: {ex.Message}"),
                                            SanitizeLogValue(audioInfo.Type.ToString()),
                                            SanitizeLogValue(audioInfo.Format.ToString()),
                                            SanitizeLogValue(audioInfo.Channels.ToString()),
                                            SanitizeLogValue(audioInfo.Bits.ToString()),
                                            SanitizeLogValue(audioInfo.Frequency.ToString()),
                                            SanitizeLogValue(audioInfo.LengthMs.ToString()),
                                            SanitizeLogValue($"{audioInfo.LoopStart} - {audioInfo.LoopEnd}"),
                                            $"0x{audioInfo.DataOffset:X}",
                                            string.Empty,
                                            "0");
                                    }
                                }
                            }
                        }
                        finally
                        {
                            // Clean up the parent container after processing all items in the shard.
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

            // A diagnostic is a reported fallback, not an item: counting it as a failed item made the success count
            // report fewer extractions than were written. Diagnostics are still part of the failure list so the reason
            // reaches the user, but only entries that name a real item reduce the success count. The reported failure
            // count uses the same item count, so Success + Failed + Cancelled + Skipped always adds up to Total.
            int failedItems = failedExtractions.Count(f => f.Context != DiagnosticFailureContext);
            int failCount = failedItems;

            // Success is what was actually processed: the items skipped between items and between shards were counted
            // as cancellations above, so an abandoned run never reports its unvisited items as successes.
            return (Math.Max(0, totalFiles - failedItems - cancelledCount - skippedCount), failCount, skippedCount, totalExtractedBytes, failures);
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
        /// An MPEG sub-sound whose decoded length cannot be derived from its payload is only taken in memory while
        /// that payload is within <see cref="Utilities.MaxInMemoryMpegPayloadBytes"/>; a larger one streams its
        /// declared sample count with a warning, and only one that also declares no sample count is refused with that
        /// reason instead of being decoded in memory.
        /// </remarks>
        /// <param name="info">The <see cref="AudioInfo"/> value describing the audio to extract.</param>
        /// <param name="outputPath">The full path of the output .wav file. Must not be null or empty.</param>
        /// <param name="progress">An optional IProgress instance to report sub-progress. Can be null.</param>
        /// <param name="overwriteExisting">
        /// <c>true</c> to overwrite an existing file at <paramref name="outputPath"/>; <c>false</c> to fail when the file already exists.
        /// </param>
        /// <param name="cancellationToken">
        /// Cancels the request. The token is observed before the decode starts and again before the finished scratch
        /// file is published, so a cancelled request never replaces the destination. The scratch file is removed by
        /// the cleanup that already runs on every exit path.
        /// </param>
        /// <returns>
        /// A task that represents the asynchronous operation. The task result contains the total number of bytes
        /// written to the file, or -1 when the request was cancelled.
        /// </returns>
        /// <exception cref="Exception">
        /// Thrown when extraction cannot produce a WAV with PCM audio, including when the MPEG plan refuses the sample.
        /// </exception>
        public async Task<long> ExtractSingleWavAsync(AudioInfo info, string outputPath, IProgress<ProgressReport> progress = null, bool overwriteExisting = true, CancellationToken cancellationToken = default(CancellationToken))
        {
            long bytesWritten = -1;
            Exception lastException = null;

            // A request that is already cancelled is not started at all: nothing is decoded and nothing is published.
            if (cancellationToken.IsCancellationRequested)
            {
                return -1;
            }

            await Task.Run(async () =>
            {
                // R12-11: an MPEG sub-sound that declares no sample count, whose decoded length no frame count could
                // confirm, and whose payload is too large for the in-memory decoder has no length that can be trusted
                // and no bounded way to decode it, so it is refused here, before anything is opened or written, with
                // the reason attached. The batch loop counts that as a failed item, and no scratch or .partial file
                // is produced for it.
                Utilities.MpegExtractionPlan mpegPlan = Utilities.PlanMpegExtraction(info);
                if (mpegPlan.FailureReason != null)
                {
                    Utilities.RecordDiagnostic($"Sub-sound '{info.Name}' was not extracted: {mpegPlan.FailureReason}.");
                    throw new Exception($"Failed to extract audio: {info.Name} ({mpegPlan.FailureReason})");
                }

                Sound s = new Sound();
                Sound sub = new Sound();
                bool streamSuccess = false;

                // Determine the extraction strategy. This decision is shared with the batch processor so that
                // items needing in-memory decoding, including legacy/IMA content and MPEG samples whose decoded
                // length is unverified within the in-memory bound, are decoded in memory.
                bool useInMemoryFallback = Utilities.RequiresInMemoryExtraction(info);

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
                            bytesWritten = await ExtractSoundDataAsync(sub, info, outputPath, progress, overwriteExisting, cancellationToken);
                            streamSuccess = (bytesWritten >= 0);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (IsDiskFullException(ex))
                        {
                            throw;
                        }

                        lastException = ex;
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
                // A cancelled request does not fall back: the stop was asked for, so no second decoder is started.
                if (!streamSuccess && !cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        progress?.Report(new ProgressReport("Using fallback decoder...", 30));

                        // The fallback method decodes the entire audio stream into a byte array first.
                        byte[] wavData = Utilities.GetDecodedWavBytes(_coreSystem, _coreSystemLock, info, cancellationToken);

                        // A header-only WAV holds no audio: publishing it would report an empty extraction as a success.
                        if (wavData != null && wavData.Length > MIN_DECODED_WAV_LENGTH)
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
                                    // Publish after a device-level flush: the .partial name and the atomic move below
                                    // already prevent a half-written WAV from being published.
                                    fs.Flush(true);
                                }

                                // A request cancelled during the decode is not published: the destination keeps whatever
                                // it held before, and the scratch file is removed by the finally below.
                                if (!cancellationToken.IsCancellationRequested)
                                {
                                    PublishExtractedFile(fallbackPartialPath, outputPath, overwriteExisting);
                                    bytesWritten = wavData.Length;
                                }
                            }
                            finally
                            {
                                Utilities.TryDeleteFile(fallbackPartialPath);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        if (IsDiskFullException(ex))
                        {
                            throw;
                        }

                        lastException = ex;
                        System.Diagnostics.Debug.WriteLine($"Fallback extraction failed: {ex.Message}");
                        bytesWritten = -1;
                    }
                }
            });

            // A cancelled request that published nothing returns the failure value instead of throwing: the caller
            // asked for the stop, and the scratch file has already been removed by the cleanup above.
            if (cancellationToken.IsCancellationRequested && bytesWritten <= 0)
            {
                return -1;
            }

            if (bytesWritten <= 0)
            {
                string truncation = Utilities.DescribeTruncatedFsb5(info);
                string message = truncation == null
                    ? $"Failed to extract audio: {info.Name}"
                    : $"Failed to extract audio: {info.Name} ({truncation})";
                throw new Exception(message, lastException);
            }

            // Only a successful item reports 100: the batch maps this onto the whole progress bar, so a failure or a
            // cancel used to pin the bar at 100% for every remaining item.
            progress?.Report(new ProgressReport("Complete", 100));
            return bytesWritten;
        }

        #endregion
        #region Extraction Log Sanitizing
        /// <summary>
        /// Flattens a value written to the tab-separated extraction log.
        /// </summary>
        /// <param name="value">The value to flatten. Can be <c>null</c> or empty.</param>
        /// <returns>The value with every tab and line break replaced by a space.</returns>
        /// <remarks>
        /// <see cref="LogWriter.LogTSV"/> joins the values with a bare tab and escapes nothing, so a sound name or an
        /// exception message containing a tab or a line break used to split one record across several log rows and
        /// break the column layout every reader of the file relies on. It is internal so the single-file extraction
        /// log in the main form can flatten its values the same way instead of duplicating the rule.
        /// </remarks>
        internal static string SanitizeLogValue(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            return value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }

        #endregion
        #endregion
    }
}