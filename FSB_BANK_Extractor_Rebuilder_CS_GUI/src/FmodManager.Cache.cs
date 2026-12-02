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
 *  - Last Update: 2026-12-03
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FmodManager
    {
        #region 5. Container Caching Logic

        #region Cache Entry Types
        /// <summary>
        /// A cached container handle together with the pin count that keeps it alive while a playback session or the
        /// registering parser still uses it.
        /// </summary>
        /// <remarks>
        /// Every member is guarded by <see cref="SyncLock"/>. A playback session never owns a cached container, so
        /// the cache cannot decide on its own that an entry is free to be released: an entry with an outstanding pin
        /// is retired (removed from the dictionary but kept alive in <c>_retiredContainers</c>) and released by the
        /// session that drops the last pin.
        /// </remarks>
        internal sealed class CachedContainer
        {
            /// <summary>
            /// Initializes a new instance of the <see cref="CachedContainer"/> class.
            /// </summary>
            /// <param name="lookupKey">The caller-visible key, "FilePath|Offset".</param>
            /// <param name="key">The stat-qualified key, "FilePath|Offset|Length|LastWriteUtcTicks".</param>
            /// <param name="sound">The open container handle the cache now owns.</param>
            public CachedContainer(string lookupKey, string key, Sound sound)
            {
                LookupKey = lookupKey;
                Key = key;
                Sound = sound;
            }

            /// <summary>
            /// Gets the caller-visible key, "FilePath|Offset", that identifies the container regardless of the state
            /// of the file it was opened from.
            /// </summary>
            public string LookupKey { get; }

            /// <summary>
            /// Gets the stat-qualified key, "FilePath|Offset|Length|LastWriteUtcTicks".
            /// </summary>
            public string Key { get; }

            /// <summary>
            /// Gets or sets the open container handle. Cleared when the cache releases it.
            /// </summary>
            public Sound Sound { get; set; }

            /// <summary>
            /// Gets or sets the number of playback sessions and parse leases currently using this container.
            /// </summary>
            public int PinCount { get; set; }

            /// <summary>
            /// Gets or sets a value indicating whether the entry already left the dictionary, so the last unpin
            /// releases it instead of the eviction path.
            /// </summary>
            public bool Retired { get; set; }
        }

        /// <summary>
        /// Keeps a registered container pinned for as long as the caller that registered it still calls into the
        /// native handle. Disposing the lease drops the pin exactly once.
        /// </summary>
        /// <remarks>
        /// The parser registers an open container and then reads sub-sounds and metadata from the same handle outside
        /// the registration lock. Without this pin, an eviction or a cache clear could release the handle while that
        /// read was still in progress. The cache keeps its own ownership; the lease only adds the temporary pin that
        /// makes the entry retire instead of release.
        /// </remarks>
        public sealed class ContainerLease : IDisposable
        {
            private FmodManager _owner;
            private CachedContainer _entry;

            /// <summary>
            /// Initializes a new lease for one pinned cache entry.
            /// </summary>
            /// <param name="owner">The cache that owns the entry.</param>
            /// <param name="entry">The pinned entry.</param>
            internal ContainerLease(FmodManager owner, CachedContainer entry)
            {
                _owner = owner;
                _entry = entry;
            }

            /// <summary>
            /// Gets whether <see cref="Dispose"/> has not been called yet.
            /// </summary>
            public bool IsValid => Volatile.Read(ref _entry) != null;

            /// <summary>
            /// Drops the pin. Calling it twice is a no-op, and it is safe after the manager was disposed.
            /// </summary>
            public void Dispose()
            {
                // Cleared before unpinning, so a second call - or a call racing this one - cannot drop another
                // holder's pin.
                CachedContainer entry = Interlocked.Exchange(ref _entry, null);
                if (entry == null)
                {
                    return;
                }

                FmodManager owner = Interlocked.Exchange(ref _owner, null);
                owner?.UnpinCachedContainer(entry);
            }
        }

        #endregion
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
        /// A lease that keeps the entry pinned until it is disposed; <c>null</c> when the cache cannot take the
        /// handle (invalid handle, no initialized system, or this exact file state is already cached), in which case
        /// the caller still owns the handle and must release it.
        /// </returns>
        public ContainerLease RegisterContainer(string path, long offset, Sound sound)
        {
            if (!sound.hasHandle() || !_isInitialized)
            {
                return null;
            }

            string lookupKey = BuildContainerLookupKey(path, offset);
            ReadContainerFileIdentity(path, out long fileLength, out long fileWriteTicks);
            string key = BuildContainerKey(lookupKey, fileLength, fileWriteTicks);

            // The whole registration runs under SyncLock: it decides whether the entry already held for this offset
            // has to be dropped, which must not interleave with an eviction, a clear or a pinning lookup.
            lock (SyncLock)
            {
                if (_containerCache.ContainsKey(key))
                {
                    // A handle that loses the race never enters the cache, so nothing else would ever release it.
                    // Reporting the loss lets the caller release it once its sub-sound walk is done.
                    return null;
                }

                // A rebuilt or replaced file opens again from its new bytes, so any entry still holding the previous
                // version of the same offset is stale: its stream replays audio the file no longer contains and its
                // file handle is what fights the rebuild's own replace/delete step. That entry is dropped here (or
                // retired, when a session is still reading from it) instead of being left to the eviction bound.
                RetirePreviousVersion(lookupKey, key);

                // Pinned before it becomes visible: from this point an eviction, a stale-key drop or a clear retires
                // the entry instead of releasing the handle the registering caller is still reading from.
                var entry = new CachedContainer(lookupKey, key, sound) { PinCount = 1 };

                // Allocated before the entry is published, so a failure here leaves no pin behind.
                var lease = new ContainerLease(this, entry);

                try
                {
                    // The same instance goes into the dictionary and the registration order, so the trim can tell a
                    // current entry from a slot that is already stale when it reaches the front of the queue.
                    _containerCache[key] = entry;
                    _containerCacheOrder.Enqueue(entry);
                    TrimContainerCache();
                }
                catch
                {
                    // Publishing failed (extremely rare: allocation or a native release during the trim). The caller
                    // never received the lease and still owns the handle, so withdraw the entry instead of leaving a
                    // pinned, dangling handle in the cache.
                    if (_containerCache.TryGetValue(key, out CachedContainer current) && ReferenceEquals(current, entry))
                    {
                        _containerCache.TryRemove(key, out _);
                    }

                    _retiredContainers.Remove(entry);

                    if (_containerKeysByLookup.TryGetValue(lookupKey, out string mappedKey)
                        && string.Equals(mappedKey, key, StringComparison.Ordinal))
                    {
                        _containerKeysByLookup.Remove(lookupKey);
                    }

                    entry.PinCount = 0;
                    throw;
                }

                return lease;
            }
        }

        /// <summary>
        /// Attempts to retrieve an open container handle from the cache.
        /// </summary>
        /// <param name="path">The source file path of the container. Must not be null.</param>
        /// <param name="offset">The file offset of the container.</param>
        /// <param name="sound">When this method returns, contains the cached sound if found; otherwise, an invalid handle. This parameter is passed uninitialized.</param>
        /// <returns><c>true</c> if a cached handle was found; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// A plain lookup that does not pin the entry, so the handle it hands out may be released by an eviction or
        /// by <see cref="ClearCache"/> at any moment. Playback must not use it, because it decodes from the handle
        /// across several native calls; the load path pins the entry for as long as its session lives instead.
        /// </remarks>
        public bool TryGetCachedContainer(string path, long offset, out Sound sound)
        {
            // The file identity is read before the lock, so the critical section below only does dictionary work:
            // a slow or network path would otherwise block the UI tick and every other FMOD caller.
            ReadContainerFileIdentity(path, out long fileLength, out long fileWriteTicks);

            lock (SyncLock)
            {
                CachedContainer entry = FindCurrentEntry(path, offset, fileLength, fileWriteTicks);
                if (entry != null)
                {
                    sound = entry.Sound;
                    return true;
                }
            }

            sound = new Sound();
            return false;
        }

        /// <summary>
        /// Looks up a cached container and pins it for the caller.
        /// </summary>
        /// <param name="path">The source file path of the container. Must not be null.</param>
        /// <param name="offset">The file offset of the container.</param>
        /// <param name="fileLength">The file length in bytes, as read before <see cref="SyncLock"/> was taken.</param>
        /// <param name="fileWriteTicks">The file's last write time in UTC ticks, as read before <see cref="SyncLock"/> was taken.</param>
        /// <param name="sound">When this method returns <c>true</c>, the cached handle to borrow; otherwise, an invalid handle.</param>
        /// <param name="pinnedEntry">When this method returns <c>true</c>, the pinned entry the caller must unpin through <see cref="UnpinCachedContainer"/> once it no longer decodes from the handle.</param>
        /// <returns><c>true</c> if a pinned handle was handed out; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// A pinned entry is never evicted and never released by <see cref="ClearCache"/>, which closes the window
        /// between the lookup and the commit of the playback session: a load that starts while a session is being
        /// prepared can no longer free the stream that session is about to play. Callers must hold
        /// <see cref="SyncLock"/>, so no eviction can slip in between the lookup and the pin, and must pass the file
        /// identity they read through <see cref="ReadContainerFileIdentity"/> before taking it, so the lookup itself
        /// performs no filesystem access.
        /// </remarks>
        private bool TryPinCachedContainer(string path, long offset, long fileLength, long fileWriteTicks, out Sound sound, out CachedContainer pinnedEntry)
        {
            CachedContainer entry = FindCurrentEntry(path, offset, fileLength, fileWriteTicks);
            if (entry != null)
            {
                entry.PinCount++;
                sound = entry.Sound;
                pinnedEntry = entry;
                return true;
            }

            sound = new Sound();
            pinnedEntry = null;
            return false;
        }

        /// <summary>
        /// Finds the entry whose stream was opened from the file as it is now.
        /// </summary>
        /// <param name="path">The source file path of the container.</param>
        /// <param name="offset">The file offset of the container.</param>
        /// <param name="fileLength">The file length in bytes, as read before <see cref="SyncLock"/> was taken.</param>
        /// <param name="fileWriteTicks">The file's last write time in UTC ticks, as read before <see cref="SyncLock"/> was taken.</param>
        /// <returns>The matching entry, or <c>null</c> when the cache holds nothing usable for this container.</returns>
        /// <remarks>
        /// Callers must hold <see cref="SyncLock"/>, and must pass the identity of the file as it is now - read through
        /// <see cref="ReadContainerFileIdentity"/> before they took the lock, so this lookup performs no filesystem
        /// access of its own and cannot stall the critical section on a slow or network path. The cached key carries
        /// that length and write time, so a rebuilt or replaced bank misses here instead of replaying the audio decoded
        /// from its old bytes; the entry that still holds those old bytes is dropped in the same breath, which releases
        /// its file handle rather than leaving it to the eviction bound. A file that cannot be interrogated yields the
        /// 0/0 identity, which keeps that stale-entry handling exactly as it was: the entry registered for the last
        /// state the file did report is dropped, and nothing is ever replayed from bytes that may have changed.
        /// </remarks>
        private CachedContainer FindCurrentEntry(string path, long offset, long fileLength, long fileWriteTicks)
        {
            string lookupKey = BuildContainerLookupKey(path, offset);
            string key = BuildContainerKey(lookupKey, fileLength, fileWriteTicks);

            if (_containerCache.TryGetValue(key, out CachedContainer entry))
            {
                return entry;
            }

            if (_containerKeysByLookup.TryGetValue(lookupKey, out string previousKey) &&
                !string.Equals(previousKey, key, StringComparison.Ordinal) &&
                _containerCache.TryRemove(previousKey, out CachedContainer stale))
            {
                DropEntry(stale);
            }

            return null;
        }

        #endregion
        #region Cache Unpin
        /// <summary>
        /// Drops one pin from a cached container and releases the entry when it was already retired.
        /// </summary>
        /// <param name="entry">The entry returned by the pinning lookup. Ignored when <c>null</c>.</param>
        /// <remarks>
        /// Takes <see cref="SyncLock"/> itself, and <c>Monitor</c> is re-entrant for the calling thread, so this is
        /// safe both from the session tear-down that already holds the lock and from a session discarded outside it.
        /// </remarks>
        private void UnpinCachedContainer(CachedContainer entry)
        {
            if (entry == null)
            {
                return;
            }

            lock (SyncLock)
            {
                if (entry.PinCount > 0)
                {
                    entry.PinCount--;
                }

                if (entry.PinCount == 0 && entry.Retired)
                {
                    _retiredContainers.Remove(entry);
                    ReleaseCachedSound(entry);
                }
            }
        }

        #endregion
        #region Cache Clear
        /// <summary>
        /// Clears and releases all cached container handles.
        /// </summary>
        /// <remarks>
        /// The cache owns every container registered through <see cref="RegisterContainer"/> and is the only code
        /// that releases them. Entries a playback session or the registering parser still needs are retired instead of released:
        /// the session drops its pin while it disposes and that last unpin frees the handle, so clearing the cache
        /// for a new load cannot pull the stream out from under playback. The whole operation runs under
        /// <see cref="SyncLock"/> so it cannot interleave with the FMOD calls of a running playback or update: the
        /// entries are snapshotted, the dictionary is emptied, and only then are the snapshotted handles released.
        /// </remarks>
        public void ClearCache()
        {
            lock (SyncLock)
            {
                // Snapshot the entries and empty the dictionary before releasing anything, so the cache is
                // guaranteed to be empty even if a release throws, and a concurrent registration cannot race
                // the releases.
                var cached = new List<CachedContainer>(_containerCache.Values);
                _containerCache.Clear();
                _containerCacheOrder.Clear();
                _containerKeysByLookup.Clear();

                foreach (CachedContainer entry in cached)
                {
                    DropEntry(entry);
                }

                // Retired entries whose borrower is gone have no owner left but this list, so the clear releases
                // them too. The ones still pinned stay until their session disposes.
                for (int i = _retiredContainers.Count - 1; i >= 0; i--)
                {
                    CachedContainer retired = _retiredContainers[i];
                    if (retired.PinCount == 0)
                    {
                        _retiredContainers.RemoveAt(i);
                        ReleaseCachedSound(retired);
                    }
                }
            }
        }

        #endregion
        #region Trim & Eviction
        /// <summary>
        /// Enforces <see cref="MaxCachedContainers"/> on the registration order queue.
        /// </summary>
        /// <remarks>
        /// The lock is taken here rather than required from the caller, so the trim can also run after a session
        /// teardown outside the critical section that disposes it. <c>Monitor</c> is re-entrant, so the call from
        /// <see cref="RegisterContainer"/> - which already holds it - keeps working unchanged. Pinned entries are
        /// retired instead of skipped, so the bound holds even while a session plays: the entry leaves the dictionary
        /// at once and its native stream is released when the session drops the last pin. It runs from
        /// <see cref="RegisterContainer"/> and again from the session tear-down, so a cache that grew while playback
        /// was active is trimmed as soon as that playback ends instead of staying above the cap for the rest of the
        /// session.
        /// </remarks>
        private void TrimContainerCache()
        {
            lock (SyncLock)
            {
                // Both the queue and the dictionary are bounded, because a registration whose file changed drops the
                // previous entry but leaves its queue slot behind: driving the loop on the queue alone would let those
                // slots accumulate, and driving it on the dictionary alone would let the queue grow instead.
                while (_containerCacheOrder.Count > MaxCachedContainers || _containerCache.Count > MaxCachedContainers)
                {
                    if (_containerCacheOrder.Count == 0)
                    {
                        return;
                    }

                    CachedContainer candidate = _containerCacheOrder.Dequeue();
                    if (candidate == null)
                    {
                        continue;
                    }

                    if (_containerCache.TryGetValue(candidate.Key, out CachedContainer current) &&
                        ReferenceEquals(current, candidate))
                    {
                        _containerCache.TryRemove(candidate.Key, out _);
                        DropEntry(candidate);
                    }
                }
            }
        }

        /// <summary>
        /// Removes the cache entry that holds an older version of the same file offset.
        /// </summary>
        /// <param name="lookupKey">The caller-visible key of the container that was just registered.</param>
        /// <param name="currentKey">The stat-qualified key of the container that was just registered.</param>
        /// <remarks>
        /// Callers must hold <see cref="SyncLock"/>. Only the entry recorded for the same "FilePath|Offset" is a
        /// candidate, so several containers opened from one file at different offsets never evict each other.
        /// </remarks>
        private void RetirePreviousVersion(string lookupKey, string currentKey)
        {
            if (_containerKeysByLookup.TryGetValue(lookupKey, out string previousKey) &&
                !string.Equals(previousKey, currentKey, StringComparison.Ordinal) &&
                _containerCache.TryRemove(previousKey, out CachedContainer stale))
            {
                DropEntry(stale);
            }

            _containerKeysByLookup[lookupKey] = currentKey;
        }

        /// <summary>
        /// Removes an entry from the cache bookkeeping and releases or retires its handle.
        /// </summary>
        /// <param name="entry">The entry to drop.</param>
        /// <remarks>
        /// Callers must hold <see cref="SyncLock"/>. A pinned entry cannot be released yet - a session is decoding
        /// from it - so it is flagged as retired and kept alive until its pin count drops to zero.
        /// </remarks>
        private void DropEntry(CachedContainer entry)
        {
            if (entry == null)
            {
                return;
            }

            if (_containerKeysByLookup.TryGetValue(entry.LookupKey, out string currentKey) &&
                string.Equals(currentKey, entry.Key, StringComparison.Ordinal))
            {
                _containerKeysByLookup.Remove(entry.LookupKey);
            }

            if (entry.PinCount > 0)
            {
                if (!entry.Retired)
                {
                    entry.Retired = true;
                    _retiredContainers.Add(entry);
                }
                return;
            }

            ReleaseCachedSound(entry);
        }

        /// <summary>
        /// Releases the native stream of a cache entry.
        /// </summary>
        /// <param name="entry">The entry whose handle is no longer needed by anyone.</param>
        /// <remarks>
        /// Callers must hold <see cref="SyncLock"/>. The wrapper handle is dropped even when the native release is
        /// skipped: once the FMOD systems are gone, calling <c>Sound.release</c> on a handle taken from them is an
        /// access violation, while clearing the wrapper only forgets a value the shutdown is abandoning anyway.
        /// </remarks>
        private void ReleaseCachedSound(CachedContainer entry)
        {
            Sound sound = entry.Sound;
            entry.Sound = new Sound();

            if (_systemsReleased)
            {
                sound.clearHandle();
                return;
            }

            Utilities.SafeRelease(ref sound);
        }

        #endregion
        #region Cache Keys & File Identity
        /// <summary>
        /// Builds the part of a cache key that is stable for a file offset.
        /// </summary>
        /// <param name="path">The source file path of the container.</param>
        /// <param name="offset">The file offset of the container.</param>
        /// <returns>The key without the file's state, "FilePath|Offset".</returns>
        private static string BuildContainerLookupKey(string path, long offset)
        {
            return $"{path}|{offset}";
        }

        /// <summary>
        /// Builds the full cache key from the state of the file the container is opened from.
        /// </summary>
        /// <param name="lookupKey">The stable key, "FilePath|Offset".</param>
        /// <param name="fileLength">The file length in bytes, or 0 when the file could not be interrogated.</param>
        /// <param name="fileWriteTicks">The file's last write time in UTC ticks, or 0 when the file could not be interrogated.</param>
        /// <returns>The stat-qualified key, "FilePath|Offset|Length|LastWriteUtcTicks".</returns>
        /// <remarks>
        /// A rebuilt bank is overwritten in place and nothing calls <see cref="ClearCache"/> afterwards, so a key
        /// made of the path and the offset alone kept replaying the audio decoded from the old bytes. Adding the
        /// length and the last write time makes a modified file miss the cache naturally, while an unchanged file
        /// keeps the very same key and therefore still hits. The state is passed in by the caller - read through
        /// <see cref="ReadContainerFileIdentity"/> before it took <see cref="SyncLock"/> - so building a key never
        /// touches the filesystem and never runs I/O inside a critical section.
        /// </remarks>
        private static string BuildContainerKey(string lookupKey, long fileLength, long fileWriteTicks)
        {
            return $"{lookupKey}|{fileLength}|{fileWriteTicks}";
        }

        /// <summary>
        /// Reads the identity of the file a container is opened from, for use in a cache key.
        /// </summary>
        /// <param name="path">The source file path of the container. May be <c>null</c>.</param>
        /// <param name="fileLength">When this method returns, the file length in bytes, or 0 when the file could not be interrogated.</param>
        /// <param name="fileWriteTicks">When this method returns, the file's last write time in UTC ticks, or 0 when the file could not be interrogated.</param>
        /// <remarks>
        /// Separate from <see cref="BuildContainerKey"/> so callers can read the state before they take
        /// <see cref="SyncLock"/>: the stat is the only part of a cache lookup that touches the filesystem, and running
        /// it under the lock let a slow or network path block the UI tick and every other FMOD caller.
        /// The stat is one directory entry lookup - far cheaper than the container header parse it saves - and a file
        /// that cannot be interrogated degrades to the stable 0/0 pair instead of throwing, so a cache lookup never
        /// becomes a reason for playback to fail.
        /// </remarks>
        private static void ReadContainerFileIdentity(string path, out long fileLength, out long fileWriteTicks)
        {
            fileLength = 0;
            fileWriteTicks = 0;

            try
            {
                var file = new FileInfo(path);
                if (file.Exists)
                {
                    fileLength = file.Length;
                    fileWriteTicks = file.LastWriteTimeUtc.Ticks;
                }
            }
            catch (Exception)
            {
                // An inaccessible or vanished file cannot carry state; the 0/0 pair keeps the key stable.
                fileLength = 0;
                fileWriteTicks = 0;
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
            // Update the Studio system within a lock to ensure thread safety. It drives the core system it was created
            // from, so calling System::update on that core handle as well ran the mixer and the DSP graph a second time
            // on every tick.
            lock (SyncLock)
            {
                if (_studioSystem.isValid())
                {
                    _studioSystem.update();
                    return;
                }

                // Without Studio the core system is the only thing that can advance; this is the released/degraded
                // state, not the normal one.
                if (_coreSystem.hasHandle())
                {
                    _coreSystem.update();
                }
            }
        }

        #endregion
    }
}
