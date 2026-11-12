/**
 * @file Utilities.FsbCrypt.cs
 * @brief Partial of the Utilities helper class: decryption of password-protected FSB containers.
 *
 * @details
 * One part of the partial <c>Utilities</c> class. Some FSB files are XOR/permutation encrypted with a keyword, which
 * hides even the signature, so they have to be decrypted before the header can be parsed. The two algorithms match
 * the ones fsbext implements (Luigi Auriemma, GPL-2.0-or-later): every byte is passed through a fixed bit
 * permutation, combined with the password repeated over the file. Algorithm 0 applies the permutation after the
 * XOR, algorithm 1 before it.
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
        public static void CryptFsbBuffer(byte[] data, int offset, int count, string password, int algorithm, ref int keyPosition)
        {
            if (data == null || count <= 0)
            {
                return;
            }

            byte[] key = string.IsNullOrEmpty(password) ? EmptyPasswordKey : Encoding.ASCII.GetBytes(password);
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

        /// <summary>Highest FSB5 codec id this validation accepts.</summary>
        private const int MaxFsb5CodecId = 20;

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
                const int Fsb5HeaderSize = 0x3C;
                int required = requireWholeContainer ? Fsb5HeaderSize : 0x1C;
                if (data.Length < offset + required)
                {
                    return false;
                }

                int headerVersion = BitConverter.ToInt32(data, offset + 0x04);
                int numSamples = BitConverter.ToInt32(data, offset + 0x08);
                int sampleHeadersSize = BitConverter.ToInt32(data, offset + 0x0C);
                int nameTableSize = BitConverter.ToInt32(data, offset + 0x10);
                int dataSize = BitConverter.ToInt32(data, offset + 0x14);
                int codec = BitConverter.ToInt32(data, offset + 0x18);
                if (headerVersion < 0 || headerVersion > 5
                    || numSamples < 1 || numSamples > 0x100000
                    || sampleHeadersSize < 0 || sampleHeadersSize > MaxFsbHeaderTableSize
                    || nameTableSize < 0 || nameTableSize > MaxFsbHeaderTableSize
                    || dataSize <= 0
                    || codec < 0 || codec > MaxFsb5CodecId)
                {
                    return false;
                }

                long dataStart = (long)offset + Fsb5HeaderSize + sampleHeadersSize + nameTableSize;
                return !requireWholeContainer || dataStart <= data.Length;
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
                // FSB1 has no sample header size field: the table is always 64 bytes per sample.
                return !requireWholeContainer || data.Length >= offset + 16 + (long)legacySamples * 64;
            }

            if (data.Length < offset + (requireWholeContainer ? 0x18 : 0x0C))
            {
                return false;
            }

            int legacyHeaders = BitConverter.ToInt32(data, offset + 0x08);
            return legacyHeaders >= 0x40 && legacyHeaders <= MaxFsbHeaderTableSize;
        }

        #endregion
        #region Container Consistency Checks
        /// <summary>
        /// Reports whether a decrypted container is consistent beyond its main header.
        /// </summary>
        /// <param name="path">Decrypted copy.</param>
        /// <param name="offset">Offset of the container inside the copy.</param>
        /// <returns><c>true</c> when the sample table can be walked.</returns>
        /// <remarks>
        /// The keystream repeats with the key length, so a password longer than the real one still decodes the main
        /// header and only corrupts what follows it. For FSB5 the sample table is walked the same way the parser
        /// walks it, which rejects those keys; the legacy formats keep the check their header already provides.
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

                    if (signature[3] != (byte)'5')
                    {
                        return true;
                    }
                }

                return ParseFsb5SampleTable(path, offset) != null;
            }
            catch (Exception)
            {
                return false;
            }
        }

        #endregion
        #region Container Offset Probing
        /// <summary>
        /// Finds the first offset that holds a plausible FSB container.
        /// </summary>
        /// <param name="data">Buffer to scan.</param>
        /// <returns>The offset, or -1 when none is found.</returns>
        private static int FindFsbContainerOffset(byte[] data)
        {
            if (data == null)
            {
                return -1;
            }

            for (int i = 0; i + FSB_SIGNATURE_SIZE <= data.Length; i++)
            {
                if (data[i] == (byte)'F' && data[i + 1] == (byte)'S' && data[i + 2] == (byte)'B'
                    && data[i + 3] >= (byte)'1' && data[i + 3] <= (byte)'5'
                    && LooksLikeFsbContainer(data, i))
                {
                    return i;
                }
            }

            return -1;
        }

        #endregion
        #region Temp File Deletion Helper
        /// <summary>
        /// Removes a decrypted copy whose keyword turned out to be wrong.
        /// </summary>
        /// <param name="path">Copy to remove.</param>
        private static void DeleteTemp(string path)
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
        /// The leading bytes select the algorithm for a whole-file FSB; if it fails the other one is not tried. The temporary copy is
        /// removed when the process exits, and each (source file, password) pair is decrypted only once per session while its copy is cached.
        /// </remarks>
        public static bool TryDecryptFsbFile(string sourcePath, string password, out string decryptedPath)
        {
            decryptedPath = null;
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                return false;
            }

            lock (DecryptedCacheLock)
            {
                // The cache is keyed by password as well: the same file decrypted with another password is a
                // different result, and reusing the first one would accept an invalid password.
                string cacheKey = sourcePath + "\n" + (password ?? string.Empty);
                if (DecryptedFiles.TryGetValue(cacheKey, out decryptedPath) && File.Exists(decryptedPath))
                {
                    return true;
                }

                byte[] original;
                try
                {
                    original = File.ReadAllBytes(sourcePath);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: cannot read '{sourcePath}': {ex.Message}");
                    return false;
                }

                // The leading bytes say which algorithm applies, so the container is decrypted once instead of once
                // per algorithm - the second pass used to decrypt the whole file only to throw it away.
                int chosen = ChooseAlgorithm(original, password);
                if (chosen >= 0)
                {
                    int algorithm = chosen;
                    byte[] candidate = (byte[])original.Clone();
                    int keyPosition = 0;
                    CryptFsbBuffer(candidate, 0, candidate.Length, password, algorithm, ref keyPosition);

                    if (!LooksLikeFsbContainer(candidate, 0))
                    {
                        return false;
                    }

                    string tempPath = Path.Combine(Path.GetTempPath(),
                        "fsbdec_" + Guid.NewGuid().ToString("N") + ".fsb");
                    try
                    {
                        File.WriteAllBytes(tempPath, candidate);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: cannot write '{tempPath}': {ex.Message}");
                        return false;
                    }

                    // The header alone is far too weak a test: the keystream repeats with the key length, so a key
                    // that is longer than the real one still decodes the main header while corrupting everything
                    // after it. Walking the sample table proves the header came out whole.
                    if (!IsConsistentContainer(tempPath, 0))
                    {
                        DeleteTemp(tempPath);
                        return false;
                    }

                    DecryptedFiles[cacheKey] = tempPath;
                    RegisterDecryptedCleanup();
                    decryptedPath = tempPath;
                    System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: decrypted '{sourcePath}' with algorithm {algorithm}.");
                    return true;
                }

                // FMOD bank containers keep the FSB payload encrypted in place, so decrypting the whole file above
                // never produces a signature. Only the "SND " chunk data is transformed in that layout.
                byte[] bankPayload;
                if (TryDecryptBankPayload(original, password, out bankPayload))
                {
                    string bankPath = Path.Combine(Path.GetTempPath(),
                        "fsbdec_" + Guid.NewGuid().ToString("N") + ".fsb");
                    try
                    {
                        File.WriteAllBytes(bankPath, bankPayload);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: cannot write '{bankPath}': {ex.Message}");
                        return false;
                    }

                    int payloadOffset = FindFsbContainerOffset(bankPayload);
                    if (payloadOffset < 0 || !IsConsistentContainer(bankPath, payloadOffset))
                    {
                        DeleteTemp(bankPath);
                        return false;
                    }

                    DecryptedFiles[cacheKey] = bankPath;
                    RegisterDecryptedCleanup();
                    decryptedPath = bankPath;
                    System.Diagnostics.Debug.WriteLine($"TryDecryptFsbFile: decrypted the bank payload of '{sourcePath}'.");
                    return true;
                }

                return false;
            }
        }

        #endregion
        #region Bank Payload Decryption
        /// <summary>
        /// Decrypts the encrypted FSB payload of an FMOD bank container in place.
        /// </summary>
        /// <param name="original">Container contents.</param>
        /// <param name="password">Password to try.</param>
        /// <param name="decrypted">Receives the container with its payload decrypted.</param>
        /// <returns><c>true</c> when the payload decrypted into a valid FSB container.</returns>
        /// <remarks>
        /// The container header stays readable ("RIFF" / "FEV FMT "), and only the "SND " chunk data is encrypted,
        /// which is why the whole-file pass cannot succeed for this layout. Leading zero padding before the payload
        /// is skipped, and the region is re-encrypted from its own key position.
        /// </remarks>
        private static bool TryDecryptBankPayload(byte[] original, string password, out byte[] decrypted)
        {
            decrypted = null;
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
                    int dataStart = offset + 8;
                    int dataEnd = offset + 8 + size;
                    while (dataStart < dataEnd && original[dataStart] == 0)
                    {
                        dataStart++;
                    }

                    for (int algorithm = 0; algorithm < 2; algorithm++)
                    {
                        byte[] candidate = (byte[])original.Clone();
                        int keyPosition = 0;
                        CryptFsbBuffer(candidate, dataStart, dataEnd - dataStart, password, algorithm, ref keyPosition);
                        if (LooksLikeFsbContainer(candidate, dataStart))
                        {
                            decrypted = candidate;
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
        /// Registers the process-exit cleanup for decrypted temporary files.
        /// </summary>
        private static void RegisterDecryptedCleanup()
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
        #region Password Lock & Batch State
        /// <summary>Serialises keyword acquisition so parallel file analysis cannot open several dialogs.</summary>
        private static readonly object PasswordLock = new object();

        /// <summary>Key candidates already searched for, per folder.</summary>
        private static readonly Dictionary<string, List<string>> DiscoveryCache =
            new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Whether the current <see cref="FsbPassword"/> actually opened a container already.</summary>
        private static bool _passwordConfirmed;

        /// <summary>Whether the encrypted-file dialog was already answered in this session.</summary>
        private static bool _batchDone;

        /// <summary>Keyword the dialog produced for each container.</summary>
        private static readonly Dictionary<string, string> BatchKeys =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Most containers listed in one dialog.</summary>
        private const int MaxBatchFiles = 200;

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
                BatchKeys.Clear();
                FsbPassword = null;
            }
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
            lock (PasswordLock)
            {
                if (_batchDone)
                {
                    return;
                }

                _batchDone = true;

                List<string> candidates = CollectEncryptedCandidates(loadedPaths);
                if (candidates.Count > 0)
                {
                    RunEncryptionBatch(candidates);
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
            keyword = null;

            byte[] probe;
            if (!TryReadKeyProbe(path, out probe))
            {
                return false;
            }

            foreach (string candidate in DiscoverEncryptionKeys(path, probe))
            {
                // A full attempt decrypts the whole container and walks its sample table, which is far too much work
                // for a candidate list this size; the payload's leading bytes decide first.
                if (!MatchesKeyProbe(probe, candidate))
                {
                    continue;
                }

                if (TryDecryptFsbFile(path, candidate, out _))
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

                    // An unknown signature means encryption unless a plain FSB signature shows up in the first block.
                    int probe = (int)Math.Min(info.Length, 65536);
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
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Collects the containers of a file list that need a keyword.
        /// </summary>
        /// <param name="loadedPaths">Containers discovered for this load.</param>
        /// <returns>The candidate paths.</returns>
        private static List<string> CollectEncryptedCandidates(IEnumerable<string> loadedPaths)
        {
            var candidates = new List<string>();
            if (loadedPaths == null)
            {
                return candidates;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in loadedPaths)
            {
                if (candidates.Count >= MaxBatchFiles)
                {
                    break;
                }

                if (string.IsNullOrEmpty(file) || !seen.Add(file))
                {
                    continue;
                }

                if (LooksLikeEncryptedContainer(file))
                {
                    candidates.Add(file);
                }
            }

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
                    if (TryFindKeyword(file, out keyword))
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

            for (int pass = 0; pass < MaxPasses && pending.Count > 0; pass++)
            {
                Dictionary<string, string> answers = AskEncryptionBatch(pending, rejected);
                if (answers == null)
                {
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
                        if (!string.IsNullOrEmpty(FsbPassword) && TryDecryptFsbFile(file, FsbPassword, out _))
                        {
                            _passwordConfirmed = true;
                            continue;
                        }

                        stillFailing.Add(file);
                        continue;
                    }

                    supplied++;
                    if (TryDecryptFsbFile(file, keyword, out _))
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
            }

            // A keyword was tried and rejected and the file stayed closed: explain what to do and where to report it.
            if (pending.Count > 0 && rejected.Count > 0)
            {
                ShowEncryptionHelp(pending[0]);
            }
        }

        /// <summary>
        /// Explains what to do when no keyword opens the container, and where to report an unsupported variant.
        /// </summary>
        /// <param name="sourcePath">Container that could not be opened.</param>
        private static void ShowEncryptionHelp(string sourcePath)
        {
            const string message =
                "The keyword for this container could not be found automatically, and the keyword entered did not open it.\n\n" +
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

        /// <summary>Shortest key this search accepts.</summary>
        private const int MinDiscoveredKeyLength = 6;

        /// <summary>Longest key this search accepts.</summary>
        private const int MaxDiscoveredKeyLength = 64;

        /// <summary>Largest asset file the key search reads.</summary>
        private const long MaxAssetScanBytes = 256L * 1024 * 1024;

        /// <summary>
        /// Tries to recover the bank key from the game's Unity data beside the container.
        /// </summary>
        /// <param name="sourcePath">Container being opened.</param>
        /// <returns>The candidate key, or <c>null</c> when none is found.</returns>
        /// <remarks>
        /// The FMOD Unity integration serialises its settings into a *.assets file, and the bank encryption key sits
        /// beside the "FMODStudioSettings" marker there. Scanning the container's parent folders for that marker
        /// lets the password be filled in automatically instead of being typed on every run.
        /// </remarks>
        private static string TryDiscoverEncryptionKey(string sourcePath)
        {
            byte[] probe;
            TryReadKeyProbe(sourcePath, out probe);
            List<string> keys = DiscoverEncryptionKeys(sourcePath, probe);
            return keys.Count > 0 ? keys[0] : null;
        }

        /// <summary>
        /// Collects the keyword candidates the container and its neighbourhood suggest.
        /// </summary>
        /// <param name="sourcePath">Container being opened.</param>
        /// <param name="probe">Leading bytes of the encrypted payload, used for the header reconstruction.</param>
        /// <returns>The candidates, possibly empty.</returns>
        private static List<string> DiscoverEncryptionKeys(string sourcePath, byte[] probe)
        {
            var keys = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);

            // Step one: read the keyword off the container's own ciphertext. The password repeats, and the zero
            // bytes of the sample table leave it visible, so this needs no other file at all.
            AddCandidates(keys, seen, RecoverKeysFromRepeats(probe));

            // The FMOD Unity settings marker names the key directly, so it comes before the broader guesses.
            AddCandidates(keys, seen, GetFolderCandidates(sourcePath));

            // Then whatever this container says about itself: its name and the strings it holds.
            AddCandidates(keys, seen, CollectContainerCandidates(sourcePath));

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
        #region Folder Candidate Caching
        /// <summary>Serialises folder wide candidate collection so parallel searches do not repeat the same scan.</summary>
        private static readonly object FolderComputeLock = new object();

        /// <summary>
        /// Returns the folder wide candidates, computing them once per folder.
        /// </summary>
        /// <param name="sourcePath">Container being opened.</param>
        /// <returns>The candidates, possibly empty.</returns>
        private static List<string> GetFolderCandidates(string sourcePath)
        {
            lock (FolderComputeLock)
            {
                return ComputeFolderCandidates(sourcePath);
            }
        }

        /// <summary>
        /// Computes the folder wide candidates; the caller holds <see cref="FolderComputeLock"/>.
        /// </summary>
        /// <param name="sourcePath">Container being opened.</param>
        /// <returns>The candidates, possibly empty.</returns>
        private static List<string> ComputeFolderCandidates(string sourcePath)
        {
            string directory = null;
            try
            {
                directory = Path.GetDirectoryName(sourcePath);
            }
            catch (Exception)
            {
            }

            if (!string.IsNullOrEmpty(directory))
            {
                lock (DiscoveryCache)
                {
                    List<string> cached;
                    if (DiscoveryCache.TryGetValue(directory, out cached))
                    {
                        return cached;
                    }
                }
            }

            var keys = new List<string>();
            try
            {
                // The FMOD Unity integration stores the bank key beside its settings marker.
                string folder = directory;
                for (int level = 0; level < 5 && !string.IsNullOrEmpty(folder) && keys.Count == 0; level++)
                {
                    string[] assets;
                    try
                    {
                        assets = Directory.GetFiles(folder, "*.assets", SearchOption.TopDirectoryOnly);
                    }
                    catch (Exception)
                    {
                        assets = new string[0];
                    }

                    foreach (string assetPath in assets)
                    {
                        foreach (string key in FindKeysInAsset(assetPath))
                        {
                            if (!keys.Contains(key))
                            {
                                keys.Add(key);
                            }
                        }
                    }

                    folder = Path.GetDirectoryName(folder);
                }
            }
            catch (Exception)
            {
            }

            // The marker candidates stay in front: they are the ones most likely to be the answer, and the folder
            // list is tried before the per-container guesses.
            foreach (string candidate in CollectFolderCandidates(sourcePath))
            {
                if (!keys.Contains(candidate))
                {
                    keys.Add(candidate);
                }
            }

            if (!string.IsNullOrEmpty(directory))
            {
                lock (DiscoveryCache)
                {
                    DiscoveryCache[directory] = keys;
                }
            }

            return keys;
        }

        #endregion
        #region Settings Marker Scanning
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

                int start = Math.Max(0, index - 64);
                int end = Math.Min(data.Length, index + 512);
                return FindKeyTokens(data, start, end);
            }
            catch (Exception)
            {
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
                if (length >= MinDiscoveredKeyLength && length <= MaxDiscoveredKeyLength)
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

            lock (PasswordLock)
            {
                string keyword;

                // A keyword chosen for this file by the encrypted-file dialog wins over the session default.
                if (BatchKeys.TryGetValue(path, out keyword) && TryDecryptFsbFile(path, keyword, out decryptedPath))
                {
                    _passwordConfirmed = true;
                    ReportDecrypted(progressReporter, path);
                    return true;
                }

                // A key that already opened one container is reused without asking again.
                if (!string.IsNullOrEmpty(FsbPassword))
                {
                    if (TryDecryptFsbFile(path, FsbPassword, out decryptedPath))
                    {
                        _passwordConfirmed = true;
                        ReportDecrypted(progressReporter, path);
                        return true;
                    }

                    if (!_passwordConfirmed)
                    {
                        FsbPassword = null;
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
                if (!_batchDone)
                {
                    _batchDone = true;
                    RunEncryptionBatch(CollectEncryptedCandidates(path));
                }

                if (BatchKeys.TryGetValue(path, out keyword) && TryDecryptFsbFile(path, keyword, out decryptedPath))
                {
                    _passwordConfirmed = true;
                    ReportDecrypted(progressReporter, path);
                    return true;
                }

                progressReporter?.Invoke(
                    $"[WARNING] '{Path.GetFileName(path)}' looks encrypted but no supplied keyword decrypted it.", 100);
                return false;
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
        /// <returns><c>true</c> for a RIFF bank with a "SND " chunk, or for any non-RIFF file.</returns>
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
                        return true;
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
                            return true;
                        }

                        offset += 8 + size + (size & 1);
                    }

                    return false;
                }
            }
            catch (Exception)
            {
                return true;
            }
        }

        #endregion
        #endregion
    }
}
