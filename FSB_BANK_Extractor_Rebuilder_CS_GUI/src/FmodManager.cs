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
 *  - Last Update: 2026-11-13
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
    public partial class FmodManager : IDisposable
    {
        /// <summary>
        /// Makes the FMOD build that matches this process loadable before any instance touches the API.
        /// </summary>
        /// <remarks>
        /// The application entry point does the same; repeating it here keeps secondary entry points (tests and
        /// tools that host <see cref="FmodManager"/> directly) working without duplicating the setup.
        /// </remarks>
        static FmodManager()
        {
            NativeFmod.EnsureLoaded();
        }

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
        /// The total length in milliseconds of the item the user last selected in the UI.
        /// </summary>
        /// <remarks>
        /// Display-only mirror of the selected node's length, written by <see cref="SetCurrentTotalLength"/> (the
        /// details view) and by the commit step of <see cref="PlaySelectionAsync"/>. It never decides whether
        /// playback has finished: the finish test and the total reported by <see cref="GetPlaybackStatus"/> come
        /// from the playing session's own <c>TotalLengthMs</c>, so selecting another tree item while playback
        /// runs cannot be mistaken for "the sound is over". It is cleared when no session is alive so a stopped
        /// playback leaves no stale total behind; its only remaining reader is the seek-validity gate in
        /// <see cref="SetPosition"/>.
        /// </remarks>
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
        /// Upper bound on cached containers. Each entry keeps a native stream and a file handle open, so an
        /// unbounded cache would hold one of each for every bank a session ever touched. When the bound is reached
        /// the least recently registered entries are dropped - released, or retired while a session still pins them.
        /// </summary>
        private const int MaxCachedContainers = 512;

        /// <summary>
        /// Registration order of the cached keys, used to pick eviction candidates. Guarded by
        /// <see cref="SyncLock"/>; the dictionary itself stays lock-free for reads.
        /// </summary>
        private readonly Queue<string> _containerCacheOrder = new Queue<string>();

        /// <summary>
        /// Set at the start of <see cref="Dispose"/>, before the native systems are released, so a playback attempt
        /// that is still decoding does not publish a session against freed handles.
        /// </summary>
        private volatile bool _disposed;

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
            // Published before the native systems are released, so a playback attempt that is still decoding can see
            // it and refrain from installing a session against handles that are about to be freed.
            _disposed = true;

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

    }
}