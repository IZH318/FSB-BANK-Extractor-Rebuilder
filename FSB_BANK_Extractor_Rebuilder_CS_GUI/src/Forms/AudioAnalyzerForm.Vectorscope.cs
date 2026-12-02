/**
 * @file AudioAnalyzerForm.Vectorscope.cs
 * @brief Partial of the audio analyzer form: vectorscope PCM data reader.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>AudioAnalyzerForm</c> class (the real-time audio visualization window).
 * It holds the dedicated background reader that feeds the vectorscope with real L/R PCM frames,
 * including its FMOD handle lifetime, the PCM decode step and the publishing of snapshots to the
 * UI thread.
 * The code is a verbatim move from the former single-file AudioAnalyzerForm.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-03
 */

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class AudioAnalyzerForm
    {
        #region 10. Vectorscope Data Reader

        #region Reader Lifecycle
        /// <summary>
        /// Starts the dedicated background reader that feeds the vectorscope with real L/R PCM frames.
        /// </summary>
        /// <remarks>
        /// The reader opens its own FMOD handle on the item's source, so seeking and reading never disturb the
        /// playing channel. It is only started when the item exposes a source path, the shared FMOD lock is known,
        /// the item carries at least one channel and its container offset fits FMOD's 32-bit file offset.
        /// Otherwise it stays disabled and the vectorscope keeps the 3.3.1 drawing behaviour.
        /// </remarks>
        private void StartVectorscopeReader()
        {
            // The next generation is taken before anything else, so a loop of the item that is being replaced sees
            // immediately that its buffers and its enable flag now belong to this reader.
            int generation = Interlocked.Increment(ref _vectorscopeReaderGeneration);

            // Disarm until the item is known to be one that can be read from its own handle.
            _vectorscopeReaderEnabled = false;

            // An FMOD event, an empty item, a missing lock, or an offset beyond 4 GB has no addressable source for the streaming reader.
            if (string.IsNullOrEmpty(_sourcePath) || _fmodLock == null || _lastChannelCount < 1 || _containerOffset < 0 || _containerOffset > uint.MaxValue)
            {
                return;
            }

            _vectorscopeReaderEnabled = true;

            // Replace any previous reader with a fresh, cancellable one.
            _vectorscopeCts?.Dispose();
            _vectorscopeCts = new CancellationTokenSource();
            CancellationToken token = _vectorscopeCts.Token;

            // The task is registered so the close path can drain it before the FMOD systems are released: the reader
            // now reads under its own lock, so nothing else serialises it against that release. The dispose above does
            // not signal the old token, so a superseded reader is not cancelled; it leaves at its next generation
            // check, but may still be inside a native call, so it is kept in the list as well.
            //
            // The list is entered before the task is started and the removal is installed on the task while the entry
            // is already there: a task that finishes immediately would otherwise be added after its own removal ran,
            // and the close path would then wait for a loop that has long returned.
            var completion = new System.Threading.Tasks.TaskCompletionSource<bool>();
            lock (_vectorscopeReaderTaskLock)
            {
                _vectorscopeReaderTasks.Add(completion.Task);
            }
            completion.Task.ContinueWith(
                finished =>
                {
                    lock (_vectorscopeReaderTaskLock)
                    {
                        _vectorscopeReaderTasks.Remove(finished);
                    }
                },
                System.Threading.CancellationToken.None,
                System.Threading.Tasks.TaskContinuationOptions.ExecuteSynchronously,
                System.Threading.Tasks.TaskScheduler.Default);

            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    ReadVectorscopeLoop(token, generation);
                }
                finally
                {
                    completion.TrySetResult(true);
                }
            });
        }

        /// <summary>
        /// Cancels the background vectorscope reader.
        /// </summary>
        /// <remarks>
        /// The cancel is issued unconditionally, so the reader leaves at its next token check. Whether the caller then
        /// waits for it is decided by <paramref name="drain"/>: the item-change path does not wait, the close path
        /// does.
        /// </remarks>
        /// <param name="drain">
        /// When <c>true</c>, waits a bounded time for the reader loops to leave their native calls. The form close path
        /// needs this: the reader reads under its own lock instead of the shared one, so it is no longer serialised
        /// against the FMOD system release that follows. This wait runs on the UI thread and is bounded by
        /// <see cref="AnalyzerConstants.READER_DRAIN_TIMEOUT_MS"/>. Selecting another item does not drain, because the
        /// systems stay alive there.
        /// </param>
        /// <param name="clearSnapshot">
        /// When <c>true</c> (the default), the published snapshot is dropped so the next item never draws the previous
        /// one. A detach passes <c>false</c>, which leaves the snapshot in the field, but the reader is already
        /// disabled by the first statement of this method and AcquireVectorscopeSnapshot returns null while it is
        /// disabled, so the kept figure is not drawn.
        /// </param>
        private void StopVectorscopeReader(bool drain = false, bool clearSnapshot = true)
        {
            _vectorscopeReaderEnabled = false;

            CancellationTokenSource cts = _vectorscopeCts;
            _vectorscopeCts = null;
            if (cts != null)
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // The reader already finished; there is nothing left to cancel.
                }
                cts.Dispose();
            }

            if (drain)
            {
                // Every loop is drained, not only the newest one: a superseded reader can still be inside a native
                // read, and the release that follows this close path would free the system under it.
                System.Threading.Tasks.Task[] pending;
                lock (_vectorscopeReaderTaskLock)
                {
                    pending = _vectorscopeReaderTasks.ToArray();
                }

                if (pending.Length > 0)
                {
                    try
                    {
                        // The loops wait in short slices and check the token between them, so they leave promptly in
                        // the normal case; the bound only covers a read that is stuck on a slow or removed file.
                        System.Threading.Tasks.Task.WaitAll(pending, AnalyzerConstants.READER_DRAIN_TIMEOUT_MS);
                    }
                    catch (AggregateException)
                    {
                        // The reader disables itself on failure and never rethrows; an aborted wait changes nothing.
                    }
                }
            }

            // Drop the published window so a stale figure is never drawn for the next item. A detach passes false, which
            // only leaves the snapshot in the field: _vectorscopeReaderEnabled was cleared at the top of this method
            // and AcquireVectorscopeSnapshot returns null while it is false, so the kept figure is never drawn again.
            // The next attach clears it in ResetAnalysis either way.
            if (clearSnapshot)
            {
                lock (_vectorscopeLock)
                {
                    _vectorscopeSnapshot = null;
                    _vectorscopeConsumerIndex = -1;
                    _vectorscopePublishedIndex = -1;
                }
            }
        }

        #endregion
        #region Reader Loop
        /// <summary>
        /// Background loop that reads the frames playback advanced every
        /// <see cref="AnalysisSettings.VECTORSCOPE_REFRESH_INTERVAL_MS"/> milliseconds.
        /// </summary>
        /// <param name="token">Cancels the loop when the item changes or the form closes.</param>
        /// <param name="generation">The reader generation this loop belongs to, so it stops once a newer reader replaces it.</param>
        /// <remarks>
        /// The dedicated handle is opened once here and released once in the finally block, so a large container is
        /// never reopened per cycle. Reads stay sequential on the reader cursor: each cycle consumes exactly the
        /// frames the playback position advanced since the previous cycle, and a seek is only issued when the user
        /// jumped the stream (backwards or far ahead), after which the reader re-primes. The rolling display buffer
        /// is allocated once here, so no cycle allocates. A snapshot and a repaint are throttled to
        /// <see cref="AnalysisSettings.VECTORSCOPE_PUBLISH_INTERVAL_MS"/>, so the faster read cadence never floods
        /// the UI. No exception may escape this task: any failure disables the reader so the vectorscope keeps the
        /// 3.3.1 drawing behaviour instead of crashing or blocking.
        /// </remarks>
        private void ReadVectorscopeLoop(CancellationToken token, int generation)
        {
            FMOD.Sound dedicatedSound = new FMOD.Sound();

            // The shared lock is captured once for the whole reader lifetime. Every call that touches a shared FMOD
            // object - the core system that opens the stream, the playing channel whose position drives the read and
            // the mixer latency - uses this local, so a new attach that reassigns the field can never leave the
            // release below without a lock.
            object syncLock = _fmodLock ?? _fmodFallbackLock;

            // The calls on the reader's own handle are serialised by the reader's own lock instead. They never order
            // against playback or the paint path, and keeping them out of the shared lock is what stops a 100 Hz
            // disk read from blocking the UI thread's tick and every playback start.
            object readerLock = _vectorscopeReaderLock;

            // The frame the next read will return; a negative value means "no position yet, seek once".
            long readerCursor = -1;

            // The rolling display buffer holds about one second of interleaved L/R frames. It is allocated once
            // here and reused for every read, so a cycle never allocates.
            int rollCapacity = (int)Math.Max(1, _currentSampleRate * (AnalysisSettings.VECTORSCOPE_BUFFER_MS / 1000.0));

            // A loop that a newer reader has already replaced must not publish its buffers over the ones that reader
            // is appending to; it leaves without touching the shared state at all.
            if (!IsCurrentVectorscopeGeneration(generation))
            {
                return;
            }

            // The ring is reset as one unit under the reader lock, with the array published last: a loop that is
            // still appending sees either its own complete ring or the complete ring of its successor, and the lock
            // is the barrier the replacement was missing.
            lock (readerLock)
            {
                _vectorscopeRollCapacity = rollCapacity;
                _vectorscopeRollWrite = 0;
                _vectorscopeRollCount = 0;
                _vectorscopeRollBuffer = new float[rollCapacity * 2];
            }

            // The repaint cadence is decoupled from the read cadence: the reader samples every
            // VECTORSCOPE_REFRESH_INTERVAL_MS, but a snapshot and a repaint are only issued once
            // VECTORSCOPE_PUBLISH_INTERVAL_MS have passed.
            System.Diagnostics.Stopwatch publishClock = System.Diagnostics.Stopwatch.StartNew();
            long lastPublishMs = 0;

            try
            {
                if (_containerOffset < 0 || _containerOffset > uint.MaxValue)
                {
                    DisableVectorscopeReaderIfCurrent(generation);
                    return;
                }

                // Open the dedicated stream handle exactly once for the whole reader lifetime. This is the
                // expensive call on a large container and must never run per cycle.
                CREATESOUNDEXINFO exinfo = new CREATESOUNDEXINFO
                {
                    cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                    fileoffset = (uint)_containerOffset
                };
                RESULT openResult;
                lock (syncLock)
                {
                    if (!IsAttachedSessionLive())
                    {
                        DisableVectorscopeReaderIfCurrent(generation);
                        return;
                    }
                    openResult = _coreSystem.createSound(_sourcePath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref exinfo, out dedicatedSound);
                }
                if (openResult != RESULT.OK || !dedicatedSound.hasHandle())
                {
                    // A container FMOD cannot open. Disable the reader and keep the 3.3.1 drawing for this item.
                    DisableVectorscopeReaderIfCurrent(generation);
                    return;
                }

                // Select the sub-sound that actually holds the analysed item. Every call below works on a handle this
                // reader owns, so the reader lock is enough and the UI never waits behind it.
                FMOD.Sound reader = dedicatedSound;
                int numSubSounds;
                lock (readerLock)
                {
                    dedicatedSound.getNumSubSounds(out numSubSounds);
                }
                if (_subSoundIndex >= 0 && _subSoundIndex < numSubSounds)
                {
                    FMOD.Sound subSound;
                    lock (readerLock)
                    {
                        dedicatedSound.getSubSound(_subSoundIndex, out subSound);
                    }
                    reader = subSound;
                }

                // Query the real sample format and the total length of the item once for the whole reader. The sample
                // rate comes from the reader's own handle, the same one the position below is read from, so it always
                // describes the domain the reader counts in.
                SOUND_FORMAT format;
                int channels;
                int bits;
                float readerRate;
                lock (readerLock)
                {
                    reader.getFormat(out _, out format, out channels, out bits);
                    reader.getDefaults(out readerRate, out _);
                }
                if (readerRate <= 0)
                {
                    readerRate = _currentSampleRate;
                }
                uint totalBytes;
                lock (readerLock)
                {
                    reader.getLength(out totalBytes, TIMEUNIT.PCMBYTES);
                }

                int bytesPerSample = bits / 8;

                // Default to 16-bit resolution if the bit depth is reported as zero.
                if (bytesPerSample <= 0)
                {
                    bytesPerSample = 2;
                }

                int bytesPerFrame = bytesPerSample * channels;
                long totalFrames = 0;
                if (bytesPerFrame > 0)
                {
                    totalFrames = totalBytes / (uint)bytesPerFrame;
                }

                // A zero channel or empty item is not a vectorscope case; keep the 3.3.1 drawing.
                if (channels < 1 || bytesPerFrame <= 0 || totalFrames < 1)
                {
                    DisableVectorscopeReaderIfCurrent(generation);
                    return;
                }

                int consecutiveFailures = 0;
                while (_vectorscopeReaderEnabled && IsCurrentVectorscopeGeneration(generation) && !token.IsCancellationRequested)
                {
                    // Skip entirely while the window is hidden, the channel is paused or stopped, or the previous
                    // read is still running; a slow read is never queued behind another.
                    if (_isFormVisible && !_vectorscopeReadInFlight && IsVectorscopeChannelLive(syncLock))
                    {
                        bool attemptedRead;
                        bool appended = ReadVectorscopeWindow(reader, syncLock, format, channels, bytesPerSample, bytesPerFrame, totalFrames, readerRate, ref readerCursor, token, out attemptedRead);

                        if (attemptedRead)
                        {
                            if (appended)
                            {
                                consecutiveFailures = 0;
                                // Publish at the display rate only: the read runs every base interval, but a snapshot and a
                                // repaint are throttled to VECTORSCOPE_PUBLISH_INTERVAL_MS, so the UI never floods.
                                if (publishClock.ElapsedMilliseconds - lastPublishMs >= AnalysisSettings.VECTORSCOPE_PUBLISH_INTERVAL_MS)
                                {
                                    lastPublishMs = publishClock.ElapsedMilliseconds;
                                    PublishVectorscopeSnapshot();
                                }
                            }
                            else
                            {
                                consecutiveFailures++;
                                if (consecutiveFailures >= 5)
                                {
                                    System.Diagnostics.Debug.WriteLine($"[VECTORSCOPE] Reader stopped after {consecutiveFailures} consecutive read failures.");
                                    DisableVectorscopeReaderIfCurrent(generation);
                                    break;
                                }
                            }
                        }
                    }

                    // Wait one base interval, in short slices, so a cancel or a stop is honoured promptly. The wait
                    // never runs on the UI thread, so it can never block a repaint.
                    int remainingWait = AnalysisSettings.VECTORSCOPE_REFRESH_INTERVAL_MS;
                    while (remainingWait > 0 && _vectorscopeReaderEnabled && IsCurrentVectorscopeGeneration(generation) && !token.IsCancellationRequested)
                    {
                        int slice = (int)Math.Min(remainingWait, 50);
                        System.Threading.Thread.Sleep(slice);
                        remainingWait -= slice;
                    }
                }
            }
            catch (Exception)
            {
                // Disable the reader and keep the 3.3.1 drawing behaviour. Only a failure of the current reader may
                // do that: a superseded loop that fails while it is leaving must not switch off the reader that
                // replaced it.
                DisableVectorscopeReaderIfCurrent(generation);
            }
            finally
            {
                // Release the handle this reader created once; a sub-sound is a borrowed child of it. This runs under
                // the shared lock, unlike the reads: it is a single call at the end of the reader's life, and the
                // release it performs must not overlap the release of the FMOD systems themselves.
                if (dedicatedSound.hasHandle())
                {
                    lock (syncLock)
                    {
                        dedicatedSound.release();
                    }
                    dedicatedSound.clearHandle();
                }
            }
        }

        #endregion
        #region Vectorscope Generation Guards
        /// <summary>
        /// Tells whether the calling reader loop still belongs to the newest reader.
        /// </summary>
        /// <param name="generation">The generation the loop captured when it started.</param>
        /// <returns>True while no newer reader has replaced the calling one.</returns>
        private bool IsCurrentVectorscopeGeneration(int generation)
        {
            return generation == Volatile.Read(ref _vectorscopeReaderGeneration);
        }

        /// <summary>
        /// Disables the vectorscope reader, but only when the calling loop is still the current one.
        /// </summary>
        /// <param name="generation">The generation the loop captured when it started.</param>
        /// <remarks>
        /// A loop that a newer reader replaced keeps running until its token or its generation check stops it, so its
        /// failure path must not clear the flag that belongs to the reader which replaced it.
        /// </remarks>
        private void DisableVectorscopeReaderIfCurrent(int generation)
        {
            if (IsCurrentVectorscopeGeneration(generation))
            {
                _vectorscopeReaderEnabled = false;
            }
        }

        #endregion
        #region Channel Liveness Guard
        /// <summary>
        /// Tells whether the analysed channel is still playing and not paused, so the reader can idle otherwise.
        /// </summary>
        /// <param name="syncLock">The lock the reader captured for the whole reader lifetime.</param>
        /// <returns>True while the channel is live and worth reading.</returns>
        private bool IsVectorscopeChannelLive(object syncLock)
        {
            lock (syncLock)
            {
                if (!IsAttachedSessionLive() || !_activeChannel.hasHandle())
                {
                    return false;
                }

                bool paused;
                _activeChannel.getPaused(out paused);
                if (paused)
                {
                    return false;
                }

                bool playing;
                _activeChannel.isPlaying(out playing);
                return playing;
            }
        }

        #endregion
        #region Window & Byte Read Helpers
        /// <summary>
        /// Reads every frame playback advanced since the previous cycle and appends it to the rolling buffer.
        /// </summary>
        /// <param name="reader">The dedicated reader handle, opened once when the loop started.</param>
        /// <param name="syncLock">The shared lock, used only for the calls that touch shared FMOD objects.</param>
        /// <param name="format">The sample format of the item.</param>
        /// <param name="channels">The number of interleaved channels of the item.</param>
        /// <param name="bytesPerSample">The size of one sample in bytes.</param>
        /// <param name="bytesPerFrame">The size of one interleaved frame in bytes.</param>
        /// <param name="totalFrames">The total number of frames in the item.</param>
        /// <param name="sourceRate">The item's own sample rate, the domain of the position and of every frame count here.</param>
        /// <param name="readerCursor">The frame the next read will return, updated in place.</param>
        /// <param name="token">Cancels the read when the item changes or the form closes.</param>
        /// <param name="attemptedRead">True when a read of at least one block was attempted.</param>
        /// <returns>True when at least one frame was appended and a snapshot is worth publishing.</returns>
        /// <remarks>
        /// The read only ever walks the stream forward from the cursor; a seek happens only when the target lies
        /// behind the cursor or further ahead than <see cref="AnalysisSettings.VECTORSCOPE_MAX_SKIP_MS"/>, which is
        /// the case when the user jumped. A seek on a compressed stream decodes from a granule and is the expensive
        /// path, so it is kept rare. The playback position and the mixer latency are read under the shared lock
        /// because they belong to objects playback and the paint path use too; the reads and the seek on the reader's
        /// own handle take the reader lock, so they never delay the UI. Each read stays within
        /// <see cref="AnalysisSettings.VECTORSCOPE_MAX_READ_BYTES"/> bytes. A failure to open the handle earlier
        /// already disabled the reader, so the vectorscope keeps the 3.3.1 drawing.
        /// </remarks>
        private bool ReadVectorscopeWindow(FMOD.Sound reader, object syncLock, SOUND_FORMAT format, int channels, int bytesPerSample, int bytesPerFrame, long totalFrames, float sourceRate, ref long readerCursor, CancellationToken token, out bool attemptedRead)
        {
            attemptedRead = false;
            // Never start a read on top of one that is still running.
            _vectorscopeReadInFlight = true;
            try
            {
                // The playback position is the newest audible frame plus the output latency: getPosition(TIMEUNIT.PCM)
                // and seekData count in the item's own frames, not in bytes. The latency is in mixer output frames and
                // is converted below. The liveness check runs under the same lock as the call, so a session torn down
                // on another thread cannot be read here.
                uint positionFrames;
                lock (syncLock)
                {
                    if (!IsAttachedSessionLive() || !_activeChannel.hasHandle())
                    {
                        return false;
                    }
                    _activeChannel.getPosition(out positionFrames, TIMEUNIT.PCM);
                }
                long latencyFrames = GetVectorscopeLatencyFrames(syncLock);

                // getPosition(TIMEUNIT.PCM), getLength(PCMBYTES), seekData and the frame counts derived from them all
                // work in the item's own frames, so the position needs no conversion - measured with a 44.1 kHz item
                // on a 48 kHz mixer, getPosition(PCM) advanced at 44.1 kHz. The latency does not share that domain: it
                // comes from getDSPBufferSize, whose buffer length is in mixer output frames, so it is converted before
                // it is subtracted from a position measured in the item's frames.
                long sourceLatency = ConvertMixerFramesToSource(latencyFrames, sourceRate, syncLock);
                long targetFrame = positionFrames - sourceLatency;
                if (targetFrame < 0)
                {
                    targetFrame = 0;
                }
                if (targetFrame > totalFrames)
                {
                    targetFrame = totalFrames;
                }

                // The frames playback produced since the reader last caught up. In steady state this is one refresh
                // interval of audio (about 480 frames at 48 kHz), so the reader consumes the stream at the playback
                // rate and never falls far enough behind to need a seek.
                long framesBehind = targetFrame - readerCursor;

                // A backwards jump or a gap beyond the jitter budget is a user seek, which only a seek can reach.
                // The stream is repositioned once and the rolling buffer is re-primed, then reading resumes
                // sequentially from the new position.
                long maxSkipFrames = (long)(_currentSampleRate * (AnalysisSettings.VECTORSCOPE_MAX_SKIP_MS / 1000.0));
                if (readerCursor < 0 || framesBehind < 0 || framesBehind > maxSkipFrames)
                {
                    lock (_vectorscopeReaderLock)
                    {
                        reader.seekData((uint)targetFrame);
                    }
                    readerCursor = targetFrame;

                    // Re-prime the rolling buffer so no pre-seek audio is drawn after the jump.
                    _vectorscopeRollWrite = 0;
                    _vectorscopeRollCount = 0;
                    return false;
                }

                // Reads run in blocks of one refresh interval. A block has a fixed frame count, so its byte buffer is
                // allocated once and reused, and a block is only read while the cursor is a whole block behind the
                // target, so the reader never reads a frame playback has not produced yet.
                int framesPerBlock = (int)(_currentSampleRate * (AnalysisSettings.VECTORSCOPE_REFRESH_INTERVAL_MS / 1000.0));
                if (framesPerBlock < 1)
                {
                    framesPerBlock = 1;
                }
                if (framesPerBlock > AnalysisSettings.VECTORSCOPE_MAX_READ_FRAMES)
                {
                    framesPerBlock = AnalysisSettings.VECTORSCOPE_MAX_READ_FRAMES;
                }
                int blockBytes = framesPerBlock * bytesPerFrame;
                int maxBlocksPerTick = Math.Max(1, AnalysisSettings.VECTORSCOPE_MAX_READ_FRAMES / framesPerBlock);

                if (_vectorscopeReadBuffer == null || _vectorscopeReadBuffer.Length != blockBytes)
                {
                    _vectorscopeReadBuffer = new byte[blockBytes];
                }

                if (framesBehind >= framesPerBlock)
                {
                    attemptedRead = true;
                }

                bool appended = false;
                int blocksRead = 0;
                while (framesBehind >= framesPerBlock && blocksRead < maxBlocksPerTick)
                {
                    int bytesRead = ReadVectorscopeBytes(reader, _vectorscopeReadBuffer, blockBytes, token);
                    if (token.IsCancellationRequested)
                    {
                        return appended;
                    }

                    int framesRead = bytesRead / bytesPerFrame;
                    if (framesRead < 1)
                    {
                        // The stream ended or returned nothing; leave the rest for the next cycle.
                        return appended;
                    }

                    readerCursor += framesRead;
                    framesBehind -= framesRead;
                    AppendVectorscopeFrames(format, channels, bytesPerSample, framesRead);
                    appended = true;
                    blocksRead++;

                    if (bytesRead < blockBytes)
                    {
                        // A short read means the end of the sound was reached.
                        break;
                    }
                }

                return appended;
            }
            finally
            {
                _vectorscopeReadInFlight = false;
            }
        }

        /// <summary>
        /// Reads exactly a requested number of bytes from the reader in bounded chunks.
        /// </summary>
        /// <param name="reader">The dedicated reader handle.</param>
        /// <param name="destination">The buffer that receives the bytes, or a null value to discard them.</param>
        /// <param name="count">The exact number of bytes to read.</param>
        /// <param name="token">Cancels the read when the item changes or the form closes.</param>
        /// <returns>The number of bytes actually read, which is smaller than the request only at the end of the sound.</returns>
        /// <remarks>
        /// Each native read fills at most <see cref="AnalysisSettings.VECTORSCOPE_MAX_READ_BYTES"/> bytes and holds the
        /// reader lock only for that single call. It runs on the reader's own stream, so it is not serialised against
        /// playback or the paint path: holding the application-wide lock across a disk read here is what made a
        /// selection change wait.
        /// </remarks>
        private int ReadVectorscopeBytes(FMOD.Sound reader, byte[] destination, int count, CancellationToken token)
        {
            int totalRead = 0;
            while (totalRead < count && !token.IsCancellationRequested)
            {
                int chunkBytes = Math.Min(count - totalRead, AnalysisSettings.VECTORSCOPE_MAX_READ_BYTES);

                // Read straight into the caller's buffer when the whole request fits in a single chunk.
                byte[] chunk;
                if (destination != null && totalRead == 0 && chunkBytes == destination.Length)
                {
                    chunk = destination;
                }
                else
                {
                    if (_vectorscopeChunkBuffer == null || _vectorscopeChunkBuffer.Length != chunkBytes)
                    {
                        _vectorscopeChunkBuffer = new byte[chunkBytes];
                    }
                    chunk = _vectorscopeChunkBuffer;
                }

                uint read;
                RESULT result;
                lock (_vectorscopeReaderLock)
                {
                    result = reader.readData(chunk, out read);
                }
                if (result != RESULT.OK || read == 0)
                {
                    break;
                }

                int readBytes = (int)Math.Min(read, (uint)chunkBytes);
                if (destination != null && !ReferenceEquals(chunk, destination))
                {
                    Buffer.BlockCopy(chunk, 0, destination, totalRead, readBytes);
                }
                totalRead += readBytes;
                if (readBytes < chunkBytes)
                {
                    // The stream ended before the chunk was filled.
                    break;
                }
            }
            return totalRead;
        }

        #endregion
        #region Rate Conversion & Mixer Sample Rate
        /// <summary>
        /// Converts a frame count from the mixer's output rate to the item's own sample rate.
        /// </summary>
        /// <param name="mixerFrames">A frame count reported at the mixer rate.</param>
        /// <param name="sourceRate">The item's own sample rate.</param>
        /// <param name="syncLock">The lock shared with teardown, taken for the one core-system query.</param>
        /// <returns>The same duration expressed in the item's frames.</returns>
        /// <remarks>
        /// A source rate that could not be read, or a mixer rate that is unavailable, leaves the value untouched: the
        /// two rates are normally equal and a guess would be worse than no conversion.
        /// </remarks>
        private long ConvertMixerFramesToSource(long mixerFrames, float sourceRate, object syncLock)
        {
            double mixerRate = GetMixerSampleRate(syncLock);
            if (mixerRate <= 0 || sourceRate <= 0 || Math.Abs(mixerRate - sourceRate) < 0.5)
            {
                return mixerFrames;
            }

            return (long)Math.Round(mixerFrames * sourceRate / mixerRate);
        }

        /// <summary>
        /// Returns the mixer's output sample rate, or 0 when it cannot be read.
        /// </summary>
        /// <param name="syncLock">The lock shared with teardown, so the query cannot race a release.</param>
        /// <remarks>
        /// The rate never changes while the engine runs - this program initialises the core system once and never calls
        /// setSoftwareFormat - so it is cached after the first successful read. A failure is not cached, so a later
        /// call can still pick it up.
        /// </remarks>
        private double GetMixerSampleRate(object syncLock)
        {
            if (_mixerSampleRate > 0)
            {
                return _mixerSampleRate;
            }

            if (!_coreSystem.hasHandle())
            {
                return 0;
            }

            RESULT result;
            int samplerate;
            lock (syncLock)
            {
                if (!IsAttachedSessionLive())
                {
                    return 0;
                }
                result = _coreSystem.getSoftwareFormat(out samplerate, out SPEAKERMODE _, out int _);
            }

            if (result == RESULT.OK && samplerate > 0)
            {
                _mixerSampleRate = samplerate;
                return samplerate;
            }

            return 0;
        }

        /// <summary>The mixer output rate, once it has been read successfully.</summary>
        private double _mixerSampleRate;

        #endregion
        #region Vectorscope Latency Probing
        /// <summary>
        /// Returns the latency between the mixer position and the audible output, in mixer frames.
        /// </summary>
        /// <param name="syncLock">The lock the reader captured for the whole reader lifetime.</param>
        /// <returns>The latency in mixer output frames, clamped to a non-negative value.</returns>
        private long GetVectorscopeLatencyFrames(object syncLock)
        {
            // The buffer size of the mixer never changes, so it is measured once and then cached.
            if (_vectorscopeLatencyFrames >= 0)
            {
                return _vectorscopeLatencyFrames;
            }

            long latencyFrames = 0;
            if (_coreSystem.hasHandle())
            {
                uint bufferLength;
                int numBuffers;
                RESULT result;
                lock (syncLock)
                {
                    if (!IsAttachedSessionLive())
                    {
                        return 0;
                    }
                    result = _coreSystem.getDSPBufferSize(out bufferLength, out numBuffers);
                }
                if (result == RESULT.OK && bufferLength > 0 && numBuffers > 0)
                {
                    // The mixer runs a little ahead of the audible output, so the newest audible frame lies about
                    // (numBuffers - 1.5) buffers behind the mixer position.
                    latencyFrames = (long)((numBuffers - 1.5) * bufferLength);
                    if (latencyFrames < 0)
                    {
                        latencyFrames = 0;
                    }
                }
            }

            _vectorscopeLatencyFrames = latencyFrames;
            return latencyFrames;
        }

        #endregion
        #region Frame Accumulation & Snapshot Publishing
        /// <summary>
        /// Decodes one read block and appends it to the rolling display buffer.
        /// </summary>
        /// <param name="format">The sample format of the block.</param>
        /// <param name="channels">The number of interleaved channels in the block.</param>
        /// <param name="bytesPerSample">The size of one sample in bytes.</param>
        /// <param name="framesRead">The number of complete frames in the block.</param>
        /// <remarks>
        /// The frames are written interleaved (L, R) into the preallocated rolling buffer. The write index wraps to
        /// zero at the buffer capacity and the valid count saturates there, so the ring always holds the newest
        /// frames and no cycle allocates.
        /// </remarks>
        private void AppendVectorscopeFrames(SOUND_FORMAT format, int channels, int bytesPerSample, int framesRead)
        {
            byte[] buffer = _vectorscopeReadBuffer;
            float[] roll = _vectorscopeRollBuffer;

            // The fields are captured while a reader that replaced this one may already have published its own
            // buffers, so the capacity and the array can disagree and the write index can come from a longer ring. A
            // block that does not fit the array it would be read from, or a ring that does not fit the array it would
            // be written to, is dropped instead of throwing out of the reader thread.
            int capacity = _vectorscopeRollCapacity;
            if (roll == null || capacity < 1)
            {
                return;
            }

            if (capacity > roll.Length / 2)
            {
                capacity = roll.Length / 2;
            }

            if (capacity < 1 || buffer == null || (long)framesRead * channels * bytesPerSample > buffer.Length)
            {
                return;
            }

            int write = _vectorscopeRollWrite;

            // An index left over from the ring of a superseded reader is wrapped into the ring that is written here.
            if (write < 0 || write >= capacity)
            {
                write = 0;
            }

            int count = Math.Min(_vectorscopeRollCount, capacity);
            if (count < 0)
            {
                count = 0;
            }

            for (int frame = 0; frame < framesRead; frame++)
            {
                int sourceFrame = frame * channels;
                int dest = write * 2;
                for (int channel = 0; channel < 2; channel++)
                {
                    int ch = (channels > 1) ? channel : 0;
                    int byteOffset = (sourceFrame + ch) * bytesPerSample;
                    roll[dest + channel] = DecodePcmSample(buffer, byteOffset, format);
                }

                write++;
                if (write >= capacity)
                {
                    write = 0;
                }
                if (count < capacity)
                {
                    count++;
                }
            }

            _vectorscopeRollWrite = write;
            _vectorscopeRollCount = count;
        }

        /// <summary>
        /// Copies the newest frames of the rolling buffer into the back buffer and publishes it as a snapshot.
        /// </summary>
        /// <remarks>
        /// The frames are copied into a buffer of the triple buffer pool that is neither the one currently published
        /// nor the one the consumer holds, and the finished buffer is published under the pool lock. The paint side
        /// therefore always reads an array that is no longer written to, so a Lissajous figure and an oscilloscope
        /// trace can never be torn by the next read. The pool is allocated once, so the copy never allocates after the
        /// first snapshot. The newest frames end at the write index, so the copy starts one window back from it and
        /// wraps at the capacity.
        /// </remarks>
        private void PublishVectorscopeSnapshot()
        {
            int capacity = _vectorscopeRollCapacity;
            int framesToPublish = Math.Min(_vectorscopeRollCount, AnalysisSettings.VECTORSCOPE_WINDOW_FRAMES);
            if (framesToPublish < 1)
            {
                return;
            }

            int requiredLength = AnalysisSettings.VECTORSCOPE_WINDOW_FRAMES * 2;
            int writeIndex;
            float[] pcm;

            lock (_vectorscopeLock)
            {
                if (_vectorscopeBuffers == null)
                {
                    _vectorscopeBuffers = new float[3][]
                    {
                        new float[requiredLength],
                        new float[requiredLength],
                        new float[requiredLength]
                    };
                }

                // Pick an unconsumed buffer that is neither currently held by the consumer nor the active published snapshot.
                writeIndex = 0;
                while (writeIndex < 3 && (writeIndex == _vectorscopeConsumerIndex || writeIndex == _vectorscopePublishedIndex))
                {
                    writeIndex++;
                }

                if (writeIndex >= 3)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        if (i != _vectorscopeConsumerIndex)
                        {
                            writeIndex = i;
                            break;
                        }
                    }
                }

                pcm = _vectorscopeBuffers[writeIndex];
            }

            float[] roll = _vectorscopeRollBuffer;
            if (roll == null)
            {
                return;
            }

            // The newest frame ends at the write index; walk one window back from it and wrap at the capacity.
            int source = _vectorscopeRollWrite - framesToPublish;
            if (source < 0)
            {
                source += capacity;
            }

            int dest = 0;
            for (int frame = 0; frame < framesToPublish; frame++)
            {
                pcm[dest] = roll[source * 2];
                pcm[dest + 1] = roll[source * 2 + 1];
                dest += 2;

                source++;
                if (source >= capacity)
                {
                    source = 0;
                }
            }

            lock (_vectorscopeLock)
            {
                _vectorscopePublishedIndex = writeIndex;
                _vectorscopeSnapshot = new VectorscopeSnapshot(pcm, framesToPublish, 2, writeIndex);
            }

            RequestVectorscopeRepaint();
        }

        #endregion
        #region PCM Decoding & Repaint Requests
        /// <summary>
        /// Decodes a single interleaved sample of a read block into a normalized floating point value.
        /// </summary>
        /// <param name="buffer">The block that holds the sample.</param>
        /// <param name="byteOffset">The byte offset of the sample inside the block.</param>
        /// <param name="format">The sample format.</param>
        /// <returns>The sample as a float in the range -1.0 to 1.0, or the raw value for a float format.</returns>
        private static float DecodePcmSample(byte[] buffer, int byteOffset, SOUND_FORMAT format)
        {
            switch (format)
            {
                case SOUND_FORMAT.PCM8:
                    return (buffer[byteOffset] - 128) / 128f;
                case SOUND_FORMAT.PCM16:
                    return BitConverter.ToInt16(buffer, byteOffset) / 32768f;
                case SOUND_FORMAT.PCM24:
                    int value24 = buffer[byteOffset] | (buffer[byteOffset + 1] << 8) | (buffer[byteOffset + 2] << 16);

                    // Sign extend the 24-bit value to a 32-bit integer.
                    if ((value24 & 0x800000) != 0)
                    {
                        value24 |= unchecked((int)0xFF000000);
                    }
                    return value24 / 8388608f;
                case SOUND_FORMAT.PCM32:
                    return BitConverter.ToInt32(buffer, byteOffset) / 2147483648f;
                case SOUND_FORMAT.PCMFLOAT:
                    return BitConverter.ToSingle(buffer, byteOffset);
                default:
                    return 0.0f;
            }
        }

        /// <summary>
        /// Issues a repaint of the regions that draw a published window after one has been published.
        /// </summary>
        private void RequestVectorscopeRepaint()
        {
            if (this.IsDisposed || !this.IsHandleCreated)
            {
                return;
            }

            if (this.InvokeRequired)
            {
                try
                {
                    this.BeginInvoke(new Action(InvalidateVectorscopeRegions));
                }
                catch (Exception)
                {
                    // The form is closing; a lost repaint is harmless.
                }
            }
            else
            {
                InvalidateVectorscopeRegions();
            }
        }

        #endregion
        #endregion
    }
}