/**
 * @file Utilities.LegacySplice.cs
 * @brief Partial of the Utilities helper class: in-place payload replacement inside legacy FSB1/2/3/4 containers.
 *
 * @details
 * One part of the partial <c>Utilities</c> class. Legacy containers must keep their version, sample count, names and
 * data layout to stay loadable by the FMOD build the game shipped with, so a rebuild only rewrites the bytes of the
 * target sample plus that sample's own header fields.
 *
 * FSB1..FSB4 carry no per-sample data offsets: every sample's payload position is the running sum of the sample
 * lengths. Replacing a payload with a smaller one therefore keeps the original length field and zero pads the rest, so
 * the following samples stay exactly where they were. The container size never changes.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-24
 */

using System;
using System.IO;
using System.Text;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region Legacy In-Place Payload Replacement

        /// <summary>
        /// Container-wide mode bit (FSOUND_FSB_SOURCE_MPEG_PADDED4) that pads every sample's data block end up to
        /// a 0x20 boundary. LocateSample aligns its running data cursor for this bit, but the cursor it computes
        /// is never read or compared with anything, so the alignment never affects the returned entry.
        /// </summary>
        private const uint LegacyGlobalFlagMpegPadded4 = 0x00000040;

        /// <summary>
        /// Per-sample flag (FSOUND_DUPLICATE) marking a sample that reuses the previous sample's data.
        /// </summary>
        private const uint LegacyFlagDuplicate = 0x00008000;

        /// <summary>
        /// Container-wide flag (FSOUND_FSB_SOURCE_BASICHEADERS) that stores every sample after the first as an
        /// 8-byte compact header carrying only the two length fields.
        /// </summary>
        private const uint LegacyGlobalFlagBasicHeaders = 0x00000002;

        /// <summary>
        /// Per-sample flag (FSOUND_DUPLICATE) marking a sample that stores no data of its own: it reuses the previous
        /// sample's payload, so its data window belongs to that other sub-sound.
        /// </summary>
        private const uint LEGACY_MODE_DUPLICATE = 0x00008000;

        /// <summary>
        /// Field offsets of a legacy sample header, which differ between FSB1 and the FSB2/3/4 family.
        /// </summary>
        private struct LegacySampleFields
        {
            public long EntryOffset;
            public int LengthSamplesOffset;
            public int LoopStartOffset;
            public int LoopEndOffset;
            public int ModeOffset;
            public bool Compact;
        }

        /// <summary>
        /// Replaces one sub-sound payload inside a legacy FSB1/2/3/4 container without moving anything else.
        /// </summary>
        /// <param name="path">Container to patch in place.</param>
        /// <param name="info">Sub-sound being replaced; supplies the container version, data window and index.</param>
        /// <param name="newPayload">Encoded replacement audio, in the same codec as the original sample.</param>
        /// <param name="newSampleCount">Sample count the replacement decodes to.</param>
        /// <param name="loopStart">New loop start in samples, or 0 for no loop.</param>
        /// <param name="loopEnd">New loop end in samples, or 0 for no loop.</param>
        /// <param name="reason">Failure description when the method returns <c>false</c>, or a success note when the
        /// loop state of the target had to be reported.</param>
        /// <returns><c>true</c> when the container was patched, or the duplicate target was left unchanged.</returns>
        /// <remarks>
        /// The declared compressed length is deliberately left untouched: it defines where every following sample
        /// starts, so changing it would shift the whole data section. Only the payload bytes, the decoded sample count
        /// and the loop state are written.
        /// </remarks>
        public static bool TrySpliceLegacySample(string path, AudioInfo info, byte[] newPayload, uint newSampleCount,
            uint loopStart, uint loopEnd, out string reason)
        {
            return TrySpliceLegacySample(path, info, newPayload, newSampleCount, loopStart, loopEnd, out reason, out _);
        }

        /// <summary>
        /// Replaces one sub-sound payload and reports whether the target was a duplicate that owns no data.
        /// </summary>
        /// <param name="path">Container to patch in place.</param>
        /// <param name="info">Sub-sound being replaced.</param>
        /// <param name="newPayload">Encoded replacement audio.</param>
        /// <param name="newSampleCount">Sample count the replacement decodes to.</param>
        /// <param name="loopStart">New loop start in samples, or 0 for no loop.</param>
        /// <param name="loopEnd">New loop end in samples, or 0 for no loop.</param>
        /// <param name="reason">Failure description or a success note.</param>
        /// <param name="skippedDuplicate"><c>true</c> when the target shares its data with the previous sub-sound.</param>
        /// <returns><c>true</c> when the container was patched or the duplicate was deliberately left unchanged.</returns>
        public static bool TrySpliceLegacySample(string path, AudioInfo info, byte[] newPayload, uint newSampleCount,
            uint loopStart, uint loopEnd, out string reason, out bool skippedDuplicate)
        {
            reason = null;
            skippedDuplicate = false;
            if (string.IsNullOrEmpty(path) || newPayload == null || newPayload.Length == 0)
            {
                reason = "The arguments or the replacement payload are empty.";
                return false;
            }

            if (newPayload.Length > info.DataLength)
            {
                reason = string.Format("The replacement payload is larger than the original ({0} > {1} bytes).", newPayload.Length, info.DataLength);
                return false;
            }

            // A legacy FSB can also live inside a .bank file, so every position below is relative to the chunk start.
            long baseOffset = info.FileOffset;

            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                using (BinaryReader reader = new BinaryReader(fs, Encoding.ASCII, true))
                using (BinaryWriter writer = new BinaryWriter(fs, Encoding.ASCII, true))
                {
                    char version;
                    int numSamples;
                    int sampleHeadersSize;
                    bool alignSampleDataTo32;
                    bool hasBasicHeaders;
                    if (!ReadLegacyTableHeader(fs, reader, baseOffset, out version, out numSamples, out sampleHeadersSize, out alignSampleDataTo32, out hasBasicHeaders))
                    {
                        reason = "The legacy FSB header could not be read.";
                        return false;
                    }

                    long tableStart = baseOffset + GetLegacyHeaderSize(version);
                    long tableEnd = tableStart + sampleHeadersSize;
                    if (tableStart <= baseOffset || tableEnd > fs.Length)
                    {
                        reason = "The table lies outside the container bounds.";
                        return false;
                    }

                    LegacySampleFields? located = LocateSample(fs, reader, version, baseOffset, tableStart, tableEnd, numSamples, alignSampleDataTo32, hasBasicHeaders, info.Index);
                    if (located == null)
                    {
                        reason = "The sample header of the target sub-sound was not found.";
                        return false;
                    }

                    LegacySampleFields target = located.Value;

                    // A sample flagged FSOUND_DUPLICATE stores no data of its own: the window it was parsed with points
                    // at the previous sample's payload. Writing a replacement there would silently overwrite that
                    // other sub-sound, so the splice is refused and the caller reports which sub-sound was skipped.
                    // Compact entries carry no per-sample mode, so they cannot be duplicates.
                    if (!target.Compact)
                    {
                        fs.Seek(target.EntryOffset + target.ModeOffset, SeekOrigin.Begin);
                        if ((reader.ReadUInt32() & LEGACY_MODE_DUPLICATE) != 0)
                        {
                            // A duplicate owns no payload of its own. The previous sample's data is the real
                            // target, so leave this entry unchanged instead of failing the whole container.
                            // Surface the link so the caller can tell the user which source sub-sound controls it.
                            int linkedIndex = info.Index > 0 ? info.Index - 1 : 0;
                            reason = string.Format(
                                "FSOUND_DUPLICATE: sub-sound {0} shares data with previous sub-sound {1}; modify sub-sound {1} to change both.",
                                info.Index, linkedIndex);
                            skippedDuplicate = true;
                            return true;
                        }
                    }

                    // The window must lie inside the file. A declared length that runs past the end means the source
                    // was truncated, and seeking there and writing would extend the container past its recorded size
                    // and shift every following sample.
                    long windowStart = baseOffset + info.DataOffset;
                    long windowEnd = windowStart + info.DataLength;
                    if (windowStart < 0 || windowEnd > fs.Length)
                    {
                        reason = "The sample data window lies outside the file, so it cannot be replaced.";
                        return false;
                    }

                    // Payload first, then the untouched remainder of the original window is cleared.
                    fs.Seek(windowStart, SeekOrigin.Begin);
                    writer.Write(newPayload);
                    long remaining = (long)info.DataLength - newPayload.Length;
                    if (remaining > 0)
                    {
                        byte[] padding = new byte[Math.Min(remaining, 64 * 1024)];
                        while (remaining > 0)
                        {
                            int block = (int)Math.Min(remaining, padding.Length);
                            writer.Write(padding, 0, block);
                            remaining -= block;
                        }
                    }

                    fs.Seek(target.EntryOffset + target.LengthSamplesOffset, SeekOrigin.Begin);
                    writer.Write(newSampleCount);

                    // Compact headers store no loop or mode fields: those attributes are inherited from the full header
                    // of the first sample, so only the payload and the sample count can be updated for them.
                    if (!target.Compact)
                    {
                        fs.Seek(target.EntryOffset + target.LoopStartOffset, SeekOrigin.Begin);
                        writer.Write(loopStart);
                        writer.Write(loopEnd);

                        fs.Seek(target.EntryOffset + target.ModeOffset, SeekOrigin.Begin);
                        uint mode = reader.ReadUInt32();
                        uint originalLoopType = mode & LEGACY_MODE_LOOP_MASK;
                        bool hadLoop = (originalLoopType & (LEGACY_MODE_LOOP_NORMAL | LEGACY_MODE_LOOP_BIDI)) != 0;
                        mode &= ~LEGACY_MODE_LOOP_MASK;
                        if (loopEnd > loopStart)
                        {
                            // BIDI is a playback direction: turning it into NORMAL changed the sound. Keep the
                            // original direction whenever it had a loop.
                            mode |= (originalLoopType & LEGACY_MODE_LOOP_BIDI) != 0
                                ? LEGACY_MODE_LOOP_BIDI
                                : LEGACY_MODE_LOOP_NORMAL;
                            if (!hadLoop)
                            {
                                reason = string.Format(
                                    "'{0}': the replacement now loops, although the original sub-sound did not.",
                                    info.Name);
                            }
                        }
                        else
                        {
                            mode |= LEGACY_MODE_LOOP_OFF;
                            if (hadLoop)
                            {
                                reason = string.Format(
                                    "'{0}': the loop of the original sub-sound was dropped because the replacement has no valid loop range.",
                                    info.Name);
                            }
                        }

                        fs.Seek(target.EntryOffset + target.ModeOffset, SeekOrigin.Begin);
                        writer.Write(mode);
                    }

                    writer.Flush();
                    return true;
                }
            }
            catch (Exception ex)
            {
                reason = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Reads the version, sample count and sample-header size of a legacy container.
        /// </summary>
        /// <param name="fs">Open container stream.</param>
        /// <param name="reader">Reader over the same stream.</param>
        /// <param name="baseOffset">Byte offset where the FSB container header begins in the stream.</param>
        /// <param name="version">Receives the version character.</param>
        /// <param name="numSamples">Receives the declared sample count.</param>
        /// <param name="sampleHeadersSize">Receives the sample header table size.</param>
        /// <param name="alignSampleDataTo32">Receives whether sample blocks are padded up to a 0x20 boundary.</param>
        /// <param name="hasBasicHeaders">Receives whether the container uses basic (compact) sample headers.</param>
        /// <returns><c>true</c> when the header could be read.</returns>
        private static bool ReadLegacyTableHeader(FileStream fs, BinaryReader reader, long baseOffset, out char version,
            out int numSamples, out int sampleHeadersSize, out bool alignSampleDataTo32, out bool hasBasicHeaders)
        {
            version = '0';
            numSamples = 0;
            sampleHeadersSize = 0;
            alignSampleDataTo32 = false;
            hasBasicHeaders = false;

            fs.Seek(baseOffset, SeekOrigin.Begin);
            byte[] signature = reader.ReadBytes(4);
            if (signature.Length < 4 || signature[0] != 'F' || signature[1] != 'S' || signature[2] != 'B')
            {
                return false;
            }

            char parsed = (char)signature[3];
            if (parsed < '1' || parsed > '4')
            {
                return false;
            }

            fs.Seek(baseOffset + 0x04, SeekOrigin.Begin);
            int samples = reader.ReadInt32();
            if (samples <= 0 || samples > (1 << 20))
            {
                return false;
            }

            // FSB1 has no sample-header size field: the table is always 64 bytes per sample, and the field at 0x08
            // holds the data size instead.
            int headers = parsed == '1'
                ? samples * FsbSpecs.Fsb1SampleHeaderSize
                : reader.ReadInt32();

            if (headers <= 0)
            {
                return false;
            }

            // FSB3/4 store the container-wide mode word at 0x14; the MPEG_PADDED4 bit pads every sample's
            // data block up to a 0x20 boundary. LocateSample aligns its running data cursor for this bit, but
            // that cursor is never read, so the alignment neither moves nor validates any sample.
            if (parsed == '3' || parsed == '4')
            {
                fs.Seek(baseOffset + 0x14, SeekOrigin.Begin);
                uint globalMode = reader.ReadUInt32();
                alignSampleDataTo32 = (globalMode & LegacyGlobalFlagMpegPadded4) != 0;
                hasBasicHeaders = (globalMode & LegacyGlobalFlagBasicHeaders) != 0;
            }

            version = parsed;
            numSamples = samples;
            sampleHeadersSize = headers;
            return true;
        }

        /// <summary>
        /// Reads the main-header size of a legacy FSB version.
        /// </summary>
        /// <param name="version">Version character ('1'..'4').</param>
        /// <returns>The header size, or 0 when the version is not a legacy one.</returns>
        private static int GetLegacyHeaderSize(char version)
        {
            switch (version)
            {
                case '1':
                    return FsbSpecs.HeaderSize_FSB1;
                case '2':
                    return FsbSpecs.HeaderSize_FSB2;
                case '3':
                    return FsbSpecs.HeaderSize_FSB3;
                case '4':
                    return FsbSpecs.HeaderSize_FSB4;
                default:
                    return 0;
            }
        }

        /// <summary>
        /// Walks the sample header table and returns the entry for the requested sub-sound index.
        /// </summary>
        /// <param name="fs">Open container stream.</param>
        /// <param name="reader">Reader over the same stream.</param>
        /// <param name="version">Container version character.</param>
        /// <param name="baseOffset">Byte offset where the FSB container begins in the stream; used only for the
        /// 0x20 alignment arithmetic of the running data cursor, whose result is never read.</param>
        /// <param name="tableStart">Offset of the first sample header.</param>
        /// <param name="tableEnd">Offset just past the sample header table.</param>
        /// <param name="numSamples">Declared sample count.</param>
        /// <param name="alignSampleDataTo32">Whether each sample's data block is padded up to a 0x20 boundary;
        /// the walk applies the padding to its running data cursor only, and that cursor is never read.</param>
        /// <param name="hasBasicHeaders">Whether samples after the first use the 8-byte compact header.</param>
        /// <param name="wantedIndex">Sub-sound index inside the container.</param>
        /// <returns>The matching entry's field layout, or <c>null</c>.</returns>
        private static LegacySampleFields? LocateSample(FileStream fs, BinaryReader reader, char version, long baseOffset,
            long tableStart, long tableEnd, int numSamples, bool alignSampleDataTo32, bool hasBasicHeaders, int wantedIndex)
        {
            long entryOffset = tableStart;
            long dataCursor = tableEnd;

            // Compact entries inherit their mode from the first sample, so a duplicate flag there applies to all.
            bool basicDuplicate = false;
            if (hasBasicHeaders)
            {
                int firstModeOffset = version == '1' ? 0x34 : 0x30;
                fs.Seek(tableStart + firstModeOffset, SeekOrigin.Begin);
                basicDuplicate = (reader.ReadUInt32() & LegacyFlagDuplicate) != 0;
            }

            for (int i = 0; i < numSamples; i++)
            {
                if (entryOffset + 0x08 > tableEnd)
                {
                    return null;
                }

                bool compact = hasBasicHeaders && i > 0;
                long entrySize;
                if (compact)
                {
                    entrySize = FsbSpecs.CompactSampleHeaderSize;
                }
                else
                {
                    fs.Seek(entryOffset, SeekOrigin.Begin);
                    entrySize = version == '1' ? FsbSpecs.Fsb1SampleHeaderSize : reader.ReadUInt16();
                    if (entrySize < 0x40 || entryOffset + entrySize > tableEnd)
                    {
                        return null;
                    }
                }

                if (entryOffset + entrySize > tableEnd)
                {
                    return null;
                }

                if (compact)
                {
                    // Only the two length fields are stored; name, rate, channels, mode and loop are inherited.
                    if (i == wantedIndex)
                    {
                        return new LegacySampleFields
                        {
                            EntryOffset = entryOffset,
                            LengthSamplesOffset = 0x00,
                            LoopStartOffset = -1,
                            LoopEndOffset = -1,
                            ModeOffset = -1,
                            Compact = true
                        };
                    }

                    fs.Seek(entryOffset + 0x04, SeekOrigin.Begin);
                    uint compactCompressed = reader.ReadUInt32();
                    if (!basicDuplicate)
                    {
                        dataCursor += compactCompressed;
                        if (alignSampleDataTo32)
                        {
                            long compactRemainder = (dataCursor - baseOffset) % 0x20;
                            if (compactRemainder != 0)
                            {
                                dataCursor += 0x20 - compactRemainder;
                            }
                        }
                    }

                    entryOffset += entrySize;
                    continue;
                }

                // FSB1 lays the fields out without the leading size field, so its mode offset shifts by 4 bytes and
                // its loop start/end offsets by 16 bytes.
                int lengthSamplesOffset = 0x20;
                int loopStartOffset = version == '1' ? 0x38 : 0x28;
                int loopEndOffset = version == '1' ? 0x3C : 0x2C;
                int modeOffset = version == '1' ? 0x34 : 0x30;

                fs.Seek(entryOffset + 0x24, SeekOrigin.Begin);
                uint compressed = reader.ReadUInt32();
                fs.Seek(entryOffset + modeOffset, SeekOrigin.Begin);
                uint sampleMode = reader.ReadUInt32();

                // The index identifies the entry unambiguously: a duplicate sample shares the previous sample's
                // data offset, so matching on the offset alone would return the earlier entry instead.
                if (i == wantedIndex)
                {
                    return new LegacySampleFields
                    {
                        EntryOffset = entryOffset,
                        LengthSamplesOffset = lengthSamplesOffset,
                        LoopStartOffset = loopStartOffset,
                        LoopEndOffset = loopEndOffset,
                        ModeOffset = modeOffset
                    };
                }

                // FSOUND_DUPLICATE samples store no data of their own, so the parser leaves the cursor in place.
                bool isDuplicate = i > 0 && (sampleMode & LegacyFlagDuplicate) != 0;
                if (!isDuplicate)
                {
                    dataCursor += compressed;
                    if (alignSampleDataTo32)
                    {
                        long alignedRemainder = (dataCursor - baseOffset) % 0x20;
                        if (alignedRemainder != 0)
                        {
                            dataCursor += 0x20 - alignedRemainder;
                        }
                    }
                }

                entryOffset += entrySize;
            }

            return null;
        }

        #endregion
    }
}
