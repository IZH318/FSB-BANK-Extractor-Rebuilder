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
 *  - Last Update: 2026-11-13
 */

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FMOD; // Core API
using FMOD.Studio; // Studio API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FmodManager
    {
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
        /// </remarks>
        /// <param name="selection">The <see cref="NodeData"/> to play. Must not be null.</param>
        /// <param name="volume">The initial volume for playback, clamped between 0.0 and 1.0.</param>
        /// <param name="isLooping">Indicates whether the sound should loop continuously.</param>
        /// <param name="onPlaybackStart">A callback action to execute when playback successfully starts. Can be null.</param>
        public async Task PlaySelectionAsync(NodeData selection, float volume, bool isLooping, Action<FMOD.System, FMOD.Channel, FMOD.Sound> onPlaybackStart)
        {
            if (selection == null)
            {
                return;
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

            // Add a small delay to allow FMOD streams to fully release their resources.
            // This prevents "ERR_NOTREADY" when switching between sub-sounds of the same container rapidly.
            try
            {
                await Task.Delay(PLAYBACK_RESET_DELAY_MS, token);
            }
            catch (OperationCanceledException)
            {
                return;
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
                        if (token.IsCancellationRequested)
                        {
                            return;
                        }

                        // The format decision and the managed decoding read the file and can take seconds. They run
                        // outside the lock on purpose: the UI thread's 33 ms timer takes the same lock to refresh the
                        // playback state, so holding it here is what froze the window while a sample was prepared.
                        bool useInMemoryFallback = Utilities.RequiresInMemoryDecoding(info);
                        bool isStandaloneWav = false;
                        RESULT res = RESULT.ERR_FORMAT;

                        // Step 4: Load the sound data using the determined method. The cached container is looked up
                        // under SyncLock, but it is used again under a later lock, so a load or shutdown can release it in between.
                        if (!useInMemoryFallback)
                        {
                            lock (SyncLock)
                            {
                                if (TryGetCachedContainer(info.SourcePath, info.FileOffset, out Sound cachedSound))
                                {
                                    newSession.LoadedSound = cachedSound;
                                    newSession.OwnsSoundAsset = false;
                                    res = RESULT.OK;
                                }
                                else
                                {
                                    CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO
                                    {
                                        cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                                        fileoffset = (uint)info.FileOffset
                                    };

                                    res = _coreSystem.createSound(
                                        info.SourcePath,
                                        MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS,
                                        ref ex,
                                        out Sound createdSound);
                                    newSession.LoadedSound = createdSound;
                                    newSession.OwnsSoundAsset = true;
                                }
                            }
                        }

                        // For legacy or problematic formats, decode to an in-memory WAV buffer as a fallback.
                        if ((res != RESULT.OK || useInMemoryFallback) && !token.IsCancellationRequested)
                        {
                            byte[] wavData = Utilities.GetDecodedWavBytes(_coreSystem, SyncLock, info);
                            if (wavData != null && wavData.Length > 0 && !token.IsCancellationRequested)
                            {
                                lock (SyncLock)
                                {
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

                        // Step 5: Configure the channel and start playback if the sound was loaded successfully.
                        if (!token.IsCancellationRequested && res == RESULT.OK && newSession.LoadedSound.hasHandle())
                        {
                            Sound soundToPlay = newSession.LoadedSound;

                            lock (SyncLock)
                            {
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
                                    newSession.Channel.setMode(isLooping ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
                                }
                            }

                            // Raised outside the lock: the callback may touch UI code.
                            if (newSession.Channel.hasHandle())
                            {
                                onPlaybackStart?.Invoke(_coreSystem, newSession.Channel, newSession.PlayableSound);
                            }
                        }
                    }, token);
                }
                // Step 6: Initialize and start the Event Instance if the selection is an event.
                else if (selection is EventNode eventNode)
                {
                    newSession = new PlaybackSession(isEvent: true);
                    EventDescription evt = eventNode.EventObject;
                    if (evt.isValid())
                    {
                        // Serialize every event FMOD call with the rest of the engine through SyncLock.
                        // No await or user callback happens inside this lock.
                        lock (SyncLock)
                        {
                            evt.getLength(out int len);
                            newSession.TotalLengthMs = (uint)len;
                            evt.createInstance(out newSession.EventInstance);
                            newSession.EventInstance.setVolume(volume);
                            newSession.EventInstance.start();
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
                        }
                    }

                    if (!installed)
                    {
                        newSession.Dispose();
                    }
                }
                else
                {
                    newSession?.Dispose();
                }
            }
            catch (OperationCanceledException)
            {
                newSession?.Dispose();
            }
            catch (Exception)
            {
                newSession?.Dispose();
                Stop();
                // We do not re-throw here to avoid crashing the application on a playback error.
                // Errors are handled by stopping playback and resetting state.
            }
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
            // it. A source is disposed in Dispose() or by the newer attempt that replaced it, and Stop catches the
            // ObjectDisposedException that a racing dispose can produce.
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

            lock (SyncLock)
            {
                // Tear down only the session that belongs to the attempt observed above. If a newer attempt
                // started while this Stop waited for the lock, its session must survive.
                if (_playGeneration == observedGeneration)
                {
                    _currentSession?.Dispose();
                    _currentSession = null;
                    _isPlaying = false;
                }
            }
        }

        #endregion
        #region Pause Toggle
        /// <summary>
        /// Toggles the pause state of the currently playing audio.
        /// </summary>
        /// <returns><c>true</c> if the pause state was successfully toggled; otherwise, <c>false</c> if no valid session is active.</returns>
        public bool TogglePause()
        {
            lock (SyncLock)
            {
                if (_currentSession == null)
                {
                    return false;
                }

                bool playing = false, paused = false;

                // Get the current playing and paused state for either a channel or an event.
                if (!_currentSession.IsEvent && _currentSession.Channel.hasHandle())
                {
                    _currentSession.Channel.isPlaying(out playing);
                    _currentSession.Channel.getPaused(out paused);
                }
                else if (_currentSession.IsEvent && _currentSession.EventInstance.isValid())
                {
                    _currentSession.EventInstance.getPlaybackState(out PLAYBACK_STATE s);
                    playing = (s == PLAYBACK_STATE.PLAYING);
                    _currentSession.EventInstance.getPaused(out paused);
                }

                // Toggle the paused state based on the current state.
                if (playing && !paused)
                {
                    if (_currentSession.Channel.hasHandle())
                    {
                        _currentSession.Channel.setPaused(true);
                    }
                    if (_currentSession.EventInstance.isValid())
                    {
                        _currentSession.EventInstance.setPaused(true);
                    }
                    return true;
                }
                else if (paused)
                {
                    if (_currentSession.Channel.hasHandle())
                    {
                        _currentSession.Channel.setPaused(false);
                    }
                    if (_currentSession.EventInstance.isValid())
                    {
                        _currentSession.EventInstance.setPaused(false);
                    }
                    return true;
                }

                return false;
            }
        }

        #endregion
        #endregion
    }
}