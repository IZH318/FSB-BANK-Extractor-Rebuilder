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
 *  - Last Update: 2026-11-13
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
                }
                else if (_currentSession.IsEvent && _currentSession.EventInstance.isValid())
                {
                    _currentSession.EventInstance.getPlaybackState(out PLAYBACK_STATE state);
                    playing = (state == PLAYBACK_STATE.PLAYING || state == PLAYBACK_STATE.STARTING);
                    if (playing)
                    {
                        _currentSession.EventInstance.getTimelinePosition(out int pos);
                        currentPos = (uint)pos;
                    }
                }

                // If FMOD reports not playing while our state is playing, this treats the session as finished; a paused channel also reports not playing, so the branch cannot tell a pause from completion.
                if (_isPlaying && !playing)
                {
                    _isPlaying = false;
                    _currentTotalLengthMs = 0;
                    finishedWhileHeld = true;
                    finishedLengthMs = sessionLengthMs;
                }
                else
                {
                    _isPlaying = playing;
                    return (_isPlaying, currentPos, sessionLengthMs);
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
                    _currentSession.Channel.setMode(isLooping ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
                }
            }
        }

        /// <summary>
        /// Sets the playback position for the current session.
        /// </summary>
        /// <param name="positionMs">The new position in milliseconds. The value is not range-checked; it is passed to the engine as given when a session with a non-zero total length is active.</param>
        public void SetPosition(uint positionMs)
        {
            lock (SyncLock)
            {
                if (_currentTotalLengthMs > 0 && _currentSession != null)
                {
                    if (_currentSession.Channel.hasHandle())
                    {
                        _currentSession.Channel.setPosition(positionMs, TIMEUNIT.MS);
                    }
                    else if (_currentSession.EventInstance.isValid())
                    {
                        _currentSession.EventInstance.setTimelinePosition((int)positionMs);
                    }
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
        /// <c>_currentTotalLengthMs</c> (<see cref="SetPosition"/>) and with
        /// the commit step of <see cref="PlaySelectionAsync"/>.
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