/**
 * @file AudioAnalyzerForm.Processing.cs
 * @brief Partial of the audio analyzer form: core data processing.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>AudioAnalyzerForm</c> class (the real-time audio visualization window).
 * It holds the render timer tick, the FMOD DSP data acquisition (FFT, loudness and metering), the
 * loudness statistics accumulation, the static waveform generation and the session liveness checks.
 * The code is a verbatim move from the former single-file AudioAnalyzerForm.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-03
 */

using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class AudioAnalyzerForm
    {
        #region 6. Core Data Processing

        #region Render Tick & Analysis Update
        /// <summary>
        /// Handles the Tick event of the renderTimer control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void renderTimer_Tick(object sender, EventArgs e)
        {
            // Only perform updates if the analyzer is initialized and the form is not disposed.
            if (_isInitialized && !this.IsDisposed)
            {
                UpdateAnalysisData();

                // The sections that draw the audio data are repainted, and so is the timeline section - in full,
                // because its playhead moves with the audio.
                InvalidateLiveRegions();
            }
        }

        /// <summary>
        /// Fetches the latest metering, FFT, and loudness data from FMOD DSPs.
        /// </summary>
        private void UpdateAnalysisData()
        {
            try
            {
                // Ensure the active channel is still valid before attempting to read data.
                if (!_activeChannel.hasHandle())
                {
                    return;
                }

                float currentVolume = 1.0f;
                RESULT volumeResult = RESULT.ERR_INVALID_HANDLE;
                bool hasMetering = false;
                bool hasFft = false;
                bool hasLoudness = false;
                bool canRead;

                // Consolidate all FMOD DSP and Channel queries into a single snapshot block under the lock.
                lock (_fmodLock ?? _fmodFallbackLock)
                {
                    // The delta between the native release of the session (FmodManager.Stop/StopIfCurrent on
                    // another thread) and the posted DetachFromAudio is one tick long. The check runs inside the
                    // same critical section as every call below, so a teardown either has not started (and cannot
                    // start until this block ends) or is already complete and rejects the handles here.
                    canRead = IsAttachedSessionLive();

                    if (canRead && _activeChannel.hasHandle())
                    {
                        volumeResult = _activeChannel.getVolume(out currentVolume);
                    }

                    if (canRead && _loudnessDsp.hasHandle())
                    {
                        _loudnessDsp.getMeteringInfo(IntPtr.Zero, out _meteringOutput);
                        hasMetering = true;

                        IntPtr loudnessPtr;
                        uint loudnessLen;
                        _loudnessDsp.getParameterData((int)DSP_LOUDNESS_METER.INFO, out loudnessPtr, out loudnessLen);
                        if (loudnessPtr != IntPtr.Zero)
                        {
                            _loudnessInfo = (DSP_LOUDNESS_METER_INFO_TYPE)Marshal.PtrToStructure(loudnessPtr, typeof(DSP_LOUDNESS_METER_INFO_TYPE));
                            hasLoudness = true;
                        }
                    }

                    if (canRead && _fftDsp.hasHandle())
                    {
                        IntPtr fftPtr;
                        uint fftLen;
                        _fftDsp.getParameterData((int)DSP_FFT.SPECTRUMDATA, out fftPtr, out fftLen);
                        if (fftPtr != IntPtr.Zero && fftLen > 0)
                        {
                            _fftData = (DSP_PARAMETER_FFT)Marshal.PtrToStructure(fftPtr, typeof(DSP_PARAMETER_FFT));
                            if (_fftData.numchannels > 0 && _fftData.length > 0)
                            {
                                int binCount = _fftData.length;
                                if (_spectrumSnapshot == null || _spectrumSnapshot.Length != binCount)
                                {
                                    _spectrumSnapshot = new float[binCount];
                                }
                                float[] currentSpectrum = _spectrumSnapshot;
                                _fftData.getSpectrum(0, ref currentSpectrum);

                                _spectrumSnapshotLength = Math.Min(binCount, currentSpectrum.Length);
                                _spectrumSnapshotVersion++;
                                hasFft = true;
                            }
                        }
                    }
                }

                if (!canRead)
                {
                    // Nothing below may read the released channel or DSP. Run the same teardown the posted stop
                    // notification would run, on this (UI) thread, and keep the last rendered frame on screen.
                    // The call is outside the lock: DetachFromAudio must never be waited for under SyncLock.
                    DetachFromAudio();
                    return;
                }

                // Monitor volume changes to ensure loudness measurements remain valid for the current gain level.
                if (volumeResult == RESULT.OK)
                {
                    if (Math.Abs(currentVolume - _lastKnownVolume) > 0.001f)
                    {
                        _lastKnownVolume = currentVolume;
                        ResetLoudnessAnalysis();
                    }
                }

                // Process RMS and Peak levels from the Loudness DSP and apply smoothing.
                if (hasMetering)
                {
                    if (_meteringOutput.numchannels > 0)
                    {
                        _lastChannelCount = _meteringOutput.numchannels;
                    }

                    int channels = Math.Min(_lastChannelCount, 32);
                    for (int i = 0; i < channels; i++)
                    {
                        if (i >= _meteringOutput.peaklevel.Length)
                        {
                            break;
                        }
                        float rawPeak = _meteringOutput.peaklevel[i];
                        float rawRms = _meteringOutput.rmslevel[i];

                        // Apply attack/decay smoothing logic for visual stability.
                        if (rawPeak >= _smoothedPeak[i])
                        {
                            _smoothedPeak[i] = rawPeak;
                        }
                        else
                        {
                            _smoothedPeak[i] = _smoothedPeak[i] * _smoothingFactor + rawPeak * (1.0f - _smoothingFactor);
                        }
                        if (rawRms >= _smoothedRMS[i])
                        {
                            _smoothedRMS[i] = rawRms;
                        }
                        else
                        {
                            _smoothedRMS[i] = _smoothedRMS[i] * _smoothingFactor + rawRms * (1.0f - _smoothingFactor);
                        }

                        // Track maximum peak and RMS values for session statistics.
                        if (rawPeak > _statMaxPeak[i])
                        {
                            _statMaxPeak[i] = rawPeak;
                        }
                        if (rawRms > _statMaxRMS[i])
                        {
                            _statMaxRMS[i] = rawRms;
                        }

                        // Update minimum RMS only if the signal is above the silence threshold.
                        if (20.0f * (float)Math.Log10(rawRms + 1e-5) > AnalysisSettings.SILENCE_THRESHOLD_DB)
                        {
                            if (_statMinRMS[i] == 0.0f || rawRms < _statMinRMS[i])
                            {
                                _statMinRMS[i] = rawRms;
                            }
                        }

                        // Detect digital clipping (0dBFS) and set the clip hold timer.
                        if (rawPeak >= AnalysisSettings.CLIP_THRESHOLD)
                        {
                            _statClipCount[i]++;
                            _clipResetTime[i] = _spectrogramClock.ElapsedMilliseconds
                                + Math.Max(_peakHoldTimeMs, MinimumClipHoldMs);
                        }

                        // Hold the peak marker: a new maximum takes the marker over immediately, and once the
                        // configured hold time has passed without a higher peak the marker follows the signal again.
                        // The monotonic analyzer clock keeps a system-clock change from pinning the hold forever.
                        long nowMs = _spectrogramClock.ElapsedMilliseconds;
                        if (rawPeak >= _heldPeak[i] || nowMs >= _peakHoldExpiry[i])
                        {
                            _heldPeak[i] = rawPeak;
                            _peakHoldExpiry[i] = nowMs + _peakHoldTimeMs;
                        }
                    }
                }

                // Retrieve FFT spectrum data and publish the newest snapshot for the spectrum and spectrogram.
                if (hasFft || _fftDsp.hasHandle())
                {
                    // The true signed mean of the PCM window. The DC bin of the FFT is an unnormalised
                    // magnitude, so it could never tell a negative offset from a positive one.
                    _statDcOffset = CalculateDcOffset();

                    // The FFT structure carries only per-channel frequency magnitudes (its spectrum
                    // pointer array is a private, size-bounded field), so it is never a time-domain
                    // source. The oscilloscope reads the real PCM window that the dedicated reader
                    // publishes instead; see DrawRealtimeOscilloscope.
                }

                // Retrieve and track integrated loudness and true peak data.
                if (hasLoudness)
                {
                    // Update session maximums for loudness metrics.
                    if (_loudnessInfo.momentaryloudness > _statMaxMomentaryLUFS)
                    {
                        _statMaxMomentaryLUFS = _loudnessInfo.momentaryloudness;
                    }
                    if (_loudnessInfo.shorttermloudness > _statMaxShortTermLUFS)
                    {
                        _statMaxShortTermLUFS = _loudnessInfo.shorttermloudness;
                    }
                    if (_loudnessInfo.maxtruepeak > _statMaxTruePeak)
                    {
                        _statMaxTruePeak = _loudnessInfo.maxtruepeak;
                    }
                }

                // A read cycle that reached this point recovered, so the failure budget starts over.
                _consecutiveReadFailures = 0;
            }
            catch (Exception ex)
            {
                // A transient FMOD failure (a channel released by the main thread, one failed read) must not stop
                // the display for good, so the timer is only stopped after the failures become persistent.
                _consecutiveReadFailures++;
                System.Diagnostics.Debug.WriteLine($"Audio analyzer read failure {_consecutiveReadFailures}: {ex.Message}");
                if (_consecutiveReadFailures >= AnalysisSettings.MAX_CONSECUTIVE_READ_FAILURES)
                {
                    // A stopped timer leaves the last frame on the panel, so the display still looks alive; the debug
                    // output below is a no-op in a Release build. The stop is therefore published in the status line
                    // of the timeline panel, which is the text this form shows about the analysis itself.
                    _audioInfoString = $"[ANALYSIS STOPPED] {AnalysisSettings.MAX_CONSECUTIVE_READ_FAILURES} consecutive DSP read failures.";
                    InvalidateLiveRegions();
                    System.Diagnostics.Debug.WriteLine("Audio analyzer render stopped: too many consecutive failures.");
                    renderTimer.Stop();
                }
            }
        }

        #endregion
        #region DC Offset Measurement
        /// <summary>
        /// Calculates the signed mean of the PCM window the vectorscope reader published.
        /// </summary>
        /// <returns>The mean sample value in the range -1.0 to 1.0, or zero while no PCM window is available.</returns>
        private float CalculateDcOffset()
        {
            VectorscopeSnapshot snapshot = AcquireVectorscopeSnapshot();
            try
            {
                if (snapshot == null || snapshot.Pcm == null || snapshot.Frames < 1 || snapshot.Channels < 1)
                {
                    // Nothing was measured, so the panel must not present zero as a reading.
                    _statDcOffsetMeasured = false;
                    return 0.0f;
                }

                float[] samples = snapshot.Pcm;
                int channels = snapshot.Channels;
                int frames = Math.Min(snapshot.Frames, samples.Length / channels);
                if (frames < 1)
                {
                    _statDcOffsetMeasured = false;
                    return 0.0f;
                }

                // Averaged over every channel and frame of the window, so a single channel offset is still visible.
                double sum = 0.0;
                for (int frame = 0; frame < frames; frame++)
                {
                    int baseIndex = frame * channels;
                    for (int channel = 0; channel < channels; channel++)
                    {
                        sum += samples[baseIndex + channel];
                    }
                }

                _statDcOffsetMeasured = true;
                return (float)(sum / ((double)frames * channels));
            }
            finally
            {
                ReleaseVectorscopeSnapshot();
            }
        }

        #endregion
        #region Static Waveform Generation
        /// <summary>
        /// Starts the static waveform generation for the sound of the current analysis session.
        /// </summary>
        /// <remarks>
        /// The method runs on the UI thread but does not do the work itself: it captures the sound handle and
        /// the shared lock, takes a new generation token and schedules the rendering on the thread pool. The UI
        /// thread therefore never waits for the FMOD lock, the PCM copy or the GDI drawing, and the finished
        /// bitmap is published back on the UI thread. A result of a generation that a newer attach (or a
        /// reset) replaced in the meantime is discarded instead of overwriting the newer waveform.
        /// </remarks>
        private void GenerateStaticWaveform()
        {
            if (!_activeSound.hasHandle() || _fmodLock == null || _activeSoundLiveness == null)
            {
                // Without the shared lock and a liveness delegate the worker could outlive the playback session
                // and call into a released sound. Skip the static waveform for such an attach.
                return;
            }

            // Take the next generation token, so any result that is still being built becomes stale.
            int generation = Interlocked.Increment(ref _staticWaveformGeneration);

            // Cancel the previous worker but do not wait for it here: changing the selection must not block the UI.
            // The previous worker still owns its captured sound; the liveness check stops it from touching the
            // handle once the session is torn down.
            CancellationTokenSource previous = _staticWaveformCts;
            _staticWaveformCts = new CancellationTokenSource();
            if (previous != null)
            {
                try
                {
                    previous.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                previous.Dispose();
            }
            CancellationToken token = _staticWaveformCts.Token;

            // The worker only receives the sound handle, the shared lock, the liveness delegate and its token:
            // it never reads a field of the form that another thread may change and it never touches a control.
            FMOD.Sound sound = _activeSound;
            object syncLock = _fmodLock;
            Func<bool> isLive = _activeSoundLiveness;

            // Register the completion before starting the task, and remove it through a continuation. A task that
            // finishes immediately would otherwise be added after its own removal ran.
            var completion = new TaskCompletionSource<bool>();
            lock (_staticWaveformTaskLock)
            {
                _staticWaveformTasks.Add(completion.Task);
            }
            completion.Task.ContinueWith(
                finished =>
                {
                    lock (_staticWaveformTaskLock)
                    {
                        _staticWaveformTasks.Remove(finished);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            Task.Run(() =>
            {
                try
                {
                    Bitmap bmp = BuildStaticWaveformBitmap(sound, syncLock, isLive, token);
                    if (bmp == null)
                    {
                        return;
                    }

                    if (token.IsCancellationRequested)
                    {
                        bmp.Dispose();
                        return;
                    }

                    PublishStaticWaveform(bmp, generation);
                }
                catch (Exception)
                {
                    // The static waveform is optional: a failure renders nothing and must not escape the worker.
                }
                finally
                {
                    completion.TrySetResult(true);
                }
            });
        }

        /// <summary>
        /// Cancels the static waveform worker and, when requested, waits a bounded time for every tracked worker to
        /// leave its native call.
        /// </summary>
        /// <param name="drain">
        /// <c>true</c> on the close path, which is followed by the release of the FMOD systems. Selecting another
        /// item only cancels; the worker owns no shared state aside from the liveness check.
        /// </param>
        private void StopStaticWaveformWorker(bool drain)
        {
            CancellationTokenSource cts = _staticWaveformCts;
            _staticWaveformCts = null;
            if (cts != null)
            {
                try
                {
                    cts.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }
                cts.Dispose();
            }

            if (!drain)
            {
                return;
            }

            Task[] pending;
            lock (_staticWaveformTaskLock)
            {
                pending = _staticWaveformTasks.ToArray();
            }

            if (pending.Length == 0)
            {
                return;
            }

            try
            {
                // Called without the FMOD lock: the worker needs that lock to finish a chunk.
                Task.WaitAll(pending, AnalyzerConstants.WAVEFORM_DRAIN_TIMEOUT_MS);
            }
            catch (AggregateException)
            {
                // A worker never rethrows; a timed-out wait only means the liveness check remains the last guard.
            }
            catch (ObjectDisposedException)
            {
            }
        }

        #endregion
        #region Sound Liveness Guards
        /// <summary>
        /// Decides, while the shared FMOD lock is held, whether a captured sound handle may still be called.
        /// </summary>
        /// <param name="sound">The handle captured when the worker was started.</param>
        /// <param name="isLive">The session liveness delegate captured with the same handle.</param>
        /// <param name="token">The worker's cancellation token.</param>
        /// <returns><c>true</c> only when the handle is valid and still belongs to the current session.</returns>
        /// <remarks>
        /// Fail-closed: a missing delegate, a cancelled worker or a throwing delegate is treated as "not usable".
        /// The delegate locks the same <c>SyncLock</c> the caller already holds (Monitor is re-entrant) and must not
        /// touch a control or take another lock.
        /// </remarks>
        private static bool IsSoundUsable(FMOD.Sound sound, Func<bool> isLive, CancellationToken token)
        {
            if (!sound.hasHandle() || token.IsCancellationRequested)
            {
                return false;
            }

            return IsLive(isLive);
        }

        /// <summary>
        /// Evaluates a liveness delegate fail-closed: a missing or throwing delegate means "not live".
        /// </summary>
        /// <param name="isLive">The delegate captured with the handles, or <c>null</c>.</param>
        /// <returns><c>true</c> only when the delegate exists and reports a live session.</returns>
        private static bool IsLive(Func<bool> isLive)
        {
            if (isLive == null)
            {
                return false;
            }

            try
            {
                return isLive();
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Decides, while the shared FMOD lock is held, whether the analyzer's attached handles may still be called.
        /// </summary>
        /// <returns><c>true</c> when the captured session is still current and its handles are usable.</returns>
        /// <remarks>
        /// Fail-closed. The delegate takes the same <c>SyncLock</c> the caller already holds (Monitor is re-entrant),
        /// touches no control and takes no other lock. An attach that supplies the shared lock but no session
        /// identity is treated as unsafe; only the legacy lock-free caller keeps the handle test.
        /// </remarks>
        private bool IsAttachedSessionLive()
        {
            Func<bool> liveness = _activeSoundLiveness;
            if (liveness == null)
            {
                // An attach that supplies the shared lock but no session identity has no way to know the session
                // ended, so it is treated as unsafe. Only the legacy lock-free caller keeps the handle test.
                return _fmodLock == null && _activeChannel.hasHandle();
            }

            return IsLive(liveness);
        }

        #endregion
        #region Static Waveform Publication
        /// <summary>
        /// Hands a finished static waveform bitmap over to the UI thread.
        /// </summary>
        /// <param name="bmp">The bitmap to publish. It is disposed when it cannot be published.</param>
        /// <param name="generation">The generation the bitmap was rendered for.</param>
        private void PublishStaticWaveform(Bitmap bmp, int generation)
        {
            // BeginInvoke is the only call the worker makes into the form. The bitmap field, the dispose of
            // the previous bitmap and the repaint request are all reached by CommitStaticWaveform on the UI
            // thread only.
            try
            {
                BeginInvoke(new Action<Bitmap, int>(CommitStaticWaveform), bmp, generation);
            }
            catch (Exception)
            {
                // The form was disposed (or its handle was never created) while the worker was running.
                bmp.Dispose();
            }
        }

        /// <summary>
        /// Publishes a rendered static waveform bitmap on the UI thread.
        /// </summary>
        /// <param name="bmp">The bitmap to publish.</param>
        /// <param name="generation">The generation the bitmap was rendered for.</param>
        private void CommitStaticWaveform(Bitmap bmp, int generation)
        {
            // A posted publish can run after Dispose(bool) started; touching the bitmap field then is not valid.
            if (IsDisposed || Disposing)
            {
                bmp.Dispose();
                return;
            }

            // A result whose generation was replaced by a newer attach or by a reset must not overwrite the
            // waveform of the item that is analysed now.
            if (generation != _staticWaveformGeneration)
            {
                bmp.Dispose();
                return;
            }

            // Dispose of the previous image before publishing the new one, so the render timer never draws
            // a bitmap that is being replaced.
            _staticWaveformBitmap?.Dispose();
            _staticWaveformBitmap = bmp;

            InvalidateTimeline();
        }

        #endregion
        #region Static Waveform Bitmap Builder
        /// <summary>
        /// Reads the PCM range the static waveform draws from and renders the waveform bitmap for it.
        /// </summary>
        /// <remarks>
        /// The method is built to run on a worker thread: the sound handle and the shared lock are passed in,
        /// no field of the form is read and no control is touched, so the UI thread stays free while the
        /// sound is locked, copied and drawn. FMOD only guarantees the pointer returned by <c>Sound.lock</c>
        /// until the matching <c>Sound.unlock</c>, so the raw PCM bytes are copied into a managed buffer while
        /// the sound is locked and the sound is unlocked again before that chunk is drawn. The PCM is locked in
        /// bounded chunks of about one megabyte, never the whole sound, so the reader thread and the playback
        /// calls only wait for a copy of one chunk.
        /// </remarks>
        /// <param name="sound">The sound whose PCM is drawn.</param>
        /// <param name="syncLock">The lock that serialises every FMOD call of the application.</param>
        /// <param name="isLive">Tells whether the captured handle still belongs to the current playback session.</param>
        /// <param name="token">Cancels the walk on an item change or on close.</param>
        /// <returns>The rendered bitmap, or null when the sound yields no usable PCM.</returns>
        private Bitmap BuildStaticWaveformBitmap(FMOD.Sound sound, object syncLock, Func<bool> isLive,
            CancellationToken token)
        {
            if (!sound.hasHandle())
            {
                return null;
            }

            int width = 2048;
            int height = 200;

            // Query the length and format of the sound. Every FMOD call is serialised on the shared lock;
            // each hold only covers the individual native call. The liveness check runs inside the lock: a session
            // teardown disposes the sound under this same lock, so either it has not started (and cannot start
            // until this block ends) or it is already complete and the check rejects the handle.
            uint lengthBytes;
            SOUND_FORMAT format;
            int channels;
            int bits;
            lock (syncLock)
            {
                if (!IsSoundUsable(sound, isLive, token))
                {
                    return null;
                }

                sound.getLength(out lengthBytes, TIMEUNIT.PCMBYTES);
                sound.getFormat(out _, out format, out channels, out bits);
            }

            int bytesPerSample = bits / 8;

            // Default to 16-bit resolution if the bit depth is reported as zero.
            if (bytesPerSample == 0)
            {
                bytesPerSample = 2;
            }

            int bytesPerFrame = bytesPerSample * channels;
            if (bytesPerFrame <= 0)
            {
                return null;
            }

            // The drawing geometry is derived from the whole sound, so the samples per pixel stay the same
            // as they were while the lock still covered the whole sound.
            long totalSamples = lengthBytes / (uint)bytesPerFrame;
            int samplesPerPixel = (int)Math.Max(1, totalSamples / width);
            long sampleStrideBytes = (long)samplesPerPixel * bytesPerFrame;

            // The sound is read in bounded chunks. The previous version locked and copied almost the whole sound
            // in one call, which held the global FMOD lock for the whole file and allocated a buffer the size of
            // the audio; a chunked walk keeps both costs fixed regardless of the sound length.
            const int ChunkBytes = 1 << 20;
            int chunkSize = Math.Max(bytesPerFrame, ChunkBytes - (ChunkBytes % bytesPerFrame));
            byte[] pcm = new byte[chunkSize];

            Bitmap bmp = new Bitmap(width, height);

            try
            {
                using (Graphics g = Graphics.FromImage(bmp))
                using (Pen pen = new Pen(AppTheme.WAVEFORM_STATIC, 1))
                {
                    g.Clear(Color.Transparent);

                    float yCenter = height / 2f;
                    float yScale = height / 2f;

                    for (long chunkStart = 0; chunkStart < lengthBytes; chunkStart += chunkSize)
                    {
                        // Checked before taking the lock, so a cancelled walk leaves promptly instead of queueing
                        // behind the lock taken by a teardown.
                        if (token.IsCancellationRequested)
                        {
                            bmp.Dispose();
                            return null;
                        }

                        uint request = (uint)Math.Min(chunkSize, lengthBytes - chunkStart);
                        uint len1;
                        uint len2;
                        long copied;

                        lock (syncLock)
                        {
                            if (!IsSoundUsable(sound, isLive, token))
                            {
                                bmp.Dispose();
                                return null;
                            }

                            RESULT res = sound.@lock((uint)chunkStart, request, out IntPtr ptr1, out IntPtr ptr2, out len1, out len2);
                            if (res != RESULT.OK)
                            {
                                bmp.Dispose();
                                return null;
                            }

                            copied = (long)len1 + len2;
                            if (len1 > 0)
                            {
                                Marshal.Copy(ptr1, pcm, 0, (int)len1);
                            }
                            if (len2 > 0)
                            {
                                Marshal.Copy(ptr2, pcm, (int)len1, (int)len2);
                            }

                            sound.unlock(ptr1, ptr2, len1, len2);
                        }

                        if (copied <= 0)
                        {
                            break;
                        }

                        // Draw the pixels whose sample falls inside this chunk. A sample that straddles the boundary
                        // is skipped here and drawn from the next chunk, so no pixel is drawn twice.
                        int firstPixel = (int)(chunkStart / sampleStrideBytes);
                        if (firstPixel < 0)
                        {
                            firstPixel = 0;
                        }

                        int lastPixel = (int)Math.Min(width, (chunkStart + copied) / sampleStrideBytes + 1);
                        for (int x = firstPixel; x < lastPixel; x++)
                        {
                            long relative = x * sampleStrideBytes - chunkStart;
                            if (relative < 0 || relative + bytesPerSample > copied)
                            {
                                continue;
                            }

                            int readOffset = (int)relative;
                            float sampleVal = 0.0f;

                            // Decode the sample based on its format.
                            try
                            {
                                switch (format)
                                {
                                    case SOUND_FORMAT.PCM8:
                                        sampleVal = (pcm[readOffset] - 128) / 128f;
                                        break;
                                    case SOUND_FORMAT.PCM16:
                                        sampleVal = BitConverter.ToInt16(pcm, readOffset) / 32768f;
                                        break;
                                    case SOUND_FORMAT.PCM24:
                                        int val24 = (pcm[readOffset] | (pcm[readOffset + 1] << 8) | (pcm[readOffset + 2] << 16));

                                        // Sign extend the 24-bit value to a 32-bit integer.
                                        if ((val24 & 0x800000) != 0)
                                        {
                                            val24 |= unchecked((int)0xFF000000);
                                        }
                                        sampleVal = val24 / 8388608f;
                                        break;
                                    case SOUND_FORMAT.PCM32:
                                        sampleVal = BitConverter.ToInt32(pcm, readOffset) / 2147483648f;
                                        break;
                                    case SOUND_FORMAT.PCMFLOAT:
                                        sampleVal = BitConverter.ToSingle(pcm, readOffset);
                                        break;
                                }
                            }
                            catch
                            {
                                // A sample that does not fit the copied bytes is skipped; later pixels still draw.
                                continue;
                            }

                            // Draw a vertical line representing the sample's amplitude.
                            g.DrawLine(pen, x, yCenter, x, yCenter + (sampleVal * yScale));
                        }

                        if (lastPixel >= width)
                        {
                            break;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // A GDI+, FMOD or copy failure aborts this waveform; the bitmap must not leak.
                bmp.Dispose();
                return null;
            }

            if (token.IsCancellationRequested)
            {
                bmp.Dispose();
                return null;
            }

            // The caller publishes the bitmap on the UI thread; nothing of the form is touched here.
            return bmp;
        }

        #endregion
        #endregion

    }
}