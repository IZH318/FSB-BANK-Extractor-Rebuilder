/**
 * @file RebuildService.Helpers.cs
 * @brief Private helper methods (one part of the partial RebuildService class).
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>RebuildService</c> class: the low-level helpers used by the
 * rebuild workflow, namely loop fallback, fsbankcl.exe execution and output capture, FSB5
 * chunk length calculation and header-based sub-sound counting.
 * The code is a verbatim move from the former single-file RebuildService.cs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-12
 */

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class RebuildService
    {
        #region 5. Private Helper Methods

        #region Warning Messages
        /// <summary>
        /// The warning raised when a loop-flag patch is rejected, leaving the delivered file with the loops fsbankcl produced.
        /// </summary>
        private const string MSG_LOOP_INJECTION_REJECTED = "[WARNING] Loop restoration was rejected; the rebuilt FSB keeps the loop state fsbankcl produced, so dropped loops were not restored.";

        /// <summary>
        /// The warning raised when replacement targets pointed at sub-sound indices the rebuilt container does not hold.
        /// </summary>
        private const string MSG_SKIPPED_UNMAPPED_TARGETS_FORMAT = "[WARNING] {0} replacement(s) targeted a sub-sound index the rebuilt container does not contain and were skipped.";

        #endregion
        #region Per-Run Warning State
        /// <summary>
        /// Records whether the loop restoration of the build being delivered was rejected.
        /// </summary>
        /// <remarks>
        /// A rejected patch leaves the freshly built file untouched, so the rebuild around it can still succeed. The flag
        /// carries that loss of loops up to <see cref="RebuildAsync"/>, which reports it on the delivered result instead
        /// of letting the rebuild end as an unqualified success.
        /// </remarks>
        private bool _loopInjectionRejected;

        /// <summary>
        /// Counts the replacements of the current rebuild that were skipped because their target index is unmapped.
        /// </summary>
        /// <remarks>
        /// Skipping such a replacement leaves the container intact, so the rebuild itself still succeeds. The count is
        /// carried up to <see cref="RebuildAsync"/> so the delivered result reports that part of the work was dropped
        /// instead of ending as an unqualified success.
        /// </remarks>
        private int _skippedUnmappedTargets;

        #endregion
        #region Active Workspace Tracking
        /// <summary>
        /// The workspace actually created for the run in flight. <see cref="SetupWorkspaceAsync"/> can pick a
        /// GUID-suffixed sibling when the old folder cannot be deleted; a failure after that point must report the
        /// real folder so the caller deletes it instead of the unsuffixed path.
        /// </summary>
        private string _activeWorkspacePath;

        #endregion
        #region Loop Restoration
        /// <summary>
        /// Restores whole-file loops that fsbankcl silently drops from a freshly built FSB5 container.
        /// </summary>
        /// <param name="outputPath">The freshly built FSB5 file. Must not be null.</param>
        /// <param name="originalLoops">The original per-sub-sound loop state (samples), or null when unavailable.</param>
        /// <param name="progress">The progress reporter. Can be null.</param>
        /// <returns>The size of the file in bytes after the optional patch.</returns>
        /// <remarks>
        /// fsbankcl derives the loop flags from the source WAV's <c>smpl</c> chunk, but it normalises a whole-file
        /// loop (start 0, end &gt;= numSamples-1) to "no loop" and its encoders re-map the points they do emit
        /// (FADPCM pads the sound to a 256-sample granule and scales the loop with it). The patch therefore
        /// re-inserts the dropped flags and also re-points the flags fsbankcl did write to the original sample
        /// points, so it rewrites the container even when no flag had to be inserted; only inserted flags change
        /// the file size.
        /// A patch that was built but rejected is reported through the log and the progress channel, because the file
        /// is then delivered with the loops still missing.
        /// </remarks>
        private long ApplyLoopFallback(string outputPath, Utilities.Fsb5LoopInfo[] originalLoops, IProgress<ProgressReport> progress)
        {
            int injected = Utilities.InjectLoopFlags(outputPath, originalLoops, out Utilities.LoopInjectionOutcome outcome);
            _loopInjectionRejected = outcome == Utilities.LoopInjectionOutcome.Rejected;

            if (_loopInjectionRejected)
            {
                // The patch was built but did not survive validation, so the delivered file keeps fsbankcl's loop state.
                // Reporting it here is the whole point: returning a size alone let this end as a silent success.
                OnLogReceived?.Invoke(LOG_STATUS_PREFIX + MSG_LOOP_INJECTION_REJECTED);
                progress?.Report(new ProgressReport(MSG_LOOP_INJECTION_REJECTED, -1));
            }
            else if (injected > 0)
            {
                progress?.Report(new ProgressReport($"Restored {injected} whole-file loop(s) dropped by fsbankcl.", -1));
            }
            return new FileInfo(outputPath).Length;
        }

        /// <summary>
        /// Restores the sub-sound loop state of a freshly built container, choosing the writer that matches its version.
        /// </summary>
        /// <param name="outputPath">The built container. Must not be <c>null</c>.</param>
        /// <param name="loops">The per-sub-sound loop state to apply. Can be <c>null</c>.</param>
        /// <param name="progress">The progress reporter. Can be <c>null</c>.</param>
        /// <returns>The size of the container after the patch; the FSB5 writer can grow the container when it inserts loop flags, while the FSB3/4 writer leaves its size unchanged.</returns>
        /// <remarks>
        /// FSB5 keeps its loops in the sample-header extra-flag chain and is patched by
        /// <see cref="Utilities.InjectLoopFlags"/>; FSB3/4 keep the start/end pair and the LOOP_NORMAL bit in every
        /// sample header and are patched in place by <see cref="Utilities.InjectLegacyLoops"/>.
        /// </remarks>
        private long ApplyLoopFallbackForContainer(string outputPath, Utilities.Fsb5LoopInfo[] loops, IProgress<ProgressReport> progress)
        {
            char version = Utilities.GetFsbVersion(outputPath, 0);
            if (version == '3' || version == '4')
            {
                int patched = Utilities.InjectLegacyLoops(outputPath, loops);
                if (patched > 0)
                {
                    progress?.Report(new ProgressReport($"Restored {patched} loop(s) in the rebuilt container.", -1));
                }

                return new FileInfo(outputPath).Length;
            }

            return ApplyLoopFallback(outputPath, loops, progress);
        }

        #endregion
        #region fsbankcl Build & Output Capture
        /// <summary>
        /// Runs fsbankcl.exe to build the FSB; the result carries the output size and any name-table strip failure.
        /// </summary>
        /// <param name="sourceAudioPath">The path to the input file list. Must not be null.</param>
        /// <param name="outputPath">The target output path for the .fsb file. Must not be null.</param>
        /// <param name="options">Configuration options for encoding and quality. Must not be null.</param>
        /// <param name="quality">The encoding quality to use for the build (0-100).</param>
        /// <param name="progress">The progress reporter. Can be null.</param>
        /// <param name="cancellationToken">Cancels the build when the tool was terminated by a user cancel. Can be default.</param>
        /// <param name="stripNameTable">Indicates whether the FSB5 name table must be stripped after the build.</param>
        /// <returns>A <see cref="Task{TResult}"/> that represents the asynchronous operation. The result carries the output size in bytes (or -1 when the build fails) and the strip failure when a strip attempt failed.</returns>
        private async Task<(long Size, string StripFailure)> BuildAndGetSizeAsync(string sourceAudioPath, string outputPath, RebuildOptions options, int quality, IProgress<ProgressReport> progress, CancellationToken cancellationToken, bool stripNameTable)
        {
            var tempOptions = new RebuildOptions
            {
                EncodingFormat = options.EncodingFormat,
                Quality = quality
            };

            bool success = await RunFsBankClAsync(sourceAudioPath, outputPath, tempOptions, progress, cancellationToken);
            if (success && File.Exists(outputPath))
            {
                if (stripNameTable && !Utilities.StripFsb5NameTable(outputPath, out string stripError))
                {
                    // The strip is the only step that moves the data section. A failure here used to be ignored, which
                    // could publish a structurally valid bank whose name table had been partly overwritten. Reject the
                    // whole trial instead.
                    string stripFailure =
                        "The name table of the built FSB could not be stripped, so this build was discarded. (" +
                        stripError + ")";
                    OnLogReceived?.Invoke("[ERROR] " + stripFailure);
                    return (-1, stripFailure);
                }

                return (new FileInfo(outputPath).Length, null);
            }
            return (-1, null);
        }

        /// <summary>
        /// Asynchronously reads lines from a stream reader and reports progress updates.
        /// </summary>
        /// <param name="reader">The stream reader to consume output from. Must not be null.</param>
        /// <param name="totalFiles">The total number of files being processed, used for percentage calculation. Use -1 if not applicable.</param>
        /// <param name="progress">The progress reporter to update the UI. Can be null.</param>
        /// <param name="fullOutput">A string builder to capture the full log output. Must not be null.</param>
        /// <returns>A <see cref="Task"/> that represents the asynchronous operation.</returns>
        private async Task ConsumeStreamReaderAsync(StreamReader reader, int totalFiles, IProgress<ProgressReport> progress, StringBuilder fullOutput)
        {
            string line;
            var stopwatch = Stopwatch.StartNew();
            long lastReportTime = 0;

            while ((line = await reader.ReadLineAsync()) != null)
            {
                fullOutput.AppendLine(line);
                OnLogReceived?.Invoke(line);

                if (progress == null) continue;

                // Throttle UI updates to prevent freezing.
                long currentTime = stopwatch.ElapsedMilliseconds;
                if (currentTime - lastReportTime >= UI_THROTTLE_INTERVAL_MS)
                {
                    string status = line.Trim();
                    int percentage = -1;

                    if (totalFiles > 0)
                    {
                        var parts = status.Split(new[] { ':' }, 2);
                        if (parts.Length > 0 && int.TryParse(parts[0], out int currentIndex))
                        {
                            percentage = (int)(((double)currentIndex + 1) / totalFiles * 100);
                        }
                    }

                    progress.Report(new ProgressReport(status, percentage));
                    lastReportTime = currentTime;
                }
            }
            stopwatch.Stop();
        }

        /// <summary>
        /// Executes the external fsbankcl.exe tool to compile the audio files.
        /// </summary>
        /// <param name="sourceAudioPath">The path to the input file list or directory. Must not be null.</param>
        /// <param name="outputPath">The target output path for the .fsb file. Must not be null.</param>
        /// <param name="options">Configuration options for encoding and quality. Must not be null.</param>
        /// <param name="progress">The progress reporter. Can be null.</param>
        /// <param name="cancellationToken">Identifies a build that was terminated by a user cancel. Can be default.</param>
        /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The result is <c>true</c> if the process completes successfully; otherwise, <c>false</c>.</returns>
        /// <exception cref="OperationCanceledException">Thrown when the build was terminated because
        /// <paramref name="cancellationToken"/> was cancelled.</exception>
        private async Task<bool> RunFsBankClAsync(string sourceAudioPath, string outputPath, RebuildOptions options, IProgress<ProgressReport> progress, CancellationToken cancellationToken = default(CancellationToken))
        {
            string formatArg;
            switch (options.EncodingFormat)
            {
                case SOUND_TYPE.VORBIS:
                    formatArg = FSBANKCL_FORMAT_VORBIS;
                    break;
                case SOUND_TYPE.FADPCM:
                    formatArg = FSBANKCL_FORMAT_FADPCM;
                    break;
                case SOUND_TYPE.OPUS:
                    formatArg = FSBANKCL_FORMAT_OPUS;
                    break;
                case SOUND_TYPE.USER:
                case SOUND_TYPE.WAV:
                    formatArg = FSBANKCL_FORMAT_PCM;
                    break;
                default:
                    throw new NotSupportedException(
                        "fsbankcl cannot encode the requested FSB5 target format: " + options.EncodingFormat + ".");
            }

            string qualityArg = options.EncodingFormat == SOUND_TYPE.VORBIS ? FSBANKCL_QUALITY_PREFIX + options.Quality : "";

            // A user-chosen temporary folder also owns the encoder cache, which otherwise lands in Documents.
            // Passing no argument at all keeps the tool's own default, and that default follows a redirected
            // Documents folder, which a hard-coded path would not.
            // The switch has to follow the source argument: the tool reads the source as the cache directory when
            // the switch comes first.
            string cacheSuffix = "";
            if (AppSettings.HasCustomTempFolder)
            {
                string cacheDirectory = AppSettings.FsBankCacheDir;
                try
                {
                    Directory.CreateDirectory(cacheDirectory);
                    cacheSuffix = " " + FSBANKCL_CACHE_PREFIX + QuoteArgument(cacheDirectory);
                }
                catch (Exception)
                {
                    // A cache folder that cannot be created must not stop the build; the tool falls back to its default.
                    cacheSuffix = "";
                }
            }

            var totalFiles = File.ReadLines(sourceAudioPath).Count();

            // The tool is a native program that lives in the shared runtime\fmod\fsbank folder; the rebuild
            // entry point checks that it exists before any trial runs.
            string fsBankToolPath = Utilities.GetFsBankToolPath();

            using (var process = new Process())
            {
                // The kill registered on the token is released in the finally block below, so it has to be declared here.
                CancellationTokenRegistration cancelRegistration = default(CancellationTokenRegistration);
                try
                {
                    process.StartInfo.FileName = fsBankToolPath;
                    process.StartInfo.Arguments =
                        $"-o {QuoteArgument(outputPath)} -format {formatArg} {qualityArg} {QuoteArgument(sourceAudioPath)}{cacheSuffix}";
                    process.StartInfo.RedirectStandardOutput = true;
                    process.StartInfo.RedirectStandardError = true;
                    process.StartInfo.UseShellExecute = false;
                    process.StartInfo.CreateNoWindow = true;
                    // Run from the tool's own folder so the libraries it ships with resolve next to it.
                    process.StartInfo.WorkingDirectory = Path.GetDirectoryName(fsBankToolPath);

                    var processOutput = new StringBuilder();
                    var processError = new StringBuilder();

                    // The token is bound to the child before it is created: a cancel that arrives while Start() runs would
                    // otherwise find no tracked handle, because ForceKillChildProcess declines to kill an instance that
                    // has not been started. The registered kill tolerates both a Process that never started and one
                    // that already exited, and the poll below still terminates a build that was cancelled after it.
                    cancelRegistration = cancellationToken.Register(() => TryKillChildProcess(process));

                    process.Start();

                    // Publish the handle only after the process is actually running, so ForceKillChildProcess
                    // never observes a not-yet-started instance and a failed Start() leaves no stale reference.
                    Interlocked.Exchange(ref _activeChildProcess, process);

                    var outputTask = ConsumeStreamReaderAsync(process.StandardOutput, totalFiles, progress, processOutput);
                    var errorTask = ConsumeStreamReaderAsync(process.StandardError, -1, null, processError);

                    // The exit is polled while the readers drain the pipes. There is deliberately no time bound: a
                    // bank of twenty thousand sub-sounds needs hours to encode, and cutting it off at a fixed
                    // duration failed a build that was still making progress. Only a cancel ends the wait early.
                    await WaitForExitAsync(process, cancellationToken).ConfigureAwait(false);

                    // The readers end as soon as the process is gone and the pipes are closed. The join is still
                    // bounded: a grandchild that inherited the pipe handles keeps them open after the parent exits,
                    // and an unbounded wait then hangs the rebuild with the UI locked in the Rebuilding state.
                    await DrainReadersAsync(outputTask, errorTask).ConfigureAwait(false);

                    if (process.ExitCode != 0)
                    {
                        // A user cancel kills the child from the UI thread, which reaches this point as a plain
                        // non-zero exit. The token is the only thing that tells it apart from an encoder failure,
                        // and without it the cancelled run was reported as a failed build.
                        if (cancellationToken.IsCancellationRequested)
                        {
                            throw new OperationCanceledException("Rebuild cancelled by user.", cancellationToken);
                        }

                        throw new Exception($"fsbankcl.exe failed with Exit Code {process.ExitCode}.\n[STDERR]: {processError}\n[STDOUT]: {processOutput}");
                    }
                    return true;
                }
                finally
                {
                    // The registration must be gone before the handle is released, so a cancel that is raised while
                    // this attempt unwinds cannot kill a process another attempt is already running.
                    cancelRegistration.Dispose();

                    // Release only this attempt's handle: a late attempt must not erase the live reference another
                    // attempt has already published, or a cancel would have nothing left to kill.
                    Interlocked.CompareExchange(ref _activeChildProcess, null, process);
                }
            }
        }

        #endregion
        #region Child Process & Command-Line Helpers
        /// <summary>
        /// Terminates a child process, tolerating every lifecycle state it can be in.
        /// </summary>
        /// <param name="process">Process to terminate. Can be null.</param>
        /// <remarks>
        /// This is the kill a cancellation token is bound to, so it runs on the thread that raises the cancel and must
        /// never throw. A <see cref="Process"/> that has not been started yet, one that already exited, and one that
        /// lost the race to another kill all end here instead of interrupting the caller.
        /// </remarks>
        private static void TryKillChildProcess(Process process)
        {
            if (process == null || !IsChildProcessStarted(process))
            {
                return;
            }

            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (Exception)
            {
                // The process may already have ended, or exit between the check and the kill.
            }
        }

        /// <summary>
        /// Waits for the pipe readers of a terminated process to end.
        /// </summary>
        /// <param name="readers">Reader tasks to wait for.</param>
        /// <returns>A <see cref="Task"/> that represents the short bounded wait.</returns>
        private static async Task DrainReadersAsync(params Task[] readers)
        {
            try
            {
                await Task.WhenAny(Task.WhenAll(readers), Task.Delay(2000)).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A reader that ends with an error after the process was killed has nothing left to report.
            }
        }

        /// <summary>
        /// Waits for a child process to exit without blocking the calling thread.
        /// </summary>
        /// <param name="process">Process to wait for. Must have been started.</param>
        /// <param name="cancellationToken">Terminates the process when the user cancels the rebuild. Can be default.</param>
        /// <remarks>
        /// The wait has no time limit: how long a build legitimately takes depends on how much audio the container
        /// holds, so a fixed bound ends a run that is still working. A cancel terminates the process itself, so the
        /// request reaches the child even when no one calls <see cref="ForceKillChildProcess"/>. The caller
        /// recognises the cancellation from the token and from the exit code the killed process reports, so no
        /// exception is raised here.
        /// </remarks>
        private static async Task WaitForExitAsync(Process process, CancellationToken cancellationToken)
        {
            while (true)
            {
                if (process.HasExited)
                {
                    return;
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    try
                    {
                        process.Kill();

                        // A short bounded wait lets the exit code settle before the caller classifies the outcome.
                        process.WaitForExit(KILL_WAIT_TIMEOUT_MS);
                    }
                    catch (Exception)
                    {
                        // The process may already have ended between the poll and the kill.
                    }

                    return;
                }

                await Task.Delay(100).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Quotes one argument for the Windows command-line parser the tool's C runtime uses.
        /// </summary>
        /// <param name="argument">The argument to quote. Can be null or empty.</param>
        /// <returns>The argument wrapped in quotes, with the escapes that parser requires.</returns>
        /// <remarks>
        /// Wrapping a path in quotes is not enough: a backslash that sits directly before the closing quote is read as
        /// an escaped quote, so the argument would continue into the next one. Every run of backslashes that ends where
        /// a quote is emitted is doubled, and an embedded quote is escaped, which is the rule documented for the
        /// Microsoft C runtime argument parser.
        /// </remarks>
        private static string QuoteArgument(string argument)
        {
            if (string.IsNullOrEmpty(argument))
            {
                return "\"\"";
            }

            var sb = new StringBuilder(argument.Length + 8);
            sb.Append('"');

            int backslashes = 0;
            foreach (char c in argument)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }

                if (c == '"')
                {
                    // The quote itself needs one backslash, plus two for each pending backslash.
                    sb.Append('\\', backslashes * 2 + 1);
                    sb.Append('"');
                    backslashes = 0;
                    continue;
                }

                sb.Append('\\', backslashes);
                backslashes = 0;
                sb.Append(c);
            }

            // Backslashes before the closing quote must be doubled so none of them escapes it.
            sb.Append('\\', backslashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        #endregion
        #region FSB5 Chunk Length & Boundary Detection
        /// <summary>
        /// Calculates the accurate length of an FSB chunk within a stream.
        /// </summary>
        /// <param name="stream">The file stream to read from. Must be readable and seekable.</param>
        /// <param name="startOffset">The starting offset of the FSB chunk within the stream.</param>
        /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The result is the calculated length of the FSB chunk in bytes.</returns>
        /// <remarks>
        /// The length is derived from the FSB5 header fields (fixed header, sample headers, name table and data
        /// section) so that a rebuild patches exactly the original byte range. The signature scan is retained only
        /// as a fallback for headers that cannot be parsed, and every scanned candidate is validated before use.
        /// </remarks>
        private async Task<long> CalculateFsbLengthAsync(FileStream stream, long startOffset)
        {
            if (startOffset >= stream.Length)
            {
                return 0;
            }

            stream.Seek(startOffset, SeekOrigin.Begin);
            byte[] header = new byte[AppConstants.BufferSizeLarge];

            // Use ConfigureAwait(false) to prevent blocking the UI context during the read operation.
            int read = await stream.ReadAsync(header, 0, header.Length).ConfigureAwait(false);

            if (read < FsbSpecs.HeaderSize_FSB5)
            {
                // Not enough data for a valid header, so assume the chunk extends to the end of the file.
                return stream.Length - startOffset;
            }

            long declaredLength = GetDeclaredFsb5Length(header, 0, read);
            if (declaredLength > 0 && startOffset + declaredLength <= stream.Length)
            {
                return declaredLength;
            }

            // As a fallback, scan for the next "FSB5" signature to determine the chunk boundary.
            long currentPos = startOffset + FsbSpecs.SignatureLength;
            byte[] buffer = new byte[AppConstants.BufferSizeLarge];
            byte[] signature = FSB5_SIGNATURE_BYTES;

            stream.Seek(currentPos, SeekOrigin.Begin);

            while (currentPos < stream.Length)
            {
                // Use ConfigureAwait(false) to ensure the UI remains responsive during long scans.
                int bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false);
                if (bytesRead == 0) break;

                // Scan the currently read buffer for a structurally valid signature.
                for (int i = 0; i < bytesRead - (signature.Length - 1); i++)
                {
                    if (buffer[i] != signature[0] ||
                        buffer[i + 1] != signature[1] ||
                        buffer[i + 2] != signature[2] ||
                        buffer[i + 3] != signature[3])
                    {
                        continue;
                    }

                    long candidateLength = GetDeclaredFsb5Length(buffer, i, bytesRead - i);
                    if (candidateLength > 0 && currentPos + i + candidateLength <= stream.Length)
                    {
                        // Found the start of the next FSB chunk. The length is the distance from the start to this point.
                        return (currentPos + i) - startOffset;
                    }
                }

                // Handle cases where the signature or the header that follows it might span across two buffer reads.
                if (bytesRead == buffer.Length)
                {
                    int overlap = Math.Max(signature.Length - 1, FsbSpecs.HeaderSize_FSB5 - 1);
                    currentPos += bytesRead - overlap;
                    stream.Seek(currentPos, SeekOrigin.Begin);
                }
                else
                {
                    currentPos += bytesRead;
                }
            }

            // If no subsequent "FSB5" header is found, assume this chunk extends to the end of the file.
            return stream.Length - startOffset;
        }

        /// <summary>
        /// Returns whether real data follows a chunk, ignoring the single RIFF alignment pad byte.
        /// </summary>
        /// <param name="stream">The file that holds the chunk.</param>
        /// <param name="chunkEnd">The offset immediately after the chunk.</param>
        /// <param name="chunkLength">The declared chunk length, used to recognise an odd-length pad.</param>
        /// <returns><c>true</c> when something other than padding follows the chunk.</returns>
        /// <remarks>
        /// A RIFF chunk of odd length is followed by one pad byte. Treating that byte as "data after the chunk"
        /// marked the last embedded FSB as intermediate, so a legitimate size increase was rejected without ever
        /// offering the oversize confirmation.
        /// </remarks>
        internal static bool HasDataAfterChunk(FileStream stream, long chunkEnd, long chunkLength)
        {
            long trailing = stream.Length - chunkEnd;
            if (trailing <= 0)
            {
                return false;
            }

            if (trailing == 1 && (chunkLength & 1) != 0)
            {
                long savedPosition = stream.Position;
                try
                {
                    stream.Seek(chunkEnd, SeekOrigin.Begin);
                    int value = stream.ReadByte();
                    return value > 0;
                }
                finally
                {
                    stream.Seek(savedPosition, SeekOrigin.Begin);
                }
            }

            return true;
        }

        #endregion
        #region FSB5 Header Parsing
        /// <summary>
        /// Reads the declared FSB5 chunk length from a header buffer.
        /// </summary>
        /// <param name="buffer">The buffer containing the header bytes.</param>
        /// <param name="index">The index of the 'F' signature byte within the buffer.</param>
        /// <param name="available">The number of valid bytes available from <paramref name="index"/>.</param>
        /// <returns>The declared chunk length in bytes, or 0 when the header is not a structurally valid FSB5 header.</returns>
        private static long GetDeclaredFsb5Length(byte[] buffer, int index, int available)
        {
            if (available < FsbSpecs.HeaderSize_FSB5)
            {
                return 0;
            }

            if (buffer[index] != 'F' || buffer[index + 1] != 'S' || buffer[index + 2] != 'B' || buffer[index + 3] != '5')
            {
                return 0;
            }

            try
            {
                uint version = BitConverter.ToUInt32(buffer, index + 0x04);

                // FSB5 only defines sub-versions 0 and 1; anything else is not a usable header.
                if (version != 0 && version != 1)
                {
                    return 0;
                }

                uint numSamples = BitConverter.ToUInt32(buffer, index + FsbSpecs.Offset_0x08);
                uint sampleHeadersSize = BitConverter.ToUInt32(buffer, index + FsbSpecs.Offset_0x0C);
                uint nameTableSize = BitConverter.ToUInt32(buffer, index + FsbSpecs.Offset_0x10);
                uint dataSize = BitConverter.ToUInt32(buffer, index + FsbSpecs.Offset_0x14);

                if (numSamples == 0 || sampleHeadersSize == 0)
                {
                    return 0;
                }

                return FsbSpecs.GetFsb5HeaderSize(version) + (long)sampleHeadersSize + nameTableSize + dataSize;
            }
            catch (Exception)
            {
                // Any exception during parsing indicates an invalid header.
                return 0;
            }
        }

        /// <summary>
        /// Reads the number of sub-sounds declared by an FSB5 header.
        /// </summary>
        /// <param name="path">The path to the FSB file. Must not be null.</param>
        /// <returns>The declared sub-sound count, or 0 when the file is missing or the header is invalid.</returns>
        private static int GetFsb5SampleCount(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    return 0;
                }

                byte[] header = new byte[FsbSpecs.HeaderSize_FSB5];
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    int read = fs.Read(header, 0, header.Length);
                    if (read < FsbSpecs.HeaderSize_FSB5)
                    {
                        return 0;
                    }
                }

                return GetDeclaredFsb5Length(header, 0, header.Length) > 0
                    ? BitConverter.ToInt32(header, FsbSpecs.Offset_0x08)
                    : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        #endregion
        #endregion

    }
}