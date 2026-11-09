/**
 * @file Utilities.Fsb5Table.cs
 * @brief Partial of the Utilities helper class: FSB5 sample-table reader.
 *
 * @details
 * One part of the partial <c>Utilities</c> class. FMOD cannot open FSB5 banks whose samples use a codec its build
 * lacks (CELT), so those banks are enumerated here instead: the sample table is walked to recover each sample's data
 * window, sample count, rate, channel count and the container codec, following the public FSB5 layout.
 *
 * A sample entry is an 8-byte mode word, a 32-bit sample count, and an optional chain of flag words. Bits 0..6 of the
 * mode word carry the flags (bit 0 = chain present, bits 1..4 = rate index, bits 5..6 = channels - 1) and the rest is
 * the data offset in 32-byte units.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-09
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region FSB5 Sample Table

        #region Codec Identifier Constants
        /// <summary>
        /// Codec identifier FSB5 uses for CELT samples.
        /// </summary>
        public const int Fsb5CodecCelt = 12;

        #endregion
        #region Header & Codec Format Constants
        /// <summary>
        /// Sample rates indexed by the rate field of an FSB5 sample header.
        /// </summary>
        private static readonly int[] Fsb5SampleRates =
        {
            4000, 8000, 11000, 12000, 16000, 22050, 24000, 32000, 44100, 48000, 96000, 44100, 44100, 44100, 44100, 44100
        };

        #endregion
        #region Sample Entry Structure
        /// <summary>
        /// One sub-sound of an FSB5 container.
        /// </summary>
        public struct Fsb5SampleEntry
        {
            /// <summary>
            /// Sub-sound index inside the container.
            /// </summary>
            public int Index;

            /// <summary>
            /// Offset of the sample data relative to the FSB chunk.
            /// </summary>
            public uint DataOffset;

            /// <summary>
            /// Length of the sample data in bytes.
            /// </summary>
            public uint DataLength;

            /// <summary>
            /// Sample frames declared by the header.
            /// </summary>
            public int SampleCount;

            /// <summary>
            /// Sample rate in hertz.
            /// </summary>
            public int Frequency;

            /// <summary>
            /// Channel count.
            /// </summary>
            public int Channels;

            /// <summary>
            /// Codec identifier of the container (12 = CELT).
            /// </summary>
            public int Codec;

            /// <summary>
            /// Name stored in the container's name table, or an empty string.
            /// </summary>
            public string Name;
        }

        #endregion
        #region Header Codec Reading
        /// <summary>
        /// Reads the FSB5 main header and returns its codec identifier.
        /// </summary>
        /// <param name="path">Container path.</param>
        /// <param name="fsbOffset">Offset of the FSB chunk inside the file.</param>
        /// <returns>The codec identifier, or -1 when the header cannot be read.</returns>
        public static int ReadFsb5Codec(string path, long fsbOffset)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new BinaryReader(stream))
                {
                    stream.Seek(fsbOffset, SeekOrigin.Begin);
                    if (reader.ReadUInt32() != 0x35425346) // "FSB5" little-endian
                    {
                        return -1;
                    }

                    reader.ReadUInt32(); // version
                    reader.ReadInt32();  // numSamples
                    reader.ReadUInt32(); // sampleHeadersSize
                    reader.ReadUInt32(); // nameTableSize
                    reader.ReadUInt32(); // dataSize
                    return (int)reader.ReadUInt32();
                }
            }
            catch (Exception)
            {
                return -1;
            }
        }

        #endregion
        #region Sample Table Parsing
        /// <summary>
        /// Walks the FSB5 sample table and returns every sub-sound.
        /// </summary>
        /// <param name="path">Container path.</param>
        /// <param name="fsbOffset">Offset of the FSB chunk inside the file.</param>
        /// <returns>The entries, or <c>null</c> when the container cannot be interpreted.</returns>
        public static List<Fsb5SampleEntry> ParseFsb5SampleTable(string path, long fsbOffset)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new BinaryReader(stream))
                {
                    stream.Seek(fsbOffset, SeekOrigin.Begin);
                    if (reader.ReadUInt32() != 0x35425346) // "FSB5"
                    {
                        return null;
                    }

                    uint version = reader.ReadUInt32();
                    int numSamples = reader.ReadInt32();
                    uint sampleHeadersSize = reader.ReadUInt32();
                    uint nameTableSize = reader.ReadUInt32();
                    uint dataSize = reader.ReadUInt32();
                    int codec = (int)reader.ReadUInt32();

                    if (numSamples <= 0 || sampleHeadersSize == 0 || numSamples > 0x100000)
                    {
                        return null;
                    }

                    int headerSize = version == 1 ? FsbSpecs.HeaderSize_FSB5_V1 : FsbSpecs.HeaderSize_FSB5_V0;
                    long tableStart = fsbOffset + headerSize;
                    long tableEnd = tableStart + sampleHeadersSize;
                    long nameStart = tableEnd;
                    long dataStart = tableEnd + nameTableSize;

                    if (dataStart + dataSize > stream.Length)
                    {
                        return null;
                    }

                    var entries = new List<Fsb5SampleEntry>(numSamples);
                    int entryUnit = numSamples > 0 ? (int)(sampleHeadersSize / (uint)numSamples) : 0;
                    long cursor = tableStart;

                    for (int i = 0; i < numSamples; i++)
                    {
                        // FSBank can write two sample-entry widths: 8-byte entries pack the flags/offset in the low
                        // dword and the sample count in the high dword, while wider banks use a 64-bit mode field
                        // followed by a separate sample count.
                        bool compactEntry = entryUnit > 0 && entryUnit < 12;
                        int entryBytes = compactEntry ? 8 : 12;
                        if (cursor + entryBytes > tableEnd)
                        {
                            return null;
                        }

                        stream.Seek(cursor, SeekOrigin.Begin);
                        ulong mode;
                        uint sampleCountField;
                        uint dataOffsetUnits;
                        if (compactEntry)
                        {
                            uint low = reader.ReadUInt32();
                            uint high = reader.ReadUInt32();
                            cursor += 8;
                            mode = low;
                            sampleCountField = high;
                            dataOffsetUnits = (low >> 7) & 0x01FFFFFF;
                        }
                        else
                        {
                            mode = reader.ReadUInt64();
                            sampleCountField = reader.ReadUInt32();
                            cursor += 12;
                            dataOffsetUnits = (uint)((mode >> 7) & 0x1FFFFFFF);
                        }

                        uint flags = (uint)(mode & 0x7F);
                        int channels = (int)((flags >> 5) & 0x03) + 1;
                        int rateIndex = (int)((flags >> 1) & 0x0F);
                        int frequency = Fsb5SampleRates[rateIndex];

                        // Optional flag chain: each word carries a 23-bit payload size (bits 1..23), an 8-bit type
                        // byte and a continue bit.
                        if ((flags & 0x01) != 0)
                        {
                            uint word;
                            do
                            {
                                if (cursor + 4 > tableEnd)
                                {
                                    return null;
                                }

                                stream.Seek(cursor, SeekOrigin.Begin);
                                word = reader.ReadUInt32();
                                cursor += 4;

                                int payloadSize = (int)((word & 0x00FFFFFF) >> 1);
                                int payloadType = (int)(word >> 24);
                                long payloadStart = cursor;

                                if (payloadType == 0x02 && payloadSize >= 1)
                                {
                                    stream.Seek(payloadStart, SeekOrigin.Begin);
                                    channels = reader.ReadByte();
                                }
                                else if (payloadType == 0x04 && payloadSize >= 4)
                                {
                                    stream.Seek(payloadStart, SeekOrigin.Begin);
                                    frequency = reader.ReadInt32();
                                }

                                cursor += payloadSize;
                                if (cursor > tableEnd)
                                {
                                    return null;
                                }
                            }
                            while ((word & 0x01) != 0);
                        }

                        // Bits 7.. hold the data offset in 32-byte units (computed with the entry width above).
                        string name = string.Empty;
                        long nameOffset = nameStart + (long)i * 0x20;
                        if (nameOffset + 0x20 <= stream.Length)
                        {
                            stream.Seek(nameOffset, SeekOrigin.Begin);
                            byte[] rawName = reader.ReadBytes(0x20);
                            int end = Array.IndexOf(rawName, (byte)0);
                            name = Encoding.ASCII.GetString(rawName, 0, end < 0 ? rawName.Length : end);
                        }

                        entries.Add(new Fsb5SampleEntry
                        {
                            Index = i,
                            DataOffset = (uint)(headerSize + sampleHeadersSize + nameTableSize) + dataOffsetUnits * 32,
                            SampleCount = (int)(sampleCountField >> 2),
                            Frequency = frequency,
                            Channels = channels,
                            Codec = codec,
                            Name = name
                        });
                    }

                    // The next entry's offset bounds this entry's data; the last one ends with the data section.
                    for (int i = 0; i < entries.Count; i++)
                    {
                        Fsb5SampleEntry entry = entries[i];
                        uint end = i + 1 < entries.Count
                            ? entries[i + 1].DataOffset
                            : (uint)(headerSize + sampleHeadersSize + nameTableSize + dataSize);
                        entry.DataLength = end > entry.DataOffset ? end - entry.DataOffset : 0;
                        entries[i] = entry;
                    }

                    return entries;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("ParseFsb5SampleTable: " + ex.Message);
                return null;
            }
        }

        #endregion
        #endregion
    }
}
