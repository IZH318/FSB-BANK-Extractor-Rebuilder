/**
 * @file AssetLoader.cs
 * @brief Handles the loading, parsing, and analysis of FMOD .bank and .fsb files.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This class is responsible for asynchronously discovering and analyzing audio assets from user-provided paths.
 * It employs a hybrid approach, using the FMOD API for modern FSB5 containers and a custom binary parser for
 * legacy FSB3 and FSB4 formats. The results are structured into a hierarchical collection of TreeNode objects
 * suitable for display in a TreeView control.
 *
 * Key Features:
 *  - Asynchronous Loading: Runs file discovery, encrypted-container probing and parallel analysis on background
 *    threads to keep the UI responsive.
 *  - Parallel Analysis: Utilizes parallel processing to scan multiple files concurrently.
 *  - Hybrid Parsing Engine: Dispatches parsing logic between the FMOD API and the in-house binary parsers for
 *    legacy FSB1-FSB4 containers and the FSB5 codecs the bundled FMOD build cannot open.
 *  - Pre-Caching Strategy: Keeps FMOD container handles open after analysis and registers them with FmodManager
 *    to ensure instant playback without re-parsing headers.
 *  - Recursive Discovery: Scans directories recursively to find all compatible audio containers.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: Any CPU (Optimized for x64)
 *  - Key Dependencies: FMOD Core/Studio API
 *  - Last Update: 2026-11-06
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD; // Core API
using FMOD.Studio; // Studio API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Manages the discovery, loading, and parsing of FMOD audio assets.
    /// </summary>
    public class AssetLoader
    {
        #region 1. Constants & Fields

        /// <summary>
        /// Defines file extensions and search patterns used for asset discovery.
        /// These are centralized to ensure consistency across the application.
        /// </summary>
        private static class FilePatterns
        {
            /// <summary>
            /// File extension for FMOD Bank files, used to identify primary containers.
            /// </summary>
            public const string BankExtension = ".bank";

            /// <summary>
            /// File extension for FMOD Sound Bank files, used to identify audio-only containers.
            /// </summary>
            public const string FsbExtension = ".fsb";

            /// <summary>
            /// File extension for FMOD Strings Bank files, which contain metadata for resolving names.
            /// </summary>
            public const string StringsBankExtension = ".strings.bank";

            /// <summary>
            /// Search pattern for discovering FMOD Strings Bank files within directories.
            /// </summary>
            public const string StringsBankSearchPattern = "*.strings.bank";

            /// <summary>
            /// Search pattern for discovering primary FMOD Bank files within directories.
            /// </summary>
            public const string BankSearchPattern = "*.bank";

            /// <summary>
            /// Search pattern for discovering FMOD Sound Bank files within directories.
            /// </summary>
            public const string FsbSearchPattern = "*.fsb";
        }

        /// <summary>
        /// Defines the maximum number of threads to use when analyzing files in parallel.
        /// </summary>
        /// <remarks>
        /// Limiting this to the processor count avoids excessive context switching overhead, although I/O is often the bottleneck.
        /// This value is determined at startup and is not configurable at runtime.
        /// </remarks>
        private static readonly int MAX_PARALLEL_FILES = Environment.ProcessorCount;

        /// <summary>
        /// Defines the minimum number of bytes required to validate a potential FSB header.
        /// </summary>
        private const int MIN_HEADER_CHECK_SIZE = 32;

        /// <summary>
        /// Defines the default sample rate to use if a legacy header specifies zero, preventing division-by-zero errors.
        /// </summary>
        private const int DEFAULT_FREQUENCY = 44100;

        /// <summary>
        /// Defines the buffer size for retrieving internal FMOD names, preventing buffer overflows.
        /// </summary>
        private const int MAX_NAME_BUFFER = 256;

        /// <summary>
        /// Represents the character identifier for the first byte 'F' of the FSB signature.
        /// </summary>
        private const char FSB_SIG_CHAR_1 = 'F';

        /// <summary>
        /// Represents the character identifier for the second byte 'S' of the FSB signature.
        /// </summary>
        private const char FSB_SIG_CHAR_2 = 'S';

        /// <summary>
        /// Represents the character identifier for the third byte 'B' of the FSB signature.
        /// </summary>
        private const char FSB_SIG_CHAR_3 = 'B';

        /// <summary>
        /// Represents the character identifier for FSB version 5.
        /// </summary>
        private const char FSB_VERSION_5 = '5';

        /// <summary>
        /// Represents the character identifier for FSB version 4.
        /// </summary>
        private const char FSB_VERSION_4 = '4';

        /// <summary>
        /// Represents the character identifier for FSB version 3.
        /// </summary>
        private const char FSB_VERSION_3 = '3';

        /// <summary>
        /// Represents the character identifier for FSB version 1.
        /// </summary>
        private const char FSB_VERSION_1 = '1';

        /// <summary>
        /// The FmodManager instance used to register cached containers and access FMOD systems.
        /// </summary>
        private readonly FmodManager _fmodManager;

        /// <summary>
        /// The FMOD Studio System instance for high-level operations like loading banks.
        /// </summary>
        private readonly FMOD.Studio.System _studioSystem;

        /// <summary>
        /// The FMOD Core System instance for low-level audio processing like creating sounds.
        /// </summary>
        private readonly FMOD.System _coreSystem;

        /// <summary>
        /// A synchronization lock object to ensure thread-safe access to FMOD API calls.
        /// </summary>
        private readonly object _fmodLock;

        /// <summary>
        /// A volatile flag to signal that the application is closing, used for graceful cancellation of long-running tasks.
        /// </summary>
        private volatile bool _isClosing = false;

        #endregion

        #region 2. Initialization

        /// <summary>
        /// Initializes a new instance of the <see cref="AssetLoader"/> class.
        /// </summary>
        /// <param name="fmodManager">
        /// The central FmodManager instance. Must not be null. This loader relies on it for FMOD system access and asset caching.
        /// </param>
        public AssetLoader(FmodManager fmodManager)
        {
            _fmodManager = fmodManager;
            _studioSystem = fmodManager.StudioSystem;
            _coreSystem = fmodManager.CoreSystem;
            _fmodLock = fmodManager.SyncLock;
        }

        #endregion

        #region 3. Public API

        /// <summary>
        /// Asynchronously loads and analyzes all FMOD assets from the specified input paths.
        /// </summary>
        /// <remarks>
        /// Processing steps:
        ///  1) Unload all previously loaded banks to ensure a clean state.
        ///  2) Discover all relevant .bank and .fsb files from the input paths.
        ///  3) Pre-load all strings banks to resolve event and bus names automatically.
        ///  4) Run the main analysis loop on a background thread using parallel processing.
        ///  5) Perform final logical post-processing and update the UI structure.
        /// </remarks>
        /// <param name="inputPaths">An enumerable collection of file and/or directory paths to scan. Must not be null.</param>
        /// <param name="progress">An IProgress provider to report status and percentage updates to the UI. Can be null.</param>
        /// <param name="token">A CancellationToken to signal when the operation should be aborted.</param>
        /// <returns>
        /// A task that represents the asynchronous operation. The task result is a tuple where:
        /// - `Nodes` is a list of root <see cref="TreeNode"/> objects ready for UI display.
        /// - `FailedFiles` is a thread-safe bag collecting all file paths and exceptions that occurred during processing, for later reporting.
        /// </returns>
        public async Task<(List<TreeNode> Nodes, ConcurrentBag<(string FilePath, Exception ex)> FailedFiles)> LoadAssetsAsync(
            IEnumerable<string> inputPaths,
            IProgress<ProgressReport> progress,
            CancellationToken token)
        {
            var failedFiles = new ConcurrentBag<(string FilePath, Exception ex)>();
            token.Register(() => _isClosing = true);

            // Step 1: Unload all previously loaded banks to ensure a clean state.
            // This prevents ID collisions and ensures we aren't referencing stale data.
            // Both statements below destroy handles that a live playback session may still reference
            // (a session borrows the cached container instead of owning it), so they are serialized on
            // the shared SyncLock like every other FMOD call: releasing a container while the session or
            // the analyzer's reader is still alive would leave them holding a freed native object.
            // FmodManager.ClearCache() takes the same lock itself, which is harmless here - Monitor is
            // re-entrant for the calling thread - so this call site depends only on that re-entrancy.
            lock (_fmodLock)
            {
                if (_studioSystem.isValid())
                {
                    _studioSystem.unloadAll();
                }

                // Explicitly clear the FmodManager cache since we are starting a new session.
                _fmodManager.ClearCache();
            }

            progress?.Report(new ProgressReport("[SCANNING] Discovering files in selected paths...", 2));

            // Step 2: Discover all relevant .bank and .fsb files from the input paths.
            // This separates file discovery logic from analysis logic for cleaner separation of concerns.
            var (allContentFiles, allStringsBanks) = await DiscoverFilesAsync(inputPaths, failedFiles);
            int totalFilesToScan = allContentFiles.Count;

            if (totalFilesToScan == 0)
            {
                progress?.Report(new ProgressReport("[INFO] No compatible .bank or .fsb files were found.", 100));
                return (new List<TreeNode>(), failedFiles);
            }

            // Step 3: Pre-load all strings banks to resolve event and bus names automatically.
            // Strings banks must be loaded before main banks so FMOD can map GUIDs to paths/names.
            progress?.Report(new ProgressReport($"[PRE-PROCESSING] Loading {allStringsBanks.Count} strings bank(s)...", 7));
            foreach (string sb in allStringsBanks)
            {
                if (_studioSystem.isValid())
                {
                    // The Studio API is not thread-safe, so the load is serialized with the Core and
                    // Studio calls made by playback, the analyzer and the parallel analysis workers.
                    // Only the call itself sits inside the lock window; the loop over the strings banks
                    // stays outside so other threads are not blocked for the whole pre-load.
                    lock (_fmodLock)
                    {
                        _studioSystem.loadBankFile(sb, LOAD_BANK_FLAGS.NORMAL, out _);
                    }
                }
            }

            progress?.Report(new ProgressReport("[ANALYZING] Starting parallel file analysis...", 10));

            var resultNodes = new ConcurrentBag<TreeNode>();
            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = MAX_PARALLEL_FILES, CancellationToken = token };
            int processedFilesCount = 0;

            // Step 4: Run the main analysis loop on a background thread using parallel processing.
            // Parallel.ForEach is used to maximize CPU usage during parsing, though disk I/O may still be a bottleneck.
            await Task.Run(() =>
            {
                try
                {
                    Parallel.ForEach(allContentFiles, parallelOptions, (filePath) =>
                    {
                        token.ThrowIfCancellationRequested();

                        // Use an atomic operation for thread-safe counter incrementation.
                        int currentFileIndex = Interlocked.Increment(ref processedFilesCount);
                        string fileName = Path.GetFileName(filePath);

                        // Define a local progress reporter for this specific file context.
                        Action<string, int> singleFileProgress = (subStatus, subProgress) =>
                        {
                            double fileProgressStart = AppConstants.ProgressWeightInit + ((double)(currentFileIndex - 1) / totalFilesToScan * AppConstants.ProgressWeightAnalysis);
                            double fileProgressRange = AppConstants.ProgressWeightAnalysis / totalFilesToScan;
                            int overallProgress = subProgress >= 0 ? (int)(fileProgressStart + (subProgress / 100.0 * fileProgressRange)) : -1;
                            string statusText = $"[ANALYZING] [{currentFileIndex}/{totalFilesToScan}] {fileName} | {subStatus}";
                            progress?.Report(new ProgressReport(statusText, overallProgress));
                        };

                        try
                        {
                            singleFileProgress("Initializing analysis...", 0);

                            TreeNode rootNode = new TreeNode(fileName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.File, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.File);
                            string ext = Path.GetExtension(filePath).ToLower();

                            if (ext == FilePatterns.BankExtension)
                            {
                                AnalyzeBankFile(filePath, rootNode, singleFileProgress);
                            }
                            else if (ext == FilePatterns.FsbExtension)
                            {
                                AnalyzeFsbFile(filePath, rootNode, singleFileProgress);
                            }

                            singleFileProgress("Analysis complete.", 100);
                            resultNodes.Add(rootNode);
                        }
                        catch (Exception ex)
                        {
                            failedFiles.Add((filePath, ex));
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    _isClosing = true;
                }
            }, token);

            if (_isClosing)
            {
                return (new List<TreeNode>(), failedFiles);
            }

            // Step 5: Perform final logical post-processing and update the UI structure.
            // We sort nodes alphabetically and attach FMOD Studio logical data (events) to Bank nodes.
            var nodesList = resultNodes.OrderBy(n => n.Text).ToList();

            progress?.Report(new ProgressReport("[FINALIZING] Building logical structure...", 98));

            foreach (TreeNode node in nodesList)
            {
                if (_isClosing)
                {
                    break;
                }
                if (node.Tag is BankNode data)
                {
                    AnalyzeBankLogic(data.ExtraInfo, node);
                }
            }

            return (nodesList, failedFiles);
        }

        #endregion

        #region 4. File Discovery & Analysis Workflow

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
                                if (IsValidFsbHeader(buffer, i))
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
                // open legacy FSB3/FSB4 containers, so it returns null for them even though the chunk is
                // valid; those versions are therefore parsed without going through FMOD. Every other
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
            }
        }

        /// <summary>
        /// Validates if the byte sequence at a given buffer index represents a valid FSB header.
        /// </summary>
        /// <param name="buffer">The byte buffer containing the potential header.</param>
        /// <param name="index">The starting index of the 'FSB' signature in the buffer.</param>
        /// <returns><c>true</c> if the header appears valid; otherwise, <c>false</c>.</returns>
        private bool IsValidFsbHeader(byte[] buffer, int index)
        {
            try
            {
                // Ensure there is enough data in the buffer to read a minimal header.
                if (index + MIN_HEADER_CHECK_SIZE > buffer.Length)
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
        }

        #endregion

        #region 5. FSB Parsing Methods

        /// <summary>
        /// Determines the FSB version from the file header and dispatches to the appropriate parser.
        /// </summary>
        /// <param name="path">The path to the source file containing the FSB data.</param>
        /// <param name="offset">The starting offset of the FSB data within the file.</param>
        /// <param name="parentNode">The parent <see cref="TreeNode"/> to which sub-sounds will be added.</param>
        /// <param name="progressReporter">A delegate for reporting progress updates.</param>
        private void ParseFsbFromSource(string path, uint offset, TreeNode parentNode, Action<string, int> progressReporter)
        {
            if (_isClosing)
            {
                return;
            }

            // Populate FsbFileNode with container-level details.
            if (parentNode.Tag is FsbFileNode fsbNode)
            {
                Sound containerSound = new Sound();
                try
                {
                    // The transient container handle is opened, read and released inside one lock window:
                    // creating and freeing a Sound must not overlap another thread's FMOD call. The
                    // metadata queries below only read that handle and perform no file I/O.
                    lock (_fmodLock)
                    {
                        var exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                        if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out containerSound) == RESULT.OK)
                        {
                            fsbNode.ContainerInfo = Utilities.GetFsbContainerInfo(containerSound);
                        }

                        // Release the handle under the same lock that created it.
                        Utilities.SafeRelease(ref containerSound);
                    }
                }
                finally
                {
                    // Safety net for the case where the locked block threw before its own release ran.
                    Utilities.SafeRelease(ref containerSound);
                }
            }

            char version = Utilities.GetFsbVersion(path, offset);
            if (version == '\0')
            {
                progressReporter($"[ERROR] Could not determine FSB version at offset 0x{offset:X}", 100);
                return;
            }

            switch (version)
            {
                case FSB_VERSION_5:
                    // FSB5 is modern and well-supported by the FMOD API.
                    ParseFsbViaFmod(path, offset, parentNode, progressReporter);
                    break;

                case FSB_VERSION_3:
                case FSB_VERSION_4:
                    // Legacy versions (FSB3/4) often fail in the modern FMOD API.
                    // We dispatch to the custom binary parser for robust handling.
                    bool success = ParseLegacyFsb(path, offset, parentNode, version, progressReporter);
                    if (!success)
                    {
                        progressReporter($"[ERROR] Failed to manually parse FSB version '{version}'.", 100);
                    }
                    break;

                default:
                    // For unknown or very old versions, attempt the API as a fallback.
                    progressReporter($"[WARNING] Unsupported FSB version '{version}'. Attempting to parse with FMOD API...", 50);
                    ParseFsbViaFmod(path, offset, parentNode, progressReporter);
                    break;
            }
        }

        /// <summary>
        /// Parses an FSB container using the FMOD Core API and registers the opened container for instant playback.
        /// </summary>
        /// <param name="path">The full path to the source file.</param>
        /// <param name="offset">The starting offset of the FSB data within the file.</param>
        /// <param name="parentNode">The parent <see cref="TreeNode"/> to which sub-sound nodes will be added.</param>
        /// <param name="progressReporter">A delegate for reporting progress updates during parsing.</param>
        private void ParseFsbViaFmod(string path, uint offset, TreeNode parentNode, Action<string, int> progressReporter)
        {
            Sound sound = new Sound();
            Sound subSound = new Sound();
            bool registrationSuccess = false;

            try
            {
                List<TreeNode> newNodes = new List<TreeNode>();
                int numSub = 0;

                // Only the handle-creating and handle-deriving Core calls are serialized here. The
                // per-sub-sound metadata gathering that follows runs outside the lock on purpose:
                // Utilities.GetAudioInfo re-parses the container header from disk, and holding SyncLock
                // across that I/O would stall playback, the analyzer and every worker for the whole file.
                lock (_fmodLock)
                {
                    var exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };

                    // Open the sound ignoring tags to speed up loading and avoid metadata parsing overhead.
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM | MODE.IGNORETAGS, ref exinfo, out sound) == RESULT.OK)
                    {
                        // Register the open container handle with the FmodManager immediately.
                        // This pre-caching strategy keeps the file handle open and its headers parsed,
                        // eliminating playback latency when the user selects the sound.
                        _fmodManager.RegisterContainer(path, offset, sound);
                        registrationSuccess = true;

                        sound.getNumSubSounds(out numSub);
                    }
                }

                // 'registrationSuccess' is true exactly when the container opened, so it also gates the
                // sub-sound walk that used to sit inside the same lock window.
                if (registrationSuccess)
                {
                    if (numSub > 0)
                    {
                        for (int i = 0; i < numSub; i++)
                        {
                            if (_isClosing)
                            {
                                break;
                            }

                            int subSoundProgress = (int)((float)(i + 1) / numSub * 100);
                            progressReporter($"Processing sub-sound {i + 1}/{numSub}", subSoundProgress);

                            // Re-acquire the lock for the single Core call that derives the borrowed child
                            // handle, then drop it again: the metadata read below must not run under it.
                            lock (_fmodLock)
                            {
                                sound.getSubSound(i, out subSound);
                            }

                            // Runs unlocked: Utilities.GetAudioInfo queries the borrowed sub-sound and then
                            // re-parses the FSB5 sample headers from the file itself.
                            AudioInfo info = Utilities.GetAudioInfo(subSound, i, path, offset);

                            string displayName = string.IsNullOrEmpty(info.Name) ? $"Sub_{i}" : info.Name;
                            TreeNode node = new TreeNode(displayName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                            {
                                Tag = new AudioDataNode(info, offset, path)
                            };
                            newNodes.Add(node);

                            // 'subSound' is a borrowed child of 'sound' (from getSubSound), so only its wrapper
                            // handle is cleared here; releasing it is left to the owning parent handle below.
                            Utilities.SafeClearHandle(ref subSound);
                        }
                    }
                    else
                    {
                        // Handle cases where the FSB is a single stream without sub-sounds.
                        AudioInfo info = Utilities.GetAudioInfo(sound, 0, path, offset);
                        if (info.LengthMs > 0)
                        {
                            string displayName = string.IsNullOrEmpty(info.Name) ? Path.GetFileNameWithoutExtension(path) : info.Name;
                            TreeNode node = new TreeNode(displayName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                            {
                                Tag = new AudioDataNode(info, offset, path)
                            };
                            newNodes.Add(node);
                        }
                    }
                }

                if (newNodes.Count > 0)
                {
                    parentNode.Nodes.AddRange(newNodes.ToArray());
                }
            }
            finally
            {
                // Do not release the main 'sound' handle if registration was successful.
                // Its ownership is transferred to the FmodManager's cache and will be released upon application disposal
                // to ensure the handle remains valid for playback.
                if (!registrationSuccess)
                {
                    Utilities.SafeRelease(ref sound);
                }
                // 'subSound' is a borrowed child of 'sound', so it is never released - only its wrapper is cleared.
                Utilities.SafeClearHandle(ref subSound);
            }
        }

        #region Internal Structs for Legacy Parsing

        /// <summary>
        /// Represents the binary header structure for FSB version 4 files.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FSB4Header
        {
            /// <summary>
            /// The 4-byte file signature (e.g., "FSB4").
            /// </summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
            public byte[] Signature;

            /// <summary>
            /// The number of samples contained in the file.
            /// </summary>
            public int NumSamples;

            /// <summary>
            /// The size of the sample headers block in bytes.
            /// </summary>
            public int SHdrSize;

            /// <summary>
            /// The size of the data block in bytes.
            /// </summary>
            public int DataSize;

            /// <summary>
            /// The version identifier.
            /// </summary>
            public uint Version;

            /// <summary>
            /// The mode flags defining the format characteristics.
            /// </summary>
            public uint Mode;

            /// <summary>
            /// Hash/GUID skipped in legacy parsing.
            /// </summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 24)]
            public byte[] _reserved;
        }

        /// <summary>
        /// Represents the binary header structure for FSB version 3 files.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FSB3Header
        {
            /// <summary>
            /// The 4-byte file signature (e.g., "FSB3").
            /// </summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
            public byte[] Signature;

            /// <summary>
            /// The number of samples contained in the file.
            /// </summary>
            public int NumSamples;

            /// <summary>
            /// The size of the sample headers block in bytes.
            /// </summary>
            public int SHdrSize;

            /// <summary>
            /// The size of the data block in bytes.
            /// </summary>
            public int DataSize;

            /// <summary>
            /// The version identifier.
            /// </summary>
            public uint Version;

            /// <summary>
            /// The mode flags defining the format characteristics.
            /// </summary>
            public uint Mode;
        }

        /// <summary>
        /// Represents the header information for a single sample in legacy FSB formats.
        /// </summary>
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct LegacySampleHeader
        {
            /// <summary>
            /// The size of this header structure in bytes (varies by version).
            /// </summary>
            public ushort Size;

            /// <summary>
            /// The name of the sample.
            /// </summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = FsbSpecs.NameFieldLength)]
            public byte[] Name;

            /// <summary>
            /// The length of the audio data in samples (PCM).
            /// </summary>
            public uint LengthSamples;

            /// <summary>
            /// The compressed size of the audio data in bytes.
            /// </summary>
            public uint LengthCompressedBytes;

            /// <summary>
            /// The loop start point in samples.
            /// </summary>
            public uint LoopStart;

            /// <summary>
            /// The loop end point in samples.
            /// </summary>
            public uint LoopEnd;

            /// <summary>
            /// The mode flags specific to this sample.
            /// </summary>
            public uint Mode;

            /// <summary>
            /// The default playback frequency (sample rate).
            /// </summary>
            public int DefFreq;

            /// <summary>
            /// The default volume level.
            /// </summary>
            public ushort DefVol;

            /// <summary>
            /// The default pan position.
            /// </summary>
            public ushort DefPan;

            /// <summary>
            /// The default priority.
            /// </summary>
            public ushort DefPri;

            /// <summary>
            /// The number of audio channels.
            /// </summary>
            public ushort NumChannels;
        }

        #endregion

        /// <summary>
        /// Parses a legacy FSB (version 3 or 4) container by reading its binary structure using Marshaling.
        /// </summary>
        /// <param name="path">The path to the source file.</param>
        /// <param name="offset">The starting offset of the FSB data.</param>
        /// <param name="parentNode">The parent node for the sub-sounds.</param>
        /// <param name="version">The FSB version character ('3' or '4').</param>
        /// <param name="progressReporter">A delegate for reporting progress.</param>
        /// <returns><c>true</c> if parsing was successful; otherwise, <c>false</c>.</returns>
        private bool ParseLegacyFsb(string path, uint offset, TreeNode parentNode, char version, Action<string, int> progressReporter)
        {
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (BinaryReader br = new BinaryReader(fs))
                {
                    fs.Seek(offset, SeekOrigin.Begin);

                    int numSamples = 0;
                    int shdrSize = 0;
                    long sampleHeaderStart = 0;
                    long dataStartOffset = 0;
                    uint globalMode = 0;

                    // Step 1: Read the main FSB header based on the version.
                    // The structures differ slightly between FSB3 and FSB4, requiring separate marshaling logic.
                    if (version == FSB_VERSION_4)
                    {
                        var header = Utilities.ReadStruct<FSB4Header>(br);
                        numSamples = header.NumSamples;
                        shdrSize = header.SHdrSize;
                        globalMode = header.Mode;
                        sampleHeaderStart = fs.Position;
                        dataStartOffset = offset + FsbSpecs.HeaderSize_FSB4 + shdrSize;
                    }
                    else if (version == FSB_VERSION_3)
                    {
                        var header = Utilities.ReadStruct<FSB3Header>(br);
                        numSamples = header.NumSamples;
                        shdrSize = header.SHdrSize;
                        globalMode = header.Mode;
                        sampleHeaderStart = fs.Position;
                        dataStartOffset = offset + FsbSpecs.HeaderSize_FSB3 + shdrSize;
                    }
                    else
                    {
                        return false;
                    }

                    long currentDataPointer = dataStartOffset;

                    // The FSOUND_FSB_SOURCE_BASICHEADERS flag switches every sample after the first to the
                    // 8-byte compact header (no size field, name, mode, rate, channels or loop). Sample 0
                    // always keeps the full header; its playback attributes are inherited by the compact
                    // entries, which store no name of their own.
                    bool hasBasicHeaders = (globalMode & FsbSpecs.FlagBasicHeaders) != 0;

                    uint inheritedMode = 0;
                    int inheritedFrequency = DEFAULT_FREQUENCY;
                    ushort inheritedChannels = 1;
                    uint inheritedLoopStart = 0;
                    uint inheritedLoopEnd = 0;

                    // Step 2: Iterate through all sample headers.
                    // Legacy formats store all headers contiguously before the audio data block.
                    for (int i = 0; i < numSamples; i++)
                    {
                        fs.Seek(sampleHeaderStart, SeekOrigin.Begin);

                        uint lengthSamples;
                        uint lengthCompressedBytes;
                        string name;
                        uint mode;
                        int frequency;
                        ushort channels;
                        uint loopStart;
                        uint loopEnd;
                        long nextHeaderOffset;

                        if (hasBasicHeaders && i > 0)
                        {
                            // Compact header: only the two length fields are stored on disk.
                            lengthSamples = br.ReadUInt32();
                            lengthCompressedBytes = br.ReadUInt32();

                            name = null;
                            mode = inheritedMode;
                            frequency = inheritedFrequency;
                            channels = inheritedChannels;
                            loopStart = inheritedLoopStart;
                            loopEnd = inheritedLoopEnd;
                            nextHeaderOffset = sampleHeaderStart + FsbSpecs.CompactSampleHeaderSize;
                        }
                        else
                        {
                            // Full header, prefixed with a uint16 size field that is the entry stride.
                            var sampleHeader = Utilities.ReadStruct<LegacySampleHeader>(br);

                            lengthSamples = sampleHeader.LengthSamples;
                            lengthCompressedBytes = sampleHeader.LengthCompressedBytes;
                            name = Encoding.ASCII.GetString(sampleHeader.Name).TrimEnd('\0');
                            mode = sampleHeader.Mode;
                            frequency = sampleHeader.DefFreq > 0 ? sampleHeader.DefFreq : DEFAULT_FREQUENCY;
                            channels = sampleHeader.NumChannels > 0 ? sampleHeader.NumChannels : (ushort)1;
                            loopStart = sampleHeader.LoopStart;
                            loopEnd = sampleHeader.LoopEnd;
                            nextHeaderOffset = sampleHeaderStart + sampleHeader.Size;

                            // Cache this full header for the compact entries that follow, which carry no
                            // playback attributes of their own.
                            inheritedMode = mode;
                            inheritedFrequency = frequency;
                            inheritedChannels = channels;
                            inheritedLoopStart = loopStart;
                            inheritedLoopEnd = loopEnd;
                        }

                        // Construct the AudioInfo object from the raw header data.
                        var info = new AudioInfo
                        {
                            Name = string.IsNullOrEmpty(name) ? $"Sample_{i}" : name,
                            Index = i,
                            SourcePath = path,
                            FileOffset = offset,
                            DataOffset = (uint)(currentDataPointer - offset),
                            DataLength = lengthCompressedBytes,
                            Channels = channels,
                            LengthPcm = lengthSamples,
                            Bits = 16,
                            Frequency = frequency,
                            Type = SOUND_TYPE.RAW,
                            Format = SOUND_FORMAT.NONE,
                            Mode = (MODE)mode,
                            LoopStart = loopStart,
                            LoopEnd = loopEnd > lengthSamples ? lengthSamples : loopEnd
                        };

                        // Decode flag bits to determine audio properties.
                        if ((mode & (uint)FsbModeFlags.Bits8) != 0)
                        {
                            info.Bits = 8;
                        }
                        if ((mode & (uint)FsbModeFlags.Mono) != 0)
                        {
                            info.Channels = 1;
                        }
                        if ((mode & (uint)FsbModeFlags.Stereo) != 0)
                        {
                            info.Channels = 2;
                        }

                        // Convert loop points from samples to milliseconds for consistency.
                        if (info.Frequency > 0)
                        {
                            info.LoopStart = (uint)(info.LoopStart * 1000.0 / info.Frequency);
                            info.LoopEnd = (uint)(info.LoopEnd * 1000.0 / info.Frequency);
                        }
                        else
                        {
                            info.LoopStart = 0;
                            info.LoopEnd = 0;
                        }

                        // Determine the specific audio format (e.g., MPEG, ADPCM, XMA).
                        if ((mode & (uint)FsbModeFlags.Mpeg) != 0)
                        {
                            info.Type = SOUND_TYPE.MPEG;
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else if ((mode & (uint)FsbModeFlags.ImaAdpcm) != 0)
                        {
                            info.Type = SOUND_TYPE.RAW;
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else if ((mode & (uint)FsbModeFlags.Xma) != 0)
                        {
                            info.Type = SOUND_TYPE.XMA;
                        }
                        else if ((mode & (uint)FsbModeFlags.Vag) != 0)
                        {
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else
                        {
                            if (info.Bits == 8)
                            {
                                info.Format = SOUND_FORMAT.PCM8;
                            }
                            else
                            {
                                info.Format = SOUND_FORMAT.PCM16;
                            }
                        }

                        var node = new TreeNode(info.Name, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                        {
                            Tag = new AudioDataNode(info, offset, path)
                        };
                        parentNode.Nodes.Add(node);

                        // Advance pointers for the next iteration.
                        // The compressed sample data is contiguous: the data pointer simply follows the
                        // accumulated compressed sizes, with no per-sample alignment padding.
                        sampleHeaderStart = nextHeaderOffset;
                        currentDataPointer += lengthCompressedBytes;
                    }
                }

                progressReporter($"Manually parsed FSB{version}.", 100);
                return true;
            }
            catch (Exception)
            {
                // Silently fail on manual parse errors; the caller will handle the boolean result.
                return false;
            }
        }

        #endregion

        #region 6. FMOD Studio Logic Analysis

        /// <summary>
        /// Analyzes a loaded bank to extract high-level FMOD Studio information such as events and buses.
        /// </summary>
        /// <param name="path">The path to the bank file.</param>
        /// <param name="root">The root <see cref="TreeNode"/> representing the bank, to which event nodes will be added.</param>
        private void AnalyzeBankLogic(string path, TreeNode root)
        {
            if (_isClosing || !_studioSystem.isValid())
            {
                return;
            }

            // Every Studio call is serialized on the shared SyncLock with the Core calls made by
            // playback, the analyzer and the parallel analysis workers. The windows below are kept as
            // short as possible: only the Studio calls sit inside them, while node building and the
            // string work that follows stay outside. Nothing under the lock performs file I/O.
            Bank bank;
            RESULT res;
            lock (_fmodLock)
            {
                res = _studioSystem.loadBankFile(path, LOAD_BANK_FLAGS.NORMAL, out bank);
            }

            // Handle cases where the bank is already loaded in memory (e.g., as a strings bank).
            if (res == RESULT.ERR_EVENT_ALREADY_LOADED)
            {
                lock (_fmodLock)
                {
                    _studioSystem.getBankList(out Bank[] loaded);
                    foreach (var b in loaded)
                    {
                        b.getPath(out string p);
                        if (Path.GetFileName(p) == Path.GetFileName(path))
                        {
                            bank = b;
                            res = RESULT.OK;
                            break;
                        }
                    }
                }
            }

            if (res == RESULT.OK)
            {
                if (root.Tag is BankNode nd)
                {
                    nd.FmodObject = bank;
                }

                int evtCount;
                lock (_fmodLock)
                {
                    bank.getEventCount(out evtCount);
                }

                // Populate event nodes if events are present.
                if (evtCount > 0)
                {
                    var evtGroup = new TreeNode($"Events ({evtCount})", FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder);
                    root.Nodes.Insert(0, evtGroup);

                    EventDescription[] events;
                    lock (_fmodLock)
                    {
                        bank.getEventList(out events);
                    }

                    foreach (var evt in events)
                    {
                        string p;
                        GUID id;

                        // Only the event metadata read is guarded; the naming and node creation below are
                        // pure managed work and are left outside the lock window.
                        lock (_fmodLock)
                        {
                            evt.getPath(out p);
                            evt.getID(out id);
                        }

                        // Use the full path if available; otherwise fall back to the GUID string.
                        string name = string.IsNullOrEmpty(p) ? Utilities.GuidToString(id) : p.Substring(p.LastIndexOf('/') + 1);

                        var node = new TreeNode(name, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Event, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Event)
                        {
                            Tag = new EventNode(evt)
                        };
                        evtGroup.Nodes.Add(node);
                    }
                }
            }
        }

        #endregion

        #region 7. Helpers

        /// <summary>
        /// Retrieves the internal name of an FSB container by briefly opening it to read metadata.
        /// </summary>
        /// <param name="path">The path to the file containing the FSB data.</param>
        /// <param name="offset">The offset of the FSB data within the file.</param>
        /// <returns>The internal name of the FSB container, or null if it cannot be determined or is empty.</returns>
        private string GetFsbInternalName(string path, uint offset)
        {
            string name = null;
            Sound sound = new Sound();
            try
            {
                // The guarded window covers only the transient open, its metadata probes and the release
                // of the handle; nothing else runs under SyncLock. Every FMOD call on a handle must be
                // serialized, so the release is kept inside the same window that created the handle
                // instead of running in the finally (where it could race with another thread's FMOD call).
                lock (_fmodLock)
                {
                    var exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };

                    // Attempt to open the stream just long enough to read the header metadata.
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getNumSubSounds(out int numSubSounds);
                        sound.getLength(out uint length, TIMEUNIT.MS);

                        // A valid container should have sub-sounds and a non-zero length.
                        if (numSubSounds > 0 && length > 0)
                        {
                            sound.getName(out name, MAX_NAME_BUFFER);
                        }
                    }

                    Utilities.SafeRelease(ref sound);
                }
            }
            finally
            {
                // Safety net for the case where the locked block threw before its own release ran.
                // The sound handle is temporary and must be released immediately.
                Utilities.SafeRelease(ref sound);
            }
            return name;
        }

        #endregion
    }
}