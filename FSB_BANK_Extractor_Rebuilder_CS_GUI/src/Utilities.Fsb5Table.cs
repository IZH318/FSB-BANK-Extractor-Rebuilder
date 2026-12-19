/**
 * @file Utilities.Fsb5Table.cs
 * @brief Partial of the Utilities helper class: FSB5 sample-table reader.
 * @author (Github) IZH318 (https://github.com/IZH318)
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
 * The walk above and the metadata chunks it reads (channel count, sample rate, GC-ADPCM coefficients, ATRAC9
 * configuration) were checked against vgmstream's FSB5 reader (src/meta/fsb5.c) and the FSB5 chunk table. That is a
 * format and behaviour reference for an implementation written here, not copied source. vgmstream is distributed
 * under the ISC license; see LICENSES\VGMSTREAM_LICENSE.txt.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-15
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
        /// <summary>Codec identifier FSB5 uses for 8-bit PCM samples.</summary>
        public const int Fsb5CodecPcm8 = 1;

        /// <summary>Codec identifier FSB5 uses for 16-bit PCM samples.</summary>
        public const int Fsb5CodecPcm16 = 2;

        /// <summary>Codec identifier FSB5 uses for 24-bit PCM samples.</summary>
        public const int Fsb5CodecPcm24 = 3;

        /// <summary>Codec identifier FSB5 uses for 32-bit PCM samples.</summary>
        public const int Fsb5CodecPcm32 = 4;

        /// <summary>Codec identifier FSB5 uses for 32-bit floating point PCM samples.</summary>
        public const int Fsb5CodecPcmFloat = 5;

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

        /// <summary>Codec identifier FSB5 uses for FADPCM samples.</summary>
        public const int Fsb5CodecFadpcm = 16;

        /// <summary>Codec identifier FSB5 uses for Opus samples.</summary>
        public const int Fsb5CodecOpus = 17;

        #endregion
        #region Codec Labels
        /// <summary>
        /// Returns the display label of an FSB5 codec identifier.
        /// </summary>
        /// <param name="codec">The codec identifier from a container's main header.</param>
        /// <returns>The label shown in progress messages, log lines, sub-sound names and rebuild format labels.</returns>
        /// <remarks>
        /// This is the single canonical codec-label map for the whole application; the callers keep no copy of it.
        /// The label is display-only: it never selects a decoder, a target format or a rebuild path, so renaming a
        /// label cannot change how a payload is parsed or decoded. An identifier that has no known label falls back to
        /// <c>"codec {id}"</c> rather than to a real codec name, so an unknown bank can never be presented (or
        /// diagnosed) as XMA.
        /// </remarks>
        internal static string GetFsb5CodecLabel(int codec)
        {
            switch (codec)
            {
                case Fsb5CodecPcm8:
                    return "PCM8";
                case Fsb5CodecPcm16:
                    return "PCM16";
                case Fsb5CodecPcm24:
                    return "PCM24";
                case Fsb5CodecPcm32:
                    return "PCM32";
                case Fsb5CodecPcmFloat:
                    return "PCM Float";
                case Fsb5CodecGcadpcm:
                    return "GC-ADPCM";
                case Fsb5CodecImaAdpcm:
                    return "IMA ADPCM";
                case Fsb5CodecVag:
                    return "VAG";
                case Fsb5CodecXma:
                    return "XMA";
                case Fsb5CodecMpeg:
                    return "MPEG";
                case Fsb5CodecCelt:
                    return "CELT";
                case Fsb5CodecAt9:
                    return "ATRAC9";
                case Fsb5CodecVorbis:
                    return "Vorbis";
                case Fsb5CodecFadpcm:
                    return "FADPCM";
                case Fsb5CodecOpus:
                    return "Opus";
                default:
                    return "codec " + codec;
            }
        }

        #endregion
        #region Header & Codec Format Constants
        /// <summary>
        /// Offset of the flag word inside the FSB5 main header. Only the version-1 header (0x3C bytes) carries it.
        /// </summary>
        private const int Fsb5FlagWordOffset = 0x20;

        /// <summary>
        /// Main-header flag bit that marks a non-interleaved payload, where every channel's blocks are stored in one
        /// contiguous run. The GC-ADPCM and VAG codecs use it to choose their layout.
        /// </summary>
        private const uint Fsb5FlagNonInterleaved = 0x02;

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
            /// Codec identifier of the container (1 PCM8, 2 PCM16, 3 PCM24, 4 PCM32, 5 PCM float, 6 GC-ADPCM,
            /// 7 IMA ADPCM, 8 VAG, 10 XMA, 11 MPEG, 12 CELT, 13 AT9, 15 Vorbis, 16 FADPCM, 17 Opus).
            /// </summary>
            public int Codec;

            /// <summary>
            /// Whether the container stores each channel's blocks in one contiguous run instead of interleaving the
            /// channels (main-header flag 0x02). Read from the version-1 flag word at offset 0x20; <c>false</c> when
            /// the header carries none.
            /// </summary>
            public bool NonInterleaved;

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
            List<Fsb5SampleEntry> entries = ParseFsb5SampleTable(path, fsbOffset, out Exception storageFailure);
            if (storageFailure != null)
            {
                System.Diagnostics.Debug.WriteLine("ParseFsb5SampleTable: " + storageFailure.Message);
                Utilities.RecordDiagnostic(
                    $"ParseFsb5SampleTable: '{System.IO.Path.GetFileName(path)}': {storageFailure.Message}");
            }

            return entries;
        }

        /// <summary>
        /// Walks the FSB5 sample table and reports a storage failure separately from malformed data.
        /// </summary>
        /// <param name="path">Container path.</param>
        /// <param name="fsbOffset">Offset of the FSB chunk inside the file.</param>
        /// <param name="storageFailure">Receives a file-system/resource failure; <c>null</c> when the table was parsed or rejected as malformed.</param>
        /// <returns>The entries, or <c>null</c> when the container cannot be interpreted.</returns>
        internal static List<Fsb5SampleEntry> ParseFsb5SampleTable(string path, long fsbOffset, out Exception storageFailure)
        {
            storageFailure = null;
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

                    // The version-1 header carries a flag word at 0x20 whose bit 0x02 marks a non-interleaved payload,
                    // where each channel's blocks are stored in one contiguous run. The word is read only when the
                    // version-1 header is large enough to contain it and the file actually holds it; otherwise the
                    // flag stays clear and the parse continues unchanged.
                    bool nonInterleaved = false;
                    if (version == 1 && headerSize >= Fsb5FlagWordOffset + 4
                        && fsbOffset + Fsb5FlagWordOffset + 4 <= stream.Length)
                    {
                        stream.Seek(fsbOffset + Fsb5FlagWordOffset, SeekOrigin.Begin);
                        nonInterleaved = (reader.ReadUInt32() & Fsb5FlagNonInterleaved) != 0;
                    }

                    long tableStart = fsbOffset + headerSize;
                    long tableEnd = tableStart + sampleHeadersSize;
                    long nameStart = tableEnd;
                    long dataStart = nameStart + nameTableSize;

                    if (sampleHeadersSize > 64u * 1024 * 1024 || nameTableSize > 64u * 1024 * 1024)
                    {
                        return null;
                    }
                    if (tableStart < 0 || dataStart < 0 || dataStart > stream.Length)
                    {
                        return null;
                    }

                    // Some archives do not store the final 32-byte alignment padding of the data section,
                    // so the declared data size can be a few bytes longer than the file. Clamp only a short
                    // tail; a larger shortfall still means the payload itself is truncated and must be rejected.
                    long availableDataBytes = stream.Length - dataStart;
                    if ((long)dataSize > availableDataBytes)
                    {
                        long missingBytes = (long)dataSize - availableDataBytes;
                        if (missingBytes > Fsb5DataTailPaddingSlack)
                        {
                            System.Diagnostics.Debug.WriteLine(
                                $"ParseFsb5SampleTable: FSB5 data section declares {dataSize} bytes but only {availableDataBytes} are present; rejecting the {missingBytes}-byte shortfall.");
                            return null;
                        }

                        System.Diagnostics.Debug.WriteLine(
                            $"ParseFsb5SampleTable: FSB5 data section declares {dataSize} bytes but only {availableDataBytes} are present; treating {missingBytes} bytes as missing tail padding.");
                        dataSize = (uint)availableDataBytes;
                    }

                    byte[] table = ReadBytesAt(stream, tableStart, (int)sampleHeadersSize);
                    byte[] nameTable = nameTableSize > 0 ? ReadBytesAt(stream, nameStart, (int)nameTableSize) : null;
                    if (table == null)
                    {
                        return null;
                    }

                    // Every entry occupies at least its 8-byte mode word, so the declared header table cannot
                    // describe more entries than it has room for. Pre-sizing the lists from the declared count let a
                    // tiny file that declares 0x100000 samples reserve tens of megabytes before the geometry walk
                    // rejected it; the lists still grow to whatever the walk actually produces.
                    int initialCapacity = Math.Min(numSamples, (int)Math.Min(sampleHeadersSize / 8u, 0x100000u));
                    var entries = new List<Fsb5SampleEntry>(initialCapacity);
                    var entryDataOffsets = new List<int>(initialCapacity);
                    int cursor = 0;

                    // Whether entries carry the extra 32-bit sample-count word is decided for the whole table before
                    // any entry is interpreted. Deciding it entry by entry from the next entry's low word misfired
                    // whenever that word looked like a count, and a single misfire shifted every later entry, so all
                    // of their data offsets, rates, channel counts and extra flags were read from the wrong bytes
                    // without any error. Both hypotheses are measured instead and the one whose walk lands on the end
                    // of the declared table is used; when neither does, the table is rejected.
                    bool separateSampleCount;
                    if (!TryDecideFsb5EntryGeometry(table, numSamples, out separateSampleCount))
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"ParseFsb5SampleTable: the {table.Length}-byte sample header table is not consistent with either FSB5 entry layout for {numSamples} samples; rejecting.");
                        return null;
                    }

                    // The name-table layout is a property of the whole table, so it is decided once here instead of
                    // re-verifying every offset entry inside each ResolveFsb5Name call.
                    Fsb5NameLayout nameLayout = DecideFsb5NameLayout(nameTable, numSamples);

                    for (int i = 0; i < numSamples; i++)
                    {
                        if (cursor + 8 > table.Length)
                        {
                            return null;
                        }

                        ulong mode = BitConverter.ToUInt64(table, cursor);
                        uint sampleCount = (uint)((mode >> 34) & 0x3FFFFFFF);
                        int entryBase = 8;

                        if (separateSampleCount)
                        {
                            // The separate word was validated for every entry when the geometry was decided, so it is
                            // read here without repeating the plausibility test.
                            sampleCount = BitConverter.ToUInt32(table, cursor + 8) >> 2;
                            entryBase = 12;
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

                                int payloadSize = (int)((word >> 1) & 0x00FFFFFF);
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
                                            // state bytes the decoder does not need. The block is bounded by this flag's own
                                            // payload, not by the table: the bytes after it belong to the next flag or to the
                                            // next entry, and reading them as coefficients produced quiet corruption instead
                                            // of an error. A payload that cannot hold whole blocks leaves the sample without
                                            // coefficients, which the GC-ADPCM decoder reports instead of decoding a
                                            // zero-filled predictor.
                                            int payloadEnd = cursor + payloadSize;
                                            int coefficientChannels = payloadSize / DspCoefficientBlockSize;
                                            if (coefficientChannels >= 1 && coefficientChannels * DspCoefficientBlockSize == payloadSize
                                                && payloadEnd <= table.Length)
                                            {
                                                var coefficients = new short[coefficientChannels * 16];
                                                for (int channel = 0; channel < coefficientChannels; channel++)
                                                {
                                                    int blockStart = cursor + channel * DspCoefficientBlockSize;
                                                    for (int k = 0; k < 16; k++)
                                                    {
                                                        coefficients[channel * 16 + k] =
                                                            (short)((table[blockStart + k * 2] << 8) | table[blockStart + k * 2 + 1]);
                                                    }
                                                }

                                                dspCoefficients = coefficients;
                                            }
                                            else
                                            {
                                                System.Diagnostics.Debug.WriteLine(
                                                    $"ParseFsb5SampleTable: sample {i} carries a {payloadSize}-byte GC-ADPCM coefficient block, which is not a whole number of {DspCoefficientBlockSize}-byte channel blocks; the sample keeps no coefficients.");
                                            }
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
                            NonInterleaved = nonInterleaved,
                            At9ConfigData = at9Config,
                            At9ConfigSize = at9Size,
                            DspCoefficients = dspCoefficients,
                            Name = ResolveFsb5Name(nameTable, i, nameLayout)
                        });
                    }

                    // Bits 7.. of the mode word hold the data offset in 32-byte units, relative to the data section
                    // start. Every offset is validated before any window is derived from it: the previous code clamped
                    // an out-of-range or non-monotonic offset to the section end, which produced a zero-length window
                    // that the parser then silently skipped. Such a table cannot describe its own audio, so it is
                    // rejected instead of being turned into missing sub-sounds.
                    long dataSectionStart = (long)headerSize + sampleHeadersSize + nameTableSize;
                    long dataSectionEnd = dataSectionStart + dataSize;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        long start = dataSectionStart + (long)entryDataOffsets[i] * 32L;
                        long end = i + 1 < entries.Count
                            ? dataSectionStart + (long)entryDataOffsets[i + 1] * 32L
                            : dataSectionEnd;

                        // vgmstream rejects a table whose offsets decrease, and so does every consumer of these
                        // windows: a decreasing pair makes one entry's window span the previous sample's audio. An
                        // offset that leaves the declared data section cannot be bounded from this table at all.
                        if (start < dataSectionStart || start > dataSectionEnd)
                        {
                            System.Diagnostics.Debug.WriteLine(
                                $"ParseFsb5SampleTable: sample {i} has a data offset outside the declared data section ({start} not in [{dataSectionStart}, {dataSectionEnd}]); rejecting.");
                            return null;
                        }

                        if (i + 1 < entries.Count && entryDataOffsets[i + 1] < entryDataOffsets[i])
                        {
                            System.Diagnostics.Debug.WriteLine(
                                $"ParseFsb5SampleTable: the data offsets are not monotonic at sample {i} ({entryDataOffsets[i]} then {entryDataOffsets[i + 1]}); rejecting.");
                            return null;
                        }

                        if (end <= start)
                        {
                            // Monotonic, in-range offsets that still bound an empty window describe a genuinely
                            // empty sub-sound (a duplicate of the previous sample or a zero-byte tail), so the entry
                            // keeps its zero length; nothing was fabricated from a clamped offset.
                            System.Diagnostics.Debug.WriteLine(
                                $"ParseFsb5SampleTable: sample {i} declares an empty data window at {start}; the sample carries no payload.");
                        }

                        Fsb5SampleEntry entry = entries[i];
                        entry.DataOffset = (uint)start;
                        entry.DataLength = (uint)Math.Max(0L, end - start);
                        entries[i] = entry;
                    }

                    return entries;
                }
            }
            catch (Exception ex) when (Utilities.IsStorageFailureException(ex))
            {
                storageFailure = ex;
                return null;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("ParseFsb5SampleTable: " + ex.Message);
                return null;
            }
        }

        #endregion
        #region Table Geometry Probing
        /// <summary>
        /// Decides once per table whether the sample entries carry the extra 32-bit sample-count word.
        /// </summary>
        /// <param name="table">The sample header table bytes.</param>
        /// <param name="numSamples">The number of entries the header declares.</param>
        /// <param name="separateSampleCount">
        /// <c>true</c> when every entry is a 12-byte form (mode word, separate count, optional flags); <c>false</c> for
        /// the standard 8-byte form.
        /// </param>
        /// <returns><c>false</c> when neither layout can describe the declared table.</returns>
        /// <remarks>
        /// The standard layout is assumed unless the table cannot be walked that way, or every one of its mode words
        /// carries a zero count, which is exactly the form the separate-count variant exists for. The variant is
        /// adopted only when every entry of it is structurally valid and the walk lands on the declared table end,
        /// so a single next-entry word that merely looks like a count can no longer shift the rest of the table.
        /// </remarks>
        private static bool TryDecideFsb5EntryGeometry(byte[] table, int numSamples, out bool separateSampleCount)
        {
            separateSampleCount = false;

            bool standardDescribes = TryMeasureFsb5Table(table, numSamples, false, out _, out bool standardCountsAllZero);
            if (standardDescribes && !standardCountsAllZero)
            {
                return true;
            }

            if (TryMeasureFsb5Table(table, numSamples, true, out int variantEnd, out _)
                && table.Length - variantEnd <= Fsb5TablePaddingSlack)
            {
                separateSampleCount = true;
                return true;
            }

            return standardDescribes;
        }

        /// <summary>
        /// Walks a sample header table with one entry layout and reports where the walk ends.
        /// </summary>
        /// <param name="table">The sample header table bytes.</param>
        /// <param name="numSamples">The number of entries to walk.</param>
        /// <param name="withSeparateCount">Whether every entry carries the extra 32-bit sample-count word.</param>
        /// <param name="end">Receives the offset just past the last entry.</param>
        /// <param name="countsAllZero">Receives whether every mode word carried a zero sample count.</param>
        /// <returns><c>true</c> when the whole table could be walked without leaving its bounds.</returns>
        /// <remarks>
        /// The variant layout additionally requires each entry to look the way that form is written: the mode word
        /// carries no count of its own and the separate word holds a plausible, 2-bit-aligned count.
        /// </remarks>
        private static bool TryMeasureFsb5Table(byte[] table, int numSamples, bool withSeparateCount, out int end,
            out bool countsAllZero)
        {
            end = 0;
            countsAllZero = true;
            int cursor = 0;

            for (int i = 0; i < numSamples; i++)
            {
                if (cursor + 8 > table.Length)
                {
                    return false;
                }

                ulong mode = BitConverter.ToUInt64(table, cursor);
                uint sampleCount = (uint)((mode >> 34) & 0x3FFFFFFF);
                if (sampleCount != 0)
                {
                    countsAllZero = false;
                }

                cursor += 8;

                if (withSeparateCount)
                {
                    // The form exists because the count bits of the mode word are left zero, so a non-zero count
                    // there contradicts it outright.
                    if (sampleCount != 0 || cursor + 4 > table.Length)
                    {
                        return false;
                    }

                    uint separate = BitConverter.ToUInt32(table, cursor);
                    uint candidate = separate >> 2;
                    if ((separate & 0x03) != 0 || candidate == 0 || candidate > 0x3FFFFFF)
                    {
                        return false;
                    }

                    cursor += 4;
                }

                if ((mode & 0x01) != 0)
                {
                    uint flagWord;
                    do
                    {
                        if (cursor + 4 > table.Length)
                        {
                            return false;
                        }

                        flagWord = BitConverter.ToUInt32(table, cursor);
                        cursor += 4;

                        int payloadSize = (int)((flagWord >> 1) & 0x00FFFFFF);
                        if (cursor + payloadSize > table.Length)
                        {
                            return false;
                        }

                        cursor += payloadSize;
                    }
                    while ((flagWord & 0x01) != 0);
                }
            }

            end = cursor;
            return true;
        }

        #endregion
        #region Table Padding Slack Constants
        /// <summary>
        /// Bytes a sample header table may carry past its last entry (32-byte alignment padding).
        /// </summary>
        private const int Fsb5TablePaddingSlack = 32;

        /// <summary>
        /// Bytes the declared FSB5 data section may extend past the file and still be treated as missing
        /// trailing alignment padding rather than a truncated sample payload.
        /// </summary>
        private const int Fsb5DataTailPaddingSlack = 32;

        #endregion
        #region Name Table Layout & Resolution
        /// <summary>
        /// Bytes per name in the fixed-stride name table layout.
        /// </summary>
        private const int Fsb5FixedNameStride = 0x20;

        /// <summary>
        /// Layout of an FSB5 name table, decided from the table as a whole.
        /// </summary>
        private enum Fsb5NameLayout
        {
            /// <summary>The table matches neither layout, so no name can be read from it.</summary>
            None,

            /// <summary>One 32-bit relative offset per sample, followed by the NUL-terminated names.</summary>
            OffsetTable,

            /// <summary>One fixed 0x20-byte name slot per sample, without an offset table.</summary>
            FixedStride
        }

        /// <summary>
        /// Decides once per container how the name table is laid out.
        /// </summary>
        /// <param name="nameTable">The name table bytes, or <c>null</c>.</param>
        /// <param name="numSamples">The number of samples the container declares.</param>
        /// <returns>The layout the whole table follows.</returns>
        /// <remarks>
        /// The offset-table layout is tested first and the fixed-stride layout only when it fails, so a table that
        /// satisfies both is read exactly as before; a table that satisfies neither yields no names at all.
        /// </remarks>
        private static Fsb5NameLayout DecideFsb5NameLayout(byte[] nameTable, int numSamples)
        {
            if (nameTable == null || nameTable.Length == 0)
            {
                return Fsb5NameLayout.None;
            }

            if (HasOffsetTableNameLayout(nameTable, numSamples))
            {
                return Fsb5NameLayout.OffsetTable;
            }

            return HasFixedStrideNameLayout(nameTable, numSamples) ? Fsb5NameLayout.FixedStride : Fsb5NameLayout.None;
        }

        /// <summary>
        /// Resolves one sample's name from the FSB5 name table using the layout already decided for the container.
        /// </summary>
        /// <param name="nameTable">The name table bytes, or <c>null</c>.</param>
        /// <param name="index">The sample index.</param>
        /// <param name="layout">The layout <see cref="DecideFsb5NameLayout"/> decided for this table.</param>
        /// <returns>The name stored for the sample, or an empty string when the layout holds no name for it.</returns>
        /// <remarks>
        /// A guessed layout yields near-random text: the previous fallback of <c>index * 0x20</c> byte offsets was
        /// applied to real offset tables too, so it named samples after whatever bytes happened to sit there. An empty
        /// name is preferred over a wrong one, and the caller already substitutes a codec-based name for it.
        /// </remarks>
        private static string ResolveFsb5Name(byte[] nameTable, int index, Fsb5NameLayout layout)
        {
            if (nameTable == null || nameTable.Length == 0 || layout == Fsb5NameLayout.None)
            {
                return string.Empty;
            }

            int nameOffset = -1;
            if (layout == Fsb5NameLayout.OffsetTable)
            {
                uint relative = BitConverter.ToUInt32(nameTable, 4 * index);
                if (relative < nameTable.Length)
                {
                    nameOffset = (int)relative;
                }
            }
            else
            {
                // The synthetic CELT fixture (and a few hand-built banks) store fixed 0x20-byte names without the
                // usual offset table. The layout is only used when the whole table is exactly that size.
                nameOffset = index * Fsb5FixedNameStride;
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

        /// <summary>
        /// Verifies that the name table starts with one 32-bit relative offset per sample, in ascending order.
        /// </summary>
        /// <param name="nameTable">The name table bytes.</param>
        /// <param name="numSamples">The number of samples the container declares.</param>
        /// <returns><c>true</c> when the offset-table layout is structurally consistent.</returns>
        private static bool HasOffsetTableNameLayout(byte[] nameTable, int numSamples)
        {
            if (numSamples <= 0 || nameTable.Length < 4L * numSamples)
            {
                return false;
            }

            uint previous = 0;
            for (int i = 0; i < numSamples; i++)
            {
                uint relative = BitConverter.ToUInt32(nameTable, 4 * i);
                if (relative >= nameTable.Length || (i > 0 && relative < previous))
                {
                    return false;
                }

                previous = relative;
            }

            return true;
        }

        /// <summary>
        /// Verifies that the name table is exactly the fixed-stride layout: one 0x20-byte slot per sample.
        /// </summary>
        /// <param name="nameTable">The name table bytes.</param>
        /// <param name="numSamples">The number of samples the container declares.</param>
        /// <returns><c>true</c> when the table holds exactly one slot per sample.</returns>
        private static bool HasFixedStrideNameLayout(byte[] nameTable, int numSamples)
        {
            return numSamples > 0 && (long)numSamples * Fsb5FixedNameStride == nameTable.Length;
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
