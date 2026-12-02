/**
 * @file FmodManager.State.cs
 * @brief Partial of the FmodManager facade: playback state queries and configuration.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>FmodManager</c> class (the FMOD engine facade).
 * It holds the playback state readers (position, total length) and the runtime
 * configuration setters (volume, looping, position, total length for the UI).
 * The code is a verbatim move from the former single-file FmodManager.cs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core/Studio API
 *  - Last Update: 2026-12-03
 */

using FMOD; // Core API
using FMOD.Studio; // Studio API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FmodManager
    {
        #region 8. Playback State & Configuration

        /// <summary>
        /// Gets the current playback status, including position and total length.
        /// </summary>
        /// <returns>A tuple containing the playing state (<c>IsPlaying</c>), current position in milliseconds (<c>CurrentPosition</c>), and total length in milliseconds (<c>TotalLength</c>).</returns>
        /// <remarks>
        /// Both the reported length and the finish test are derived exclusively from the session that is
        /// actually playing (<see cref="PlaybackSession.TotalLengthMs"/>). The mutable
        /// <c>_currentTotalLengthMs</c> field - which <see cref="SetCurrentTotalLength"/> keeps in sync with the
        /// node the user last selected - is deliberately never consulted here, so selecting another tree item
        /// while playback runs can no longer report a shorter total, can no longer be mistaken for "finished",
        /// and can never cause <see cref="Stop"/> to tear the running playback down.
        /// </remarks>
        public (bool IsPlaying, uint CurrentPosition, uint TotalLength) GetPlaybackStatus()
        {
            uint finishedLengthMs = 0;
            bool finishedWhileHeld = false;

            lock (SyncLock)
            {
                // Nothing is playing (never started, or Stop/the session teardown already ran): report a
                // neutral status. The length is 0 on purpose - the selection length owned by the details view
                // must not survive a stop as a bogus total, and no session means there is no length to report.
                if (_currentSession == null || !_currentSession.IsValid())
                {
                    _isPlaying = false;
                    // Clear the display length together with the dead session so a stop leaves no stale total
                    // behind; the details view re-publishes the length of whatever node is selected next.
                    _currentTotalLengthMs = 0;
                    return (false, 0, 0);
                }

                bool playing = false;
                uint currentPos = 0;

                // The length that governs the finish test and the reported total is the playing session's own
                // length, snapshotted once so every measurement in this call sees the same value.
                uint sessionLengthMs = _currentSession.TotalLengthMs;

                // Retrieve position and state from either the channel or event instance.
                if (!_currentSession.IsEvent && _currentSession.Channel.hasHandle())
                {
                    _currentSession.Channel.isPlaying(out playing);

                    // FMOD returns false from Channel::isPlaying for a PAUSED channel, which TogglePause produces
                    // deliberately. Without this read a paused sound looks exactly like a completed one and the
                    // finish test below would tear the session down, losing the position the user paused at.
                    bool paused = false;
                    _currentSession.Channel.getPaused(out paused);
                    _currentSession.IsPaused = paused;

                    if (playing)
                    {
                        _currentSession.Channel.getPosition(out currentPos, TIMEUNIT.MS);

                        // Manually check if a non-looping sound has finished playback.
                        // FMOD sometimes reports 'isPlaying' as true for a short time after completion.
                        _currentSession.Channel.getMode(out MODE mode);
                        bool isOneShot = (mode & MODE.LOOP_NORMAL) == 0;
                        bool hasDuration = sessionLengthMs > 0;
                        bool isFinished = currentPos >= sessionLengthMs;
                        if (isOneShot && hasDuration && isFinished)
                        {
                            playing = false;
                        }
                    }
                    else if (paused)
                    {
                        // A paused channel still has a position worth reporting; leaving it at 0 would rewind the
                        // seek bar on every tick while the user has the playback paused.
                        _currentSession.Channel.getPosition(out currentPos, TIMEUNIT.MS);
                    }
                    else
                    {
                        _currentSession.Channel.getPosition(out currentPos, TIMEUNIT.MS);
                    }
                }
                else if (_currentSession.IsEvent && _currentSession.EventInstance.isValid())
                {
                    _currentSession.EventInstance.getPlaybackState(out PLAYBACK_STATE state);
                    _currentSession.EventInstance.getPaused(out bool eventPaused);
                    _currentSession.IsPaused = eventPaused;

                    // SUSTAINING is an audible state: the event is sitting on a sustain point and will resume when the
                    // parameter moves. Treating it as "finished" made the next tick tear the session down with Stop()
                    // in the middle of the sound, so it is counted as playing here as well as in TogglePause.
                    playing = state == PLAYBACK_STATE.PLAYING
                        || state == PLAYBACK_STATE.STARTING
                        || state == PLAYBACK_STATE.SUSTAINING;
                    if (playing || eventPaused)
                    {
                        _currentSession.EventInstance.getTimelinePosition(out int pos);
                        currentPos = (uint)pos;
                    }
                }

                // A paused session is not a finished one: FMOD answers "not playing" for a paused channel and for a
                // completed one alike, and a channel that ran to its end reports paused=true as well - so the paused
                // flag does not actually separate the two. This code trusts the paused flag anyway, so a completed
                // channel that FMOD still reports as paused is treated as a live paused session: the session stays
                // alive - and keeps the position it was paused at - while the reported playing flag goes false, so
                // the transport button offers "resume" instead of "pause". Keeping isPlaying true here also keeps
                // the finish test working once the user resumes and the sound then runs to its end.
                bool pausedSession = _currentSession.IsPaused;
                bool sessionAlive = playing || pausedSession;

                // If FMOD reports not playing while our state is playing, the session has finished.
                if (_isPlaying && !sessionAlive)
                {
                    _isPlaying = false;
                    _currentTotalLengthMs = 0;
                    finishedWhileHeld = true;
                    finishedLengthMs = sessionLengthMs;
                }
                else
                {
                    _isPlaying = sessionAlive;
                    return (playing && !pausedSession, currentPos, sessionLengthMs);
                }
            }

            // The teardown is deferred until the lock is released on purpose: Stop() cancels the playback token, and
            // a cancellation runs its callbacks inline, which is exactly the call its own remarks say must not happen
            // while SyncLock is held. The caller still receives the session it just observed finishing.
            if (finishedWhileHeld)
            {
                Stop();
            }
            return (false, 0, finishedLengthMs);
        }

        /// <summary>
        /// Sets the volume for the current playback session.
        /// </summary>
        /// <param name="volume">The new volume level, where 0.0 is silent and 1.0 is full. The value is handed to the engine as given.</param>
        public void SetVolume(float volume)
        {
            lock (SyncLock)
            {
                if (_currentSession == null)
                {
                    return;
                }
                if (_currentSession.Channel.hasHandle())
                {
                    _currentSession.Channel.setVolume(volume);
                }
                if (_currentSession.EventInstance.isValid())
                {
                    _currentSession.EventInstance.setVolume(volume);
                }
            }
        }

        /// <summary>
        /// Sets the looping mode for the current playback session.
        /// </summary>
        /// <param name="isLooping">A value indicating whether to enable (<c>true</c>) or disable (<c>false</c>) looping.</param>
        public void SetLooping(bool isLooping)
        {
            lock (SyncLock)
            {
                if (_currentSession != null && _currentSession.Channel.hasHandle())
                {
                    ApplyLoopMode(_currentSession.Channel, _currentSession.SourceInfo, isLooping);
                }
            }
        }

        /// <summary>
        /// Applies a looping change to a channel while preserving every unrelated mode flag.
        /// </summary>
        /// <param name="channel">The channel whose mode is changed. Must hold a valid handle.</param>
        /// <param name="info">The metadata of the item being played, used for its authored loop points. May be <c>null</c>.</param>
        /// <param name="isLooping">A value indicating whether looping should be enabled.</param>
        /// <remarks>
        /// <c>Channel::setMode</c> replaces the whole mode word, so writing just LOOP_NORMAL/LOOP_OFF silently
        /// dropped every other flag the channel had (<c>_2D</c>, <c>IGNORETAGS</c>, the 3D rolloff settings...).
        /// The current mode is read first and only the loop bits are masked, which keeps the rest as it was.
        /// With looping enabled, the authored loop region is applied through <c>setLoopPoints</c>: without it FMOD
        /// replays the entire item instead of the region the file declares. Metadata without a usable region (no
        /// loop, or an end that does not follow its start) keeps the full-item behaviour instead of failing.
        /// </remarks>
        private static void ApplyLoopMode(Channel channel, AudioInfo? info, bool isLooping)
        {
            if (!channel.hasHandle())
            {
                return;
            }

            MODE loopBits = MODE.LOOP_OFF | MODE.LOOP_NORMAL | MODE.LOOP_BIDI;
            MODE currentMode;
            if (channel.getMode(out currentMode) != RESULT.OK)
            {
                // Without the current word there is nothing to preserve, so only the loop flag is written.
                currentMode = MODE.LOOP_OFF;
            }

            MODE newMode = (currentMode & ~loopBits) | (isLooping ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
            channel.setMode(newMode);

            if (!isLooping || info == null)
            {
                return;
            }

            uint loopStartMs = info.Value.LoopStart;
            uint loopEndMs = info.Value.LoopEnd;

            // A file without an authored loop reports 0/0. Seeking to it would loop a zero-length region, so the
            // whole item keeps looping instead - the behaviour before loop points were applied at all.
            if (loopEndMs <= loopStartMs)
            {
                return;
            }

            channel.setLoopPoints(loopStartMs, TIMEUNIT.MS, loopEndMs, TIMEUNIT.MS);
        }

        /// <summary>
        /// Sets the playback position for the current session.
        /// </summary>
        /// <param name="positionMs">The new position in milliseconds. Values past the end of the session are clamped to its total length.</param>
        /// <remarks>
        /// The seek is validated against the <em>session's</em> length, not against the display length of the node the
        /// user last selected: those two differ as soon as another tree item is selected while playback runs, and the
        /// old gate could then reject a perfectly valid seek - or wave through one past the end of the sound. Only a
        /// session that reports no length of its own (an event whose length was not available) falls back to the
        /// display length, which is still better than accepting any value unchecked.
        /// </remarks>
        public void SetPosition(uint positionMs)
        {
            lock (SyncLock)
            {
                if (_currentSession == null || !_currentSession.IsValid())
                {
                    return;
                }

                uint sessionLengthMs = _currentSession.TotalLengthMs;
                if (sessionLengthMs == 0)
                {
                    sessionLengthMs = _currentTotalLengthMs;
                }

                // A session of unknown length cannot be clamped, so the position is taken as given; a known length
                // bounds it, and the last millisecond is kept reachable so seeking to the end stays possible.
                uint targetMs = positionMs;
                if (sessionLengthMs > 0 && targetMs > sessionLengthMs)
                {
                    targetMs = sessionLengthMs;
                }

                if (_currentSession.Channel.hasHandle())
                {
                    _currentSession.Channel.setPosition(targetMs, TIMEUNIT.MS);
                }
                else if (_currentSession.EventInstance.isValid())
                {
                    // setTimelinePosition takes an int; an unclamped uint above int.MaxValue used to wrap negative and
                    // be rejected by FMOD. A session of unknown length can still be given any position, so the value
                    // is saturated instead of wrapped.
                    int timelineMs = targetMs > int.MaxValue ? int.MaxValue : (int)targetMs;
                    _currentSession.EventInstance.setTimelinePosition(timelineMs);
                }
            }
        }

        /// <summary>
        /// Sets the total length of the item the user last selected in the UI, used primarily for UI display.
        /// </summary>
        /// <param name="length">The total length in milliseconds.</param>
        /// <remarks>
        /// Display-only: this value describes the node the user last selected and is deliberately not consulted
        /// by the finish test of <see cref="GetPlaybackStatus"/>, which measures the playing session against its
        /// own <c>TotalLengthMs</c>. Calling this method while playback runs therefore changes nothing about that
        /// playback - in particular it can never be read as "the playing sound is already longer than its total",
        /// which used to end the playback when a shorter item was selected.
        /// Written under <see cref="SyncLock"/> so it is serialized with the readers of
        /// <c>_currentTotalLengthMs</c> and with the commit step of <see cref="PlaySelectionAsync"/>.
        /// </remarks>
        public void SetCurrentTotalLength(uint length)
        {
            lock (SyncLock)
            {
                _currentTotalLengthMs = length;
            }
        }

        #endregion
    }
}
