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
 *  - Last Update: 2026-11-06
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
        public (bool IsPlaying, uint CurrentPosition, uint TotalLength) GetPlaybackStatus()
        {
            lock (SyncLock)
            {
                // If there's no active session, report a non-playing status and keep the last total length.
                if (_currentSession == null || !_currentSession.IsValid())
                {
                    _isPlaying = false;
                    return (false, 0, _currentTotalLengthMs);
                }

                bool playing = false;
                uint currentPos = 0;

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
                        bool hasDuration = _currentTotalLengthMs > 0;
                        bool isFinished = currentPos >= _currentTotalLengthMs;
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

                // If FMOD reports not playing but our state is playing, update and clean up.
                if (_isPlaying && !playing)
                {
                    Stop();
                }
                else
                {
                    _isPlaying = playing;
                }

                return (_isPlaying, currentPos, _currentTotalLengthMs);
            }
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
        /// Written under <see cref="SyncLock"/> so it is serialized with the readers of
        /// <c>_currentTotalLengthMs</c> (<see cref="GetPlaybackStatus"/>, <see cref="SetPosition"/>) and with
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