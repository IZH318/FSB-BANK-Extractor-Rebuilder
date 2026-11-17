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
 *  - Last Update: 2026-11-18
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
            var fsbOffsets = new List<uint>();

            progressReporter("[ANALYZING] Scanning for embedded FSB chunks...", 10);

            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    // If the file is smaller than the overlap size, reliable scanning is not possible.
                    if (fs.Length < FsbSpecs.ScanOverlapSize)
                    {
                        return;
                    }

                    byte[] buffer = new byte[AppConstants.BufferSizeLarge];
                    int bytesRead;
                    long fileLength = fs.Length;

                    // The tail of the previous buffer is re-read at the head of this one, so those bytes must not be
                    // scanned again: a header there used to be appended to 'fsbOffsets' twice, which produced two
                    // nodes, two parses and two extracted files (the second renamed with a "_1" suffix). Everything
                    // whose header check already fitted inside the previous buffer is skipped; the bytes that had no
                    // lookahead there are scanned here for the first time.
                    int scanStart = 0;

                    // Scan the file linearly to find the "FSB" signature.
                    // An overlap strategy is used to ensure signatures crossing buffer boundaries are not missed.
                    while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        long bufferStartOffset = fs.Position - bytesRead;
                        int scanLimit = bytesRead - FsbSpecs.SignatureFSB5.Length;

                        for (int i = scanStart; i < scanLimit; i++)
                        {
                            // Check for 'F', 'S', 'B' sequence.
                            if (buffer[i] == FSB_SIG_CHAR_1 && buffer[i + 1] == FSB_SIG_CHAR_2 && buffer[i + 2] == FSB_SIG_CHAR_3)
                            {
                                if (IsValidFsbHeader(buffer, i, bytesRead, fileLength - (bufferStartOffset + i)))
                                {
                                    fsbOffsets.Add((uint)(bufferStartOffset + i));
                                }
                            }
                        }

                        // Move the file pointer back by the overlap size to handle boundary cases.
                        if (fs.Position < fs.Length)
                        {
                            fs.Seek(-FsbSpecs.ScanOverlapSize, SeekOrigin.Current);

                            // Resume where the previous pass ran out of lookahead: every position whose whole header
                            // check fitted inside the previous buffer was scanned there, so only the tail of the
                            // overlap that had too few following bytes to be validated is scanned here.
                            scanStart = Math.Max(0, FsbSpecs.ScanOverlapSize - MIN_HEADER_CHECK_SIZE + 1);
                        }
                    }
                }
            }
            catch (IOException)
            {
                // File access errors are expected if the file is locked or corrupt.
                // We simply return, as the file cannot be analyzed further.
                return;
            }

            progressReporter($"[ANALYZING] Found {fsbOffsets.Count} potential FSB chunk(s). Validating...", 30);
            if (fsbOffsets.Count == 0)
            {
                // An encrypted FSB payload hides even the signature, so the scan above finds nothing. Try the
                // session key once and parse the decrypted container when one is produced.
                string decryptedPath;
                if (Utilities.TryDecryptEncryptedFsb(path, progressReporter, out decryptedPath))
                {
                    // The decrypted copy is the whole bank, so the FSB chunk keeps its original offset.
                    byte[] decrypted = null;
                    try
                    {
                        decrypted = File.ReadAllBytes(decryptedPath);
                    }
                    catch (IOException)
                    {
                        decrypted = null;
                    }

                    var decryptedOffsets = new List<uint>();
                    if (decrypted != null)
                    {
                        for (int i = 0; i + MIN_HEADER_CHECK_SIZE <= decrypted.Length; i++)
                        {
                            if (decrypted[i] == FSB_SIG_CHAR_1 && decrypted[i + 1] == FSB_SIG_CHAR_2
                                && decrypted[i + 2] == FSB_SIG_CHAR_3 && IsValidFsbHeader(decrypted, i, decrypted.Length, decrypted.Length - i))
                            {
                                decryptedOffsets.Add((uint)i);
                            }
                        }
                    }

                    int index = 0;
                    foreach (uint offset in decryptedOffsets)
                    {
                        string baseName = decryptedOffsets.Count > 1
                            ? Path.GetFileNameWithoutExtension(path) + "_" + offset.ToString("X") + FilePatterns.FsbExtension
                            : Path.GetFileNameWithoutExtension(path) + "_decrypted" + FilePatterns.FsbExtension;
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

                        index++;
                    }

                    if (index == 0)
                    {
                        progressReporter("[ANALYZING] The decrypted bank holds no FSB chunk.", 60);
                    }
                }

                return;
            }

            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int fsbCounter = 0;

            // Iterate through validated offsets to create nodes for each embedded FSB.
            foreach (var offset in fsbOffsets)
            {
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
                string rawName = GetFsbInternalName(path, offset);
                char fsbVersion = Utilities.GetFsbVersion(path, offset);
                bool isLegacyContainer = fsbVersion >= FSB_VERSION_1 && fsbVersion <= FSB_VERSION_4;
                bool isInHouseFsb5 = fsbVersion == FSB_VERSION_5 && IsInHouseFsb5Codec(Utilities.ReadFsb5Codec(path, offset));

                if (rawName == null && !isLegacyContainer && !isInHouseFsb5)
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
                    uint dataSize = BitConverter.ToUInt32(buffer, index + FsbSpecs.Offset_0x14);

                    if (sampleHeadersSize == 0 || dataSize == 0)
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
            ParseFsbFromSource(path, 0, root, progressReporter);

            // A container that produced no sub-sounds would otherwise appear as an empty node with no explanation;
            // the placeholder makes the failure visible in the tree.
            if (root.Nodes.Count == 0)
            {
                AddUnparsedPlaceholder(root, Utilities.GetFsbVersion(path, 0));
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