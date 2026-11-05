/**
 * @file FmodManager.cs
 * @brief Provides a high-level abstraction layer for managing FMOD Studio and Core API interactions.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This class acts as a facade for the FMOD engine, simplifying audio playback and system management.
 * It handles the initialization and cleanup of FMOD systems, manages the playback lifecycle of sounds
 * and events, and provides a thread-safe interface for UI components to interact with the audio engine.
 * The use of a private nested PlaybackSession class helps to manage the state of the currently playing audio.
 *
 * Key Features:
 *  - FMOD System Initialization: Manages the setup and release of FMOD Studio and Core systems.
 *  - Unified Playback Control: Provides simple methods (Play, Stop, Pause) for both audio files and FMOD events.
 *  - Asynchronous Playback: Initiates audio playback on a background thread to keep the UI responsive.
 *  - Global Container Caching: Maintains a registry of open FMOD containers populated by AssetLoader,
 *    enabling instant playback by eliminating repeated file header parsing.
 *  - State Management: Tracks the current playback state, including position, total length, and looping status.
 *  - Thread Safety: Uses a lock object to ensure that all FMOD API calls are synchronized.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core/Studio API
 *  - Last Update: 2026-11-06
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using FMOD; // Core API
using FMOD.Studio; // Studio API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Manages all interactions with the FMOD audio engine.
    /// </summary>
    public class FmodManager : IDisposable
    {
        #region 1. Configuration & Constants

        /// <summary>
        /// The maximum number of virtual channels to be used by the FMOD Studio system.
        /// </summary>
        private const int MAX_VIRTUAL_CHANNELS = 1024;

        /// <summary>
        /// The initialization flags for the FMOD Studio system.
        /// </summary>
        private const FMOD.Studio.INITFLAGS STUDIO_INIT_FLAGS = FMOD.Studio.INITFLAGS.NORMAL;

        /// <summary>
        /// The initialization flags for the FMOD Core system.
        /// </summary>
        private const FMOD.INITFLAGS CORE_INIT_FLAGS = FMOD.INITFLAGS.NORMAL;

        /// <summary>
        /// The delay in milliseconds to wait after stopping a sound before playing a new one.
        /// This helps prevent "ERR_NOTREADY" race conditions in FMOD when rapidly switching sounds.
        /// </summary>
        private const int PLAYBACK_RESET_DELAY_MS = 50;

        #endregion

        #region 2. Fields & Properties

        /// <summary>
        /// The FMOD Studio System instance, used for high-level event and bank management.
        /// </summary>
        private FMOD.Studio.System _studioSystem;

        /// <summary>
        /// The FMOD Core System instance, used for low-level sound playback and processing.
        /// </summary>
        private FMOD.System _coreSystem;

        /// <summary>
        /// A lock object to ensure thread-safe access to all FMOD API calls.
        /// </summary>
        public readonly object SyncLock = new object();

        /// <summary>
        /// Represents the currently active playback session, containing all related FMOD handles.
        /// </summary>
        private PlaybackSession _currentSession;

        /// <summary>
        /// A flag indicating whether audio is currently considered to be playing.
        /// </summary>
        private bool _isPlaying = false;

        /// <summary>
        /// The total length in milliseconds of the item the user last selected in the UI; also used by the finish test and the seek gate.
        /// </summary>
        private uint _currentTotalLengthMs = 0;

        /// <summary>
        /// A cancellation token source to manage the lifecycle of asynchronous playback tasks.
        /// </summary>
        /// <remarks>
        /// Owns the token of the current playback attempt. Cancelled by <see cref="Stop"/> so that work
        /// already in flight observes the stop request. A source replaced by a newer attempt is disposed by that
        /// attempt, and the current one is disposed in <see cref="Dispose"/>; the cancelling side catches the
        /// ObjectDisposedException that race can produce.
        /// </remarks>
        private CancellationTokenSource _playCts;

        /// <summary>
        /// A monotonically increasing identifier for the current playback attempt.
        /// </summary>
        /// <remarks>
        /// Incremented once per <see cref="PlaySelectionAsync"/> call, after the previous attempt has been
        /// stopped. It gives every attempt an identity so that 1) the commit step can refuse to publish a
        /// session whose attempt was cancelled or superseded while its (possibly slow) load ran, and 2)
        /// <see cref="Stop"/> only tears down the session it was asked about, never a newer one. Written
        /// under <see cref="SyncLock"/> and read through <c>Interlocked</c> so the two never tear.
        /// </remarks>
        private long _playGeneration;

        /// <summary>
        /// Stores open FMOD Sound handles representing FSB containers to avoid re-parsing.
        /// </summary>
        /// <remarks>
        /// The key is a combined string of "FilePath|Offset" and the value is the open FMOD Sound handle.
        /// </remarks>
        private readonly ConcurrentDictionary<string, FMOD.Sound> _containerCache = new ConcurrentDictionary<string, FMOD.Sound>();

        /// <summary>
        /// Gets the FMOD Core System instance.
        /// </summary>
        public FMOD.System CoreSystem => _coreSystem;

        /// <summary>
        /// Gets the FMOD Studio System instance.
        /// </summary>
        public FMOD.Studio.System StudioSystem => _studioSystem;

        /// <summary>
        /// Gets a value indicating whether audio is currently playing.
        /// </summary>
        public bool IsPlaying => _isPlaying;

        /// <summary>
        /// Gets the active FMOD Channel for the current playback session.
        /// </summary>
        /// <remarks>
        /// Returns a new, invalid Channel if no session is active.
        /// </remarks>
        public FMOD.Channel CurrentChannel => _currentSession?.Channel ?? new Channel();

        /// <summary>
        /// Gets the active FMOD Sound being played in the current session.
        /// </summary>
        /// <remarks>
        /// Returns a new, invalid Sound if no session is active.
        /// </remarks>
        public FMOD.Sound CurrentSound => _currentSession?.PlayableSound ?? new Sound();

        /// <summary>
        /// Gets the source metadata of the audio item currently being played.
        /// </summary>
        /// <remarks>
        /// Returns <c>null</c> when no session is active, or when the active session plays an FMOD event
        /// rather than a direct audio item. This identity lets consumers (e.g., the audio analyzer's
        /// vectorscope reader) locate the same container and sub-sound.
        /// </remarks>
        public AudioInfo? CurrentAudioInfo => _currentSession?.SourceInfo;

        #endregion

        #region 3. Private Playback Session Class

        private class PlaybackSession : IDisposable
        {
            /// <summary>
            /// Defines the FMOD channel used for direct sound playback.
            /// </summary>
            public FMOD.Channel Channel;

            /// <summary>
            /// Defines the FMOD event instance used for event-based playback.
            /// </summary>
            public FMOD.Studio.EventInstance EventInstance;

            /// <summary>
            /// Defines the top-level FMOD Sound object loaded from a file or memory, representing the container.
            /// </summary>
            public FMOD.Sound LoadedSound;

            /// <summary>
            /// Defines the specific FMOD Sound object being played, which may be a sub-sound of the LoadedSound instance.
            /// </summary>
            public FMOD.Sound PlayableSound;

            /// <summary>
            /// Gets or sets a value indicating whether this session is responsible for releasing the <see cref="LoadedSound"/> asset.
            /// If <c>false</c> (Cached Mode), the <see cref="Dispose"/> method will not release LoadedSound.
            /// </summary>
            public bool OwnsSoundAsset { get; set; } = true;

            /// <summary>
            /// Gets a value indicating whether this session is for an FMOD Event.
            /// </summary>
            public bool IsEvent { get; }

            /// <summary>
            /// Gets or sets the total length of the sound or event in milliseconds.
            /// </summary>
            public uint TotalLengthMs { get; set; }

            /// <summary>
            /// Gets or sets the source metadata of the audio item played by this session.
            /// </summary>
            /// <remarks>
            /// <c>null</c> for event sessions, which do not correspond to a single audio item, or when the
            /// metadata is unknown. The value is read-only plumbing used to expose the playing item.
            /// </remarks>
            public AudioInfo? SourceInfo { get; set; }

            /// <summary>
            /// Initializes a new instance of the <see cref="PlaybackSession"/> class.
            /// </summary>
            /// <param name="isEvent">Indicates if the session is for an event or a direct sound.</param>
            public PlaybackSession(bool isEvent = false)
            {
                IsEvent = isEvent;
            }

            /// <summary>
            /// Checks if the session's core FMOD object (Channel or EventInstance) is valid.
            /// </summary>
            /// <returns><c>true</c> if the session is valid and active; otherwise, <c>false</c>.</returns>
            public bool IsValid()
            {
                return (Channel.hasHandle() && !IsEvent) || (EventInstance.isValid() && IsEvent);
            }

            /// <summary>
            /// Releases all FMOD resources associated with this playback session.
            /// </summary>
            /// <remarks>
            /// Ownership rule (matching FMOD's documented semantics): only the top-level sound created with
            /// <c>System.createSound</c> / <c>System.createStream</c> is released (see <see cref="OwnsSoundAsset"/>).
            /// A handle obtained from <c>Sound.getSubSound</c> is a child of its parent sound, and a cached container
            /// is owned by the <see cref="FmodManager"/> cache, so neither is released here - only the wrapper handle
            /// is cleared to drop this session's reference.
            /// </remarks>
            public void Dispose()
            {
                // Stop and release the channel if it's in use.
                if (Channel.hasHandle())
                {
                    Channel.stop();
                    Channel.clearHandle();
                }

                // Stop and release the event instance if it's in use.
                if (EventInstance.isValid())
                {
                    EventInstance.stop(STOP_MODE.IMMEDIATE);
                    EventInstance.release();
                    EventInstance.clearHandle();
                }

                // Only release the loaded sound if this session owns it (a sound it created itself).
                // FMOD frees a sound together with its children, so this single release also disposes any
                // sub-sound returned by getSubSound. If the sound came from the cache, its lifecycle is
                // managed by the FmodManager and must not be released here.
                if (OwnsSoundAsset)
                {
                    Sound tempLoadedSound = LoadedSound;
                    Utilities.SafeRelease(ref tempLoadedSound);
                    LoadedSound = tempLoadedSound;
                }

                // PlayableSound is either the loaded sound or a sub-sound borrowed from it. In both cases
                // it is owned by its parent sound, never by this session, so it is cleared but never
                // released (releasing it would free the same native object twice).
                if (PlayableSound.hasHandle() && PlayableSound.handle != LoadedSound.handle)
                {
                    ClearBorrowedSound(ref PlayableSound);
                }

                // Drop the borrowed container reference so a disposed session keeps no handle it does not
                // own. The cached sound itself stays alive in the FmodManager cache.
                if (!OwnsSoundAsset)
                {
                    ClearBorrowedSound(ref LoadedSound);
                }
            }

            /// <summary>
            /// Clears a borrowed (non-owned) sound handle without releasing the underlying FMOD object.
            /// </summary>
            /// <param name="sound">The borrowed sound handle to clear. Passed by reference so the caller's handle is reset.</param>
            /// <remarks>
            /// Used for handles this session does not own: a sub-sound returned by <c>Sound.getSubSound</c>, or a
            /// container borrowed from the <see cref="FmodManager"/> cache. FMOD's <c>Sound.release</c> note states
            /// it "free[s] the sound object and its children if it is a multi-sound object", so a borrowed handle
            /// must never be released on its own; clearing the wrapper handle is the only safe action.
            /// </remarks>
            private static void ClearBorrowedSound(ref Sound sound)
            {
                if (sound.hasHandle())
                {
                    sound.clearHandle();
                }
            }
        }

        #endregion

        #region 4. Initialization & Cleanup

        /// <summary>
        /// Initializes the FMOD Studio and Core systems.
        /// </summary>
        /// <returns><c>true</c> if initialization was successful; otherwise, <c>false</c>.</returns>
        public bool Initialize()
        {
            try
            {
                // Create and initialize the FMOD Studio and Core System instances.
                Utilities.CheckFmodResult(FMOD.Studio.System.create(out _studioSystem));
                Utilities.CheckFmodResult(_studioSystem.getCoreSystem(out _coreSystem));
                Utilities.CheckFmodResult(_studioSystem.initialize(MAX_VIRTUAL_CHANNELS, STUDIO_INIT_FLAGS, CORE_INIT_FLAGS, IntPtr.Zero));
                return true;
            }
            catch (Exception)
            {
                // FMOD initialization failed; ensure systems are not left in a partially valid state.
                if (_studioSystem.isValid())
                {
                    _studioSystem.release();
                    // Clear the handle to maintain consistency with the Dispose method's cleanup logic.
                    _studioSystem.clearHandle();
                }
                return false;
            }
        }

        /// <summary>
        /// Disposes of the FmodManager and releases all FMOD resources, including cached containers.
        /// </summary>
        /// <remarks>
        /// The disposal order is critical: stop active playback first, then clear caches, and finally
        /// release the FMOD system instances to ensure a clean shutdown.
        /// </remarks>
        public void Dispose()
        {
            // Stop any active playback and cancel pending tasks.
            Stop();
            _playCts?.Cancel();
            _playCts?.Dispose();
            // Clear the reference so a later Stop cannot cancel an already-disposed source.
            _playCts = null;

            // Thread-safely release the FMOD systems and all cached assets.
            lock (SyncLock)
            {
                // Release all cached containers.
                ClearCache();

                if (_studioSystem.isValid())
                {
                    _studioSystem.unloadAll();
                    _studioSystem.release();
                    _studioSystem.clearHandle();
                }

                if (_coreSystem.hasHandle())
                {
                    // Core system is owned by Studio system, so we only clear the handle.
                    _coreSystem.clearHandle();
                }
            }
        }

        #endregion

        #region 5. Container Caching Logic

        /// <summary>
        /// Registers an open FMOD Sound container into the cache for reuse.
        /// </summary>
        /// <remarks>
        /// This allows subsequent playback requests to reuse the handle,
        /// which is critical for instant playback of sounds within large FSB files.
        /// </remarks>
        /// <param name="path">The source file path, used as part of the cache key. Must not be null.</param>
        /// <param name="offset">The file offset, used as part of the cache key.</param>
        /// <param name="sound">The open FMOD Sound handle to cache. Must be a valid handle.</param>
        public void RegisterContainer(string path, long offset, Sound sound)
        {
            if (sound.hasHandle())
            {
                string key = $"{path}|{offset}";
                _containerCache.TryAdd(key, sound);
            }
        }

        /// <summary>
        /// Attempts to retrieve an open container handle from the cache.
        /// </summary>
        /// <param name="path">The source file path of the container. Must not be null.</param>
        /// <param name="offset">The file offset of the container.</param>
        /// <param name="sound">When this method returns, contains the cached sound if found; otherwise, an invalid handle. This parameter is passed uninitialized.</param>
        /// <returns><c>true</c> if a cached handle was found; otherwise, <c>false</c>.</returns>
        public bool TryGetCachedContainer(string path, long offset, out Sound sound)
        {
            string key = $"{path}|{offset}";
            return _containerCache.TryGetValue(key, out sound);
        }

        /// <summary>
        /// Clears and releases all cached container handles.
        /// </summary>
        /// <remarks>
        /// The cache owns every container registered through <see cref="RegisterContainer"/> and is the only code
        /// that releases them. Playback sessions borrow these handles without owning them (OwnsSoundAsset is
        /// false and the borrowed handle stays in LoadedSound), and this method releases every cached entry
        /// without checking or stopping the active session, so loading a bank while a sound plays frees the
        /// container that the live session is still decoding from. <see cref="Dispose"/> calls <see cref="Stop"/>
        /// before clearing the cache, but the asset-loading flow (AssetLoader.LoadAssetsAsync) calls this method
        /// directly and never stops playback first. The whole operation runs under <see cref="SyncLock"/> so it
        /// cannot interleave with the FMOD calls of a running playback or update: the entries are snapshotted,
        /// the dictionary is emptied, and only then are the snapshotted handles released. The releases are a
        /// short, bounded operation and are performed inside the lock, yet a session that already borrowed a
        /// handle keeps it after its ownership has been dropped.
        /// </remarks>
        public void ClearCache()
        {
            lock (SyncLock)
            {
                // Snapshot the entries and empty the dictionary before releasing anything, so the cache is
                // guaranteed to be empty even if a release throws, and a concurrent registration cannot race
                // the releases.
                var cached = new List<Sound>(_containerCache.Values);
                _containerCache.Clear();

                foreach (Sound entry in cached)
                {
                    Sound s = entry;
                    Utilities.SafeRelease(ref s);
                }
            }
        }

        #endregion

        #region 6. Core Engine Loop

        /// <summary>
        /// Updates the FMOD systems, allowing for asynchronous operations and state changes to be processed.
        /// </summary>
        /// <remarks>
        /// This method must be called regularly (e.g., in a UI timer tick) for FMOD to function correctly.
        /// The FMOD calls made by this method run under the lock shared with the rest of the engine.
        /// </remarks>
        public void Update()
        {
            // Update both FMOD systems within a lock to ensure thread safety.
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

        #region 7. Playback Control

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
        /// <param name="volume">The initial volume for playback, passed to the engine as given.</param>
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
            lock (SyncLock)
            {
                _playCts = cts;
                generation = Interlocked.Increment(ref _playGeneration);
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
                        lock (SyncLock)
                        {
                            if (token.IsCancellationRequested)
                            {
                                return;
                            }

                            // Step 3: Determine the best loading method based on format and cache availability.
                            // Legacy/MPEG/IMA content is decoded in memory (same decision as extraction); the
                            // in-memory WAV then yields complete playback instead of a truncated stream.
                            bool useInMemoryFallback = Utilities.RequiresInMemoryDecoding(info);
                            bool isStandaloneWav = false;
                            RESULT res = RESULT.ERR_FORMAT;

                            // Step 4: Load the sound data using the determined method.
                            // First, check if the container is already open in the cache for instant access.
                            if (!useInMemoryFallback && TryGetCachedContainer(info.SourcePath, info.FileOffset, out Sound cachedSound))
                            {
                                newSession.LoadedSound = cachedSound;
                                newSession.OwnsSoundAsset = false;
                                res = RESULT.OK;
                            }
                            // If not cached, attempt to create a new stream from the file.
                            else if (!useInMemoryFallback)
                            {
                                CREATESOUNDEXINFO ex = new CREATESOUNDEXINFO
                                {
                                    cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                                    fileoffset = (uint)info.FileOffset
                                };
                                res = _coreSystem.createSound(info.SourcePath, MODE.CREATESTREAM | MODE.OPENONLY | MODE.IGNORETAGS, ref ex, out newSession.LoadedSound);
                                newSession.OwnsSoundAsset = true;
                            }

                            // For legacy or problematic formats, decode to an in-memory WAV buffer as a fallback.
                            if ((res != RESULT.OK || useInMemoryFallback) && !token.IsCancellationRequested)
                            {
                                byte[] wavData = Utilities.GetDecodedWavBytes(_coreSystem, SyncLock, info);
                                if (wavData != null && wavData.Length > 0 && !token.IsCancellationRequested)
                                {
                                    CREATESOUNDEXINFO memEx = new CREATESOUNDEXINFO
                                    {
                                        cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)),
                                        length = (uint)wavData.Length
                                    };
                                    res = _coreSystem.createSound(wavData, MODE.OPENMEMORY | MODE.CREATESAMPLE | MODE.IGNORETAGS, ref memEx, out newSession.LoadedSound);
                                    if (res == RESULT.OK)
                                    {
                                        newSession.LoadedSound.getLength(out uint newLen, TIMEUNIT.MS);
                                        newSession.TotalLengthMs = newLen;
                                        newSession.OwnsSoundAsset = true;
                                        isStandaloneWav = true;
                                    }
                                }
                            }

                            // Step 5: Configure the channel and start playback if the sound was loaded successfully.
                            if (!token.IsCancellationRequested && res == RESULT.OK && newSession.LoadedSound.hasHandle())
                            {
                                Sound soundToPlay;
                                newSession.LoadedSound.getNumSubSounds(out int numSub);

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
                        // session must be discarded so cancelled work can never resurrect playback.
                        if (!token.IsCancellationRequested && generation == _playGeneration)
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
            // it. _playCts is only ever disposed in Dispose(), so a live Cancel cannot observe a disposed
            // source during normal operation.
            CancellationTokenSource cts = _playCts;
            long observedGeneration = Interlocked.Read(ref _playGeneration);
            cts?.Cancel();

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
        /// <param name="volume">The new volume level, where 0.0 is silent and 1.0 is full. The value is passed to the engine as given.</param>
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
        /// Sets the cached total length in milliseconds from the selected item; it also feeds the finish test in GetPlaybackStatus and the seek gate in SetPosition.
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