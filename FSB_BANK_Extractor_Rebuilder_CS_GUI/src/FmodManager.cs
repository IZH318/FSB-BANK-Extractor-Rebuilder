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

        private PlaybackSession _currentSession;
        private bool _isPlaying = false;
        private uint _currentTotalLengthMs = 0;
        private CancellationTokenSource _playCts;

        public FMOD.System CoreSystem => _coreSystem;
        public FMOD.Studio.System StudioSystem => _studioSystem;

        public bool IsPlaying => _isPlaying;
        public FMOD.Channel CurrentChannel => _currentSession?.Channel ?? new Channel();
        public FMOD.Sound CurrentSound => _currentSession?.PlayableSound ?? new Sound();

        #endregion

        #region 1.5. Internal Playback Session Class

        private class PlaybackSession : IDisposable
        {
            public FMOD.Channel Channel;
            public FMOD.Studio.EventInstance EventInstance;
            public FMOD.Sound LoadedSound;
            public FMOD.Sound PlayableSound;
            public bool IsEvent { get; }
            public uint TotalLengthMs { get; set; }

            public PlaybackSession(bool isEvent = false)
            {
                IsEvent = isEvent;
            }

            public bool IsValid()
            {
                return (Channel.hasHandle() && !IsEvent) || (EventInstance.isValid() && IsEvent);
            }

            public void Dispose()
            {
                if (Channel.hasHandle())
                {
                    Channel.stop();
                    Channel.clearHandle();
                }
                if (EventInstance.isValid())
                {
                    EventInstance.stop(STOP_MODE.IMMEDIATE);
                    EventInstance.release();
                    EventInstance.clearHandle();
                }

                Sound tempLoadedSound = LoadedSound;
                Utilities.SafeRelease(ref tempLoadedSound);
                LoadedSound = tempLoadedSound;

                if (PlayableSound.hasHandle() && PlayableSound.handle != LoadedSound.handle)
                {
                    PlayableSound.clearHandle();
                }
            }
        }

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

            lock (SyncLock)
            {
                if (_studioSystem.isValid())
                {
                    _studioSystem.unloadAll();
                    _studioSystem.release();
                    _studioSystem.clearHandle();
                }
                if (_coreSystem.hasHandle())
                {
                    _coreSystem.clearHandle();
                }
            }
        }

        #endregion

        #region 3. Core Engine Loop

        public void Update()
        {
            lock (SyncLock)
            {
                if (_studioSystem.isValid())
                {
                    _studioSystem.update();
                }

                if (_coreSystem.hasHandle())
                {
                    _coreSystem.update();
                }
            }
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

            PlaybackSession newSession = null;

            try
            {
                if (selection is AudioDataNode audioNode)
                {
                    newSession = new PlaybackSession();
                    AudioInfo info = audioNode.CachedAudio;
                    newSession.TotalLengthMs = info.LengthMs;

                    await Task.Run(() =>
                    {
                        lock (SyncLock)
                        {
                            if (token.IsCancellationRequested) return;

                            // 1. 컨테이너 버전 확인 (Utilities 사용)
                            char fsbVersion = Utilities.GetFsbVersion(info.SourcePath, info.FileOffset);
                            bool isLegacyContainer = (fsbVersion != '5' && fsbVersion != '0');

                            // 2. 포맷 플래그 확인 (FMOD 스트리밍 미지원 포맷)
                            bool isLegacyFormat = info.Type == SOUND_TYPE.MPEG ||
                                                  ((uint)info.Mode & (uint)FsbModeFlags.ImaAdpcm) != 0 ||
                                                  info.Format == SOUND_FORMAT.BITSTREAM ||
                                                  info.Type == SOUND_TYPE.XMA;

                            // 스트리밍 우회 여부 결정
                            bool useInMemoryFallback = isLegacyContainer || isLegacyFormat;
                            bool isStandaloneWav = false;

                            RESULT res = RESULT.ERR_FORMAT;

                            // A. [최신 포맷] FSB5이며 안전한 포맷인 경우에만 스트리밍 시도
                            if (!useInMemoryFallback)
                            {
                                CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO
                                {
                                    cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                                    fileoffset = (uint)info.FileOffset
                                };
                                Utilities.SafeRelease(ref newSession.LoadedSound);

                                res = _coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out newSession.LoadedSound);
                            }

                            // B. [폴백] 레거시 포맷이거나 스트리밍 실패 시 -> 메모리 디코딩 (WAV)
                            if (res != RESULT.OK || useInMemoryFallback)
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

                                    Utilities.SafeRelease(ref newSession.LoadedSound);

                                    // 메모리 버퍼를 WAV 파일로 로드
                                    res = _coreSystem.createSound(wavData, MODE.OPENMEMORY | MODE.CREATESAMPLE | MODE.IGNORETAGS, ref memEx, out newSession.LoadedSound);

                                    if (res == RESULT.OK)
                                    {
                                        newSession.LoadedSound.getLength(out uint newLen, TIMEUNIT.MS);
                                        newSession.TotalLengthMs = newLen;
                                        isStandaloneWav = true; // 단일 WAV 모드
                                    }
                                }
                            }

                            // C. 재생 시작
                            if (!token.IsCancellationRequested && res == RESULT.OK && newSession.LoadedSound.hasHandle())
                            {
                                Sound soundToPlay;
                                newSession.LoadedSound.getNumSubSounds(out int numSub);

                                // isStandaloneWav가 true면 추출된 파일은 1개(Index 0)뿐이므로 
                                // 원본 info.Index 대신 로드된 사운드 자체를 사용해야 합니다.
                                if (!isStandaloneWav && numSub > 0 && info.Index < numSub)
                                {
                                    Utilities.CheckFmodResult(newSession.LoadedSound.getSubSound(info.Index, out soundToPlay));
                                }
                                else
                                {
                                    soundToPlay = newSession.LoadedSound;
                                }

                                newSession.PlayableSound = soundToPlay;

                                Utilities.CheckFmodResult(_coreSystem.playSound(newSession.PlayableSound, new ChannelGroup(IntPtr.Zero), false, out newSession.Channel));

                                if (newSession.Channel.hasHandle())
                                {
                                    newSession.Channel.setVolume(volume);
                                    newSession.Channel.setMode(isLooping ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
                                    onPlaybackStart?.Invoke(_coreSystem, newSession.Channel, newSession.PlayableSound);
                                }
                            }
                        }
                    }, token);
                }
                else if (selection is EventNode eventNode)
                {
                    newSession = new PlaybackSession(isEvent: true);
                    EventDescription evt = eventNode.EventObject;
                    if (evt.isValid())
                    {
                        evt.getLength(out int len);
                        newSession.TotalLengthMs = (uint)len;

                        evt.createInstance(out newSession.EventInstance);

                        newSession.EventInstance.setVolume(volume);
                        newSession.EventInstance.start();
                    }
                }

                token.ThrowIfCancellationRequested();

                if (newSession != null && newSession.IsValid())
                {
                    lock (SyncLock)
                    {
                        _currentSession = newSession;
                        _isPlaying = true;
                        _currentTotalLengthMs = newSession.TotalLengthMs;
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
            catch (Exception ex)
            {
                newSession?.Dispose();
                Stop();
                throw new Exception($"FMOD Playback Error: {ex.Message}", ex);
            }
        }

        public void Stop()
        {
            lock (SyncLock)
            {
                _currentSession?.Dispose();
                _currentSession = null;
                _isPlaying = false;
            }
        }

        public bool TogglePause()
        {
            lock (SyncLock)
            {
                if (_currentSession == null) return false;

                bool playing = false, paused = false;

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

                if (playing && !paused)
                {
                    if (_currentSession.Channel.hasHandle()) _currentSession.Channel.setPaused(true);
                    if (_currentSession.EventInstance.isValid()) _currentSession.EventInstance.setPaused(true);
                    return true;
                }
                else if (paused)
                {
                    if (_currentSession.Channel.hasHandle()) _currentSession.Channel.setPaused(false);
                    if (_currentSession.EventInstance.isValid()) _currentSession.EventInstance.setPaused(false);
                    return true;
                }

                return false;
            }
        }

        #endregion

        #region 5. Playback State & Configuration

        public (bool IsPlaying, uint CurrentPosition, uint TotalLength) GetPlaybackStatus()
        {
            lock (SyncLock)
            {
                if (_currentSession == null || !_currentSession.IsValid())
                {
                    _isPlaying = false;
                    return (false, 0, _currentTotalLengthMs);
                }

                bool playing = false;
                uint currentPos = 0;

                if (!_currentSession.IsEvent && _currentSession.Channel.hasHandle())
                {
                    _currentSession.Channel.isPlaying(out playing);
                    if (playing)
                    {
                        _currentSession.Channel.getPosition(out currentPos, TIMEUNIT.MS);
                        _currentSession.Channel.getMode(out MODE mode);
                        if ((mode & MODE.LOOP_NORMAL) == 0 && _currentTotalLengthMs > 0 && currentPos >= _currentTotalLengthMs)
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

        public void SetVolume(float volume)
        {
            lock (SyncLock)
            {
                if (_currentSession == null) return;
                if (_currentSession.Channel.hasHandle()) _currentSession.Channel.setVolume(volume);
                if (_currentSession.EventInstance.isValid()) _currentSession.EventInstance.setVolume(volume);
            }
        }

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

        public void SetPosition(uint positionMs)
        {
            lock (SyncLock)
            {
                if (_currentTotalLengthMs > 0 && _currentSession != null)
                {
                    if (_currentSession.Channel.hasHandle()) _currentSession.Channel.setPosition(positionMs, TIMEUNIT.MS);
                    else if (_currentSession.EventInstance.isValid()) _currentSession.EventInstance.setTimelinePosition((int)positionMs);
                }
            }
        }

        public void SetCurrentTotalLength(uint length)
        {
            _currentTotalLengthMs = length;
        }

        #endregion
    }
}