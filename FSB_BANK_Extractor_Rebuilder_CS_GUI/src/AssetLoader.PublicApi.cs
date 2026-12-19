/**
 * @file AssetLoader.PublicApi.cs
 * @brief Partial of the asset loader: public API surface.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>AssetLoader</c> class (the FMOD .bank/.fsb discovery and
 * analysis engine). It holds the public entry point <c>LoadAssetsAsync</c>, which unloads
 * stale banks, discovers files, pre-loads strings banks, runs the parallel analysis loop
 * and finalizes the logical tree.
 * The code is a verbatim move from the former single-file AssetLoader.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: x64, x86 Multi-Target
 *  - Key Dependencies: FMOD Studio API
 *  - Last Update: 2026-12-03
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD.Studio; // Studio API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class AssetLoader
    {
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
            // Dispose the registration with the method: a callback that fires after this load returned used to flip
            // the next loader instance's flag (the registration outlived the request).
            using CancellationTokenRegistration registration = token.Register(() => _isClosing = true);
            // The legacy sample walk checks this token between samples; the loader instance lives for one load, so
            // this is set once and never leaks into a later load.
            LoadToken = token;

            // A new load starts with no keyword: the dialog for this file set decides which one applies.
            Utilities.ResetEncryptedSession();

            // If the user dropped a game folder, its tree is the fallback key-search scope for every container below
            // it. A single-file load keeps the container's own folder as the scope.
            var inputList = inputPaths as IList<string> ?? inputPaths.ToList();
            Utilities.SetEncryptionSearchRoot(inputList);

            // Report the external tool layout once per load. Those tools are optional now: legacy CELT is decoded
            // in-process, and the external decoder is only a fallback for payloads that decoder does not recognise.
            if (!_externalToolsReported)
            {
                _externalToolsReported = true;
                progress?.Report(new ProgressReport(Utilities.DescribeExternalTools(), -1));
            }

            // Step 1: Unload all previously loaded banks to ensure a clean state.
            // This prevents ID collisions and ensures we aren't referencing stale data.
            // Both statements below touch FMOD state that a live playback session may still reference, so they are
            // serialized on the shared SyncLock like every other FMOD call: unloadAll() cannot interleave with the
            // Studio calls of playback and analysis, and ClearCache() retires any cached entry a session or the
            // analyzer's reader still pins instead of releasing its handle.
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
            var (allContentFiles, allStringsBanks) = await DiscoverFilesAsync(inputList, failedFiles);
            int totalFilesToScan = allContentFiles.Count;

            if (totalFilesToScan == 0)
            {
                progress?.Report(new ProgressReport("[INFO] No compatible .bank or .fsb files were found.", 100));
                return (new List<TreeNode>(), failedFiles);
            }

            // Step 2b: The file list is complete now, so every encrypted container is collected and its keyword
            // asked for in one dialog before the parallel analysis starts. Checking a keyword decrypts containers,
            // so it runs off the UI thread and leaves the window responsive. The load token is passed along: a
            // cancelled load must not keep probing files or searching for keywords in the background.
            await Task.Run(() => Utilities.ResolveEncryptedContainers(allContentFiles, token));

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
            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = MaxParallelFiles, CancellationToken = token };
            int analyzedFiles = 0;

            // Step 4: Run the main analysis loop on a background thread using parallel processing.
            // Parallel.ForEach is used to maximize CPU usage during parsing, though disk I/O may still be a bottleneck.
            await Task.Run(() =>
            {
                try
                {
                    Parallel.ForEach(allContentFiles, parallelOptions, (filePath) =>
                    {
                        token.ThrowIfCancellationRequested();

                        string fileName = Path.GetFileName(filePath);

                        // A per-sample warning can be emitted up to LegacyMaxSampleCount times for one container, and
                        // only the last line is ever visible. The first few are forwarded so the cause is visible, and
                        // the rest are counted and summarised once: forwarding every one would flood the UI queue for
                        // minutes and allocate a string per warning.
                        const int MaxForwardedDiagnosticsPerFile = 8;
                        int forwardedDiagnostics = 0;

                        // With several files in flight, a per-file status line only flickers between them and would
                        // report the order the file was started, not finished. Diagnostics are different: they are the
                        // only trace a warning, a skipped chunk or a clamped window leaves, so a bounded number of them
                        // is forwarded (marked with the file they belong to) while the plain status lines are not.
                        Action<string, int> singleFileProgress = (subStatus, subProgress) =>
                        {
                            if (totalFilesToScan > 1)
                            {
                                bool isDiagnostic = subStatus != null
                                    && (subStatus.StartsWith("[WARNING]", StringComparison.Ordinal)
                                        || subStatus.StartsWith("[ERROR]", StringComparison.Ordinal)
                                        || subStatus.StartsWith("[INFO]", StringComparison.Ordinal)
                                        || subStatus.StartsWith("[DECRYPT]", StringComparison.Ordinal));
                                if (!isDiagnostic)
                                {
                                    return;
                                }

                                if (forwardedDiagnostics >= MaxForwardedDiagnosticsPerFile)
                                {
                                    forwardedDiagnostics++;
                                    if (forwardedDiagnostics == MaxForwardedDiagnosticsPerFile + 1)
                                    {
                                        progress?.Report(new ProgressReport(
                                            $"{fileName} | [WARNING] further diagnostics for this file are suppressed; {subStatus}",
                                            -1));
                                    }
                                    return;
                                }

                                forwardedDiagnostics++;
                                progress?.Report(new ProgressReport($"{fileName} | {subStatus}", -1));
                                return;
                            }

                            progress?.Report(new ProgressReport($"[ANALYZING] {fileName} | {subStatus}", -1));
                        };

                        int loadedNodeCount = -1;
                        try
                        {
                            singleFileProgress("Initializing analysis...", 0);

                            TreeNode rootNode = new TreeNode(fileName, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.File, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.File);

                            // The extension is compared with OrdinalIgnoreCase: ToLower() is culture-sensitive,
                            // so under a Turkish locale a capital 'I' lower-cases to the dotless 'ı'.
                            string ext = Path.GetExtension(filePath);

                            if (ext.Equals(FilePatterns.BankExtension, StringComparison.OrdinalIgnoreCase))
                            {
                                AnalyzeBankFile(filePath, rootNode, singleFileProgress);
                            }
                            else if (ext.Equals(FilePatterns.FsbExtension, StringComparison.OrdinalIgnoreCase))
                            {
                                AnalyzeFsbFile(filePath, rootNode, singleFileProgress);
                            }

                            singleFileProgress("Analysis complete.", 100);
                            resultNodes.Add(rootNode);
                            loadedNodeCount = CountAudioNodes(rootNode);
                        }
                        catch (Exception ex)
                        {
                            failedFiles.Add((filePath, ex));
                        }
                        finally
                        {
                            // One step of the bar per file, taken when that file is completely finished, which keeps
                            // the bar rising steadily no matter how the parallel workers interleave. The line names
                            // the file that just finished and whether it succeeded.
                            int finished = Interlocked.Increment(ref analyzedFiles);
                            string outcome = loadedNodeCount >= 0
                                ? $"{fileName} done ({loadedNodeCount} sounds)"
                                : $"{fileName} failed";
                            progress?.Report(new ProgressReport(
                                $"[ANALYZING] [{finished}/{totalFilesToScan}] {outcome}",
                                (int)(AppConstants.ProgressWeightInit
                                    + ((double)finished / totalFilesToScan * AppConstants.ProgressWeightAnalysis))));
                        }
                    });
                }
                catch (OperationCanceledException)
                {
                    _isClosing = true;
                }
            }, token);

            if (_isClosing || token.IsCancellationRequested)
            {
                // A cancelled load never returns the subset it managed to parse: the caller publishes the tree as if
                // the run had succeeded otherwise.
                return (new List<TreeNode>(), failedFiles);
            }

            // Step 5: Perform final logical post-processing and update the UI structure.
            // We sort nodes alphabetically and attach FMOD Studio logical data (events) to Bank nodes.
            progress?.Report(new ProgressReport("[FINALIZING] Building logical structure...", 98));

            // This runs on the thread pool, not the caller's thread: it performs one loadBankFile per bank, which is
            // file I/O, and doing it after the await put it on the UI thread - the window sat at 98% while every bank
            // was parsed, and every FMOD call had to wait behind it.
            var (sortedNodes, sortedFailures) = await Task.Run(() =>
            {
                var ordered = resultNodes.OrderBy(n => n.Text).ToList();

                foreach (TreeNode node in ordered)
                {
                    if (_isClosing)
                    {
                        break;
                    }
                    if (node.Tag is BankNode data)
                    {
                        // One bank whose Studio metadata cannot be read must not discard the analysis of every
                        // other file: the failure is recorded for this bank and the loop continues.
                        try
                        {
                            AnalyzeBankLogic(data.ExtraInfo, node);
                        }
                        catch (Exception ex)
                        {
                            failedFiles.Add((data.ExtraInfo,
                                new InvalidOperationException("Bank metadata analysis failed: " + ex.Message, ex)));
                        }
                    }
                }

                return (ordered, failedFiles);
            }, token).ConfigureAwait(true);

            return (sortedNodes, sortedFailures);
        }

        /// <summary>
        /// Counts the audio entries a file node produced.
        /// </summary>
        /// <param name="node">Node to walk.</param>
        /// <returns>The number of audio entries, not counting the container nodes around them.</returns>
        private static int CountAudioNodes(TreeNode node)
        {
            int count = 0;
            foreach (TreeNode child in node.Nodes)
            {
                if (child.Tag is AudioDataNode)
                {
                    count++;
                }

                count += CountAudioNodes(child);
            }

            return count;
        }

        #endregion
    }
}