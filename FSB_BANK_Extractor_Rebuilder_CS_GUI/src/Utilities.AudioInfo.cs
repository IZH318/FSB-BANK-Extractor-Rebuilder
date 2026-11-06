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
 *  - Last Update: 2026-11-06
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
            var info = new AudioInfo { Index = index, SourcePath = path, FileOffset = fsbChunkOffset };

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

            // FMOD reports the range (0, lengthMs - 1) for an FSB5 sub-sound that does not loop, which would
            // make every FSB5 sample look looped. FSB5 keeps the authoritative loop points in its sample headers
            // (a type-3 LOOP extra flag), so the display is corrected from there. Legacy containers (FSB1-FSB4)
            // are never opened through this API: their loop points come from their own sample headers in the
            // legacy parser, so every other container keeps the API result untouched.
            if (GetFsbVersion(path, fsbChunkOffset) == FSB5_VERSION_CHAR)
            {
                Fsb5LoopInfo[] loopInfos = GetCachedFsb5LoopInfos(path, fsbChunkOffset);
                if (loopInfos != null)
                {
                    if (index >= 0 && index < loopInfos.Length && loopInfos[index].HasLoop)
                    {
                        // The table holds sample counts; convert them with this sound's own rate, exactly
                        // as the legacy FSB parser converts its loop points.
                        info.LoopStart = SamplesToMs(loopInfos[index].LoopStartSample, info.Frequency);
                        info.LoopEnd = SamplesToMs(loopInfos[index].LoopEndSample, info.Frequency);
                    }
                    else
                    {
                        // No type-3 flag for this sub-sound: it truly does not loop, so the phantom API range is cleared.
                        info.LoopStart = 0;
                        info.LoopEnd = 0;
                    }
                }
            }

            // Retrieve 3D spatialization settings.
            sub.get3DMinMaxDistance(out info.MinDistance3D, out info.MaxDistance3D);
            sub.get3DConeSettings(out info.InsideConeAngle, out info.OutsideConeAngle, out info.OutsideVolume);

            // Retrieve music-specific information for tracker/module formats.
            sub.getMusicNumChannels(out info.MusicChannelCount);
            if (info.MusicChannelCount > 0)
            {
                sub.getMusicSpeed(out info.MusicSpeed);
            }

            // Retrieve metadata tags.
            info.Tags = new List<string>();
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
                    info.Tags.Add(tagVal);
                }
            }

            // Retrieve synchronization points.
            info.SyncPoints = new List<string>();
            sub.getNumSyncPoints(out int numSyncPoints);
            for (int i = 0; i < numSyncPoints; i++)
            {
                if (sub.getSyncPoint(i, out IntPtr pointPtr) == RESULT.OK)
                {
                    if (sub.getSyncPointInfo(pointPtr, out string syncName, MAX_NAME_LENGTH, out uint offset, TIMEUNIT.MS) == RESULT.OK)
                    {
                        info.SyncPoints.Add($"[{i}] {syncName} @ {offset}ms");
                    }
                }
            }

            // Determine data layout (offset and length) within the physical file.
            // This requires manual parsing as FMOD API does not always expose raw file offsets.
            sub.getLength(out info.DataLength, TIMEUNIT.RAWBYTES);

            var (dataOffset, dataLength) = ParseFsbHeaderAndGetSampleInfo(path, (uint)fsbChunkOffset, index);
            info.DataOffset = dataOffset;
            if (dataLength > 0)
            {
                info.DataLength = dataLength;
            }

            return info;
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
        [ThreadStatic]
        private static string _fsb5LoopCachePath;

        [ThreadStatic]
        private static long _fsb5LoopCacheOffset;

        [ThreadStatic]
        private static bool _fsb5LoopCacheValid;

        [ThreadStatic]
        private static Fsb5LoopInfo[] _fsb5LoopCache;

        /// <summary>
        /// Returns the FSB5 loop table for a container, reusing the previous result when it targeted the
        /// same (path, offset).
        /// </summary>
        /// <param name="path">The path to the file containing the FSB5 container.</param>
        /// <param name="fsbChunkOffset">The offset of the FSB5 chunk within the file.</param>
        /// <returns>The per-sub-sound loop table, or <c>null</c> when it could not be parsed.</returns>
        private static Fsb5LoopInfo[] GetCachedFsb5LoopInfos(string path, long fsbChunkOffset)
        {
            if (_fsb5LoopCacheValid
                && _fsb5LoopCacheOffset == fsbChunkOffset
                && string.Equals(_fsb5LoopCachePath, path, StringComparison.Ordinal))
            {
                return _fsb5LoopCache;
            }

            Fsb5LoopInfo[] loopInfos = GetFsb5LoopInfos(path, (uint)fsbChunkOffset);
            _fsb5LoopCachePath = path;
            _fsb5LoopCacheOffset = fsbChunkOffset;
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
        private static uint SamplesToMs(uint samples, int frequency)
        {
            return frequency > 0 ? (uint)(samples * 1000.0 / frequency) : 0;
        }

        #endregion

    }
}