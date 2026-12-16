/**
 * @file FmodManager.Playback.cs
 * @brief Partial of the FmodManager facade: starting, stopping and toggling playback.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>FmodManager</c> class (the FMOD engine facade).
 * It holds the playback entry points: the asynchronous selection playback (with its
 * cancellation/generation gating), the tear-down path and the pause toggle.
 * The code is a verbatim move from the former single-file FmodManager.cs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core/Studio API
 *  - Last Update: 2026-12-16
 */

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FMOD; // Core API
using FMOD.Studio; // Studio API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// The result of one playback attempt.
    /// </summary>
    public enum PlaybackAttemptOutcome
    {
        /// <summary>A session was installed and playback started.</summary>
        Started,

        /// <summary>The selection has nothing an engine can start (a container, a bus, or an invalid event).</summary>
        NothingToPlay,

        /// <summary>The engine reported an error while loading or starting the sound.</summary>
        Failed
    }

    /// <summary>
    /// Carries the outcome of one playback attempt and, when it failed, the engine's message.
    /// </summary>
    public struct PlaybackAttemptResult
    {
        /// <summary>What the attempt achieved.</summary>
        public PlaybackAttemptOutcome Outcome;

        /// <summary>The engine error that made the attempt fail, or <c>null</c>.</summary>
        public string Error;

        /// <summary>The selection had nothing to play.</summary>
        public static PlaybackAttemptResult Nothing
        {
            get { return new PlaybackAttemptResult { Outcome = PlaybackAttemptOutcome.NothingToPlay }; }
        }

        /// <summary>Playback started.</summary>
        public static PlaybackAttemptResult Started
        {
            get { return new PlaybackAttemptResult { Outcome = PlaybackAttemptOutcome.Started }; }
        }

        /// <summary>
        /// Builds a failed result.
        /// </summary>
        /// <param name="error">The engine error message. Can be <c>null</c>.</param>
        /// <returns>A result whose outcome is <see cref="PlaybackAttemptOutcome.Failed"/>.</returns>
        public static PlaybackAttemptResult Failure(string error)
        {
            return new PlaybackAttemptResult { Outcome = PlaybackAttemptOutcome.Failed, Error = error };
        }
    }

    public partial class FmodManager
    {
        /// <summary>
        /// Raised after an active playback session has been torn down, outside <see cref="SyncLock"/>.
        /// </summary>
        /// <remarks>
        /// The analyzer uses this to stop its readers and clear its stale channel/sound wrappers. It is raised from
        /// every teardown path (user stop, natural completion, superseded playback, failure and shutdown) after the
        /// generation check, including a stop with no session; handlers must be idempotent. A handler must not block
        /// the caller: marshal to the UI thread.
        /// </remarks>
        public event EventHandler PlaybackStopped;

        #region 7. Playback Control

        #region Playback Selection Entry
        /// <summary>
        /// Asynchronously starts playback for the selected audio or event node.
        /// </summary>
        /// <remarks>
        /// Processing steps:
        ///  1) Cancel existing playback tasks and stop current audio to ensure a clean state.
        ///  2) Identify the selection type (Direct Audio or FMOD Event).
        ///  3) For audio, determine the optimal loading method (Cache > Streaming > In-Memory Fallback).
        ///  4) Load the sound data using the chosen method.
        ///  5) Configure the playback channel (volume, loop) and start the sound.
        ///  6) For events, create and start the event instance.
        ///  7) Update the active session state to reflect the new playback.
        /// The returned task is the body that <see cref="Dispose"/> drains before it releases the FMOD systems. The
        /// body's reservation is counted in <c>_activePlaybackBodies</c> under <see cref="SyncLock"/> before it
        /// starts, and the wrapper below releases that count in a <c>finally</c>, so the drain covers every native
        /// call the body can make.
        /// </remarks>
        /// <param name="selection">The <see cref="NodeData"/> to play. Must not be null.</param>
        /// <param name="volume">The initial volume for playback, clamped between 0.0 and 1.0.</param>
        /// <param name="isLooping">Indicates whether the sound should loop continuously.</param>
        /// <param name="onPlaybackStart">A callback action to execute when playback successfully starts. Can be null.</param>
        /// <exception cref="InvalidOperationException">The manager was not initialized, so there is no engine to play on.</exception>
        public Task<PlaybackAttemptResult> PlaySelectionAsync(NodeData selection, float volume, bool isLooping, Action<FMOD.System, FMOD.Channel, FMOD.Sound> onPlaybackStart)
        {
            if (selection == null)
            {
                return Task.FromResult(PlaybackAttemptResult.Nothing);
            }

            // Failing fast here keeps the "no engine" case where the caller can report it: without a system every
            // Core call below would fail at an unrelated place with an "ERR_INVALID_HANDLE" nobody can act on.
            if (!IsInitialized)
            {
                throw new InvalidOperationException("FMOD is not initialized; playback is unavailable.");
            }

            // The count and this attempt's token are taken under the same lock, so a shutdown either sees this attempt
            // in the count - and waits for it - or sets _disposed first, in which case the reservation below is
            // refused and no body is started at all. This is what makes Dispose's wait cover every native call the
            // body can make, including one made before the returned task is even observed.
            lock (SyncLock)
            {
                if (_disposed)
                {
                    return Task.FromResult(PlaybackAttemptResult.Nothing);
                }

                _activePlaybackBodies++;
                _playbackDrained.Reset();
            }

            float clampedVolume = Math.Max(0.0f, Math.Min(1.0f, volume));
            return AwaitPlaybackBodyAsync(RunPlaybackBodyAsync(selection, clampedVolume, isLooping, onPlaybackStart));
        }

        #endregion
        #region Playback Body Drain Gate
        /// <summary>
        /// Awaits one playback body and releases its reservation in the drain count.
        /// </summary>
        /// <param name="body">The body returned by <see cref="RunPlaybackBodyAsync"/>.</param>
        /// <returns>The task the caller of <see cref="PlaySelectionAsync"/> awaits.</returns>
        /// <remarks>
        /// The reservation is released in a <c>finally</c>, so a body that throws, is cancelled or returns early still
        /// lets <see cref="Dispose"/> proceed. The continuation runs on the pool (<c>ConfigureAwait(false)</c>), which
        /// is what keeps a shutdown waiting on the UI thread from being blocked by the body's own continuations.
        /// </remarks>
        private async Task<PlaybackAttemptResult> AwaitPlaybackBodyAsync(Task<PlaybackAttemptResult> body)
        {
            try
            {
                return await body.ConfigureAwait(false);
            }
            finally
            {
                lock (SyncLock)
                {
                    if (_activePlaybackBodies > 0)
                    {
                        _activePlaybackBodies--;
                    }

                    if (_activePlaybackBodies == 0)
                    {
                        _playbackDrained.Set();
                    }
                }
            }
        }

        #endregion
        #region Playback Attempt Body
        /// <summary>
        /// Runs the load/start sequence of one playback attempt.
        /// </summary>
        /// <param name="selection">The <see cref="NodeData"/> to play. Never null.</param>
        /// <param name="volume">The initial volume for playback.</param>
        /// <param name="isLooping">Indicates whether the sound should loop continuously.</param>
        /// <param name="onPlaybackStart">A callback action to execute when playback successfully starts. Can be null.</param>
        /// <returns>A task that completes once the attempt installed its session, was superseded, or failed.</returns>
        private async Task<PlaybackAttemptResult> RunPlaybackBodyAsync(NodeData selection, float volume, bool isLooping, Action<FMOD.System, FMOD.Channel, FMOD.Sound> onPlaybackStart)
        {
            PlaybackAttemptOutcome outcome = PlaybackAttemptOutcome.NothingToPlay;

            // Whether this attempt has a previous native stream that still has to be released. A first play has
            // none, so waiting for one before it is pure latency in front of the very first sound.
            bool hadSessionToRelease;
            lock (SyncLock)
            {
                hadSessionToRelease = _currentSession != null;
            }

            // Step 1: Cancel any existing playback tasks and stop current audio.
            // Stop() cancels the previous attempt's token, so work already in flight observes the stop
            // request and can no longer publish a session, and disposes the previous session under SyncLock.
            Stop();

            // Begin a new playback attempt. The token is created only after Stop() so Stop cannot cancel
            // the work this call is about to start, and the generation gives this attempt an identity that
            // both the commit step and Stop use to tell it apart from a newer attempt.
            CancellationTokenSource cts = new CancellationTokenSource();
            long generation;
            CancellationTokenSource previousCts;
            lock (SyncLock)
            {
                // The previous attempt's source is already cancelled by Stop(), so replacing it here needs a
                // dispose; without it every played sound left a timer-backed source to finalization only.
                previousCts = _playCts;
                _playCts = cts;
                generation = Interlocked.Increment(ref _playGeneration);
            }

            // Disposed outside the lock: a source must never be disposed while another thread may still cancel it.
            if (previousCts != null && !ReferenceEquals(previousCts, cts))
            {
                try
                {
                    previousCts.Dispose();
                }
                catch (ObjectDisposedException)
                {
                    // Already disposed by a concurrent Dispose/Stop; nothing is left to release.
                }
            }

            CancellationToken token = cts.Token;

            // Give FMOD a moment to finish releasing the stream the Stop above just tore down. Opening the next
            // sub-sound of the same container immediately afterwards failed with ERR_NOTREADY, which left the
            // selection silent until the user stopped and started again; the wait is not about the new handle's open
            // state - WaitForSoundReady covers that - but about the previous stream's asynchronous release, which the
            // open state of a different handle cannot report. The 3.3.1 upstream code had exactly this wait.
            //
            // The wait only applies when there was a previous session: with nothing to release it was a flat delay
            // in front of the very first sound of a selection, which is what made the first item feel late.
            if (hadSessionToRelease)
            {
                try
                {
                    await Task.Delay(PlaybackResetDelayMs, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return PlaybackAttemptResult.Nothing;
                }
            }

            PlaybackSession newSession = null;

            try
            {
                // Step 2: Identify whether the selection is a direct Audio file or an FMOD Event.
                if (selection is AudioDataNode audioNode)
                {
                    newSession = new PlaybackSession();
                    AudioInfo info = audioNode.CachedAudio;
                    newSession.TotalLengthMs = info.LengthMs;
                    newSession.SourceInfo = info;

                    // Execute the sound loading and playback on a background thread.
                    await Task.Run(() =>
                    {
                        if (token.IsCancellationRequested || _disposed)
                        {
                            return;
                        }

                        // The format decision and the managed decoding read the file and can take seconds. They run
                        // outside the lock on purpose: the UI thread's 33 ms timer takes the same lock to refresh the
                        // playback state, so holding it here is what froze the window while a sample was prepared.
                        bool useInMemoryFallback = Utilities.RequiresInMemoryDecoding(info);

                        // FMOD's fileoffset field is 32-bit, so containers beyond 4 GiB wrap and cannot be streamed from disk.
                        // Route containers beyond 4 GiB to in-memory decoding.
                        if (!useInMemoryFallback && (info.FileOffset < 0 || info.FileOffset > uint.MaxValue))
                        {
                            System.Diagnostics.Debug.WriteLine($"Sub-sound '{info.Name}' sits beyond 4 GB (offset 0x{info.FileOffset:X}); routing to in-memory decode.");
                            useInMemoryFallback = true;
                        }

                        bool isStandaloneWav = false;
                        RESULT res = RESULT.ERR_FORMAT;

                        // Step 4: Load the sound data using the determined method. The cached container is pinned
                        // inside the same lock that looks it up, so the pin is held from the lookup until the session
                        // that borrows it is disposed - a load that clears the cache in between retires the entry
                        // instead of freeing the stream this attempt is about to play.
                        if (!useInMemoryFallback)
                        {
                            // The file identity the cache key is made of is read before the lock: it is the only
                            // filesystem access a cache lookup performs, so keeping it out of the critical section
                            // stops a slow or network path from blocking the UI tick and every other FMOD caller.
                            ReadContainerFileIdentity(info.SourcePath, out long fileLength, out long fileWriteTicks);

                            lock (SyncLock)
                            {
                                if (_disposed)
                                {
                                    return;
                                }

                                if (TryPinCachedContainer(info.SourcePath, info.FileOffset, fileLength, fileWriteTicks, out Sound cachedSound, out CachedContainer pinnedContainer))
                                {
                                    newSession.LoadedSound = cachedSound;
                                    newSession.OwnsSoundAsset = false;
                                    newSession.ReleaseBorrowedContainer = () => UnpinCachedContainer(pinnedContainer);
                                    res = RESULT.OK;
                                }
                                else
                                {
                                    CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO
                                    {
                                        cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                                        fileoffset = (uint)info.FileOffset
                                    };

                                    // Same rule as the parser's cached container: sub-sound 0 of a stream opened with
                                    // MODE.OPENONLY plays as digital silence (measured), so the handle this session
                                    // plays from is an ordinary stream. The open state is still inspected below.
                                    res = _coreSystem.createSound(
                                        info.SourcePath,
                                        MODE.CREATESTREAM | MODE.IGNORETAGS,
                                        ref ex,
                                        out Sound createdSound);
                                    newSession.LoadedSound = createdSound;
                                    newSession.OwnsSoundAsset = true;
                                }
                            }
                        }

                        // For legacy or problematic formats, decode to an in-memory WAV buffer as a fallback.
                        if ((res != RESULT.OK || useInMemoryFallback) && !token.IsCancellationRequested && !_disposed)
                        {
                            byte[] wavData = Utilities.GetDecodedWavBytes(_coreSystem, SyncLock, info);
                            if (wavData != null && wavData.Length > 0 && !token.IsCancellationRequested && !_disposed)
                            {
                                lock (SyncLock)
                                {
                                    if (_disposed)
                                    {
                                        return;
                                    }

                                    CREATESOUNDEXINFO memEx = new CREATESOUNDEXINFO
                                    {
                                        cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                                        length = (uint)wavData.Length
                                    };

                                    res = _coreSystem.createSound(
                                        wavData,
                                        MODE.OPENMEMORY | MODE.CREATESAMPLE | MODE.IGNORETAGS,
                                        ref memEx,
                                        out Sound memorySound);
                                    newSession.LoadedSound = memorySound;

                                    if (res == RESULT.OK)
                                    {
                                        newSession.LoadedSound.getLength(out uint newLen, TIMEUNIT.MS);
                                        newSession.TotalLengthMs = newLen;
                                        newSession.OwnsSoundAsset = true;
                                        isStandaloneWav = true;
                                    }
                                }
                            }
                        }

                        // A freshly opened stream is not playable yet, and handing it to playSound anyway is what
                        // produced "ERR_NOTREADY" when sounds were switched quickly. The sound's own open state says
                        // when it is ready, so this waits for it instead of sleeping for a fixed guess.
                        if (!WaitForSoundReady(newSession.LoadedSound, token))
                        {
                            throw new InvalidOperationException("FMOD reported an error while opening the sound.");
                        }

                        // Step 5: Configure the channel and start playback if the sound was loaded successfully.
                        if (!token.IsCancellationRequested && !_disposed && res == RESULT.OK && newSession.LoadedSound.hasHandle())
                        {
                            Sound soundToPlay = newSession.LoadedSound;

                            lock (SyncLock)
                            {
                                // Re-checked under the lock and immediately before the native calls below: a
                                // shutdown that ran while this body was decoding has released both systems by now,
                                // and getSubSound/playSound on a released system is an access violation with no
                                // managed stack to explain it.
                                if (_disposed)
                                {
                                    return;
                                }

                                newSession.LoadedSound.getNumSubSounds(out int numSub);

                                if (!isStandaloneWav && numSub > 0 && info.Index < numSub)
                                {
                                    Utilities.CheckFmodResult(newSession.LoadedSound.getSubSound(info.Index, out soundToPlay));
                                }

                                newSession.PlayableSound = soundToPlay;
                                Utilities.CheckFmodResult(_coreSystem.playSound(
                                    soundToPlay, new ChannelGroup(IntPtr.Zero), false, out newSession.Channel));

                                if (newSession.Channel.hasHandle())
                                {
                                    newSession.Channel.setVolume(volume);
                                    newSession.Channel.setPan(0.0f);
                                    ApplyLoopMode(newSession.Channel, newSession.SourceInfo, isLooping);
                                }
                            }

                            // Callback moved to Step 7 to prevent Use-After-Free during rapid track switching.
                        }
                    }, token).ConfigureAwait(false);
                }
                // Step 6: Initialize and start the Event Instance if the selection is an event.
                else if (selection is EventNode eventNode)
                {
                    newSession = new PlaybackSession(isEvent: true);

                    // An EventNode whose Studio object was never attached - an FSB-only container, or a bank the
                    // runtime rejected as an incompatible Studio version - yields an invalid handle. That is a
                    // "nothing to play" answer, not a playback error: the previous shape threw during the unbox,
                    // the catch below then called StopIfCurrent, and clicking such an event therefore stopped
                    // whatever was already playing. Step 1 calls Stop() before the selection is examined, so the
                    // previous playback is already torn down by this point; the only thing avoided here is
                    // publishing an empty session.
                    EventDescription evt = eventNode.EventObject;
                    if (evt.isValid())
                    {
                        // Serialize every event FMOD call with the rest of the engine through SyncLock.
                        // No await or user callback happens inside this lock.
                        lock (SyncLock)
                        {
                            if (!_disposed)
                            {
                                evt.getLength(out int len);
                                newSession.TotalLengthMs = (uint)len;
                                evt.createInstance(out newSession.EventInstance);
                                newSession.EventInstance.setVolume(volume);
                                newSession.EventInstance.start();
                            }
                        }
                    }
                }

                token.ThrowIfCancellationRequested();

                // Step 7: Update the active session state to reflect the new playback.
                if (newSession != null && newSession.IsValid())
                {
                    bool installed = false;
                    lock (SyncLock)
                    {
                        // Publish the session only while this attempt is still the current one. If Stop (or
                        // a newer Play) superseded this attempt while the load above ran, the freshly built
                        // session must be discarded so cancelled work can never resurrect playback. The disposed
                        // check covers a shutdown that ran while this attempt was decoding: the FMOD systems are
                        // gone by then, so publishing a session would leave it calling into freed handles.
                        if (!token.IsCancellationRequested && generation == _playGeneration && !_disposed)
                        {
                            _currentSession = newSession;
                            _isPlaying = true;
                            _currentTotalLengthMs = newSession.TotalLengthMs;
                            installed = true;
                            outcome = PlaybackAttemptOutcome.Started;
                        }
                    }

                    if (installed)
                    {
                        if (newSession.Channel.hasHandle())
                        {
                            // A throwing listener must not undo a playback that already started: the exception used to
                            // reach the catch below, which discarded this very session and reported a failed play.
                            try
                            {
                                onPlaybackStart?.Invoke(_coreSystem, newSession.Channel, newSession.PlayableSound);
                            }
                            catch (Exception ex)
                            {
                                System.Diagnostics.Debug.WriteLine(
                                    $"FmodManager: the playback-start listener failed (the session keeps playing): {ex.Message}");
                            }
                        }
                    }
                    else
                    {
                        DiscardSession(newSession);
                    }
                }
                else
                {
                    DiscardSession(newSession);
                }
            }
            catch (OperationCanceledException)
            {
                // A newer play, a stop, or shutdown superseded this attempt; that is not a playback error.
                DiscardSession(newSession);
                return PlaybackAttemptResult.Nothing;
            }
            catch (Exception ex)
            {
                DiscardSession(newSession);
                StopIfCurrent(generation);
                // The caller reports this instead of leaving a "Now Playing" line for a sound that never started.
                return PlaybackAttemptResult.Failure(ex.Message);
            }

            return outcome == PlaybackAttemptOutcome.Started
                ? PlaybackAttemptResult.Started
                : PlaybackAttemptResult.Nothing;
        }

        #endregion
        #region Session Cleanup & Readiness Helpers
        /// <summary>
        /// Releases a session that never became (or no longer is) the active one.
        /// </summary>
        /// <param name="session">The session to discard. Ignored when <c>null</c>.</param>
        /// <remarks>
        /// A session discarded after <see cref="Dispose"/> already set <c>_disposed</c> must not call into FMOD:
        /// its <c>stop</c> and <c>release</c> would run against a released system. It is abandoned instead, which
        /// only drops the wrapper handles.
        /// </remarks>
        private void DiscardSession(PlaybackSession session)
        {
            if (session == null)
            {
                return;
            }

            lock (SyncLock)
            {
                // A session that failed after it was committed is still the current one. Clear it before the
                // handles are released so the analyzer's liveness check cannot mistake a disposed session for a
                // live one while the failure path is still unwinding.
                if (ReferenceEquals(_currentSession, session))
                {
                    _currentSession = null;
                    _isPlaying = false;
                }

                if (_disposed)
                {
                    session.Abandon();
                    return;
                }

                session.Dispose();
            }
        }

        /// <summary>
        /// Waits, with a short bound, until FMOD reports a stream ready to be played.
        /// </summary>
        /// <param name="sound">The sound that was just opened.</param>
        /// <param name="token">The token of the playback attempt, so a superseded attempt stops waiting at once.</param>
        /// <remarks>
        /// Replaces the blind fixed delay that every selection used to pay: a cached container is already open and
        /// returns at once, while a stream that is genuinely still loading is waited for and not handed to
        /// <c>playSound</c> too early. Every read runs under <see cref="SyncLock"/>, and the sleep between two reads
        /// runs outside it so the UI tick is never blocked.
        /// </remarks>
        private bool WaitForSoundReady(Sound sound, CancellationToken token)
        {
            for (int waited = 0; waited <= PLAYBACK_READY_TIMEOUT_MS; waited += PLAYBACK_READY_POLL_STEP_MS)
            {
                if (token.IsCancellationRequested || _disposed || !sound.hasHandle())
                {
                    // The caller's own result/handle gate decides; this is not an open error.
                    return true;
                }

                OPENSTATE state;
                lock (SyncLock)
                {
                    if (_disposed || !sound.hasHandle())
                    {
                        return true;
                    }

                    // A refused query tells us nothing about readiness, so the caller's own result handling decides.
                    if (sound.getOpenState(out state, out uint percentBuffered, out bool starving, out bool diskBusy) != RESULT.OK)
                    {
                        return true;
                    }
                }

                // OPENSTATE.ERROR is a failed open, not a ready stream. Handing it to playSound is what made a
                // broken stream report "Now Playing" with no audio and no error.
                if (state == OPENSTATE.ERROR)
                {
                    return false;
                }

                if (state != OPENSTATE.LOADING && state != OPENSTATE.CONNECTING && state != OPENSTATE.BUFFERING)
                {
                    return true;
                }

                if (waited >= PLAYBACK_READY_TIMEOUT_MS)
                {
                    return true;
                }

                System.Threading.Thread.Sleep(PLAYBACK_READY_POLL_STEP_MS);
            }

            return true;
        }

        #endregion
        #region Stop Notification
        /// <summary>
        /// Notifies listeners that the active session was torn down. Runs outside <see cref="SyncLock"/>.
        /// </summary>
        private void RaisePlaybackStopped()
        {
            try
            {
                PlaybackStopped?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception)
            {
                // A listener failure must not change the playback state that was already torn down.
            }
        }

        #endregion
        #region Sound Liveness Check
        /// <summary>
        /// Creates a delegate that reports whether a captured sound handle still belongs to the current session.
        /// </summary>
        /// <param name="sound">The sound handle handed to the analyzer.</param>
        /// <param name="channel">The channel handle handed to the analyzer.</param>
        /// <returns>
        /// A thread-safe predicate, or a predicate that always returns <c>false</c> when no session is current.
        /// </returns>
        /// <remarks>
        /// The predicate takes <see cref="SyncLock"/> on every call, which is safe to do from a caller that already
        /// holds it (Monitor is re-entrant). It compares the session instance, the channel and the sound handle, so a
        /// released handle whose address was reused by FMOD - or a late attach notification that captured a newer
        /// session - is not mistaken for a live one. It touches no control and takes no other lock, so it may be
        /// called from a background renderer.
        /// </remarks>
        public Func<bool> CreateSoundLivenessCheck(FMOD.Sound sound, FMOD.Channel channel)
        {
            IntPtr handle = sound.handle;
            IntPtr channelHandle = channel.handle;
            PlaybackSession session;

            lock (SyncLock)
            {
                session = _currentSession;
            }

            return () =>
            {
                lock (SyncLock)
                {
                    return !_disposed
                        && session != null
                        && !session.IsReleased
                        && ReferenceEquals(_currentSession, session)
                        && session.PlayableSound.handle == handle
                        && session.Channel.handle == channelHandle;
                }
            };
        }

        #endregion
        #region Stop Teardown
        /// <summary>
        /// Stops any currently playing audio and releases the active session.
        /// </summary>
        /// <remarks>
        /// Ordering (chosen so Stop returns promptly and never has to wait for a load/decode):
        ///  1) the current playback token is cancelled WITHOUT taking <see cref="SyncLock"/>. Cancel runs
        ///     token callbacks inline on the calling thread, so cancelling while holding the lock risks a
        ///     deadlock if a callback ever needed the lock; cancelling first also means a Stop raised while a
        ///     background playback body holds the lock (for instance for the duration of a slow decode)
        ///     delivers the cancellation immediately, so that body bails at its next cancellation check
        ///     instead of completing and republishing a session;
        ///  2) <see cref="SyncLock"/> is then taken only, and briefly, to dispose the active session and reset
        ///     the state flags.
        /// The session is disposed only while its attempt is still the current generation, so a playback
        /// started after this Stop is never torn down. No await and no user callback runs while the lock is
        /// held here.
        /// </remarks>
        public void Stop()
        {
            // Snapshot this attempt's identity and cancel its token before touching SyncLock. The _playCts
            // reference read is atomic, and combined with the generation check below a stale snapshot is
            // harmless: a superseded attempt's session is disposed by the Stop of the attempt that superseded
            // it. A source is disposed in Dispose() or by the newer attempt that replaced it, so the guard below
            // covers the race where that dispose lands between the read and this call.
            CancellationTokenSource cts = _playCts;
            long observedGeneration = Interlocked.Read(ref _playGeneration);
            try
            {
                // A source replaced by a newer playback (and disposed there) is already cancelled, so cancelling it
                // again is unnecessary; the guard is for the race where that dispose lands between the read and this call.
                cts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The attempt finished and its source was released; there is nothing left to cancel.
            }

            bool toreDown = false;
            lock (SyncLock)
            {
                // Tear down only the session that belongs to the attempt observed above. If a newer attempt
                // started while this Stop waited for the lock, its session must survive.
                if (_playGeneration == observedGeneration)
                {
                    // Disposing the session stops the channel and frees the sound, and clears the handles, so the
                    // session - and its Channel/Sound wrappers handed out by CurrentChannel/CurrentSound - becomes
                    // invalid before this lock is released. A reader that validated the handle under this same lock
                    // can therefore never observe a handle this teardown just freed.
                    _currentSession?.Dispose();
                    _currentSession = null;
                    _isPlaying = false;
                    toreDown = true;
                }
            }

            // The trim runs outside the lock, but only for the attempt this Stop actually tore down. Doing it for a
            // superseded attempt would retire the entry a newer playback just pinned, and keeping it inside the lock
            // made every playback start wait for the eviction work of the previous one before it could begin.
            if (toreDown)
            {
                TrimContainerCache();
                RaisePlaybackStopped();
            }
        }

        /// <summary>
        /// Stops the active session only while the given playback attempt is still the current one.
        /// </summary>
        /// <param name="generation">The generation of the playback attempt that is failing.</param>
        /// <remarks>
        /// The failure path of one attempt must not tear down the session of another: <see cref="Stop"/> compares the
        /// generation it reads itself, which by then is the generation of a newer attempt, so a superseded attempt
        /// failing late disposed the session the user had just started. The identity of the caller's own attempt is
        /// therefore passed in, and the comparison is made inside <see cref="SyncLock"/> - the same lock the commit
        /// step publishes under - so the session a newer attempt installs either is not published yet (and this call
        /// sees the old generation and does nothing) or is published together with the new generation (and this call
        /// sees that new generation and again does nothing).
        /// The teardown itself is the one <see cref="Stop"/> performs. The attempt's own token is cancelled outside the
        /// lock for the same reason <see cref="Stop"/> cancels outside it: <c>Cancel</c> runs its callbacks inline, and
        /// no callback may run while <see cref="SyncLock"/> is held. That token is captured under the lock while this
        /// attempt is still current, so a newer attempt's source is never cancelled here; it can only be disposed by
        /// the attempt that replaced it in the meantime, which is what the caught exception covers.
        /// </remarks>
        private void StopIfCurrent(long generation)
        {
            CancellationTokenSource cts;
            bool toreDown = false;

            lock (SyncLock)
            {
                // A stale snapshot of the generation is exactly what must not tear anything down, so the check and
                // the teardown are one critical section.
                if (Interlocked.Read(ref _playGeneration) != generation)
                {
                    return;
                }

                cts = _playCts;

                // Same session teardown as Stop(): disposing stops the channel and frees the sound the session owns,
                // and clears the handles, so Channel/Sound wrappers handed out by CurrentChannel/CurrentSound are
                // invalid before this lock is released.
                _currentSession?.Dispose();
                _currentSession = null;
                _isPlaying = false;
                toreDown = true;
            }

            try
            {
                cts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // A newer attempt replaced this source and released it; there is nothing left to cancel.
            }

            // Trimmed outside the lock, exactly like Stop does, and only for the attempt this call tore down.
            if (toreDown)
            {
                TrimContainerCache();
                RaisePlaybackStopped();
            }
        }

        #endregion
        #region Pause Toggle
        /// <summary>
        /// Toggles the pause state of the currently playing audio.
        /// </summary>
        /// <remarks>
        /// The paused state is tracked on the session, because FMOD reports a paused channel as not playing; the
        /// finish test of <see cref="GetPlaybackStatus"/> relies on that flag to tell a pause from a completion.
        /// </remarks>
        /// <returns><c>true</c> if the pause state was successfully toggled; otherwise, <c>false</c> if no valid session is active.</returns>
        public bool TogglePause()
        {
            lock (SyncLock)
            {
                if (_currentSession == null || !_currentSession.IsValid())
                {
                    return false;
                }

                bool playing = false, paused = false;

                // Get the current playing and paused state for either a channel or an event.
                if (!_currentSession.IsEvent && _currentSession.Channel.hasHandle())
                {
                    _currentSession.Channel.isPlaying(out playing);
                    _currentSession.Channel.getPaused(out paused);

                    // A channel that ran to its end reports paused=true as well as playing=false, so the paused flag
                    // alone cannot tell a user pause from a completed item. Resuming the second one is a no-op that
                    // still reports success, which left the Play button doing nothing until Stop was pressed.
                    // A real pause keeps the position it was taken at; a finished channel is rewound to zero.
                    if (paused && !playing)
                    {
                        _currentSession.Channel.getPosition(out uint pausePos, TIMEUNIT.MS);
                        if (pausePos == 0 && _currentSession.TotalLengthMs > 0)
                        {
                            paused = false;
                        }
                    }
                }
                else if (_currentSession.IsEvent && _currentSession.EventInstance.isValid())
                {
                    _currentSession.EventInstance.getPlaybackState(out PLAYBACK_STATE s);

                    // SUSTAINING is an audible state (the event is sitting on a sustain point), so pausing must still
                    // pause it. Treating it as "not playing" made TogglePause report failure and the caller restart
                    // the event from the beginning.
                    playing = s == PLAYBACK_STATE.PLAYING
                        || s == PLAYBACK_STATE.SUSTAINING
                        || s == PLAYBACK_STATE.STARTING;
                    _currentSession.EventInstance.getPaused(out paused);
                }

                // Toggle the paused state from the flags read above. A paused channel reports "not playing", so the
                // resume branch has to be reachable from the paused flag alone and not from the playing flag.
                //
                // A channel that ran to its end reports paused=true and playing=false just like a user pause, but it is
                // rewound to position 0. The position check above therefore clears the paused flag for it, so its
                // toggle falls through to false below and the caller starts a fresh playback instead of resuming a
                // finished item.
                if (paused)
                {
                    // A paused session is alive by definition; nothing else can leave a channel paused.
                    if (_currentSession.Channel.hasHandle())
                    {
                        _currentSession.Channel.setPaused(false);
                    }
                    if (_currentSession.EventInstance.isValid())
                    {
                        _currentSession.EventInstance.setPaused(false);
                    }
                    _currentSession.IsPaused = false;
                    return true;
                }

                if (playing)
                {
                    if (_currentSession.Channel.hasHandle())
                    {
                        _currentSession.Channel.setPaused(true);
                    }
                    if (_currentSession.EventInstance.isValid())
                    {
                        _currentSession.EventInstance.setPaused(true);
                    }
                    _currentSession.IsPaused = true;
                    return true;
                }

                // Neither playing nor paused: the item finished, so there is nothing to toggle. Reporting success here
                // is what left the Play button inert; the caller restarts playback when this returns false.
                return false;
            }
        }

        #endregion
        #endregion
    }
}
