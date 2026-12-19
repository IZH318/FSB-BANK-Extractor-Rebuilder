/**
 * @file Utilities.AudioInfo.cs
 * @brief Partial of the Utilities helper class: Audio Info Extraction and FSB5 Header Parsing.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. It holds the members that summarise FMOD
 * <c>Sound</c> objects and that parse FSB5 container headers, sample headers and loop info.
 * The file began as a verbatim move from the former single-file Utilities.cs and has been extended since.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-03
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using FMOD; // Core API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region Audio Info Extraction

        /// <summary>
        /// Extracts summary information for an entire FSB container <see cref="Sound"/> object.
        /// </summary>
        /// <param name="containerSound">The FMOD Sound object representing the FSB container. An invalid handle is gracefully handled.</param>
        /// <returns>A FsbContainerInfo struct populated with container-level details, or an empty struct if the sound handle is invalid.</returns>
        public static FsbContainerInfo GetFsbContainerInfo(Sound containerSound)
        {
            var info = new FsbContainerInfo();

            // Use hasHandle() to check for validity instead of a null check.
            if (!containerSound.hasHandle())
            {
                return info;
            }

            // Retrieve basic container properties including structure and format.
            containerSound.getNumSubSounds(out info.NumSubSounds);
            containerSound.getLength(out info.LengthMs, TIMEUNIT.MS);
            containerSound.getFormat(out info.Type, out info.Format, out info.Channels, out info.Bits);
            containerSound.getMode(out info.Mode);

            // Retrieve default playback settings.
            containerSound.getDefaults(out float frequency, out int priority);
            info.Frequency = (int)frequency;
            info.Priority = priority;

            // Retrieve and parse metadata tags attached to the container.
            info.Tags = new List<string>();
            containerSound.getNumTags(out int numTags, out _);
            for (int i = 0; i < numTags; i++)
            {
                if (containerSound.getTag(null, i, out TAG tag) == RESULT.OK)
                {
                    string tagName = tag.name;
                    string tagVal = $"[{tag.type}] {tagName} ({tag.datatype}, {tag.datalen} bytes)";
                    if ((tag.datatype == TAGDATATYPE.STRING || tag.datatype == TAGDATATYPE.STRING_UTF8) && tag.data != IntPtr.Zero)
                    {
                        string content = Marshal.PtrToStringAnsi(tag.data);
                        tagVal = $"[{tagName}]: {content}";
                    }
                    info.Tags.Add(tagVal);
                }
            }

            // Retrieve synchronization points defined in the container.
            info.SyncPoints = new List<string>();
            containerSound.getNumSyncPoints(out int numSyncPoints);
            for (int i = 0; i < numSyncPoints; i++)
            {
                if (containerSound.getSyncPoint(i, out IntPtr pointPtr) == RESULT.OK)
                {
                    if (containerSound.getSyncPointInfo(pointPtr, out string syncName, MAX_NAME_LENGTH, out uint offset, TIMEUNIT.MS) == RESULT.OK)
                    {
                        info.SyncPoints.Add($"[{i}] {syncName} @ {offset}ms");
                    }
                }
            }

            return info;
        }

        /// <summary>
        /// Extracts detailed audio information from an FMOD <see cref="Sound"/> object.
        /// </summary>
        /// <param name="sub">The FMOD Sound object representing a sub-sound. Must have a valid handle.</param>
        /// <param name="index">The index of the sub-sound within its parent container.</param>
        /// <param name="path">The source file path of the parent container.</param>
        /// <param name="fsbChunkOffset">The offset of the FSB chunk within the source file.</param>
        /// <returns>An AudioInfo struct populated with details from the sound object.</returns>
        public static AudioInfo GetAudioInfo(Sound sub, int index, string path, long fsbChunkOffset)
        {
            // No lock supplied: the caller is responsible for serialising the native calls itself.
            return GetAudioInfo(sub, index, path, fsbChunkOffset, null);
        }

        /// <summary>
        /// Extracts detailed audio information from an FMOD <see cref="Sound"/> object.
        /// </summary>
        /// <param name="sub">The FMOD Sound object representing a sub-sound. Must have a valid handle.</param>
        /// <param name="index">The index of the sub-sound within its parent container.</param>
        /// <param name="path">The source file path of the parent container.</param>
        /// <param name="fsbChunkOffset">The offset of the FSB chunk within the source file.</param>
        /// <param name="fmodLock">
        /// The application-wide FMOD lock. When supplied, every native call on <paramref name="sub"/> runs under it,
        /// while the file parsing that follows runs outside it. Pass <c>null</c> when the caller already holds the lock
        /// or owns the handle exclusively.
        /// </param>
        /// <returns>An AudioInfo struct populated with details from the sound object.</returns>
        /// <remarks>
        /// The split matters: this method makes about a dozen native calls per sub-sound, and on a borrowed handle they
        /// must not overlap another thread's FMOD calls. The FSB5 header re-parse is file I/O, which must not run under
        /// the lock or it would stall playback and the analyzer for the whole file.
        /// </remarks>
        public static AudioInfo GetAudioInfo(Sound sub, int index, string path, long fsbChunkOffset, object fmodLock)
        {
            var info = new AudioInfo
            {
                Index = index,
                SourcePath = path,
                OriginalSourcePath = GetOriginalSourcePath(path),
                FileOffset = fsbChunkOffset
            };

            // Everything that touches the native handle is grouped under the lock; the loop correction and the data
            // window below read the file instead and stay outside it.
            if (fmodLock == null)
            {
                ReadNativeAudioInfo(sub, ref info);
            }
            else
            {
                lock (fmodLock)
                {
                    ReadNativeAudioInfo(sub, ref info);
                }
            }

            // FMOD reports the range (0, lengthMs - 1) for an FSB5 sub-sound that does not loop, which would
            // make every FSB5 sample look looped. FSB5 keeps the authoritative loop points in its sample headers
            // (a type-3 LOOP extra flag), so the display is corrected from there. Legacy containers (FSB1-FSB4)
            // are never opened through this API: their loop points come from their own sample headers in the
            // legacy parser, so every other container keeps the API result untouched.
            // The sample window memo resolves the container first, so the version read is served from it instead of
            // opening the file a second time per sub-sound.
            GetSampleWindow(path, fsbChunkOffset, index);
            if (_sampleWindowCacheVersion == FSB5_VERSION_CHAR)
            {
                Fsb5LoopInfo[] loopInfos = GetCachedFsb5LoopInfos(path, fsbChunkOffset);
                if (loopInfos != null)
                {
                    if (index >= 0 && index < loopInfos.Length && loopInfos[index].HasLoop)
                    {
                        // The table holds sample counts; convert them with this sound's own rate, exactly
                        // as the legacy FSB parser converts its loop points.
                        info.LoopStartSamples = loopInfos[index].LoopStartSample;
                        info.LoopEndSamples = loopInfos[index].LoopEndSample;
                        info.LoopStart = SamplesToMs(loopInfos[index].LoopStartSample, info.Frequency);
                        info.LoopEnd = SamplesToMs(loopInfos[index].LoopEndSample, info.Frequency);
                    }
                    else
                    {
                        // No type-3 flag for this sub-sound: it truly does not loop, so the phantom API range is cleared.
                        info.LoopStart = 0;
                        info.LoopEnd = 0;
                        info.LoopStartSamples = 0;
                        info.LoopEndSamples = 0;
                    }
                }
            }

            // Determine the data layout from the sample table. This is file I/O, so it stays outside the FMOD lock;
            // the length FMOD reported for the raw payload is kept only for a container that is not FSB5, because
            // an FSB5 window the table cannot describe marks the offset invalid and clears the length.
            var (dataOffset, dataLength) = GetSampleWindow(path, fsbChunkOffset, index);
            if (dataLength > 0)
            {
                // The offset is only meaningful together with the length it was derived from, so both come from the
                // walk or neither does. ParseFsbHeaderAndGetSampleInfo returns (0, 0) on any failure, and assigning
                // that offset unconditionally left an FSB5 node pointing at the container header while its length
                // stayed at the RAWBYTES value FMOD reported, so extraction copied header bytes as audio.
                info.DataOffset = dataOffset;
                info.DataLength = dataLength;
            }
            else if (_sampleWindowCacheVersion == FSB5_VERSION_CHAR)
            {
                // Inside an FSB5 container an unresolvable window is a parse failure, so the offset is marked invalid
                // and the payload length cleared: every consumer validates the window against the file and takes its
                // existing out-of-range failure path. Anything that is not an FSB5 container (a standalone stream fed
                // to the API for probing) keeps the whole-file window FMOD reported.
                info.DataOffset = INVALID_DATA_OFFSET;
                info.DataLength = 0;
            }

            return info;
        }

        /// <summary>
        /// Reads every native property of a sub-sound into <paramref name="info"/>.
        /// </summary>
        /// <param name="sub">The FMOD Sound object representing a sub-sound. Must have a valid handle.</param>
        /// <param name="info">The record to fill.</param>
        /// <remarks>
        /// These are the calls that must be serialised against every other FMOD call; the caller decides under which
        /// lock they run. No file I/O happens here.
        /// </remarks>
        private static void ReadNativeAudioInfo(Sound sub, ref AudioInfo info)
        {
            // Retrieve basic audio properties.
            sub.getName(out info.Name, MAX_NAME_LENGTH);
            sub.getLength(out info.LengthMs, TIMEUNIT.MS);
            sub.getLength(out info.LengthPcm, TIMEUNIT.PCM);
            sub.getFormat(out info.Type, out info.Format, out info.Channels, out info.Bits);
            sub.getMode(out info.Mode);

            // Retrieve default playback settings.
            sub.getDefaults(out float frequency, out int priority);
            info.Frequency = (int)frequency;
            info.Priority = priority;

            // Retrieve loop points if defined.
            sub.getLoopPoints(out info.LoopStart, TIMEUNIT.MS, out info.LoopEnd, TIMEUNIT.MS);
            sub.getLoopPoints(out info.LoopStartSamples, TIMEUNIT.PCM, out info.LoopEndSamples, TIMEUNIT.PCM);

            // Retrieve 3D spatialization settings.
            sub.get3DMinMaxDistance(out info.MinDistance3D, out info.MaxDistance3D);
            sub.get3DConeSettings(out info.InsideConeAngle, out info.OutsideConeAngle, out info.OutsideVolume);

            // Retrieve music-specific information for tracker/module formats.
            sub.getMusicNumChannels(out info.MusicChannelCount);
            if (info.MusicChannelCount > 0)
            {
                sub.getMusicSpeed(out info.MusicSpeed);
            }

            // Retrieve metadata tags. The list is only allocated when the sound actually carries tags: a container
            // with tens of thousands of sub-sounds otherwise kept two empty lists per sub-sound alive for the whole
            // session, which is most of the per-node memory after loading.
            info.Tags = null;
            sub.getNumTags(out int numTags, out _);
            for (int i = 0; i < numTags; i++)
            {
                if (sub.getTag(null, i, out TAG tag) == RESULT.OK)
                {
                    string tagName = tag.name;
                    string tagVal = $"[{tag.type}] {tagName} ({tag.datatype}, {tag.datalen} bytes)";
                    if ((tag.datatype == TAGDATATYPE.STRING || tag.datatype == TAGDATATYPE.STRING_UTF8) && tag.data != IntPtr.Zero)
                    {
                        string content = Marshal.PtrToStringAnsi(tag.data);
                        tagVal = $"[{tagName}]: {content}";
                    }

                    (info.Tags ?? (info.Tags = new List<string>())).Add(tagVal);
                }
            }

            // Retrieve synchronization points, allocated on first use for the same reason as the tags.
            info.SyncPoints = null;
            sub.getNumSyncPoints(out int numSyncPoints);
            for (int i = 0; i < numSyncPoints; i++)
            {
                if (sub.getSyncPoint(i, out IntPtr pointPtr) == RESULT.OK)
                {
                    if (sub.getSyncPointInfo(pointPtr, out string syncName, MAX_NAME_LENGTH, out uint offset, TIMEUNIT.MS) == RESULT.OK)
                    {
                        (info.SyncPoints ?? (info.SyncPoints = new List<string>())).Add($"[{i}] {syncName} @ {offset}ms");
                    }
                }
            }

            // Fallback length for the raw payload; the sample table overrides it when it describes the window.
            sub.getLength(out info.DataLength, TIMEUNIT.RAWBYTES);
        }

        #endregion

        #region FSB5 Sample Window Memo

        /// <summary>
        /// Value stored in <see cref="AudioInfo.DataOffset"/> when the sample table could not describe the sub-sound's
        /// data window, so no payload was located for it.
        /// </summary>
        /// <remarks>
        /// Every consumer adds the offset to the chunk offset and validates the result against the file length, so a
        /// deliberately out-of-range value takes them all down their existing "window lies outside the file" path
        /// instead of reading whatever happens to sit at offset 0 of the container.
        /// </remarks>
        internal const uint INVALID_DATA_OFFSET = uint.MaxValue;

        // ParseFsbHeaderAndGetSampleInfo re-reads and re-walks the whole sample-header table from the start to
        // answer for one sample index, and GetAudioInfo asks for each sub-sound's window twice (once for the
        // container version, once for the window itself). For a container with n sub-sounds that is 2n full walks
        // (O(n^2) reads) of the same table. Each sub-sound's window is fixed while its container is being parsed,
        // so the windows are memoised per container in a dictionary keyed by sample index: the memo is
        // thread-static and holds a single (path, offset) entry plus the windows derived from it, which keeps a
        // repeated ask for the same sub-sound from walking the table again without growing a long-lived global
        // cache. The entry is qualified with the length and last write time of the file too, because a rebuilt
        // bank is overwritten in place and nothing clears this memo afterwards.

        [ThreadStatic]
        private static string _sampleWindowCachePath;

        [ThreadStatic]
        private static long _sampleWindowCacheOffset;

        [ThreadStatic]
        private static long _sampleWindowCacheLength;

        [ThreadStatic]
        private static long _sampleWindowCacheWriteTicks;

        [ThreadStatic]
        private static bool _sampleWindowCacheValid;

        [ThreadStatic]
        private static Dictionary<int, (uint Offset, uint Length)> _sampleWindowCache;

        [ThreadStatic]
        private static char _sampleWindowCacheVersion;

        /// <summary>
        /// Reads the identity that a memo entry is qualified with: the file's length and last write time.
        /// </summary>
        /// <param name="path">The file to interrogate.</param>
        /// <param name="length">Receives the file length in bytes.</param>
        /// <param name="writeTicks">Receives the last write time in UTC ticks.</param>
        /// <returns><c>false</c> when the file cannot be interrogated, so its memo entry must be treated as stale.</returns>
        /// <remarks>
        /// This is the same stat <see cref="FmodManager"/> qualifies its container cache key with: one directory entry
        /// lookup, far cheaper than the header parse it guards. A file that cannot be interrogated reports no identity,
        /// which invalidates the memo instead of reusing data that may belong to the previous contents of the file.
        /// </remarks>
        private static bool TryReadFileIdentity(string path, out long length, out long writeTicks)
        {
            try
            {
                var file = new FileInfo(path);
                if (file.Exists)
                {
                    length = file.Length;
                    writeTicks = file.LastWriteTimeUtc.Ticks;
                    return true;
                }
            }
            catch (Exception)
            {
                // An inaccessible path carries no identity; the caller re-reads the file instead of trusting the memo.
            }

            length = 0;
            writeTicks = 0;
            return false;
        }

        /// <summary>
        /// Returns the data window of one FSB5 sub-sound, reusing the walk of the current container.
        /// </summary>
        /// <param name="path">The path to the file containing the FSB5 container. Must not be null.</param>
        /// <param name="fsbChunkOffset">The offset of the FSB5 chunk within the file.</param>
        /// <param name="sampleIndex">The sub-sound index. Must be non-negative.</param>
        /// <returns>The byte offset (relative to the FSB chunk) and length of the sample data.</returns>
        private static (uint Offset, uint Length) GetSampleWindow(string path, long fsbChunkOffset, int sampleIndex)
        {
            if (!TryReadFileIdentity(path, out long length, out long writeTicks)
                || !_sampleWindowCacheValid
                || _sampleWindowCacheOffset != fsbChunkOffset
                || _sampleWindowCacheLength != length
                || _sampleWindowCacheWriteTicks != writeTicks
                || !string.Equals(_sampleWindowCachePath, path, StringComparison.Ordinal))
            {
                _sampleWindowCachePath = path;
                _sampleWindowCacheOffset = fsbChunkOffset;
                _sampleWindowCacheLength = length;
                _sampleWindowCacheWriteTicks = writeTicks;
                _sampleWindowCacheValid = true;
                _sampleWindowCache = new Dictionary<int, (uint, uint)>();

                // The version character needs the file opened as well, and it cannot change while the same container
                // is being walked. Reading it here keeps GetAudioInfo from opening the file once more per sub-sound.
                _sampleWindowCacheVersion = GetFsbVersion(path, fsbChunkOffset);
            }

            if (_sampleWindowCache.TryGetValue(sampleIndex, out (uint Offset, uint Length) cached))
            {
                return cached;
            }

            (uint Offset, uint Length) window = ParseFsbHeaderAndGetSampleInfo(path, fsbChunkOffset, sampleIndex);
            _sampleWindowCache[sampleIndex] = window;
            return window;
        }

        #endregion

        #region FSB5 Loop Resolution

        /// <summary>
        /// The version character of an FSB5 container.
        /// </summary>
        private const char FSB5_VERSION_CHAR = '5';

        // GetFsb5LoopInfos re-reads and re-walks the whole sample-header table, yet the loop points are
        // identical for every sub-sound of one container. The parsed table is therefore memoised for the
        // container currently being parsed: the memo is thread-static and holds a single (path, offset)
        // entry, which bounds each analysis pass to one parse without growing a long-lived global cache.
        // As with the sample window memo, the entry is qualified with the file's length and last write time,
        // so a rebuilt bank is parsed again instead of serving the loops of the bytes it replaced.
        [ThreadStatic]
        private static string _fsb5LoopCachePath;

        [ThreadStatic]
        private static long _fsb5LoopCacheOffset;

        [ThreadStatic]
        private static long _fsb5LoopCacheLength;

        [ThreadStatic]
        private static long _fsb5LoopCacheWriteTicks;

        [ThreadStatic]
        private static bool _fsb5LoopCacheValid;

        [ThreadStatic]
        private static Fsb5LoopInfo[] _fsb5LoopCache;

        /// <summary>
        /// Returns the FSB5 loop table for a container, reusing the previous result when it targeted the
        /// same (path, offset) of an unchanged file.
        /// </summary>
        /// <param name="path">The path to the file containing the FSB5 container.</param>
        /// <param name="fsbChunkOffset">The offset of the FSB5 chunk within the file.</param>
        /// <returns>The per-sub-sound loop table, or <c>null</c> when it could not be parsed.</returns>
        internal static Fsb5LoopInfo[] GetCachedFsb5LoopInfos(string path, long fsbChunkOffset)
        {
            if (TryReadFileIdentity(path, out long length, out long writeTicks)
                && _fsb5LoopCacheValid
                && _fsb5LoopCacheOffset == fsbChunkOffset
                && _fsb5LoopCacheLength == length
                && _fsb5LoopCacheWriteTicks == writeTicks
                && string.Equals(_fsb5LoopCachePath, path, StringComparison.Ordinal))
            {
                return _fsb5LoopCache;
            }

            Fsb5LoopInfo[] loopInfos = GetFsb5LoopInfos(path, fsbChunkOffset);
            _fsb5LoopCachePath = path;
            _fsb5LoopCacheOffset = fsbChunkOffset;
            _fsb5LoopCacheLength = length;
            _fsb5LoopCacheWriteTicks = writeTicks;
            _fsb5LoopCacheValid = true;
            _fsb5LoopCache = loopInfos;
            return loopInfos;
        }

        /// <summary>
        /// Converts a PCM sample count to milliseconds with the sound's sample rate.
        /// </summary>
        /// <param name="samples">The sample count to convert.</param>
        /// <param name="frequency">The sample rate in hertz.</param>
        /// <returns>The equivalent duration in milliseconds, or 0 when the rate is not positive.</returns>
        /// <remarks>
        /// The truncating cast matches how the legacy FSB parser converts its loop points
        /// (see <c>AssetLoader.ParseLegacyFsb</c>), so both container families report loops the same way.
        /// </remarks>
        internal static uint SamplesToMs(uint samples, int frequency)
        {
            return frequency > 0 ? (uint)(samples * 1000.0 / frequency) : 0;
        }

        /// <summary>
        /// Resolves the loop points to store in a WAV smpl chunk for a decoded sample.
        /// </summary>
        /// <param name="info">The sub-sound whose metadata carries the loop points.</param>
        /// <param name="frameCount">Number of frames the decoder actually produced per channel.</param>
        /// <param name="loopStart">Receives the loop start in frames, or <c>null</c> when there is no usable loop.</param>
        /// <param name="loopEnd">Receives the loop end in frames, or <c>null</c> when there is no usable loop.</param>
        /// <remarks>
        /// The decoded WAV starts at the container's first sample (each decoder already drops its own priming
        /// delay), so the container's loop points map straight onto output frames. Points past the produced audio
        /// would make the smpl chunk describe samples that are not there, so they are clamped to the last frame and
        /// a loop that collapses to nothing is reported as absent.
        /// </remarks>
        internal static void ResolveWavLoopSamples(AudioInfo info, int frameCount, out uint? loopStart, out uint? loopEnd)
        {
            loopStart = null;
            loopEnd = null;

            if (frameCount <= 0 || (info.LoopStartSamples == 0 && info.LoopEndSamples == 0))
            {
                return;
            }

            uint lastFrame = (uint)(frameCount - 1);
            uint start = Math.Min(info.LoopStartSamples, lastFrame);
            uint end = Math.Min(info.LoopEndSamples, lastFrame);
            if (end <= start)
            {
                return;
            }

            loopStart = start;
            loopEnd = end;
        }

        #endregion

    }
}