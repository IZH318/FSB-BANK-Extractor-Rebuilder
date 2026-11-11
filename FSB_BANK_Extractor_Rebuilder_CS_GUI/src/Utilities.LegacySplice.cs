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
 *  - Last Update: 2026-11-12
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
        /// a 0x20 boundary, so the running data-offset walk must align after each sample.
        /// </summary>
        private const uint LegacyGlobalFlagMpegPadded4 = 0x00000040;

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
            reason = null;
            if (string.IsNullOrEmpty(path) || newPayload == null || newPayload.Length == 0)
            {
                reason = "인수나 대체 페이로드가 비어 있습니다.";
                return false;
            }

            if (newPayload.Length > info.DataLength)
            {
                reason = string.Format("대체 페이로드가 원본보다 큽니다 ({0} > {1} bytes).", newPayload.Length, info.DataLength);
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
                    if (!ReadLegacyTableHeader(fs, reader, baseOffset, out version, out numSamples, out sampleHeadersSize, out alignSampleDataTo32))
                    {
                        reason = "레거시 FSB 헤더를 읽지 못했습니다.";
                        return false;
                    }

                    long tableStart = baseOffset + GetLegacyHeaderSize(version);
                    long tableEnd = tableStart + sampleHeadersSize;
                    if (tableStart <= baseOffset || tableEnd > fs.Length)
                    {
                        reason = "컨테이너 경계를 벗어났습니다.";
                        return false;
                    }

                    LegacySampleFields? located = LocateSample(fs, reader, version, baseOffset, tableStart, tableEnd, numSamples, alignSampleDataTo32, baseOffset + info.DataOffset);
                    if (located == null)
                    {
                        reason = "해당 서브사운드의 샘플 헤더를 찾지 못했습니다.";
                        return false;
                    }

                    LegacySampleFields target = located.Value;

                    // Payload first, then the untouched remainder of the original window is cleared.
                    fs.Seek(baseOffset + info.DataOffset, SeekOrigin.Begin);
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

                    fs.Seek(target.EntryOffset + target.LoopStartOffset, SeekOrigin.Begin);
                    writer.Write(loopStart);
                    writer.Write(loopEnd);

                    fs.Seek(target.EntryOffset + target.ModeOffset, SeekOrigin.Begin);
                    uint mode = reader.ReadUInt32();
                    if (loopEnd > loopStart)
                    {
                        mode |= LEGACY_MODE_LOOP_NORMAL;
                        mode &= ~LEGACY_MODE_LOOP_OFF;
                    }
                    else
                    {
                        mode &= ~LEGACY_MODE_LOOP_NORMAL;
                        mode |= LEGACY_MODE_LOOP_OFF;
                    }

                    fs.Seek(target.EntryOffset + target.ModeOffset, SeekOrigin.Begin);
                    writer.Write(mode);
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
        /// <param name="version">Receives the version character.</param>
        /// <param name="numSamples">Receives the declared sample count.</param>
        /// <param name="sampleHeadersSize">Receives the sample header table size.</param>
        /// <param name="alignSampleDataTo32">Receives whether sample blocks are padded up to a 0x20 boundary.</param>
        /// <returns><c>true</c> when the header could be read.</returns>
        private static bool ReadLegacyTableHeader(FileStream fs, BinaryReader reader, long baseOffset, out char version,
            out int numSamples, out int sampleHeadersSize, out bool alignSampleDataTo32)
        {
            version = '0';
            numSamples = 0;
            sampleHeadersSize = 0;
            alignSampleDataTo32 = false;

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
            // data block up to a 0x20 boundary, which the data-offset walk below must reproduce.
            if (parsed == '3' || parsed == '4')
            {
                fs.Seek(baseOffset + 0x14, SeekOrigin.Begin);
                alignSampleDataTo32 = (reader.ReadUInt32() & LegacyGlobalFlagMpegPadded4) != 0;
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
        /// Walks the sample header table and returns the entry whose payload starts at the requested data offset.
        /// </summary>
        /// <param name="fs">Open container stream.</param>
        /// <param name="reader">Reader over the same stream.</param>
        /// <param name="version">Container version character.</param>
        /// <param name="tableStart">Offset of the first sample header.</param>
        /// <param name="tableEnd">Offset just past the sample header table.</param>
        /// <param name="numSamples">Declared sample count.</param>
        /// <param name="alignSampleDataTo32">Whether each sample's data block is padded up to a 0x20 boundary.</param>
        /// <param name="wantedDataOffset">Payload offset relative to the container start.</param>
        /// <returns>The matching entry's field layout, or <c>null</c>.</returns>
        private static LegacySampleFields? LocateSample(FileStream fs, BinaryReader reader, char version, long baseOffset,
            long tableStart, long tableEnd, int numSamples, bool alignSampleDataTo32, long wantedDataOffset)
        {
            long entryOffset = tableStart;
            long dataCursor = tableEnd;

            for (int i = 0; i < numSamples; i++)
            {
                if (entryOffset + 0x40 > tableEnd)
                {
                    return null;
                }

                fs.Seek(entryOffset, SeekOrigin.Begin);
                long entrySize = version == '1' ? FsbSpecs.Fsb1SampleHeaderSize : reader.ReadUInt16();
                if (entrySize < 0x40 || entryOffset + entrySize > tableEnd)
                {
                    return null;
                }

                // FSB1 lays the fields out without the leading size field, so its mode offset shifts by 4 bytes and
                // its loop start/end offsets by 16 bytes.
                int lengthSamplesOffset = 0x20;
                int loopStartOffset = version == '1' ? 0x38 : 0x28;
                int loopEndOffset = version == '1' ? 0x3C : 0x2C;
                int modeOffset = version == '1' ? 0x34 : 0x30;

                fs.Seek(entryOffset + lengthSamplesOffset, SeekOrigin.Begin);
                reader.ReadUInt32();
                fs.Seek(entryOffset + 0x24, SeekOrigin.Begin);
                uint compressed = reader.ReadUInt32();

                if ((long)wantedDataOffset == dataCursor)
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

                dataCursor += compressed;
                if (alignSampleDataTo32)
                {
                    long alignedRemainder = (dataCursor - baseOffset) % 0x20;
                    if (alignedRemainder != 0)
                    {
                        dataCursor += 0x20 - alignedRemainder;
                    }
                }

                entryOffset += entrySize;
            }

            return null;
        }

        #endregion
    }
}
