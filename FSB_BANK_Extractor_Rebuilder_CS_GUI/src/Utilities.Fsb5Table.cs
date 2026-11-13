/**
 * @file Utilities.Fsb5Table.cs
 * @brief Partial of the Utilities helper class: FSB5 sample-table reader.
 *
 * @details
 * One part of the partial <c>Utilities</c> class. FMOD cannot open FSB5 banks whose samples use a codec its build
 * lacks (CELT, ATRAC9, XMA), so those banks are enumerated here instead: the sample table is walked to recover each
 * sample's data window, sample count, rate, channel count, container codec and the codec-specific extra data.
 *
 * A sample entry starts with an 8-byte mode word and may add a 32-bit sample-count word (the form FMOD's tools emit
 * for some version-1 banks) followed by an optional chain of flag words, each carrying a 7-bit payload type, a
 * 24-bit payload size and a 1-bit continuation flag. Bits 0..6 of the mode word carry the flags (bit 0 = chain present,
 * bits 1..4 = rate index, bits 5..6 = channel-count index: 0 = 1, 1 = 2, 2 = 6, 3 = 8 channels), bits 7..33 hold the
 * data offset in 32-byte units and bits 34..63 hold the sample count.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-13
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
        /// <summary>Codec identifier FSB5 uses for GameCube ADPCM samples.</summary>
        public const int Fsb5CodecGcadpcm = 6;

        /// <summary>Codec identifier FSB5 uses for IMA ADPCM samples.</summary>
        public const int Fsb5CodecImaAdpcm = 7;

        /// <summary>Codec identifier FSB5 uses for VAG samples.</summary>
        public const int Fsb5CodecVag = 8;

        /// <summary>Codec identifier FSB5 uses for XMA samples.</summary>
        public const int Fsb5CodecXma = 10;

        /// <summary>Codec identifier FSB5 uses for MPEG samples.</summary>
        public const int Fsb5CodecMpeg = 11;

        /// <summary>Codec identifier FSB5 uses for CELT samples.</summary>
        public const int Fsb5CodecCelt = 12;

        /// <summary>Codec identifier FSB5 uses for ATRAC9 samples.</summary>
        public const int Fsb5CodecAt9 = 13;

        /// <summary>Codec identifier FSB5 uses for Vorbis samples.</summary>
        public const int Fsb5CodecVorbis = 15;

        /// <summary>Codec identifier FSB5 uses for Opus samples.</summary>
        public const int Fsb5CodecOpus = 17;

        #endregion
        #region Header & Codec Format Constants
        /// <summary>
        /// Bytes FSB5 stores per channel for a GC-ADPCM coefficient block: 16 coefficients plus 14 state bytes.
        /// </summary>
        private const int DspCoefficientBlockSize = 0x2E;

        /// <summary>
        /// Sample rates indexed by the rate field of an FSB5 sample header.
        /// </summary>
        private static readonly int[] Fsb5SampleRates =
        {
            4000, 8000, 11000, 11025, 16000, 22050, 24000, 32000, 44100, 48000, 96000, 44100, 44100, 44100, 44100, 44100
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
            /// Codec identifier of the container (6 GC-ADPCM, 7 IMA, 8 VAG, 10 XMA, 11 MPEG, 12 CELT, 13 AT9, 15 Vorbis, 17 Opus).
            /// </summary>
            public int Codec;

            /// <summary>
            /// ATRAC9 configuration word (big-endian value from the type-9 extra flag), or 0.
            /// </summary>
            public uint At9ConfigData;

            /// <summary>
            /// Size in bytes of the AT9 extra-data block, or 0.
            /// </summary>
            public int At9ConfigSize;

            /// <summary>
            /// GC-ADPCM DSP coefficient table (16 per channel, channel-major), or <c>null</c>.
            /// </summary>
            public short[] DspCoefficients;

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

                    int headerSize = FsbSpecs.GetFsb5HeaderSize(version);
                    long tableStart = fsbOffset + headerSize;
                    long tableEnd = tableStart + sampleHeadersSize;
                    long nameStart = tableEnd;
                    long dataStart = nameStart + nameTableSize;

                    if (sampleHeadersSize > 64u * 1024 * 1024 || nameTableSize > 64u * 1024 * 1024)
                    {
                        return null;
                    }
                    if (tableStart < 0 || dataStart + dataSize > stream.Length)
                    {
                        return null;
                    }

                    byte[] table = ReadBytesAt(stream, tableStart, (int)sampleHeadersSize);
                    byte[] nameTable = nameTableSize > 0 ? ReadBytesAt(stream, nameStart, (int)nameTableSize) : null;
                    if (table == null)
                    {
                        return null;
                    }

                    var entries = new List<Fsb5SampleEntry>(numSamples);
                    var entryDataOffsets = new List<int>(numSamples);
                    int cursor = 0;

                    for (int i = 0; i < numSamples; i++)
                    {
                        if (cursor + 8 > table.Length)
                        {
                            return null;
                        }

                        ulong mode = BitConverter.ToUInt64(table, cursor);
                        uint sampleCount = (uint)((mode >> 34) & 0x3FFFFFFF);
                        int entryBase = 8;

                        // Some FSB5 version-1 banks (including FMOD's CELT output) append a separate 32-bit
                        // sample count and leave the count bits of the mode word zero. Detect that form only when the
                        // following word is plausibly a sample count and no extra-flag chain is present: with the chain
                        // bit set that word is a flag word, and reading it as a count shifted every later entry.
                        //
                        // The heuristic can still misfire when the next entry's mode word happens to look like a count.
                        // Tightening it further needs real container samples to verify against, because the same word is
                        // either "a count" or "the next entry's low half" depending on the writer.
                        if (sampleCount == 0 && (mode & 0x01) == 0 && cursor + 12 <= table.Length)
                        {
                            uint separate = BitConverter.ToUInt32(table, cursor + 8);
                            uint candidate = separate >> 2;
                            if ((separate & 0x03) == 0 && candidate >= 16 && candidate <= 0x3FFFFFF)
                            {
                                sampleCount = candidate;
                                entryBase = 12;
                            }
                        }

                        uint flags = (uint)(mode & 0x7F);
                        int rateIndex = (int)((flags >> 1) & 0x0F);
                        int frequency = rateIndex < Fsb5SampleRates.Length ? Fsb5SampleRates[rateIndex] : 0;
                        int channels = ((int)(flags >> 5) & 0x03) switch
                        {
                            0 => 1,
                            1 => 2,
                            2 => 6,
                            _ => 8
                        };
                        int dataOffsetUnits = (int)((mode >> 7) & 0x07FFFFFF);
                        entryDataOffsets.Add(dataOffsetUnits);

                        cursor += entryBase;

                        uint at9Config = 0;
                        int at9Size = 0;
                        short[] dspCoefficients = null;

                        if ((flags & 0x01) != 0)
                        {
                            uint word;
                            do
                            {
                                if (cursor + 4 > table.Length)
                                {
                                    return null;
                                }

                                word = BitConverter.ToUInt32(table, cursor);
                                cursor += 4;

                                int payloadSize = (int)((word & 0x00FFFFFF) >> 1);
                                int payloadType = (int)((word >> 25) & 0x7F);
                                if (payloadSize < 0 || cursor + payloadSize > table.Length)
                                {
                                    return null;
                                }

                                switch (payloadType)
                                {
                                    case 0x01: // channels
                                        if (payloadSize >= 1)
                                        {
                                            channels = table[cursor];
                                        }
                                        break;
                                    case 0x02: // sample rate
                                        if (payloadSize >= 4)
                                        {
                                            frequency = BitConverter.ToInt32(table, cursor);
                                        }
                                        break;
                                    case 0x07: // GC-ADPCM DSP coefficients: 0x2E bytes per channel
                                        {
                                            // Each channel block holds 16 big-endian signed coefficients followed by 14
                                            // state bytes the decoder does not need.
                                            int coefficientChannels = Math.Max(1, payloadSize / DspCoefficientBlockSize);
                                            var coefficients = new short[coefficientChannels * 16];
                                            for (int channel = 0; channel < coefficientChannels; channel++)
                                            {
                                                int blockStart = cursor + channel * DspCoefficientBlockSize;
                                                if (blockStart + 32 > table.Length)
                                                {
                                                    break;
                                                }

                                                for (int k = 0; k < 16; k++)
                                                {
                                                    coefficients[channel * 16 + k] =
                                                        (short)((table[blockStart + k * 2] << 8) | table[blockStart + k * 2 + 1]);
                                                }
                                            }

                                            dspCoefficients = coefficients;
                                        }
                                        break;
                                    case 0x09: // ATRAC9 configuration
                                        if (payloadSize >= 4)
                                        {
                                            // Newer banks prepend a 32-bit frame size; the configuration
                                            // itself always starts with the 0xFE sync byte.
                                            int configOffset = table[cursor] != 0xFE && payloadSize >= 8 ? 4 : 0;
                                            at9Config = ReadUInt32BigEndian(table, cursor + configOffset);
                                            at9Size = payloadSize;
                                        }
                                        break;
                                }

                                cursor += payloadSize;
                            }
                            while ((word & 0x01) != 0);
                        }

                        entries.Add(new Fsb5SampleEntry
                        {
                            Index = i,
                            DataOffset = 0,
                            DataLength = 0,
                            SampleCount = (int)sampleCount,
                            Frequency = frequency,
                            Channels = channels,
                            Codec = codec,
                            At9ConfigData = at9Config,
                            At9ConfigSize = at9Size,
                            DspCoefficients = dspCoefficients,
                            Name = ResolveFsb5Name(nameTable, i)
                        });
                    }

                    // Bits 7.. of the mode word hold the data offset; convert every entry once the table has
                    // been walked so the next entry's offset can bound the current one. The 27-bit field times 32
                    // bytes already reaches 0xFFFFFFE0, and adding the data-section start passes 32 bits, so the
                    // arithmetic is done in long and each window is clamped to the declared data section instead
                    // of wrapping around.
                    long dataSectionStart = (long)headerSize + sampleHeadersSize + nameTableSize;
                    long dataSectionEnd = dataSectionStart + dataSize;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        Fsb5SampleEntry entry = entries[i];
                        long start = Math.Min(dataSectionStart + (long)entryDataOffsets[i] * 32L, dataSectionEnd);
                        long end = i + 1 < entries.Count
                            ? Math.Min(dataSectionStart + (long)entryDataOffsets[i + 1] * 32L, dataSectionEnd)
                            : dataSectionEnd;

                        entry.DataOffset = (uint)start;
                        entry.DataLength = end > start ? (uint)(end - start) : 0;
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
        #region Name Table Layout & Resolution
        /// <summary>
        /// Resolves one sample's name from the FSB5 name table.
        /// </summary>
        private static string ResolveFsb5Name(byte[] nameTable, int index)
        {
            if (nameTable == null || nameTable.Length == 0)
            {
                return string.Empty;
            }

            int nameOffset = -1;
            if (nameTable.Length >= 4 * (index + 1))
            {
                uint relative = BitConverter.ToUInt32(nameTable, 4 * index);
                if (relative < nameTable.Length)
                {
                    nameOffset = (int)relative;
                }
            }

            // The synthetic CELT fixture (and a few hand-built banks) store fixed 0x20-byte names without
            // the usual offset table, so fall back to that layout when the offset is not usable.
            if (nameOffset < 0 && (index + 1) * 0x20 <= nameTable.Length)
            {
                nameOffset = index * 0x20;
            }

            if (nameOffset < 0 || nameOffset >= nameTable.Length)
            {
                return string.Empty;
            }

            int end = Array.IndexOf(nameTable, (byte)0, nameOffset);
            if (end < 0)
            {
                end = nameTable.Length;
            }

            return DecodeFsbText(nameTable, nameOffset, end - nameOffset);
        }

        #endregion
        #region Stream & Endianness Helpers
        /// <summary>
        /// Reads an exact byte range from a stream.
        /// </summary>
        private static byte[] ReadBytesAt(Stream stream, long offset, int length)
        {
            byte[] buffer = new byte[length];
            stream.Seek(offset, SeekOrigin.Begin);
            int read = 0;
            while (read < length)
            {
                int chunk = stream.Read(buffer, read, length - read);
                if (chunk <= 0)
                {
                    return null;
                }

                read += chunk;
            }

            return buffer;
        }

        /// <summary>
        /// Reads a big-endian 32-bit value from a byte array.
        /// </summary>
        private static uint ReadUInt32BigEndian(byte[] data, int offset)
        {
            return ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16)
                | ((uint)data[offset + 2] << 8) | data[offset + 3];
        }

        #endregion
        #endregion
    }
}
