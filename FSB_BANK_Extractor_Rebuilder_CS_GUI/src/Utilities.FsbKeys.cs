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
 *  - Last Update: 2026-11-23
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;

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

        /// <summary>Largest number of files one folder scan lists.</summary>
        private const int MaxEnumeratedFiles = 200000;

        /// <summary>Shortest and longest string kept as a token; the recovery stage has its own lower bound of four
        /// characters, so recovered keys may be shorter than a scanned token.</summary>
        private const int MinTokenLength = 6;
        private const int MaxTokenLength = 64;

        /// <summary>Upper bound on the candidate list handed to the container for testing.</summary>
        private const int MaxCandidates = 60000;

        /// <summary>
        /// Number of candidates an inconclusive probe may reject and still have handed to the structural validators.
        /// </summary>
        /// <remarks>
        /// A payload that is blank for the whole probe window cannot reject anything, so without a bound every
        /// candidate costs a full decryption of the container. A small allowance keeps a container whose payload
        /// really is blank searchable while the rest of the list is answered by the header test alone.
        /// </remarks>
        private const int MaxInconclusiveProbeFailures = 64;

        #endregion
        #region Folder Cache Limits & Lifetimes
        /// <summary>Number of folder scans that are kept for the containers of the current session.</summary>
        private const int MaxCachedFolders = 32;

        /// <summary>
        /// How long a folder scan stays valid regardless of the folder's own write time. Editing a file inside a
        /// folder does not change the folder's timestamp on Windows, so the age bound is what makes such an edit
        /// visible to a search that is still running.
        /// </summary>
        private static readonly TimeSpan FolderCacheLifetime = TimeSpan.FromMinutes(2);

        #endregion
        #region Folder Cache State & Entries
        /// <summary>
        /// One reused folder scan together with the write time of the folder it was taken from.
        /// </summary>
        private sealed class FolderCandidateEntry
        {
            /// <summary>Tokens the scan produced.</summary>
            public List<string> Candidates;

            /// <summary>Last write time of the scan root, in UTC ticks; a change invalidates the entry.</summary>
            public long LastWriteTicks;

            /// <summary>Time the scan was taken at, in UTC ticks; the age bound invalidates the entry.</summary>
            public long TakenTicks;

            /// <summary>Use counter that orders the entries for the least-recently-used drop.</summary>
            public long Stamp;
        }

        /// <summary>Folder scans are reused across the containers that share the same directory.</summary>
        private static readonly Dictionary<string, FolderCandidateEntry> FolderCandidateCache =
            new Dictionary<string, FolderCandidateEntry>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Guards <see cref="FolderCandidateCache"/>, which is read and written by every search worker.</summary>
        private static readonly object FolderCacheLock = new object();

        /// <summary>Ordering of the folder cache entries; the caller holds <see cref="FolderCacheLock"/>.</summary>
        private static long _cacheStamp;

        #endregion
        #region Folder Build Gate
        /// <summary>
        /// Per root gate, so one worker builds a folder scan while the others wait for its result instead of walking
        /// the same tree in parallel.
        /// </summary>
        private static readonly ConcurrentDictionary<string, object> FolderBuildLocks =
            new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);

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
            bool inconclusive;
            return TryReadKeyProbe(path, out probe, out inconclusive);
        }

        /// <summary>
        /// Reads the container bytes a candidate keyword can be tested against.
        /// </summary>
        /// <param name="path">Container to read.</param>
        /// <param name="probe">Receives the leading bytes of the encrypted payload.</param>
        /// <param name="inconclusive">
        /// Receives <c>true</c> when the payload is blank for the whole probe window, so its leading bytes cannot
        /// reject a candidate. The caller then keeps the probe as a pre-filter but lets a bounded number of the
        /// candidates it rejects reach a full decryption as well.
        /// </param>
        /// <returns><c>false</c> when the container holds no payload to test.</returns>
        public static bool TryReadKeyProbe(string path, out byte[] probe, out bool inconclusive)
        {
            probe = null;
            inconclusive = false;
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    return false;
                }

                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    long start;
                    if (!TryGetPayloadOffset(stream, out start, out inconclusive))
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

            const int MinLength = MinTokenLength;
            const int MaxLength = MaxTokenLength;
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
            return CollectContainerCandidates(containerPath, CancellationToken.None);
        }

        /// <summary>
        /// Collects what the container itself holds: the strings inside its own bytes.
        /// </summary>
        /// <param name="containerPath">Container that has to be opened.</param>
        /// <param name="token">Cancellation token; checked while the container is scanned.</param>
        /// <returns>The candidate keywords, which may be empty.</returns>
        public static List<string> CollectContainerCandidates(string containerPath, CancellationToken token)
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
                AddStringsFromFile(containerPath, candidates, MaxContainerScanBytes, ref budget, token);
                AddTokenCombinations(candidates, token);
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
            return CollectFolderCandidates(containerPath, CancellationToken.None);
        }

        /// <summary>
        /// Collects what the game files around the container suggest.
        /// </summary>
        /// <param name="containerPath">Container that has to be opened.</param>
        /// <param name="token">Cancellation token; checked per directory, per file and per scanned byte range.</param>
        /// <returns>The candidate keywords, which may be empty.</returns>
        public static List<string> CollectFolderCandidates(string containerPath, CancellationToken token)
        {
            var candidates = new CandidateSet();
            if (string.IsNullOrEmpty(containerPath))
            {
                return candidates.ToList();
            }

            try
            {
                string containerFolder = Path.GetDirectoryName(containerPath);
                string scanRoot = containerFolder;

                // When the user loaded a whole game folder, that explicit root is the fallback scope instead of the
                // container's small subfolder. With a single file, the container folder remains the scope.
                string selectedRoot = _encryptionSearchRoot;
                if (IsUnderFolder(containerFolder, selectedRoot))
                {
                    scanRoot = selectedRoot;
                }

                if (string.IsNullOrEmpty(scanRoot))
                {
                    return candidates.ToList();
                }

                long writeTicks = ReadFolderWriteTicks(scanRoot);
                List<string> cached = TryGetCachedFolderCandidates(scanRoot, writeTicks);
                if (cached != null)
                {
                    return cached;
                }

                // The scan of one root is built once and shared by every container below it. The lookup is
                // double-checked under a gate that exists per root: without it every worker missed the empty cache at
                // the same time and walked the whole game folder again - a folder of hundreds of banks was scanned
                // once per worker instead of once.
                object gate = FolderBuildLocks.GetOrAdd(scanRoot, key => new object());
                lock (gate)
                {
                    cached = TryGetCachedFolderCandidates(scanRoot, writeTicks);
                    if (cached != null)
                    {
                        return cached;
                    }

                    long budget = MaxTotalScanBytes;

                    // The scan root and every folder below it are scanned. Files above that root are excluded.
                    AddNameTokens(Path.GetFileName(scanRoot), candidates);
                    ScanTree(scanRoot, containerPath, candidates, ref budget, token);
                    AddTokenCombinations(candidates, token);

                    List<string> result = candidates.ToList();

                    // A cancelled scan is not a scan of this folder: storing it would answer every later search with
                    // a partial candidate list for the rest of the entry's lifetime.
                    if (!token.IsCancellationRequested)
                    {
                        StoreFolderCandidates(scanRoot, writeTicks, result);
                    }

                    return result;
                }
            }
            catch (Exception ex)
            {
                // Best effort: a folder that cannot be walked contributes no candidates, but the reason is recorded
                // so a failed search can be explained.
                System.Diagnostics.Debug.WriteLine($"FsbKeys: cannot scan the folder of '{containerPath}': {ex.Message}");
            }

            return candidates.ToList();
        }

        #endregion
        #region Folder Cache Lookup & Maintenance
        /// <summary>
        /// Reads the write time a folder scan is valid for.
        /// </summary>
        /// <param name="folder">Folder to inspect.</param>
        /// <returns>The write time in UTC ticks, or <c>-1</c> when it cannot be read.</returns>
        private static long ReadFolderWriteTicks(string folder)
        {
            try
            {
                return Directory.GetLastWriteTimeUtc(folder).Ticks;
            }
            catch (Exception)
            {
                return -1;
            }
        }

        /// <summary>
        /// Returns the cached scan of a folder when it is still valid.
        /// </summary>
        /// <param name="folder">Scan root.</param>
        /// <param name="writeTicks">Write time the cache entry has to match.</param>
        /// <returns>A copy of the candidates, or <c>null</c> when the entry is missing or stale.</returns>
        private static List<string> TryGetCachedFolderCandidates(string folder, long writeTicks)
        {
            lock (FolderCacheLock)
            {
                FolderCandidateEntry entry;
                if (!FolderCandidateCache.TryGetValue(folder, out entry))
                {
                    return null;
                }

                // A folder that changed after the scan was taken is read again, and so is a scan older than the
                // lifetime bound: a key the user added while a search was failing used to stay invisible for the
                // rest of the session.
                if (entry.LastWriteTicks != writeTicks
                    || DateTime.UtcNow.Ticks - entry.TakenTicks > FolderCacheLifetime.Ticks)
                {
                    FolderCandidateCache.Remove(folder);
                    return null;
                }

                entry.Stamp = ++_cacheStamp;
                return new List<string>(entry.Candidates);
            }
        }

        /// <summary>
        /// Stores the scan of one folder, dropping the least recently used entry when the cache is full.
        /// </summary>
        /// <param name="folder">Scan root.</param>
        /// <param name="writeTicks">Write time the scan was taken at.</param>
        /// <param name="candidates">Candidates the scan produced.</param>
        private static void StoreFolderCandidates(string folder, long writeTicks, List<string> candidates)
        {
            lock (FolderCacheLock)
            {
                FolderCandidateCache[folder] = new FolderCandidateEntry
                {
                    Candidates = new List<string>(candidates),
                    LastWriteTicks = writeTicks,
                    TakenTicks = DateTime.UtcNow.Ticks,
                    Stamp = ++_cacheStamp
                };

                TrimFolderCache();
            }
        }

        /// <summary>
        /// Drops the least recently used folder scan when the cache exceeds its bound; the caller holds
        /// <see cref="FolderCacheLock"/>.
        /// </summary>
        private static void TrimFolderCache()
        {
            while (FolderCandidateCache.Count > MaxCachedFolders)
            {
                string oldestKey = null;
                long oldestStamp = long.MaxValue;
                foreach (KeyValuePair<string, FolderCandidateEntry> pair in FolderCandidateCache)
                {
                    if (pair.Value.Stamp < oldestStamp)
                    {
                        oldestStamp = pair.Value.Stamp;
                        oldestKey = pair.Key;
                    }
                }

                if (oldestKey == null)
                {
                    return;
                }

                FolderCandidateCache.Remove(oldestKey);
                FolderBuildLocks.TryRemove(oldestKey, out _);
            }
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
        /// <param name="token">Cancellation token; checked per file.</param>
        private static void ScanTree(string folder, string containerPath, CandidateSet candidates, ref long budget,
            CancellationToken token)
        {
            List<string> files = EnumerateFiles(folder, token);

            // Files whose name says they configure audio, and that are written text, come first: a key someone wrote
            // down lives there far more often than inside a texture, and the byte budget would otherwise run out
            // before reaching them.
            foreach (string file in files)
            {
                if (budget <= 0 || candidates.IsFull || token.IsCancellationRequested)
                {
                    return;
                }

                if (LooksRelevant(file) && IsTextLike(file))
                {
                    ScanOneFile(file, containerPath, candidates, ref budget, token);
                }
            }

            foreach (string file in files)
            {
                if (budget <= 0 || candidates.IsFull || token.IsCancellationRequested)
                {
                    return;
                }

                if (LooksRelevant(file) && !IsTextLike(file))
                {
                    ScanOneFile(file, containerPath, candidates, ref budget, token);
                }
            }

            foreach (string file in files)
            {
                if (budget <= 0 || candidates.IsFull || token.IsCancellationRequested)
                {
                    return;
                }

                if (!LooksRelevant(file) && IsTextLike(file))
                {
                    ScanOneFile(file, containerPath, candidates, ref budget, token);
                }
            }

            foreach (string file in files)
            {
                if (budget <= 0 || candidates.IsFull || token.IsCancellationRequested)
                {
                    return;
                }

                if (!LooksRelevant(file) && !IsTextLike(file))
                {
                    ScanOneFile(file, containerPath, candidates, ref budget, token);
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
        /// <param name="token">Cancellation token; checked per directory.</param>
        /// <returns>The file paths that could be listed.</returns>
        /// <remarks>
        /// The tree is walked one directory at a time instead of one recursive call per first-level subfolder: the
        /// recursive call throws for the whole subtree as soon as one protected directory is met, which silently
        /// dropped every readable folder beside it. Here one protected folder costs exactly that folder.
        /// Reparse points are not entered and are not listed: a junction can name an ancestor, which enumerates the
        /// same content again for every level it is reachable through. The listing stops at
        /// <see cref="MaxEnumeratedFiles"/>, because the byte budget only bounds what is read, not how long a tree
        /// that holds thousands of files takes to list.
        /// </remarks>
        private static List<string> EnumerateFiles(string folder, CancellationToken token)
        {
            var files = new List<string>();
            var pending = new Stack<string>();
            pending.Push(folder);

            while (pending.Count > 0)
            {
                if (token.IsCancellationRequested)
                {
                    return files;
                }

                if (files.Count >= MaxEnumeratedFiles)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"FsbKeys: the scan of '{folder}' stopped at {MaxEnumeratedFiles} files.");
                    return files;
                }

                string current = pending.Pop();
                try
                {
                    foreach (string file in Directory.GetFiles(current, "*", SearchOption.TopDirectoryOnly))
                    {
                        if (files.Count >= MaxEnumeratedFiles)
                        {
                            break;
                        }

                        // A file that cannot be interrogated is skipped instead of listed: whether it is a link is
                        // exactly what could not be established.
                        FileAttributes fileAttributes;
                        try
                        {
                            fileAttributes = File.GetAttributes(file);
                        }
                        catch (Exception)
                        {
                            continue;
                        }

                        if ((fileAttributes & FileAttributes.ReparsePoint) != 0)
                        {
                            continue;
                        }

                        files.Add(file);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"FsbKeys: cannot list the files of '{current}': {ex.Message}");
                }

                try
                {
                    foreach (string subfolder in Directory.GetDirectories(current, "*", SearchOption.TopDirectoryOnly))
                    {
                        // A junction or symbolic link can point at an ancestor, so the folder it names is not entered.
                        FileAttributes folderAttributes;
                        try
                        {
                            folderAttributes = File.GetAttributes(subfolder);
                        }
                        catch (Exception)
                        {
                            continue;
                        }

                        if ((folderAttributes & FileAttributes.ReparsePoint) != 0)
                        {
                            continue;
                        }

                        pending.Push(subfolder);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"FsbKeys: cannot list the subfolders of '{current}': {ex.Message}");
                }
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
        /// <param name="token">Cancellation token; checked before the file is read.</param>
        private static void ScanOneFile(string file, string containerPath, CandidateSet candidates, ref long budget,
            CancellationToken token)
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

            AddStringsFromFile(file, candidates, MaxScannedFileBytes, ref budget, token);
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
        /// <param name="token">Cancellation token; checked before the file is read.</param>
        private static void AddStringsFromFile(string path, CandidateSet candidates, long maxBytes, ref long budget,
            CancellationToken token)
        {
            if (token.IsCancellationRequested)
            {
                return;
            }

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
                AddStrings(data, candidates, token);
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
        /// <param name="token">Cancellation token; checked once per scanned block.</param>
        private static void AddStrings(byte[] data, CandidateSet candidates, CancellationToken token)
        {
            const int CheckEveryBytes = 64 * 1024;

            var run = new byte[MaxTokenLength];
            int length = 0;

            for (int i = 0; i <= data.Length; i++)
            {
                // A single file can be several megabytes, so the token is observed per block rather than per byte.
                if ((i % CheckEveryBytes) == 0 && token.IsCancellationRequested)
                {
                    return;
                }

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
        /// <param name="token">Cancellation token; checked per outer loop pass.</param>
        private static void AddTokenCombinations(CandidateSet candidates, CancellationToken token)
        {
            List<string> bases = candidates.ToList();
            int count = Math.Min(bases.Count, MaxCombinationTokens);

            foreach (string suffix in KeySuffixes)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

                for (int i = 0; i < count; i++)
                {
                    candidates.Add(bases[i] + suffix);
                }
            }

            for (int i = 0; i < count; i++)
            {
                if (token.IsCancellationRequested)
                {
                    return;
                }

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

                long size = BitConverter.ToUInt32(chunk, 4);
                if (size == 0 || position + 8 + size > stream.Length)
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
