/**
 * @file Utilities.Fsb5.cs
 * @brief Partial of the Utilities helper class: FSB5 Header Parsing.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. It holds the members that parse FSB5 container
 * headers and sample headers and the nested <c>FSB5Header</c> and <c>Fsb5LoopInfo</c> types, the
 * loop-flag injection used to preserve loops across a rebuild, and the Name Table probe and strip
 * helpers.
 * The code is a verbatim move from the former single-file Utilities.cs. The FSB5 header and
 * sample-header fields were checked against vgmstream's FSB5 reader (src/meta/fsb5.c). That is a
 * format and behaviour reference for an implementation written here, not copied source. vgmstream is
 * distributed under the ISC license; see LICENSES\VGMSTREAM_LICENSE.txt.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-25
 */

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region FSB5 Header Parsing

        #region FSB5 Sample Count Limit
        /// <summary>
        /// Hard cap on the sub-sound count an FSB5 header may declare. The count is header-controlled, so it is
        /// validated against the sample header table first; this cap bounds a header that declares a huge count
        /// alongside a huge table, before any per-sub-sound array is sized from it.
        /// </summary>
        internal const int MAX_FSB5_SAMPLE_COUNT = 1 << 20;

        #endregion
        #region FSB5 Header Layout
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

        #endregion
        #region Sample Header Walk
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
        private static (uint, uint) ParseFsbHeaderAndGetSampleInfo(string filePath, long fsbChunkOffset, int sampleIndex)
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
                    // Both sizes are header-controlled 32-bit fields, so the sum is computed in long: a 32-bit sum
                    // could wrap to a small value and let the fs.Length check below pass with the sample window
                    // pointing back into the header region.
                    long dataSectionStart = (long)FsbSpecs.GetFsb5HeaderSize(header.Version)
                        + header.SampleHeadersSize + header.NameTableSize;

                    // The section has to start past the header and inside the file before any window is derived
                    // from it; otherwise the same wrap that the long arithmetic prevents could still land on a
                    // plausible-looking offset.
                    if (dataSectionStart < FsbSpecs.GetFsb5HeaderSize(header.Version)
                        || dataSectionStart > fs.Length - fsbChunkOffset)
                    {
                        return (0, 0);
                    }

                    // Convert the 32-byte-unit offsets into byte offsets relative to the data section start. The offset
                    // field is 27 bits wide, so the byte offset overflows 32 bits once the data-section start is added;
                    // the arithmetic is done in long and the result is rejected when it leaves the file.
                    long sampleDataOffset = (long)sampleOffsetUnits * FSB5_SAMPLE_DATA_OFFSET_UNIT;
                    long sampleDataEnd = (sampleIndex + 1 >= header.NumSamples)
                        ? header.DataSize
                        : (long)nextSampleOffsetUnits * FSB5_SAMPLE_DATA_OFFSET_UNIT;

                    long dataOffsetInFsb = dataSectionStart + sampleDataOffset;
                    long dataLengthInFsb = sampleDataEnd - sampleDataOffset;

                    if (dataLengthInFsb <= 0
                        || (long)fsbChunkOffset + dataOffsetInFsb + dataLengthInFsb > fs.Length
                        || dataOffsetInFsb > uint.MaxValue
                        || dataLengthInFsb > uint.MaxValue)
                    {
                        return (0, 0);
                    }

                    return ((uint)dataOffsetInFsb, (uint)dataLengthInFsb);
                }
            }
            // Return a default value on any parsing or I/O error to avoid breaking the calling process.
            catch (Exception)
            {
                return (0, 0);
            }
        }

        #endregion
        #region Loop Info Query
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
        /// <returns>An array indexed by sub-sound holding its <see cref="Fsb5LoopInfo"/>, or <c>null</c> when the
        /// container cannot be read at all.</returns>
        /// <remarks>
        /// FMOD reports <c>LOOP_OFF</c> for FSB5 sub-sounds even when they loop, so loop presence cannot be derived
        /// from the sound mode. The authoritative source is the sample-header extra-flag chain: a flag of type 3
        /// (LOOP) carries the loop start and end as two little-endian 32-bit sample counts. This walks the
        /// variable-length chain exactly like <see cref="ParseFsbHeaderAndGetSampleInfo"/> so each entry's flags are
        /// located correctly regardless of how many extra flags a sub-sound holds.
        /// A single malformed entry no longer rejects the whole container: the walk stops and the loops recovered for
        /// the preceding sub-sounds are returned, because <c>null</c> is memoised and read by every caller as "this
        /// bank has no loops at all", which silently dropped the loops of every other sub-sound.
        /// </remarks>
        public static Fsb5LoopInfo[] GetFsb5LoopInfos(string filePath, long fsbChunkOffset)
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

                    // The declared sub-sound count is header-controlled and cannot be trusted, so it is validated
                    // before anything is allocated for it. Every entry occupies at least one 8-byte sample-mode
                    // field, so a count larger than the table can hold is impossible; the hard cap limits a header
                    // that declares a huge count alongside a huge table.
                    long maxEntries = header.SampleHeadersSize / FSB5_SAMPLE_MODE_FIELD_SIZE;
                    if (header.NumSamples > maxEntries || header.NumSamples > MAX_FSB5_SAMPLE_COUNT)
                    {
                        System.Diagnostics.Debug.WriteLine($"GetFsb5LoopInfos: declared sample count {header.NumSamples} exceeds the {maxEntries}-entry sample header table and the {MAX_FSB5_SAMPLE_COUNT}-sample cap; rejecting.");
                        return null;
                    }

                    long sampleHeaderTableStart = fsbChunkOffset + FsbSpecs.GetFsb5HeaderSize(header.Version);
                    long sampleHeaderTableEnd = sampleHeaderTableStart + header.SampleHeadersSize;
                    if (sampleHeaderTableStart < 0 || sampleHeaderTableEnd > fs.Length)
                    {
                        System.Diagnostics.Debug.WriteLine($"GetFsb5LoopInfos: sample header table [{sampleHeaderTableStart}, {sampleHeaderTableEnd}) lies outside the {fs.Length}-byte file; rejecting.");
                        return null;
                    }

                    var loopInfos = new Fsb5LoopInfo[header.NumSamples];

                    // Walk every entry in the sample header table, recording the type-3 loop payload where present.
                    // A malformed entry stops the walk instead of rejecting the container: the loops recorded for the
                    // earlier sub-sounds are real, and returning null here would make every caller treat the whole
                    // bank as loop-free.
                    long entryOffset = sampleHeaderTableStart;
                    for (int i = 0; i < header.NumSamples; i++)
                    {
                        if (entryOffset + FSB5_SAMPLE_MODE_FIELD_SIZE > sampleHeaderTableEnd)
                        {
                            System.Diagnostics.Debug.WriteLine($"GetFsb5LoopInfos: sample entry {i} does not fit inside the sample header table; loop flags after it are unknown.");
                            break;
                        }

                        fs.Seek(entryOffset, SeekOrigin.Begin);
                        ulong sampleMode = br.ReadUInt64();
                        entryOffset += FSB5_SAMPLE_MODE_FIELD_SIZE;

                        bool entryHasLoop = false;
                        uint entryLoopStart = 0;
                        uint entryLoopEnd = 0;

                        if ((sampleMode & FSB5_SAMPLE_MODE_EXTRA_PARAMS_BIT) != 0)
                        {
                            uint extraFlagContinue;
                            do
                            {
                                if (entryOffset + FSB5_EXTRA_FLAG_WORD_SIZE > sampleHeaderTableEnd)
                                {
                                    System.Diagnostics.Debug.WriteLine($"GetFsb5LoopInfos: the extra-flag word of sample entry {i} does not fit inside the sample header table; loop flags after it are unknown.");
                                    return loopInfos;
                                }

                                fs.Seek(entryOffset, SeekOrigin.Begin);
                                uint extraFlag = br.ReadUInt32();
                                entryOffset += FSB5_EXTRA_FLAG_WORD_SIZE;

                                uint flagType = (extraFlag >> FSB5_EXTRA_FLAG_TYPE_SHIFT) & FSB5_EXTRA_FLAG_TYPE_MASK;
                                uint payloadSize = (extraFlag >> FSB5_EXTRA_FLAG_SIZE_SHIFT) & FSB5_EXTRA_FLAG_SIZE_MASK;

                                if (flagType == FSB5_EXTRA_FLAG_TYPE_LOOP && payloadSize >= FSB5_LOOP_PAYLOAD_SIZE)
                                {
                                    // The 8-byte payload has to fit inside the table before it is read: only the 4-byte
                                    // flag word was bounds-checked, so a truncated entry threw here and the catch below
                                    // returned null for the entire container.
                                    if (entryOffset + FSB5_LOOP_PAYLOAD_SIZE > sampleHeaderTableEnd)
                                    {
                                        System.Diagnostics.Debug.WriteLine($"GetFsb5LoopInfos: the loop payload of sample entry {i} does not fit inside the sample header table; loop flags after it are unknown.");
                                        return loopInfos;
                                    }

                                    entryHasLoop = true;
                                    entryLoopStart = br.ReadUInt32();
                                    entryLoopEnd = br.ReadUInt32();
                                }

                                entryOffset += payloadSize;
                                extraFlagContinue = extraFlag & FSB5_EXTRA_FLAG_CONTINUE_BIT;
                            }
                            while (extraFlagContinue != 0);

                            if (entryOffset > sampleHeaderTableEnd)
                            {
                                System.Diagnostics.Debug.WriteLine($"GetFsb5LoopInfos: sample entry {i} runs past the sample header table; loop flags after it are unknown.");
                                break;
                            }
                        }

                        if (entryHasLoop)
                        {
                            loopInfos[i].HasLoop = true;
                            loopInfos[i].LoopStartSample = entryLoopStart;
                            loopInfos[i].LoopEndSample = entryLoopEnd;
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

        #endregion
        #region Loop Flag Injection
        /// <summary>
        /// Describes what <see cref="InjectLoopFlags"/> did with the container it was asked to patch.
        /// </summary>
        /// <remarks>
        /// The returned byte count cannot tell "nothing had to change" apart from "the patch was built and then
        /// rejected", and a rejection silently leaves the delivered file without the loops it should carry, so both
        /// are reported explicitly instead of both collapsing into 0.
        /// </remarks>
        public enum LoopInjectionOutcome
        {
            /// <summary>
            /// No loop state was supplied or the container already carried every requested loop, so nothing was written.
            /// </summary>
            NoChange,

            /// <summary>
            /// A patched container was built, validated and written back in place.
            /// </summary>
            Patched,

            /// <summary>
            /// The requested loops could not be applied and verified: the container was not a usable FSB5 to patch, the
            /// patch could not be built, or the patched copy failed validation. The file on disk was left untouched.
            /// </summary>
            Rejected
        }

        /// <summary>
        /// Inserts type-3 (LOOP) sample-header flags into an FSB5 file for sub-sounds that should loop but do not.
        /// </summary>
        /// <param name="fsbPath">The FSB5 file to patch in place. Must not be <c>null</c>.</param>
        /// <param name="desiredLoops">The intended loop state per sub-sound (sample units). Can be <c>null</c>.</param>
        /// <param name="outcome">Receives whether the container was left alone, patched in place or left alone because
        /// the patch was rejected. Always assigned, including on the paths that return 0.</param>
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
        /// A patch that cannot be delivered is reported through <paramref name="outcome"/> as
        /// <see cref="LoopInjectionOutcome.Rejected"/> rather than as a 0 that is indistinguishable from a no-op.
        /// </remarks>
        public static int InjectLoopFlags(string fsbPath, Fsb5LoopInfo[] desiredLoops, out LoopInjectionOutcome outcome)
        {
            // A request that carries no loop state has nothing to restore, so the container is never touched.
            if (string.IsNullOrEmpty(fsbPath) || desiredLoops == null || desiredLoops.Length == 0 || !File.Exists(fsbPath))
            {
                outcome = LoopInjectionOutcome.NoChange;
                return 0;
            }

            // Every path below either leaves the container alone (this default) or overrides the outcome explicitly.
            outcome = LoopInjectionOutcome.NoChange;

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
                        outcome = LoopInjectionOutcome.Rejected;
                        return 0;
                    }

                    int probeRead = fs.Read(fileProbe, 0, fileProbe.Length);
                    if (probeRead < FsbSpecs.HeaderSize_FSB5 || Encoding.ASCII.GetString(fileProbe, 0, 4) != FsbSpecs.SignatureFSB5)
                    {
                        outcome = LoopInjectionOutcome.Rejected;
                        return 0;
                    }

                    uint version = BitConverter.ToUInt32(fileProbe, 0x04);
                    int baseHeaderSize = FsbSpecs.GetFsb5HeaderSize(version);
                    int numSamples = BitConverter.ToInt32(fileProbe, FsbSpecs.Offset_0x08);
                    int sampleHeadersSize = (int)BitConverter.ToUInt32(fileProbe, FsbSpecs.Offset_0x0C);

                    if (numSamples <= 0 || sampleHeadersSize <= 0 || baseHeaderSize + (long)sampleHeadersSize > fs.Length)
                    {
                        outcome = LoopInjectionOutcome.Rejected;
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
                            outcome = LoopInjectionOutcome.Rejected;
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
                    if (newTable == null)
                    {
                        // The sample header table could not be walked, so no patch could be built for it.
                        outcome = LoopInjectionOutcome.Rejected;
                        return 0;
                    }
                    if (patched <= 0)
                    {
                        // The container already carries every requested loop, so there is nothing to change.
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
                        // The patch was built but did not survive validation, so the built file keeps the loops
                        // fsbankcl produced. Reporting that instead of returning a bare 0 is what keeps the loss visible.
                        TryDeleteFile(tempPath);
                        outcome = LoopInjectionOutcome.Rejected;
                        return 0;
                    }
                }

                // Replace atomically: a plain overwrite-copy truncates the built FSB first, so a failure here would
                // leave a partial container that still reports as a successful rebuild.
                ReplaceFileAtomic(tempPath, fsbPath);
                outcome = LoopInjectionOutcome.Patched;
                return injectedTotal;
            }
            // A failure here must never break the rebuild: the caller keeps the unpatched container instead.
            catch (Exception)
            {
                TryDeleteFile(tempPath);
                outcome = LoopInjectionOutcome.Rejected;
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
        /// exact requested loop points for it, or <c>null</c> when the declared sample count was rejected.</param>
        /// <returns>The number of sub-sounds whose header bytes were changed, or 0 when the table needed no change.</returns>
        private static int BuildPatchedSampleHeaderTable(byte[] table, int numSamples, Fsb5LoopInfo[] desiredLoops,
            uint loopFlagWord, int loopFlagBytes, out byte[] newTable, out int insertedFlags, out bool[] appliedLoops)
        {
            newTable = null;
            insertedFlags = 0;
            appliedLoops = null;

            // The declared sub-sound count is header-controlled and cannot be trusted, so it is validated before
            // the per-sub-sound array is allocated. Every entry occupies at least one 8-byte sample-mode field,
            // so a count larger than the table can hold is impossible; the hard cap bounds a header that declares
            // a huge count alongside a huge table.
            if (numSamples <= 0 || numSamples > table.Length / FSB5_SAMPLE_MODE_FIELD_SIZE || numSamples > MAX_FSB5_SAMPLE_COUNT)
            {
                System.Diagnostics.Debug.WriteLine($"BuildPatchedSampleHeaderTable: declared sample count {numSamples} is out of range for a {table.Length}-byte sample header table; rejecting.");
                return 0;
            }

            if (!TryDecideFsb5EntryGeometry(table, numSamples, out bool separateSampleCount))
            {
                System.Diagnostics.Debug.WriteLine($"BuildPatchedSampleHeaderTable: sample header table geometry could not be resolved for {numSamples} entries; rejecting.");
                return 0;
            }

            int entryBaseSize = separateSampleCount ? 12 : FSB5_SAMPLE_MODE_FIELD_SIZE;
            if (numSamples > table.Length / entryBaseSize)
            {
                return 0;
            }

            appliedLoops = new bool[numSamples];

            using (var outMs = new MemoryStream(table.Length + loopFlagBytes))
            {
                int patchedEntries = 0;
                int entryOffset = 0;

                for (int i = 0; i < numSamples; i++)
                {
                    if (entryOffset + entryBaseSize > table.Length)
                    {
                        return 0;
                    }

                    ulong sampleMode = BitConverter.ToUInt64(table, entryOffset);
                    int entryStart = entryOffset;
                    int cursor = entryOffset + entryBaseSize;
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

        #endregion
        #region Name Table Probe & Strip
        /// <summary>
        /// Checks whether the FSB5 container at the specified offset contains a Name Table; <c>true</c> when the
        /// header cannot be read, or is not an FSB5 header.
        /// </summary>
        public static bool HasFsb5NameTable(string path, long offset)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length - offset < FsbSpecs.HeaderSize_FSB5_V1)
                    {
                        return true;
                    }

                    fs.Seek(offset, SeekOrigin.Begin);
                    byte[] header = new byte[FsbSpecs.HeaderSize_FSB5_V1];
                    int read = fs.Read(header, 0, header.Length);
                    if (read < header.Length)
                    {
                        return true;
                    }

                    if (header[0] == 'F' && header[1] == 'S' && header[2] == 'B' && header[3] == '5')
                    {
                        uint nameTableSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x10);
                        return nameTableSize > 0;
                    }
                }
            }
            catch (Exception)
            {
            }
            return true;
        }

        /// <summary>
        /// Strips the synthetic Name Table generated by fsbankcl from an FSB5 container,
        /// restoring the original nameless layout and removing Name Table bloat.
        /// </summary>
        /// <param name="path">The path to the .fsb file.</param>
        /// <returns>
        /// <c>true</c> when the file has no Name Table (including an already stripped one), the table was removed,
        /// or the sub-version is one this build cannot shift (the table is then kept);
        /// <c>false</c> when the file could not be rewritten safely, in which case the original is unchanged.
        /// </returns>
        public static bool StripFsb5NameTable(string path)
        {
            return StripFsb5NameTable(path, out _);
        }

        /// <summary>
        /// Strips the synthetic Name Table from an FSB5 container without ever modifying the original in place.
        /// </summary>
        /// <param name="path">The path to the .fsb file.</param>
        /// <param name="error">Receives the failure reason, or <c>null</c> on success.</param>
        /// <returns>
        /// <c>true</c> when the file has no Name Table (including an already stripped one), the table was removed, or an
        /// unsupported sub-version kept the table in place;
        /// <c>false</c> when the file could not be rewritten safely. A failure leaves the original byte-identical.
        /// </returns>
        /// <remarks>
        /// The data section is shifted forward, so a partial write would leave a header that still describes the old
        /// name-table size while the data had already moved. The new layout is therefore written to a sibling file,
        /// verified against the source (the sample table in full, plus the first and last 4 KiB of the data section),
        /// flushed, and only then published with an atomic replace.
        /// </remarks>
        public static bool StripFsb5NameTable(string path, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                error = "file not found";
                return false;
            }

            string tempPath = BuildNameStripTempPath(path);
            try
            {
                int headerSize;
                uint sampleHeadersSize;
                uint dataSize;
                long dataSectionStart;

                using (var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan))
                {
                    long fileLength = source.Length;
                    if (fileLength < FsbSpecs.HeaderSize_FSB5)
                    {
                        error = "file is shorter than an FSB5 header";
                        return false;
                    }

                    byte[] header = new byte[FsbSpecs.HeaderSize_FSB5];
                    if (!ReadExactly(source, header, 0, header.Length))
                    {
                        error = "short read of the FSB5 header";
                        return false;
                    }

                    if (Encoding.ASCII.GetString(header, 0, 4) != FsbSpecs.SignatureFSB5)
                    {
                        error = "not an FSB5 container";
                        return false;
                    }

                    uint version = BitConverter.ToUInt32(header, 0x04);
                    if (version != 0 && version != 1)
                    {
                        // Keeping a name table only costs bytes; rejecting here would discard a fully built bank
                        // because this build does not know how to shift an unknown layout.
                        RecordDiagnostic(
                            $"StripFsb5NameTable: unsupported FSB5 sub-version {version}; the name table was kept.");
                        return true;
                    }

                    headerSize = FsbSpecs.GetFsb5HeaderSize(version);
                    sampleHeadersSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x0C);
                    uint nameTableSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x10);
                    dataSize = BitConverter.ToUInt32(header, FsbSpecs.Offset_0x14);

                    if (nameTableSize == 0)
                    {
                        // Nothing to strip. Treating this as success keeps the operation idempotent for a file that
                        // an earlier attempt (or fsbankcl itself) already wrote without a name table.
                        return true;
                    }

                    long declaredLength = headerSize + (long)sampleHeadersSize + nameTableSize + dataSize;
                    if (declaredLength > fileLength)
                    {
                        error = "declared length exceeds the file length";
                        return false;
                    }

                    dataSectionStart = headerSize + (long)sampleHeadersSize + nameTableSize;

                    using (var destination = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.SequentialScan))
                    {
                        Array.Copy(BitConverter.GetBytes(0u), 0, header, FsbSpecs.Offset_0x10, 4);
                        destination.Write(header, 0, headerSize);

                        CopyExactRange(source, destination, headerSize, sampleHeadersSize);
                        CopyExactRange(source, destination, dataSectionStart, dataSize);

                        destination.Flush(true);
                    }
                }

                long expectedLength = headerSize + (long)sampleHeadersSize + dataSize;
                if (!VerifyStrippedNameTable(path, tempPath, headerSize, sampleHeadersSize, dataSize,
                        dataSectionStart, expectedLength, out error))
                {
                    return false;
                }

                ReplaceFileAtomic(tempPath, path);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                System.Diagnostics.Debug.WriteLine($"StripFsb5NameTable failed for '{path}': {ex.Message}");
                return false;
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }

        #endregion
        #region Name Table Strip I/O Helpers
        /// <summary>
        /// Builds a sibling temporary path for the name-table rewrite, keeping it on the destination volume.
        /// </summary>
        private static string BuildNameStripTempPath(string path)
        {
            // A fixed sibling name lets two instances rebuilding the same output overwrite or delete each other's
            // temporary file. The random name stays on the destination volume, which File.Replace requires.
            string directory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(directory))
            {
                directory = ".";
            }

            return Path.Combine(directory, "~nt" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
        }

        /// <summary>
        /// Reads exactly <paramref name="count"/> bytes or reports that the stream ended early.
        /// </summary>
        private static bool ReadExactly(Stream stream, byte[] buffer, int offset, int count)
        {
            while (count > 0)
            {
                int read = stream.Read(buffer, offset, count);
                if (read <= 0)
                {
                    return false;
                }

                offset += read;
                count -= read;
            }

            return true;
        }

        /// <summary>
        /// Copies an exact byte range; an early end of stream is an error, never a silent partial copy.
        /// </summary>
        private static void CopyExactRange(Stream source, Stream destination, long offset, long count)
        {
            byte[] buffer = new byte[65536];
            source.Seek(offset, SeekOrigin.Begin);
            while (count > 0)
            {
                int wanted = (int)Math.Min(buffer.Length, count);
                int read = source.Read(buffer, 0, wanted);
                if (read <= 0)
                {
                    throw new IOException($"unexpected end of stream while copying {count} byte(s) at offset {offset}");
                }

                destination.Write(buffer, 0, read);
                count -= read;
            }
        }

        /// <summary>
        /// Verifies the rewritten file before it replaces the original.
        /// </summary>
        private static bool VerifyStrippedNameTable(string sourcePath, string tempPath, int headerSize,
            uint sampleHeadersSize, uint dataSize, long dataSectionStart, long expectedLength, out string error)
        {
            error = null;
            try
            {
                using (var temp = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan))
                {
                    if (temp.Length != expectedLength)
                    {
                        error = $"rewritten length {temp.Length} is not the expected {expectedLength}";
                        return false;
                    }

                    byte[] header = new byte[headerSize];
                    if (!ReadExactly(temp, header, 0, header.Length))
                    {
                        error = "short read of the rewritten header";
                        return false;
                    }

                    if (Encoding.ASCII.GetString(header, 0, 4) != FsbSpecs.SignatureFSB5)
                    {
                        error = "rewritten file lost the FSB5 signature";
                        return false;
                    }

                    if (BitConverter.ToUInt32(header, FsbSpecs.Offset_0x10) != 0)
                    {
                        error = "rewritten header still declares a name table";
                        return false;
                    }

                    if (BitConverter.ToUInt32(header, FsbSpecs.Offset_0x0C) != sampleHeadersSize
                        || BitConverter.ToUInt32(header, FsbSpecs.Offset_0x14) != dataSize)
                    {
                        error = "rewritten header changed a sample table or data size";
                        return false;
                    }
                }

                if (!RangesEqual(sourcePath, headerSize, tempPath, headerSize, sampleHeadersSize))
                {
                    error = "the sample header table was not preserved";
                    return false;
                }

                long compared = Math.Min(4096L, dataSize);
                if (compared > 0)
                {
                    if (!RangesEqual(sourcePath, dataSectionStart, tempPath, headerSize + (long)sampleHeadersSize, compared))
                    {
                        error = "the first data bytes were not shifted correctly";
                        return false;
                    }

                    if (!RangesEqual(sourcePath, dataSectionStart + dataSize - compared,
                            tempPath, headerSize + (long)sampleHeadersSize + dataSize - compared, compared))
                    {
                        error = "the last data bytes were not shifted correctly";
                        return false;
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Compares two byte ranges from two files.
        /// </summary>
        private static bool RangesEqual(string firstPath, long firstOffset, string secondPath, long secondOffset, long count)
        {
            using (var first = new FileStream(firstPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan))
            using (var second = new FileStream(secondPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, FileOptions.SequentialScan))
            {
                first.Seek(firstOffset, SeekOrigin.Begin);
                second.Seek(secondOffset, SeekOrigin.Begin);

                byte[] firstBuffer = new byte[65536];
                byte[] secondBuffer = new byte[65536];
                while (count > 0)
                {
                    int wanted = (int)Math.Min(firstBuffer.Length, count);
                    if (!ReadExactly(first, firstBuffer, 0, wanted)
                        || !ReadExactly(second, secondBuffer, 0, wanted))
                    {
                        return false;
                    }

                    for (int i = 0; i < wanted; i++)
                    {
                        if (firstBuffer[i] != secondBuffer[i])
                        {
                            return false;
                        }
                    }

                    count -= wanted;
                }

                return true;
            }
        }

        #endregion
        #endregion
    }
}