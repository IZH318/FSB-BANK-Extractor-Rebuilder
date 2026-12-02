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
 *  - Last Update: 2026-12-03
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
        /// Upper bound, in milliseconds, for the readiness poll that runs before a loaded sound is handed
        /// to <c>System.playSound</c>.
        /// </summary>
        /// <remarks>
        /// A stream that is still opening makes that call fail with "ERR_NOTREADY". The sound's own open state says
        /// whether it is ready, so the poll normally returns at once for a warm cached container; this bound only
        /// keeps a stream that never opens from stalling the selection.
        /// </remarks>
        private const int PLAYBACK_READY_TIMEOUT_MS = 50;

        /// <summary>
        /// Delay between two reads of a sound's open state, in milliseconds.
        /// </summary>
        private const int PLAYBACK_READY_POLL_STEP_MS = 5;

        /// <summary>
        /// Delay, in milliseconds, between tearing down the previous session and opening the next one.
        /// </summary>
        /// <remarks>
        /// <c>Sound::release</c> frees the old stream asynchronously inside FMOD. Opening the next sub-sound of the
        /// same container in that window fails with "ERR_NOTREADY", and because the open state belongs to the new
        /// handle it cannot report the old stream's release, so the readiness poll above does not cover this case.
        /// A selection change made while audio played therefore stayed silent until the user stopped and started
        /// again. The value matches the delay the upstream 3.3.1 code used for exactly this failure.
        /// </remarks>
        private const int PlaybackResetDelayMs = 50;

        /// <summary>
        /// Upper bound, in milliseconds, for <see cref="Dispose"/> to wait for an in-flight playback body
        /// before the native systems are released.
        /// </summary>
        /// <remarks>
        /// The wait is bounded because a decode can be arbitrarily long: after the bound expires the systems
        /// are released anyway and rely on the body's own <see cref="_disposed"/> re-checks to bail out
        /// before its next native call.
        /// </remarks>
        private const int PLAYBACK_DRAIN_TIMEOUT_MS = 2000;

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
        /// The key is built by <c>BuildContainerKey</c> and combines the file path, the offset, the file length
        /// and the last write time, so a bank that was rebuilt or replaced in place misses the cache instead of
        /// replaying the audio that was decoded from the old bytes. The value carries the pin count that keeps
        /// a borrowed container alive while a playback session decodes from it.
        /// </remarks>
        private readonly ConcurrentDictionary<string, CachedContainer> _containerCache = new ConcurrentDictionary<string, CachedContainer>();

        /// <summary>
        /// Upper bound on cached containers. Each entry keeps a native stream and a file handle open, so an
        /// unbounded cache would hold one of each for every bank a session ever touched. When the bound is reached
        /// the least recently registered entries are dropped - released, or retired while a session still pins them.
        /// </summary>
        private const int MaxCachedContainers = 512;

        /// <summary>
        /// Registration order of the cached entries, used to pick eviction candidates. Guarded by
        /// <see cref="SyncLock"/>; the dictionary itself stays lock-free for reads.
        /// </summary>
        /// <remarks>
        /// Holds the entry instances rather than their keys, because an entry can leave the dictionary before its
        /// turn in the queue arrives (a file that changed under its offset, or an earlier eviction). Comparing the
        /// instance with the one the dictionary currently maps to is what makes the trim skip such a stale slot
        /// instead of evicting a live entry that happens to reuse the key.
        /// </remarks>
        private readonly Queue<CachedContainer> _containerCacheOrder = new Queue<CachedContainer>();

        /// <summary>
        /// The stat-qualified key currently cached for each stable "FilePath|Offset" key.
        /// </summary>
        /// <remarks>
        /// Registering a container under a new file state has to drop the entry that holds the previous state, and
        /// that entry can only be found through this map: the old key contains the old length and write time, which
        /// are no longer recomputable once the file changed. Guarded by <see cref="SyncLock"/>.
        /// </remarks>
        private readonly Dictionary<string, string> _containerKeysByLookup = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>
        /// Entries that left the cache (evicted by <see cref="MaxCachedContainers"/> or dropped by
        /// <see cref="ClearCache"/>) while a playback session was still borrowing them.
        /// </summary>
        /// <remarks>
        /// The dictionary no longer references them, so the last borrower is the only one left that can release
        /// the native stream; it does so once its pin count reaches zero. Guarded by <see cref="SyncLock"/>.
        /// </remarks>
        private readonly List<CachedContainer> _retiredContainers = new List<CachedContainer>();

        /// <summary>
        /// Set by <see cref="Dispose"/> before it releases the native systems, including the path where the release
        /// is skipped and the native objects are left to process teardown.
        /// </summary>
        /// <remarks>
        /// A cache entry that is released after this point only has its wrapper handle cleared, never passed to
        /// <c>Sound.release</c>: the system that owns the sound is gone, so the native call is an access violation,
        /// while clearing the wrapper just forgets a handle the shutdown is abandoning anyway.
        /// </remarks>
        private volatile bool _systemsReleased;

        /// <summary>
        /// Set at the start of <see cref="Dispose"/>, before the native systems are released, so a playback attempt
        /// that is still decoding does not publish a session against freed handles.
        /// </summary>
        private volatile bool _disposed;

        /// <summary>
        /// The number of playback bodies that are currently running, guarded by <see cref="SyncLock"/>.
        /// </summary>
        /// <remarks>
        /// Counted rather than derived from the task returned to the caller, because a body can start and even finish
        /// before the caller receives that task: the count is reserved under <see cref="SyncLock"/> together with the
        /// <see cref="_disposed"/> check, so a shutdown either sees it or prevents the reservation.
        /// </remarks>
        private int _activePlaybackBodies;

        /// <summary>
        /// Signalled while no playback body is running.
        /// </summary>
        /// <remarks>
        /// <see cref="Dispose"/> waits on this before it releases either FMOD system: a body that is already past its
        /// last cancellation check can still be inside <c>playSound</c> or <c>getSubSound</c>, and calling those on a
        /// released system is an access violation with no managed stack. The wait is bounded, and it happens on the
        /// pool-independent side of the body (every await in the body continues with ConfigureAwait(false)), so
        /// waiting for it from the UI thread cannot starve it. Never disposed: a body that outlives the timeout still
        /// signals it.
        /// </remarks>
        private readonly ManualResetEventSlim _playbackDrained = new ManualResetEventSlim(true);

        /// <summary>
        /// Whether <see cref="Initialize"/> produced a usable pair of FMOD systems.
        /// </summary>
        private volatile bool _isInitialized;

        /// <summary>
        /// Gets a value indicating whether the manager holds initialized FMOD systems.
        /// </summary>
        /// <remarks>
        /// A failed <see cref="Initialize"/> leaves the systems without a handle; every later native call would
        /// then fail somewhere unrelated (typically with "ERR_INVALID_HANDLE"). Callers can consult this flag, and
        /// the entry points that would otherwise reach into a zero handle report the condition themselves.
        /// </remarks>
        public bool IsInitialized => _isInitialized && !_disposed;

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
        /// <remarks>
        /// Read without <see cref="SyncLock"/> by the UI tick: the flag is a plain bool written under the lock, so
        /// the worst a racing read can do is report the previous value for one frame. It reports <c>false</c>
        /// once the manager is disposed, when no session can be alive any more.
        /// </remarks>
        public bool IsPlaying => !_disposed && _isPlaying;

        /// <summary>
        /// Gets the active FMOD Channel for the current playback session.
        /// </summary>
        /// <remarks>
        /// Returns a new, invalid Channel if no session is active. The session is read under
        /// <see cref="SyncLock"/> and only handed out while it is still valid: a caller that reads the handle
        /// without the lock would otherwise keep a copy of a channel that <see cref="Stop"/> may stop and clear
        /// one instruction later. Consumers that must call into the handle (the audio analyzer) still have to
        /// re-validate it under the same lock.
        /// </remarks>
        public FMOD.Channel CurrentChannel
        {
            get
            {
                lock (SyncLock)
                {
                    if (_disposed || _currentSession == null || !_currentSession.IsValid())
                    {
                        return new Channel();
                    }

                    return _currentSession.Channel;
                }
            }
        }

        /// <summary>
        /// Gets the active FMOD Sound being played in the current session.
        /// </summary>
        /// <remarks>
        /// Returns a new, invalid Sound if no session is active. Guarded like <see cref="CurrentChannel"/>: the
        /// handle is owned by the session (or by the container cache) and is freed when the session is torn down.
        /// </remarks>
        public FMOD.Sound CurrentSound
        {
            get
            {
                lock (SyncLock)
                {
                    if (_disposed || _currentSession == null || !_currentSession.IsValid())
                    {
                        return new Sound();
                    }

                    return _currentSession.PlayableSound;
                }
            }
        }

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
            /// Gets or sets the action that releases this session's pin on the container it borrowed from the
            /// <see cref="FmodManager"/> cache.
            /// </summary>
            /// <remarks>
            /// A pinned entry is never evicted or released while the session decodes from it, so the pin must be
            /// dropped exactly when the session lets go of the handle - that is, at the end of <see cref="Dispose"/>.
            /// <c>null</c> for sessions that created their own sound or play an event.
            /// </remarks>
            public Action ReleaseBorrowedContainer { get; set; }

            /// <summary>
            /// Set once the session released its handles, so a second <see cref="Dispose"/> or
            /// <see cref="Abandon"/> call cannot release the same native object twice.
            /// </summary>
            private bool _released;

            /// <summary>
            /// Gets whether this session already released its native handles.
            /// </summary>
            internal bool IsReleased => _released;

            /// <summary>
            /// Gets or sets a value indicating whether playback is paused.
            /// </summary>
            /// <remarks>
            /// FMOD reports a paused channel as <c>isPlaying == false</c>, exactly like a completed one, so the
            /// playing flag alone cannot tell a pause from a completion. The value is recorded here whenever
            /// <see cref="TogglePause"/> succeeds and is refreshed from <c>Channel.getPaused</c> or
            /// <c>EventInstance.getPaused</c> by every <see cref="GetPlaybackStatus"/> read; the finish test then
            /// counts a paused session as alive so a pause is never mistaken for "the sound is over".
            /// </remarks>
            public bool IsPaused { get; set; }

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
                if (_released)
                {
                    return;
                }
                _released = true;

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

                // Release the cache pin last: the container stays alive until this point, which is exactly how
                // long the session may still need its stream.
                Action releaseContainer = ReleaseBorrowedContainer;
                ReleaseBorrowedContainer = null;
                releaseContainer?.Invoke();
            }

            /// <summary>
            /// Drops every wrapper handle of this session without calling into FMOD.
            /// </summary>
            /// <remarks>
            /// Used when a playback attempt is discarded after <see cref="Dispose"/> already released the FMOD
            /// systems: <c>Channel.stop</c> or <c>Sound.release</c> on a handle whose system is gone is an access
            /// violation with no managed stack, while clearing the wrapper only drops a value the process is
            /// abandoning anyway. The cache pin is dropped as usual - dropping it only decrements a counter while the
            /// systems are still alive, and the release of an already retired entry is skipped once they are gone.
            /// </remarks>
            public void Abandon()
            {
                _released = true;
                Channel.clearHandle();
                EventInstance.clearHandle();
                LoadedSound.clearHandle();
                PlayableSound.clearHandle();

                // Dropping the pin is safe even here: it only decrements a counter and, for an entry the cache already
                // retired, releases its stream - which that path skips natively once the systems are gone. Leaving the
                // pin behind would instead keep the entry in the retired list for the rest of the process.
                Action releaseContainer = ReleaseBorrowedContainer;
                ReleaseBorrowedContainer = null;
                releaseContainer?.Invoke();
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
        /// Output buffer length, in samples, used by the mixer.
        /// </summary>
        /// <remarks>
        /// The default on this machine is 512 samples over 4 buffers, which is about 43 ms at 48 kHz. That delay sits
        /// between <c>playSound</c> and the moment the first sample reaches the speakers, so every playback - including
        /// one started by the Play button, which takes no other delay - was heard that much later. Halving the block
        /// and using three of them brings it to about 16 ms, short enough for a click to be heard immediately while
        /// still leaving the mixer enough slack to survive a busy UI thread.
        /// </remarks>
        private const uint DSP_BUFFER_LENGTH = 256;

        /// <summary>Number of output buffers used by the mixer; see <see cref="DSP_BUFFER_LENGTH"/>.</summary>
        private const int DSP_BUFFER_COUNT = 3;

        /// <summary>
        /// Initializes the FMOD Studio and Core systems.
        /// </summary>
        /// <returns><c>true</c> if initialization was successful; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// The result is also recorded in <see cref="IsInitialized"/>, which stays <c>false</c> after a failure so
        /// callers can tell a live manager from one whose systems never got a handle. Repeating the call after a
        /// failure is allowed and starts from a clean state.
        /// </remarks>
        public bool Initialize()
        {
            try
            {
                // Create and initialize the FMOD Studio and Core System instances.
                Utilities.CheckFmodResult(FMOD.Studio.System.create(out _studioSystem));
                Utilities.CheckFmodResult(_studioSystem.getCoreSystem(out _coreSystem));

                // Shrink the output buffer before the engine opens the device: the setting only applies while the
                // system is still uninitialized. A failure is not fatal - the default buffer just keeps the larger
                // delay - so the result is only traced.
                RESULT bufferResult = _coreSystem.setDSPBufferSize(DSP_BUFFER_LENGTH, DSP_BUFFER_COUNT);
                if (bufferResult != RESULT.OK)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"FmodManager: setDSPBufferSize({DSP_BUFFER_LENGTH}, {DSP_BUFFER_COUNT}) was refused: {bufferResult}");
                }

                Utilities.CheckFmodResult(_studioSystem.initialize(MAX_VIRTUAL_CHANNELS, STUDIO_INIT_FLAGS, CORE_INIT_FLAGS, IntPtr.Zero));

                // Published last, so the flag is only ever set once both systems are usable.
                _isInitialized = true;
                return true;
            }
            catch (Exception)
            {
                // FMOD initialization failed; ensure systems are not left in a partially valid state.
                _isInitialized = false;
                if (_studioSystem.isValid())
                {
                    _studioSystem.release();
                    // Clear the handle to maintain consistency with the Dispose method's cleanup logic.
                    _studioSystem.clearHandle();
                }
                _coreSystem.clearHandle();
                return false;
            }
        }

        /// <summary>
        /// Disposes of the FmodManager and releases all FMOD resources, including cached containers.
        /// </summary>
        /// <remarks>
        /// The disposal order is critical: mark the manager disposed, stop active playback, wait for the playback body
        /// that is still in flight, then clear caches and finally release the FMOD system instances. The wait matters:
        /// a body that already passed its last cancellation check can still be inside <c>playSound</c> or
        /// <c>getSubSound</c>, and releasing the systems underneath it is a native access violation with no managed
        /// stack to explain it.
        /// The wait is bounded and happens outside <see cref="SyncLock"/>, so it can neither deadlock on the lock the
        /// body needs nor outlive a decode that ignores the cancellation.
        /// The release itself runs inside <see cref="SyncLock"/>, the lock every other user of these systems shares -
        /// the playback bodies and the service workers that hold their own struct copies of the Studio/Core systems.
        /// A worker that is inside a native call when the shutdown starts therefore completes that call before
        /// <c>unloadAll</c> and <c>release</c> can run, and <c>_systemsReleased</c> is published before the lock is
        /// dropped, so a cache entry released from that point on only has its wrapper handle cleared. A drain that
        /// timed out leaves the native objects to process teardown instead: only the wrappers are dropped, so nothing
        /// calls into them any more and the handles themselves are never freed underneath a worker.
        /// </remarks>
        public void Dispose()
        {
            // Published before the native systems are released, so a playback attempt that is still decoding can see
            // it and refrain from installing a session against handles that are about to be freed, and so the body
            // re-checks below turn into immediate bail-outs.
            _disposed = true;

            // Stop any active playback and cancel pending tasks.
            Stop();
            _playCts?.Cancel();

            // Wait for the playback body before releasing anything. The count is reserved together with this flag, so
            // either a running body is visible here or no new one can start; the wait is bounded because a decode can
            // take arbitrarily long, and after it the systems are released anyway with the body's own re-checks
            // keeping it away from them. It runs outside SyncLock on purpose: the body needs that lock to finish, so
            // holding it here would deadlock instead of draining.
            bool drained = _playbackDrained.Wait(PLAYBACK_DRAIN_TIMEOUT_MS);

            _playCts?.Dispose();
            // Clear the reference so a later Stop cannot cancel an already-disposed source.
            _playCts = null;

            // Thread-safely release the FMOD systems and all cached assets.
            lock (SyncLock)
            {
                if (!drained)
                {
                    // A body that ignored the shutdown deadline may still be about to call into these systems. Even
                    // though every one of its calls is now guarded by its own _disposed re-check, one of them (the
                    // managed decode fallback) can be waiting on this very lock: releasing underneath it would be the
                    // very access violation this drain exists to prevent. The native objects are therefore left to
                    // process teardown, and only the wrappers are dropped so nothing calls into them any more.
                    _systemsReleased = true;
                    ClearCache();
                    _studioSystem.clearHandle();
                    _coreSystem.clearHandle();
                    _isInitialized = false;
                    System.Diagnostics.Debug.WriteLine("FmodManager: the playback body outlived the shutdown deadline; the native systems were left to process teardown.");
                    return;
                }

                // Release all cached containers. The systems are still alive here, so the streams can still be
                // released natively; container entries the drain could not save would only have their wrapper
                // cleared from the next line on, because the system that owns them is gone.
                ClearCache();
                _systemsReleased = true;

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

                _isInitialized = false;
            }
        }

        #endregion

    }
}