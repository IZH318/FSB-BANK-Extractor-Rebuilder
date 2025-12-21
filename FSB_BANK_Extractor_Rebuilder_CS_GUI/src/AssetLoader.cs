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
 *  - Asynchronous Loading: All file I/O and parsing operations are performed on background threads to keep the UI responsive.
 *  - Parallel File Analysis: Processes multiple files concurrently to accelerate the loading of large batches.
 *  - Hybrid Parsing Engine: Combines the FMOD API with a manual legacy parser for maximum compatibility.
 *  - Comprehensive File Discovery: Scans directories recursively and handles both individual files and entire folders.
 *  - Detailed Progress Reporting: Provides granular status updates throughout the discovery and analysis phases.
 *  - Struct Marshaling: Uses defined structures for binary reading to ensure type safety and code readability.
 *
 * @acknowledgements
 * The implementation of the legacy FSB parser (`ParseLegacyFsb`) was heavily guided by the logic of 'fsbext' v0.3.5 by Luigi Auriemma.
 *
 *  - Legacy Parser Reference: Luigi Auriemma (http://aluigi.altervista.org/)
 *    - GitHub Mirror: https://github.com/gdawg/fsbext
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (Studio API minor release, build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: Any CPU (Tested primarily on x64)
 *  - Last Update: 2025-12-18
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
        /// Defines the maximum number of threads to use when analyzing files in parallel.
        /// </summary>
        /// <remarks>
        /// Actual performance may be limited by disk I/O or FMOD API concurrency, not solely CPU cores.
        /// </remarks>
        private static readonly int MAX_PARALLEL_FILES = Environment.ProcessorCount;

        /// <summary>
        /// The FMOD Studio System instance for high-level operations.
        /// </summary>
        private readonly FMOD.Studio.System _studioSystem;

        /// <summary>
        /// The FMOD Core System instance for low-level audio processing.
        /// </summary>
        private readonly FMOD.System _coreSystem;

        /// <summary>
        /// A synchronization lock object to ensure thread-safe access to FMOD API calls.
        /// </summary>
        private readonly object _fmodLock;

        /// <summary>
        /// A volatile flag to signal that the application is closing, used for graceful cancellation.
        /// </summary>
        private volatile bool _isClosing = false;

        #endregion

        #region 2. Initialization

        /// <summary>
        /// Initializes a new instance of the <see cref="AssetLoader"/> class.
        /// </summary>
        /// <param name="studioSystem">The shared FMOD Studio System instance.</param>
        /// <param name="coreSystem">The shared FMOD Core System instance.</param>
        /// <param name="syncLock">The synchronization object for thread-safe FMOD calls.</param>
        public AssetLoader(FMOD.Studio.System studioSystem, FMOD.System coreSystem, object syncLock)
        {
            _studioSystem = studioSystem;
            _coreSystem = coreSystem;
            _fmodLock = syncLock;
        }

        #endregion

        #region 3. Public API

        /// <summary>
        /// Asynchronously loads and analyzes all FMOD assets from the specified input paths.
        /// </summary>
        /// <param name="inputPaths">An enumerable collection of file and/or directory paths to scan.</param>
        /// <param name="progress">An IProgress provider to report status and percentage updates to the UI.</param>
        /// <param name="token">A CancellationToken to signal when the operation should be aborted.</param>
        /// <returns>
        /// A task that represents the asynchronous operation. The task result is a tuple containing:
        /// - A list of root <see cref="TreeNode"/> objects representing the loaded assets.
        /// - A thread-safe bag of tuples, each containing a file path that failed to load and the associated exception.
        /// </returns>
        /// <remarks>
        /// Processing steps:
        ///  1) Unload all previously loaded banks to ensure a clean state.
        ///  2) Discover all relevant .bank and .fsb files from the input paths.
        ///  3) Pre-load all strings banks to resolve event and bus names automatically.
        ///  4) Run the main analysis loop on a background thread using parallel processing.
        ///  5) Perform final logical post-processing and update the UI structure.
        /// </remarks>
        public async Task<(List<TreeNode> Nodes, ConcurrentBag<(string FilePath, Exception ex)> FailedFiles)> LoadAssetsAsync(
            IEnumerable<string> inputPaths,
            IProgress<ProgressReport> progress,
            CancellationToken token)
        {
            var failedFiles = new ConcurrentBag<(string FilePath, Exception ex)>();
            token.Register(() => _isClosing = true);

            // Step 1: Unload all previously loaded banks to ensure a clean state.
            // This prevents ID conflicts and ensures that the application starts with a fresh context.
            if (_studioSystem.isValid())
            {
                _studioSystem.unloadAll();
            }

            progress?.Report(new ProgressReport("[SCANNING] Discovering files in selected paths...", 2));

            // Step 2: Discover all relevant .bank and .fsb files from the input paths.
            // This recursive search gathers all compatible files for processing.
            var (allContentFiles, allStringsBanks) = await DiscoverFilesAsync(inputPaths, failedFiles);
            int totalFilesToScan = allContentFiles.Count;

            // If no compatible files are found, report completion and exit early to avoid unnecessary processing.
            if (totalFilesToScan == 0)
            {
                progress?.Report(new ProgressReport("[INFO] No compatible .bank or .fsb files were found.", 100));
                return (new List<TreeNode>(), failedFiles);
            }

            // Step 3: Pre-load all strings banks to resolve event and bus names automatically.
            // Loading strings banks first is crucial for mapping GUIDs to human-readable names in subsequent steps.
            progress?.Report(new ProgressReport($"[PRE-PROCESSING] Loading {allStringsBanks.Count} strings bank(s)...", 7));
            foreach (string sb in allStringsBanks)
            {
                if (_studioSystem.isValid())
                {
                    _studioSystem.loadBankFile(sb, LOAD_BANK_FLAGS.NORMAL, out _);
                }
            }

            progress?.Report(new ProgressReport("[ANALYZING] Starting parallel file analysis...", 10));

            var resultNodes = new ConcurrentBag<TreeNode>();
            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = MAX_PARALLEL_FILES, CancellationToken = token };
            int processedFilesCount = 0;

            // Step 4: Run the main analysis loop on a background thread using parallel processing.
            // This allows the application to utilize multi-core processors for faster loading.
            await Task.Run(() =>
            {
                try
                {
                    // Process each content file in parallel for maximum performance.
                    Parallel.ForEach(allContentFiles, parallelOptions, (filePath) =>
                    {
                        token.ThrowIfCancellationRequested();

                        // Atomically increment the processed file counter for accurate progress reporting.
                        int currentFileIndex = Interlocked.Increment(ref processedFilesCount);
                        string fileName = Path.GetFileName(filePath);

                        // Define a local progress reporter for this specific file.
                        // This translates sub-task progress into the overall progress percentage displayed on the UI.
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

                            // Create the root node for the current file.
                            TreeNode rootNode = new TreeNode(fileName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.File, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.File);
                            string ext = Path.GetExtension(filePath).ToLower();

                            // Dispatch to the appropriate analyzer based on the file extension.
                            if (ext == ".bank")
                            {
                                AnalyzeBankFile(filePath, rootNode, singleFileProgress);
                            }
                            else if (ext == ".fsb")
                            {
                                AnalyzeFsbFile(filePath, rootNode, singleFileProgress);
                            }

                            singleFileProgress("Analysis complete.", 100);
                            resultNodes.Add(rootNode);
                        }
                        catch (Exception ex)
                        {
                            // If an error occurs during analysis of a single file, log it and continue.
                            // This ensures that one bad file does not crash the entire loading process.
                            failedFiles.Add((filePath, ex));
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    // This exception is expected if the user cancels the operation via the cancellation token.
                    _isClosing = true;
                }
            }, token);

            // If the operation was cancelled by the user, return empty results immediately.
            if (_isClosing)
            {
                return (new List<TreeNode>(), failedFiles);
            }

            // Step 5: Perform final logical post-processing and update the UI structure.
            // Sort the nodes alphabetically for better user navigation.
            var nodesList = resultNodes.OrderBy(n => n.Text).ToList();

            progress?.Report(new ProgressReport("[FINALIZING] Building logical structure...", 98));

            // Post-process loaded banks to link events and other logical structures.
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
        /// Discovers content files (.bank, .fsb) and strings banks from a list of input paths.
        /// </summary>
        /// <param name="inputPaths">A collection of file and directory paths.</param>
        /// <param name="failedFiles">A concurrent bag to store paths that could not be accessed.</param>
        /// <returns>A tuple containing a list of content files and a list of strings banks.</returns>
        private async Task<(List<string> contentFiles, List<string> stringsBanks)> DiscoverFilesAsync(IEnumerable<string> inputPaths, ConcurrentBag<(string FilePath, Exception ex)> failedFiles)
        {
            var allStringsBanks = new List<string>();
            var allContentFiles = new List<string>();

            // This operation involves I/O and can be offloaded to a background thread to avoid blocking.
            await Task.Run(() =>
            {
                foreach (string path in inputPaths)
                {
                    if (_isClosing)
                    {
                        break;
                    }

                    // If the path is a directory, scan it recursively for relevant files.
                    if (Directory.Exists(path))
                    {
                        try
                        {
                            allStringsBanks.AddRange(Directory.GetFiles(path, "*.strings.bank", SearchOption.AllDirectories));
                            allContentFiles.AddRange(Directory.GetFiles(path, "*.bank", SearchOption.AllDirectories));
                            allContentFiles.AddRange(Directory.GetFiles(path, "*.fsb", SearchOption.AllDirectories));
                        }
                        catch (Exception ex)
                        {
                            // Log exceptions that occur from inaccessible directories (e.g., permissions).
                            failedFiles.Add((path, ex));
                        }
                    }
                    // If the path is a file, categorize it based on extension.
                    else if (File.Exists(path))
                    {
                        string name = Path.GetFileName(path).ToLower();
                        if (name.EndsWith(".strings.bank"))
                        {
                            allStringsBanks.Add(path);
                        }
                        else if (name.EndsWith(".bank") || name.EndsWith(".fsb"))
                        {
                            allContentFiles.Add(path);
                        }
                    }
                }
            });

            // Return distinct lists, ensuring content files do not include strings banks.
            return (
                allContentFiles.Where(f => !f.ToLower().EndsWith(".strings.bank")).Distinct().ToList(),
                allStringsBanks.Distinct().ToList()
            );
        }

        /// <summary>
        /// Analyzes a .bank file by scanning for embedded FSB data chunks.
        /// </summary>
        /// <param name="path">The full path to the .bank file.</param>
        /// <param name="root">The parent <see cref="TreeNode"/> for this bank.</param>
        /// <param name="progressReporter">A delegate for reporting progress updates.</param>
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
                // Open the file with a buffer for efficient reading.
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    // Skip files that are too small to contain a valid FSB header.
                    if (fs.Length < FsbSpecs.ScanOverlapSize)
                    {
                        return;
                    }

                    byte[] buffer = new byte[AppConstants.BufferSizeLarge];
                    int bytesRead;

                    while ((bytesRead = fs.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        long bufferStartOffset = fs.Position - bytesRead;
                        int scanLimit = bytesRead - FsbSpecs.SignatureFSB5.Length;

                        // Scan the buffer for the "FSB" signature.
                        for (int i = 0; i < scanLimit; i++)
                        {
                            if (buffer[i] == 'F' && buffer[i + 1] == 'S' && buffer[i + 2] == 'B')
                            {
                                // If the signature is found, perform a more detailed validation.
                                if (IsValidFsbHeader(buffer, i))
                                {
                                    fsbOffsets.Add((uint)(bufferStartOffset + i));
                                }
                            }
                        }

                        // Seek backwards slightly to catch headers that span buffer boundaries.
                        // This prevents missing headers without re-reading the entire buffer.
                        if (fs.Position < fs.Length)
                        {
                            fs.Seek(-FsbSpecs.ScanOverlapSize, SeekOrigin.Current);
                        }
                    }
                }
            }
            // An I/O error might occur if the file is locked or inaccessible. In this case, abort analysis.
            catch (IOException)
            {
                return;
            }

            progressReporter($"[ANALYZING] Found {fsbOffsets.Count} potential FSB chunk(s). Validating...", 30);
            if (fsbOffsets.Count == 0)
            {
                return;
            }

            // Use a HashSet to track FSB names and handle potential duplicates.
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int fsbCounter = 0;

            foreach (var offset in fsbOffsets)
            {
                fsbCounter++;
                int subProgress = 30 + (int)(((float)fsbCounter / fsbOffsets.Count) * 60);
                progressReporter($"[ANALYZING] Validating chunk {fsbCounter}/{fsbOffsets.Count}...", subProgress);

                // Attempt to get the internal name of the FSB chunk.
                string rawName = GetFsbInternalName(path, offset);

                if (rawName != null)
                {
                    // Generate a unique name for the FSB node.
                    string baseName = !string.IsNullOrEmpty(rawName)
                        ? Path.GetFileNameWithoutExtension(rawName)
                        : $"{Path.GetFileNameWithoutExtension(path)}_{offset:X}";

                    string finalName = baseName + ".fsb";
                    int dupeCounter = 1;
                    while (usedNames.Contains(finalName))
                    {
                        finalName = $"{baseName}_{dupeCounter++}.fsb";
                    }
                    usedNames.Add(finalName);

                    // Create the FSB node and parse its contents.
                    TreeNode fsbNode = new TreeNode(finalName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder)
                    {
                        Tag = new FsbFileNode(path, offset)
                    };
                    root.Nodes.Add(fsbNode);

                    ParseFsbFromSource(path, offset, fsbNode, progressReporter);
                }
            }
        }

        /// <summary>
        /// Validates if the data at a given buffer index represents a valid FSB header.
        /// </summary>
        /// <param name="buffer">The byte buffer containing the potential header data.</param>
        /// <param name="index">The starting index of the "FSB" signature in the buffer.</param>
        /// <returns><c>true</c> if the header is valid; otherwise, <c>false</c>.</returns>
        private bool IsValidFsbHeader(byte[] buffer, int index)
        {
            try
            {
                // Ensure there is enough data to read the basic header info.
                if (index + 32 > buffer.Length)
                {
                    return false;
                }

                // Basic signature check to ensure it starts with "FSB".
                if (buffer[index] != 'F' || buffer[index + 1] != 'S' || buffer[index + 2] != 'B')
                {
                    return false;
                }

                byte versionChar = buffer[index + 3];

                // Validate based on the specific structure of each FSB version.
                if (versionChar == '5')
                {
                    int numSamples = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_0x08);
                    if (numSamples <= 0)
                    {
                        return false;
                    }

                    uint sampleHeadersSize = BitConverter.ToUInt32(buffer, index + FsbSpecs.Offset_0x0C);
                    uint dataSize = BitConverter.ToUInt32(buffer, index + FsbSpecs.Offset_0x10);

                    if (sampleHeadersSize == 0 || dataSize == 0)
                    {
                        return false;
                    }

                    return true;
                }
                else if (versionChar >= '2' && versionChar <= '4')
                {
                    int numSamples = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB4_NumSamples);
                    int shdrSize = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB4_SHdrSize);
                    int dataSize = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB4_DataSize);

                    if (numSamples <= 0 || shdrSize <= 0 || dataSize <= 0)
                    {
                        return false;
                    }

                    if (shdrSize % numSamples != 0)
                    {
                        return false;
                    }

                    int singleHeaderSize = shdrSize / numSamples;
                    if (singleHeaderSize < FsbSpecs.MinSampleHeaderSize || singleHeaderSize > FsbSpecs.MaxSampleHeaderSize)
                    {
                        return false;
                    }

                    return true;
                }
                else if (versionChar == '1')
                {
                    int numSamples = BitConverter.ToInt32(buffer, index + FsbSpecs.Offset_FSB3_NumSamples);
                    if (numSamples <= 0)
                    {
                        return false;
                    }

                    return true;
                }

                return false;
            }
            // Catch any potential exceptions during byte manipulation (e.g., index out of bounds)
            // and return false to indicate an invalid header.
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Analyzes a standalone .fsb file.
        /// </summary>
        /// <param name="path">The full path to the .fsb file.</param>
        /// <param name="root">The parent <see cref="TreeNode"/> for this FSB.</param>
        /// <param name="progressReporter">A delegate for reporting progress updates.</param>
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
        /// Determines the FSB version and dispatches to the appropriate parser.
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

            // Read the version character from the FSB header.
            char version = Utilities.GetFsbVersion(path, offset);
            if (version == '\0')
            {
                progressReporter($"[ERROR] Could not determine FSB version at offset 0x{offset:X}", 100);
                return;
            }

            // This logic dispatches to the correct parser based on the FSB version.
            // FSB5 is handled by the modern FMOD API, which is robust and accurate.
            // Legacy formats (FSB3, FSB4) are handled by a custom binary parser for compatibility.
            // Other unsupported versions will attempt to be parsed by the FMOD API as a fallback.
            switch (version)
            {
                case '5':
                    // Use the official FMOD API for FSB5, the standard for modern games.
                    ParseFsbViaFmod(path, offset, parentNode, progressReporter);
                    break;

                case '3':
                case '4':
                    // Use the custom legacy parser for older formats not fully supported by the modern API.
                    bool success = ParseLegacyFsb(path, offset, parentNode, version, progressReporter);
                    if (!success)
                    {
                        progressReporter($"[ERROR] Failed to manually parse FSB version '{version}'.", 100);
                    }
                    break;

                default:
                    // For unknown or very old versions, attempt to use the FMOD API as a last resort.
                    progressReporter($"[WARNING] Unsupported FSB version '{version}'. Attempting to parse with FMOD API...", 50);
                    ParseFsbViaFmod(path, offset, parentNode, progressReporter);
                    break;
            }
        }

        /// <summary>
        /// Parses an FSB container using the FMOD Core API.
        /// </summary>
        /// <param name="path">The path to the source file.</param>
        /// <param name="offset">The starting offset of the FSB data.</param>
        /// <param name="parentNode">The parent node for the sub-sounds.</param>
        /// <param name="progressReporter">A delegate for reporting progress.</param>
        private void ParseFsbViaFmod(string path, uint offset, TreeNode parentNode, Action<string, int> progressReporter)
        {
            Sound sound = new Sound();
            Sound subSound = new Sound();

            try
            {
                List<TreeNode> newNodes = new List<TreeNode>();

                // All FMOD API calls must be synchronized.
                lock (_fmodLock)
                {
                    var exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM | MODE.IGNORETAGS, ref exinfo, out sound) == RESULT.OK)
                    {
                        sound.getNumSubSounds(out int numSub);
                        if (numSub > 0)
                        {
                            // If the sound contains multiple sub-sounds, iterate through them.
                            for (int i = 0; i < numSub; i++)
                            {
                                if (_isClosing)
                                {
                                    break;
                                }

                                int subSoundProgress = (int)((float)(i + 1) / numSub * 100);
                                progressReporter($"Processing sub-sound {i + 1}/{numSub}", subSoundProgress);

                                sound.getSubSound(i, out subSound);
                                AudioInfo info = Utilities.GetAudioInfo(subSound, i, path, offset);

                                // Create a node for each sub-sound.
                                string displayName = string.IsNullOrEmpty(info.Name) ? $"Sub_{i}" : info.Name;
                                TreeNode node = new TreeNode(displayName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                                {
                                    Tag = new AudioDataNode(info, offset, path)
                                };
                                newNodes.Add(node);
                                Utilities.SafeRelease(ref subSound);
                            }
                        }
                        else
                        {
                            // If it's a single sound, process it directly.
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
                }

                // Add all newly created nodes to the parent node at once to improve UI performance.
                if (newNodes.Count > 0)
                {
                    parentNode.Nodes.AddRange(newNodes.ToArray());
                }
            }
            finally
            {
                // Ensure the main sound handle is always released.
                Utilities.SafeRelease(ref sound);
            }
        }

        #region Internal Structs for Legacy Parsing

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FSB4Header
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
            public byte[] Signature;
            public int NumSamples;
            public int SHdrSize;
            public int DataSize;
            public uint Version;
            public uint Mode;

            /// <summary>
            /// Hash/GUID skipped in legacy parsing.
            /// </summary>
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 24)]
            public byte[] _reserved;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct FSB3Header
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 4)]
            public byte[] Signature;
            public int NumSamples;
            public int SHdrSize;
            public int DataSize;
            public uint Version;
            public uint Mode;
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        private struct LegacySampleHeader
        {
            public ushort Size;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = FsbSpecs.NameFieldLength)]
            public byte[] Name;
            public uint LengthSamples;
            public uint LengthCompressedBytes;
            public uint LoopStart;
            public uint LoopEnd;
            public uint Mode;
            public int DefFreq;
            public ushort DefVol;
            public ushort DefPan;
            public ushort DefPri;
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

                    // Read the main FSB header based on version using Struct Marshaling.
                    if (version == '4')
                    {
                        var header = Utilities.ReadStruct<FSB4Header>(br);
                        numSamples = header.NumSamples;
                        shdrSize = header.SHdrSize;
                        globalMode = header.Mode;

                        sampleHeaderStart = fs.Position;
                        dataStartOffset = offset + FsbSpecs.HeaderSize_FSB4 + shdrSize;
                    }
                    else if (version == '3')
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

                    // Iterate through each sample header to extract metadata.
                    for (int i = 0; i < numSamples; i++)
                    {
                        fs.Seek(sampleHeaderStart, SeekOrigin.Begin);

                        // Use Struct Marshaling to read sample header.
                        var sampleHeader = Utilities.ReadStruct<LegacySampleHeader>(br);
                        int nextHeaderOffset = (int)fs.Position - Marshal.SizeOf(typeof(LegacySampleHeader)) + sampleHeader.Size;

                        string name = Encoding.ASCII.GetString(sampleHeader.Name).TrimEnd('\0');

                        // Populate the AudioInfo struct with the extracted metadata.
                        var info = new AudioInfo
                        {
                            Name = string.IsNullOrEmpty(name) ? $"Sample_{i}" : name,
                            Index = i,
                            SourcePath = path,
                            FileOffset = offset,
                            DataOffset = (uint)(currentDataPointer - offset),
                            DataLength = sampleHeader.LengthCompressedBytes,
                            Channels = sampleHeader.NumChannels > 0 ? sampleHeader.NumChannels : 1,
                            LengthPcm = sampleHeader.LengthSamples,
                            Bits = 16,
                            Frequency = sampleHeader.DefFreq > 0 ? sampleHeader.DefFreq : 44100,
                            Type = SOUND_TYPE.RAW,
                            Format = SOUND_FORMAT.NONE,
                            Mode = (MODE)sampleHeader.Mode,
                            LoopStart = sampleHeader.LoopStart,
                            LoopEnd = sampleHeader.LoopEnd > sampleHeader.LengthSamples ? sampleHeader.LengthSamples : sampleHeader.LoopEnd
                        };

                        // Determine format details from the mode flags.
                        if ((sampleHeader.Mode & (uint)FsbModeFlags.Bits8) != 0)
                        {
                            info.Bits = 8;
                        }

                        if ((sampleHeader.Mode & (uint)FsbModeFlags.Mono) != 0)
                        {
                            info.Channels = 1;
                        }

                        if ((sampleHeader.Mode & (uint)FsbModeFlags.Stereo) != 0)
                        {
                            info.Channels = 2;
                        }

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

                        // This mapping is based on fsbext logic for legacy formats.
                        if ((sampleHeader.Mode & (uint)FsbModeFlags.MpegPadded) != 0 || (sampleHeader.Mode & (uint)FsbModeFlags.Mpeg) != 0)
                        {
                            info.Type = SOUND_TYPE.MPEG;
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else if ((sampleHeader.Mode & (uint)FsbModeFlags.ImaAdpcm) != 0)
                        {
                            info.Type = SOUND_TYPE.RAW;
                            info.Format = SOUND_FORMAT.BITSTREAM;
                        }
                        else if ((sampleHeader.Mode & (uint)FsbModeFlags.Xma) != 0)
                        {
                            info.Type = SOUND_TYPE.XMA;
                        }
                        else if ((sampleHeader.Mode & (uint)FsbModeFlags.Vag) != 0)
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

                        // Create a node for the parsed sound.
                        var node = new TreeNode(info.Name, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Audio)
                        {
                            Tag = new AudioDataNode(info, offset, path)
                        };
                        parentNode.Nodes.Add(node);

                        // Advance pointers for the next iteration.
                        sampleHeaderStart = nextHeaderOffset;
                        currentDataPointer += sampleHeader.LengthCompressedBytes;

                        // Account for data alignment in FSB4 and certain FSB3 modes.
                        if (version == '4' || (globalMode & (uint)FsbModeFlags.Stereo) != 0)
                        {
                            if ((currentDataPointer % FsbSpecs.LegacyAlignment) != 0)
                            {
                                currentDataPointer += FsbSpecs.LegacyAlignment - (currentDataPointer % FsbSpecs.LegacyAlignment);
                            }
                        }
                    }
                }
                progressReporter($"Manually parsed FSB{version}.", 100);
                return true;
            }
            // Catch any exception during binary reading, indicating a corrupt or unexpected format.
            catch (Exception)
            {
                return false;
            }
        }

        #endregion

        #region 6. FMOD Studio Logic Analysis

        /// <summary>
        /// Analyzes a loaded bank to extract high-level FMOD Studio information like events.
        /// </summary>
        /// <param name="path">The path to the bank file.</param>
        /// <param name="root">The root node representing the bank.</param>
        private void AnalyzeBankLogic(string path, TreeNode root)
        {
            if (_isClosing || !_studioSystem.isValid())
            {
                return;
            }

            // Load the bank file into the FMOD Studio system.
            RESULT res = _studioSystem.loadBankFile(path, LOAD_BANK_FLAGS.NORMAL, out Bank bank);

            // If the bank is already loaded, retrieve its handle.
            if (res == RESULT.ERR_EVENT_ALREADY_LOADED)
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

            if (res == RESULT.OK)
            {
                // Store the FMOD Bank object in the node's tag.
                if (root.Tag is BankNode nd)
                {
                    nd.FmodObject = bank;
                }

                // Retrieve and add all event descriptions from the bank.
                bank.getEventCount(out int evtCount);
                if (evtCount > 0)
                {
                    var evtGroup = new TreeNode($"Events ({evtCount})", FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder);
                    root.Nodes.Insert(0, evtGroup);

                    bank.getEventList(out EventDescription[] events);
                    foreach (var evt in events)
                    {
                        evt.getPath(out string p);
                        evt.getID(out GUID id);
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
        /// Retrieves the internal name of an FSB container, if available.
        /// </summary>
        /// <param name="path">The path to the file containing the FSB.</param>
        /// <param name="offset">The offset of the FSB data within the file.</param>
        /// <returns>The internal name of the FSB, or null if it cannot be determined.</returns>
        private string GetFsbInternalName(string path, uint offset)
        {
            string name = null;
            Sound sound = new Sound();
            try
            {
                // Synchronize access to the FMOD Core API.
                lock (_fmodLock)
                {
                    var exinfo = new CREATESOUNDEXINFO { cbsize = Marshal.SizeOf(typeof(CREATESOUNDEXINFO)), fileoffset = offset };
                    if (_coreSystem.createSound(path, MODE.OPENONLY | MODE.CREATESTREAM, ref exinfo, out sound) == RESULT.OK)
                    {
                        // The internal name is typically stored in the main sound object.
                        // It's only considered valid if the FSB contains sub-sounds and has a valid length.
                        sound.getNumSubSounds(out int numSubSounds);
                        sound.getLength(out uint length, TIMEUNIT.MS);
                        if (numSubSounds > 0 && length > 0)
                        {
                            sound.getName(out name, 256);
                        }
                    }
                }
            }
            finally
            {
                // Ensure the sound handle is always released.
                Utilities.SafeRelease(ref sound);
            }
            return name;
        }

        #endregion
    }
}