/**
 * @file Utilities.FsbKeys.cs
 * @brief Derives candidate keywords from the container and the files and folders around it.
 *
 * @details
 * A password protected container carries no key of its own: FMOD mixes each byte with a keystream built from the
 * password, so the ciphertext alone does not determine it. What can be done without shipping a list of keys is to
 * gather the strings the game itself leaves behind - the contents of the container (its file name is deliberately
 * not used), the game executable, libraries and configuration files beside it - and to try them against the
 * container. Because a wrong key leaves the header and the sample table inconsistent, the container
 * itself decides which candidate is right.
 *
 * The scan is deliberately bounded: up to 8 MB of the container, up to 2 MB per neighbouring file and a 64 MB
 * overall byte budget, with the candidate list capped and de-duplicated through a set, so a folder of hundreds
 * of banks stays quick.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-14
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Derives candidate keywords from the container and everything around it.
    /// </summary>
    public static partial class Utilities
    {
        #region Scan Limits & Extension Filters
        /// <summary>Bytes read for the key probe; enough to see the repeating key pattern.</summary>
        private const int KeyProbeBytes = 4096;

        /// <summary>Extensions that carry written settings rather than media, scanned before everything else.</summary>
        private static readonly string[] TextLikeExtensions =
        {
            ".txt", ".ini", ".cfg", ".conf", ".config", ".settings", ".json", ".xml", ".lua", ".md", ".log",
            ".csv", ".yaml", ".yml", ".fspro", ".properties", ".env",
            ".h", ".c", ".cpp", ".cs", ".py", ".sh", ".bat", ".cmd"
        };

        /// <summary>Extensions that never carry a written key, so they are not read during the scan.</summary>
        private static readonly string[] SkipScanExtensions =
        {
            ".fsb", ".bank", ".wav", ".ogg", ".mp3", ".flac", ".wem", ".bnk",
            ".png", ".jpg", ".jpeg", ".bmp", ".tga", ".dds", ".gif", ".psd",
            ".mp4", ".bik", ".bk2", ".usm", ".ttf", ".otf", ".woff", ".woff2",
            ".zip", ".7z", ".rar", ".gz", ".cab"
        };

        /// <summary>Largest prefix of the container itself that is scanned for strings.</summary>
        private const int MaxContainerScanBytes = 8 * 1024 * 1024;

        /// <summary>Largest prefix of one neighbouring file that is scanned for strings.</summary>
        private const long MaxScannedFileBytes = 2L * 1024 * 1024;

        /// <summary>Total bytes that may be read while collecting strings.</summary>
        private const long MaxTotalScanBytes = 64L * 1024 * 1024;

        /// <summary>Shortest and longest string kept as a token.</summary>
        private const int MinTokenLength = 6;
        private const int MaxTokenLength = 64;

        /// <summary>Upper bound on the candidate list handed to the container for testing.</summary>
        private const int MaxCandidates = 60000;

        #endregion
        #region Folder Cache State & Entries
        /// <summary>Folder scans are reused across the containers that share the same directory.</summary>
        private static readonly ConcurrentDictionary<string, List<string>> FolderCandidateCache =
            new ConcurrentDictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        #endregion
        #region Folder Search Root
        /// <summary>Explicit folder the user loaded, used as the fallback scan root when it contains the container.</summary>
        private static volatile string _encryptionSearchRoot;

        #endregion
        #region Key-Building Constants
        /// <summary>Tokens that take part in the joined-token step.</summary>
        private const int MaxCombinationTokens = 80;

        /// <summary>Suffixes games commonly append to a company or title when building a key.</summary>
        private static readonly string[] KeySuffixes = { "dev", "key", "audio", "sound", "fmod", "1" };

        #endregion
        #region Candidate Set Collector
        /// <summary>
        /// A candidate list that ignores duplicates without scanning itself.
        /// </summary>
        private sealed class CandidateSet
        {
            private readonly List<string> _list = new List<string>();
            private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);

            /// <summary>Gets the number of candidates collected so far.</summary>
            public int Count
            {
                get { return _list.Count; }
            }

            /// <summary>Gets whether the list has reached its cap.</summary>
            public bool IsFull
            {
                get { return _list.Count >= MaxCandidates; }
            }

            /// <summary>
            /// Adds a token when it is new and the list still has room.
            /// </summary>
            /// <param name="value">Token to add.</param>
            public void Add(string value)
            {
                if (IsFull || string.IsNullOrEmpty(value) || value.Length > MaxTokenLength)
                {
                    return;
                }

                if (_seen.Add(value))
                {
                    _list.Add(value);
                }
            }

            /// <summary>
            /// Returns the collected candidates.
            /// </summary>
            /// <returns>The candidates in the order they were added.</returns>
            public List<string> ToList()
            {
                return _list;
            }
        }

        #endregion
        #region Key Probe & Repeat Recovery
        /// <summary>
        /// Reads the container bytes a candidate keyword can be tested against.
        /// </summary>
        /// <param name="path">Container to read.</param>
        /// <param name="probe">Receives the leading bytes of the encrypted payload.</param>
        /// <returns><c>false</c> when the container holds no payload to test.</returns>
        public static bool TryReadKeyProbe(string path, out byte[] probe)
        {
            probe = null;
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    return false;
                }

                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    bool inconclusive;
                    long start;
                    if (!TryGetPayloadOffset(stream, out start, out inconclusive))
                    {
                        return false;
                    }

                    if (inconclusive)
                    {
                        return false;
                    }

                    probe = ReadHead(stream, start, KeyProbeBytes);
                    return probe.Length > 0;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"FsbKeys: cannot read the key probe of '{path}': {ex.Message}");
                return false;
            }
        }

        /// <summary>Per thread buffer used to test a candidate without allocating.</summary>
        [ThreadStatic]
        private static byte[] _probeScratch;

        /// <summary>
        /// Reports whether a candidate keyword turns the payload's leading bytes into a plausible header.
        /// </summary>
        /// <param name="probe">Leading bytes of the encrypted payload.</param>
        /// <param name="key">Candidate keyword.</param>
        /// <returns><c>true</c> when a full decryption attempt is worth making.</returns>
        /// <remarks>
        /// Only the main header is copied and decrypted - 64 bytes instead of the 4 KB probe - because that is all
        /// the header fields occupy. A candidate list of tens of thousands therefore costs a few milliseconds.
        /// </remarks>
        public static bool MatchesKeyProbe(byte[] probe, string key)
        {
            const int HeaderBytes = 0x40;

            if (probe == null || probe.Length < 0x1C || string.IsNullOrEmpty(key))
            {
                return false;
            }

            byte[] scratch = _probeScratch;
            if (scratch == null)
            {
                scratch = new byte[HeaderBytes];
                _probeScratch = scratch;
            }

            int count = Math.Min(probe.Length, HeaderBytes);

            for (int algorithm = 0; algorithm < 2; algorithm++)
            {
                Array.Copy(probe, 0, scratch, 0, count);
                int position = 0;
                CryptFsbBuffer(scratch, 0, count, key, algorithm, ref position);
                if (LooksLikeFsbContainer(scratch, 0, false))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Reconstructs keyword candidates from the repetition the ciphertext shows, without any dictionary.
        /// </summary>
        /// <param name="cipher">Leading bytes of the encrypted payload.</param>
        /// <returns>The candidates, possibly empty.</returns>
        /// <remarks>
        /// The password is mixed in byte by byte and repeats, so a payload byte that was zero before encryption
        /// comes out as the password byte itself under algorithm 0 and as the permuted password byte under
        /// algorithm 1. Sample tables are full of zero bytes, which is why the key can be read off the ciphertext:
        /// for every possible keyword length the most common byte of each password slot is the best guess for that
        /// slot, and the container itself then decides which guess is right.
        /// </remarks>
        public static List<string> RecoverKeysFromRepeats(byte[] cipher)
        {
            var keys = new List<string>();
            if (cipher == null || cipher.Length < 64)
            {
                return keys;
            }

            const int MinLength = 6;
            const int MaxLength = 64;
            int window = Math.Min(cipher.Length, 4096);
            var counts = new int[256];

            var permutedKeys = new List<string>();
            var plainKeys = new List<string>();

            for (int length = MinLength; length <= MaxLength; length++)
            {
                // A plaintext zero byte leaves the password in the clear, and which ciphertext byte that shows up in
                // depends on the algorithm. Algorithm 0 decrypts as the permutation applied after the XOR, so the
                // writer permuted the plaintext first: a zero becomes the password byte itself and the plain reading
                // applies. Algorithm 1 decrypts as the permutation applied before the XOR, so the writer XORed first:
                // a zero becomes the password byte through the permutation and the permuted reading applies. Both are
                // produced and the container decides.
                var permutedText = new StringBuilder(length);
                var plainText = new StringBuilder(length);
                bool permutedPrintable = true;
                bool plainPrintable = true;

                for (int slot = 0; slot < length; slot++)
                {
                    // The histogram is reused; clearing 256 counters costs far less than allocating a new array for
                    // every password slot of every length.
                    Array.Clear(counts, 0, counts.Length);

                    int best = 0;
                    int bestCount = -1;

                    for (int i = slot; i < window; i += length)
                    {
                        int value = cipher[i];
                        counts[value]++;
                        if (counts[value] > bestCount)
                        {
                            bestCount = counts[value];
                            best = value;
                        }
                    }

                    int permuted = PermuteFsbByte((byte)best);
                    if (permuted >= 0x20 && permuted <= 0x7E)
                    {
                        permutedText.Append((char)permuted);
                    }
                    else
                    {
                        permutedPrintable = false;
                    }

                    if (best >= 0x20 && best <= 0x7E)
                    {
                        plainText.Append((char)best);
                    }
                    else
                    {
                        plainPrintable = false;
                    }
                }

                if (permutedPrintable)
                {
                    permutedKeys.Add(permutedText.ToString());
                }

                if (plainPrintable)
                {
                    plainKeys.Add(plainText.ToString());
                }
            }

            // Every permuted candidate is listed before the plain ones, so a container that uses the permuted
            // protocol is answered without paying a full decryption attempt for the other family first.
            keys.AddRange(permutedKeys);
            keys.AddRange(plainKeys);

            return keys;
        }

        #endregion
        #region Container Candidates
        /// <summary>
        /// Collects what the container itself holds: the strings inside its own bytes.
        /// </summary>
        /// <param name="containerPath">Container that has to be opened.</param>
        /// <returns>The candidate keywords, which may be empty.</returns>
        public static List<string> CollectContainerCandidates(string containerPath)
        {
            var candidates = new CandidateSet();
            if (string.IsNullOrEmpty(containerPath))
            {
                return candidates.ToList();
            }

            try
            {
                // Only bytes inside the container are eligible. The file name is metadata outside the encrypted
                // payload, so it is deliberately not used as a key candidate.
                long budget = MaxContainerScanBytes;
                AddStringsFromFile(containerPath, candidates, MaxContainerScanBytes, ref budget);
                AddTokenCombinations(candidates);
            }
            catch (Exception ex)
            {
                // Best effort: a container that cannot be scanned simply contributes no candidates, but the reason is
                // recorded so an empty candidate list can be explained.
                System.Diagnostics.Debug.WriteLine($"FsbKeys: cannot scan '{containerPath}': {ex.Message}");
            }

            return candidates.ToList();
        }

        #endregion
        #region Search Root Setup & Containment
        /// <summary>
        /// Remembers the folder the user explicitly loaded, so a game-folder drop can search the whole tree once.
        /// </summary>
        /// <param name="inputPaths">Files and folders selected for the current load.</param>
        public static void SetEncryptionSearchRoot(IEnumerable<string> inputPaths)
        {
            string root = null;
            if (inputPaths != null)
            {
                foreach (string input in inputPaths)
                {
                    if (string.IsNullOrEmpty(input))
                    {
                        continue;
                    }

                    string folder;
                    try
                    {
                        folder = Directory.Exists(input)
                            ? Path.GetFullPath(input)
                            : Path.GetDirectoryName(Path.GetFullPath(input));
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(folder))
                    {
                        continue;
                    }

                    if (root == null)
                    {
                        root = folder;
                    }
                    else if (!string.Equals(root, folder, StringComparison.OrdinalIgnoreCase))
                    {
                        // Multiple independent roots have no common game folder; keep the per-container scope.
                        root = null;
                        break;
                    }
                }
            }

            _encryptionSearchRoot = root;
        }

        /// <summary>
        /// Reports whether a folder is the remembered root or is below it.
        /// </summary>
        /// <param name="folder">Folder to test.</param>
        /// <param name="root">Candidate root.</param>
        /// <returns><c>true</c> when the folder is inside the root.</returns>
        private static bool IsUnderFolder(string folder, string root)
        {
            if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(root))
            {
                return false;
            }

            try
            {
                folder = Path.GetFullPath(folder);
                root = Path.GetFullPath(root);
            }
            catch (Exception)
            {
                return false;
            }

            string normalizedFolder = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string normalizedRoot = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return normalizedFolder.Equals(normalizedRoot, StringComparison.OrdinalIgnoreCase)
                || normalizedFolder.StartsWith(normalizedRoot + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase);
        }

        #endregion
        #region Folder Candidate Scan
        /// <summary>
        /// Collects what the game files around the container suggest.
        /// </summary>
        /// <param name="containerPath">Container that has to be opened.</param>
        /// <returns>The candidate keywords, which may be empty.</returns>
        public static List<string> CollectFolderCandidates(string containerPath)
        {
            var candidates = new CandidateSet();
            if (string.IsNullOrEmpty(containerPath))
            {
                return candidates.ToList();
            }

            string scanRoot = null;
            try
            {
                string containerFolder = Path.GetDirectoryName(containerPath);
                scanRoot = containerFolder;

                // When the user loaded a whole game folder, that explicit root is the fallback scope instead of the
                // container's small subfolder. With a single file, the container folder remains the scope.
                string selectedRoot = _encryptionSearchRoot;
                if (IsUnderFolder(containerFolder, selectedRoot))
                {
                    scanRoot = selectedRoot;
                }

                if (!string.IsNullOrEmpty(scanRoot))
                {
                    List<string> cached;
                    if (FolderCandidateCache.TryGetValue(scanRoot, out cached))
                    {
                        return new List<string>(cached);
                    }
                }

                long budget = MaxTotalScanBytes;

                // The scan root and every folder below it are scanned. Files above that root are excluded.
                if (!string.IsNullOrEmpty(scanRoot))
                {
                    AddNameTokens(Path.GetFileName(scanRoot), candidates);
                    ScanTree(scanRoot, containerPath, candidates, ref budget);
                }

                AddTokenCombinations(candidates);
            }
            catch (Exception ex)
            {
                // Best effort: a folder that cannot be walked contributes no candidates, but the reason is recorded
                // so a failed search can be explained.
                System.Diagnostics.Debug.WriteLine($"FsbKeys: cannot scan the folder of '{containerPath}': {ex.Message}");
            }

            List<string> result = candidates.ToList();
            if (!string.IsNullOrEmpty(scanRoot))
            {
                FolderCandidateCache[scanRoot] = new List<string>(result);
            }

            return result;
        }

        #endregion
        #region Directory Tree Scan
        /// <summary>
        /// Scans every file of a folder tree, written settings first.
        /// </summary>
        /// <param name="folder">Root of the tree.</param>
        /// <param name="containerPath">Container being opened, which is skipped.</param>
        /// <param name="candidates">Receives the tokens.</param>
        /// <param name="budget">Remaining total scan budget.</param>
        private static void ScanTree(string folder, string containerPath, CandidateSet candidates, ref long budget)
        {
            List<string> files = EnumerateFiles(folder);

            // Files whose name says they configure audio, and that are written text, come first: a key someone wrote
            // down lives there far more often than inside a texture, and the byte budget would otherwise run out
            // before reaching them.
            foreach (string file in files)
            {
                if (budget <= 0 || candidates.IsFull)
                {
                    return;
                }

                if (LooksRelevant(file) && IsTextLike(file))
                {
                    ScanOneFile(file, containerPath, candidates, ref budget);
                }
            }

            foreach (string file in files)
            {
                if (budget <= 0 || candidates.IsFull)
                {
                    return;
                }

                if (LooksRelevant(file) && !IsTextLike(file))
                {
                    ScanOneFile(file, containerPath, candidates, ref budget);
                }
            }

            foreach (string file in files)
            {
                if (budget <= 0 || candidates.IsFull)
                {
                    return;
                }

                if (!LooksRelevant(file) && IsTextLike(file))
                {
                    ScanOneFile(file, containerPath, candidates, ref budget);
                }
            }

            foreach (string file in files)
            {
                if (budget <= 0 || candidates.IsFull)
                {
                    return;
                }

                if (!LooksRelevant(file) && !IsTextLike(file))
                {
                    ScanOneFile(file, containerPath, candidates, ref budget);
                }
            }
        }

        #endregion
        #region File Enumeration & Filters
        /// <summary>
        /// Reports whether a file name suggests it configures or documents the audio system.
        /// </summary>
        /// <param name="path">File to test.</param>
        /// <returns><c>true</c> for names that mention keys, settings or audio.</returns>
        private static bool LooksRelevant(string path)
        {
            string name = Path.GetFileName(path).ToLowerInvariant();
            return name.Contains("key")
                || name.Contains("config")
                || name.Contains("setting")
                || name.Contains("password")
                || name.Contains("secret")
                || name.Contains("audio")
                || name.Contains("sound")
                || name.Contains("fmod")
                || name.Contains("bank")
                || name.Contains("crypt");
        }

        /// <summary>
        /// Lists every file of a folder tree.
        /// </summary>
        /// <param name="folder">Root of the tree.</param>
        /// <returns>The file paths that could be listed.</returns>
        private static List<string> EnumerateFiles(string folder)
        {
            var files = new List<string>();
            try
            {
                files.AddRange(Directory.GetFiles(folder, "*", SearchOption.TopDirectoryOnly));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"FsbKeys: cannot list the files of '{folder}': {ex.Message}");
            }

            try
            {
                foreach (string subfolder in Directory.GetDirectories(folder, "*", SearchOption.TopDirectoryOnly))
                {
                    try
                    {
                        files.AddRange(Directory.GetFiles(subfolder, "*", SearchOption.AllDirectories));
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"FsbKeys: cannot list the files of '{subfolder}': {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"FsbKeys: cannot list the subfolders of '{folder}': {ex.Message}");
            }

            return files;
        }

        /// <summary>
        /// Reports whether a file carries written settings rather than media.
        /// </summary>
        /// <param name="path">File to test.</param>
        /// <returns><c>true</c> for the text-like extensions.</returns>
        private static bool IsTextLike(string path)
        {
            return Array.IndexOf(TextLikeExtensions, Path.GetExtension(path).ToLowerInvariant()) >= 0;
        }

        #endregion
        #region String & Token Extraction
        /// <summary>
        /// Scans one file unless it is the container itself.
        /// </summary>
        /// <param name="file">File to scan.</param>
        /// <param name="containerPath">Container being opened.</param>
        /// <param name="candidates">Receives the tokens.</param>
        /// <param name="budget">Remaining total scan budget.</param>
        private static void ScanOneFile(string file, string containerPath, CandidateSet candidates, ref long budget)
        {
            if (string.Equals(file, containerPath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            // Audio and image containers are encrypted or incompressible, so reading them for strings only burns the
            // byte budget - they are the reason a folder of banks used to take seconds.
            string extension = Path.GetExtension(file).ToLowerInvariant();
            if (Array.IndexOf(SkipScanExtensions, extension) >= 0)
            {
                return;
            }

            AddStringsFromFile(file, candidates, MaxScannedFileBytes, ref budget);
        }

        /// <summary>
        /// Adds the tokens a file or folder name is made of.
        /// </summary>
        /// <param name="name">Name to split.</param>
        /// <param name="candidates">Receives the tokens.</param>
        private static void AddNameTokens(string name, CandidateSet candidates)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            var token = new StringBuilder();
            foreach (char character in name)
            {
                if (char.IsLetterOrDigit(character) || character == '_')
                {
                    token.Append(character);
                    continue;
                }

                AddToken(token.ToString(), candidates);
                token.Length = 0;
            }

            AddToken(token.ToString(), candidates);
        }

        /// <summary>
        /// Adds one token when it is long enough to be a key part.
        /// </summary>
        /// <param name="token">Token to add.</param>
        /// <param name="candidates">Receives the token.</param>
        private static void AddToken(string token, CandidateSet candidates)
        {
            if (token.Length >= MinTokenLength)
            {
                candidates.Add(token);
            }
        }

        /// <summary>
        /// Adds the printable strings of one file.
        /// </summary>
        /// <param name="path">File to scan.</param>
        /// <param name="candidates">Receives the tokens.</param>
        /// <param name="maxBytes">Largest prefix of the file to read.</param>
        /// <param name="budget">Remaining total scan budget.</param>
        private static void AddStringsFromFile(string path, CandidateSet candidates, long maxBytes, ref long budget)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length <= 0)
                {
                    return;
                }

                long wanted = Math.Min(Math.Min(info.Length, maxBytes), Math.Max(0, budget));
                if (wanted < MinTokenLength)
                {
                    return;
                }

                byte[] data;
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    data = ReadHead(stream, 0, (int)Math.Min(wanted, int.MaxValue));
                }

                budget -= data.Length;
                AddStrings(data, candidates);
            }
            catch (Exception ex)
            {
                // A file that cannot be read simply yields no candidates; the reason is kept for diagnostics.
                System.Diagnostics.Debug.WriteLine($"FsbKeys: cannot read strings from '{path}': {ex.Message}");
            }
        }

        /// <summary>
        /// Adds every printable run of the buffer that could be a keyword.
        /// </summary>
        /// <param name="data">Buffer to scan.</param>
        /// <param name="candidates">Receives the tokens.</param>
        private static void AddStrings(byte[] data, CandidateSet candidates)
        {
            var run = new byte[MaxTokenLength];
            int length = 0;

            for (int i = 0; i <= data.Length; i++)
            {
                byte value = i < data.Length ? data[i] : (byte)0;
                if (value >= 0x21 && value <= 0x7E)
                {
                    if (length < MaxTokenLength)
                    {
                        run[length++] = value;
                    }
                    else
                    {
                        length = 0;
                    }

                    continue;
                }

                if (length >= MinTokenLength)
                {
                    AddStringOccurrence(Encoding.ASCII.GetString(run, 0, length), candidates);
                }

                length = 0;
            }
        }

        /// <summary>
        /// Adds a printable run and, when it is wrapped in punctuation, the words inside it.
        /// </summary>
        /// <param name="text">Printable run.</param>
        /// <param name="candidates">Receives the tokens.</param>
        /// <remarks>
        /// A key written in source or configuration usually arrives as part of a longer run - FSBKEY_ADD("key"),
        /// password=key - so the alphanumeric words it contains are collected as well.
        /// </remarks>
        private static void AddStringOccurrence(string text, CandidateSet candidates)
        {
            candidates.Add(text);

            var word = new StringBuilder();
            foreach (char character in text)
            {
                if (char.IsLetterOrDigit(character) || character == '_')
                {
                    word.Append(character);
                    continue;
                }

                if (word.Length >= MinTokenLength)
                {
                    candidates.Add(word.ToString());
                }

                word.Length = 0;
            }

            if (word.Length >= MinTokenLength)
            {
                candidates.Add(word.ToString());
            }
        }

        /// <summary>
        /// Adds joined tokens and common suffixes, because keys are usually built from a few words.
        /// </summary>
        /// <param name="candidates">Candidate set to extend.</param>
        private static void AddTokenCombinations(CandidateSet candidates)
        {
            List<string> bases = candidates.ToList();
            int count = Math.Min(bases.Count, MaxCombinationTokens);

            foreach (string suffix in KeySuffixes)
            {
                for (int i = 0; i < count; i++)
                {
                    candidates.Add(bases[i] + suffix);
                }
            }

            for (int i = 0; i < count; i++)
            {
                for (int j = 0; j < count; j++)
                {
                    if (i == j)
                    {
                        continue;
                    }

                    string combined = bases[i] + bases[j];
                    if (combined.Length <= MaxTokenLength)
                    {
                        candidates.Add(combined);
                    }

                    if (candidates.IsFull)
                    {
                        return;
                    }
                }
            }
        }

        #endregion
        #region Payload & Stream Helpers
        /// <summary>
        /// Finds where the encrypted payload starts inside a container.
        /// </summary>
        /// <param name="stream">Container stream.</param>
        /// <param name="offset">Receives the offset of the payload.</param>
        /// <param name="inconclusive">Receives <c>true</c> when the leading bytes cannot decide the question.</param>
        /// <returns><c>true</c> when the container can hold encrypted audio.</returns>
        private static bool TryGetPayloadOffset(FileStream stream, out long offset, out bool inconclusive)
        {
            offset = 0;
            inconclusive = false;

            if (stream.Length < 12)
            {
                return false;
            }

            byte[] riff = ReadHead(stream, 0, 12);
            bool isBank = riff[0] == (byte)'R' && riff[1] == (byte)'I' && riff[2] == (byte)'F' && riff[3] == (byte)'F';
            if (!isBank)
            {
                // A bare container starts at zero.
                return true;
            }

            long position = 12;
            while (position + 8 <= stream.Length)
            {
                byte[] chunk = ReadHead(stream, position, 8);
                if (chunk.Length < 8)
                {
                    break;
                }

                int size = BitConverter.ToInt32(chunk, 4);
                if (size <= 0 || position + 8 + size > stream.Length)
                {
                    break;
                }

                if (chunk[0] == (byte)'S' && chunk[1] == (byte)'N' && chunk[2] == (byte)'D' && chunk[3] == (byte)' ')
                {
                    long payload = position + 8;
                    byte[] prefix = ReadHead(stream, payload, KeyProbeBytes);
                    int zeroes = 0;
                    while (zeroes < prefix.Length && prefix[zeroes] == 0)
                    {
                        zeroes++;
                    }

                    // A payload that is blank for the whole probe window cannot be judged from its first bytes.
                    inconclusive = prefix.Length > 0 && zeroes == prefix.Length;
                    offset = payload + zeroes;
                    return true;
                }

                position += 8 + size + (size & 1);
            }

            // A bank without a payload chunk holds no audio, so no keyword can apply to it.
            return false;
        }

        /// <summary>
        /// Reads up to the requested number of bytes, returning a shorter buffer at the end of the file.
        /// </summary>
        /// <param name="stream">Stream to read from.</param>
        /// <param name="offset">Offset to read at.</param>
        /// <param name="length">Maximum number of bytes to read.</param>
        /// <returns>The bytes that were read.</returns>
        private static byte[] ReadHead(FileStream stream, long offset, int length)
        {
            long available = stream.Length - offset;
            if (available <= 0)
            {
                return new byte[0];
            }

            int wanted = (int)Math.Min(length, available);
            byte[] buffer = new byte[wanted];
            stream.Seek(offset, SeekOrigin.Begin);

            int read = 0;
            while (read < wanted)
            {
                int chunk = stream.Read(buffer, read, wanted - read);
                if (chunk <= 0)
                {
                    break;
                }

                read += chunk;
            }

            if (read == wanted)
            {
                return buffer;
            }

            byte[] shorter = new byte[read];
            Array.Copy(buffer, shorter, read);
            return shorter;
        }
        #endregion
    }
}
