/**
 * @file FmodManager.Cache.cs
 * @brief Partial of the FmodManager facade: global container caching and the core engine loop.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>FmodManager</c> class (the FMOD engine facade).
 * It holds the global FSB container cache (register, lookup, clear) and the tick-driven
 * engine update, which advances the Studio system and only falls back to the core system when Studio is unusable.
 * The code is a verbatim move from the former single-file FmodManager.cs.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-11-13
 */

using System.Collections.Generic;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FmodManager
    {
        #region 5. Container Caching Logic

        #region Register & Lookup
        /// <summary>
        /// Registers an open FMOD Sound container into the cache for reuse.
        /// </summary>
        /// <remarks>
        /// This allows subsequent playback or extraction requests to reuse the handle,
        /// which is critical for instant playback of sounds within large FSB files.
        /// </remarks>
        /// <param name="path">The source file path, used as part of the cache key. Must not be null.</param>
        /// <param name="offset">The file offset, used as part of the cache key.</param>
        /// <param name="sound">The open FMOD Sound handle to cache. Must be a valid handle.</param>
        /// <returns>
        /// <c>true</c> when the cache took ownership of <paramref name="sound"/>; <c>false</c> when an entry for the
        /// same key already exists, in which case the caller still owns the handle and must release it.
        /// </returns>
        public bool RegisterContainer(string path, long offset, Sound sound)
        {
            if (!sound.hasHandle())
            {
                return false;
            }

            string key = $"{path}|{offset}";

            // A handle that loses the race never enters the cache, so nothing else would ever release it. Reporting
            // the loss lets the caller release it once its sub-sound walk is done.
            bool added = _containerCache.TryAdd(key, sound);
            if (!added)
            {
                return false;
            }

            // Track the registration order and evict the oldest entries once the bound is reached. Both the queue and
            // the release run under SyncLock, but the dictionary lookup path is lock-free, so a reader can still observe
            // a handle that an eviction is removing and releasing.
            lock (SyncLock)
            {
                _containerCacheOrder.Enqueue(key);

                // Eviction is only safe while no playback session is alive: a session borrows a cached container
                // without owning it (OwnsSoundAsset = false), so releasing that entry would free the handle the
                // session is decoding from. Loads stop playback before analysing, which is when registrations happen,
                // so the bound is still enforced in practice; a registration made during playback leaves the cache
                // above the cap until a later registration runs the eviction loop.
                if (_currentSession != null)
                {
                    return true;
                }

                while (_containerCacheOrder.Count > MaxCachedContainers)
                {
                    string oldest = _containerCacheOrder.Dequeue();
                    if (_containerCache.TryRemove(oldest, out Sound evicted))
                    {
                        Sound toRelease = evicted;
                        Utilities.SafeRelease(ref toRelease);
                    }
                }
            }

            return true;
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

        #endregion
        #region Cache Clear
        /// <summary>
        /// Clears and releases all cached container handles.
        /// </summary>
        /// <remarks>
        /// The cache owns every container registered through <see cref="RegisterContainer"/> and is the only code
        /// that releases them. Playback sessions borrow these handles without owning them, so the active session
        /// must be stopped first (as <see cref="Dispose"/> and the asset-loading flow do) to avoid releasing a
        /// container that a live session still references. The whole operation runs under <see cref="SyncLock"/>
        /// so it cannot interleave with the FMOD calls of a running playback or update: the entries are
        /// snapshotted, the dictionary is emptied, and only then are the snapshotted handles released. The
        /// releases are a short, bounded operation and are performed inside the lock; TryGetCachedContainer
        /// is lock-free, though, so a lookup can still observe a handle while or after it is released.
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
                _containerCacheOrder.Clear();

                foreach (Sound entry in cached)
                {
                    Sound s = entry;
                    Utilities.SafeRelease(ref s);
                }
            }
        }

        #endregion
        #endregion

        #region 6. Core Engine Loop

        /// <summary>
        /// Updates the FMOD systems, allowing for asynchronous operations and state changes to be processed.
        /// </summary>
        /// <remarks>
        /// This method must be called regularly (e.g., in a UI timer tick) for FMOD to function correctly.
        /// All FMOD API calls are wrapped in a lock to ensure thread safety.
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
    }
}