/**
 * @file Utilities.FsbCrypt.cs
 * @brief Partial of the Utilities helper class: decryption of password-protected FSB containers.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>Utilities</c> class. Some FSB files are obfuscated with a keyword: each byte is passed
 * through a fixed bit permutation and combined with the password repeated over the file, which hides even the
 * signature, so the container has to be de-obfuscated before the header can be parsed. The two algorithms match the
 * ones fsbext implements (Luigi Auriemma, GPL-2.0-or-later). Algorithm 0 applies the permutation after the XOR,
 * algorithm 1 before it.
 *
 * The 8-bit permutation is the SwapByteBits transform introduced by Invo's Guitar Hero III FSB Decryptor
 * and called from fsbext's fsbdec(); PermuteFsbByte is a C# reimplementation of it. fsbext is
 * GPL-2.0-or-later (LICENSES\FSBEXT_LICENSE.txt).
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
 *  - Last Update: 2026-12-15
 */

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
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
        #region Original Source Path Registry
        /// <summary>Guards the decrypted-path to original-container map.</summary>
        private static readonly object OriginalSourcePathLock = new object();

        /// <summary>Maps a decrypted temporary copy back to the container the user loaded.</summary>
        private static readonly Dictionary<string, string> OriginalSourcePaths =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Records that a decrypted copy was made from an original container.
        /// </summary>
        /// <param name="readPath">Path of the decrypted copy the loader will read.</param>
        /// <param name="originalPath">Container path the user selected.</param>
        internal static void RegisterOriginalSourcePath(string readPath, string originalPath)
        {
            if (string.IsNullOrEmpty(readPath) || string.IsNullOrEmpty(originalPath))
            {
                return;
            }

            lock (OriginalSourcePathLock)
            {
                OriginalSourcePaths[readPath] = originalPath;
            }
        }

        /// <summary>
        /// Returns the original container path for a decrypted copy, or the given path when it is not mapped.
        /// </summary>
        /// <param name="readPath">Path the loader is reading.</param>
        /// <returns>The original path, or <paramref name="readPath"/>.</returns>
        internal static string GetOriginalSourcePath(string readPath)
        {
            if (string.IsNullOrEmpty(readPath))
            {
                return readPath;
            }

            lock (OriginalSourcePathLock)
            {
                return OriginalSourcePaths.TryGetValue(readPath, out string originalPath) ? originalPath : readPath;
            }
        }

        /// <summary>Drops the decrypted-path aliases of the previous load.</summary>
        internal static void ClearOriginalSourcePaths()
        {
            lock (OriginalSourcePathLock)
            {
                OriginalSourcePaths.Clear();
            }
        }

        /// <summary>
        /// Returns the path to show the user and to base output folders on: the original container when
        /// <see cref="AudioInfo.SourcePath"/> is a decrypted temporary copy, otherwise that path itself.
        /// </summary>
        /// <param name="info">Audio metadata to inspect.</param>
        /// <returns>The original container path, or the read path when no original is recorded.</returns>
        public static string GetDisplaySourcePath(AudioInfo info)
        {
            return string.IsNullOrEmpty(info.OriginalSourcePath) ? info.SourcePath : info.OriginalSourcePath;
        }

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

        /// <summary>
        /// Gate of the one-time cleanup registration: the process-exit hook is attached and the first stale-copy sweep
        /// is claimed by exactly one worker, and never while <see cref="DecryptedCacheLock"/> is held.
        /// </summary>
        /// <remarks>
        /// A separate object rather than <see cref="DecryptedCacheLock"/> itself: the sweep enumerates the temp folder
        /// and asks each owner process whether it is still running, and running that under the cache lock parked every
        /// other worker for the whole walk. Only the claim on the flag is taken here.
        /// </remarks>
        private static readonly object DecryptedCleanupRegistrationLock = new object();

        /// <summary>
        /// Whether the process-exit hook and the first stale-copy sweep were already set up; guarded by
        /// <see cref="DecryptedCleanupRegistrationLock"/>.
        /// </summary>
        private static bool _decryptedCleanupRegistered;

        #endregion
        #region Temp, Delete Queue, Owner Tag & Session Password State
        /// <summary>Prefix of every decrypted copy; the sweep considers only files that carry it.</summary>
        private const string DecryptedCopyPrefix = "fsbdec_";

        /// <summary>
        /// Name of the dedicated temp sub-folder that holds the decrypted copies.
        /// </summary>
        /// <remarks>
        /// Keeping the plaintext in its own folder is what makes the sweep below safe: it only ever enumerates names
        /// inside this directory, so a file another program put in the temp root can no longer be deleted by mistake.
        /// </remarks>
        private const string DecryptedTempFolderName = "FSBExtractorDecrypted";

        /// <summary>
        /// Grace period before a copy that left the session cache is deleted, so a reader that still holds its path
        /// can finish instead of losing the file it is parsing.
        /// </summary>
        private static readonly TimeSpan DecryptedCopyDeleteDelay = TimeSpan.FromMinutes(15);

        /// <summary>How long a copy whose deletion failed is left before it is tried again.</summary>
        private static readonly TimeSpan DecryptedCopyDeleteRetry = TimeSpan.FromMinutes(1);

        /// <summary>Age after which a copy without an owner name - an earlier build's file - is treated as abandoned.</summary>
        private static readonly TimeSpan DecryptedCopyMaxAge = TimeSpan.FromDays(1);

        /// <summary>
        /// Soft bound of <see cref="PendingDecryptedDeletes"/>: the queue must not grow with the number of copies a
        /// long session releases and cannot delete.
        /// </summary>
        /// <remarks>
        /// Soft, because the queue may only be shortened by entries whose own deadline has passed: a copy that a
        /// reader may still hold keeps its grace period even when the queue is at its bound. The previous bound of 256
        /// was enforced by deleting the oldest entry whatever its deadline was, which took the plaintext of a live
        /// reader out from under it on a session that released more copies than that within one grace period.
        /// </remarks>
        private const int MaxPendingDecryptedDeletes = 1024;

        /// <summary>One copy whose deletion was delayed or failed, with the time of the next attempt.</summary>
        private sealed class PendingDecryptedDelete
        {
            /// <summary>Copy to delete.</summary>
            public string Path;

            /// <summary>Earliest time of the next attempt, in UTC ticks.</summary>
            public long NotBeforeTicks;
        }

        /// <summary>Copies whose deletion is still owed; guarded by <see cref="DecryptedCacheLock"/>.</summary>
        private static readonly List<PendingDecryptedDelete> PendingDecryptedDeletes =
            new List<PendingDecryptedDelete>();

        /// <summary>
        /// Copies a lock-held caller has already dropped from <see cref="PendingDecryptedDeletes"/> and still owes a
        /// delete; guarded by <see cref="DecryptedCacheLock"/>.
        /// </summary>
        /// <remarks>
        /// The queue is shortened on paths that run under <see cref="DecryptedCacheLock"/> - scheduling a release,
        /// publishing a copy, the reset of a session - and a filesystem delete on a slow, removable or network temp
        /// folder held every other worker of the search for the length of that delete. The queue entries are therefore
        /// removed under the lock and the deletions themselves are handed to <see cref="FlushDeferredDecryptedDeletes"/>,
        /// which runs after the same paths have released the lock. A path that cannot be deleted goes back into the
        /// queue with <see cref="DecryptedCopyDeleteRetry"/>, exactly as a drained entry used to, and a path that is
        /// still here when the process exits is deleted by the exit hook, which removes every copy of this owner.
        /// </remarks>
        private static readonly List<string> DeferredDecryptedDeletes = new List<string>();

        /// <summary>
        /// Owner token of the copies this process writes - its id and start time - or <c>null</c> when it cannot be
        /// built.
        /// </summary>
        /// <remarks>
        /// A copy in the shared temp folder outlives the instance that wrote it, and a reset or a sweep of another
        /// instance used to delete plaintext it did not own: the file name was unique but carried nothing that said
        /// which process it belonged to. The name now holds the owner, so a sweep can tell a live instance's copy from
        /// an abandoned one and delete only the second kind.
        /// </remarks>
        private static string _decryptedOwnerTag;

        /// <summary>Gets the owner token of this process; <c>null</c> when it cannot be built.</summary>
        private static string DecryptedOwnerTag
        {
            get
            {
                string tag = _decryptedOwnerTag;
                if (tag != null)
                {
                    return tag;
                }

                // A race between two workers computes the same value, so no lock is needed to publish it.
                tag = BuildDecryptedOwnerTag();
                _decryptedOwnerTag = tag;
                return tag;
            }
        }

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
            // Permutes the eight bits of the value: bit 0 becomes bit 7, bit 7 becomes bit 0, and the remaining bits
            // follow the same reversal, which crosses the nibble boundary and is why two halves are computed below.
            int sourceByte = value;
            int high = (((((sourceByte & 64) | (sourceByte >> 2)) >> 2) | (sourceByte & 32)) >> 2) | (sourceByte & 16);
            high >>= 1;
            int low = (((((sourceByte & 2) | (sourceByte << 2)) << 2) | (sourceByte & 4)) << 2) | (sourceByte & 8);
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

                uint headerVersion = BitConverter.ToUInt32(data, offset + 0x04);
                int numSamples = BitConverter.ToInt32(data, offset + 0x08);
                uint sampleHeadersSize = BitConverter.ToUInt32(data, offset + 0x0C);
                uint nameTableSize = BitConverter.ToUInt32(data, offset + 0x10);
                uint dataSize = BitConverter.ToUInt32(data, offset + 0x14);
                uint codec = BitConverter.ToUInt32(data, offset + 0x18);
                if (headerVersion > (uint)MaxFsb5HeaderVersion
                    || numSamples < 1 || numSamples > 0x100000
                    || sampleHeadersSize > (uint)MaxFsbHeaderTableSize
                    || nameTableSize > (uint)MaxFsbHeaderTableSize
                    || dataSize == 0
                    || codec > (uint)Fsb5CodecOpus)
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
            catch (Exception ex) when (!IsDecryptionStorageFailure(ex))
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
        private static bool IsConsistentContainer(string path, long offset, out Exception storageFailure)
        {
            storageFailure = null;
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

                List<Utilities.Fsb5SampleEntry> entries = ParseFsb5SampleTable(path, offset, out Exception parseFailure);
                if (parseFailure != null)
                {
                    storageFailure = parseFailure;
                    return false;
                }

                return entries != null && IsFsb5TilingConsistent(path, offset);
            }
            catch (Exception ex) when (IsDecryptionStorageFailure(ex))
            {
                storageFailure = ex;
                return false;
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
            catch (Exception ex) when (!IsDecryptionStorageFailure(ex))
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
            catch (Exception ex) when (!IsDecryptionStorageFailure(ex))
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
        /// the container still holds the same bytes and the same keyword is asked for. Copies are released by
        /// ReleaseDecryptedCopyLocked (after DecryptedCopyDeleteDelay), by ResetEncryptedSession, and by the
        /// process-exit hook for whatever is left.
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
            return TryDecryptFsbFile(sourcePath, password, token, out decryptedPath, out _);
        }

        /// <summary>
        /// Result of one decryption attempt, keeping a storage failure separate from a rejected keyword.
        /// </summary>
        public enum FsbDecryptOutcome
        {
            /// <summary>The keyword did not produce a valid container.</summary>
            NotDecrypted = 0,

            /// <summary>The keyword opened a valid container.</summary>
            Success = 1,

            /// <summary>The copy could not be written or read back; the keyword was never judged.</summary>
            StorageFailure = 2,

            /// <summary>The process ran out of memory while validating a candidate.</summary>
            ResourceExhausted = 3
        }

        /// <summary>
        /// Tries to decrypt a container and reports whether a failure came from storage rather than the keyword.
        /// </summary>
        /// <param name="sourcePath">Encrypted container path.</param>
        /// <param name="password">Password to try.</param>
        /// <param name="token">Cancellation token.</param>
        /// <param name="decryptedPath">Receives the decrypted copy path on success.</param>
        /// <param name="outcome">Receives the classified result.</param>
        /// <returns><c>true</c> only when a valid decrypted container is available.</returns>
        public static bool TryDecryptFsbFile(string sourcePath, string password, CancellationToken token,
            out string decryptedPath, out FsbDecryptOutcome outcome)
        {
            decryptedPath = null;
            outcome = FsbDecryptOutcome.NotDecrypted;
            _decryptionStorageFailure = null;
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
                    // container is decrypted again below. The copy is released rather than deleted on the spot, so a
                    // reader that still holds its path keeps the file it is parsing.
                    DecryptedFiles.Remove(cacheKey);
                    _decryptedCacheBytes -= cached.Size;
                    ReleaseDecryptedCopyLocked(cached.Path);
                }

                // This container is decrypted again, so the copies of its previous contents are swept as well: they
                // are filed under a key that is no longer produced, and would stay in the map with their plaintext in
                // the temp folder for the rest of the session.
                RemoveStaleDecryptedCopies(fullSourcePath, sourceLength, sourceWriteTicks);

                generation = _decryptedSessionGeneration;
            }

            // Only the bookkeeping of the release above ran under the lock. The copies that came due are deleted here,
            // before the container is decrypted again: deleting them under the lock parked every other worker of the
            // search for the length of a file system call.
            FlushDeferredDecryptedDeletes();

            // The leading bytes suggest which algorithm applies, so the happy path decrypts the container once. Only
            // the header is read for that decision; the body is streamed below.
            int chosen;
            try
            {
                chosen = ChooseAlgorithmFromFile(sourcePath, password);
            }
            catch (OutOfMemoryException)
            {
                // A large container can exhaust a 32-bit process while a candidate is being validated. That is
                // not a wrong keyword and not a storage failure; the caller stops the search with a distinct
                // message instead of reporting "I/O error".
                outcome = FsbDecryptOutcome.ResourceExhausted;
                return false;
            }
            catch (Exception ex) when (IsDecryptionStorageFailure(ex))
            {
                outcome = FsbDecryptOutcome.StorageFailure;
                FormatDecryptionStorageFailure(sourcePath, ex, "read");
                return false;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: cannot read '{sourcePath}': {ex.Message}");
                return false;
            }

            string decryptedFile;

            if (chosen >= 0)
            {
                decryptedFile = TryDecryptWholeFile(sourcePath, password, chosen, token, out string wholeFileFailure);
                if (decryptedFile == null && wholeFileFailure != null)
                {
                    // Retrying the other algorithm would hit the same broken storage.
                    outcome = FsbDecryptOutcome.StorageFailure;
                    return false;
                }

                // The probe reads the header only, so it can disagree with the real parser, and a keyword that is
                // right for a header the probe dislikes used to be rejected outright. The other algorithm is
                // therefore tried before giving up; this second pass only runs after a failure.
                if (decryptedFile == null && !token.IsCancellationRequested)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"TryDecryptFsbFile: algorithm {chosen} did not validate '{sourcePath}', trying {1 - chosen}.");
                    decryptedFile = TryDecryptWholeFile(sourcePath, password, 1 - chosen, token, out wholeFileFailure);
                    if (decryptedFile == null && wholeFileFailure != null)
                    {
                        outcome = FsbDecryptOutcome.StorageFailure;
                        return false;
                    }
                }
            }
            else
            {
                // FMOD bank containers keep the FSB payload encrypted in place.
                // We stream-decrypt the "SND " chunk in 64KB chunks directly into a temporary file
                // without whole-file buffering, avoiding LOH allocation and supporting files of any size.
                long payloadStart;
                if (!TryDecryptBankPayloadStreaming(sourcePath, password, token, out decryptedFile, out payloadStart,
                        out string bankStorageFailure))
                {
                    if (bankStorageFailure != null)
                    {
                        outcome = FsbDecryptOutcome.StorageFailure;
                    }
                    return false;
                }

                System.Diagnostics.Debug.WriteLine(
                    $"TryDecryptFsbFile: decrypted the bank payload of '{sourcePath}'.");
            }

            if (decryptedFile == null)
            {
                return false;
            }

            bool published = PublishDecrypted(cacheKey, fullSourcePath, sourceLength, sourceWriteTicks, decryptedFile,
                generation, out decryptedPath);
            outcome = published ? FsbDecryptOutcome.Success : FsbDecryptOutcome.NotDecrypted;
            return published;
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
            return Utilities.IsStorageFailureException(ex);
        }

        /// <summary>
        /// Builds and records a storage-failure message that is distinct from a rejected keyword.
        /// </summary>
        /// <param name="sourcePath">Container whose decrypted copy could not be handled.</param>
        /// <param name="ex">The failure, or <c>null</c> when the file simply became unreadable.</param>
        /// <param name="operation">Short verb describing the failed step (write, read, read back, create).</param>
        /// <returns>The message, also stored for diagnostics.</returns>
        private static string FormatDecryptionStorageFailure(string sourcePath, Exception ex, string operation)
        {
            string reason = ex != null ? ex.Message : "the file could not be read";
            _decryptionStorageFailure = string.Format(
                "Could not {0} the decrypted copy of '{1}': {2}",
                operation,
                Path.GetFileName(sourcePath),
                reason);
            Utilities.RecordDiagnostic(_decryptionStorageFailure);
            System.Diagnostics.Debug.WriteLine("FsbCrypt: " + _decryptionStorageFailure);
            return _decryptionStorageFailure;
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
        private static string TryDecryptWholeFile(string sourcePath, string password, int algorithm, CancellationToken token,
            out string storageFailure)
        {
            storageFailure = null;

            // The container is decrypted chunk by chunk straight into the temporary file. Reading the whole
            // container into memory used to hold up to three copies of it (ciphertext, decrypted buffer, and the
            // re-read after writing) and failed with OutOfMemoryException on large banks under the 32-bit build,
            // which was then reported as a wrong keyword.
            string decryptedFile = CreateDecryptedTempPath();
            if (decryptedFile == null)
            {
                storageFailure = FormatDecryptionStorageFailure(sourcePath, null, "create");
                return null;
            }

            bool keep = false;
            try
            {
                if (!DecryptFileToPath(sourcePath, password, algorithm, decryptedFile, token))
                {
                    return null;
                }

                if (!LooksLikeFsbContainerAtFileStart(decryptedFile))
                {
                    return null;
                }

                // The header alone is far too weak a test: the keystream repeats with the key length, so a key
                // that is longer than the real one still decodes the main header while corrupting everything
                // after it. Walking the sample table proves the header came out whole.
                if (!IsConsistentContainer(decryptedFile, 0, out Exception validationFailure))
                {
                    if (validationFailure != null)
                    {
                        storageFailure = FormatDecryptionStorageFailure(sourcePath, validationFailure, "read back");
                    }
                    return null;
                }

                keep = true;
                System.Diagnostics.Debug.WriteLine(
                    $"TryDecryptFsbFile: decrypted '{sourcePath}' with algorithm {algorithm}.");
                return decryptedFile;
            }
            catch (Exception ex) when (IsDecryptionStorageFailure(ex))
            {
                // A storage failure is not a rejected keyword: report it separately so the caller can stop and
                // tell the user what actually happened instead of asking for the password again.
                storageFailure = FormatDecryptionStorageFailure(sourcePath, ex, "write");
                return null;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: cannot decrypt '{sourcePath}': {ex.Message}");
                return null;
            }
            finally
            {
                // Every failing branch removes the plaintext copy; only a fully validated copy is kept.
                if (!keep)
                {
                    TryDeleteFile(decryptedFile);
                }
            }
        }

        #endregion
        #region Temp Directory Management
        /// <summary>
        /// Returns the directory used for temporary decrypted audio files.
        /// </summary>
        /// <remarks>
        /// The copies are plaintext game audio, so they live in a dedicated sub-folder of the temp directory rather than
        /// in its root. The root is shared with every other process on the machine and inherited its ACL, so a copy
        /// placed there was readable by other local users and the prefix-based sweep could delete a file that merely
        /// happened to share the name. A per-user sub-folder keeps both problems inside this program's own directory.
        /// The folder is created on first use; when it cannot be created the temp root is used, because a decryption
        /// that works with a wider ACL is still better than one that fails outright.
        /// </remarks>
        private static string GetTempDirectory()
        {
            if (_decryptedTempDirectory != null)
            {
                // The folder can be removed by a temp cleaner mid-session; re-creating it here keeps a later copy from
                // failing with a storage error that would abort the key search.
                if (Directory.Exists(_decryptedTempDirectory))
                {
                    return _decryptedTempDirectory;
                }
            }

            string root = AppSettings.EffectiveTempFolder;
            string dedicated = Path.Combine(root, DecryptedTempFolderName);
            try
            {
                // Prefer a folder whose ACL names the current user only and stops inheriting the temp root's
                // entries. If the ACL cannot be applied (unusual filesystem, existing folder owned elsewhere),
                // fall back to the plain directory so decryption still works.
                if (TryCreatePrivateDecryptedDirectory(dedicated))
                {
                    _decryptedTempDirectory = dedicated;
                    return dedicated;
                }

                Directory.CreateDirectory(dedicated);
                _decryptedTempDirectory = dedicated;
                return dedicated;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"GetTempDirectory: cannot create '{dedicated}' ({ex.Message}); using the temp root.");
                _decryptedTempDirectory = root;
                return root;
            }
        }

        /// <summary>
        /// Creates or tightens the decrypted-copy folder so only the current user can read it.
        /// </summary>
        /// <param name="path">Dedicated folder under the temp root.</param>
        /// <returns><c>true</c> when the folder exists with the private ACL.</returns>
        /// <remarks>
        /// The plaintext is game audio, and a temp directory can be redirected to a location other users can
        /// reach. The DACL protects the folder from inheritance and grants full control to the current user
        /// only; the caller falls back to the ordinary folder when this cannot be applied.
        /// </remarks>
        private static bool TryCreatePrivateDecryptedDirectory(string path)
        {
            try
            {
                SecurityIdentifier currentUser = WindowsIdentity.GetCurrent().User;
                if (currentUser == null)
                {
                    return false;
                }

                DirectorySecurity security = new DirectorySecurity();
                security.SetAccessRuleProtection(true, false);
                security.AddAccessRule(new FileSystemAccessRule(
                    currentUser,
                    FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                    PropagationFlags.None,
                    AccessControlType.Allow));

                if (Directory.Exists(path))
                {
                    Directory.SetAccessControl(path, security);
                }
                else
                {
                    Directory.CreateDirectory(path, security);
                }

                return true;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"TryCreatePrivateDecryptedDirectory: cannot protect '{path}' ({ex.Message}).");
                return false;
            }
        }

        /// <summary>The dedicated temp sub-folder, resolved once so every caller sees the same path.</summary>
        private static string _decryptedTempDirectory;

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
        /// <remarks>
        /// The name carries the owner token of this process, so the sweep of any instance - including a later run of
        /// this program - can tell a copy that belongs to a live process from an abandoned one.
        /// </remarks>
        private static string CreateDecryptedTempPath(string extension = ".fsb")
        {
            try
            {
                string tag = DecryptedOwnerTag;
                string name = tag == null
                    ? DecryptedCopyPrefix + Guid.NewGuid().ToString("N") + extension
                    : DecryptedCopyPrefix + tag + "_" + Guid.NewGuid().ToString("N") + extension;
                return Path.Combine(GetTempDirectory(), name);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: cannot form a temp path: {ex.Message}");
                return null;
            }
        }

        #endregion
        #region Decrypted Owner Tagging
        /// <summary>
        /// Builds the owner token of this process.
        /// </summary>
        /// <returns>The token, or <c>null</c> when the process cannot be interrogated.</returns>
        private static string BuildDecryptedOwnerTag()
        {
            try
            {
                using (System.Diagnostics.Process process = System.Diagnostics.Process.GetCurrentProcess())
                {
                    long startTicks = 0;
                    try
                    {
                        startTicks = process.StartTime.ToUniversalTime().Ticks;
                    }
                    catch (Exception)
                    {
                        // The start time is what tells a recycled process id apart. Without it the id alone is still
                        // a better owner record than an unowned name.
                    }

                    return "p" + process.Id + "s" + startTicks;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"FsbCrypt: cannot build the temp owner token: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Reads the owner token out of the name of a decrypted copy.
        /// </summary>
        /// <param name="fileName">File name to read.</param>
        /// <param name="ownerTag">Receives the token, or <c>null</c> when the name carries none.</param>
        /// <returns><c>true</c> when the name is a decrypted copy that names its owner.</returns>
        private static bool TryReadOwnerTag(string fileName, out string ownerTag)
        {
            ownerTag = null;
            if (string.IsNullOrEmpty(fileName)
                || !fileName.StartsWith(DecryptedCopyPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string rest = fileName.Substring(DecryptedCopyPrefix.Length);
            int separator = rest.IndexOf('_');
            if (separator <= 0)
            {
                // An earlier build's name: fsbdec_<guid>.<ext>. It is handled by age, not by owner.
                return false;
            }

            string tag = rest.Substring(0, separator);
            int startSeparator = tag.IndexOf('s', 1);
            if (tag.Length < 3 || tag[0] != 'p' || startSeparator <= 1)
            {
                return false;
            }

            ownerTag = tag;
            return true;
        }

        /// <summary>
        /// Reads the process id and start time an owner token carries.
        /// </summary>
        /// <param name="ownerTag">Token to read.</param>
        /// <param name="processId">Receives the process id.</param>
        /// <param name="startTicks">Receives the process start time in UTC ticks, or 0 when the token carries none.</param>
        /// <returns><c>true</c> when the token could be read.</returns>
        private static bool TryParseOwnerTag(string ownerTag, out int processId, out long startTicks)
        {
            processId = 0;
            startTicks = 0;
            if (string.IsNullOrEmpty(ownerTag) || ownerTag[0] != 'p')
            {
                return false;
            }

            int separator = ownerTag.IndexOf('s', 1);
            if (separator <= 1)
            {
                return false;
            }

            return int.TryParse(ownerTag.Substring(1, separator - 1), out processId)
                && long.TryParse(ownerTag.Substring(separator + 1), out startTicks);
        }

        /// <summary>
        /// Reports whether the process an owner token names is still running.
        /// </summary>
        /// <param name="ownerTag">Owner token of a copy.</param>
        /// <returns><c>true</c> when the owner may still be using the copy.</returns>
        /// <remarks>
        /// Everything this cannot establish is answered with "alive": a copy is only ever deleted when its owner is
        /// known to be gone, which is what keeps a sweep from taking the plaintext of another live instance.
        /// </remarks>
        private static bool IsOwnerAlive(string ownerTag)
        {
            int processId;
            long startTicks;
            if (!TryParseOwnerTag(ownerTag, out processId, out startTicks))
            {
                return true;
            }

            System.Diagnostics.Process process;
            try
            {
                process = System.Diagnostics.Process.GetProcessById(processId);
            }
            catch (ArgumentException)
            {
                // No process with that id any more, so the copy is abandoned.
                return false;
            }
            catch (Exception)
            {
                return true;
            }

            using (process)
            {
                if (startTicks <= 0)
                {
                    return true;
                }

                try
                {
                    long actual = process.StartTime.ToUniversalTime().Ticks;

                    // A recycled id is told apart by its start time. The tolerance covers the coarseness of the value
                    // a process reports about itself, not a different process.
                    return Math.Abs(actual - startTicks) <= TimeSpan.FromMinutes(1).Ticks;
                }
                catch (Exception)
                {
                    return true;
                }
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
            string path = CreateDecryptedTempPath();
            if (path == null)
            {
                return null;
            }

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

                // Publishing is the point at which a long session writes new plaintext, so the deletions that came due
                // since the last one are collected here; they are deleted below, once the lock is released.
                CollectDuePendingDecryptedDeletesLocked();

                decryptedPath = decryptedFile;
            }

            // The copies that came due are deleted here, outside the cache lock: a delete of the temp folder - which
            // can be slow, removable or a network share - held every other worker for its length.
            FlushDeferredDecryptedDeletes();

            // The process-exit hook and the sweep of what earlier runs left behind are set up here, after the cache
            // lock has been released: the sweep enumerates the temp folder and asks the owner of every copy it finds
            // whether it is still running, and doing that under the lock held every other worker for the whole walk.
            // Only the claim on the registration is taken under the lock-free gate, so the hook is attached once.
            RegisterDecryptedCleanup();
            return true;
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
                // Released rather than deleted: a reader of the loaded tree can still hold the path of the previous
                // contents, so the copy is removed after the delay or at process exit.
                ReleaseDecryptedCopyLocked(path);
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
            out string decryptedFile, out long dataStart, out string storageFailure)
        {
            decryptedFile = null;
            dataStart = 0;
            storageFailure = null;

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
                                        storageFailure = FormatDecryptionStorageFailure(sourcePath, null, "create");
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
                                    catch (Exception ex) when (IsDecryptionStorageFailure(ex))
                                    {
                                        // Disk full/quota/ACL is not a wrong keyword: stop the whole attempt instead of
                                        // trying the next algorithm with the same broken storage.
                                        storageFailure = FormatDecryptionStorageFailure(sourcePath, ex, "write");
                                        TryDeleteFile(candidateFile);
                                        return false;
                                    }
                                    catch (Exception ex)
                                    {
                                        System.Diagnostics.Debug.WriteLine($"TryDecryptBankPayloadStreaming error: {ex.Message}");
                                        streamSuccess = false;
                                    }

                                    if (!streamSuccess)
                                    {
                                        TryDeleteFile(candidateFile);
                                        continue;
                                    }

                                    if (IsConsistentContainer(candidateFile, candidateStart, out Exception validationFailure))
                                    {
                                        decryptedFile = candidateFile;
                                        dataStart = candidateStart;
                                        return true;
                                    }

                                    if (validationFailure != null)
                                    {
                                        storageFailure = FormatDecryptionStorageFailure(sourcePath, validationFailure, "read back");
                                        TryDeleteFile(candidateFile);
                                        return false;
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
            catch (Exception ex) when (IsDecryptionStorageFailure(ex))
            {
                storageFailure = FormatDecryptionStorageFailure(sourcePath, ex, "read");
                return false;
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
        /// Registers the process-exit cleanup for decrypted temporary files, and sweeps what earlier runs left behind,
        /// exactly once per session.
        /// </summary>
        /// <remarks>
        /// The hook is attached under <see cref="DecryptedCleanupRegistrationLock"/>, which makes the claim on
        /// <see cref="_decryptedCleanupRegistered"/> a single write whatever the number of publishing workers, and the
        /// sweep runs after that gate is released and outside <see cref="DecryptedCacheLock"/>. Both are deliberate:
        /// the sweep walks the temp folder and interrogates the owner of every copy it finds, and
        /// <see cref="PublishDecrypted"/> used to call this while holding the cache lock, which parked every other
        /// worker for the length of that walk.
        /// </remarks>
        private static void RegisterDecryptedCleanup()
        {
            lock (DecryptedCleanupRegistrationLock)
            {
                if (_decryptedCleanupRegistered)
                {
                    return;
                }

                _decryptedCleanupRegistered = true;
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

                        // The queue of owed deletions is emptied here because the copies it names are deleted below, by
                        // owner, whatever delay was still running: this process is going away, so the delay that
                        // protected their readers no longer protects anything. The handoff list of the last batch is
                        // emptied with it for the same reason - those copies are deleted by the sweep below as well.
                        PendingDecryptedDeletes.Clear();
                        DeferredDecryptedDeletes.Clear();
                    }

                    // Last sweep, for the copies this process wrote and no longer maps.
                    DeleteOwnDecryptedCopies();
                };
            }

            // The first sweep is queued once on the pool: it walks the temp folder and interrogates the owner of
            // every copy it finds, and doing that inline blocked the worker that published the copy (and consumed
            // part of the key-search budget).
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    CleanupStaleDecryptedFiles();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"RegisterDecryptedCleanup: the stale-copy sweep failed: {ex.Message}");
                }
            });
        }

        /// <summary>
        /// Deletes every decrypted copy this process wrote, at process exit.
        /// </summary>
        /// <remarks>
        /// The name of a copy carries the owner token, so the files of this process can be found even when no cache
        /// entry points at them any more - a copy that was replaced, released, or held by a failed attempt.
        /// </remarks>
        private static void DeleteOwnDecryptedCopies()
        {
            string tag = DecryptedOwnerTag;
            if (tag == null)
            {
                return;
            }

            try
            {
                foreach (string file in Directory.GetFiles(GetTempDirectory(), DecryptedCopyPrefix + tag + "_*.*"))
                {
                    TryDeleteFile(file);
                }
            }
            catch (Exception)
            {
                // The temp directory cannot be enumerated: there is nothing more that can be done at exit.
            }
        }

        #endregion
        #region Temp Folder Cleanup Sweeps
        /// <summary>
        /// Deletes decrypted copies left behind by an earlier run.
        /// </summary>
        /// <remarks>
        /// The process-exit hook only runs on a clean shutdown, so a crash or a kill leaves decrypted audio in the temp
        /// directory. The sweep runs both when this session registers its first copy and on every
        /// <see cref="ResetEncryptedSession"/>, so a session that never decrypts anything still clears what a previous
        /// run left behind.
        /// A copy whose name names a process that is still running is never deleted, whatever its age: a sweep of one
        /// instance used to delete the plaintext another instance was extracting from. A copy of this session is left
        /// alone as well, and a copy that carries no owner - an earlier build's name - is deleted by age.
        /// </remarks>
        private static void CleanupStaleDecryptedFiles()
        {
            // The deletions that are due are taken out of the queue under the lock and performed after it: the sweep is
            // where the queue is normally emptied, and a delete under the cache lock parked every other worker.
            lock (DecryptedCacheLock)
            {
                CollectDuePendingDecryptedDeletesLocked();
            }

            // A copy that cannot be deleted goes back into the queue here, with its retry deadline, before the snapshot
            // below is taken - so the sweep sees it as scheduled and leaves its deadline alone.
            FlushDeferredDecryptedDeletes();

            HashSet<string> livePaths = null;
            HashSet<string> scheduledPaths = null;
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

                if (PendingDecryptedDeletes.Count > 0)
                {
                    scheduledPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (PendingDecryptedDelete pending in PendingDecryptedDeletes)
                    {
                        scheduledPaths.Add(pending.Path);
                    }
                }
            }

            try
            {
                foreach (string stalePath in Directory.GetFiles(GetTempDirectory(), DecryptedCopyPrefix + "*.*"))
                {
                    try
                    {
                        // A copy that is still filed in this session is in use by the loaded tree, so it is left
                        // alone even when it is old.
                        if (livePaths != null && livePaths.Contains(stalePath))
                        {
                            continue;
                        }

                        // A copy whose deletion is already scheduled keeps its own deadline.
                        if (scheduledPaths != null && scheduledPaths.Contains(stalePath))
                        {
                            continue;
                        }

                        string ownerTag;
                        if (TryReadOwnerTag(Path.GetFileName(stalePath), out ownerTag))
                        {
                            if (IsOwnerAlive(ownerTag))
                            {
                                continue;
                            }

                            // The process that wrote it is gone, so the copy is abandoned and goes now.
                            File.Delete(stalePath);
                            continue;
                        }

                        if (DateTime.UtcNow - File.GetLastWriteTimeUtc(stalePath) > DecryptedCopyMaxAge)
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

            CleanupLegacyRootCopiesOnce();
        }

        /// <summary>
        /// Deletes decrypted copies an earlier build left in the temp root, once per process.
        /// </summary>
        /// <remarks>
        /// Copies used to be written next to <see cref="Path.GetTempPath"/> instead of into
        /// <see cref="DecryptedTempFolderName"/>. The sweep above only enumerates the dedicated folder, so those files
        /// would otherwise stay forever - plaintext game audio that the previous build would have removed by age or by
        /// a dead owner tag. Only the prefix is matched, and the same owner/age rules are applied, so a file that is
        /// not one of these copies is still never touched.
        /// </remarks>
        private static void CleanupLegacyRootCopiesOnce()
        {
            if (Interlocked.Exchange(ref _legacyRootSweepDone, 1) != 0)
            {
                return;
            }

            string root = Path.GetTempPath();
            string dedicated = Path.Combine(root, DecryptedTempFolderName);
            try
            {
                foreach (string stalePath in Directory.GetFiles(root, DecryptedCopyPrefix + "*.*"))
                {
                    try
                    {
                        // Never touch anything inside the dedicated folder from here; the sweep above owns it.
                        if (string.Equals(Path.GetDirectoryName(stalePath), dedicated, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string ownerTag;
                        if (TryReadOwnerTag(Path.GetFileName(stalePath), out ownerTag))
                        {
                            if (IsOwnerAlive(ownerTag))
                            {
                                continue;
                            }

                            File.Delete(stalePath);
                            continue;
                        }

                        if (DateTime.UtcNow - File.GetLastWriteTimeUtc(stalePath) > DecryptedCopyMaxAge)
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
                // The temp root cannot be enumerated: nothing can be done here.
            }
        }

        /// <summary>Guards <see cref="CleanupLegacyRootCopiesOnce"/> so the legacy sweep runs once per process.</summary>
        private static int _legacyRootSweepDone;

        #endregion
        #region Deferred Delete Queue
        /// <summary>
        /// Releases the copy of a cache entry that was just dropped, by scheduling its deletion.
        /// </summary>
        /// <param name="path">Copy that is no longer filed in the session cache.</param>
        /// <remarks>
        /// The caller holds <see cref="DecryptedCacheLock"/>. The copy is not deleted on the spot: the loaded tree of
        /// this session still holds the path it was given, and deleting it immediately pulled the file out from under
        /// a parse that was still reading it. The delay is bounded, the queue is short, and the process-exit hook
        /// deletes whatever is left.
        /// </remarks>
        private static void ReleaseDecryptedCopyLocked(string path)
        {
            ScheduleDecryptedDeleteLocked(path, DecryptedCopyDeleteDelay);
        }

        /// <summary>
        /// Schedules a decrypted copy for deletion; the caller holds <see cref="DecryptedCacheLock"/>.
        /// </summary>
        /// <param name="path">Copy to delete.</param>
        /// <param name="delay">How long the copy is left before the deletion is attempted.</param>
        private static void ScheduleDecryptedDeleteLocked(string path, TimeSpan delay)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            RemovePendingDecryptedDeleteLocked(path);

            if (PendingDecryptedDeletes.Count >= MaxPendingDecryptedDeletes)
            {
                // The queue is brought back inside its bound only by the entries that are allowed to go: an entry
                // whose deadline is still running protects a reader that can hold the copy, so it is never deleted
                // for the sake of the length of the queue.
                TrimPendingDecryptedDeletesLocked();
            }

            PendingDecryptedDeletes.Add(new PendingDecryptedDelete
            {
                Path = path,
                NotBeforeTicks = DateTime.UtcNow.Ticks + delay.Ticks
            });
        }

        /// <summary>
        /// Shortens the pending-delete queue to its bound by releasing the entries that are due, oldest deadline first;
        /// the caller holds <see cref="DecryptedCacheLock"/>.
        /// </summary>
        /// <remarks>
        /// The bound is soft. An entry whose <see cref="PendingDecryptedDelete.NotBeforeTicks"/> is in the future is
        /// left alone - that deadline is the grace period a reader still holding the copy was given - so a session
        /// that releases more copies than the bound within one grace period keeps them all queued instead of deleting
        /// plaintext that is still in use. Such entries are resolved by their own deadline, by the sweep, or by the
        /// process-exit hook, which force-deletes whatever is left.
        /// The newest entry is always kept: it was scheduled last and its copy is the one most likely to be read next.
        /// Nothing is deleted here: a copy that is due and no longer mapped is handed to
        /// <see cref="DeferredDecryptedDeletes"/> and deleted by <see cref="FlushDeferredDecryptedDeletes"/> once the
        /// lock is released, because a delete of the temp folder under this lock parked every other worker.
        /// </remarks>
        private static void TrimPendingDecryptedDeletesLocked()
        {
            while (PendingDecryptedDeletes.Count >= MaxPendingDecryptedDeletes)
            {
                int due = IndexOfOldestDuePendingDecryptedDeleteLocked(DateTime.UtcNow.Ticks);
                if (due < 0)
                {
                    // Nothing is due, so nothing may be released: the queue stays over its soft bound rather than
                    // pulling a copy out from under the reader the delay was meant to protect.
                    return;
                }

                string path = PendingDecryptedDeletes[due].Path;
                PendingDecryptedDeletes.RemoveAt(due);

                // A copy that came back into the session cache is in use by the loaded tree, so only its queue entry
                // is dropped; the map keeps pointing at a file that still exists.
                if (!IsDecryptedCopyMappedLocked(path))
                {
                    // The copy is released rather than deleted here; a copy that cannot be deleted later goes back into
                    // the queue, and the process-exit hook deletes whatever is still left.
                    DeferDecryptedDeleteLocked(path);
                }
            }
        }

        /// <summary>
        /// Finds the queue entry with the earliest deadline among those that are due; the caller holds
        /// <see cref="DecryptedCacheLock"/>.
        /// </summary>
        /// <param name="nowTicks">Current time in UTC ticks.</param>
        /// <returns>The index of that entry, or <c>-1</c> when no entry is due yet.</returns>
        private static int IndexOfOldestDuePendingDecryptedDeleteLocked(long nowTicks)
        {
            int oldest = -1;
            long oldestTicks = long.MaxValue;
            for (int i = 0; i < PendingDecryptedDeletes.Count; i++)
            {
                long notBefore = PendingDecryptedDeletes[i].NotBeforeTicks;

                // A deadline in the future is not "due": it is the grace period of a copy a reader may still hold.
                if (notBefore > nowTicks || notBefore >= oldestTicks)
                {
                    continue;
                }

                oldestTicks = notBefore;
                oldest = i;
            }

            return oldest;
        }

        /// <summary>
        /// Removes the queue entry of one path; the caller holds <see cref="DecryptedCacheLock"/>.
        /// </summary>
        /// <param name="path">Copy whose entry is dropped.</param>
        private static void RemovePendingDecryptedDeleteLocked(string path)
        {
            for (int i = PendingDecryptedDeletes.Count - 1; i >= 0; i--)
            {
                if (string.Equals(PendingDecryptedDeletes[i].Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    PendingDecryptedDeletes.RemoveAt(i);
                }
            }
        }

        /// <summary>
        /// Reports whether a copy is already queued for deletion; the caller holds <see cref="DecryptedCacheLock"/>.
        /// </summary>
        /// <param name="path">Copy to look for.</param>
        /// <returns><c>true</c> when the queue already holds an entry for the copy.</returns>
        private static bool IsPendingDecryptedDeleteQueuedLocked(string path)
        {
            for (int i = PendingDecryptedDeletes.Count - 1; i >= 0; i--)
            {
                if (string.Equals(PendingDecryptedDeletes[i].Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Hands a copy that is no longer mapped to <see cref="DeferredDecryptedDeletes"/>; the caller holds
        /// <see cref="DecryptedCacheLock"/>.
        /// </summary>
        /// <param name="path">Copy to delete once the lock is released.</param>
        /// <remarks>
        /// Only the bookkeeping happens here. The delete itself is a call into the file system of the temp folder, which
        /// can be slow, removable or a network share, and running it under the cache lock parked every other worker of
        /// the search for its length.
        /// </remarks>
        private static void DeferDecryptedDeleteLocked(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            // Two queue entries can name the same copy, and a copy can be handed over twice before the batch is
            // flushed, so the list is deduplicated instead of deleting the same name twice.
            for (int i = 0; i < DeferredDecryptedDeletes.Count; i++)
            {
                if (string.Equals(DeferredDecryptedDeletes[i], path, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            DeferredDecryptedDeletes.Add(path);
        }

        /// <summary>
        /// Deletes the copies a lock-held caller collected, outside <see cref="DecryptedCacheLock"/>, and queues the ones
        /// that could not be deleted again.
        /// </summary>
        /// <remarks>
        /// The caller must not hold <see cref="DecryptedCacheLock"/>: the handoff exists so the delete runs while the
        /// other workers of the search can still use the cache.
        /// A copy that cannot be deleted goes back into the queue with <see cref="DecryptedCopyDeleteRetry"/> rather than
        /// being dropped: the reader that still holds it open is the reason the deletion was delayed in the first place.
        /// A copy that came back into the session cache meanwhile is left alone, and a copy that is already queued keeps
        /// the deadline it was given, so a grace period that was just handed out is never shortened here.
        /// </remarks>
        private static void FlushDeferredDecryptedDeletes()
        {
            System.Diagnostics.Debug.Assert(!Monitor.IsEntered(DecryptedCacheLock),
                "the deferred decrypted deletes must not be flushed while the cache lock is held");

            List<string> paths;
            lock (DecryptedCacheLock)
            {
                if (DeferredDecryptedDeletes.Count == 0)
                {
                    return;
                }

                paths = new List<string>(DeferredDecryptedDeletes);
                DeferredDecryptedDeletes.Clear();
            }

            List<string> failed = null;
            foreach (string path in paths)
            {
                if (TryDeleteFile(path))
                {
                    continue;
                }

                if (failed == null)
                {
                    failed = new List<string>();
                }

                failed.Add(path);
            }

            if (failed == null)
            {
                return;
            }

            long retryTicks = DateTime.UtcNow.Ticks + DecryptedCopyDeleteRetry.Ticks;
            lock (DecryptedCacheLock)
            {
                foreach (string path in failed)
                {
                    // A copy that came back into the cache - the same container decrypted again - is not deleted
                    // behind the loaded tree that points at it.
                    if (IsDecryptedCopyMappedLocked(path) || IsPendingDecryptedDeleteQueuedLocked(path))
                    {
                        continue;
                    }

                    PendingDecryptedDeletes.Add(new PendingDecryptedDelete
                    {
                        Path = path,
                        NotBeforeTicks = retryTicks
                    });
                }
            }
        }

        /// <summary>
        /// Moves the delayed deletions that are due out of the queue; the caller holds <see cref="DecryptedCacheLock"/>.
        /// </summary>
        /// <remarks>
        /// The entries leave the queue here and their copies are deleted by <see cref="FlushDeferredDecryptedDeletes"/>
        /// once the lock is released, so this method performs no file system call. An entry whose deadline is still
        /// running is left where it is - it is the grace period of a copy a reader may hold - and a copy that came back
        /// into the cache is dropped without a delete, because the map points at a file that has to keep existing.
        /// The copies are therefore deleted from the handoff list rather than from the queue, and a delete that fails
        /// puts its copy back into the queue with <see cref="DecryptedCopyDeleteRetry"/>.
        /// </remarks>
        private static void CollectDuePendingDecryptedDeletesLocked()
        {
            if (PendingDecryptedDeletes.Count == 0)
            {
                return;
            }

            long now = DateTime.UtcNow.Ticks;
            for (int i = PendingDecryptedDeletes.Count - 1; i >= 0; i--)
            {
                PendingDecryptedDelete pending = PendingDecryptedDeletes[i];
                if (pending.NotBeforeTicks > now)
                {
                    continue;
                }

                PendingDecryptedDeletes.RemoveAt(i);

                // A path that came back into the cache - the same container decrypted again - is not deleted behind it.
                if (IsDecryptedCopyMappedLocked(pending.Path))
                {
                    continue;
                }

                DeferDecryptedDeleteLocked(pending.Path);
            }
        }

        /// <summary>
        /// Reports whether the session cache still maps a copy; the caller holds <see cref="DecryptedCacheLock"/>.
        /// </summary>
        /// <param name="path">Copy to look for.</param>
        /// <returns><c>true</c> when a live entry points at the copy.</returns>
        private static bool IsDecryptedCopyMappedLocked(string path)
        {
            foreach (DecryptedCacheEntry entry in DecryptedFiles.Values)
            {
                if (string.Equals(entry.Path, path, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        #endregion
        #region Password Lock & Batch State
        /// <summary>Serialises keyword acquisition so parallel file analysis cannot open several dialogs.</summary>
        private static readonly object PasswordLock = new object();

        /// <summary>
        /// How long the fallback path waits for a batch that is still answering for the current file set.
        /// </summary>
        /// <remarks>
        /// The load collects the encrypted containers of the file set and asks about them before analysis starts. A
        /// worker that met an encrypted container while that batch was still running used to read the batch state and
        /// report that no keyword applies, although the answer was still in flight. The wait is bounded, so a dialog
        /// left open or a load that was cancelled cannot hold a worker for good.
        /// </remarks>
        private static readonly TimeSpan BatchInFlightWait = TimeSpan.FromSeconds(30);

        /// <summary>Set while no batch is answering for the current file set.</summary>
        private static readonly ManualResetEventSlim BatchAnswersSettled = new ManualResetEventSlim(true);

        /// <summary>Id of the batch that owns <see cref="BatchAnswersSettled"/>; 0 when none does.</summary>
        /// <remarks>Guarded by <see cref="PasswordLock"/>.</remarks>
        private static int _batchClaim;

        /// <summary>Source of the ids handed out by <see cref="ClaimBatch"/>; guarded by <see cref="PasswordLock"/>.</summary>
        private static int _batchClaimCounter;

        #endregion
        #region Batch Claim Coordination
        /// <summary>
        /// Claims the keyword batch of the current file set, so a fallback caller waits for it instead of starting a
        /// second one; the caller holds <see cref="PasswordLock"/>.
        /// </summary>
        /// <returns>The claim id to pass to <see cref="ReleaseBatchClaim"/>.</returns>
        private static int ClaimBatch()
        {
            _batchDone = true;
            _batchClaim = ++_batchClaimCounter;
            BatchAnswersSettled.Reset();
            return _batchClaim;
        }

        /// <summary>
        /// Releases a claim, which lets the callers that wait read their answer; the caller holds
        /// <see cref="PasswordLock"/>.
        /// </summary>
        /// <param name="claim">Id the claim was given; an id that a reset or a newer batch superseded is ignored.</param>
        private static void ReleaseBatchClaim(int claim)
        {
            if (claim == 0 || claim != _batchClaim)
            {
                return;
            }

            _batchClaim = 0;
            BatchAnswersSettled.Set();
        }

        /// <summary>
        /// Waits until no batch is answering for the current file set, bounded by <see cref="BatchInFlightWait"/>.
        /// </summary>
        /// <param name="token">Cancellation token; cancelling abandons the wait.</param>
        /// <returns><c>true</c> when the wait ended because the batch answered.</returns>
        private static bool WaitForBatchAnswers(CancellationToken token)
        {
            // A caller on the UI thread has to answer the very Invoke the dialog is waiting for, so it reads whatever
            // answer exists instead of waiting for one that could only arrive after it returns.
            if (IsOnUiThread())
            {
                return false;
            }

            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            while (!BatchAnswersSettled.IsSet)
            {
                if (token.IsCancellationRequested)
                {
                    return false;
                }

                if (elapsed.Elapsed >= BatchInFlightWait)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"FsbCrypt: the keyword batch did not answer within {BatchInFlightWait.TotalSeconds:0} s; " +
                        "the container is read without it.");
                    return false;
                }

                BatchAnswersSettled.Wait(250);
            }

            return true;
        }

        /// <summary>
        /// Reports whether the calling thread is the thread of the owner form.
        /// </summary>
        /// <returns><c>true</c> when the caller runs on that window's own thread.</returns>
        private static bool IsOnUiThread()
        {
            Form owner = _ownerForm;
            if (owner != null && !owner.IsDisposed && owner.IsHandleCreated && !owner.InvokeRequired)
            {
                return true;
            }

            // A WinForms message loop is current on the UI thread even when no owner form was published, and waiting
            // there would block the pump the dialog answers through.
            return SynchronizationContext.Current is WindowsFormsSynchronizationContext;
        }

        #endregion
        #region Session State
        /// <summary>
        /// The last storage failure (disk full, quota, ACL, path limit) seen while writing a decrypted copy. It is
        /// kept separate from "wrong keyword" so the caller reports the real cause instead of asking for the
        /// password again.
        /// </summary>
        // Per-thread: parallel analysis/batch workers must not report another file's failure message. Control flow
        // uses the per-call FsbDecryptOutcome; this field is only the diagnostic text of the current attempt.
        [ThreadStatic]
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
        #region Shared Key Pool
        /// <summary>
        /// Serialises access to the shared verified-key pool.
        /// </summary>
        /// <remarks>
        /// Only the pool is guarded by this lock, and it may be taken while <see cref="PasswordLock"/> is held
        /// (RecordDecryptedKey, ResetEncryptedSession); PasswordLock is never taken while the pool lock is held, and
        /// no decryption ever runs while either is held.
        /// </remarks>
        private static readonly object SharedKeyPoolLock = new object();

        /// <summary>Upper bound on the keywords the shared verified-key pool keeps.</summary>
        private const int MaxSharedEncryptionKeys = 256;

        /// <summary>
        /// Keywords already verified against a container of the current load, newest first.
        /// </summary>
        /// <remarks>Guarded by <see cref="SharedKeyPoolLock"/>.</remarks>
        private static readonly List<string> SharedEncryptionKeys = new List<string>();

        /// <summary>
        /// Publishes a keyword that was verified against a container, so every other worker of the current load can
        /// reuse it instead of searching for it again.
        /// </summary>
        /// <param name="keyword">The verified keyword, stored exactly as given; a null or empty one is ignored.</param>
        /// <remarks>
        /// Entries are deduplicated ordinally and ordered newest first, and no more than
        /// <see cref="MaxSharedEncryptionKeys"/> are kept, so a load that verifies many keywords cannot grow the pool
        /// without bound. A keyword that is already known moves to the front instead of being stored twice, which keeps
        /// the order saying which one was verified last. No file is read or written while the pool lock is held.
        /// </remarks>
        public static void RegisterSharedEncryptionKey(string keyword)
        {
            if (string.IsNullOrEmpty(keyword))
            {
                return;
            }

            lock (SharedKeyPoolLock)
            {
                int known = SharedEncryptionKeys.IndexOf(keyword);
                if (known == 0)
                {
                    return;
                }

                if (known > 0)
                {
                    SharedEncryptionKeys.RemoveAt(known);
                }

                SharedEncryptionKeys.Insert(0, keyword);
                if (SharedEncryptionKeys.Count > MaxSharedEncryptionKeys)
                {
                    SharedEncryptionKeys.RemoveRange(MaxSharedEncryptionKeys,
                        SharedEncryptionKeys.Count - MaxSharedEncryptionKeys);
                }
            }
        }

        /// <summary>
        /// Copies the shared verified-key pool, newest first.
        /// </summary>
        /// <returns>A copy the caller may read and keep; empty when nothing was published in this load.</returns>
        public static List<string> SnapshotSharedEncryptionKeys()
        {
            lock (SharedKeyPoolLock)
            {
                return new List<string>(SharedEncryptionKeys);
            }
        }

        /// <summary>
        /// Records a keyword that was verified against one container, for that container and for the whole load.
        /// </summary>
        /// <param name="path">Container the keyword opened; a null or empty one is ignored.</param>
        /// <param name="keyword">The verified keyword; a null or empty one is ignored.</param>
        /// <remarks>
        /// Only a keyword that actually opened a container belongs here. The per-file answer and the shared pool are
        /// published under <see cref="PasswordLock"/>, in the same order <see cref="ResetEncryptedSession"/> clears
        /// them, so a reset cannot leave a stale keyword behind for the next load. The pool lock is only held for the
        /// list update; no decryption or other file system work runs under either lock.
        /// </remarks>
        public static void RecordDecryptedKey(string path, string keyword)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(keyword))
            {
                return;
            }

            lock (PasswordLock)
            {
                BatchKeys[path] = keyword;

                // The first keyword that works becomes the session default, so the remaining containers are opened
                // without asking again. A different verified key must not mark that default as confirmed.
                if (string.IsNullOrEmpty(FsbPassword))
                {
                    FsbPassword = keyword;
                    _passwordConfirmed = true;
                }
                else if (string.Equals(FsbPassword, keyword, StringComparison.Ordinal))
                {
                    _passwordConfirmed = true;
                }

                RegisterSharedEncryptionKey(keyword);
            }
        }

        /// <summary>
        /// Drops every keyword the shared pool published, so the next load starts with its own candidates.
        /// </summary>
        /// <remarks>
        /// Called by <see cref="ResetEncryptedSession"/>. The pool lives for the whole load that follows, so a keyword
        /// verified by one worker stays usable by every other one until that load ends.
        /// </remarks>
        public static void ClearSharedEncryptionKeys()
        {
            lock (SharedKeyPoolLock)
            {
                SharedEncryptionKeys.Clear();
            }
        }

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
                ClearOriginalSourcePaths();
                FsbPassword = null;

                // A batch of the load that just went away owns no answer for the new file set: its claim is dropped
                // and the gate is left open, so a worker of the new load does not wait for the old batch. The late
                // release of the old claim carries an id that no longer matches, so it cannot open this gate.
                _batchClaim = 0;
                BatchAnswersSettled.Set();

                // The verified keywords belong to the file set that just went away. Clearing them under the same lock
                // that publishes them makes a reset and a late RecordDecryptedKey atomic: the late call either lands
                // before this clear and is dropped, or waits and publishes into the new session.
                ClearSharedEncryptionKeys();
            }

            // The decrypted copies of the previous session are released here rather than at process exit: they are
            // plain-text game audio in the shared temp folder, and a session that crashed used to leave them for up
            // to a day. The generation is bumped together with the clear, so a decrypt that is still inside
            // TryDecryptFsbFile cannot publish into the map that was just emptied.
            lock (DecryptedCacheLock)
            {
                _decryptedSessionGeneration++;

                foreach (DecryptedCacheEntry entry in DecryptedFiles.Values)
                {
                    // A reset means this session's tree no longer needs the copy, so its grace period is zero. A copy
                    // that is still open is retried by the deferred handoff instead of being deleted under the lock.
                    ScheduleDecryptedDeleteLocked(entry.Path, TimeSpan.Zero);
                }

                DecryptedFiles.Clear();
                DecryptedFileOrder.Clear();
                _decryptedCacheBytes = 0;
                _decryptedCacheCeilingReported = false;

                // There is no reader left in the cache now, so the copies scheduled above are due immediately.
                CollectDuePendingDecryptedDeletesLocked();
            }

            // The releases above only queued the copies; they are deleted here, outside the lock, before the sweep of the
            // previous runs, which drains whatever is left of this batch.
            FlushDeferredDecryptedDeletes();

            // A reset is the one point every load passes through, so the sweep of the previous runs belongs here as
            // well: the registration path only runs for a session that decrypts something, which left the plaintext of
            // a crashed run in the temp folder until the next one did.
            // It runs on a pool thread because this method is called from the load start on the UI thread: enumerating
            // the temp folder and opening a process per stale copy froze the window before any progress was reported.
            // The sweep touches only files listed in that folder, so carrying it out after the caller returns is safe.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    CleanupStaleDecryptedFiles();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"ResetEncryptedSession: the stale-copy sweep failed: {ex.Message}");
                }
            });

            // The cached folder scans belong to the file set that just went away, and the folder contents may have
            // been edited between the two loads.
            ResetFolderCandidateCache();
        }

        #endregion
        #region Folder Candidate Cache Reset
        /// <summary>
        /// Drops every cached folder scan.
        /// </summary>
        /// <remarks>
        /// The gates are dropped without being disposed: a worker of the load that just went away may still be holding
        /// or waiting on one, and a plain semaphore holds no operating-system handle until its wait handle is asked
        /// for. A worker that arrives after the clear simply creates a new gate for its root.
        /// </remarks>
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
            int claim;
            lock (PasswordLock)
            {
                // The batch of this load has been answered, or is being answered right now. A later trigger is a new
                // set of files.
                if (_batchDone)
                {
                    return;
                }

                // Only the decision is taken under the lock; the claim is what the fallback path waits for, so it is
                // published before the work starts rather than after it.
                claim = ClaimBatch();
            }

            try
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                // Probing the loaded files reads every one of them, so it runs outside PasswordLock: the UI thread
                // takes that lock during a load, and holding it across the probe made the window wait for the file
                // set to be walked.
                List<string> candidates = CollectEncryptedCandidates(loadedPaths, token);
                if (token.IsCancellationRequested || candidates.Count == 0)
                {
                    return;
                }

                // The dialog (and the headless automatic search) also runs outside PasswordLock on purpose.
                // AskEncryptionBatch blocks on the UI thread with Invoke + ShowDialog, and the UI thread also takes
                // PasswordLock during a load; holding it across that wait is what could deadlock the two against each
                // other. The batch result is merged back under the lock by RunEncryptionBatch itself.
                RunEncryptionBatch(candidates, token);
            }
            finally
            {
                // The workers that met an encrypted container meanwhile were waiting for this answer; they read it as
                // soon as the claim is released.
                lock (PasswordLock)
                {
                    ReleaseBatchClaim(claim);
                }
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

        /// <summary>
        /// How many candidates the keyword search examines before it reads the shared verified-key pool again.
        /// </summary>
        /// <remarks>
        /// A search over a large bank can spend the whole budget before its candidate list ends, so a keyword another
        /// worker verifies while the loop runs is picked up during the search instead of only at its start.
        /// </remarks>
        private const int SharedKeyRefreshInterval = 64;

        /// <summary>Upper bound on shared keys one keyword search tries before it falls back to its own candidates.</summary>
        /// <remarks>
        /// The pool is newest-first, so the key most likely to open a bank of the same game is at the front. The cap
        /// keeps a load that verified many unrelated keys from spending the whole search budget on them before the
        /// container's own settings marker is even read.
        /// </remarks>
        private const int MaxSharedKeyAttemptsPerSearch = 16;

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
        /// <remarks>
        /// The keywords the shared pool already holds are tried before the file's own and the folder's candidates, and
        /// the pool is read again every <see cref="SharedKeyRefreshInterval"/> candidates, so a keyword another worker
        /// verifies while this search runs is used without restarting it. A key the search finds is published to the
        /// same pool once it opened the container, so the other workers reuse it.
        /// </remarks>
        private static bool TryFindKeywordCore(string path, out string keyword, bool includeFolder, CancellationToken token)
        {
            keyword = null;

            byte[] probe;
            bool inconclusive;
            Exception probeFailure;
            if (!TryReadKeyProbe(path, out probe, out inconclusive, out probeFailure))
            {
                // "The container cannot be read" is not the same answer as "no keyword opens it", and only the first
                // one can be acted on, so it is recorded instead of being reported as a failed search.
                if (probeFailure != null)
                {
                    Utilities.RecordDiagnostic(string.Format(
                        "Could not read '{0}' to test a keyword: {1}",
                        Path.GetFileName(path),
                        probeFailure.Message));
                }

                return false;
            }

            // A full attempt decrypts the whole container and walks its sample table, which is far too much work
            // for a candidate list this size; the payload's leading bytes decide first. When the payload is blank
            // for the whole probe window the leading bytes cannot decide anything, so the probe is kept as a
            // pre-filter instead of being dropped: a bounded number of the candidates it rejects still reach the
            // structural validators, so a container whose payload really is blank is found as well, while the bulk
            // of the list costs no more than the header test.
            int probeFailuresAllowed = inconclusive ? MaxInconclusiveProbeFailures : 0;

            // The keywords another worker already verified are tried first, before the file-local collection and
            // before any folder walk: they open a container of the same bank without making this worker repeat the
            // expensive discovery another worker has already finished.
            var poolAttempted = new HashSet<string>(StringComparer.Ordinal);

            // Every keyword this call gave a full attempt to, so a key published twice, or published and then also
            // collected, is not decrypted a second time.
            var attemptedKeys = new HashSet<string>(StringComparer.Ordinal);

            // The budget covers the attempts only: collecting the candidates is bounded by its own scan limits.
            var budget = System.Diagnostics.Stopwatch.StartNew();
            int attempts = 0;
            int examined = 0;
            int sharedAttempts = 0;

            bool TrySharedKeys(out string foundKey, out bool abort)
            {
                foundKey = null;
                abort = false;
                foreach (string sharedKey in SnapshotSharedEncryptionKeys())
                {
                    if (poolAttempted.Contains(sharedKey) || attemptedKeys.Contains(sharedKey))
                    {
                        continue;
                    }

                    // The pool is newest-first, so the keys most likely to belong to this game are tried before the
                    // container's own candidates; the cap keeps a large pool from consuming the whole search budget.
                    if (sharedAttempts >= MaxSharedKeyAttemptsPerSearch)
                    {
                        return false;
                    }

                    if (token.IsCancellationRequested)
                    {
                        abort = true;
                        return false;
                    }

                    if (budget.Elapsed > FullDecryptionBudget)
                    {
                        System.Diagnostics.Debug.WriteLine(
                            $"FsbCrypt: no keyword for '{path}' was found within the search budget " +
                            $"({FullDecryptionBudget.TotalSeconds:0} s, {attempts} full attempts); the search stopped early.");
                        abort = true;
                        return false;
                    }

                    poolAttempted.Add(sharedKey);
                    attemptedKeys.Add(sharedKey);
                    sharedAttempts++;
                    attempts++;

                    // A pool key is tried with the full validation and not with the probe: the probe can reject a
                    // valid keyword whose bank layout it does not recognise, while the key already opened another
                    // container.
                    FsbDecryptOutcome sharedOutcome;
                    if (TryDecryptFsbFile(path, sharedKey, token, out _, out sharedOutcome))
                    {
                        foundKey = sharedKey;
                        return true;
                    }

                    if (sharedOutcome == FsbDecryptOutcome.StorageFailure)
                    {
                        Utilities.RecordDiagnostic(LastDecryptionStorageFailure ?? "Could not read the decrypted copy.");
                        abort = true;
                        return false;
                    }
                }

                return false;
            }

            string sharedKeyword;
            bool aborted;
            if (TrySharedKeys(out sharedKeyword, out aborted))
            {
                keyword = sharedKeyword;
                return true;
            }

            if (aborted)
            {
                return false;
            }

            // The list is deduplicated as it is built; the initial pool keys are already in attemptedKeys and are
            // skipped if the collection below happens to produce one of them again.
            var keys = new List<string>(16);
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            AddCandidates(keys, seenKeys, DiscoverEncryptionKeys(path, probe, includeFolder, token));

            // Discovery can take seconds and a worker may have published a key while it ran. Read the pool once more
            // before the loop, so a container with fewer than 64 candidates still gets a key published during the scan.
            if (TrySharedKeys(out sharedKeyword, out aborted))
            {
                keyword = sharedKeyword;
                return true;
            }

            if (aborted)
            {
                return false;
            }

            foreach (string candidate in keys)
            {
                examined++;

                // A worker may have verified a keyword while this loop was running, so the pool is read again here and
                // not only before the loop: the search of a large bank can spend the whole budget before its list ends,
                // and the answer may already exist by then.
                if (examined % SharedKeyRefreshInterval == 0)
                {
                    if (TrySharedKeys(out sharedKeyword, out aborted))
                    {
                        keyword = sharedKeyword;
                        return true;
                    }

                    if (aborted)
                    {
                        return false;
                    }
                }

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

                if (!attemptedKeys.Add(candidate))
                {
                    continue;
                }

                attempts++;
                FsbDecryptOutcome attemptOutcome;
                if (TryDecryptFsbFile(path, candidate, token, out _, out attemptOutcome))
                {
                    // The keyword just opened a container, so it is worth the same to every other worker of this load.
                    RegisterSharedEncryptionKey(candidate);
                    keyword = candidate;
                    return true;
                }

                if (attemptOutcome == FsbDecryptOutcome.ResourceExhausted)
                {
                    // Every further candidate would allocate the same large buffer again. Stop and say why
                    // instead of presenting the failure as a missing key or a storage error.
                    Utilities.RecordDiagnostic(
                        "The keyword search ran out of memory while validating a candidate; not all candidates were tried.");
                    return false;
                }

                if (attemptOutcome == FsbDecryptOutcome.StorageFailure)
                {
                    // The temp folder or the decrypted copy is unavailable: trying the remaining candidates would
                    // repeat the same failure until the time budget expires.
                    Utilities.RecordDiagnostic(LastDecryptionStorageFailure ?? "Could not read the decrypted copy.");
                    return false;
                }
            }

            // The last candidate can end just before a key is published, so the pool is read once more after the list.
            if (TrySharedKeys(out sharedKeyword, out aborted))
            {
                keyword = sharedKeyword;
                return true;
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
        /// The set of already listed containers is read as a snapshot under <see cref="PasswordLock"/>, so the scan of
        /// the file list does not run while that lock is held. Containers that already went through a dialog are
        /// skipped, and every remaining one is listed, so a folder is answered in one dialog instead of one dialog
        /// per re-trigger.
        /// </remarks>
        private static List<string> CollectEncryptedCandidates(IEnumerable<string> loadedPaths,
            CancellationToken token)
        {
            var candidates = new List<string>();
            if (loadedPaths == null)
            {
                return candidates;
            }

            // The batch writes this set under PasswordLock, so it is copied instead of being read while the files are
            // probed: the probe below can take as long as the file set is large.
            HashSet<string> attempted;
            lock (PasswordLock)
            {
                attempted = new HashSet<string>(BatchAttempted, StringComparer.OrdinalIgnoreCase);
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in loadedPaths)
            {
                // Probing a file reads it, so a cancelled load stops probing instead of listing the rest.
                if (token.IsCancellationRequested)
                {
                    break;
                }

                if (string.IsNullOrEmpty(file) || !seen.Add(file) || attempted.Contains(file))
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

                    string keyword;
                    if (!answers.TryGetValue(file, out keyword) || keyword.Length == 0)
                    {
                        // Nothing was typed for this row, so the session default is tried before asking again.
                        string sessionPassword;
                        lock (PasswordLock)
                        {
                            sessionPassword = FsbPassword;
                        }

                        FsbDecryptOutcome sessionOutcome = FsbDecryptOutcome.NotDecrypted;
                        if (!string.IsNullOrEmpty(sessionPassword)
                            && TryDecryptFsbFile(file, sessionPassword, token, out _, out sessionOutcome))
                        {
                            // The session keyword opened this container as well, so it is recorded for the file and
                            // published to the pool the other workers read.
                            RecordDecryptedKey(file, sessionPassword);
                            continue;
                        }

                        if (sessionOutcome == FsbDecryptOutcome.StorageFailure)
                        {
                            Utilities.RecordDiagnostic(LastDecryptionStorageFailure ?? "Could not read the decrypted copy.");
                            return;
                        }

                        stillFailing.Add(file);
                        continue;
                    }

                    supplied++;
                    suppliedAny = true;
                    FsbDecryptOutcome keywordOutcome;
                    if (TryDecryptFsbFile(file, keyword, token, out _, out keywordOutcome))
                    {
                        // The per-file answer is written under PasswordLock - the dialog now runs outside it, so a
                        // UI-thread reader (ResetEncryptedSession, ConfirmPassword) can observe these fields - and the
                        // keyword is published to the shared pool right after, so the remaining containers and every
                        // worker of this load are opened with it instead of searching again.
                        RecordDecryptedKey(file, keyword);
                    }
                    else
                    {
                        if (keywordOutcome == FsbDecryptOutcome.StorageFailure)
                        {
                            Utilities.RecordDiagnostic(LastDecryptionStorageFailure ?? "Could not read the decrypted copy.");
                            return;
                        }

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
                        FsbDecryptOutcome retryOutcome;
                        if (!TryDecryptFsbFile(pending[i], sessionKey, token, out _, out retryOutcome))
                        {
                            if (retryOutcome == FsbDecryptOutcome.StorageFailure)
                            {
                                Utilities.RecordDiagnostic(LastDecryptionStorageFailure ?? "Could not read the decrypted copy.");
                                return;
                            }
                            continue;
                        }

                        // The session keyword opened this container too, so it is recorded and shared like any other
                        // verified keyword.
                        RecordDecryptedKey(pending[i], sessionKey);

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
                "If the automatic search still fails, this container uses a variant the program does not implement.\n\n" +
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

        /// <summary>Largest part of an asset file the key search scans.</summary>
        private const long MaxAssetScanBytes = 1024L * 1024 * 1024;

        /// <summary>Bytes read per chunk by the asset marker scan (kept below the LOH threshold).</summary>
        private const int AssetScanChunkBytes = 64 * 1024;

        /// <summary>Marker occurrences one asset file contributes.</summary>
        private const int MaxAssetMarkerHits = 32;

        /// <summary>Upper bound on the candidates one asset file contributes, so one file cannot exhaust the folder cap.</summary>
        private const int MaxAssetFileCandidates = 64;

        /// <summary>Upper bound on the candidates one folder's asset scan contributes.</summary>
        private const int MaxSettingsMarkerCandidates = 4096;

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
        /// Wall-clock bound of the asset marker scan of one folder.
        /// </summary>
        /// <remarks>
        /// The caps above bound how much of one asset is walked, not how long a slow, removable or network folder takes
        /// to answer, so a directory of large assets could hold a search worker for minutes with every cap respected.
        /// The bound is the one the folder scan in <c>Utilities.FsbKeys.cs</c> already applies to its own walk.
        /// </remarks>
        private static readonly TimeSpan SettingsMarkerScanBudgetSpan = TimeSpan.FromSeconds(15);

        /// <summary>
        /// Wall-clock bound of one asset marker scan, and the record of whether the scan was cut short.
        /// </summary>
        /// <remarks>
        /// A scan that stopped at the bound returned a subset of the folder. Such a result answers the container that
        /// is being opened, but it is never stored: a cached subset used to answer every later search of the same
        /// folder for the lifetime of the entry.
        /// </remarks>
        private sealed class SettingsMarkerScanBudget
        {
            private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

            /// <summary>Gets or sets whether the scan returned a subset of the folder.</summary>
            public bool Truncated { get; set; }

            /// <summary>
            /// Marks the scan as truncated when its wall-clock bound is used up.
            /// </summary>
            /// <returns><c>true</c> when the caller has to stop scanning.</returns>
            public bool Stop()
            {
                if (_clock.Elapsed < SettingsMarkerScanBudgetSpan)
                {
                    return false;
                }

                Truncated = true;
                return true;
            }
        }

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
        /// The scan of the folder is bounded by <see cref="SettingsMarkerScanBudgetSpan"/>: one budget is started when
        /// the folder is read and passed to every asset of it, so the bound covers the whole folder rather than one
        /// file, and a folder that runs out of it is answered with the subset collected so far and is not cached.
        /// The folder is listed with <see cref="Directory.EnumerateFiles(string,string,SearchOption)"/> one entry at a
        /// time rather than materialised in one call, and the budget and the token are observed between two entries, so
        /// the bound covers the walk of the listing itself and not only the files that walk produced.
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

            return UnderFolderGate(cacheKey, token, () =>
            {
                cached = TryGetCachedFolderCandidates(cacheKey, writeTicks);
                if (cached != null)
                {
                    return cached;
                }

                // One budget covers the whole folder, so the bound is a bound on the scan rather than on one asset of
                // it. The clock is started here, before the first file is opened, and it is read between two
                // enumeration steps as well: materialising the whole listing first meant a folder with tens of
                // thousands of assets - or one on a removable or network drive - was walked to its end before the
                // first check ran, so the bound only started protecting anything after the slow part was over.
                var scan = new SettingsMarkerScanBudget();
                bool truncated = false;
                IEnumerator<string> assets = null;
                try
                {
                    assets = Directory.EnumerateFiles(directory, "*.assets", SearchOption.TopDirectoryOnly)
                        .GetEnumerator();

                    while (true)
                    {
                        // Checked before the next entry is pulled from the folder, so a listing that is itself slow
                        // stops at the bound instead of being walked to its end.
                        if (token.IsCancellationRequested)
                        {
                            break;
                        }

                        if (scan.Stop())
                        {
                            truncated = true;
                            break;
                        }

                        if (!assets.MoveNext())
                        {
                            break;
                        }

                        // ... and again before this entry is opened, which is the check the former array-based loop
                        // made at the top of its body.
                        if (keys.Count >= MaxSettingsMarkerCandidates || scan.Stop())
                        {
                            truncated = true;
                            break;
                        }

                        string assetPath = assets.Current;
                        foreach (string key in FindKeysInAsset(assetPath, token, scan, out bool fileTruncated))
                        {
                            truncated |= fileTruncated;
                            if (keys.Count >= MaxSettingsMarkerCandidates)
                            {
                                truncated = true;
                                break;
                            }

                            if (!keys.Contains(key))
                            {
                                keys.Add(key);
                            }
                        }

                        // A folder of assets that each answer within the bound still stops at the bound instead of walking
                        // every one of them.
                        if (scan.Truncated)
                        {
                            truncated = true;
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    // A listing that fails part-way is a subset as well: the entries it did not reach are unknown, so
                    // the answer is logged and marked truncated instead of being stored as the folder's answer.
                    System.Diagnostics.Debug.WriteLine($"FsbCrypt: cannot list the assets of '{directory}': {ex.Message}");
                    truncated = true;
                }
                finally
                {
                    if (assets != null)
                    {
                        assets.Dispose();
                    }
                }

                // A cancelled or partially scanned folder is not a complete answer, so it must not serve later
                // searches from the cache with the subset it happened to collect.
                if (!token.IsCancellationRequested && !truncated)
                {
                    StoreFolderCandidates(cacheKey, writeTicks, keys);
                }

                return keys;
            });
        }

        /// <summary>
        /// Finds every FMOD settings marker in one asset file, in bounded memory.
        /// </summary>
        /// <param name="assetPath">Asset file to scan.</param>
        /// <param name="token">Cancellation token; checked once per chunk.</param>
        /// <returns>The candidates, possibly empty.</returns>
        private static List<string> FindKeysInAsset(string assetPath, CancellationToken token)
        {
            return FindKeysInAsset(assetPath, token, out _);
        }

        /// <summary>
        /// Finds every FMOD settings marker in one asset file, in bounded memory, and reports a truncated scan.
        /// </summary>
        /// <param name="assetPath">Asset file to scan.</param>
        /// <param name="token">Cancellation token; checked once per chunk.</param>
        /// <param name="truncated">Receives <c>true</c> when a cap or a read error stopped the scan early.</param>
        /// <returns>The candidates, possibly empty.</returns>
        /// <remarks>
        /// A single file scanned on its own gets a budget of its own; the folder scan passes the one it shares with the
        /// other assets, so this overload is the entry point for a caller that scans one file.
        /// </remarks>
        private static List<string> FindKeysInAsset(string assetPath, CancellationToken token, out bool truncated)
        {
            return FindKeysInAsset(assetPath, token, new SettingsMarkerScanBudget(), out truncated);
        }

        /// <summary>
        /// Finds every FMOD settings marker in one asset file, in bounded memory, and reports a truncated scan.
        /// </summary>
        /// <param name="assetPath">Asset file to scan.</param>
        /// <param name="token">Cancellation token; checked once per chunk.</param>
        /// <param name="scan">
        /// Wall-clock bound shared with the other assets of the folder; a file that runs it out stops the scan.
        /// </param>
        /// <param name="truncated">Receives <c>true</c> when a cap, the time bound or a read error stopped the scan early.</param>
        /// <returns>The candidates, possibly empty.</returns>
        /// <remarks>
        /// The file is walked in <see cref="AssetScanChunkBytes"/> chunks with a marker-length overlap, so a marker
        /// that straddles a chunk boundary is found exactly once. The tokens of one occurrence are read from a second,
        /// tiny read of the same 576-byte window the former whole-file scan passed to <see cref="FindKeyTokens"/>, so
        /// the first occurrence produces byte-for-byte the same tokens as before; later occurrences only append
        /// candidates that were not collected yet.
        /// The clock of <paramref name="scan"/> is observed once per chunk, so a file whose bytes arrive slowly from a
        /// network or a removable drive also stops at the shared bound, between two chunk reads.
        /// </remarks>
        private static List<string> FindKeysInAsset(string assetPath, CancellationToken token,
            SettingsMarkerScanBudget scan, out bool truncated)
        {
            var keys = new List<string>();
            truncated = false;
            try
            {
                var info = new FileInfo(assetPath);
                if (!info.Exists || info.Length <= 0)
                {
                    return keys;
                }

                byte[] pattern = Encoding.ASCII.GetBytes(FmodSettingsMarker);
                using (var stream = new FileStream(assetPath, FileMode.Open, FileAccess.Read, FileShare.Read,
                           0x1000, FileOptions.SequentialScan))
                {
                    long fileLength = stream.Length;
                    long scanLimit = Math.Min(fileLength, MaxAssetScanBytes);
                    if (scanLimit < pattern.Length)
                    {
                        return keys;
                    }

                    if (fileLength > scanLimit)
                    {
                        truncated = true;
                    }

                    var buffer = new byte[AssetScanChunkBytes];
                    var window = new byte[FmodSettingsWindowBefore + FmodSettingsWindowAfter];
                    long readOffset = 0;
                    int carried = 0;
                    int hits = 0;

                    while (readOffset < scanLimit)
                    {
                        if (token.IsCancellationRequested)
                        {
                            break;
                        }

                        if (hits >= MaxAssetMarkerHits || keys.Count >= MaxAssetFileCandidates)
                        {
                            truncated = true;
                            break;
                        }

                        // The clock is read once per chunk, so a file that arrives slowly from a network or a
                        // removable drive stops at the shared bound instead of holding the search worker for the whole
                        // of it. The scan is reported as truncated, which is what keeps the subset out of the cache.
                        if (scan.Stop())
                        {
                            truncated = true;
                            break;
                        }

                        int want = (int)Math.Min(buffer.Length - carried, scanLimit - readOffset);
                        if (want <= 0)
                        {
                            break;
                        }

                        stream.Position = readOffset;
                        int read = ReadAssetChunk(stream, buffer, carried, want);
                        if (read <= 0)
                        {
                            truncated = true;
                            break;
                        }

                        int valid = carried + read;
                        long bufferBase = readOffset - carried;
                        int last = valid - pattern.Length;
                        int from = 0;
                        while (from <= last)
                        {
                            int hit = IndexOfBytes(buffer, valid, pattern, from);
                            if (hit < 0 || hit > last)
                            {
                                break;
                            }

                            hits++;
                            AppendWindowTokens(stream, fileLength, bufferBase + hit, window, keys);
                            if (hits >= MaxAssetMarkerHits || keys.Count >= MaxAssetFileCandidates)
                            {
                                truncated = true;
                                break;
                            }

                            from = hit + 1;
                        }

                        int keep = Math.Min(pattern.Length - 1, valid);
                        if (keep > 0)
                        {
                            Array.Copy(buffer, valid - keep, buffer, 0, keep);
                        }

                        carried = keep;
                        readOffset += read;
                    }
                }
            }
            catch (Exception ex)
            {
                // Best effort: an unreadable file contributes the tokens collected so far. The reason is recorded so
                // a failed automatic search can be told apart from a file that simply contains no keyword.
                System.Diagnostics.Debug.WriteLine($"FsbCrypt: cannot collect key tokens from '{assetPath}': {ex.Message}");
            }

            return keys;
        }

        #endregion
        #region Asset Token Extraction & Byte Search
        /// <summary>
        /// Appends the key-like tokens of the window around one marker occurrence.
        /// </summary>
        /// <param name="stream">Stream the asset is being scanned from.</param>
        /// <param name="fileLength">Length of the asset file, used to clamp the window at its end.</param>
        /// <param name="markerOffset">Absolute offset of the marker.</param>
        /// <param name="window">Reused window buffer.</param>
        /// <param name="keys">Candidate list to extend.</param>
        private static void AppendWindowTokens(FileStream stream, long fileLength, long markerOffset, byte[] window,
            List<string> keys)
        {
            long start = Math.Max(0, markerOffset - FmodSettingsWindowBefore);
            long end = Math.Min(fileLength, markerOffset + FmodSettingsWindowAfter);
            int wanted = (int)(end - start);
            if (wanted <= 0 || wanted > window.Length)
            {
                return;
            }

            long resume = stream.Position;
            stream.Position = start;

            int read = 0;
            while (read < wanted)
            {
                int chunk = stream.Read(window, read, wanted - read);
                if (chunk <= 0)
                {
                    break;
                }

                read += chunk;
            }

            stream.Position = resume;

            foreach (string token in FindKeyTokens(window, 0, read))
            {
                if (keys.Count >= MaxAssetFileCandidates)
                {
                    return;
                }

                if (!keys.Contains(token))
                {
                    keys.Add(token);
                }
            }
        }

        /// <summary>
        /// Fills the requested part of the buffer, stopping early only at the end of the file.
        /// </summary>
        /// <param name="stream">Stream to read from.</param>
        /// <param name="buffer">Buffer to fill.</param>
        /// <param name="offset">Offset to fill at.</param>
        /// <param name="count">Number of bytes wanted.</param>
        /// <returns>The number of bytes that were read.</returns>
        private static int ReadAssetChunk(FileStream stream, byte[] buffer, int offset, int count)
        {
            int read = 0;
            while (read < count)
            {
                int chunk = stream.Read(buffer, offset + read, count - read);
                if (chunk <= 0)
                {
                    break;
                }

                read += chunk;
            }

            return read;
        }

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
            return IndexOfBytes(data, data == null ? 0 : data.Length, pattern, from);
        }

        /// <summary>
        /// Returns the first occurrence of a byte pattern inside the first <paramref name="count"/> bytes.
        /// </summary>
        /// <param name="data">Buffer to search.</param>
        /// <param name="count">Number of valid bytes at the front of the buffer.</param>
        /// <param name="pattern">Pattern to find.</param>
        /// <param name="from">Start offset.</param>
        /// <returns>The match offset, or -1.</returns>
        private static int IndexOfBytes(byte[] data, int count, byte[] pattern, int from)
        {
            if (data == null || pattern == null || pattern.Length == 0)
            {
                return -1;
            }

            count = Math.Min(count, data.Length);
            if (count < pattern.Length)
            {
                return -1;
            }

            int last = count - pattern.Length;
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
            return TryDecryptEncryptedFsb(path, progressReporter, CancellationToken.None, out decryptedPath);
        }

        /// <summary>
        /// Decrypts the container at <paramref name="path"/> so it can be parsed, honouring a cancellation token.
        /// </summary>
        /// <param name="path">Container path that could not be read as a plain FSB file.</param>
        /// <param name="progressReporter">Optional status reporter.</param>
        /// <param name="token">Token of the load this runs under; cancelling it aborts the decryption.</param>
        /// <param name="decryptedPath">Receives the decrypted copy path on success.</param>
        /// <returns><c>true</c> when a decrypted container is available for parsing.</returns>
        /// <remarks>
        /// The load path used to pass <see cref="CancellationToken.None"/> to every decryption, so closing the window or
        /// cancelling a load left a multi-gigabyte plaintext copy streaming to completion.
        /// </remarks>
        public static bool TryDecryptEncryptedFsb(string path, Action<string, int> progressReporter,
            CancellationToken token, out string decryptedPath)
        {
            decryptedPath = null;

            string keyword;
            string sessionPassword;
            bool sessionConfirmed;

            // Cancelled before anything was tried: report "no decrypted copy" without writing one.
            if (token.IsCancellationRequested)
            {
                return false;
            }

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
            FsbDecryptOutcome outcome = FsbDecryptOutcome.NotDecrypted;
            if (!string.IsNullOrEmpty(keyword)
                && TryDecryptFsbFile(path, keyword, token, out decryptedPath, out outcome))
            {
                ConfirmPassword();
                ReportDecrypted(progressReporter, path);
                return true;
            }

            // The load was cancelled while the container was being decrypted; do not fall through to the key prompt
            // and the batch wait, which would run on a load the user already abandoned.
            if (token.IsCancellationRequested)
            {
                return false;
            }

            if (outcome == FsbDecryptOutcome.StorageFailure)
            {
                return ReportStorageFailure(progressReporter);
            }

            // A key that already opened one container is reused without asking again.
            if (!string.IsNullOrEmpty(sessionPassword))
            {
                if (TryDecryptFsbFile(path, sessionPassword, token, out decryptedPath, out outcome))
                {
                    ConfirmPassword();
                    ReportDecrypted(progressReporter, path);
                    return true;
                }

                if (outcome == FsbDecryptOutcome.StorageFailure)
                {
                    return ReportStorageFailure(progressReporter);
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
            // second dialog appears for files the user already answered. When that load-time batch is still running,
            // the answer it is about to produce is waited for instead of reporting that no keyword applies.
            bool runBatch = false;
            bool waitForBatch = false;
            int claim = 0;
            List<string> batchCandidates = null;
            lock (PasswordLock)
            {
                if (!_batchDone)
                {
                    claim = ClaimBatch();
                    runBatch = true;
                    batchCandidates = CollectEncryptedCandidates(path);
                }
                else if (_batchClaim != 0)
                {
                    waitForBatch = true;
                }
            }

            if (runBatch)
            {
                try
                {
                    if (batchCandidates != null && batchCandidates.Count > 0)
                    {
                        RunEncryptionBatch(batchCandidates, token);
                    }
                }
                finally
                {
                    lock (PasswordLock)
                    {
                        ReleaseBatchClaim(claim);
                    }
                }
            }
            else if (waitForBatch)
            {
                // Bounded: a batch that never answers must not turn one encrypted container into a hung worker.
                WaitForBatchAnswers(token);
            }

            lock (PasswordLock)
            {
                BatchKeys.TryGetValue(path, out keyword);
            }

            if (!string.IsNullOrEmpty(keyword)
                && TryDecryptFsbFile(path, keyword, token, out decryptedPath, out outcome))
            {
                ConfirmPassword();
                ReportDecrypted(progressReporter, path);
                return true;
            }

            if (token.IsCancellationRequested)
            {
                return false;
            }

            if (outcome == FsbDecryptOutcome.StorageFailure)
            {
                return ReportStorageFailure(progressReporter);
            }

            progressReporter?.Invoke(
                $"[WARNING] '{Path.GetFileName(path)}' looks encrypted but no supplied keyword decrypted it.", 100);
            return false;
        }

        #endregion
        #region Decrypt Failure Reporting
        /// <summary>
        /// Reports a storage failure through both the diagnostic channel and the caller's status reporter.
        /// </summary>
        /// <param name="progressReporter">Optional status reporter.</param>
        /// <returns>Always <c>false</c>, so callers can use it as a return expression.</returns>
        private static bool ReportStorageFailure(Action<string, int> progressReporter)
        {
            string message = LastDecryptionStorageFailure ?? "Could not read the decrypted copy.";
            Utilities.RecordDiagnostic(message);
            progressReporter?.Invoke("[ERROR] " + message, 100);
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
