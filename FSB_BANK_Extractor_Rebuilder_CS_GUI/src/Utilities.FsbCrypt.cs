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
 *  - Last Update: 2026-11-12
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
            if (data == null)
            {
                return;
            }

            byte[] key = string.IsNullOrEmpty(password) ? new byte[1] : Encoding.ASCII.GetBytes(password);
            int position = keyPosition % key.Length;

            for (int i = 0; i < count; i++)
            {
                int index = offset + i;
                if (algorithm == 0)
                {
                    data[index] = PermuteFsbByte((byte)(data[index] ^ key[position]));
                }
                else
                {
                    data[index] = (byte)(PermuteFsbByte(data[index]) ^ key[position]);
                }

                position++;
                if (position >= key.Length)
                {
                    position = 0;
                }
            }

            keyPosition = position;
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
                if (data.Length < offset + Fsb5HeaderSize)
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
                return dataStart <= data.Length;
            }

            // Legacy FSB1..FSB4: sample count at 0x04 and, from FSB2, the sample header table size at 0x08.
            int legacySamples = BitConverter.ToInt32(data, offset + 0x04);
            if (legacySamples < 1 || legacySamples > 0x100000)
            {
                return false;
            }

            if (version == 1)
            {
                // FSB1 has no sample header size field: the table is always 64 bytes per sample.
                return data.Length >= offset + 16 + (long)legacySamples * 64;
            }

            if (data.Length < offset + 0x18)
            {
                return false;
            }

            int legacyHeaders = BitConverter.ToInt32(data, offset + 0x08);
            return legacyHeaders >= 0x40 && legacyHeaders <= MaxFsbHeaderTableSize;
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
        /// Both algorithms are tried because the container does not state which one produced it. The temporary copy is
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

                for (int algorithm = 0; algorithm < 2; algorithm++)
                {
                    byte[] candidate = (byte[])original.Clone();
                    int keyPosition = 0;
                    CryptFsbBuffer(candidate, 0, candidate.Length, password, algorithm, ref keyPosition);

                    if (!LooksLikeFsbContainer(candidate, 0))
                    {
                        continue;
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
        #region FSB Password Prompt
        /// <summary>
        /// Returns the session password, discovering it from the game's data or asking the user once.
        /// </summary>
        /// <param name="sourcePath">File that triggered the request; also the anchor for automatic discovery.</param>
        /// <returns><c>true</c> when a password is available afterwards.</returns>
        /// <remarks>
        /// Headless callers (the verification harnesses) have no main window, so the dialog is skipped there; the
        /// automatic search still runs, and <see cref="FsbPassword"/> can also be set directly.
        /// </remarks>
        public static bool EnsureFsbPassword(string sourcePath)
        {
            if (!string.IsNullOrEmpty(FsbPassword))
            {
                return true;
            }

            // The FMOD Unity integration stores the bank key beside its settings marker, so a game folder usually
            // yields it without any typing.
            string discovered = TryDiscoverEncryptionKey(sourcePath);
            if (!string.IsNullOrEmpty(discovered))
            {
                FsbPassword = discovered;
                return true;
            }

            if (System.Windows.Forms.Application.OpenForms.Count == 0)
            {
                return false;
            }

            var owner = System.Windows.Forms.Application.OpenForms[0];
            string fileName = Path.GetFileName(sourcePath);
            string answer = null;
            try
            {
                owner.Invoke((Action)(() =>
                {
                    using (var form = new FsbPasswordForm(fileName))
                    {
                        if (form.ShowDialog(owner) == System.Windows.Forms.DialogResult.OK)
                        {
                            answer = form.Password;
                        }
                    }
                }));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("EnsureFsbPassword: dialog failed: " + ex.Message);
                return false;
            }

            if (string.IsNullOrEmpty(answer))
            {
                return false;
            }

            FsbPassword = answer;
            return true;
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
            try
            {
                if (string.IsNullOrEmpty(sourcePath))
                {
                    return null;
                }

                string directory = Path.GetDirectoryName(sourcePath);
                for (int level = 0; level < 5 && !string.IsNullOrEmpty(directory); level++)
                {
                    string[] assets;
                    try
                    {
                        assets = Directory.GetFiles(directory, "*.assets", SearchOption.TopDirectoryOnly);
                    }
                    catch (Exception)
                    {
                        assets = new string[0];
                    }

                    foreach (string assetPath in assets)
                    {
                        string key = FindKeyInAsset(assetPath);
                        if (!string.IsNullOrEmpty(key))
                        {
                            return key;
                        }
                    }

                    directory = Path.GetDirectoryName(directory);
                }
            }
            catch (Exception)
            {
            }

            return null;
        }

        /// <summary>
        /// Finds the FMOD settings marker in one asset file and returns the key-like token beside it.
        /// </summary>
        /// <param name="assetPath">Asset file to scan.</param>
        /// <returns>The candidate key, or <c>null</c>.</returns>
        private static string FindKeyInAsset(string assetPath)
        {
            try
            {
                var info = new FileInfo(assetPath);
                if (info.Length <= 0 || info.Length > MaxAssetScanBytes)
                {
                    return null;
                }

                byte[] data = File.ReadAllBytes(assetPath);
                int index = IndexOfBytes(data, Encoding.ASCII.GetBytes(FmodSettingsMarker), 0);
                if (index < 0)
                {
                    return null;
                }

                int start = Math.Max(0, index - 64);
                int end = Math.Min(data.Length, index + 512);
                return FindKeyToken(data, start, end);
            }
            catch (Exception)
            {
                return null;
            }
        }

        #endregion
        #region Asset Token Extraction & Byte Search
        /// <summary>
        /// Returns the longest alphanumeric printable run in the window, which is what a bank key looks like.
        /// </summary>
        /// <param name="data">Buffer to scan.</param>
        /// <param name="start">Window start.</param>
        /// <param name="end">Window end.</param>
        /// <returns>The candidate token, or <c>null</c>.</returns>
        private static string FindKeyToken(byte[] data, int start, int end)
        {
            string best = null;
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
                    if (token != FmodSettingsMarker && IsKeyLike(token) && (best == null || token.Length > best.Length))
                    {
                        best = token;
                    }
                }

                runStart = -1;
            }

            return best;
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

            if (!EnsureFsbPassword(path))
            {
                return false;
            }

            if (!TryDecryptFsbFile(path, FsbPassword, out decryptedPath))
            {
                progressReporter?.Invoke(
                    $"[WARNING] '{Path.GetFileName(path)}' looks encrypted but the supplied keyword did not decrypt it.", 100);
                return false;
            }

            progressReporter?.Invoke(
                $"[DECRYPT] '{Path.GetFileName(path)}' is password protected; parsing a decrypted copy.", 100);
            return true;
        }

        #endregion
        #endregion
    }
}
