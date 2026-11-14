/**
 * @file Utilities.FsbCrypt.cs
 * @brief Partial of the Utilities helper class: decryption of password-protected FSB containers.
 *
 * @details
 * One part of the partial <c>Utilities</c> class. Some FSB files are obfuscated with a keyword: each byte is passed
 * through a fixed bit permutation and combined with the password repeated over the file, which hides even the
 * signature, so the container has to be de-obfuscated before the header can be parsed. The two algorithms match the
 * ones fsbext implements (Luigi Auriemma, GPL-2.0-or-later). Algorithm 0 applies the permutation after the XOR,
 * algorithm 1 before it.
 *
 * The scheme is obfuscation, not encryption: there is no IV or key schedule, only decryption is exposed here, and the
 * key length is the period of the keystream. The transform is not its own inverse once a key is set: while both the
 * byte permutation and keystream XOR are involutions, they do not commute, so a second pass with a non-empty key does
 * not restore the input. A known plaintext therefore reveals keystream bytes, which is exactly what the key-recovery
 * search in this file relies on.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-14
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public static partial class Utilities
    {
        #region Encrypted FSB Decryption

        #region FSB Signature Constant
        /// <summary>
        /// Length of the FSB signature the decryption is validated against.
        /// </summary>
        private const int FSB_SIGNATURE_SIZE = 4;

        #endregion
        #region Decrypted Copy Cache, Cleanup & Session State
        private static readonly object DecryptedCacheLock = new object();
        private static readonly Dictionary<string, string> DecryptedFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static bool _decryptedCleanupRegistered;

        /// <summary>
        /// Password used for encrypted containers during this session, or <c>null</c> when none was supplied yet.
        /// </summary>
        public static string FsbPassword { get; set; }

        #endregion
        #region Byte Permutation & Keystream Transform
        /// <summary>
        /// Applies the FSB byte permutation used by both encryption algorithms.
        /// </summary>
        /// <param name="value">The byte to permute.</param>
        /// <returns>The permuted byte.</returns>
        private static byte PermuteFsbByte(byte value)
        {
            int t = value;
            int high = (((((t & 64) | (t >> 2)) >> 2) | (t & 32)) >> 2) | (t & 16);
            high >>= 1;
            int low = (((((t & 2) | (t << 2)) << 2) | (t & 4)) << 2) | (t & 8);
            low <<= 1;
            return (byte)((high | low) & 0xFF);
        }

        /// <summary>Lookup table for the byte permutation, built once instead of per byte.</summary>
        private static readonly byte[] FsbBytePermutation = BuildPermutationTable();

        /// <summary>Key used when no password is supplied.</summary>
        private static readonly byte[] EmptyPasswordKey = new byte[1];

        /// <summary>
        /// Code page the keyword is converted with before it is used as the key bytes.
        /// </summary>
        /// <remarks>
        /// FMOD password-protects a bank with the raw bytes of the keyword, and the Windows tooling that wrote those
        /// banks used the Western ANSI code page (Windows-1252) for them, which is also what fsbext reads back from
        /// its command line. The conversion is pinned to that code page instead of the machine default: the same
        /// keyword then produces the same key bytes on every machine, while pure ASCII keywords - where Windows-1252,
        /// UTF-8 and every other ASCII-compatible code page agree - stay byte for byte what they were.
        /// </remarks>
        private static readonly Encoding FsbKeyEncoding = Encoding.GetEncoding(1252);

        /// <summary>
        /// Builds the 256 entry permutation table.
        /// </summary>
        /// <returns>The table.</returns>
        private static byte[] BuildPermutationTable()
        {
            var table = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                table[i] = PermuteFsbByte((byte)i);
            }

            return table;
        }

        /// <summary>
        /// Applies the FSB transform, in place, to the payload of a container that has to be decrypted.
        /// </summary>
        /// <param name="data">Buffer to transform.</param>
        /// <param name="offset">Offset of the first byte to transform.</param>
        /// <param name="count">Number of bytes to transform.</param>
        /// <param name="password">Password; an empty password still applies the permutation.</param>
        /// <param name="algorithm">0 = permute after XOR, 1 = permute before XOR.</param>
        /// <param name="keyPosition">Running position inside the password, carried across buffers.</param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// <paramref name="offset"/> or <paramref name="count"/> is negative, the range they describe does not lie
        /// inside <paramref name="data"/>, or <paramref name="keyPosition"/> is negative.
        /// </exception>
        /// <remarks>
        /// There is no matching encryption helper: this is the decryption direction only, and it is not its own
        /// inverse once a key is set. While both the byte permutation and keystream XOR are involutions, they do not
        /// commute, so running this twice does not restore the input.
        /// </remarks>
        public static void CryptFsbBuffer(byte[] data, int offset, int count, string password, int algorithm, ref int keyPosition)
        {
            if (data == null)
            {
                return;
            }

            if (offset < 0 || offset > data.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(offset), offset,
                    $"The offset has to lie between 0 and the buffer length ({data.Length}).");
            }

            if (count < 0 || count > data.Length - offset)
            {
                throw new ArgumentOutOfRangeException(nameof(count), count,
                    $"The count has to describe a range inside the buffer ({data.Length - offset} bytes available).");
            }

            if (count == 0)
            {
                return;
            }

            // The password is used as raw key bytes, so it must be encoded exactly as the bank was written. The
            // conversion is pinned to the Western ANSI code page the FMOD tooling used; the machine default made a
            // correct password fail on a machine with another code page. Pure ASCII keywords are unaffected.
            byte[] key = string.IsNullOrEmpty(password) ? EmptyPasswordKey : FsbKeyEncoding.GetBytes(password);
            byte[] table = FsbBytePermutation;
            int keyLength = key.Length;
            int position = keyPosition % keyLength;

            // The permutation is a fixed byte map, so it is looked up instead of recomputed: this loop runs once per
            // byte of every container, which makes it the hot path of the whole program.
            if (algorithm == 0)
            {
                for (int i = 0; i < count; i++)
                {
                    int index = offset + i;
                    data[index] = table[data[index] ^ key[position]];
                    if (++position == keyLength)
                    {
                        position = 0;
                    }
                }
            }
            else
            {
                for (int i = 0; i < count; i++)
                {
                    int index = offset + i;
                    data[index] = (byte)(table[data[index]] ^ key[position]);
                    if (++position == keyLength)
                    {
                        position = 0;
                    }
                }
            }

            keyPosition = position;
        }

        #endregion
        #region Algorithm Auto-Detection
        /// <summary>
        /// Reports which encryption algorithm a container uses, by testing its leading header bytes.
        /// </summary>
        /// <param name="data">Container contents.</param>
        /// <param name="password">Password to test.</param>
        /// <returns>0 or 1, or -1 when neither algorithm produces a plausible header.</returns>
        private static int ChooseAlgorithm(byte[] data, string password)
        {
            int length = Math.Min(data.Length, 0x40);
            if (length < 0x1C)
            {
                return -1;
            }

            var head = new byte[length];
            for (int algorithm = 0; algorithm < 2; algorithm++)
            {
                Array.Copy(data, head, length);
                int position = 0;
                CryptFsbBuffer(head, 0, length, password, algorithm, ref position);
                if (LooksLikeFsbContainer(head, 0, false))
                {
                    return algorithm;
                }
            }

            return -1;
        }

        #endregion
        #region FSB Signature & Container Shape Validation
        /// <summary>
        /// Reports whether the buffer starts with an FSB signature.
        /// </summary>
        /// <param name="data">Buffer to inspect.</param>
        /// <param name="offset">Offset of the candidate signature.</param>
        /// <returns><c>true</c> for "FSB" followed by a digit.</returns>
        private static bool HasFsbSignature(byte[] data, int offset)
        {
            if (data == null || data.Length < offset + FSB_SIGNATURE_SIZE)
            {
                return false;
            }

            return data[offset] == (byte)'F'
                && data[offset + 1] == (byte)'S'
                && data[offset + 2] == (byte)'B'
                && data[offset + 3] >= (byte)'0'
                && data[offset + 3] <= (byte)'9';
        }

        /// <summary>Largest sample-header or name table size this validation accepts.</summary>
        private const int MaxFsbHeaderTableSize = 64 * 1024 * 1024;

        /// <summary>Highest FSB5 header sub-version this validation accepts.</summary>
        private const int MaxFsb5HeaderVersion = 1;

        /// <summary>FSB1 main header size: signature, sample count, data size, unused field.</summary>
        private const int Fsb1HeaderSize = 16;

        /// <summary>FSB1 sample entry size; the table has no per-entry size field.</summary>
        private const int Fsb1SampleHeaderSize = 64;

        /// <summary>Hard ceiling for the FSB1 sample count accepted from a decrypted header.</summary>
        private const int MaxFsb1SampleCount = 1 << 20;

        /// <summary>FSB1 per-sample flag (FSOUND_DUPLICATE): reuse the previous entry's data block.</summary>
        private const uint Fsb1DuplicateFlag = 0x00008000;

        /// <summary>
        /// Sample count above which the byte-buffer scanner validates only the header. The offset scan runs per
        /// byte of a decrypted bank, so walking a 64 MB table for every candidate would make crafted input
        /// quadratic; the full file check (<see cref="IsConsistentFsb1"/>) validates the table afterwards.
        /// </summary>
        private const int MaxFsb1ScanSamples = 1 << 12;

        /// <summary>
        /// Reports whether the buffer at the offset holds a plausible FSB container rather than just the four
        /// signature bytes.
        /// </summary>
        /// <remarks>
        /// The signature alone is far too weak a test: because the keystream repeats with the key length, any key
        /// sharing its first four bytes decrypts into "FSB" + a digit, and the rest of the pipeline then treats the
        /// garbage as a real container. The header fields are therefore checked for self-consistency.
        /// </remarks>
        /// <param name="data">Buffer to inspect.</param>
        /// <param name="offset">Offset of the candidate signature.</param>
        /// <returns><c>true</c> when the header fields are self-consistent.</returns>
        private static bool LooksLikeFsbContainer(byte[] data, int offset)
        {
            return LooksLikeFsbContainer(data, offset, true);
        }

        /// <summary>
        /// Reports whether the buffer at the offset holds a plausible FSB container rather than just the four
        /// signature bytes.
        /// </summary>
        /// <param name="data">Buffer to inspect.</param>
        /// <param name="offset">Offset of the candidate signature.</param>
        /// <param name="requireWholeContainer">Whether the buffer must also hold everything the header declares.</param>
        /// <returns><c>true</c> when the header fields are consistent.</returns>
        private static bool LooksLikeFsbContainer(byte[] data, int offset, bool requireWholeContainer)
        {
            return LooksLikeFsbContainer(data, offset, requireWholeContainer, data == null ? 0 : data.Length);
        }

        /// <summary>
        /// Reports whether the buffer at the offset holds a plausible FSB container rather than just the four
        /// signature bytes.
        /// </summary>
        /// <param name="data">Buffer to inspect.</param>
        /// <param name="offset">Offset of the candidate signature.</param>
        /// <param name="requireWholeContainer">Whether the buffer must also hold everything the header declares.</param>
        /// <param name="containerEnd">
        /// End of the container inside <paramref name="data"/>; the whole-container test is bounded by it instead of by
        /// the buffer length, because the same buffer may go on with other signatures or trailing data.
        /// </param>
        /// <returns><c>true</c> when the header fields are consistent.</returns>
        private static bool LooksLikeFsbContainer(byte[] data, int offset, bool requireWholeContainer, long containerEnd)
        {
            if (!HasFsbSignature(data, offset))
            {
                return false;
            }

            int version = data[offset + 3] - '0';
            if (version < 1 || version > 5)
            {
                return false;
            }

            if (version == 5)
            {
                // FSB5 main header: header version, sample count, sample header size, name table size, data size, codec.
                // Only the fields read below are required here; the base header size depends on the sub-version and is
                // applied once that field has been read.
                if (data.Length < offset + 0x1C)
                {
                    return false;
                }

                int headerVersion = BitConverter.ToInt32(data, offset + 0x04);
                int numSamples = BitConverter.ToInt32(data, offset + 0x08);
                int sampleHeadersSize = BitConverter.ToInt32(data, offset + 0x0C);
                int nameTableSize = BitConverter.ToInt32(data, offset + 0x10);
                int dataSize = BitConverter.ToInt32(data, offset + 0x14);
                int codec = BitConverter.ToInt32(data, offset + 0x18);
                if (headerVersion < 0 || headerVersion > MaxFsb5HeaderVersion
                    || numSamples < 1 || numSamples > 0x100000
                    || sampleHeadersSize < 0 || sampleHeadersSize > MaxFsbHeaderTableSize
                    || nameTableSize < 0 || nameTableSize > MaxFsbHeaderTableSize
                    || dataSize <= 0
                    || codec < 0 || codec > Fsb5CodecOpus)
                {
                    return false;
                }

                // The base header is not one size: a version 0 container carries four more bytes than a version 1
                // one, and the parser splits the two the same way.
                int baseHeaderSize = FsbSpecs.GetFsb5HeaderSize((uint)headerVersion);
                if (requireWholeContainer && data.Length < offset + baseHeaderSize)
                {
                    return false;
                }

                long dataStart = (long)offset + baseHeaderSize + sampleHeadersSize + nameTableSize;
                return !requireWholeContainer || dataStart <= containerEnd;
            }

            // Legacy FSB1..FSB4: sample count at 0x04 and, from FSB2, the sample header table size at 0x08.
            if (data.Length < offset + 0x08)
            {
                return false;
            }

            int legacySamples = BitConverter.ToInt32(data, offset + 0x04);
            if (legacySamples < 1 || legacySamples > 0x100000)
            {
                return false;
            }

            if (version == 1)
            {
                // FSB1 has no sample header size field: the table is always 64 bytes per sample. The data size is
                // at 0x08; a non-positive value is already a strong sign that the key produced a garbage header.
                if (data.Length < offset + Fsb1HeaderSize)
                {
                    return false;
                }

                int fsb1DataSize = BitConverter.ToInt32(data, offset + 0x08);
                if (fsb1DataSize <= 0)
                {
                    return false;
                }

                long tableOffset = (long)offset + Fsb1HeaderSize;
                long tableBytes = (long)legacySamples * Fsb1SampleHeaderSize;
                long tableEnd = tableOffset + tableBytes;

                if (containerEnd >= tableEnd)
                {
                    if (requireWholeContainer && legacySamples > MaxFsb1ScanSamples)
                    {
                        return true;
                    }

                    if (!ValidateFsb1SampleTable(data, (int)tableOffset, legacySamples, fsb1DataSize))
                    {
                        return false;
                    }
                }
                else if (requireWholeContainer)
                {
                    return false;
                }

                return true;
            }

            if (data.Length < offset + (requireWholeContainer ? 0x18 : 0x0C))
            {
                return false;
            }

            int legacyHeaders = BitConverter.ToInt32(data, offset + 0x08);
            return legacyHeaders >= 0x40 && legacyHeaders <= MaxFsbHeaderTableSize;
        }

        #endregion
        #region FSB1 Sample Table Validation
        /// <summary>
        /// Validates the fixed 64-byte entries of an FSB1 sample table.
        /// </summary>
        /// <param name="data">Buffer holding the table (the FSB1 header may precede it).</param>
        /// <param name="tableOffset">Offset of the first 64-byte entry.</param>
        /// <param name="samples">Number of entries the header declares.</param>
        /// <param name="dataSize">Data-block size the header declares.</param>
        /// <returns><c>true</c> when the table fields and the data-block sum are self-consistent.</returns>
        /// <remarks>
        /// FSB1 has no global mode word, so it has neither MPEG_PADDED4 alignment nor 8-byte compact entries. The
        /// non-duplicate compressed lengths must therefore add up to the declared data size (a small per-entry
        /// tolerance is allowed for third-party writers that pre-align blocks). This is the check that a wrong key
        /// cannot reproduce: it has to produce ~4·samples coherent 32-bit values, not just the first 8 header bytes.
        /// </remarks>
        private static bool ValidateFsb1SampleTable(byte[] data, int tableOffset, int samples, int dataSize)
        {
            if (samples < 1 || samples > MaxFsb1SampleCount || tableOffset < 0 || dataSize <= 0)
            {
                return false;
            }

            long tableBytes = (long)samples * Fsb1SampleHeaderSize;
            if (tableBytes > data.Length - tableOffset)
            {
                return false;
            }

            long compressedTotal = 0;
            if (!ValidateFsb1Entries(data, tableOffset, samples, 0, dataSize, ref compressedTotal))
            {
                return false;
            }

            return IsFsb1DataSizeConsistent(compressedTotal, dataSize);
        }

        /// <summary>
        /// Validates one contiguous run of FSB1 sample entries and accumulates their compressed data length.
        /// </summary>
        /// <param name="data">Buffer holding the entries.</param>
        /// <param name="tableOffset">Offset of the first entry in this run.</param>
        /// <param name="count">Number of entries in this run.</param>
        /// <param name="firstIndex">Index of the first entry within the whole table.</param>
        /// <param name="dataSize">Data-block size the header declares.</param>
        /// <param name="compressedTotal">Running non-duplicate compressed length.</param>
        /// <returns><c>true</c> when every entry in the run is plausible.</returns>
        private static bool ValidateFsb1Entries(byte[] data, int tableOffset, int count, int firstIndex,
            int dataSize, ref long compressedTotal)
        {
            if (count < 1 || tableOffset < 0 || (long)count * Fsb1SampleHeaderSize > data.Length - tableOffset)
            {
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                int entry = tableOffset + i * Fsb1SampleHeaderSize;
                uint lengthSamples = BitConverter.ToUInt32(data, entry + 0x20);
                uint lengthCompressed = BitConverter.ToUInt32(data, entry + 0x24);
                int frequency = BitConverter.ToInt32(data, entry + 0x28);
                ushort channels = BitConverter.ToUInt16(data, entry + 0x2E);
                ushort volume = BitConverter.ToUInt16(data, entry + 0x30);
                ushort pan = BitConverter.ToUInt16(data, entry + 0x32);
                uint mode = BitConverter.ToUInt32(data, entry + 0x34);
                uint loopStart = BitConverter.ToUInt32(data, entry + 0x38);
                uint loopEnd = BitConverter.ToUInt32(data, entry + 0x3C);

                // Bounds chosen to reject random table bytes without excluding any known FSB1 layout: 0 is a
                // legal "use the default" value for frequency and channels, and loopEnd may equal lengthSamples.
                // A non-looping writer may leave loopStart set while loopEnd is 0, so only compare when loopEnd
                // is present.
                if (lengthSamples > 0x40000000u
                    || lengthCompressed > (uint)dataSize
                    || frequency < 0 || frequency > 384000
                    || channels > 32
                    || volume > 255
                    || pan > 255
                    || (loopEnd != 0 && loopStart > loopEnd))
                {
                    return false;
                }

                // FSOUND_DUPLICATE reuses the previous entry's data and does not advance the data pointer, so its
                // compressed length must not be counted toward the block size.
                bool duplicate = firstIndex + i > 0 && (mode & Fsb1DuplicateFlag) != 0;
                if (!duplicate)
                {
                    compressedTotal += lengthCompressed;
                }
            }

            return true;
        }

        /// <summary>
        /// Reports whether the accumulated compressed lengths fit the declared FSB1 data block.
        /// </summary>
        private static bool IsFsb1DataSizeConsistent(long compressedTotal, int dataSize)
        {
            // FSB1 has no global mode word and therefore no per-entry padding: the non-duplicate compressed
            // lengths must cover the declared data block. A zero total with a positive data size is not a valid
            // table either, and allowing one trailing 0x20 block keeps room for an external writer's tail pad.
            if (compressedTotal <= 0 || compressedTotal > dataSize)
            {
                return false;
            }

            return dataSize - compressedTotal <= 0x20L;
        }

        /// <summary>
        /// Validates an FSB1 table directly from the file, one small run of entries at a time.
        /// </summary>
        private static bool ValidateFsb1StreamTable(FileStream stream, long tableOffset, int samples, int dataSize)
        {
            const int EntriesPerChunk = 64;
            byte[] buffer = new byte[EntriesPerChunk * Fsb1SampleHeaderSize];
            long compressedTotal = 0;

            for (int start = 0; start < samples; start += EntriesPerChunk)
            {
                int count = Math.Min(EntriesPerChunk, samples - start);
                int bytes = count * Fsb1SampleHeaderSize;
                stream.Seek(tableOffset + (long)start * Fsb1SampleHeaderSize, SeekOrigin.Begin);

                int read = 0;
                while (read < bytes)
                {
                    int chunk = stream.Read(buffer, read, bytes - read);
                    if (chunk <= 0)
                    {
                        return false;
                    }
                    read += chunk;
                }

                if (!ValidateFsb1Entries(buffer, 0, count, start, dataSize, ref compressedTotal))
                {
                    return false;
                }
            }

            return IsFsb1DataSizeConsistent(compressedTotal, dataSize);
        }

        #endregion
        #region Container Consistency Checks
        /// <summary>
        /// Reports whether an FSB1 decrypted copy is consistent beyond its main header.
        /// </summary>
        /// <param name="path">Decrypted copy.</param>
        /// <param name="offset">Offset of the FSB1 container inside the copy.</param>
        /// <returns><c>true</c> when the header, table and data block fit and the table is self-consistent.</returns>
        private static bool IsConsistentFsb1(string path, long offset)
        {
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (offset < 0 || offset + Fsb1HeaderSize > stream.Length)
                    {
                        return false;
                    }

                    byte[] header = new byte[Fsb1HeaderSize];
                    stream.Seek(offset, SeekOrigin.Begin);
                    if (stream.Read(header, 0, header.Length) != header.Length
                        || !HasFsbSignature(header, 0)
                        || header[3] != (byte)'1')
                    {
                        return false;
                    }

                    int samples = BitConverter.ToInt32(header, 0x04);
                    int dataSize = BitConverter.ToInt32(header, 0x08);
                    if (samples < 1 || samples > MaxFsb1SampleCount || dataSize <= 0)
                    {
                        return false;
                    }

                    long tableOffset = offset + Fsb1HeaderSize;
                    long tableBytes = (long)samples * Fsb1SampleHeaderSize;
                    if (tableOffset + tableBytes > stream.Length)
                    {
                        return false;
                    }

                    // The parser clamps a declared data block that is longer than the stored bytes, so the fit test
                    // only covers the table. The table walk verifies the declared size against the entry lengths.
                    return ValidateFsb1StreamTable(stream, tableOffset, samples, dataSize);
                }
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Reports whether a decrypted container is consistent beyond its main header.
        /// </summary>
        /// <param name="path">Decrypted copy.</param>
        /// <param name="offset">Offset of the container inside the copy.</param>
        /// <returns><c>true</c> when the sample table can be walked.</returns>
        /// <remarks>
        /// The keystream repeats with the key length, so a password longer than the real one still decodes the main
        /// header and only corrupts what follows it. Every version therefore validates its own sample table after
        /// the header: FSB1 walks fixed 64-byte entries, FSB2~4 use the legacy parser's geometry/sample walk, and
        /// FSB5 walks its sample table.
        /// </remarks>
        private static bool IsConsistentContainer(string path, long offset)
        {
            try
            {
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (offset < 0 || offset + FSB_SIGNATURE_SIZE > stream.Length)
                    {
                        return false;
                    }

                    stream.Seek(offset, SeekOrigin.Begin);
                    byte[] signature = new byte[FSB_SIGNATURE_SIZE];
                    if (stream.Read(signature, 0, FSB_SIGNATURE_SIZE) != FSB_SIGNATURE_SIZE)
                    {
                        return false;
                    }

                    char version = (char)signature[3];
                    if (version == '1')
                    {
                        return IsConsistentFsb1(path, offset);
                    }

                    if (version >= '2' && version <= '4')
                    {
                        return IsConsistentLegacyFsb(path, offset, version);
                    }

                    if (version != '5')
                    {
                        return false;
                    }
                }

                return ParseFsb5SampleTable(path, offset) != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Validates an FSB2/3/4 table by reusing the legacy parser's geometry, sample-header and data-window checks.
        /// </summary>
        /// <param name="path">Decrypted copy.</param>
        /// <param name="offset">Offset of the FSB container inside the copy.</param>
        /// <param name="version">Container version character ('2'..'4').</param>
        /// <returns><c>true</c> when the parser accepts every declared sample.</returns>
        /// <remarks>
        /// A full parse is used instead of a second hand-written table walker so the key check and normal extraction
        /// accept exactly the same layouts, including FSB3.0/3.1/4 headers and BASICHEADERS compact entries. It runs
        /// only after a candidate has already passed the fast header probe and full decryption.
        /// </remarks>
        private static bool IsConsistentLegacyFsb(string path, long offset, char version)
        {
            if (offset < 0 || offset > uint.MaxValue)
            {
                return false;
            }

            try
            {
                var root = new TreeNode(Path.GetFileName(path));
                bool parsed = AssetLoader.ParseLegacyFsb(path, (uint)offset, root, version, (message, percent) => { });
                return parsed && root.Nodes.Count > 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        #endregion
        #region FSB File Decrypt Entry Points (TryDecryptFsbFile)
        /// <summary>
        /// Decrypts an encrypted container into a temporary file so the normal parser can read it.
        /// </summary>
        /// <param name="sourcePath">Encrypted container path.</param>
        /// <param name="password">Password to try.</param>
        /// <param name="decryptedPath">Receives the decrypted copy path when the call succeeds.</param>
        /// <returns><c>true</c> when the file decrypted into a valid FSB container.</returns>
        /// <remarks>
        /// The algorithm the leading bytes point at is a hint rather than a decision: when the decrypted copy fails
        /// its structural check the other algorithm is tried before the keyword is rejected, because a header that
        /// does not survive the probe does not prove the keyword wrong. A copy is filed under a key made of the
        /// source path and a digest of the keyword, so the same container and keyword pair is answered from the cache
        /// while the copy still exists, and every other keyword decrypts the container again. Cached copies are
        /// removed by ResetEncryptedSession and by the process-exit hook for whatever is left.
        /// </remarks>
        public static bool TryDecryptFsbFile(string sourcePath, string password, out string decryptedPath)
        {
            return TryDecryptFsbFile(sourcePath, password, CancellationToken.None, out decryptedPath);
        }

        /// <summary>
        /// Decrypts an encrypted container into a temporary file so the normal parser can read it.
        /// </summary>
        /// <param name="sourcePath">Encrypted container path.</param>
        /// <param name="password">Password to try.</param>
        /// <param name="token">Cancellation token; cancelling abandons the attempt and removes its temporary copy.</param>
        /// <param name="decryptedPath">Receives the decrypted copy path when the call succeeds.</param>
        /// <returns><c>true</c> when the file decrypted into a valid FSB container.</returns>
        public static bool TryDecryptFsbFile(string sourcePath, string password, CancellationToken token, out string decryptedPath)
        {
            decryptedPath = null;
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath) || token.IsCancellationRequested)
            {
                return false;
            }

            // The cache is keyed by password as well: the same file decrypted with another password is a different
            // result, and reusing the first one would accept an invalid password. The password is hashed rather than
            // embedded: the key lived in a dictionary for the whole session, which kept every keyword in plain text
            // in memory next to the paths it unlocked.
            string cacheKey = BuildDecryptedCacheKey(sourcePath, password);

            // Only the lookup happens under the lock. The decryption below reads and transforms the whole container,
            // and keeping that inside the lock serialised every file of the process: a search over hundreds of banks
            // ran one container at a time while the other workers waited.
            lock (DecryptedCacheLock)
            {
                if (DecryptedFiles.TryGetValue(cacheKey, out decryptedPath) && File.Exists(decryptedPath))
                {
                    return true;
                }
            }

            // The leading bytes suggest which algorithm applies, so the happy path decrypts the container once. Only
            // the header is read for that decision; the body is streamed below.
            int chosen;
            try
            {
                chosen = ChooseAlgorithmFromFile(sourcePath, password);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: cannot read '{sourcePath}': {ex.Message}");
                return false;
            }

            string decryptedFile;

            if (chosen >= 0)
            {
                decryptedFile = TryDecryptWholeFile(sourcePath, password, chosen, token);

                // The probe reads the header only, so it can disagree with the real parser, and a keyword that is
                // right for a header the probe dislikes used to be rejected outright. The other algorithm is
                // therefore tried before giving up; this second pass only runs after a failure.
                if (decryptedFile == null && !token.IsCancellationRequested)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"TryDecryptFsbFile: algorithm {chosen} did not validate '{sourcePath}', trying {1 - chosen}.");
                    decryptedFile = TryDecryptWholeFile(sourcePath, password, 1 - chosen, token);
                }
            }
            else
            {
                // FMOD bank containers keep the FSB payload encrypted in place, so decrypting the whole file above
                // never produces a signature. Only the "SND " chunk data is transformed in that layout, and that
                // walk needs random access over the chunk table, so this path still reads the file whole.
                byte[] original;
                try
                {
                    original = ReadFileWithSizeLimit(sourcePath);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: cannot read '{sourcePath}': {ex.Message}");
                    return false;
                }

                if (original == null)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"TryDecryptFsbFile: '{sourcePath}' exceeds the in-memory decryption limit.");
                    return false;
                }

                byte[] bankPayload;
                int payloadStart;
                if (!TryDecryptBankPayload(original, password, token, out bankPayload, out payloadStart))
                {
                    return false;
                }

                string bankFile = WriteDecryptedCopy(bankPayload);
                if (bankFile == null)
                {
                    return false;
                }

                // The offset the payload was validated at is carried through, instead of searching the decrypted
                // audio for a signature again: the sample data can hold those four bytes by chance, and validating
                // such a coincidence would both accept the wrong keyword and misplace the container.
                if (!IsConsistentContainer(bankFile, payloadStart))
                {
                    TryDeleteFile(bankFile);
                    return false;
                }

                System.Diagnostics.Debug.WriteLine(
                    $"TryDecryptFsbFile: decrypted the bank payload of '{sourcePath}'.");
                decryptedFile = bankFile;
            }

            if (decryptedFile == null)
            {
                return false;
            }

            return PublishDecrypted(cacheKey, decryptedFile, out decryptedPath);
        }

        #endregion
        #region Whole-File Decryption Flow
        /// <summary>
        /// Decrypts a whole container with one algorithm into a temporary file and validates the copy.
        /// </summary>
        /// <param name="sourcePath">Encrypted container. Must not be null.</param>
        /// <param name="password">Password to apply.</param>
        /// <param name="algorithm">Algorithm to decrypt with.</param>
        /// <param name="token">Cancellation token for the copy loop.</param>
        /// <returns>The temporary path, or <c>null</c> when the copy is not a valid container.</returns>
        /// <remarks>
        /// The copy is deleted on every failing branch, so a rejected attempt never leaves plain-text audio behind.
        /// </remarks>
        private static string TryDecryptWholeFile(string sourcePath, string password, int algorithm, CancellationToken token)
        {
            // The container is decrypted chunk by chunk straight into the temporary file. Reading the whole
            // container into memory used to hold up to three copies of it (ciphertext, decrypted buffer, and the
            // re-read after writing) and failed with OutOfMemoryException on large banks under the 32-bit build,
            // which was then reported as a wrong keyword.
            string decryptedFile = CreateDecryptedTempPath();
            if (decryptedFile == null)
            {
                return null;
            }

            try
            {
                if (!DecryptFileToPath(sourcePath, password, algorithm, decryptedFile, token))
                {
                    TryDeleteFile(decryptedFile);
                    return null;
                }
            }
            catch (OutOfMemoryException ex)
            {
                // Log the out-of-memory failure separately; it still returns the same null/false result as a wrong keyword, so the caller cannot tell them apart here.
                System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: out of memory decrypting '{sourcePath}': {ex.Message}");
                TryDeleteFile(decryptedFile);
                return null;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: cannot decrypt '{sourcePath}': {ex.Message}");
                TryDeleteFile(decryptedFile);
                return null;
            }

            if (!LooksLikeFsbContainerAtFileStart(decryptedFile))
            {
                TryDeleteFile(decryptedFile);
                return null;
            }

            // The header alone is far too weak a test: the keystream repeats with the key length, so a key
            // that is longer than the real one still decodes the main header while corrupting everything
            // after it. Walking the sample table proves the header came out whole.
            if (!IsConsistentContainer(decryptedFile, 0))
            {
                TryDeleteFile(decryptedFile);
                return null;
            }

            System.Diagnostics.Debug.WriteLine(
                $"TryDecryptFsbFile: decrypted '{sourcePath}' with algorithm {algorithm}.");
            return decryptedFile;
        }

        #endregion
        #region In-Memory Decrypt Read Guard
        /// <summary>
        /// Upper bound for the in-memory decryption path, in bytes.
        /// </summary>
        /// <remarks>
        /// Only the FMOD bank layout reads the container whole (it walks a RIFF chunk table). The limit keeps a
        /// corrupt or unusually large bank from turning a decryption attempt into an OutOfMemoryException; the
        /// whole-file FSB path streams and is not affected.
        /// </remarks>
        private const long MaxInMemoryDecryptBytes = 512L * 1024 * 1024;

        /// <summary>
        /// Reads a file for the in-memory decryption path, refusing anything above the limit.
        /// </summary>
        /// <param name="path">File to read. Must not be null.</param>
        /// <returns>The contents, or <c>null</c> when the file is too large.</returns>
        private static byte[] ReadFileWithSizeLimit(string path)
        {
            var info = new FileInfo(path);
            if (info.Exists && info.Length > MaxInMemoryDecryptBytes)
            {
                return null;
            }

            return File.ReadAllBytes(path);
        }

        #endregion
        #region Algorithm Selection from File
        /// <summary>
        /// Picks the decryption algorithm by reading only the container's header.
        /// </summary>
        /// <param name="path">Encrypted container. Must not be null.</param>
        /// <param name="password">Password to test.</param>
        /// <returns>The algorithm index, or <c>-1</c> when the header does not identify one.</returns>
        private static int ChooseAlgorithmFromFile(string path, string password)
        {
            const int HeaderProbeSize = 0x40;
            byte[] head = new byte[HeaderProbeSize];
            int read;

            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                read = 0;
                int chunk;
                while (read < head.Length && (chunk = stream.Read(head, read, head.Length - read)) > 0)
                {
                    read += chunk;
                }
            }

            if (read < head.Length)
            {
                Array.Resize(ref head, read);
            }

            return ChooseAlgorithm(head, password);
        }

        #endregion
        #region Decrypted Temp Paths
        /// <summary>
        /// Creates the path of a decrypted temporary copy.
        /// </summary>
        /// <returns>The path, or <c>null</c> when the temp folder is unavailable.</returns>
        private static string CreateDecryptedTempPath()
        {
            try
            {
                return Path.Combine(Path.GetTempPath(), "fsbdec_" + Guid.NewGuid().ToString("N") + ".fsb");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: cannot form a temp path: {ex.Message}");
                return null;
            }
        }

        #endregion
        #region Decrypt To Destination Path
        /// <summary>
        /// Decrypts a container into <paramref name="destinationPath"/> in fixed-size chunks.
        /// </summary>
        /// <param name="sourcePath">Encrypted container. Must not be null.</param>
        /// <param name="password">Password to apply.</param>
        /// <param name="algorithm">Algorithm chosen for this container.</param>
        /// <param name="destinationPath">Where the plaintext is written.</param>
        /// <param name="token">Cancellation token; checked once per chunk.</param>
        /// <returns><c>true</c> when the whole container was written.</returns>
        /// <remarks>
        /// The running key position is carried across chunks, so the keystream stays aligned with the file exactly as
        /// it would be for a single-buffer decrypt. Peak memory is one chunk regardless of container size.
        /// </remarks>
        private static bool DecryptFileToPath(string sourcePath, string password, int algorithm, string destinationPath,
            CancellationToken token)
        {
            const int ChunkSize = 1024 * 1024;
            byte[] buffer = new byte[ChunkSize];
            int keyPosition = 0;

            using (FileStream source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FileStream destination = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (token.IsCancellationRequested)
                    {
                        return false;
                    }

                    CryptFsbBuffer(buffer, 0, read, password, algorithm, ref keyPosition);
                    destination.Write(buffer, 0, read);
                }

                destination.Flush(true);
            }

            return true;
        }

        #endregion
        #region File-Start Container Probe
        /// <summary>
        /// Reports whether a file starts with a plausible FSB container header.
        /// </summary>
        /// <param name="path">File to inspect. Must not be null.</param>
        /// <returns><c>true</c> when the header looks like an FSB container.</returns>
        private static bool LooksLikeFsbContainerAtFileStart(string path)
        {
            const int ProbeSize = 0x100;
            byte[] probe = new byte[ProbeSize];
            int read = 0;

            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                int chunk;
                while (read < probe.Length && (chunk = stream.Read(probe, read, probe.Length - read)) > 0)
                {
                    read += chunk;
                }
            }

            if (read == 0)
            {
                return false;
            }

            if (read < probe.Length)
            {
                Array.Resize(ref probe, read);
            }

            // The probe is only 0x100 bytes, not the whole container: asking for a whole-container guarantee here
            // rejected valid FSB1 files with 4+ samples (16 + 64*4 > 0x100) and large FSB5 name tables. The full
            // file is validated by IsConsistentContainer immediately after this check.
            return LooksLikeFsbContainer(probe, 0, false);
        }

        #endregion
        #region Decrypted Temp Copy Writer
        /// <summary>
        /// Writes a decrypted container to a temporary file.
        /// </summary>
        /// <param name="data">Decrypted container.</param>
        /// <returns>The temporary path, or <c>null</c> when it cannot be written.</returns>
        private static string WriteDecryptedCopy(byte[] data)
        {
            string path = Path.Combine(Path.GetTempPath(), "fsbdec_" + Guid.NewGuid().ToString("N") + ".fsb");
            try
            {
                File.WriteAllBytes(path, data);
                return path;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: cannot write '{path}': {ex.Message}");

                // A write that failed halfway leaves a partial file behind; it is never published, so drop it here.
                TryDeleteFile(path);
                return null;
            }
        }

        #endregion
        #region Cache Publishing
        /// <summary>
        /// Stores a decrypted copy in the session cache.
        /// </summary>
        /// <param name="cacheKey">Source path and password.</param>
        /// <param name="decryptedFile">Decrypted copy to publish.</param>
        /// <param name="decryptedPath">Receives the cached path.</param>
        /// <returns><c>true</c> when a copy is available.</returns>
        private static bool PublishDecrypted(string cacheKey, string decryptedFile, out string decryptedPath)
        {
            lock (DecryptedCacheLock)
            {
                string existing;
                if (DecryptedFiles.TryGetValue(cacheKey, out existing) && File.Exists(existing))
                {
                    // Another worker finished the same container first; the extra copy is dropped.
                    TryDeleteFile(decryptedFile);
                    decryptedPath = existing;
                    return true;
                }

                DecryptedFiles[cacheKey] = decryptedFile;
                RegisterDecryptedCleanup();
                decryptedPath = decryptedFile;
                return true;
            }
        }

        #endregion
        #region Bank Payload Decryption
        /// <summary>
        /// Decrypts the encrypted FSB payload of an FMOD bank container in place.
        /// </summary>
        /// <param name="original">Container contents.</param>
        /// <param name="password">Password to try.</param>
        /// <param name="token">Cancellation token; cancelling abandons the attempt.</param>
        /// <param name="decrypted">Receives the container with its payload decrypted.</param>
        /// <param name="dataStart">Receives the offset the decrypted payload was validated at.</param>
        /// <returns><c>true</c> when the payload decrypted into a valid FSB container.</returns>
        /// <remarks>
        /// The container header stays readable ("RIFF" / "FEV FMT "), and only the "SND " chunk data is encrypted,
        /// which is why the whole-file pass cannot succeed for this layout. Leading zero padding before the payload
        /// is skipped, and the region is re-encrypted from its own key position. The offset that was validated is
        /// reported back so the caller validates exactly this container instead of searching the result again.
        /// </remarks>
        private static bool TryDecryptBankPayload(byte[] original, string password, CancellationToken token,
            out byte[] decrypted, out int dataStart)
        {
            decrypted = null;
            dataStart = 0;
            if (original == null || original.Length < 20
                || original[0] != (byte)'R' || original[1] != (byte)'I'
                || original[2] != (byte)'F' || original[3] != (byte)'F')
            {
                return false;
            }

            int offset = 12;
            while (offset + 8 <= original.Length)
            {
                int size = BitConverter.ToInt32(original, offset + 4);
                if (size <= 0 || offset + 8 + size > original.Length)
                {
                    break;
                }

                if (original[offset] == (byte)'S' && original[offset + 1] == (byte)'N'
                    && original[offset + 2] == (byte)'D' && original[offset + 3] == (byte)' ')
                {
                    int payloadStart = offset + 8;
                    int payloadEnd = offset + 8 + size;
                    while (payloadStart < payloadEnd && original[payloadStart] == 0)
                    {
                        payloadStart++;
                    }

                    for (int algorithm = 0; algorithm < 2; algorithm++)
                    {
                        if (token.IsCancellationRequested)
                        {
                            return false;
                        }

                        byte[] candidate = (byte[])original.Clone();
                        int keyPosition = 0;
                        CryptFsbBuffer(candidate, payloadStart, payloadEnd - payloadStart, password, algorithm, ref keyPosition);

                        // The whole-container bound is the end of the chunk: the bank continues after it, and the
                        // declared container is only as long as the payload region, not as long as the file.
                        if (LooksLikeFsbContainer(candidate, payloadStart, true, payloadEnd))
                        {
                            decrypted = candidate;
                            dataStart = payloadStart;
                            return true;
                        }
                    }

                    return false;
                }

                offset += 8 + size + (size & 1);
            }

            return false;
        }

        #endregion
        #region Process-Exit Cleanup
        /// <summary>
        /// Registers the process-exit cleanup for decrypted temporary files and, on the first call, deletes stale decrypted copies left in the temp folder.
        /// </summary>
        private static void RegisterDecryptedCleanup()
        {
            if (_decryptedCleanupRegistered)
            {
                return;
            }

            _decryptedCleanupRegistered = true;
            CleanupStaleDecryptedFiles();
            AppDomain.CurrentDomain.ProcessExit += (sender, args) =>
            {
                lock (DecryptedCacheLock)
                {
                    foreach (string path in DecryptedFiles.Values)
                    {
                        try
                        {
                            if (File.Exists(path))
                            {
                                File.Delete(path);
                            }
                        }
                        catch (Exception)
                        {
                            // A leftover file in the temp directory is harmless.
                        }
                    }

                    DecryptedFiles.Clear();
                }
            };
        }

        #endregion
        #region Temp Folder Cleanup Sweeps
        /// <summary>
        /// Deletes decrypted copies left behind by an earlier run.
        /// </summary>
        /// <remarks>
        /// The process-exit hook only runs on a clean shutdown, so a crash or a kill leaves decrypted audio in the temp
        /// directory. Copies older than a day are removed when this session registers its first one. The sweep has
        /// no owner information, so a copy of another running instance that old is removed too unless it is still
        /// open and the delete fails.
        /// </remarks>
        private static void CleanupStaleDecryptedFiles()
        {
            try
            {
                foreach (string stalePath in Directory.GetFiles(Path.GetTempPath(), "fsbdec_*.fsb"))
                {
                    try
                    {
                        if (DateTime.UtcNow - File.GetLastWriteTimeUtc(stalePath) > TimeSpan.FromDays(1))
                        {
                            File.Delete(stalePath);
                        }
                    }
                    catch (Exception)
                    {
                        // A file that is still in use belongs to a running instance and is left alone.
                    }
                }
            }
            catch (Exception)
            {
                // The temp directory cannot be enumerated: there is nothing to clean up.
            }
        }

        #endregion
        #region Password Lock & Batch State
        /// <summary>Serialises keyword acquisition so parallel file analysis cannot open several dialogs.</summary>
        private static readonly object PasswordLock = new object();

        /// <summary>Whether the current <see cref="FsbPassword"/> actually opened a container already.</summary>
        private static bool _passwordConfirmed;

        /// <summary>Whether the encrypted-file dialog was already answered in this session.</summary>
        private static bool _batchDone;

        /// <summary>
        /// Whether the last collection stopped at <see cref="MaxBatchFiles"/> and left containers unasked. The batch
        /// is left open for the next trigger instead of being treated as answered.
        /// </summary>
        private static bool _batchTruncated;

        /// <summary>Keyword the dialog produced for each container.</summary>
        private static readonly Dictionary<string, string> BatchKeys =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Containers that were already listed in a keyword dialog. They are not listed a second time, which is what
        /// keeps a cancelled batch from asking about the same rows again.
        /// </summary>
        private static readonly HashSet<string> BatchAttempted =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Most containers listed in one dialog.</summary>
        private const int MaxBatchFiles = 200;

        #endregion
        #region Decrypted Cache Keying
        /// <summary>
        /// Builds the session cache key for a decrypted container.
        /// </summary>
        /// <param name="sourcePath">The encrypted container path. Must not be null.</param>
        /// <param name="password">The password the container was decrypted with. Can be null.</param>
        /// <returns>A key that identifies the (path, password) pair without holding the password in clear text.</returns>
        /// <remarks>
        /// The key has to distinguish passwords, otherwise a cached result for a wrong keyword would be reused. A
        /// SHA-256 digest of the password preserves that distinction while keeping the plain-text keyword out of the
        /// long-lived dictionary.
        /// </remarks>
        private static string BuildDecryptedCacheKey(string sourcePath, string password)
        {
            if (string.IsNullOrEmpty(password))
            {
                return sourcePath + "\n";
            }

            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(password));
                return sourcePath + "\n" + Convert.ToBase64String(digest);
            }
        }

        #endregion
        #region Session Reset
        /// <summary>
        /// Clears the keyword state of the previous load, so a new file set asks for its own keywords.
        /// </summary>
        public static void ResetEncryptedSession()
        {
            lock (PasswordLock)
            {
                _batchDone = false;
                _batchTruncated = false;
                _passwordConfirmed = false;
                BatchKeys.Clear();
                BatchAttempted.Clear();
                FsbPassword = null;
            }

            // The decrypted copies of the previous session are removed here rather than at process exit: they are
            // plain-text game audio in the shared temp folder, and a session that crashed used to leave them for up
            // to a day. The dictionary is snapshotted under its own lock and emptied, but a decrypt that is still
            // inside TryDecryptFsbFile can still publish into the map after the clear: the insert is not guarded by a
            // session generation in this version.
            List<string> staleFiles;
            lock (DecryptedCacheLock)
            {
                staleFiles = new List<string>(DecryptedFiles.Values);
                DecryptedFiles.Clear();
            }

            foreach (string path in staleFiles)
            {
                TryDeleteFile(path);
            }

            // The cached folder scans belong to the file set that just went away, and the folder contents may have
            // been edited between the two loads.
            ResetFolderCandidateCache();
        }

        #endregion
        #region Folder Candidate Cache Reset
        /// <summary>
        /// Drops every cached folder scan.
        /// </summary>
        private static void ResetFolderCandidateCache()
        {
            lock (FolderCacheLock)
            {
                FolderCandidateCache.Clear();
                _cacheStamp = 0;
            }

            FolderBuildLocks.Clear();
        }

        #endregion
        #region Encrypted Container Resolution
        /// <summary>
        /// Collects every encrypted container of a freshly discovered file list and asks for their keywords in one
        /// dialog before analysis starts.
        /// </summary>
        /// <param name="loadedPaths">Containers discovered for this load.</param>
        public static void ResolveEncryptedContainers(IEnumerable<string> loadedPaths)
        {
            List<string> candidates;

            lock (PasswordLock)
            {
                // The batch stays open when the previous one stopped at the file cap: the containers beyond it were
                // never listed, and treating the cap as an answer left them unopened for the whole session.
                if (_batchDone && !_batchTruncated)
                {
                    return;
                }

                candidates = CollectEncryptedCandidates(loadedPaths);
                if (candidates.Count < MaxBatchFiles)
                {
                    _batchDone = true;
                    _batchTruncated = false;
                }
            }

            // The dialog (and the headless automatic search) runs outside PasswordLock on purpose. AskEncryptionBatch
            // blocks on the UI thread with Invoke + ShowDialog, and the UI thread also takes PasswordLock during a
            // load; holding it across that wait is what could deadlock the two against each other. The batch result is
            // merged back under the lock by RunEncryptionBatch itself.
            if (candidates.Count > 0)
            {
                RunEncryptionBatch(candidates);
            }
        }

        #endregion
        #region Keyword Search Entry Points
        /// <summary>
        /// Runs the automatic search for one container and returns the first candidate that opens it.
        /// </summary>
        /// <param name="path">Container to open.</param>
        /// <param name="keyword">Receives the working keyword.</param>
        /// <returns><c>true</c> when a candidate decrypted the container.</returns>
        public static bool TryFindKeyword(string path, out string keyword)
        {
            return TryFindKeywordCore(path, out keyword, false, CancellationToken.None);
        }

        /// <summary>
        /// Runs the automatic search for one container and returns the first candidate that opens it.
        /// </summary>
        /// <param name="path">Container to open.</param>
        /// <param name="keyword">Receives the working keyword.</param>
        /// <param name="token">Cancellation token; checked per candidate and passed on to the decryption.</param>
        /// <returns><c>true</c> when a candidate decrypted the container.</returns>
        public static bool TryFindKeyword(string path, CancellationToken token, out string keyword)
        {
            return TryFindKeywordCore(path, out keyword, false, token);
        }

        /// <summary>
        /// Searches the container's own bytes first, then falls back to its folder and every subfolder.
        /// </summary>
        /// <param name="path">Container to open.</param>
        /// <param name="keyword">Receives the working keyword.</param>
        /// <returns><c>true</c> when a candidate decrypted the container.</returns>
        /// <remarks>
        /// This is the second stage used after per-file discovery has failed for the current load. The scope is the
        /// container's own folder, widened to the folder the user loaded when that root contains the container;
        /// files and folders outside that scope are still excluded.
        /// </remarks>
        public static bool TryFindKeywordWithFolder(string path, out string keyword)
        {
            return TryFindKeywordCore(path, out keyword, true, CancellationToken.None);
        }

        /// <summary>
        /// Searches the container's own bytes first, then falls back to its folder and every subfolder.
        /// </summary>
        /// <param name="path">Container to open.</param>
        /// <param name="keyword">Receives the working keyword.</param>
        /// <param name="token">Cancellation token; checked per candidate and passed on to the decryption.</param>
        /// <returns><c>true</c> when a candidate decrypted the container.</returns>
        public static bool TryFindKeywordWithFolder(string path, CancellationToken token, out string keyword)
        {
            return TryFindKeywordCore(path, out keyword, true, token);
        }

        #endregion
        #region Keyword Search Core
        /// <summary>
        /// Runs the candidate search at the requested scope.
        /// </summary>
        /// <param name="path">Container to open.</param>
        /// <param name="keyword">Receives the working keyword.</param>
        /// <param name="includeFolder">Whether folder and subfolder candidates are added after the file's own.</param>
        /// <param name="token">Cancellation token; checked per candidate and passed on to the decryption.</param>
        /// <returns><c>true</c> when a candidate decrypted the container.</returns>
        private static bool TryFindKeywordCore(string path, out string keyword, bool includeFolder, CancellationToken token)
        {
            keyword = null;

            byte[] probe;
            bool inconclusive;
            if (!TryReadKeyProbe(path, out probe, out inconclusive))
            {
                return false;
            }

            foreach (string candidate in DiscoverEncryptionKeys(path, probe, includeFolder, token))
            {
                if (token.IsCancellationRequested)
                {
                    return false;
                }

                // A full attempt decrypts the whole container and walks its sample table, which is far too much work
                // for a candidate list this size; the payload's leading bytes decide first. When the payload is
                // blank for the whole probe window the leading bytes cannot decide anything, so every candidate is
                // handed to the structural validators instead of the search being abandoned.
                if (!inconclusive && !MatchesKeyProbe(probe, candidate))
                {
                    continue;
                }

                if (TryDecryptFsbFile(path, candidate, token, out _))
                {
                    keyword = candidate;
                    return true;
                }
            }

            return false;
        }

        #endregion
        #region Encrypted Candidate Collection
        /// <summary>
        /// Reports whether a loaded file is a container whose payload is encrypted.
        /// </summary>
        /// <param name="path">File to inspect.</param>
        /// <returns><c>true</c> when a keyword could be needed for it.</returns>
        public static bool LooksLikeEncryptedContainer(string path)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length < 16)
                {
                    return false;
                }

                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new BinaryReader(fs))
                {
                    byte[] head = reader.ReadBytes(4);
                    if (head.Length < 4)
                    {
                        return false;
                    }

                    // A bank keeps its RIFF header readable and encrypts only the "SND " chunk.
                    if (head[0] == (byte)'R' && head[1] == (byte)'I' && head[2] == (byte)'F' && head[3] == (byte)'F')
                    {
                        return HasEncryptedPayload(path);
                    }

                    if (head[0] == (byte)'F' && head[1] == (byte)'S' && head[2] == (byte)'B'
                        && head[3] >= (byte)'1' && head[3] <= (byte)'5')
                    {
                        return false;
                    }

                    // An unknown signature means the container is encrypted unless a plain FSB signature shows up
                    // anywhere in its first block. The window is read from offset 0: the four bytes already consumed
                    // above are part of the block and can hold the "FSB" of a container whose signature is split
                    // there.
                    int probe = (int)Math.Min(info.Length, 65536);
                    fs.Seek(0, SeekOrigin.Begin);
                    byte[] buffer = reader.ReadBytes(probe);
                    for (int i = 0; i + 4 <= buffer.Length; i++)
                    {
                        if (buffer[i] == (byte)'F' && buffer[i + 1] == (byte)'S' && buffer[i + 2] == (byte)'B'
                            && buffer[i + 3] >= (byte)'1' && buffer[i + 3] <= (byte)'5')
                        {
                            return false;
                        }
                    }

                    return true;
                }
            }
            catch (Exception ex)
            {
                // An unreadable file is not evidence of encryption: reporting it as encrypted used to put a row in
                // the keyword dialog that no password could ever satisfy.
                System.Diagnostics.Debug.WriteLine($"FsbCrypt: cannot inspect '{path}': {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Collects the containers of a file list that need a keyword.
        /// </summary>
        /// <param name="loadedPaths">Containers discovered for this load.</param>
        /// <returns>The candidate paths.</returns>
        /// <remarks>
        /// The caller holds <see cref="PasswordLock"/>. Containers that already went through a dialog are skipped, so a
        /// later trigger collects what is left instead of repeating the same rows, and a list longer than
        /// <see cref="MaxBatchFiles"/> leaves the batch open for the containers beyond the cap.
        /// </remarks>
        private static List<string> CollectEncryptedCandidates(IEnumerable<string> loadedPaths)
        {
            var candidates = new List<string>();
            if (loadedPaths == null)
            {
                return candidates;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool skippedByCap = false;
            foreach (string file in loadedPaths)
            {
                if (string.IsNullOrEmpty(file) || !seen.Add(file) || BatchAttempted.Contains(file))
                {
                    continue;
                }

                if (candidates.Count >= MaxBatchFiles)
                {
                    skippedByCap = true;
                    break;
                }

                if (LooksLikeEncryptedContainer(file))
                {
                    candidates.Add(file);
                }
            }

            _batchTruncated = skippedByCap;
            return candidates;
        }

        /// <summary>
        /// Collects the single container whose analysis reached the encrypted path, for callers that did not go
        /// through the load-time collection.
        /// </summary>
        /// <param name="triggerPath">Container being analyzed.</param>
        /// <returns>The candidate list.</returns>
        private static List<string> CollectEncryptedCandidates(string triggerPath)
        {
            var candidates = new List<string>();
            if (!string.IsNullOrEmpty(triggerPath))
            {
                candidates.Add(triggerPath);
            }

            return candidates;
        }

        #endregion
        #region Batch Key Prompt & Encryption Help
        /// <summary>
        /// Shows the encrypted-file dialog for the given containers and returns the keywords the user supplied.
        /// </summary>
        /// <param name="pending">Containers that still need a keyword.</param>
        /// <param name="rejected">Containers whose previous keyword failed.</param>
        /// <returns>The map of keywords, or <c>null</c> when the user cancelled.</returns>
        private static Dictionary<string, string> AskEncryptionBatch(List<string> pending, List<string> rejected)
        {
            if (System.Windows.Forms.Application.OpenForms.Count == 0)
            {
                // Headless callers have no window, so the automatic search stands in for the dialog.
                var automatic = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in pending)
                {
                    string keyword;
                    if (TryFindKeyword(file, out keyword) || TryFindKeywordWithFolder(file, out keyword))
                    {
                        automatic[file] = keyword;
                    }
                }

                return automatic;
            }

            var owner = System.Windows.Forms.Application.OpenForms[0];
            Dictionary<string, string> result = null;
            try
            {
                owner.Invoke((Action)(() =>
                {
                    using (var form = new FsbEncryptionBatchForm(pending, rejected))
                    {
                        // Keep the window icon identical to the main window instead of the generic default.
                        if (owner.Icon != null)
                        {
                            form.Icon = owner.Icon;
                        }

                        if (form.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK)
                        {
                            result = form.Keys;
                        }
                    }
                }));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("AskEncryptionBatch: dialog failed: " + ex.Message);
                return null;
            }

            return result;
        }

        /// <summary>
        /// Lists every encrypted container once, applies the keywords per file and re-opens the dialog with the
        /// files that still could not be opened.
        /// </summary>
        /// <param name="candidates">Containers that need a keyword.</param>
        private static void RunEncryptionBatch(List<string> candidates)
        {
            const int MaxPasses = 3;

            if (candidates == null || candidates.Count == 0)
            {
                return;
            }

            List<string> pending = candidates;
            List<string> rejected = new List<string>();

            // Every container that is about to be listed is remembered, so the same row is never asked about twice
            // while the batch state is open.
            lock (PasswordLock)
            {
                foreach (string file in candidates)
                {
                    BatchAttempted.Add(file);
                }
            }

            for (int pass = 0; pass < MaxPasses && pending.Count > 0; pass++)
            {
                Dictionary<string, string> answers = AskEncryptionBatch(pending, rejected);
                if (answers == null)
                {
                    // The dialog was cancelled. The batch is reopened so a container discovered later in this load can
                    // still be asked about; the rows already listed stay in BatchAttempted, which keeps this one
                    // question from being repeated.
                    lock (PasswordLock)
                    {
                        _batchDone = false;
                    }

                    return;
                }

                var stillFailing = new List<string>();
                var newRejected = new List<string>();
                int supplied = 0;

                foreach (string file in pending)
                {
                    string keyword;
                    if (!answers.TryGetValue(file, out keyword) || keyword.Length == 0)
                    {
                        // Nothing was typed for this row, so the session default is tried before asking again.
                        string sessionPassword;
                        lock (PasswordLock)
                        {
                            sessionPassword = FsbPassword;
                        }

                        if (!string.IsNullOrEmpty(sessionPassword) && TryDecryptFsbFile(file, sessionPassword, out _))
                        {
                            lock (PasswordLock)
                            {
                                _passwordConfirmed = true;
                            }
                            continue;
                        }

                        stillFailing.Add(file);
                        continue;
                    }

                    supplied++;
                    if (TryDecryptFsbFile(file, keyword, out _))
                    {
                        // The shared keyword state is written under PasswordLock: the dialog now runs outside it, so a
                        // UI-thread reader (ResetEncryptedSession, ConfirmPassword) can observe these fields.
                        lock (PasswordLock)
                        {
                            BatchKeys[file] = keyword;

                            // The first keyword that works becomes the session default, so the remaining containers
                            // are opened without asking again.
                            if (string.IsNullOrEmpty(FsbPassword))
                            {
                                FsbPassword = keyword;
                            }

                            _passwordConfirmed = true;
                        }
                    }
                    else
                    {
                        stillFailing.Add(file);
                        newRejected.Add(file);
                    }
                }

                // Nothing was entered at all, so looping would ask the same question again.
                if (supplied == 0)
                {
                    break;
                }

                rejected = newRejected;
                pending = stillFailing;

                // The first working key becomes the session default while this pass runs. Containers processed before
                // that point were skipped with an empty answer, so retry them with the now-known key before asking
                // the user for another pass.
                string sessionKey;
                lock (PasswordLock)
                {
                    sessionKey = FsbPassword;
                }

                if (!string.IsNullOrEmpty(sessionKey) && pending.Count > 0)
                {
                    for (int i = pending.Count - 1; i >= 0; i--)
                    {
                        if (!TryDecryptFsbFile(pending[i], sessionKey, out _))
                        {
                            continue;
                        }

                        lock (PasswordLock)
                        {
                            BatchKeys[pending[i]] = sessionKey;
                            _passwordConfirmed = true;
                        }

                        pending.RemoveAt(i);
                    }
                }
            }

            // Nothing closed the remaining containers: explain the game-folder path and where to report an
            // unsupported variant. This also covers the case where the automatic search found no key at all.
            if (pending.Count > 0)
            {
                ShowEncryptionHelp(pending[0]);
            }
        }

        /// <summary>
        /// Explains what to do when no keyword opens the container, and where to report an unsupported variant.
        /// </summary>
        /// <param name="sourcePath">Container that could not be opened.</param>
        public static void ShowEncryptionHelp(string sourcePath)
        {
            const string message =
                "The keyword for this container could not be found automatically, and no entered keyword opened it.\n\n" +
                "Add the whole game folder instead of the audio file alone:\n" +
                "  - Drag the game folder (the folder that contains the game executable and the *_Data folder) into the window, or\n" +
                "  - Use File > Open Folder... (Ctrl+Shift+O) and select it.\n\n" +
                "If the automatic search still fails, this container uses a variant the program does not implement.\n" +
                "Please report it here:\n" +
                "https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues";

            try
            {
                if (System.Windows.Forms.Application.OpenForms.Count == 0)
                {
                    System.Diagnostics.Debug.WriteLine("Encrypted container could not be opened: " + sourcePath);
                    return;
                }

                var owner = System.Windows.Forms.Application.OpenForms[0];
                owner.Invoke((Action)(() =>
                {
                    System.Windows.Forms.MessageBox.Show(owner, message,
                        "Encrypted container could not be opened",
                        System.Windows.Forms.MessageBoxButtons.OK,
                        System.Windows.Forms.MessageBoxIcon.Warning);
                }));
            }
            catch (Exception)
            {
            }
        }

        #endregion
        #region Unity Asset Key Discovery
        /// <summary>Marker the FMOD Unity integration serialises into the game's Unity asset file.</summary>
        private const string FmodSettingsMarker = "FMODStudioSettings";

        /// <summary>Largest asset file the key search reads.</summary>
        private const long MaxAssetScanBytes = 256L * 1024 * 1024;

        /// <summary>Bytes kept on each side of the settings marker when its key tokens are read.</summary>
        private const int FmodSettingsWindowBefore = 64;
        private const int FmodSettingsWindowAfter = 512;

        /// <summary>
        /// Collects the keyword candidates from the container and, when requested, its folder tree.
        /// </summary>
        /// <param name="sourcePath">Container being opened.</param>
        /// <param name="probe">Leading bytes of the encrypted payload, used for the header reconstruction.</param>
        /// <param name="includeFolder">Whether folder and subfolder candidates are added.</param>
        /// <param name="token">Cancellation token; checked between the collection stages.</param>
        /// <returns>The candidates, possibly empty.</returns>
        private static List<string> DiscoverEncryptionKeys(string sourcePath, byte[] probe, bool includeFolder,
            CancellationToken token)
        {
            var keys = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            // The FMOD Unity settings marker comes first: the bank key is written beside it in plain text, which
            // makes it the one reliable source. Every other step is a guess, and the list handed to the container is
            // capped, so the marker tokens must be spent before the guesses fill it.
            AddCandidates(keys, seen, CollectSettingsMarkerCandidates(sourcePath, token));

            if (token.IsCancellationRequested)
            {
                return keys;
            }

            // Next, read the keyword off the container's own ciphertext. The password repeats, and the zero bytes of
            // the sample table leave it visible, so this needs no other file at all.
            AddCandidates(keys, seen, RecoverKeysFromRepeats(probe));

            if (token.IsCancellationRequested)
            {
                return keys;
            }

            // Then whatever the container itself holds. The file name is deliberately excluded.
            AddCandidates(keys, seen, CollectContainerCandidates(sourcePath, token));

            // Folder candidates are a fallback only: they are considered after every candidate from the container
            // itself has been tried.
            if (includeFolder && !token.IsCancellationRequested)
            {
                AddCandidates(keys, seen, CollectFolderCandidates(sourcePath, token));
            }

            return keys;
        }

        /// <summary>
        /// Appends candidates that have not been collected yet.
        /// </summary>
        /// <param name="keys">Candidate list being built.</param>
        /// <param name="seen">Set used to skip duplicates without scanning the list.</param>
        /// <param name="candidates">Candidates to append.</param>
        private static void AddCandidates(List<string> keys, HashSet<string> seen, List<string> candidates)
        {
            foreach (string candidate in candidates)
            {
                if (seen.Add(candidate))
                {
                    keys.Add(candidate);
                }
            }
        }

        #endregion
        #region Settings Marker Scanning
        /// <summary>
        /// Returns the bank keys written into the Unity asset files beside the container.
        /// </summary>
        /// <param name="sourcePath">Container being opened.</param>
        /// <param name="token">Cancellation token; checked per asset file.</param>
        /// <returns>The candidates, possibly empty.</returns>
        /// <remarks>
        /// The FMOD Unity integration stores the encryption key of its banks as a plain string in the
        /// <c>FMODStudioSettings</c> object of the game's serialised assets, so it can be read without guessing. The
        /// scan is bounded to the container's own directory: parent folders are not searched, and the result is
        /// reused for the whole folder through the same cache the folder scan uses.
        /// </remarks>
        private static List<string> CollectSettingsMarkerCandidates(string sourcePath, CancellationToken token)
        {
            var keys = new List<string>();

            string directory;
            try
            {
                directory = Path.GetDirectoryName(sourcePath);
            }
            catch (Exception)
            {
                return keys;
            }

            if (string.IsNullOrEmpty(directory))
            {
                return keys;
            }

            // The marker scan and the folder scan answer different questions, so they are cached under different
            // keys; the write time of the directory invalidates both.
            string cacheKey = directory + "|" + FmodSettingsMarker;
            long writeTicks = ReadFolderWriteTicks(directory);
            List<string> cached = TryGetCachedFolderCandidates(cacheKey, writeTicks);
            if (cached != null)
            {
                return cached;
            }

            object gate = FolderBuildLocks.GetOrAdd(cacheKey, key => new object());
            lock (gate)
            {
                cached = TryGetCachedFolderCandidates(cacheKey, writeTicks);
                if (cached != null)
                {
                    return cached;
                }

                string[] assets;
                try
                {
                    assets = Directory.GetFiles(directory, "*.assets", SearchOption.TopDirectoryOnly);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"FsbCrypt: cannot list the assets of '{directory}': {ex.Message}");
                    assets = new string[0];
                }

                foreach (string assetPath in assets)
                {
                    if (token.IsCancellationRequested)
                    {
                        break;
                    }

                    foreach (string key in FindKeysInAsset(assetPath))
                    {
                        if (!keys.Contains(key))
                        {
                            keys.Add(key);
                        }
                    }
                }

                StoreFolderCandidates(cacheKey, writeTicks, keys);
            }

            return keys;
        }

        /// <summary>
        /// Finds the FMOD settings marker in one asset file and returns every key-like token beside it.
        /// </summary>
        /// <param name="assetPath">Asset file to scan.</param>
        /// <returns>The candidates, possibly empty.</returns>
        private static List<string> FindKeysInAsset(string assetPath)
        {
            var keys = new List<string>();
            try
            {
                var info = new FileInfo(assetPath);
                if (info.Length <= 0 || info.Length > MaxAssetScanBytes)
                {
                    return keys;
                }

                byte[] data = File.ReadAllBytes(assetPath);
                int index = IndexOfBytes(data, Encoding.ASCII.GetBytes(FmodSettingsMarker), 0);
                if (index < 0)
                {
                    return keys;
                }

                int start = Math.Max(0, index - FmodSettingsWindowBefore);
                int end = Math.Min(data.Length, index + FmodSettingsWindowAfter);
                return FindKeyTokens(data, start, end);
            }
            catch (Exception ex)
            {
                // Best effort: an unreadable file contributes no tokens. The reason is recorded so a failed
                // automatic search can be told apart from a file that simply contains no keyword.
                System.Diagnostics.Debug.WriteLine($"FsbCrypt: cannot collect key tokens from '{assetPath}': {ex.Message}");
                return keys;
            }
        }

        #endregion
        #region Asset Token Extraction & Byte Search
        /// <summary>
        /// Returns every alphanumeric printable run in the window, which is what a bank key looks like.
        /// </summary>
        /// <param name="data">Buffer to scan.</param>
        /// <param name="start">Window start.</param>
        /// <param name="end">Window end.</param>
        /// <returns>The candidate tokens, possibly empty.</returns>
        private static List<string> FindKeyTokens(byte[] data, int start, int end)
        {
            var tokens = new List<string>();
            int runStart = -1;
            for (int i = start; i <= end; i++)
            {
                bool printable = i < end && data[i] >= 0x21 && data[i] <= 0x7E;
                if (printable)
                {
                    if (runStart < 0)
                    {
                        runStart = i;
                    }

                    continue;
                }

                if (runStart < 0)
                {
                    continue;
                }

                int length = i - runStart;
                if (length >= MinTokenLength && length <= MaxTokenLength)
                {
                    string token = Encoding.ASCII.GetString(data, runStart, length);
                    if (token != FmodSettingsMarker && IsKeyLike(token) && !tokens.Contains(token))
                    {
                        tokens.Add(token);
                    }
                }

                runStart = -1;
            }

            return tokens;
        }

        /// <summary>
        /// Reports whether the token could be a bank key: letters and digits only.
        /// </summary>
        /// <param name="token">Token to test.</param>
        /// <returns><c>true</c> when every character is alphanumeric.</returns>
        private static bool IsKeyLike(string token)
        {
            for (int i = 0; i < token.Length; i++)
            {
                if (!char.IsLetterOrDigit(token[i]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Returns the first occurrence of a byte pattern.
        /// </summary>
        /// <param name="data">Buffer to search.</param>
        /// <param name="pattern">Pattern to find.</param>
        /// <param name="from">Start offset.</param>
        /// <returns>The match offset, or -1.</returns>
        private static int IndexOfBytes(byte[] data, byte[] pattern, int from)
        {
            if (data == null || pattern == null || pattern.Length == 0 || data.Length < pattern.Length)
            {
                return -1;
            }

            int last = data.Length - pattern.Length;
            for (int i = Math.Max(0, from); i <= last; i++)
            {
                bool match = true;
                for (int j = 0; j < pattern.Length; j++)
                {
                    if (data[i + j] != pattern[j])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    return i;
                }
            }

            return -1;
        }

        #endregion
        #region Encrypted-FSB Decrypt Entry Points
        /// <summary>
        /// Decrypts a container that failed the signature check, using the session password.
        /// </summary>
        /// <param name="path">Container path that could not be read as a plain FSB file.</param>
        /// <param name="progressReporter">Optional status reporter.</param>
        /// <param name="decryptedPath">Receives the decrypted copy path on success.</param>
        /// <returns><c>true</c> when a decrypted container is available for parsing.</returns>
        public static bool TryDecryptEncryptedFsb(string path, Action<string, int> progressReporter, out string decryptedPath)
        {
            decryptedPath = null;

            string keyword;
            string sessionPassword;
            bool sessionConfirmed;

            // Only the session state is read under the lock. Decrypting the container used to happen while holding it,
            // which made every analysis worker that met an encrypted container wait for the one before it - one
            // container at a time, on a batch that is otherwise processed in parallel.
            lock (PasswordLock)
            {
                BatchKeys.TryGetValue(path, out keyword);
                sessionPassword = FsbPassword;
                sessionConfirmed = _passwordConfirmed;
            }

            // A keyword chosen for this file by the encrypted-file dialog wins over the session default.
            if (!string.IsNullOrEmpty(keyword) && TryDecryptFsbFile(path, keyword, out decryptedPath))
            {
                ConfirmPassword();
                ReportDecrypted(progressReporter, path);
                return true;
            }

            // A key that already opened one container is reused without asking again.
            if (!string.IsNullOrEmpty(sessionPassword))
            {
                if (TryDecryptFsbFile(path, sessionPassword, out decryptedPath))
                {
                    ConfirmPassword();
                    ReportDecrypted(progressReporter, path);
                    return true;
                }

                if (!sessionConfirmed)
                {
                    ClearUnconfirmedPassword(sessionPassword);
                }
            }

            // Nothing to ask for when the container carries no encrypted payload at all.
            if (!HasEncryptedPayload(path))
            {
                progressReporter?.Invoke(
                    $"[WARNING] '{Path.GetFileName(path)}' carries no encrypted FSB payload to open.", 100);
                return false;
            }

            // One dialog lists every loaded encrypted container; files that still cannot be opened come back
            // in the next pass.
            // The batch is decided under the lock but RUN outside it: RunEncryptionBatch shows a modal dialog through
            // the UI thread's Invoke, and the UI thread takes PasswordLock during a load, so holding it across the
            // dialog is what could deadlock the two against each other.
            bool runBatch = false;
            List<string> batchCandidates = null;
            lock (PasswordLock)
            {
                if (!_batchDone)
                {
                    _batchDone = true;
                    runBatch = true;
                    batchCandidates = CollectEncryptedCandidates(path);
                }
            }

            if (runBatch && batchCandidates != null && batchCandidates.Count > 0)
            {
                RunEncryptionBatch(batchCandidates);
            }

            lock (PasswordLock)
            {
                BatchKeys.TryGetValue(path, out keyword);
            }

            if (!string.IsNullOrEmpty(keyword) && TryDecryptFsbFile(path, keyword, out decryptedPath))
            {
                ConfirmPassword();
                ReportDecrypted(progressReporter, path);
                return true;
            }

            progressReporter?.Invoke(
                $"[WARNING] '{Path.GetFileName(path)}' looks encrypted but no supplied keyword decrypted it.", 100);
            return false;
        }

        #endregion
        #region Password Confirmation
        /// <summary>
        /// Records that the current session keyword opened a container.
        /// </summary>
        private static void ConfirmPassword()
        {
            lock (PasswordLock)
            {
                _passwordConfirmed = true;
            }
        }

        /// <summary>
        /// Drops the remembered session keyword when it did not open the current container.
        /// </summary>
        /// <param name="expected">The keyword the caller tried; a keyword confirmed in the meantime is left alone.</param>
        private static void ClearUnconfirmedPassword(string expected)
        {
            lock (PasswordLock)
            {
                if (!_passwordConfirmed && string.Equals(FsbPassword, expected, StringComparison.Ordinal))
                {
                    FsbPassword = null;
                }
            }
        }

        #endregion
        #region Progress Reporting
        /// <summary>
        /// Reports that a decrypted copy is being parsed.
        /// </summary>
        /// <param name="progressReporter">Optional status reporter.</param>
        /// <param name="path">Container that was decrypted.</param>
        private static void ReportDecrypted(Action<string, int> progressReporter, string path)
        {
            progressReporter?.Invoke(
                $"[DECRYPT] '{Path.GetFileName(path)}' is password protected; parsing a decrypted copy.", 100);
        }

        #endregion
        #region Encrypted Payload Probe
        /// <summary>
        /// Reports whether a container holds a decryptable payload chunk.
        /// </summary>
        /// <param name="path">Container to inspect.</param>
        /// <returns>
        /// <c>true</c> for a RIFF bank whose "SND " chunk is encrypted, or for a file whose leading bytes are
        /// neither a RIFF header nor a plain FSB signature.
        /// </returns>
        /// <remarks>
        /// The "SND " chunk is probed for an FSB signature before the bank is reported as encrypted: an ordinary
        /// plaintext bank has the same RIFF shape, and listing it asked the user for a password that cannot exist.
        /// A chunk whose payload is blank for the whole probe window decides nothing: the scan moves on to the
        /// next chunk, so a bank whose chunks all stay blank is reported as carrying no encrypted payload.
        /// </remarks>
        private static bool HasEncryptedPayload(string path)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new BinaryReader(fs))
                {
                    if (fs.Length < 12)
                    {
                        return false;
                    }

                    byte[] head = reader.ReadBytes(12);
                    bool riff = head.Length == 12 && head[0] == (byte)'R' && head[1] == (byte)'I'
                        && head[2] == (byte)'F' && head[3] == (byte)'F';
                    if (!riff)
                    {
                        return !HasPlainFsbSignature(fs, reader);
                    }

                    long offset = 12;
                    while (offset + 8 <= fs.Length)
                    {
                        fs.Seek(offset, SeekOrigin.Begin);
                        byte[] chunk = reader.ReadBytes(8);
                        if (chunk.Length < 8)
                        {
                            break;
                        }

                        int size = BitConverter.ToInt32(chunk, 4);
                        if (size <= 0 || offset + 8 + size > fs.Length)
                        {
                            break;
                        }

                        if (chunk[0] == (byte)'S' && chunk[1] == (byte)'N'
                            && chunk[2] == (byte)'D' && chunk[3] == (byte)' ')
                        {
                            // The chunk is read in probe-sized windows, because leading zero padding may precede
                            // the payload. A plaintext payload answers with its own signature; a blank window
                            // decides nothing and the next one is read.
                            long payloadStart = offset + 8;
                            long chunkEnd = offset + 8 + size;
                            while (payloadStart < chunkEnd)
                            {
                                fs.Seek(payloadStart, SeekOrigin.Begin);
                                byte[] probe = reader.ReadBytes(KeyProbeBytes);
                                if (probe.Length == 0)
                                {
                                    return false;
                                }

                                int zeroes = 0;
                                while (zeroes < probe.Length && probe[zeroes] == 0)
                                {
                                    zeroes++;
                                }

                                if (zeroes < probe.Length)
                                {
                                    // A plaintext payload states its container straight away, so nothing has to be
                                    // decrypted and no keyword is needed for this bank. Anything else is encrypted.
                                    return !LooksLikeFsbContainer(probe, zeroes, false);
                                }

                                payloadStart += probe.Length;
                            }

                            return false;
                        }

                        offset += 8 + size + (size & 1);
                    }

                    return false;
                }
            }
            catch (IOException ex)
            {
                // A file that cannot be read is not evidence of encryption: reporting it as one put a row in the
                // keyword dialog that no password could ever satisfy.
                System.Diagnostics.Debug.WriteLine($"FsbCrypt: cannot inspect the payload of '{path}': {ex.Message}");
                return false;
            }
            catch (UnauthorizedAccessException ex)
            {
                System.Diagnostics.Debug.WriteLine($"FsbCrypt: cannot open '{path}': {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Reports whether a file carries a plain FSB container that is already readable.
        /// </summary>
        /// <param name="fs">Stream of the file, opened for reading.</param>
        /// <param name="reader">Reader over the same stream.</param>
        /// <returns><c>true</c> when the file already starts with a plain, consistent container.</returns>
        private static bool HasPlainFsbSignature(FileStream fs, BinaryReader reader)
        {
            long length = Math.Min(fs.Length, 65536);
            fs.Seek(0, SeekOrigin.Begin);
            byte[] buffer = reader.ReadBytes((int)length);
            for (int i = 0; i + FSB_SIGNATURE_SIZE <= buffer.Length; i++)
            {
                if (HasFsbSignature(buffer, i) && LooksLikeFsbContainer(buffer, i, false))
                {
                    return true;
                }
            }

            return false;
        }

        #endregion
        #endregion
    }
}
