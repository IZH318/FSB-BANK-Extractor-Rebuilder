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
 *  - Architecture: Any CPU (Optimized for x64)
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-13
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
                        try
                        {
                            // Recursively find all supported file types in the directory.
                            allStringsBanks.AddRange(Directory.GetFiles(path, FilePatterns.StringsBankSearchPattern, SearchOption.AllDirectories));
                            allContentFiles.AddRange(Directory.GetFiles(path, FilePatterns.BankSearchPattern, SearchOption.AllDirectories));
                            allContentFiles.AddRange(Directory.GetFiles(path, FilePatterns.FsbSearchPattern, SearchOption.AllDirectories));
                        }
                        catch (Exception ex)
                        {
                            failedFiles.Add((path, ex));
                        }
                    }
                    else if (File.Exists(path))
                    {
                        // Classify the single file path provided.
                        string name = Path.GetFileName(path).ToLower();
                        if (name.EndsWith(FilePatterns.StringsBankExtension))
                        {
                            allStringsBanks.Add(path);
                        }
                        else if (name.EndsWith(FilePatterns.BankExtension) || name.EndsWith(FilePatterns.FsbExtension))
                        {
                            allContentFiles.Add(path);
                        }
                    }
                }
            });

            // Return distinct lists, ensuring strings banks are not duplicated in the content list.
            return (
                allContentFiles.Where(f => !f.ToLower().EndsWith(FilePatterns.StringsBankExtension)).Distinct().ToList(),
                allStringsBanks.Distinct().ToList()
            );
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

                    // Scan the file linearly to find the "FSB" signature.
                    // An overlap strategy is used to ensure signatures crossing buffer boundaries are not missed.
                    while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        long bufferStartOffset = fs.Position - bytesRead;
                        int scanLimit = bytesRead - FsbSpecs.SignatureFSB5.Length;

                        for (int i = 0; i < scanLimit; i++)
                        {
                            // Check for 'F', 'S', 'B' sequence.
                            if (buffer[i] == FSB_SIG_CHAR_1 && buffer[i + 1] == FSB_SIG_CHAR_2 && buffer[i + 2] == FSB_SIG_CHAR_3)
                            {
                                if (IsValidFsbHeader(buffer, i, bytesRead))
                                {
                                    fsbOffsets.Add((uint)(bufferStartOffset + i));
                                }
                            }
                        }

                        // Move the file pointer back by the overlap size to handle boundary cases.
                        if (fs.Position < fs.Length)
                        {
                            fs.Seek(-FsbSpecs.ScanOverlapSize, SeekOrigin.Current);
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
                                && decrypted[i + 2] == FSB_SIG_CHAR_3 && IsValidFsbHeader(decrypted, i, decrypted.Length))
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
                // valid; only FSB3/FSB4 are therefore parsed without going through FMOD. Every other
                // version keeps the previous behaviour, where a chunk FMOD cannot open is discarded so
                // that stray signature matches inside audio data never reach the tree.
                string rawName = GetFsbInternalName(path, offset);
                char fsbVersion = Utilities.GetFsbVersion(path, offset);
                bool isLegacyContainer = fsbVersion == '3' || fsbVersion == '4';

                if (rawName == null && !isLegacyContainer)
                {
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
        #region FSB Header Validation
        /// <summary>
        /// Validates if the byte sequence at a given buffer index represents a valid FSB header.
        /// </summary>
        /// <param name="buffer">The byte buffer containing the potential header.</param>
        /// <param name="index">The starting index of the 'FSB' signature in the buffer.</param>
        /// <param name="validLength">Number of bytes in the buffer that hold data from the file. Bytes beyond this are
        /// left over from an earlier read and must not be read as part of a header.</param>
        /// <returns><c>true</c> if the header appears valid; otherwise, <c>false</c>.</returns>
        private bool IsValidFsbHeader(byte[] buffer, int index, int validLength)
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
                    // FSB1 validation is less strict due to format simplicity.
                    int numSamples = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB3_NumSamples);
                    if (numSamples <= 0)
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