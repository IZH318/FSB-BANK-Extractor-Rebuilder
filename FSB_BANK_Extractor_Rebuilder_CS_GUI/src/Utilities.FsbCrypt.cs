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
 *  - Last Update: 2026-11-23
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
        #region Key Prompt Provider Contract
        /// <summary>
        /// Provider for user prompts and notifications during FSB decryption,
        /// decoupling crypto utilities from direct WinForms modal dialog references.
        /// </summary>
        public interface IFsbKeyPromptProvider
        {
            Dictionary<string, string> PromptEncryptionBatch(List<string> pending, List<string> rejected);
            void NotifyEncryptedContainerFailed(string message, string sourcePath);
        }

        #endregion
        #region Owner Window Access
        private static Form _ownerForm;

        /// <summary>
        /// Gets or sets the primary UI owner form for thread-safe dialog dispatch.
        /// (Retained for backward compatibility; sets KeyPromptProvider).
        /// </summary>
        public static Form OwnerForm
        {
            get => _ownerForm;
            set
            {
                _ownerForm = value;
                if (value != null)
                {
                    KeyPromptProvider = new WinFormsKeyPromptProvider(value);
                }
                else if (KeyPromptProvider is WinFormsKeyPromptProvider)
                {
                    KeyPromptProvider = null;
                }
            }
        }

        #endregion
        #region Key Prompt Provider & Owner Form Helper
        /// <summary>
        /// Gets or sets the provider for encryption prompts and failure notifications.
        /// </summary>
        public static IFsbKeyPromptProvider KeyPromptProvider { get; set; }

        private sealed class WinFormsKeyPromptProvider : IFsbKeyPromptProvider
        {
            private readonly Form _form;

            public WinFormsKeyPromptProvider(Form form)
            {
                _form = form;
            }

            public Dictionary<string, string> PromptEncryptionBatch(List<string> pending, List<string> rejected)
            {
                if (_form == null || _form.IsDisposed || !_form.IsHandleCreated)
                {
                    return null;
                }

                Dictionary<string, string> result = null;
                try
                {
                    _form.Invoke((Action)(() =>
                    {
                        using (var form = new FsbEncryptionBatchForm(pending, rejected))
                        {
                            if (_form.Icon != null)
                            {
                                form.Icon = _form.Icon;
                            }
                            if (form.ShowDialog(_form) == DialogResult.OK)
                            {
                                result = form.Keys;
                            }
                        }
                    }));
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("PromptEncryptionBatch failed: " + ex.Message);
                    return null;
                }
                return result;
            }

            public void NotifyEncryptedContainerFailed(string message, string sourcePath)
            {
                if (_form == null || _form.IsDisposed || !_form.IsHandleCreated)
                {
                    System.Diagnostics.Debug.WriteLine("Encrypted container could not be opened: " + sourcePath);
                    return;
                }

                try
                {
                    _form.Invoke((Action)(() =>
                    {
                        MessageBox.Show(_form, message,
                            "Encrypted container could not be opened",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    }));
                }
                catch (Exception)
                {
                }
            }
        }

        /// <summary>
        /// Safely retrieves an owner form for UI marshaling without cross-thread collection access.
        /// </summary>
        private static Form GetSafeOwnerForm(IWin32Window explicitOwner = null)
        {
            if (explicitOwner is Form ef && !ef.IsDisposed && ef.IsHandleCreated)
            {
                return ef;
            }

            var main = OwnerForm;
            if (main != null && !main.IsDisposed && main.IsHandleCreated)
            {
                return main;
            }

            if (SynchronizationContext.Current is WindowsFormsSynchronizationContext)
            {
                try
                {
                    var forms = Application.OpenForms;
                    if (forms != null && forms.Count > 0)
                    {
                        var f = forms[0];
                        if (f != null && !f.IsDisposed && f.IsHandleCreated)
                        {
                            return f;
                        }
                    }
                }
                catch
                {
                }
            }

            return null;
        }

        #endregion
        #region Decrypted Copy Cache, Cleanup & Session State
        private static readonly object DecryptedCacheLock = new object();

        /// <summary>
        /// One decrypted copy of the session cache.
        /// </summary>
        private sealed class DecryptedCacheEntry
        {
            /// <summary>Session cache key the copy is filed under.</summary>
            public string Key;

            /// <summary>Path of the decrypted copy.</summary>
            public string Path;

            /// <summary>Length of the copy, as counted against <see cref="MaxDecryptedCacheBytes"/>.</summary>
            public long Size;

            /// <summary>Full path of the container the copy was made from.</summary>
            public string SourcePath;

            /// <summary>Length of that container when the copy was made, in bytes.</summary>
            public long SourceLength;

            /// <summary>Last write time of that container when the copy was made, in UTC ticks.</summary>
            public long SourceWriteTicks;
        }

        /// <summary>
        /// Plaintext size at which the session logs that it is holding a large amount of decrypted audio.
        /// </summary>
        /// <remarks>
        /// A reported threshold, not an eviction limit: every cached copy is the file the loaded tree uses for the
        /// rest of the session, and nothing in this file can tell whether a copy is still referenced there, so
        /// dropping one would break a later extraction. The copies are released by <see cref="ResetEncryptedSession"/>
        /// and at process exit.
        /// </remarks>
        private const long MaxDecryptedCacheBytes = 2L * 1024 * 1024 * 1024;

        /// <summary>Whether the cache pressure has already been reported for this session.</summary>
        private static bool _decryptedCacheCeilingReported;

        /// <summary>
        /// Number of insertion-order slots kept in <see cref="DecryptedFileOrder"/>.
        /// </summary>
        private const int MaxDecryptedFileOrderSlots = 64;

        private static readonly Dictionary<string, DecryptedCacheEntry> DecryptedFiles =
            new Dictionary<string, DecryptedCacheEntry>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Summed size of the entries in <see cref="DecryptedFiles"/>; guarded by <see cref="DecryptedCacheLock"/>.</summary>
        private static long _decryptedCacheBytes;

        /// <summary>
        /// Insertion order of the most recently published copies, read when the cache pressure is reported; guarded by
        /// <see cref="DecryptedCacheLock"/>.
        /// </summary>
        /// <remarks>
        /// Holds the entries rather than their keys, and only the last <see cref="MaxDecryptedFileOrderSlots"/> of
        /// them: one can leave the cache before the report reads the queue (a reset, or a replacement that reuses the
        /// key), and comparing the instance with the one the dictionary currently maps is what makes the report skip
        /// such a stale slot instead of naming a copy that is no longer cached.
        /// </remarks>
        private static readonly Queue<DecryptedCacheEntry> DecryptedFileOrder = new Queue<DecryptedCacheEntry>();

        /// <summary>
        /// Bumped by <see cref="ResetEncryptedSession"/> so a decryption that started before the reset cannot publish
        /// into the map that was cleared meanwhile. Guarded by <see cref="DecryptedCacheLock"/>.
        /// </summary>
        private static int _decryptedSessionGeneration;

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

            if (keyPosition < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(keyPosition), keyPosition,
                    "The key position cannot be negative.");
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
            int position = ((keyPosition % keyLength) + keyLength) % keyLength;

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
        /// Sample count above which the whole-container branch of the FSB1 validation accepts the header without
        /// checking the sample table. The threshold is only consulted when <c>requireWholeContainer</c> is true, and
        /// no caller passes true in this version: every call site passes false, so the threshold is never reached and
        /// has no effect on the probe. The offset scan runs per byte of a decrypted bank, so walking a 64 MB table for
        /// every candidate would make crafted input quadratic if a whole-container caller were added.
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
        /// End of the container inside <paramref name="data"/>. When <paramref name="requireWholeContainer"/> is true
        /// the whole-container test is bounded by it instead of by the buffer length, because the same buffer may go
        /// on with other signatures or trailing data; no caller passes true in this version, so that test never runs.
        /// The FSB1 branch still reads it to decide whether the buffer covers the sample table, and every caller
        /// reaches this overload through the overloads that pass the buffer length.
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

            var windows = new List<(long Start, long Length)>(samples);
            if (!ValidateFsb1Entries(data, tableOffset, samples, 0, dataSize, windows))
            {
                return false;
            }

            return IsFsb1DataSizeConsistent(windows, dataSize);
        }

        /// <summary>
        /// Validates one contiguous run of FSB1 sample entries and accumulates their compressed data windows.
        /// </summary>
        /// <param name="data">Buffer holding the entries.</param>
        /// <param name="tableOffset">Offset of the first entry in this run.</param>
        /// <param name="count">Number of entries in this run.</param>
        /// <param name="firstIndex">Index of the first entry within the whole table.</param>
        /// <param name="dataSize">Data-block size the header declares.</param>
        /// <param name="windows">Running list of non-duplicate sample windows, relative to the container.</param>
        /// <returns><c>true</c> when every entry in the run is plausible.</returns>
        private static bool ValidateFsb1Entries(byte[] data, int tableOffset, int count, int firstIndex,
            int dataSize, IList<(long Start, long Length)> windows)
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
                    windows.Add((firstIndex + i, lengthCompressed));
                }
            }

            return true;
        }

        /// <summary>
        /// Reports whether an FSB1 table's sample windows tile the declared data block.
        /// </summary>
        /// <param name="windows">Windows collected from the table, in entry order.</param>
        /// <param name="dataSize">Data-block size the header declares.</param>
        /// <returns><c>true</c> when the windows cover the block the way the format writes it.</returns>
        /// <remarks>
        /// FSB1 stores no sample offsets: the windows are implicit, each entry starting where the previous one's
        /// compressed length ended. They are therefore rebuilt here from the lengths and checked with the same
        /// tiling rule FSB2~4 and FSB5 use, so all three versions reject a wrong key with the same strength.
        /// </remarks>
        private static bool IsFsb1DataSizeConsistent(IList<(long Start, long Length)> windows, int dataSize)
        {
            var absolute = new List<(long Start, long Length)>(windows.Count);
            long cursor = 0;
            foreach ((long Start, long Length) window in windows)
            {
                absolute.Add((cursor, window.Length));
                cursor += window.Length;
            }

            return SamplesTileDataSection(absolute, 0, dataSize);
        }

        /// <summary>
        /// Validates an FSB1 table directly from the file, one small run of entries at a time.
        /// </summary>
        private static bool ValidateFsb1StreamTable(FileStream stream, long tableOffset, int samples, int dataSize)
        {
            const int EntriesPerChunk = 64;
            byte[] buffer = new byte[EntriesPerChunk * Fsb1SampleHeaderSize];
            var windows = new List<(long Start, long Length)>(samples);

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

                if (!ValidateFsb1Entries(buffer, 0, count, start, dataSize, windows))
                {
                    return false;
                }
            }

            return IsFsb1DataSizeConsistent(windows, dataSize);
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

                return ParseFsb5SampleTable(path, offset) != null && IsFsb5TilingConsistent(path, offset);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Offset of the declared data-block size inside an FSB2/3/4 main header. The three headers start with the
        /// signature, the sample count and the sample-header size, and FSB2 ends right after this field, so the same
        /// constant the legacy reader uses for FSB3 addresses it in all three.
        /// </summary>
        private const int LegacyDataSizeOffset = FsbSpecs.Offset_FSB3_DataSize;

        /// <summary>Highest sample rate a parsed legacy sample may declare; the bound the FSB1 table check uses too.</summary>
        private const int MaxLegacySampleFrequency = 384000;

        /// <summary>Highest channel count a parsed legacy sample may declare.</summary>
        private const int MaxLegacySampleChannels = 32;

        /// <summary>
        /// Validates an FSB2/3/4 table by reusing the legacy parser's geometry, sample-header and data-window checks.
        /// </summary>
        /// <param name="path">Decrypted copy.</param>
        /// <param name="offset">Offset of the FSB container inside the copy.</param>
        /// <param name="version">Container version character ('2'..'4').</param>
        /// <returns><c>true</c> when the parser accepts every declared sample and its windows fit the data block.</returns>
        /// <remarks>
        /// A full parse is used instead of a second hand-written table walker so the key check and normal extraction
        /// accept exactly the same layouts, including FSB3.0/3.1/4 headers and BASICHEADERS compact entries. It runs
        /// only after a candidate has already passed the fast header probe and full decryption.
        ///
        /// The parse alone is not enough: it clamps a sample window that runs past the declared data block instead of
        /// rejecting it, so a key that is only a prefix of the real one still parses - especially on a bank with a
        /// single sample, where nothing after the first table entry is observed. The parsed windows are therefore
        /// checked against the declared data size the same way the FSB1 table is.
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
                bool parsed = AssetLoader.ParseLegacyFsb(path, offset, root, version, (message, percent) => { });
                return parsed && root.Nodes.Count > 0 && IsLegacyDataConsistent(path, offset, root);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Alignment a legacy writer may leave between two sample blocks (FSOUND_FSB_SOURCE_MPEG_PADDED4).
        /// </summary>
        private const long LegacySampleAlignment = 0x20;

        #endregion
        #region FSB5 Tiling & Legacy Data Consistency
        /// <summary>
        /// Checks an FSB5 sample table against the same tiling rule FSB1 and FSB2~4 use.
        /// </summary>
        /// <param name="path">Decrypted copy.</param>
        /// <param name="offset">Offset of the FSB5 container inside the copy.</param>
        /// <returns><c>true</c> when the table's windows tile the declared data section.</returns>
        /// <remarks>
        /// The FSB5 reader already rejects non-monotonic offsets and windows outside the data section, but it keeps a
        /// zero-length window for a duplicate or empty sample. The tiling rule adds what the other two versions check:
        /// the first sample starts the section and the last one ends it, so all three reject a wrong key the same way.
        /// </remarks>
        private static bool IsFsb5TilingConsistent(string path, long offset)
        {
            try
            {
                List<Utilities.Fsb5SampleEntry> entries = Utilities.ParseFsb5SampleTable(path, offset);
                if (entries == null || entries.Count == 0)
                {
                    return false;
                }

                // The data section begins right after the header, sample table and name table; the reader reports each
                // window relative to the container, so the section start is the smallest window start.
                long dataSectionStart = long.MaxValue;
                foreach (Utilities.Fsb5SampleEntry entry in entries)
                {
                    if (entry.DataOffset < dataSectionStart)
                    {
                        dataSectionStart = entry.DataOffset;
                    }
                }

                if (dataSectionStart == long.MaxValue)
                {
                    return false;
                }

                long declaredDataSize;
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (offset < 0 || offset + FsbSpecs.Offset_0x14 + 4 > stream.Length)
                    {
                        return false;
                    }

                    byte[] field = new byte[4];
                    stream.Seek(offset + FsbSpecs.Offset_0x14, SeekOrigin.Begin);
                    if (stream.Read(field, 0, field.Length) != field.Length)
                    {
                        return false;
                    }

                    declaredDataSize = BitConverter.ToUInt32(field, 0);
                }

                var windows = new List<(long Start, long Length)>(entries.Count);
                foreach (Utilities.Fsb5SampleEntry entry in entries)
                {
                    windows.Add((entry.DataOffset, entry.DataLength));
                }

                return SamplesTileDataSection(windows, dataSectionStart, declaredDataSize);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Verifies that a decoded sample table tiles its data section.
        /// </summary>
        /// <param name="windows">Sample windows as (start, length), relative to the container.</param>
        /// <param name="dataSectionStart">Offset where the data section begins.</param>
        /// <param name="dataSize">Declared size of the data section.</param>
        /// <returns><c>true</c> when the windows cover the section the way every container format writes it.</returns>
        /// <remarks>
        /// This is the single rule every version is checked against, so a wrong keyword is rejected with the same
        /// strength whether the container is FSB1, FSB2~4 or FSB5. It encodes what all three formats actually write:
        /// the first sample starts at the data section, samples follow each other without overlapping, and the last
        /// one ends inside it. Only the tail may be shorter than declared, by at most one alignment unit, which covers
        /// the 0x20 rounding legacy writers apply (measured: 74/74 Manhunt 2 and 47/47 Inversion containers end
        /// exactly at the declared size, and the Witcher 2 corpus never exceeds 0x1F).
        ///
        /// Overlap is always rejected. A random table produced by a wrong key would have to make every length land
        /// without a single overlap and the last one inside the block, which is what makes this a key test rather
        /// than a shape test.
        /// </remarks>
        private static bool SamplesTileDataSection(IList<(long Start, long Length)> windows,
            long dataSectionStart, long dataSize)
        {
            if (windows == null || windows.Count == 0 || dataSize <= 0)
            {
                return false;
            }

            long dataSectionEnd = dataSectionStart + dataSize;
            long previousEnd = dataSectionStart;

            for (int i = 0; i < windows.Count; i++)
            {
                long start = windows[i].Start;
                long length = windows[i].Length;

                if (length < 0)
                {
                    return false;
                }

                // The first sample begins the section; later ones begin where the previous one ended.
                if (start != previousEnd)
                {
                    // A gap is only acceptable as writer alignment, and it may not push a sample out of the section.
                    long gap = start - previousEnd;
                    if (gap < 0 || gap >= LegacySampleAlignment || start >= dataSectionEnd)
                    {
                        return false;
                    }
                }

                long end = start + length;
                if (end > dataSectionEnd)
                {
                    return false;
                }

                previousEnd = end;
            }

            // The last sample has to reach the end, allowing the same one-unit rounding.
            return dataSectionEnd - previousEnd <= LegacySampleAlignment;
        }

        /// <summary>
        /// Checks the parsed legacy sample windows against the data block the main header declares.
        /// </summary>
        /// <param name="path">Decrypted copy.</param>
        /// <param name="offset">Offset of the FSB container inside the copy.</param>
        /// <param name="root">Root the legacy parser filled with one node per declared sample.</param>
        /// <returns><c>true</c> when every window fits the data block and the lengths account for its size.</returns>
        /// <remarks>
        /// The bounds are the ones the parser itself works with: a window has to start at or after the first sample's
        /// data and end inside the block, and the block may be longer than the summed sample lengths by the per-sample
        /// 0x20 alignment the parser applies plus the tail padding a writer may add. Only the header field is read
        /// here; every sample value comes from the parse that already happened.
        /// </remarks>
        private static bool IsLegacyDataConsistent(string path, long offset, TreeNode root)
        {
            var first = root.Nodes[0].Tag as AudioDataNode;
            if (first == null)
            {
                return false;
            }

            // The first sample always starts the data block: the parser begins its data pointer there.
            long dataBlockStart = first.CachedAudio.DataOffset;
            long declaredDataSize;
            long availableDataSize;

            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (dataBlockStart <= 0 || offset < 0 || offset + LegacyDataSizeOffset + 4 > stream.Length)
                {
                    return false;
                }

                byte[] field = new byte[4];
                stream.Seek(offset + LegacyDataSizeOffset, SeekOrigin.Begin);
                if (stream.Read(field, 0, field.Length) != field.Length)
                {
                    return false;
                }

                declaredDataSize = BitConverter.ToInt32(field, 0);
                availableDataSize = stream.Length - offset - dataBlockStart;
            }

            if (declaredDataSize <= 0 || availableDataSize <= 0)
            {
                return false;
            }

            // An archive that does not store the trailing padding the header counts leaves the declared block longer
            // than the file; the parser clamps that case, so the check compares against the clamped size as well.
            long dataSize = Math.Min(declaredDataSize, availableDataSize);
            var windows = new List<(long Start, long Length)>(root.Nodes.Count);

            foreach (TreeNode node in root.Nodes)
            {
                var audio = node.Tag as AudioDataNode;
                if (audio == null)
                {
                    return false;
                }

                AudioInfo info = audio.CachedAudio;

                // Bounds chosen to reject random table bytes without excluding a known layout: 0 is a legal "use the
                // default" value for the rate, and a writer may leave the loop end at or past the sample count (the
                // parser keeps it unclamped), so neither is treated as evidence against the key.
                if (info.Frequency < 0 || info.Frequency > MaxLegacySampleFrequency
                    || info.Channels < 1 || info.Channels > MaxLegacySampleChannels)
                {
                    return false;
                }

                if (info.DataOffset < dataBlockStart
                    || (long)info.DataOffset + info.DataLength > dataBlockStart + dataSize)
                {
                    return false;
                }

                // FSOUND_DUPLICATE reuses the previous entry's data and does not advance the data pointer, so it adds
                // no window of its own to the tiling run.
                bool duplicate = info.Index > 0 && ((uint)info.Mode & Fsb1DuplicateFlag) != 0;
                if (!duplicate)
                {
                    windows.Add((info.DataOffset, info.DataLength));
                }
            }

            // Same rule as FSB1 and FSB5: the sample windows have to tile the data section.
            return SamplesTileDataSection(windows, dataBlockStart, dataSize);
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
        /// does not survive the probe does not prove the keyword wrong. A copy is filed under a key that carries the
        /// resolved path, the container length, its write time and a digest of the keyword, so it is reused only while
        /// the container still holds the same bytes and the same keyword is asked for. Cached copies are removed by
        /// ResetEncryptedSession, by the sweep of a container whose contents changed, and by the process-exit hook for
        /// whatever is left.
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
            string fullSourcePath;
            long sourceLength;
            long sourceWriteTicks;
            string cacheKey = BuildDecryptedCacheKey(sourcePath, password, out fullSourcePath, out sourceLength,
                out sourceWriteTicks);
            int generation;

            // Only the lookup happens under the lock. The decryption below reads and transforms the whole container,
            // and keeping that inside the lock serialised every file of the process: a search over hundreds of banks
            // ran one container at a time while the other workers waited.
            lock (DecryptedCacheLock)
            {
                DecryptedCacheEntry cached;
                if (DecryptedFiles.TryGetValue(cacheKey, out cached))
                {
                    // The copy is only reused for the exact contents it was made from: a container that was rewritten
                    // in place answers with the copy of its previous contents otherwise.
                    if (File.Exists(cached.Path)
                        && cached.SourceLength == sourceLength
                        && cached.SourceWriteTicks == sourceWriteTicks)
                    {
                        decryptedPath = cached.Path;
                        return true;
                    }

                    // A copy of another content or one that left the temp folder is dropped with its entry, and the
                    // container is decrypted again below.
                    DecryptedFiles.Remove(cacheKey);
                    _decryptedCacheBytes -= cached.Size;
                    TryDeleteFile(cached.Path);
                }

                // This container is decrypted again, so the copies of its previous contents are swept as well: they
                // are filed under a key that is no longer produced, and would stay in the map with their plaintext in
                // the temp folder for the rest of the session.
                RemoveStaleDecryptedCopies(fullSourcePath, sourceLength, sourceWriteTicks);

                generation = _decryptedSessionGeneration;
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
                // FMOD bank containers keep the FSB payload encrypted in place.
                // We stream-decrypt the "SND " chunk in 64KB chunks directly into a temporary file
                // without whole-file buffering, avoiding LOH allocation and supporting files of any size.
                long payloadStart;
                if (!TryDecryptBankPayloadStreaming(sourcePath, password, token, out decryptedFile, out payloadStart))
                {
                    return false;
                }

                System.Diagnostics.Debug.WriteLine(
                    $"TryDecryptFsbFile: decrypted the bank payload of '{sourcePath}'.");
            }

            if (decryptedFile == null)
            {
                return false;
            }

            return PublishDecrypted(cacheKey, fullSourcePath, sourceLength, sourceWriteTicks, decryptedFile, generation,
                out decryptedPath);
        }

        #endregion
        #region Storage Failure Classification & Formatting
        /// <summary>
        /// Returns whether an exception came from writing the decrypted copy rather than from a wrong keyword.
        /// </summary>
        /// <param name="ex">The exception to classify.</param>
        /// <returns><c>true</c> for file-system failures that must not be reported as a rejected key.</returns>
        private static bool IsDecryptionStorageFailure(Exception ex)
        {
            return ex is IOException || ex is UnauthorizedAccessException || ex is PathTooLongException;
        }

        /// <summary>
        /// Records a storage failure so the caller can report it instead of treating the key as wrong.
        /// </summary>
        /// <param name="sourcePath">The container whose copy could not be written.</param>
        /// <param name="ex">The failure that occurred.</param>
        private static void NoteDecryptionStorageFailure(string sourcePath, Exception ex)
        {
            _decryptionStorageFailure = string.Format(
                "Could not write the decrypted copy of '{0}': {1}",
                Path.GetFileName(sourcePath),
                ex.Message);
            System.Diagnostics.Debug.WriteLine("FsbCrypt: " + _decryptionStorageFailure);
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
                // A storage failure is not a rejected keyword: report it separately so the caller can stop and
                // tell the user what actually happened instead of asking for the password again.
                if (IsDecryptionStorageFailure(ex))
                {
                    NoteDecryptionStorageFailure(sourcePath, ex);
                }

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
        #region Temp Directory Management
        /// <summary>
        /// Returns the directory used for temporary decrypted audio files.
        /// </summary>
        private static string GetTempDirectory()
        {
            return Path.GetTempPath();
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
        /// <param name="extension">The file extension, defaulting to ".fsb".</param>
        /// <returns>The path, or <c>null</c> when the temp folder is unavailable.</returns>
        private static string CreateDecryptedTempPath(string extension = ".fsb")
        {
            try
            {
                return Path.Combine(GetTempDirectory(), "fsbdec_" + Guid.NewGuid().ToString("N") + extension);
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
            string path = Path.Combine(GetTempDirectory(), "fsbdec_" + Guid.NewGuid().ToString("N") + ".fsb");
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
        /// <param name="cacheKey">Session cache key the copy is filed under.</param>
        /// <param name="sourcePath">Full path of the container the copy was made from.</param>
        /// <param name="sourceLength">Length of that container when the copy was made, in bytes.</param>
        /// <param name="sourceWriteTicks">Last write time of that container when the copy was made, in UTC ticks.</param>
        /// <param name="decryptedFile">Decrypted copy to publish.</param>
        /// <param name="generation">Session generation the decryption started in.</param>
        /// <param name="decryptedPath">Receives the cached path.</param>
        /// <returns><c>true</c> when a copy is available.</returns>
        /// <remarks>
        /// A copy whose decryption started before a reset is dropped instead of published: the reset cleared the map
        /// and deleted what it held, so an insert afterwards would leave that plaintext in the temp folder for the
        /// rest of the process. The source identity is stored with the copy, because the key of an entry can only be
        /// matched against the key of a later call, not against the contents the copy was made from.
        /// </remarks>
        private static bool PublishDecrypted(string cacheKey, string sourcePath, long sourceLength,
            long sourceWriteTicks, string decryptedFile, int generation, out string decryptedPath)
        {
            long size = GetCachedFileSize(decryptedFile);

            lock (DecryptedCacheLock)
            {
                if (generation != _decryptedSessionGeneration)
                {
                    TryDeleteFile(decryptedFile);
                    decryptedPath = null;
                    return false;
                }

                DecryptedCacheEntry existing;
                if (DecryptedFiles.TryGetValue(cacheKey, out existing))
                {
                    if (File.Exists(existing.Path))
                    {
                        // Another worker finished the same container first; the extra copy is dropped.
                        TryDeleteFile(decryptedFile);
                        decryptedPath = existing.Path;
                        return true;
                    }

                    // The cached copy is gone from the temp folder, so its slot is replaced and its bytes released.
                    _decryptedCacheBytes -= existing.Size;
                }

                var entry = new DecryptedCacheEntry
                {
                    Key = cacheKey,
                    Path = decryptedFile,
                    Size = size,
                    SourcePath = sourcePath,
                    SourceLength = sourceLength,
                    SourceWriteTicks = sourceWriteTicks
                };
                DecryptedFiles[cacheKey] = entry;
                DecryptedFileOrder.Enqueue(entry);
                _decryptedCacheBytes += size;
                ReportDecryptedCachePressure();

                // Only the most recent copies are kept in the insertion order, so a long session cannot accumulate one
                // slot per decrypted copy.
                while (DecryptedFileOrder.Count > MaxDecryptedFileOrderSlots)
                {
                    DecryptedFileOrder.Dequeue();
                }

                RegisterDecryptedCleanup();
                decryptedPath = decryptedFile;
                return true;
            }
        }

        /// <summary>
        /// Reads the size a decrypted copy contributes to the cache ceiling.
        /// </summary>
        /// <param name="path">Decrypted copy.</param>
        /// <returns>The file length, or 0 when it cannot be read.</returns>
        private static long GetCachedFileSize(string path)
        {
            try
            {
                var info = new FileInfo(path);
                return info.Exists ? info.Length : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        /// <summary>
        /// Reports the plaintext the session is holding once it passes the threshold.
        /// </summary>
        /// <remarks>
        /// The caller holds <see cref="DecryptedCacheLock"/>. Nothing is evicted: an entry in this cache is the file
        /// the loaded tree points at for the rest of the session, and no code in this file can tell whether a copy is
        /// still referenced there, so dropping one would turn a later extract or playback of that container into a
        /// missing-file failure. The accounting and the insertion order make the growth visible instead.
        /// Copies are released by <see cref="ResetEncryptedSession"/> and at process exit.
        /// </remarks>
        private static void ReportDecryptedCachePressure()
        {
            if (_decryptedCacheBytes <= MaxDecryptedCacheBytes)
            {
                return;
            }

            if (_decryptedCacheCeilingReported)
            {
                return;
            }

            _decryptedCacheCeilingReported = true;
            System.Diagnostics.Debug.WriteLine(
                $"FsbCrypt: the session is holding {_decryptedCacheBytes / (1024 * 1024)} MB of decrypted copies in the temp folder.");
            ReportDecryptedFileOrder();
        }

        /// <summary>
        /// Reports which copies have been queued the longest and drains the insertion order.
        /// </summary>
        /// <remarks>
        /// The caller holds <see cref="DecryptedCacheLock"/>. Every slot is dropped from the queue as it is visited, so
        /// the queue is consumed rather than left to grow. A slot whose entry is no longer the one the dictionary maps
        /// is skipped: its copy left the cache on a replacement or a reset, and the instance comparison is what keeps
        /// a live copy that reused the key from being reported as ancient.
        /// </remarks>
        private static void ReportDecryptedFileOrder()
        {
            const int ReportedCount = 5;

            var earliest = new List<DecryptedCacheEntry>();
            while (DecryptedFileOrder.Count > 0)
            {
                DecryptedCacheEntry entry = DecryptedFileOrder.Dequeue();
                DecryptedCacheEntry current;
                if (!DecryptedFiles.TryGetValue(entry.Key, out current) || !ReferenceEquals(current, entry))
                {
                    continue;
                }

                if (earliest.Count < ReportedCount)
                {
                    earliest.Add(entry);
                }
            }

            if (earliest.Count == 0)
            {
                return;
            }

            var report = new StringBuilder();
            foreach (DecryptedCacheEntry entry in earliest)
            {
                if (report.Length > 0)
                {
                    report.Append(", ");
                }

                report.Append(entry.Size / (1024 * 1024)).Append(" MB from '")
                    .Append(Path.GetFileName(entry.SourcePath)).Append('\'');
            }

            System.Diagnostics.Debug.WriteLine(
                $"FsbCrypt: {DecryptedFiles.Count} decrypted copies are cached; the copies queued longest are {report}.");
        }

        #endregion
        #region Stale Cache Copy Sweeps
        /// <summary>
        /// Drops and deletes the cached copies of a container whose contents changed.
        /// </summary>
        /// <param name="sourcePath">Full path of the container that was read again.</param>
        /// <param name="sourceLength">Current length of that container, in bytes.</param>
        /// <param name="sourceWriteTicks">Current last write time of that container, in UTC ticks.</param>
        /// <remarks>
        /// The caller holds <see cref="DecryptedCacheLock"/>. The cache key carries the source identity, so a copy of
        /// an earlier content of the same container can no longer be looked up by its own key: its entry would stay in
        /// the map, and its plaintext in the temp folder, for the rest of the session.
        /// </remarks>
        private static void RemoveStaleDecryptedCopies(string sourcePath, long sourceLength, long sourceWriteTicks)
        {
            if (string.IsNullOrEmpty(sourcePath) || DecryptedFiles.Count == 0)
            {
                return;
            }

            List<string> staleKeys = null;
            List<string> stalePaths = null;
            foreach (KeyValuePair<string, DecryptedCacheEntry> pair in DecryptedFiles)
            {
                DecryptedCacheEntry entry = pair.Value;
                if (entry.SourceLength == sourceLength && entry.SourceWriteTicks == sourceWriteTicks)
                {
                    continue;
                }

                if (!string.Equals(entry.SourcePath, sourcePath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (staleKeys == null)
                {
                    staleKeys = new List<string>();
                    stalePaths = new List<string>();
                }

                staleKeys.Add(pair.Key);
                stalePaths.Add(entry.Path);
                _decryptedCacheBytes -= entry.Size;
            }

            if (staleKeys == null)
            {
                return;
            }

            foreach (string key in staleKeys)
            {
                DecryptedFiles.Remove(key);
            }

            foreach (string path in stalePaths)
            {
                TryDeleteFile(path);
            }
        }

        #endregion
        #region Streaming Bank Payload Decrypt
        /// <summary>
        /// Streams and decrypts the encrypted FSB payload of an FMOD bank container into a temporary file.
        /// </summary>
        /// <param name="sourcePath">Container file path.</param>
        /// <param name="password">Password to try.</param>
        /// <param name="token">Cancellation token; cancelling abandons the attempt.</param>
        /// <param name="decryptedFile">Receives the path to the decrypted temporary container.</param>
        /// <param name="dataStart">Receives the offset the decrypted payload was validated at.</param>
        /// <returns><c>true</c> when the payload decrypted into a valid FSB container.</returns>
        private static bool TryDecryptBankPayloadStreaming(string sourcePath, string password, CancellationToken token,
            out string decryptedFile, out long dataStart)
        {
            decryptedFile = null;
            dataStart = 0;

            try
            {
                using (FileStream fs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var reader = new BinaryReader(fs))
                {
                    if (fs.Length < 20)
                    {
                        return false;
                    }

                    byte[] head = reader.ReadBytes(12);
                    if (head.Length < 12 || head[0] != (byte)'R' || head[1] != (byte)'I'
                        || head[2] != (byte)'F' || head[3] != (byte)'F')
                    {
                        return false;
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

                        long size = BitConverter.ToUInt32(chunk, 4);
                        if (size == 0 || offset + 8 + size > fs.Length)
                        {
                            break;
                        }

                        if (chunk[0] == (byte)'S' && chunk[1] == (byte)'N'
                            && chunk[2] == (byte)'D' && chunk[3] == (byte)' ')
                        {
                            long chunkDataStart = offset + 8;
                            long payloadEnd = chunkDataStart + size;
                            long payloadStart = chunkDataStart;

                            // A mixed bank can carry plaintext FSB chunks alongside the encrypted one. Skip the
                            // plaintext chunks: feeding one to the decryptor made every such bank fail.
                            fs.Seek(chunkDataStart, SeekOrigin.Begin);
                            byte[] chunkSignature = reader.ReadBytes(4);
                            if (chunkSignature.Length == 4
                                && chunkSignature[0] == (byte)'F'
                                && chunkSignature[1] == (byte)'S'
                                && chunkSignature[2] == (byte)'B'
                                && chunkSignature[3] >= (byte)'1'
                                && chunkSignature[3] <= (byte)'5')
                            {
                                offset += 8 + size + (size & 1);
                                continue;
                            }

                            const int ZeroScanChunkSize = 4096;
                            byte[] zeroBuffer = new byte[ZeroScanChunkSize];
                            bool foundNonZero = false;
                            while (payloadStart < payloadEnd && !foundNonZero)
                            {
                                int toRead = (int)Math.Min(ZeroScanChunkSize, payloadEnd - payloadStart);
                                fs.Seek(payloadStart, SeekOrigin.Begin);
                                int read = fs.Read(zeroBuffer, 0, toRead);
                                if (read <= 0) break;
                                for (int i = 0; i < read; i++)
                                {
                                    if (zeroBuffer[i] != 0)
                                    {
                                        payloadStart += i;
                                        foundNonZero = true;
                                        break;
                                    }
                                }
                                if (!foundNonZero)
                                {
                                    payloadStart += read;
                                }
                            }

                            int candidateCount = payloadStart == chunkDataStart ? 1 : 2;

                            for (int algorithm = 0; algorithm < 2; algorithm++)
                            {
                                for (int candidateIndex = 0; candidateIndex < candidateCount; candidateIndex++)
                                {
                                    if (token.IsCancellationRequested)
                                    {
                                        return false;
                                    }

                                    long candidateStart = candidateIndex == 0 ? payloadStart : chunkDataStart;
                                    long totalPayloadLen = payloadEnd - candidateStart;
                                    if (totalPayloadLen < 0x20)
                                    {
                                        continue;
                                    }

                                    const int ProbeBufferSize = 4096;
                                    int probeLength = (int)Math.Min(ProbeBufferSize, totalPayloadLen);
                                    byte[] probe = new byte[probeLength];
                                    fs.Seek(candidateStart, SeekOrigin.Begin);
                                    int probeRead = fs.Read(probe, 0, probeLength);
                                    if (probeRead < probeLength)
                                    {
                                        continue;
                                    }

                                    int probeKeyPosition = 0;
                                    CryptFsbBuffer(probe, 0, probeLength, password, algorithm, ref probeKeyPosition);

                                    if (!LooksLikeFsbContainer(probe, 0, false))
                                    {
                                        continue;
                                    }

                                    string candidateFile = CreateDecryptedTempPath(".bank");
                                    if (candidateFile == null)
                                    {
                                        return false;
                                    }

                                    bool streamSuccess = false;
                                    try
                                    {
                                        using (FileStream srcStream = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                                        using (FileStream dstStream = new FileStream(candidateFile, FileMode.Create, FileAccess.Write, FileShare.None))
                                        {
                                            const int StreamChunkSize = 65536;
                                            byte[] streamBuffer = new byte[StreamChunkSize];

                                            long currentPos = 0;
                                            while (currentPos < candidateStart)
                                            {
                                                if (token.IsCancellationRequested) break;
                                                int toRead = (int)Math.Min(StreamChunkSize, candidateStart - currentPos);
                                                int read = srcStream.Read(streamBuffer, 0, toRead);
                                                if (read <= 0) break;
                                                dstStream.Write(streamBuffer, 0, read);
                                                currentPos += read;
                                            }

                                            int keyPosition = 0;
                                            while (currentPos < payloadEnd)
                                            {
                                                if (token.IsCancellationRequested) break;
                                                int toRead = (int)Math.Min(StreamChunkSize, payloadEnd - currentPos);
                                                int read = srcStream.Read(streamBuffer, 0, toRead);
                                                if (read <= 0) break;
                                                CryptFsbBuffer(streamBuffer, 0, read, password, algorithm, ref keyPosition);
                                                dstStream.Write(streamBuffer, 0, read);
                                                currentPos += read;
                                            }

                                            long fileLength = srcStream.Length;
                                            while (currentPos < fileLength)
                                            {
                                                if (token.IsCancellationRequested) break;
                                                int toRead = (int)Math.Min(StreamChunkSize, fileLength - currentPos);
                                                int read = srcStream.Read(streamBuffer, 0, toRead);
                                                if (read <= 0) break;
                                                dstStream.Write(streamBuffer, 0, read);
                                                currentPos += read;
                                            }

                                            dstStream.Flush(true);
                                            streamSuccess = !token.IsCancellationRequested && currentPos == fileLength;
                                        }
                                    }
                                    catch (Exception ex)
                                    {
                                        // Disk full/quota/ACL is not a wrong keyword; keep it for the caller.
                                        if (IsDecryptionStorageFailure(ex))
                                        {
                                            NoteDecryptionStorageFailure(sourcePath, ex);
                                        }

                                        System.Diagnostics.Debug.WriteLine($"TryDecryptBankPayloadStreaming error: {ex.Message}");
                                        streamSuccess = false;
                                    }

                                    if (!streamSuccess)
                                    {
                                        TryDeleteFile(candidateFile);
                                        continue;
                                    }

                                    if (IsConsistentContainer(candidateFile, candidateStart))
                                    {
                                        decryptedFile = candidateFile;
                                        dataStart = candidateStart;
                                        return true;
                                    }

                                    TryDeleteFile(candidateFile);
                                }
                            }

                            return false;
                        }

                        offset += 8 + size + (size & 1L);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TryDecryptBankPayloadStreaming cannot read '{sourcePath}': {ex.Message}");
                return false;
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
                    foreach (DecryptedCacheEntry entry in DecryptedFiles.Values)
                    {
                        try
                        {
                            if (File.Exists(entry.Path))
                            {
                                File.Delete(entry.Path);
                            }
                        }
                        catch (Exception)
                        {
                            // A leftover file in the temp directory is harmless.
                        }
                    }

                    DecryptedFiles.Clear();
                    DecryptedFileOrder.Clear();
                    _decryptedCacheBytes = 0;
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
        /// directory. Copies older than a day are removed here, and the sweep runs both when this session registers its
        /// first copy and on every <see cref="ResetEncryptedSession"/>, so a session that never decrypts anything still
        /// clears what a previous run left behind. A copy of this session is never removed, but a copy of another
        /// running instance is protected only by its age: once it is older than a day the sweep deletes it too unless
        /// the delete fails because the file is still in use.
        /// </remarks>
        private static void CleanupStaleDecryptedFiles()
        {
            HashSet<string> livePaths = null;
            lock (DecryptedCacheLock)
            {
                if (DecryptedFiles.Count > 0)
                {
                    livePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (DecryptedCacheEntry entry in DecryptedFiles.Values)
                    {
                        livePaths.Add(entry.Path);
                    }
                }
            }

            try
            {
                foreach (string stalePath in Directory.GetFiles(GetTempDirectory(), "fsbdec_*.*"))
                {
                    try
                    {
                        // A copy that is still filed in this session is in use by the loaded tree, so it is left
                        // alone even when it is old.
                        if (livePaths != null && livePaths.Contains(stalePath))
                        {
                            continue;
                        }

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

        #endregion
        #region Session State
        /// <summary>
        /// The last storage failure (disk full, quota, ACL, path limit) seen while writing a decrypted copy. It is
        /// kept separate from "wrong keyword" so the caller reports the real cause instead of asking for the
        /// password again.
        /// </summary>
        private static string _decryptionStorageFailure;

        /// <summary>Gets the last storage failure message, or <c>null</c> when no copy failed for that reason.</summary>
        internal static string LastDecryptionStorageFailure
        {
            get { return _decryptionStorageFailure; }
        }

        /// <summary>Whether the current <see cref="FsbPassword"/> actually opened a container already.</summary>
        private static bool _passwordConfirmed;

        /// <summary>Whether the encrypted-file dialog was already answered in this session.</summary>
        private static bool _batchDone;

        /// <summary>Keyword the dialog produced for each container.</summary>
        private static readonly Dictionary<string, string> BatchKeys =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Containers that were already listed in a keyword dialog. They are not listed a second time, which is what
        /// keeps a cancelled batch from asking about the same rows again.
        /// </summary>
        private static readonly HashSet<string> BatchAttempted =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        #endregion
        #region Decrypted Cache Keying
        /// <summary>
        /// Builds the session cache key for a decrypted container.
        /// </summary>
        /// <param name="sourcePath">The encrypted container path. Must not be null.</param>
        /// <param name="password">The password the container was decrypted with. Can be null.</param>
        /// <param name="fullSourcePath">Receives the resolved container path the key was built from.</param>
        /// <param name="sourceLength">Receives the container length the key was built with, in bytes.</param>
        /// <param name="sourceWriteTicks">Receives the container write time the key was built with, in UTC ticks.</param>
        /// <returns>A key that identifies the (path, contents, password) triple without holding the password in clear text.</returns>
        /// <remarks>
        /// The key has to distinguish passwords, otherwise a cached result for a wrong keyword would be reused. A
        /// SHA-256 digest of the password preserves that distinction while keeping the plain-text keyword out of the
        /// long-lived dictionary. The path is resolved first, so the spellings that name one file - a relative path, a
        /// "." segment, another casing - answer with one key instead of a copy each, and the length and write time are
        /// part of it so a container that was rewritten in place does not keep answering with the plaintext of its
        /// previous contents. The value is opaque to the caller: it is only used as a dictionary key.
        /// </remarks>
        private static string BuildDecryptedCacheKey(string sourcePath, string password, out string fullSourcePath,
            out long sourceLength, out long sourceWriteTicks)
        {
            try
            {
                fullSourcePath = Path.GetFullPath(sourcePath);
            }
            catch (Exception)
            {
                // A path the framework cannot resolve is used as it was given: it still identifies the file as well
                // as the caller named it, and the identity below qualifies it.
                fullSourcePath = sourcePath;
            }

            // Resolving the path and reading the file's identity are what keep the key tied to the contents the copy
            // was made from; a file that cannot be interrogated reports no identity, which keeps its key stable
            // instead of failing the caller, and the decryption that follows reports the real reason.
            TryReadFileIdentity(fullSourcePath, out sourceLength, out sourceWriteTicks);

            string identity = fullSourcePath + "\n" + sourceLength + "\n" + sourceWriteTicks;
            if (string.IsNullOrEmpty(password))
            {
                return identity + "\n";
            }

            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(password));
                return identity + "\n" + Convert.ToBase64String(digest);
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
                _passwordConfirmed = false;
                _decryptionStorageFailure = null;
                BatchKeys.Clear();
                BatchAttempted.Clear();
                FsbPassword = null;
            }

            // The decrypted copies of the previous session are removed here rather than at process exit: they are
            // plain-text game audio in the shared temp folder, and a session that crashed used to leave them for up
            // to a day. The generation is bumped together with the clear, so a decrypt that is still inside
            // TryDecryptFsbFile cannot publish into the map that was just emptied.
            List<string> staleFiles;
            lock (DecryptedCacheLock)
            {
                _decryptedSessionGeneration++;
                staleFiles = new List<string>();

                foreach (DecryptedCacheEntry entry in DecryptedFiles.Values)
                {
                    staleFiles.Add(entry.Path);
                }

                DecryptedFiles.Clear();
                DecryptedFileOrder.Clear();
                _decryptedCacheBytes = 0;
                _decryptedCacheCeilingReported = false;
            }

            foreach (string path in staleFiles)
            {
                TryDeleteFile(path);
            }

            // A reset is the one point every load passes through, so the sweep of the previous runs belongs here as
            // well: the registration path only runs for a session that decrypts something, which left the plaintext of
            // a crashed run in the temp folder until the next one did.
            CleanupStaleDecryptedFiles();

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
        /// <param name="token">Cancellation token; cancelling abandons the batch and the automatic search.</param>
        public static void ResolveEncryptedContainers(IEnumerable<string> loadedPaths,
            CancellationToken token = default(CancellationToken))
        {
            List<string> candidates;

            lock (PasswordLock)
            {
                // The batch of this load has been claimed and may still be running. A later trigger is a new set of
                // files.
                if (_batchDone)
                {
                    return;
                }

                candidates = CollectEncryptedCandidates(loadedPaths, token);
                _batchDone = true;
            }

            if (token.IsCancellationRequested)
            {
                return;
            }

            // The dialog (and the headless automatic search) runs outside PasswordLock on purpose. AskEncryptionBatch
            // blocks on the UI thread with Invoke + ShowDialog, and the UI thread also takes PasswordLock during a
            // load; holding it across that wait is what could deadlock the two against each other. The batch result is
            // merged back under the lock by RunEncryptionBatch itself.
            if (candidates.Count > 0)
            {
                RunEncryptionBatch(candidates, token);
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
        #region Keyword Search Budgets
        /// <summary>
        /// Wall-clock budget of the full-decryption stage of one keyword search.
        /// </summary>
        /// <remarks>
        /// One attempt reads and validates the whole container, so a candidate list of tens of thousands of entries
        /// costs hours on a large bank once the probe cannot reject anything. When the budget runs out the search
        /// reports that it did not finish and returns, instead of holding the caller for the rest of the list.
        /// </remarks>
        private static readonly TimeSpan FullDecryptionBudget = TimeSpan.FromSeconds(60);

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

            // A full attempt decrypts the whole container and walks its sample table, which is far too much work
            // for a candidate list this size; the payload's leading bytes decide first. When the payload is blank
            // for the whole probe window the leading bytes cannot decide anything, so the probe is kept as a
            // pre-filter instead of being dropped: a bounded number of the candidates it rejects still reach the
            // structural validators, so a container whose payload really is blank is found as well, while the bulk
            // of the list costs no more than the header test.
            int probeFailuresAllowed = inconclusive ? MaxInconclusiveProbeFailures : 0;
            List<string> keys = DiscoverEncryptionKeys(path, probe, includeFolder, token);

            // The budget covers the attempts only: collecting the candidates is bounded by its own scan limits.
            var budget = System.Diagnostics.Stopwatch.StartNew();
            int attempts = 0;

            foreach (string candidate in keys)
            {
                if (token.IsCancellationRequested)
                {
                    return false;
                }

                if (!MatchesKeyProbe(probe, candidate))
                {
                    if (probeFailuresAllowed <= 0)
                    {
                        continue;
                    }

                    probeFailuresAllowed--;
                }

                // The full decryption stage is bounded by absolute time, not by the number of candidates: the
                // attempt below reads and validates the whole container, so the rest of an inconclusive list would
                // otherwise keep the caller busy for hours.
                if (budget.Elapsed > FullDecryptionBudget)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"FsbCrypt: no keyword for '{path}' was found within the search budget " +
                        $"({FullDecryptionBudget.TotalSeconds:0} s, {attempts} full attempts); the search stopped early.");
                    return false;
                }

                attempts++;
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
        /// <param name="token">Cancellation token; checked once per listed file.</param>
        /// <returns>The candidate paths.</returns>
        /// <remarks>
        /// The caller holds <see cref="PasswordLock"/>. Containers that already went through a dialog are skipped, and
        /// every remaining one is listed, so a folder is answered in one dialog instead of one dialog per re-trigger.
        /// </remarks>
        private static List<string> CollectEncryptedCandidates(IEnumerable<string> loadedPaths,
            CancellationToken token)
        {
            var candidates = new List<string>();
            if (loadedPaths == null)
            {
                return candidates;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in loadedPaths)
            {
                // Probing a file reads it, so a cancelled load stops probing instead of listing the rest.
                if (token.IsCancellationRequested)
                {
                    break;
                }

                if (string.IsNullOrEmpty(file) || !seen.Add(file) || BatchAttempted.Contains(file))
                {
                    continue;
                }

                if (LooksLikeEncryptedContainer(file))
                {
                    candidates.Add(file);
                }
            }

            // Every container is listed. Capping the list made a folder with more banks than the cap ask about them
            // in several rounds, one dialog per re-trigger, which is exactly what the batch is meant to avoid.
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
        /// <param name="token">Cancellation token; cancelling abandons the automatic search.</param>
        /// <returns>The map of keywords, or <c>null</c> when the user cancelled.</returns>
        private static Dictionary<string, string> AskEncryptionBatch(List<string> pending, List<string> rejected,
            CancellationToken token)
        {
            if (KeyPromptProvider != null)
            {
                // A null result is the user cancelling the dialog. Returning it here stops the batch; falling
                // through to the headless search below would ignore the cancel and scan the whole folder.
                return KeyPromptProvider.PromptEncryptionBatch(pending, rejected);
            }

            var owner = GetSafeOwnerForm();
            if (owner != null)
            {
                Dictionary<string, string> result = null;
                try
                {
                    owner.Invoke((Action)(() =>
                    {
                        using (var form = new FsbEncryptionBatchForm(pending, rejected))
                        {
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
                    return result;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("AskEncryptionBatch: dialog failed: " + ex.Message);
                    return null;
                }
            }

            // Headless callers have no window, so the automatic search stands in for the dialog.
            var automatic = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in pending)
            {
                if (token.IsCancellationRequested)
                {
                    return automatic;
                }

                string keyword;
                if (TryFindKeyword(file, token, out keyword)
                    || TryFindKeywordWithFolder(file, token, out keyword))
                {
                    automatic[file] = keyword;
                }
            }

            return automatic;
        }

        /// <summary>
        /// Lists every encrypted container once, applies the keywords per file and re-opens the dialog with the
        /// files that still could not be opened.
        /// </summary>
        /// <param name="candidates">Containers that need a keyword.</param>
        /// <param name="token">Cancellation token; cancelling abandons the batch.</param>
        private static void RunEncryptionBatch(List<string> candidates, CancellationToken token)
        {
            const int MaxPasses = 3;

            if (candidates == null || candidates.Count == 0)
            {
                return;
            }

            List<string> pending = candidates;
            List<string> rejected = new List<string>();
            bool suppliedAny = false;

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
                Dictionary<string, string> answers = AskEncryptionBatch(pending, rejected, token);
                if (answers == null || token.IsCancellationRequested)
                {
                    // The dialog was closed. The batch stays answered for this load: reopening it later would ask
                    // about a file set the user has already dismissed, which is what made the dialog come back one
                    // group at a time. A new load calls ResetEncryptedSession and asks fresh.
                    return;
                }

                var stillFailing = new List<string>();
                var newRejected = new List<string>();
                int supplied = 0;

                foreach (string file in pending)
                {
                    // Applying one keyword decrypts a whole container, so a cancelled load stops here too.
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    // A storage failure makes every remaining attempt fail the same way; stop the batch and let
                    // the real cause reach the caller instead of marking these files as rejected keywords.
                    if (!string.IsNullOrEmpty(LastDecryptionStorageFailure))
                    {
                        Utilities.RecordDiagnostic(LastDecryptionStorageFailure);
                        return;
                    }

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
                    suppliedAny = true;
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

            // Nothing closed the remaining containers. The dialog itself already reports this per row, so the guidance
            // box only appears when the user actually supplied keywords and they all failed - not on a plain cancel.
            if (pending.Count > 0 && suppliedAny)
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
            ShowEncryptionHelp(sourcePath, null);
        }

        /// <summary>
        /// Explains what to do when no keyword opens the container, owned by the window that asked for it.
        /// </summary>
        /// <param name="sourcePath">Container that could not be opened.</param>
        /// <param name="owner">
        /// Window the box belongs to, or <c>null</c> to use the main window. The batch dialog passes itself: it is
        /// modal over a disabled main window, and a box owned by that disabled window could appear behind the dialog
        /// or refuse input.
        /// </param>
        public static void ShowEncryptionHelp(string sourcePath, System.Windows.Forms.IWin32Window owner)
        {
            const string message =
                "The keyword for this container could not be found automatically, and no entered keyword opened it.\n\n" +
                "Add the whole game folder instead of the audio file alone:\n" +
                "  - Drag the game folder (the folder that contains the game executable and the *_Data folder) into the window, or\n" +
                "  - Use File > Open Folder... (Ctrl+Shift+O) and select it.\n\n" +
                "If the automatic search still fails, this container uses a variant the program does not implement.\n" +
                "Please report it here:\n" +
                "https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues";

            if (KeyPromptProvider != null)
            {
                KeyPromptProvider.NotifyEncryptedContainerFailed(message, sourcePath);
                return;
            }

            try
            {
                System.Windows.Forms.Form ownerForm = GetSafeOwnerForm(owner);
                if (ownerForm == null || ownerForm.IsDisposed)
                {
                    System.Diagnostics.Debug.WriteLine("Encrypted container could not be opened: " + sourcePath);
                    return;
                }

                ownerForm.Invoke((Action)(() =>
                {
                    System.Windows.Forms.MessageBox.Show(ownerForm, message,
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

                // A cancelled scan is not a scan of this folder, so it must not answer later searches with the
                // partial key list it produced before the token was observed.
                if (!token.IsCancellationRequested)
                {
                    StoreFolderCandidates(cacheKey, writeTicks, keys);
                }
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

            // One dialog lists every loaded encrypted container; anything left failing comes back in the next pass.
            // The batch is decided under the lock but RUN outside it: RunEncryptionBatch shows a modal dialog through
            // the UI thread's Invoke, and the UI thread takes PasswordLock during a load, so holding it across the
            // dialog is what could deadlock the two against each other.
            //
            // This is only a fallback for a container that reaches analysis without the load-time batch having run.
            // The load collects and asks about every container up front, so the common path here is empty and no
            // second dialog appears for files the user already answered.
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
                RunEncryptionBatch(batchCandidates, CancellationToken.None);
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

            // A copy that could not be written is reported as itself, not as a rejected keyword: the user would
            // otherwise keep retrying a correct password while the disk is full.
            string storageFailure = LastDecryptionStorageFailure;
            if (!string.IsNullOrEmpty(storageFailure))
            {
                Utilities.RecordDiagnostic(storageFailure);
                progressReporter?.Invoke("[ERROR] " + storageFailure, 100);
                return false;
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
        internal static bool HasEncryptedPayload(string path)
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

                        long size = BitConverter.ToUInt32(chunk, 4);
                        if (size == 0 || offset + 8 + size > fs.Length)
                        {
                            break;
                        }

                        if (chunk[0] == (byte)'S' && chunk[1] == (byte)'N'
                            && chunk[2] == (byte)'D' && chunk[3] == (byte)' ')
                        {
                            // The chunk is read in probe-sized windows, because leading zero padding may precede
                            // the payload. A plaintext payload answers with its own signature and the scan moves on
                            // to the next chunk: a bank can mix plaintext and encrypted chunks, so the first
                            // plaintext chunk must not decide the whole file. A blank window decides nothing.
                            long payloadStart = offset + 8;
                            long chunkEnd = offset + 8 + size;
                            // The decision is made from the leading bytes only: a zero-padded chunk must not make
                            // this probe walk the whole payload.
                            const long MaxPayloadProbeScan = 64 * 1024;
                            long probeLimit = Math.Min(chunkEnd, payloadStart + MaxPayloadProbeScan);
                            while (payloadStart < probeLimit)
                            {
                                fs.Seek(payloadStart, SeekOrigin.Begin);
                                byte[] probe = reader.ReadBytes(KeyProbeBytes);
                                if (probe.Length == 0)
                                {
                                    break;
                                }

                                int zeroes = 0;
                                while (zeroes < probe.Length && probe[zeroes] == 0)
                                {
                                    zeroes++;
                                }

                                if (zeroes < probe.Length)
                                {
                                    // Anything that is not a plaintext container is treated as encrypted and left
                                    // to the structural validators.
                                    if (!LooksLikeFsbContainer(probe, zeroes, false))
                                    {
                                        return true;
                                    }

                                    break;
                                }

                                payloadStart += probe.Length;
                            }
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
