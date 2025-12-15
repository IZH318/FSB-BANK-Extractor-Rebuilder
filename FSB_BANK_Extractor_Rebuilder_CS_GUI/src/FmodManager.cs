/**
* @file FmodManager.cs
* @brief Manages the FMOD Engine lifecycle, audio playback, and state for the application.
* @author (Github) IZH318 (https://github.com/IZH318)
*/

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FMOD;
using FMOD.Studio;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public class FmodManager : IDisposable
    {
        #region 1. Fields & Properties

        private FMOD.Studio.System _studioSystem;
        private FMOD.System _coreSystem;

        public readonly object SyncLock = new object();

        private FMOD.Channel _currentChannel;
        private FMOD.Studio.EventInstance _currentEvent;
        private FMOD.Sound _loadedSound;

        private bool _isPlaying = false;
        private uint _currentTotalLengthMs = 0;
        private CancellationTokenSource _playCts;

        public FMOD.System CoreSystem => _coreSystem;
        public FMOD.Studio.System StudioSystem => _studioSystem;

        // [추가됨] Audio Analyzer 연동을 위한 공개 프로퍼티
        public bool IsPlaying => _isPlaying;
        public FMOD.Channel CurrentChannel => _currentChannel;
        public FMOD.Sound CurrentSound => _loadedSound;

        #endregion

        #region 2. Initialization & Cleanup

        public void Initialize()
        {
            try
            {
                Utilities.CheckFmodResult(FMOD.Studio.System.create(out _studioSystem));
                Utilities.CheckFmodResult(_studioSystem.getCoreSystem(out _coreSystem));
                Utilities.CheckFmodResult(_studioSystem.initialize(1024, FMOD.Studio.INITFLAGS.NORMAL, FMOD.INITFLAGS.NORMAL, IntPtr.Zero));
            }
            catch (Exception ex)
            {
                throw new Exception($"FMOD Initialization Error: {ex.Message}", ex);
            }
        }

        public void Dispose()
        {
            Stop();
            _playCts?.Cancel();
            _playCts?.Dispose();

            if (_studioSystem.isValid())
            {
                _studioSystem.unloadAll();
                _studioSystem.release();
            }
        }

        #endregion

        #region 3. Core Engine Loop

        public void Update()
        {
            if (_studioSystem.isValid()) _studioSystem.update();
            if (_coreSystem.hasHandle()) _coreSystem.update();
        }

        #endregion

        #region 4. Playback Control

        public async Task PlaySelectionAsync(NodeData selection, float volume, bool isLooping, Action<FMOD.System, FMOD.Channel, FMOD.Sound> onPlaybackStart)
        {
            if (selection == null) return;

            _playCts?.Cancel();
            _playCts?.Dispose();
            _playCts = new CancellationTokenSource();
            CancellationToken token = _playCts.Token;

            Stop();

            try
            {
                if (selection is AudioDataNode audioNode)
                {
                    AudioInfo info = audioNode.CachedAudio;
                    _currentTotalLengthMs = info.LengthMs;

                    await Task.Run(() =>
                    {
                        lock (SyncLock)
                        {
                            if (token.IsCancellationRequested) return;

                            CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO
                            {
                                cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                                fileoffset = (uint)info.FileOffset
                            };
                            Utilities.SafeRelease(ref _loadedSound);

                            RESULT res = _coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out _loadedSound);

                            if (res != RESULT.OK)
                            {
                                if (token.IsCancellationRequested) return;

                                byte[] wavData = Utilities.GetDecodedWavBytes(_coreSystem, SyncLock, info);

                                if (token.IsCancellationRequested) return;

                                if (wavData != null && wavData.Length > 0)
                                {
                                    CREATESOUNDEXINFO memEx = new CREATESOUNDEXINFO
                                    {
                                        cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                                        length = (uint)wavData.Length
                                    };
                                    res = _coreSystem.createSound(wavData, MODE.OPENMEMORY | MODE.CREATESAMPLE | MODE.IGNORETAGS, ref memEx, out _loadedSound);

                                    if (res == RESULT.OK)
                                    {
                                        _loadedSound.getLength(out uint newLen, TIMEUNIT.MS);
                                        _currentTotalLengthMs = newLen;
                                    }
                                }
                            }

                            if (!token.IsCancellationRequested && res == RESULT.OK && _loadedSound.hasHandle())
                            {
                                Sound soundToPlay;
                                _loadedSound.getNumSubSounds(out int numSub);

                                if (numSub > 0 && info.Index < numSub)
                                    Utilities.CheckFmodResult(_loadedSound.getSubSound(info.Index, out soundToPlay));
                                else
                                    soundToPlay = _loadedSound;

                                Utilities.CheckFmodResult(_coreSystem.playSound(soundToPlay, new ChannelGroup(IntPtr.Zero), false, out _currentChannel));

                                if (_currentChannel.hasHandle())
                                {
                                    _currentChannel.setVolume(volume);
                                    _currentChannel.setMode(isLooping ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
                                    onPlaybackStart?.Invoke(_coreSystem, _currentChannel, soundToPlay);
                                }
                            }
                        }
                    }, token);
                }
                else if (selection is EventNode eventNode)
                {
                    EventDescription evt = eventNode.EventObject;
                    if (evt.isValid())
                    {
                        evt.getLength(out int len);
                        _currentTotalLengthMs = (uint)len;
                        evt.createInstance(out _currentEvent);
                        _currentEvent.setVolume(volume);
                        _currentEvent.start();
                    }
                }
            }
            catch (OperationCanceledException) { /* Ignore */ }
            catch (Exception ex)
            {
                Stop();
                throw new Exception($"FMOD Playback Error: {ex.Message}", ex);
            }
        }

        public void Stop()
        {
            if (_currentChannel.hasHandle())
            {
                _currentChannel.stop();
                _currentChannel.clearHandle();
            }

            if (_currentEvent.isValid())
            {
                _currentEvent.stop(STOP_MODE.IMMEDIATE);
                _currentEvent.release();
                _currentEvent.clearHandle();
            }

            Utilities.SafeRelease(ref _loadedSound);

            _isPlaying = false;
        }

        public bool TogglePause()
        {
            bool playing = false, paused = false;

            if (_currentChannel.hasHandle())
            {
                _currentChannel.isPlaying(out playing);
                _currentChannel.getPaused(out paused);
            }
            else if (_currentEvent.isValid())
            {
                _currentEvent.getPlaybackState(out PLAYBACK_STATE s);
                playing = (s == PLAYBACK_STATE.PLAYING);
                _currentEvent.getPaused(out paused);
            }

            if (playing && !paused)
            {
                if (_currentChannel.hasHandle()) _currentChannel.setPaused(true);
                if (_currentEvent.isValid()) _currentEvent.setPaused(true);
                return true;
            }
            else if (paused)
            {
                if (_currentChannel.hasHandle()) _currentChannel.setPaused(false);
                if (_currentEvent.isValid()) _currentEvent.setPaused(false);
                return true;
            }

            return false;
        }

        #endregion

        #region 5. Playback State & Configuration

        public (bool IsPlaying, uint CurrentPosition, uint TotalLength) GetPlaybackStatus()
        {
            bool playing = false;
            uint currentPos = 0;

            if (_currentChannel.hasHandle())
            {
                _currentChannel.isPlaying(out playing);
                if (playing)
                {
                    _currentChannel.getPosition(out currentPos, TIMEUNIT.MS);
                    _currentChannel.getMode(out MODE mode);

                    if ((mode & MODE.LOOP_NORMAL) == 0 && _currentTotalLengthMs > 0 && currentPos >= _currentTotalLengthMs)
                    {
                        playing = false;
                    }
                }
            }
            else if (_currentEvent.isValid())
            {
                _currentEvent.getPlaybackState(out PLAYBACK_STATE state);
                playing = (state == PLAYBACK_STATE.PLAYING || state == PLAYBACK_STATE.STARTING);
                if (playing)
                {
                    _currentEvent.getTimelinePosition(out int pos);
                    currentPos = (uint)pos;
                }
            }

            if (_isPlaying && !playing)
            {
                Stop();
            }

            _isPlaying = playing;
            return (_isPlaying, currentPos, _currentTotalLengthMs);
        }

        public void SetVolume(float volume)
        {
            if (_currentChannel.hasHandle()) _currentChannel.setVolume(volume);
            if (_currentEvent.isValid()) _currentEvent.setVolume(volume);
        }

        public void SetLooping(bool isLooping)
        {
            if (_currentChannel.hasHandle())
            {
                _currentChannel.setMode(isLooping ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
            }
        }

        public void SetPosition(uint positionMs)
        {
            if (_currentTotalLengthMs > 0)
            {
                if (_currentChannel.hasHandle()) _currentChannel.setPosition(positionMs, TIMEUNIT.MS);
                else if (_currentEvent.isValid()) _currentEvent.setTimelinePosition((int)positionMs);
            }
        }

        public void SetCurrentTotalLength(uint length)
        {
            _currentTotalLengthMs = length;
        }

        #endregion
    }
}