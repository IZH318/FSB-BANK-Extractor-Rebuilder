/**
 * @file AssetLoader.Discovery.cs
 * @brief Partial of the asset loader: file discovery and analysis workflow.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>AssetLoader</c> class (the FMOD .bank/.fsb discovery and
 * analysis engine). It holds the recursive file discovery (<c>DiscoverFilesAsync</c>), the
 * FSB chunk scanner (<c>ScanFileForFsbOffsets</c>), the .bank analyzer
 * (<c>AnalyzeBankFile</c>), the FSB header validator (<c>IsValidFsbHeader</c>) and the
 * standalone FSB analyzer (<c>AnalyzeFsbFile</c>).
 * The code is a verbatim move from the former single-file AssetLoader.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: x64, x86 Multi-Target
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-03
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class AssetLoader
    {
        #region 4. File Discovery & Analysis Workflow

        #region File Discovery & Directory Walking
        /// <summary>
        /// Asynchronously discovers all content files (.bank, .fsb) and strings banks from a given set of input paths.
        /// </summary>
        /// <param name="inputPaths">A collection of file and directory paths to scan.</param>
        /// <param name="failedFiles">A concurrent bag to which any file or directory access exceptions will be added.</param>
        /// <returns>A task that resolves to a tuple containing a distinct list of content files and a distinct list of strings banks.</returns>
        private async Task<(List<string> contentFiles, List<string> stringsBanks)> DiscoverFilesAsync(IEnumerable<string> inputPaths, ConcurrentBag<(string FilePath, Exception ex)> failedFiles)
        {
            var allStringsBanks = new List<string>();
            var allContentFiles = new List<string>();

            await Task.Run(() =>
            {
                foreach (string path in inputPaths)
                {
                    if (_isClosing)
                    {
                        break;
                    }

                    if (Directory.Exists(path))
                    {
                        // The whole tree is walked once and every file is classified by its extension, so the three
                        // separate AllDirectories calls (one shared string bank and content file each) that had to
                        // repeat the same traversal are gone.
                        try
                        {
                            foreach (string file in EnumerateFilesRecursive(path, failedFiles))
                            {
                                if (_isClosing)
                                {
                                    break;
                                }

                                string name = Path.GetFileName(file);
                                if (name.EndsWith(FilePatterns.StringsBankExtension, StringComparison.OrdinalIgnoreCase))
                                {
                                    allStringsBanks.Add(file);
                                }
                                else if (name.EndsWith(FilePatterns.BankExtension, StringComparison.OrdinalIgnoreCase)
                                    || name.EndsWith(FilePatterns.FsbExtension, StringComparison.OrdinalIgnoreCase))
                                {
                                    allContentFiles.Add(file);
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            // The walk reports per-directory failures itself; this covers a root that cannot be
                            // described at all (an invalid or over-long path) so it costs that root only.
                            failedFiles.Add((path, ex));
                        }
                    }
                    else if (File.Exists(path))
                    {
                        // Classify the single file path provided. An extension is case-insensitive on every platform
                        // this runs on, so it is compared with OrdinalIgnoreCase rather than after a culture-sensitive
                        // ToLower (a Turkish culture lower-cases a capital 'I' to the dotless 'ı').
                        if (path.EndsWith(FilePatterns.StringsBankExtension, StringComparison.OrdinalIgnoreCase))
                        {
                            allStringsBanks.Add(path);
                        }
                        else if (path.EndsWith(FilePatterns.BankExtension, StringComparison.OrdinalIgnoreCase)
                            || path.EndsWith(FilePatterns.FsbExtension, StringComparison.OrdinalIgnoreCase))
                        {
                            allContentFiles.Add(path);
                        }
                    }
                }
            });

            // Return distinct lists, ensuring strings banks are not duplicated in the content list. Distinct() compares
            // ordinally, so two paths that differ only in case (the same file on Windows) were listed twice; the
            // comparison is therefore explicit and case-insensitive.
            var contentFiles = new List<string>();
            var seenContentFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in allContentFiles)
            {
                if (file.EndsWith(FilePatterns.StringsBankExtension, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (seenContentFiles.Add(file))
                {
                    contentFiles.Add(file);
                }
            }

            var stringsBanks = new List<string>();
            var seenStringsBanks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string bank in allStringsBanks)
            {
                if (seenStringsBanks.Add(bank))
                {
                    stringsBanks.Add(bank);
                }
            }

            return (contentFiles, stringsBanks);
        }

        /// <summary>
        /// Enumerates every file below a directory, skipping reparse points and surviving directories it may not list.
        /// </summary>
        /// <param name="root">The directory to walk. Must exist.</param>
        /// <param name="failedFiles">Receives one entry per directory whose contents could not be enumerated.</param>
        /// <returns>The full paths of the files found.</returns>
        /// <remarks>
        /// <c>Directory.GetFiles(..., SearchOption.AllDirectories)</c> aborts the entire call when a single directory
        /// throws <see cref="UnauthorizedAccessException"/>, so one protected folder cost every container below the
        /// root, and it descends into junctions and symbolic links, which can make the walk unbounded. A manual stack
        /// keeps the cost of a protected folder to that folder and never enters a reparse point.
        /// </remarks>
        private IEnumerable<string> EnumerateFilesRecursive(string root, ConcurrentBag<(string FilePath, Exception ex)> failedFiles)
        {
            var pending = new Stack<string>();
            pending.Push(root);

            while (pending.Count > 0 && !_isClosing)
            {
                string directory = pending.Pop();

                string[] files;
                try
                {
                    files = Directory.GetFiles(directory);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException)
                {
                    // One unreadable directory costs its own contents, not the files of its siblings.
                    failedFiles.Add((directory, ex));
                    continue;
                }

                foreach (string file in files)
                {
                    yield return file;
                }

                string[] directories;
                try
                {
                    directories = Directory.GetDirectories(directory);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException)
                {
                    failedFiles.Add((directory, ex));
                    continue;
                }

                foreach (string child in directories)
                {
                    FileAttributes attributes;
                    try
                    {
                        attributes = File.GetAttributes(child);
                    }
                    catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
                    {
                        failedFiles.Add((child, ex));
                        continue;
                    }

                    // A junction or symbolic link can point at an ancestor (an endless walk) or outside the tree, so
                    // the subdirectory it names is not entered.
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }

                    pending.Push(child);
                }
            }
        }

        #endregion
        #region FSB5 In-House Codec Check
        /// <summary>
        /// Tells whether an FSB5 codec identifier is enumerated by the in-house sample-table walk rather than by FMOD.
        /// </summary>
        /// <param name="codec">The codec identifier read from the FSB5 main header, or -1 when it could not be read.</param>
        /// <returns><c>true</c> when <c>ParseFsb5CeltFallback</c> can enumerate the container.</returns>
        /// <remarks>
        /// The bundled FMOD build cannot open any of these codecs on Windows, so a chunk using one of them must not be
        /// discarded just because <c>GetFsbInternalName</c> returned <c>null</c> for it.
        /// </remarks>
        private static bool IsInHouseFsb5Codec(int codec)
        {
            return codec == Utilities.Fsb5CodecCelt
                || codec == Utilities.Fsb5CodecAt9
                || codec == Utilities.Fsb5CodecXma
                || codec == Utilities.Fsb5CodecImaAdpcm
                || codec == Utilities.Fsb5CodecGcadpcm
                || codec == Utilities.Fsb5CodecOpus;
        }

        #endregion
        #region FSB Chunk Scanning
        /// <summary>
        /// Scans a file in 64KB streaming chunks to locate embedded FSB chunk offsets without whole-file memory allocation.
        /// </summary>
        private List<long> ScanFileForFsbOffsets(string targetPath)
        {
            var offsets = new List<long>();
            try
            {
                using (FileStream fs = new FileStream(targetPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (fs.Length < FsbSpecs.ScanOverlapSize)
                    {
                        return offsets;
                    }

                    byte[] buffer = new byte[AppConstants.BufferSizeLarge];
                    int bytesRead;
                    long fileLength = fs.Length;
                    int scanStart = 0;

                    while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        long bufferStartOffset = fs.Position - bytesRead;
                        int scanLimit = bytesRead - FsbSpecs.SignatureFSB5.Length;

                        for (int i = scanStart; i < scanLimit; i++)
                        {
                            if (buffer[i] == FSB_SIG_CHAR_1 && buffer[i + 1] == FSB_SIG_CHAR_2 && buffer[i + 2] == FSB_SIG_CHAR_3)
                            {
                                if (IsValidFsbHeader(buffer, i, bytesRead, fileLength - (bufferStartOffset + i)))
                                {
                                    offsets.Add(bufferStartOffset + i);
                                    if (offsets.Count >= MaxFsbChunksPerContainer)
                                    {
                                        Utilities.RecordDiagnostic($"'{Path.GetFileName(targetPath)}': the container holds more than {MaxFsbChunksPerContainer} embedded FSB chunks; the scan stops there.");
                                        return offsets;
                                    }
                                }
                            }
                        }

                        if (fs.Position < fs.Length && bytesRead == buffer.Length)
                        {
                            // A full window keeps the previous overlap so a header straddling the boundary is seen.
                            fs.Seek(-FsbSpecs.ScanOverlapSize, SeekOrigin.Current);
                            scanStart = Math.Max(0, FsbSpecs.ScanOverlapSize - MIN_HEADER_CHECK_SIZE + 1);
                        }
                        else if (fs.Position < fs.Length)
                        {
                            // A short read did not fill the buffer, so nothing is carried over: the next read starts at
                            // index 0 with fresh bytes and the whole new window must be scanned. (Rewinding here would
                            // re-read the same bytes, because a short stream keeps returning the same count.)
                            scanStart = 0;
                        }
                    }
                }
            }
            catch (IOException ex)
            {
                // A mid-scan read failure is not "this file has no chunks": the list built so far is a prefix, and
                // returning it silently hid every chunk after the failure point from the tree and the load summary.
                System.Diagnostics.Debug.WriteLine($"ScanFileForFsbOffsets: scanning '{targetPath}' failed after {offsets.Count} chunk(s): {ex.Message}");
                Utilities.RecordDiagnostic($"'{Path.GetFileName(targetPath)}': the container scan stopped early after an I/O error; later chunks may be missing.");
            }
            return offsets;
        }

        #endregion
        #region Bank Analysis & Embedded Chunk Workflow
        /// <summary>
        /// Analyzes a .bank file by scanning for embedded FSB data chunks and creating a hierarchical node structure.
        /// </summary>
        /// <param name="path">The full path to the .bank file.</param>
        /// <param name="root">The parent <see cref="TreeNode"/> to which child FSB nodes will be added.</param>
        /// <param name="progressReporter">A delegate for reporting detailed progress updates to the caller.</param>
        private void AnalyzeBankFile(string path, TreeNode root, Action<string, int> progressReporter)
        {
            if (_isClosing)
            {
                return;
            }

            root.Tag = new BankNode(path);
            progressReporter("[ANALYZING] Scanning for embedded FSB chunks...", 10);
            var fsbOffsets = ScanFileForFsbOffsets(path);

            // A bank can mix plaintext FSB chunks with encrypted ones. The encrypted chunk hides its signature, so
            // the scan above cannot find it: ask for a key whenever any SND chunk is not plaintext, then add the
            // chunks that were not already visible in the original file.
            bool hasPlaintextChunks = fsbOffsets.Count > 0;
            string decryptedPath = null;
            bool hasDecryptedCopy = Utilities.HasEncryptedPayload(path)
                && Utilities.TryDecryptEncryptedFsb(path, progressReporter, LoadToken, out decryptedPath);
            if (hasDecryptedCopy)
            {
                Utilities.RegisterOriginalSourcePath(decryptedPath, path);
            }

            progressReporter($"[ANALYZING] Found {fsbOffsets.Count} potential FSB chunk(s). Validating...", 30);
            if (!hasPlaintextChunks)
            {
                if (hasDecryptedCopy)
                {
                    AppendDecryptedFsbNodes(decryptedPath, root, null, progressReporter);
                }

                return;
            }

            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int fsbCounter = 0;

            // Iterate through validated offsets to create nodes for each embedded FSB.
            foreach (var offset in fsbOffsets)
            {
                // A bank with thousands of embedded chunks can spend minutes here; cancel between chunks.
                if (_isClosing)
                {
                    return;
                }

                fsbCounter++;
                int subProgress = 30 + (int)(((float)fsbCounter / fsbOffsets.Count) * 60);
                progressReporter($"[ANALYZING] Validating chunk {fsbCounter}/{fsbOffsets.Count}...", subProgress);

                // Attempt to retrieve the internal name stored within the FSB header. FMOD 2.x cannot
                // open legacy FSB1-FSB4 containers, so it returns null for them even though the chunk is
                // valid; those versions are therefore parsed without going through FMOD.
                //
                // The same is true of every FSB5 codec the bundled FMOD build lacks (CELT, ATRAC9, XMA, IMA,
                // GC-ADPCM and Opus): createSound fails for them and returns null for a chunk that is perfectly valid, and
                // those chunks used to be dropped here even though the in-house sample-table walk
                // (ParseFsb5CeltFallback) enumerates them correctly. They are therefore let through so the codec
                // dispatch inside ParseFsbFromSource decides, exactly as it does for a standalone .fsb.
                string rawName = GetFsbInternalName(path, offset, out bool openedAsSingleStream);
                char fsbVersion = Utilities.GetFsbVersion(path, offset);
                bool isLegacyContainer = fsbVersion >= FSB_VERSION_1 && fsbVersion <= FSB_VERSION_4;
                bool isInHouseFsb5 = fsbVersion == FSB_VERSION_5
                    && (offset > uint.MaxValue || IsInHouseFsb5Codec(Utilities.ReadFsb5Codec(path, offset)));

                // openedAsSingleStream covers the remaining valid FSB5 shape: a container with no sub-sounds, for which
                // the name probe cannot return anything because it requires numSubSounds > 0. Without this the chunk
                // was reported as unopenable and dropped, while the same bytes parsed correctly as a standalone .fsb.
                if (rawName == null && !isLegacyContainer && !isInHouseFsb5 && !openedAsSingleStream)
                {
                    // Whatever is left is either a stray signature inside audio data or a container this build
                    // cannot open at all. It is reported instead of being dropped without a trace.
                    progressReporter($"[WARNING] Skipping FSB{fsbVersion} chunk at 0x{offset:X}: FMOD could not open it and its codec is not parsed in-house.", 100);
                    continue;
                }

                string baseName = !string.IsNullOrEmpty(rawName)
                    ? Path.GetFileNameWithoutExtension(rawName)
                    : $"{Path.GetFileNameWithoutExtension(path)}_{offset:X}";

                // Ensure unique names for UI display.
                string finalName = baseName + FilePatterns.FsbExtension;
                int dupeCounter = 1;
                while (usedNames.Contains(finalName))
                {
                    finalName = $"{baseName}_{dupeCounter++}{FilePatterns.FsbExtension}";
                }
                usedNames.Add(finalName);

                TreeNode fsbNode = new TreeNode(finalName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder)
                {
                    Tag = new FsbFileNode(path, offset)
                };
                root.Nodes.Add(fsbNode);

                ParseFsbFromSource(path, offset, fsbNode, progressReporter);

                // A container that produced no sub-sounds would otherwise appear as an empty node with no
                // explanation; the placeholder makes the failure visible in the tree.
                if (fsbNode.Nodes.Count == 0)
                {
                    AddUnparsedPlaceholder(fsbNode, Utilities.GetFsbVersion(path, offset));
                }
            }

            if (hasDecryptedCopy)
            {
                // Only the chunks that were not already visible in the original file are added; the decrypted
                // copy contains the plaintext chunks verbatim, so they would otherwise appear twice.
                AppendDecryptedFsbNodes(decryptedPath, root, fsbOffsets, progressReporter);
            }
        }

        #endregion
        #region Decrypted Bank Chunk Nodes
        /// <summary>
        /// Adds the FSB chunks of a decrypted bank copy, skipping offsets already parsed from the original file.
        /// </summary>
        /// <param name="decryptedPath">The decrypted bank copy.</param>
        /// <param name="root">The bank node that receives the chunk nodes.</param>
        /// <param name="skipOffsets">Chunk offsets already present from the original file, or <c>null</c>.</param>
        /// <param name="progressReporter">Progress reporter for the parse steps.</param>
        private void AppendDecryptedFsbNodes(string decryptedPath, TreeNode root, List<long> skipOffsets,
            Action<string, int> progressReporter)
        {
            var decryptedOffsets = ScanFileForFsbOffsets(decryptedPath);
            int addedCount = 0;
            foreach (long offset in decryptedOffsets)
            {
                if (_isClosing)
                {
                    return;
                }

                if (skipOffsets != null && skipOffsets.Contains(offset))
                {
                    continue;
                }

                string baseStem = Path.GetFileNameWithoutExtension(root.Text);
                string baseName = decryptedOffsets.Count > 1
                    ? baseStem + "_" + offset.ToString("X") + FilePatterns.FsbExtension
                    : baseStem + "_decrypted" + FilePatterns.FsbExtension;
                TreeNode decryptedNode = new TreeNode(baseName,
                    FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder,
                    FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder)
                {
                    Tag = new FsbFileNode(decryptedPath, offset)
                };
                root.Nodes.Add(decryptedNode);

                ParseFsbFromSource(decryptedPath, offset, decryptedNode, progressReporter);
                if (decryptedNode.Nodes.Count == 0)
                {
                    AddUnparsedPlaceholder(decryptedNode, Utilities.GetFsbVersion(decryptedPath, offset));
                }

                addedCount++;
            }

            if (addedCount == 0)
            {
                progressReporter("[ANALYZING] The decrypted bank holds no new FSB chunk.", 60);
            }
        }

        #endregion
        #region Scan & Sample Count Caps
        /// <summary>
        /// Hard ceiling for the FSB1 sample count a header may declare.
        /// </summary>
        /// <remarks>
        /// The same order of magnitude the decryption check in <c>Utilities.FsbCrypt</c> uses
        /// (<c>MaxFsb1SampleCount</c>). Every entry is 64 bytes, so this caps a derived table at 64 MB, far above any
        /// real container, while a stray signature inside audio data regularly declares hundreds of millions of
        /// samples.
        /// </remarks>
        private const int MaxFsb1SampleCount = 1 << 20;

        /// <summary>
        /// Hard ceiling for the number of embedded FSB chunks a single container scan will register.
        /// </summary>
        /// <remarks>
        /// Every accepted offset costs a node and at least one FMOD open, so a crafted container that repeats a
        /// plausible 16-32 byte pseudo-header would otherwise register tens of millions of chunks and exhaust memory
        /// and handles. Real banks hold a handful of chunks, so this is far above any legitimate file.
        /// </remarks>
        private const int MaxFsbChunksPerContainer = 4096;

        #endregion
        #region FSB Header Validation
        /// <summary>
        /// Validates if the byte sequence at a given buffer index represents a valid FSB header.
        /// </summary>
        /// <param name="buffer">The byte buffer containing the potential header.</param>
        /// <param name="index">The starting index of the 'FSB' signature in the buffer.</param>
        /// <param name="validLength">Number of bytes in the buffer that hold data from the file. Bytes beyond this are
        /// left over from an earlier read and must not be read as part of a header.</param>
        /// <param name="remainingFileBytes">Number of file bytes from the offset <paramref name="index"/> names to the
        /// end of the file. The FSB1 branch needs it because that header declares no table size, so the derived table
        /// can only be bounded by the real file length.</param>
        /// <returns><c>true</c> if the header appears valid; otherwise, <c>false</c>.</returns>
        private bool IsValidFsbHeader(byte[] buffer, int index, int validLength, long remainingFileBytes)
        {
            try
            {
                // Ensure there is enough file data in the buffer to read a minimal header.
                if (index + MIN_HEADER_CHECK_SIZE > validLength || index + MIN_HEADER_CHECK_SIZE > buffer.Length)
                {
                    return false;
                }

                // Double-check signature.
                if (buffer[index] != FSB_SIG_CHAR_1 || buffer[index + 1] != FSB_SIG_CHAR_2 || buffer[index + 2] != FSB_SIG_CHAR_3)
                {
                    return false;
                }

                byte versionChar = buffer[index + 3];

                if (versionChar == FSB_VERSION_5)
                {
                    int numSamples = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_0x08);
                    if (numSamples <= 0)
                    {
                        return false;
                    }

                    uint sampleHeadersSize = BitConverter.ToUInt32(buffer, index + FsbSpecs.Offset_0x0C);

                    // The table must exist and describe at least one entry, but the data section may legitimately be
                    // empty: a bank whose entries all carry no payload still declares those entries, and the parser
                    // publishes them. Rejecting dataSize == 0 here made such a container visible as a standalone .fsb
                    // and invisible when embedded in a .bank.
                    if (sampleHeadersSize == 0)
                    {
                        return false;
                    }

                    // The table itself has to fit in the bytes that follow this offset. Without this bound a crafted
                    // run could declare a multi-gigabyte table and pass the scan, costing a createSound attempt before
                    // the container parser rejected it; the FSB1 branch already applies the same check.
                    if ((long)sampleHeadersSize > remainingFileBytes - MIN_HEADER_CHECK_SIZE)
                    {
                        return false;
                    }

                    // Apply the same geometry check the FSB3/4 branch uses. Every sample needs at least one 8-byte
                    // mode word, so a table smaller than that cannot be a real container. Without it any "FSB5" byte
                    // run inside audio data passed the test, and each false positive cost a createSound call before
                    // being discarded.
                    if (sampleHeadersSize < (long)numSamples * 8L)
                    {
                        return false;
                    }
                    return true;
                }
                else if (versionChar >= '2' && versionChar <= FSB_VERSION_4)
                {
                    int numSamples = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB4_NumSamples);
                    int shdrSize = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB4_SHdrSize);
                    int dataSize = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB4_DataSize);

                    if (numSamples <= 0 || shdrSize <= 0 || dataSize <= 0)
                    {
                        return false;
                    }

                    // The sample-header table must be large enough for at least the smallest entry
                    // (the 8-byte compact header) per sample. shdrSize also carries up to 15 bytes of
                    // trailing 16-byte alignment padding, so it is not required to be a multiple of numSamples.
                    if (shdrSize < (long)numSamples * FsbSpecs.CompactSampleHeaderSize)
                    {
                        return false;
                    }
                    return true;
                }
                else if (versionChar == FSB_VERSION_1)
                {
                    // FSB1 stores no per-entry size field, so the sample-header table is derived from the sample count
                    // alone. Without the two bounds below any "FSB1" byte run inside audio data passed the test: the
                    // count read from such a run is arbitrary (the two runs in the Redelax bank declared 1,414,285,873
                    // and 1,343,307,777 samples), and each false positive cost a full parse before being discarded.
                    int numSamples = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB3_NumSamples);
                    if (numSamples <= 0 || numSamples > MaxFsb1SampleCount)
                    {
                        return false;
                    }

                    // The derived table must fit in the bytes that follow the 16-byte main header; that is the same
                    // check the FSB3/4 branch makes against its declared shdrSize, with the file length standing in
                    // for the size field this format does not have.
                    long tableBytes = (long)numSamples * FsbSpecs.Fsb1SampleHeaderSize;
                    if (tableBytes > remainingFileBytes - FsbSpecs.HeaderSize_FSB1)
                    {
                        return false;
                    }
                    return true;
                }

                return false;
            }
            catch (Exception)
            {
                // Any exception during parsing indicates an invalid header.
                return false;
            }
        }

        #endregion
        #region Standalone FSB Analysis
        /// <summary>
        /// Analyzes a standalone .fsb file by parsing it as a single FSB container.
        /// </summary>
        /// <param name="path">The full path to the .fsb file.</param>
        /// <param name="root">The parent <see cref="TreeNode"/> which will represent this FSB file.</param>
        /// <param name="progressReporter">A delegate for reporting detailed progress updates to the caller.</param>
        private void AnalyzeFsbFile(string path, TreeNode root, Action<string, int> progressReporter)
        {
            if (_isClosing)
            {
                return;
            }
            root.Tag = new FsbFileNode(path, 0);

            // A standalone .fsb can still be a concatenation of several containers (older console bundles).
            // The scan is bounded so a multi-GB file is not read twice before anything is shown.
            const long MultiContainerScanLimit = 64L * 1024 * 1024;
            List<long> offsets = null;
            try
            {
                if (new FileInfo(path).Length <= MultiContainerScanLimit)
                {
                    offsets = ScanFileForFsbOffsets(path);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"AnalyzeFsbFile: scan failed for '{path}': {ex.Message}");
            }

            if (offsets != null && offsets.Count > 1)
            {
                string baseName = Path.GetFileNameWithoutExtension(path);
                foreach (long offset in offsets)
                {
                    if (_isClosing)
                    {
                        return;
                    }

                    var chunkNode = new TreeNode(
                        $"{baseName}_{offset:X}{FilePatterns.FsbExtension}",
                        FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder,
                        FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder)
                    {
                        Tag = new FsbFileNode(path, offset)
                    };
                    root.Nodes.Add(chunkNode);

                    ParseFsbFromSource(path, offset, chunkNode, progressReporter);
                    if (chunkNode.Nodes.Count == 0)
                    {
                        AddUnparsedPlaceholder(chunkNode, Utilities.GetFsbVersion(path, offset));
                    }
                }

                return;
            }

            long singleOffset = offsets != null && offsets.Count == 1 ? offsets[0] : 0;
            if (singleOffset != 0)
            {
                root.Tag = new FsbFileNode(path, singleOffset);
            }

            ParseFsbFromSource(path, singleOffset, root, progressReporter);

            // A container that produced no sub-sounds would otherwise appear as an empty node with no explanation;
            // the placeholder makes the failure visible in the tree.
            if (root.Nodes.Count == 0)
            {
                AddUnparsedPlaceholder(root, Utilities.GetFsbVersion(path, singleOffset));
            }
        }

        #endregion
        #region Unparsed Node Placeholder
        /// <summary>
        /// Adds a child node that explains why a container produced no sub-sounds.
        /// </summary>
        /// <param name="parentNode">The container node. Must not be <c>null</c>.</param>
        /// <param name="version">
        /// The detected FSB version character, or <see cref="Utilities.INVALID_FSB_VERSION_CHAR"/> when it could
        /// not be read.
        /// </param>
        /// <remarks>
        /// Without this marker a rejected container looked exactly like a file that simply contains no audio, so the
        /// reason a file could not be opened was only visible in the log.
        /// </remarks>
        private static void AddUnparsedPlaceholder(TreeNode parentNode, char version)
        {
            string label = version == Utilities.INVALID_FSB_VERSION_CHAR
                ? "[Not parsed] unknown container: unsupported layout or unreadable file"
                : $"[Not parsed] FSB{version}: unsupported layout or unreadable container";
            parentNode.Nodes.Add(new TreeNode(label));
        }

        #endregion
        #endregion
    }
}