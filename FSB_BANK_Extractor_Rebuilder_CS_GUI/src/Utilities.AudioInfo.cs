/**
 * @file Utilities.AudioInfo.cs
 * @brief Partial of the Utilities helper class: Audio Info Extraction and FSB5 Header Parsing.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. It holds the members that summarise FMOD
 * <c>Sound</c> objects and that parse FSB5 container headers, sample headers and loop info.
 * The code is a verbatim move from the former single-file Utilities.cs.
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

        #region FSB5 Header Parsing

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FSB5Header
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
            public byte[] Signature;
            public uint Version;
            public int NumSamples;
            public uint SampleHeadersSize;
            public uint NameTableSize;
            public uint DataSize;
            public uint Mode;
        }

        /// <summary>
        /// Manually parses an FSB5 header to get the precise data offset and length for a specific sample.
        /// </summary>
        /// <param name="filePath">The path to the file containing the FSB data. Must not be <c>null</c>.</param>
        /// <param name="fsbChunkOffset">The starting offset of the FSB5 chunk.</param>
        /// <param name="sampleIndex">The index of the sample to retrieve information for. Must be non-negative.</param>
        /// <returns>A tuple containing the data offset within the FSB chunk and the data length. Returns (0, 0) on failure or if the index is out of bounds.</returns>
        /// <remarks>
        /// Processing steps:
        ///  1) Open the file and seek to the FSB chunk start.
        ///  2) Read and validate the FSB5 header signature.
        ///  3) Determine the base header size for the container sub-version (0x3C for version 1, 0x40 for version 0).
        ///  4) Walk the variable-length sample header table, skipping each entry's optional extra-flag chain, and
        ///     read the requested sample's data offset together with the next sample's data offset.
        ///  5) Compute the data section start (base header + sample headers + name table), derive the compressed
        ///     length from the gap to the next sample, and validate the boundaries.
        /// </remarks>
        private static (uint, uint) ParseFsbHeaderAndGetSampleInfo(string filePath, uint fsbChunkOffset, int sampleIndex)
        {
            try
            {
                // Step 1: Open the file and seek to the FSB chunk start.
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    fs.Seek(fsbChunkOffset, SeekOrigin.Begin);

                    // Step 2: Read and validate the FSB5 header signature.
                    FSB5Header header = ReadStruct<FSB5Header>(br);

                    if (Encoding.ASCII.GetString(header.Signature) != FsbSpecs.SignatureFSB5)
                    {
                        return (0, 0);
                    }

                    if (sampleIndex >= header.NumSamples)
                    {
                        return (0, 0);
                    }

                    // Step 3: Determine the base header size for this sub-version.
                    // Version 0 keeps the 0x40-byte header while version 1 uses 0x3C; the previous code assumed a
                    // single fixed 0x40 size, which desynchronised the sample table and everything that followed it.
                    long sampleHeaderTableStart = fsbChunkOffset + FsbSpecs.GetFsb5HeaderSize(header.Version);
                    long sampleHeaderTableEnd = sampleHeaderTableStart + header.SampleHeadersSize;

                    // Step 4: Walk the variable-length sample header table.
                    // Every entry starts with an 8-byte sample-mode field; when its bit 0 is set, a chain of 4-byte
                    // extra-flag words follows, each carrying a 24-bit payload size (bits 24..1) and a 1-bit
                    // continuation flag (bit 0), followed by that many payload bytes. The data offset lives in
                    // bits 33..7 of the sample-mode field, measured in 32-byte units.
                    uint sampleOffsetUnits = 0;
                    uint nextSampleOffsetUnits = header.DataSize / FSB5_SAMPLE_DATA_OFFSET_UNIT;
                    bool sampleFound = false;

                    long entryOffset = sampleHeaderTableStart;
                    for (int i = 0; i < header.NumSamples && !sampleFound; i++)
                    {
                        // The 8-byte sample-mode field must lie inside the sample header table.
                        if (entryOffset + FSB5_SAMPLE_MODE_FIELD_SIZE > sampleHeaderTableEnd)
                        {
                            return (0, 0);
                        }

                        fs.Seek(entryOffset, SeekOrigin.Begin);
                        ulong sampleMode = br.ReadUInt64();
                        entryOffset += FSB5_SAMPLE_MODE_FIELD_SIZE;

                        // Skip the optional extra-flag chain so that the next entry is located at the right position.
                        if ((sampleMode & FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT) != 0)
                        {
                            uint extraFlagContinue;
                            do
                            {
                                if (entryOffset + FSB5_EXTRA_FLAG_WORD_SIZE > sampleHeaderTableEnd)
                                {
                                    return (0, 0);
                                }

                                fs.Seek(entryOffset, SeekOrigin.Begin);
                                uint extraFlag = br.ReadUInt32();
                                entryOffset += FSB5_EXTRA_FLAG_WORD_SIZE;

                                uint payloadSize = (extraFlag >> FSB5_EXTRA_FLAG_SIZE_SHIFT) & FSB5_EXTRA_FLAG_SIZE_MASK;
                                entryOffset += payloadSize;
                                extraFlagContinue = extraFlag & FSB5_EXTRA_FLAG_CONTINUE_BIT;
                            }
                            while (extraFlagContinue != 0);

                            if (entryOffset > sampleHeaderTableEnd)
                            {
                                return (0, 0);
                            }
                        }

                        uint dataOffsetUnits = (uint)((sampleMode >> FSB5_SAMPLE_MODE_DATA_OFFSET_SHIFT) & FSB5_SAMPLE_MODE_DATA_OFFSET_MASK);

                        if (i == sampleIndex)
                        {
                            sampleOffsetUnits = dataOffsetUnits;

                            // The last sample is bounded by the data-section end, so no successor is needed.
                            if (i + 1 >= header.NumSamples)
                            {
                                sampleFound = true;
                            }
                        }
                        else if (i == sampleIndex + 1)
                        {
                            nextSampleOffsetUnits = dataOffsetUnits;
                            sampleFound = true;
                        }
                    }

                    if (!sampleFound)
                    {
                        return (0, 0);
                    }

                    // Step 5: Compute the data section start and derive the compressed length, then validate boundaries.
                    // The data section begins after the base header, the sample header table and the name table.
                    uint dataSectionStart = (uint)FsbSpecs.GetFsb5HeaderSize(header.Version)
                        + header.SampleHeadersSize + header.NameTableSize;

                    // Convert the 32-byte-unit offsets into byte offsets relative to the data section start.
                    uint sampleDataOffset = sampleOffsetUnits * FSB5_SAMPLE_DATA_OFFSET_UNIT;
                    uint sampleDataEnd = (sampleIndex + 1 >= header.NumSamples)
                        ? header.DataSize
                        : nextSampleOffsetUnits * FSB5_SAMPLE_DATA_OFFSET_UNIT;

                    if (sampleDataEnd <= sampleDataOffset)
                    {
                        return (0, 0);
                    }

                    uint dataOffsetInFsb = dataSectionStart + sampleDataOffset;
                    uint dataLengthInFsb = sampleDataEnd - sampleDataOffset;

                    if ((long)fsbChunkOffset + dataOffsetInFsb + dataLengthInFsb > fs.Length)
                    {
                        return (0, 0);
                    }

                    return (dataOffsetInFsb, dataLengthInFsb);
                }
            }
            // Return a default value on any parsing or I/O error to avoid breaking the calling process.
            catch (Exception)
            {
                return (0, 0);
            }
        }

        /// <summary>
        /// Describes the loop state of a single FSB5 sub-sound as read from its sample header.
        /// </summary>
        public struct Fsb5LoopInfo
        {
            /// <summary>
            /// <c>true</c> when the sub-sound carries a type-3 (LOOP) extra flag; otherwise <c>false</c>.
            /// </summary>
            public bool HasLoop;

            /// <summary>
            /// The loop start point in PCM samples; valid only when <see cref="HasLoop"/> is <c>true</c>.
            /// </summary>
            public uint LoopStartSample;

            /// <summary>
            /// The loop end point in PCM samples; valid only when <see cref="HasLoop"/> is <c>true</c>.
            /// </summary>
            public uint LoopEndSample;
        }

        /// <summary>
        /// Reads the loop state of every sub-sound in an FSB5 container from its sample-header table.
        /// </summary>
        /// <param name="filePath">The path to the file containing the FSB5 container. Must not be <c>null</c>.</param>
        /// <param name="fsbChunkOffset">The starting offset of the FSB5 chunk.</param>
        /// <returns>An array indexed by sub-sound holding its <see cref="Fsb5LoopInfo"/>, or <c>null</c> on failure.</returns>
        /// <remarks>
        /// FMOD reports <c>LOOP_OFF</c> for FSB5 sub-sounds even when they loop, so loop presence cannot be derived
        /// from the sound mode. The authoritative source is the sample-header extra-flag chain: a flag of type 3
        /// (LOOP) carries the loop start and end as two little-endian 32-bit sample counts. This walks the
        /// variable-length chain exactly like <see cref="ParseFsbHeaderAndGetSampleInfo"/> so each entry's flags are
        /// located correctly regardless of how many extra flags a sub-sound holds.
        /// </remarks>
        public static Fsb5LoopInfo[] GetFsb5LoopInfos(string filePath, uint fsbChunkOffset)
        {
            try
            {
                using (FileStream fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    fs.Seek(fsbChunkOffset, SeekOrigin.Begin);

                    FSB5Header header = ReadStruct<FSB5Header>(br);
                    if (Encoding.ASCII.GetString(header.Signature) != FsbSpecs.SignatureFSB5 || header.NumSamples <= 0)
                    {
                        return null;
                    }

                    var loopInfos = new Fsb5LoopInfo[header.NumSamples];

                    long sampleHeaderTableStart = fsbChunkOffset + FsbSpecs.GetFsb5HeaderSize(header.Version);
                    long sampleHeaderTableEnd = sampleHeaderTableStart + header.SampleHeadersSize;

                    // Walk every entry in the sample header table, recording the type-3 loop payload where present.
                    long entryOffset = sampleHeaderTableStart;
                    for (int i = 0; i < header.NumSamples; i++)
                    {
                        if (entryOffset + FSB5_SAMPLE_MODE_FIELD_SIZE > sampleHeaderTableEnd)
                        {
                            return null;
                        }

                        fs.Seek(entryOffset, SeekOrigin.Begin);
                        ulong sampleMode = br.ReadUInt64();
                        entryOffset += FSB5_SAMPLE_MODE_FIELD_SIZE;

                        if ((sampleMode & FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT) != 0)
                        {
                            uint extraFlagContinue;
                            do
                            {
                                if (entryOffset + FSB5_EXTRA_FLAG_WORD_SIZE > sampleHeaderTableEnd)
                                {
                                    return null;
                                }

                                fs.Seek(entryOffset, SeekOrigin.Begin);
                                uint extraFlag = br.ReadUInt32();
                                entryOffset += FSB5_EXTRA_FLAG_WORD_SIZE;

                                uint flagType = (extraFlag >> FSB5_EXTRA_FLAG_TYPE_SHIFT) & FSB5_EXTRA_FLAG_TYPE_MASK;
                                uint payloadSize = (extraFlag >> FSB5_EXTRA_FLAG_SIZE_SHIFT) & FSB5_EXTRA_FLAG_SIZE_MASK;

                                if (flagType == FSB5_EXTRA_FLAG_TYPE_LOOP && payloadSize >= FSB5_LOOP_PAYLOAD_SIZE)
                                {
                                    loopInfos[i].HasLoop = true;
                                    loopInfos[i].LoopStartSample = br.ReadUInt32();
                                    loopInfos[i].LoopEndSample = br.ReadUInt32();
                                }

                                entryOffset += payloadSize;
                                extraFlagContinue = extraFlag & FSB5_EXTRA_FLAG_CONTINUE_BIT;
                            }
                            while (extraFlagContinue != 0);

                            if (entryOffset > sampleHeaderTableEnd)
                            {
                                return null;
                            }
                        }
                    }

                    return loopInfos;
                }
            }
            // Return a default value on any parsing or I/O error to keep callers on their existing code path.
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Inserts type-3 (LOOP) sample-header flags into an FSB5 file for sub-sounds that should loop but do not.
        /// </summary>
        /// <param name="fsbPath">The FSB5 file to patch in place. Must not be <c>null</c>.</param>
        /// <param name="desiredLoops">The intended loop state per sub-sound (sample units). Can be <c>null</c>.</param>
        /// <returns>The number of sub-sounds that gained a new loop flag, or 0 when no flag had to be inserted.</returns>
        /// <remarks>
        /// fsbankcl derives the type-3 flag from the source WAV's <c>smpl</c> chunk but normalises a whole-file loop
        /// (start 0, end &gt;= numSamples-1) to "no loop" and drops the flag. This restores exactly those loops by
        /// inserting a 12-byte flag (4-byte flag word + 8-byte start/end payload) into each affected sample header
        /// and growing the sample header table by the same amount. The name table and data section are copied
        /// verbatim, so the audio data stays byte-identical; their internal offsets are measured from the
        /// data-section start and therefore need no adjustment.
        /// A loop flag fsbankcl did write is re-pointed to the source sample points in place, because its encoders
        /// re-map the loop points they emit (FADPCM pads the sound to a 256-sample granule and scales the loop with
        /// it). Both kinds of edit belong to the same patch, so a pass that only has to re-point existing flags is
        /// written out exactly like one that inserts flags. Only inserted flags are reported, because only they grow
        /// the sample header table and change the file size.
        /// </remarks>
        public static int InjectLoopFlags(string fsbPath, Fsb5LoopInfo[] desiredLoops)
        {
            if (string.IsNullOrEmpty(fsbPath) || desiredLoops == null || desiredLoops.Length == 0 || !File.Exists(fsbPath))
            {
                return 0;
            }

            // A type-3 flag is a 4-byte word (type=3, size=8, no continuation) plus an 8-byte (start, end) payload.
            const int LoopFlagBytes = FSB5_EXTRA_FLAG_WORD_SIZE + FSB5_LOOP_PAYLOAD_SIZE;
            uint loopFlagWord = (FSB5_EXTRA_FLAG_TYPE_LOOP << FSB5_EXTRA_FLAG_TYPE_SHIFT)
                | ((uint)FSB5_LOOP_PAYLOAD_SIZE << FSB5_EXTRA_FLAG_SIZE_SHIFT);

            string tempPath = fsbPath + INJECT_TEMP_SUFFIX;
            int injectedTotal = 0;
            try
            {
                byte[] baseHeader;
                byte[] newTable;
                bool[] appliedLoops;
                byte[] fileProbe = new byte[FsbSpecs.HeaderSize_FSB5];

                // Read the fixed header and the sample header table, then build a patched copy of the table.
                using (FileStream fs = new FileStream(fsbPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length < FsbSpecs.HeaderSize_FSB5)
                    {
                        return 0;
                    }

                    int probeRead = fs.Read(fileProbe, 0, fileProbe.Length);
                    if (probeRead < FsbSpecs.HeaderSize_FSB5 || Encoding.ASCII.GetString(fileProbe, 0, 4) != FsbSpecs.SignatureFSB5)
                    {
                        return 0;
                    }

                    uint version = BitConverter.ToUInt32(fileProbe, 0x04);
                    int baseHeaderSize = FsbSpecs.GetFsb5HeaderSize(version);
                    int numSamples = BitConverter.ToInt32(fileProbe, FsbSpecs.Offset_0x08);
                    int sampleHeadersSize = (int)BitConverter.ToUInt32(fileProbe, FsbSpecs.Offset_0x0C);

                    if (numSamples <= 0 || sampleHeadersSize <= 0 || baseHeaderSize + (long)sampleHeadersSize > fs.Length)
                    {
                        return 0;
                    }

                    baseHeader = new byte[baseHeaderSize];
                    Array.Copy(fileProbe, baseHeader, baseHeaderSize);

                    byte[] table = new byte[sampleHeadersSize];
                    fs.Seek(baseHeaderSize, SeekOrigin.Begin);
                    int tableRead = 0;
                    while (tableRead < sampleHeadersSize)
                    {
                        int read = fs.Read(table, tableRead, sampleHeadersSize - tableRead);
                        if (read <= 0)
                        {
                            return 0;
                        }
                        tableRead += read;
                    }

                    // The number of inserted flags drives the table growth, while the number of patched entries tells
                    // whether the built table differs from the container at all: a pass that only re-points loop flags
                    // fsbankcl already wrote still has to be written out, so it must not be discarded as a no-op.
                    int inserted;
                    int patched = BuildPatchedSampleHeaderTable(
                        table, numSamples, desiredLoops, loopFlagWord, LoopFlagBytes, out newTable, out inserted, out appliedLoops);
                    if (patched <= 0 || newTable == null)
                    {
                        return 0;
                    }
                    injectedTotal = inserted;

                    // Grow the declared sample header table size and write base header + patched table + tail copy.
                    uint newSampleHeadersSize = (uint)(sampleHeadersSize + inserted * LoopFlagBytes);
                    Array.Copy(BitConverter.GetBytes(newSampleHeadersSize), 0, baseHeader, FsbSpecs.Offset_0x0C, 4);

                    using (FileStream dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        dst.Write(baseHeader, 0, baseHeader.Length);
                        dst.Write(newTable, 0, newTable.Length);
                        fs.Seek(baseHeaderSize + sampleHeadersSize, SeekOrigin.Begin);
                        fs.CopyTo(dst);
                    }

                    // Validate the patched container before it replaces the freshly built file.
                    if (!ValidateInjectedContainer(tempPath, newSampleHeadersSize, desiredLoops, appliedLoops, inserted))
                    {
                        TryDeleteFile(tempPath);
                        return 0;
                    }
                }

                File.Copy(tempPath, fsbPath, true);
                return injectedTotal;
            }
            // A failure here must never break the rebuild: the caller keeps the unpatched container instead.
            catch (Exception)
            {
                TryDeleteFile(tempPath);
                return 0;
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }

        /// <summary>
        /// Builds a copy of the FSB5 sample header table that carries the desired loop points for every sub-sound.
        /// </summary>
        /// <param name="table">The original sample header table bytes. Must not be <c>null</c>.</param>
        /// <param name="numSamples">The number of sub-sounds declared by the header.</param>
        /// <param name="desiredLoops">The intended loop state per sub-sound.</param>
        /// <param name="loopFlagWord">The 4-byte type-3 flag word to insert.</param>
        /// <param name="loopFlagBytes">The total number of bytes inserted per loop flag (word + payload).</param>
        /// <param name="newTable">Receives the patched table, or <c>null</c> when the walk failed.</param>
        /// <param name="insertedFlags">Receives the number of loop flags that had to be inserted.</param>
        /// <param name="appliedLoops">Receives one flag per sub-sound telling whether the rebuilt table carries the
        /// exact requested loop points for it.</param>
        /// <returns>The number of sub-sounds whose header bytes were changed, or 0 when the table needed no change.</returns>
        private static int BuildPatchedSampleHeaderTable(byte[] table, int numSamples, Fsb5LoopInfo[] desiredLoops,
            uint loopFlagWord, int loopFlagBytes, out byte[] newTable, out int insertedFlags, out bool[] appliedLoops)
        {
            newTable = null;
            insertedFlags = 0;
            appliedLoops = new bool[numSamples];

            using (var outMs = new MemoryStream(table.Length + loopFlagBytes))
            {
                int patchedEntries = 0;
                int entryOffset = 0;

                for (int i = 0; i < numSamples; i++)
                {
                    if (entryOffset + FSB5_SAMPLE_MODE_FIELD_SIZE > table.Length)
                    {
                        return 0;
                    }

                    ulong sampleMode = BitConverter.ToUInt64(table, entryOffset);
                    int entryStart = entryOffset;
                    int cursor = entryOffset + FSB5_SAMPLE_MODE_FIELD_SIZE;
                    int lastFlagWordOffset = -1;
                    int loopPayloadOffset = -1;
                    bool hasLoopFlag = false;

                    // Walk this entry's optional extra-flag chain, remembering the last word so its continuation
                    // bit can be set when a new flag is appended.
                    if ((sampleMode & FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT) != 0)
                    {
                        uint continueBit;
                        do
                        {
                            if (cursor + FSB5_EXTRA_FLAG_WORD_SIZE > table.Length)
                            {
                                return 0;
                            }

                            uint flagWord = BitConverter.ToUInt32(table, cursor);
                            lastFlagWordOffset = cursor;
                            cursor += FSB5_EXTRA_FLAG_WORD_SIZE;

                            uint flagType = (flagWord >> FSB5_EXTRA_FLAG_TYPE_SHIFT) & FSB5_EXTRA_FLAG_TYPE_MASK;
                            uint payloadSize = (flagWord >> FSB5_EXTRA_FLAG_SIZE_SHIFT) & FSB5_EXTRA_FLAG_SIZE_MASK;
                            if (flagType == FSB5_EXTRA_FLAG_TYPE_LOOP)
                            {
                                hasLoopFlag = true;

                                // Remember where the (start, end) pair begins so it can be rewritten verbatim.
                                if (payloadSize >= FSB5_LOOP_PAYLOAD_SIZE)
                                {
                                    loopPayloadOffset = cursor;
                                }
                            }

                            cursor += (int)payloadSize;
                            if (cursor > table.Length)
                            {
                                return 0;
                            }

                            continueBit = flagWord & FSB5_EXTRA_FLAG_CONTINUE_BIT;
                        }
                        while (continueBit != 0);
                    }

                    int entryLength = cursor - entryStart;
                    int entryWriteStart = (int)outMs.Position;
                    outMs.Write(table, entryStart, entryLength);

                    // The source loop is restored verbatim, including a whole-file loop whose end was recorded against
                    // the original sound: fsbankcl is exactly the step that drops or re-maps those points, so the
                    // container is the only place where the recorded loop points can be preserved unchanged.
                    bool wantsLoop = i < desiredLoops.Length && desiredLoops[i].HasLoop;
                    if (wantsLoop && !hasLoopFlag)
                    {
                        if ((sampleMode & FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT) != 0)
                        {
                            // Chain already present: mark the previous last flag as continuing, then append.
                            uint patchedWord = BitConverter.ToUInt32(table, lastFlagWordOffset) | FSB5_EXTRA_FLAG_CONTINUE_BIT;
                            outMs.Position = entryWriteStart + (lastFlagWordOffset - entryStart);
                            outMs.Write(BitConverter.GetBytes(patchedWord), 0, FSB5_EXTRA_FLAG_WORD_SIZE);
                        }
                        else
                        {
                            // No chain yet: enable the extra-params bit on the 8-byte sample-mode field.
                            outMs.Position = entryWriteStart;
                            outMs.Write(BitConverter.GetBytes(sampleMode | FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT), 0, FSB5_SAMPLE_MODE_FIELD_SIZE);
                        }

                        // Restore the write position to the end of the entry and append the type-3 flag + payload.
                        outMs.Position = entryWriteStart + entryLength;
                        outMs.Write(BitConverter.GetBytes(loopFlagWord), 0, FSB5_EXTRA_FLAG_WORD_SIZE);
                        outMs.Write(BitConverter.GetBytes(desiredLoops[i].LoopStartSample), 0, 4);
                        outMs.Write(BitConverter.GetBytes(desiredLoops[i].LoopEndSample), 0, 4);
                        insertedFlags++;
                        patchedEntries++;
                        appliedLoops[i] = true;
                    }
                    else if (wantsLoop && hasLoopFlag
                        && loopPayloadOffset >= 0
                        && loopPayloadOffset - entryStart + FSB5_LOOP_PAYLOAD_SIZE <= entryLength)
                    {
                        // The encoder already emitted a loop flag but re-mapped its sample points (fsbankcl pads the
                        // sound and scales the loop with it). Rewrite the payload so the container carries the points
                        // recorded from the source file, which keeps every codec's loop identical to the original.
                        if (BitConverter.ToUInt32(table, loopPayloadOffset) != desiredLoops[i].LoopStartSample
                            || BitConverter.ToUInt32(table, loopPayloadOffset + 4) != desiredLoops[i].LoopEndSample)
                        {
                            outMs.Position = entryWriteStart + (loopPayloadOffset - entryStart);
                            outMs.Write(BitConverter.GetBytes(desiredLoops[i].LoopStartSample), 0, 4);
                            outMs.Write(BitConverter.GetBytes(desiredLoops[i].LoopEndSample), 0, 4);
                            patchedEntries++;
                        }

                        // The rewrite above left the write position inside the entry, so it must be moved back to the
                        // end of the entry; otherwise the next entry would be written over this one and shift the table.
                        outMs.Position = entryWriteStart + entryLength;
                        appliedLoops[i] = true;
                    }

                    entryOffset = cursor;
                }

                // Preserve any trailing bytes (e.g., alignment padding) that follow the last sample entry.
                if (entryOffset < table.Length)
                {
                    outMs.Write(table, entryOffset, table.Length - entryOffset);
                }

                newTable = outMs.ToArray();
                return patchedEntries;
            }
        }

        /// <summary>
        /// Verifies that a patched FSB5 container is internally consistent before it replaces the built file.
        /// </summary>
        /// <param name="path">The patched file to inspect.</param>
        /// <param name="expectedSampleHeadersSize">The sample header table size declared by the patch.</param>
        /// <param name="desiredLoops">The intended loop state that the patch was meant to apply.</param>
        /// <param name="appliedLoops">Flags per sub-sound telling which entries the patch wrote the exact points for.</param>
        /// <param name="expectedInjected">The number of sub-sounds that were expected to gain a flag.</param>
        /// <returns><c>true</c> when the declared length matches the file and the loop flags are readable.</returns>
        /// <remarks>
        /// The exact sample points are asserted for every entry the patch wrote, whether it inserted a flag or
        /// re-pointed one fsbankcl had already emitted. Only an entry whose flag the patch could not rewrite is
        /// accepted with the encoder's own points, so a container that ends up with re-mapped or missing loops is
        /// rejected instead of being delivered.
        /// </remarks>
        private static bool ValidateInjectedContainer(string path, uint expectedSampleHeadersSize, Fsb5LoopInfo[] desiredLoops, bool[] appliedLoops, int expectedInjected)
        {
            byte[] header = new byte[FsbSpecs.HeaderSize_FSB5];
            long fileLength;

            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                fileLength = fs.Length;
                int read = fs.Read(header, 0, header.Length);
                if (read < FsbSpecs.HeaderSize_FSB5)
                {
                    return false;
                }
            }

            uint sampleHeadersSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x0C);
            if (sampleHeadersSize != expectedSampleHeadersSize)
            {
                return false;
            }

            // The freshly built (unpadded) container must tile exactly after the sample header table grew.
            uint version = BitConverter.ToUInt32(header, 0x04);
            uint nameTableSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x10);
            uint dataSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x14);
            long declaredLength = FsbSpecs.GetFsb5HeaderSize(version) + (long)sampleHeadersSize + nameTableSize + dataSize;
            if (declaredLength != fileLength)
            {
                return false;
            }

            // Re-read the loops to confirm every flag the patch wrote is parseable with the requested values.
            Fsb5LoopInfo[] verify = GetFsb5LoopInfos(path, 0);
            if (verify == null)
            {
                return false;
            }

            int verified = 0;
            for (int i = 0; i < desiredLoops.Length && i < verify.Length; i++)
            {
                if (!desiredLoops[i].HasLoop)
                {
                    continue;
                }

                if (!verify[i].HasLoop)
                {
                    return false;
                }

                // Every entry the patch wrote must carry the requested sample points exactly; only an entry whose flag
                // could not be rewritten keeps the points the encoder emitted.
                bool written = appliedLoops != null && i < appliedLoops.Length && appliedLoops[i];
                if (written
                    && (verify[i].LoopStartSample != desiredLoops[i].LoopStartSample
                        || verify[i].LoopEndSample != desiredLoops[i].LoopEndSample))
                {
                    return false;
                }

                verified++;
            }

            return verified >= expectedInjected;
        }

        /// <summary>
        /// Deletes a file if it exists, ignoring any I/O errors.
        /// </summary>
        /// <param name="path">The path of the file to delete. Can be <c>null</c> or empty.</param>
        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // A locked file is left in place; callers tolerate the leftover temporary.
            }
        }

        #endregion
    }
}