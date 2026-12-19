/**
 * @file FSB_BANK_Extractor_Rebuilder_CS_GUI.Analysis.cs
 * @brief Partial of the main form: File Analysis.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>FSB_BANK_Extractor_Rebuilder_CS_GUI</c> class (the main window).
 * It holds the file analysis members: loading and discovery of .bank/.fsb inputs, population of the
 * hierarchy and search views, and the wiring of the keyword search controls.
 * The code is a verbatim move from the former single-file FSB_BANK_Extractor_Rebuilder_CS_GUI.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: x64, x86 Multi-Target
 *  - Key Dependencies: FMOD Core/Studio API
 *  - Last Update: 2026-12-04
 */

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using FMOD;
using FMOD.Studio;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI
    {
        #region 5. File Analysis (Core Logic)

        #region Open File & Folder Handlers
        /// <summary>
        /// Handles the Click event of the openFileToolStripMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private async void openFileToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!CanTouchUi)
            {
                return;
            }

            try
            {
                using (OpenFileDialog ofd = new OpenFileDialog { Filter = FileConstants.FilterFmodFiles, Multiselect = true })
                {
                    if (ofd.ShowDialog(this) == DialogResult.OK && CanTouchUi)
                    {
                        await LoadContextAsync(ofd.FileNames);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"An unexpected error occurred:\n{ex.Message}", UiConstants.MsgCriticalError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
        }

        /// <summary>
        /// Handles the Click event of the openFolderToolStripMenuItem control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private async void openFolderToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (!CanTouchUi)
            {
                return;
            }

            try
            {
                string selectedPath = FolderPicker.ShowDialog(this.Handle, "Open Folder");
                if (!string.IsNullOrEmpty(selectedPath) && CanTouchUi)
                {
                    await LoadContextAsync(new string[] { selectedPath });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"An unexpected error occurred:\n{ex.Message}", UiConstants.MsgCriticalError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
        }

        #endregion
        #region Drag & Drop Input Filtering
        /// <summary>
        /// Handles the DragEnter event of the main Form control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="DragEventArgs"/> instance containing the event data.</param>
        private void MainForm_DragEnter(object sender, DragEventArgs e)
        {
            // Reject the drag while the application is busy so a drop cannot start a second load.
            if (_currentState != ApplicationState.Idle)
            {
                e.Effect = DragDropEffects.None;
                return;
            }

            // Show a "copy" cursor effect if the dragged data is a file drop.
            e.Effect = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        }

        /// <summary>
        /// Handles the DragDrop event of the main Form control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="DragEventArgs"/> instance containing the event data.</param>
        private async void MainForm_DragDropAsync(object sender, DragEventArgs e)
        {
            // Re-entrancy guard: ignore a drop that arrives while any operation is already running.
            if (_currentState != ApplicationState.Idle)
            {
                return;
            }

            try
            {
                // Retrieve the list of dropped files and start the loading process.
                string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
                if (files != null && files.Length > 0)
                {
                    // Loading clears the current tree before it discovers anything, so a drop that contains no
                    // supported container would destroy the results already on screen for nothing. Unsupported
                    // items are dropped here and the load is skipped entirely when none remain.
                    string[] supported = SelectSupportedInputs(files);
                    if (supported.Length == 0)
                    {
                        lblStatus.Text = UiConstants.StatusNoCompatibleFiles;
                        return;
                    }

                    await LoadContextAsync(supported);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"An unexpected error occurred:\n{ex.Message}", UiConstants.MsgCriticalError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                RestoreUiAfterError();
            }
        }

        /// <summary>
        /// Filters a drop down to the paths that can actually produce assets: every directory, plus files whose
        /// extension is one the loader scans for.
        /// </summary>
        /// <param name="paths">The dropped paths. Must not be <c>null</c>.</param>
        /// <returns>The paths worth passing to the loader; empty when none qualify.</returns>
        private static string[] SelectSupportedInputs(string[] paths)
        {
            var supported = new List<string>(paths.Length);
            foreach (string path in paths)
            {
                if (string.IsNullOrEmpty(path))
                {
                    continue;
                }

                if (Directory.Exists(path))
                {
                    // A directory is always worth scanning: the loader walks it for the supported extensions.
                    supported.Add(path);
                    continue;
                }

                string extension = Path.GetExtension(path);
                if (string.Equals(extension, ".bank", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(extension, ".fsb", StringComparison.OrdinalIgnoreCase))
                {
                    supported.Add(path);
                }
            }

            return supported.ToArray();
        }

        #endregion
        #region Load State & Progress
        /// <summary>Cancellation source of the load in progress, cancelled when the window closes.</summary>
        private CancellationTokenSource _loadCancellation;

        /// <summary>Load in progress, awaited by the close path before the FMOD systems are released.</summary>
        private Task _loadTask;

        /// <summary>
        /// Counter bumped once by every load and compared after the asset await. A load is entered only through the
        /// state gate of TryBeginOperation(Loading), and that state is restored to Idle in this method's finally,
        /// so a newer load cannot start while this one is in flight: the comparison is defensive only and never
        /// observes a newer generation today.
        /// </summary>
        private int _loadGeneration;

        /// <summary>
        /// Moves the status-bar progress bar forward to the given percentage.
        /// </summary>
        /// <param name="percentage">The completion percentage to show. A negative value means "no percentage".</param>
        /// <remarks>
        /// Long operations report from parallel workers, so a report can arrive out of order; the bar only ever moves
        /// forward inside one operation, and the value is clamped to the bar's own range.
        /// </remarks>
        private void ReportProgress(int percentage)
        {
            if (percentage < 0)
            {
                return;
            }

            int safeValue = Math.Min(percentage, progressBar.Maximum);
            if (safeValue > progressBar.Value)
            {
                progressBar.Value = safeValue;
            }
        }

        #endregion
        #region Async Load Orchestration
        /// <summary>
        /// Asynchronously loads and analyzes a list of input files or directories.
        /// </summary>
        /// <remarks>
        /// Processing steps:
        ///  1) Reset playback and clear UI data.
        ///  2) Unload previous FMOD banks.
        ///  3) Perform asynchronous asset loading via AssetLoader.
        ///  4) Populate the TreeView with results.
        ///  5) Handle any errors that occurred during the process.
        /// A run that is cancelled before the splice begins never splices its nodes into the TreeView: cancellation
        /// and the generation snapshot taken before the await are checked after it. The generation comparison cannot
        /// currently catch a superseded run, because TryBeginOperation keeps the state at Loading until this
        /// method's finally, so no second load can start while this one is awaiting. A cancel that arrives once the
        /// splice has started is allowed to finish; a close still aborts it through CanTouchUi.
        /// </remarks>
        /// <param name="inputPaths">An enumeration of file or directory paths to load.</param>
        private async Task LoadContextAsync(IEnumerable<string> inputPaths)
        {
            // _loadTask must cover the whole method, including the tree splice and the finally that restores the UI.
            // Tracking only the AssetLoader task let the close drain finish before that continuation, which then
            // touched resources CleanupResources had already released.
            var completion = new TaskCompletionSource<bool>();
            _loadTask = completion.Task;
            try
            {
                await LoadContextCoreAsync(inputPaths);
            }
            finally
            {
                completion.TrySetResult(true);
            }
        }

        #endregion
        #region Load Core Pipeline & Tree Splice
        private async Task LoadContextCoreAsync(IEnumerable<string> inputPaths)
        {
            // The single gate for every load path (file, folder, drop): a second click that arrived behind a modal
            // picker, or a close that already started, must not clear the tree or touch the FMOD system.
            if (!TryBeginOperation(ApplicationState.Loading))
            {
                return;
            }

            // Step 1: Stop any current playback and reset the UI.
            // This ensures a clean state before loading new data.
            _fmodManager.Stop();
            lblTime.Text = UiConstants.LblFormatTimeZero;

            // Clearing the tree below does not raise AfterSelect, so the previous selection would otherwise keep a
            // reference to a node of the unloaded bank and Play would reopen that old sound.
            _currentSelection = null;
            UpdateDetailsView();

            // Clear the search box as well: a left-over query keeps the empty result list in front of the tree, so a
            // freshly loaded bank looked like it had failed to load. ClearSearch also drops the debounce the assignment
            // just started, so the queued tick cannot overwrite the status line written further below.
            txtSearch.Text = string.Empty;
            _searchController.ClearSearch();

            // The indexed data source is dropped too: the tree is cleared below and only re-indexed when the load
            // succeeds, so the previous bank must not stay searchable while it is no longer displayed.
            _searchController.ClearDataSource();

            lblStatus.Text = UiConstants.StatusInitializing;

            // Clear existing data from the UI controls. The tree is cleared in chunks: destroying a large
            // previous result set node by node on the UI thread is the same WinForms cost that makes a reload
            // freeze for seconds, so the clear yields to the message loop like the load splice does.
            await ClearLoadedTreeAsync();
            listViewDetails.Items.Clear();
            _originalNodes.Clear();

            // Step 2: Unload all previously loaded banks to ensure a clean slate for FMOD system.
            if (_fmodManager.StudioSystem.isValid())
            {
                // Serialize with every other FMOD call through the shared sync lock.
                lock (_fmodManager.SyncLock)
                {
                    _fmodManager.StudioSystem.unloadAll();
                }
            }

            var failedFiles = new ConcurrentBag<(string FilePath, Exception ex)>();
            List<TreeNode> loadedNodes = new List<TreeNode>();
            bool cancelled = false;
            bool cancellableJobStarted = false;

            try
            {
                var assetLoader = new AssetLoader(_fmodManager);

                // Kept in a field so the window can cancel the load before the FMOD systems are released; without
                // this the workers kept calling into a disposed system while shutting down.
                _loadCancellation?.Dispose();
                _loadCancellation = new CancellationTokenSource();
                var cts = _loadCancellation;

                // The load is routed through the shared cancel button as well, so a huge folder can be escaped without
                // killing the process. The button stays available for the whole load (click and ESC both end here),
                // and its token is registered onto the load's own source rather than used directly, so the close path
                // keeps cancelling through the single field it already knows.
                CancellationToken jobToken = BeginCancellableJob(true);
                cancellableJobStarted = true;
                using (jobToken.Register(() =>
                {
                    try
                    {
                        cts.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                        // The load finished between the click and this call; nothing is left to cancel.
                    }
                }))
                {
                    // Set up a progress handler to receive updates from the background task.
                    var progressHandler = new Progress<ProgressReport>(report =>
                    {
                        if (this.IsDisposed || !this.IsHandleCreated || _isClosing)
                        {
                            return;
                        }
                        if (_currentState != ApplicationState.Loading)
                        {
                            return;
                        }

                        // After the click, workers still in flight keep reporting; letting them write would wipe the
                        // "[CANCELLED] Stopping..." line that CancelCurrentJob just set.
                        if (!cts.IsCancellationRequested)
                        {
                            lblStatus.Text = report.Status;
                        }

                        if (report.Percentage >= 0)
                        {
                            // AssetLoader reports its own 0-100 progress; the tree splice that follows owns the rest
                            // of the bar. Without the split the bar sat at 98 for the whole insertion.
                            int analysisShare = progressBar.Maximum * ControlConstants.LoadAnalysisProgressPercent / 100;
                            ReportProgress(report.Percentage * analysisShare / 100);
                        }
                    });

                    int generation = ++_loadGeneration;

                    // Step 3: Asynchronously load all assets.
                    // This delegates the heavy lifting of file parsing to the AssetLoader service.
                    var loadTask = assetLoader.LoadAssetsAsync(inputPaths, progressHandler, cts.Token);
                    var result = await loadTask;

                    // AssetLoader aborts at a parallel-worker boundary, so a cancelled run still returns - with a node
                    // list that is only a subset of the input. That subset is not shown and the bar does not claim a
                    // completion that did not happen. The generation comparison is defensive: the load state gate
                    // keeps a second load out, so it always matches the value taken above.
                    if (cts.IsCancellationRequested || generation != _loadGeneration)
                    {
                        cancelled = true;
                        return;
                    }

                    loadedNodes = result.Nodes;
                    foreach (var failure in result.FailedFiles)
                    {
                        failedFiles.Add(failure);
                    }

                    // Step 4: Populate the TreeView with the loaded nodes.
                    //
                    // WinForms inserts every node of an AddRange call on the UI thread. A bank with tens of thousands
                    // of sub-sounds therefore froze the window for the whole insertion - seconds of UI-thread time,
                    // longer while the CPU is busy - which Windows turns into "Not Responding" once the block passes
                    // roughly five seconds. The children are moved into the tree in bounded batches with a yield
                    // between them, so the message loop keeps running and the window stays usable while the tree fills.
                    //
                    // The splice is the commit point of the load: a cancel that arrives here cannot un-splice a
                    // partially built tree, so it is allowed to finish. A close still aborts, because CanTouchUi
                    // turns false as soon as _isClosing is set.
                    if (!CanTouchUi)
                    {
                        return;
                    }

                    // Detach every descendant from its parent before anything is attached. The loader builds the whole
                    // hierarchy off-screen, so this walk is managed-only and cheap. It must cover every level: adding
                    // a node that still carries its own children inserts the entire subtree in one native call, which
                    // is exactly the freeze this method avoids (the loaded shape is file root -> FSB container ->
                    // tens of thousands of sample nodes, so detaching only the root's direct children changed nothing).
                    var pendingChildren = new Queue<KeyValuePair<TreeNode, TreeNode[]>>();
                    var detachStack = new Stack<TreeNode>();
                    foreach (TreeNode root in loadedNodes)
                    {
                        detachStack.Push(root);
                    }

                    int nodesToInsert = 0;
                    while (detachStack.Count > 0)
                    {
                        TreeNode node = detachStack.Pop();
                        if (node.Nodes.Count == 0)
                        {
                            continue;
                        }

                        TreeNode[] children = new TreeNode[node.Nodes.Count];
                        for (int i = 0; i < children.Length; i++)
                        {
                            children[i] = node.Nodes[i];
                        }
                        node.Nodes.Clear();
                        pendingChildren.Enqueue(new KeyValuePair<TreeNode, TreeNode[]>(node, children));
                        nodesToInsert += children.Length;

                        // A parent is queued before its children are pushed, so the FIFO walk below always adds a
                        // node to the tree before that node is used as a parent.
                        foreach (TreeNode child in children)
                        {
                            detachStack.Push(child);
                        }
                    }

                    int nodesInserted = 0;

                    treeViewInfo.BeginUpdate();
                    try
                    {
                        // The roots are empty now, so this is a handful of native items even for many files.
                        treeViewInfo.Nodes.AddRange(loadedNodes.ToArray());

                        var progressSlice = Stopwatch.StartNew();

                        while (pendingChildren.Count > 0)
                        {
                            if (!CanTouchUi)
                            {
                                break;
                            }

                            KeyValuePair<TreeNode, TreeNode[]> entry = pendingChildren.Dequeue();
                            TreeNode parent = entry.Key;
                            TreeNode[] children = entry.Value;

                            int offset = 0;
                            while (offset < children.Length)
                            {
                                if (!CanTouchUi)
                                {
                                    break;
                                }

                                int count = Math.Min(ControlConstants.LoadInsertChunkSize, children.Length - offset);
                                TreeNode[] batch = new TreeNode[count];
                                Array.Copy(children, offset, batch, 0, count);
                                parent.Nodes.AddRange(batch);
                                offset += count;
                                nodesInserted += count;

                                if (progressSlice.ElapsedMilliseconds >= ControlConstants.LoadProgressSliceMs)
                                {
                                    if (!cts.IsCancellationRequested)
                                    {
                                        lblStatus.Text = string.Format(
                                            UiConstants.StatusInsertingNodesFormat, nodesInserted, nodesToInsert);
                                    }

                                    if (nodesToInsert > 0)
                                    {
                                        // The analysis filled the first share of the bar; the splice owns the rest.
                                        int maximum = progressBar.Maximum;
                                        int analysisShare = maximum * ControlConstants.LoadAnalysisProgressPercent / 100;
                                        int completed = analysisShare
                                            + (int)((long)nodesInserted * (maximum - analysisShare) / nodesToInsert);
                                        ReportProgress(completed);
                                    }

                                    // A timer-backed delay rather than Task.Yield: with Yield the UI thread
                                    // ran the whole loop without answering the window's sent messages, so the
                                    // window stayed unresponsive despite the await. The delay lets the counter
                                    // repaint with the real count after each short work slice.
                                    await Task.Delay(1);
                                    progressSlice.Restart();
                                }
                            }
                        }

                        if (CanTouchUi)
                        {
                            foreach (TreeNode n in treeViewInfo.Nodes)
                            {
                                _originalNodes.Add(n);
                            }
                            _searchController.SetDataSource(_originalNodes);

                            // Ensure the progress bar reflects completion safely.
                            progressBar.Value = progressBar.Maximum;
                        }
                    }
                    finally
                    {
                        if (!treeViewInfo.IsDisposed)
                        {
                            treeViewInfo.EndUpdate();
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // A cancel is the outcome the user asked for, not a failure: filing it under failedFiles raised the
                // "N errors occurred during the file loading process" dialog for a deliberate action.
                cancelled = true;
            }
            catch (Exception ex)
            {
                if (!_isClosing)
                {
                    // Only record the failure here: the finally block already reports the session result, and showing
                    // this one as well produced two modal dialogs for a single cause.
                    failedFiles.Add(("<General Operation>", ex));
                }
            }
            finally
            {
                // The Cancel button is only meaningful while the load runs, so it is hidden on every exit path.
                if (cancellableJobStarted)
                {
                    EndCancellableJob();
                }

                if (!_isClosing)
                {
                    // Step 5: If any errors occurred, log them and notify the user.
                    if (!cancelled && !failedFiles.IsEmpty)
                    {
                        string logFileName = await LogOperationErrorAsync("File Loading", failedFiles);
                        if (CanTouchUi)
                        {
                            // A null path means the report could not be stored in any folder; the message must not
                            // claim that it was.
                            string logLine = string.IsNullOrEmpty(logFileName)
                                ? "The detailed report could not be saved to a log file."
                                : $"All errors have been recorded in the following log file:\n{logFileName}";

                            MessageBox.Show(
                                this,
                                $"{failedFiles.Count} errors occurred during the file loading process.\n\n" + logLine,
                                "File Load Error",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Warning
                            );
                        }
                    }

                    // A cancelled load whose cancel arrived after the splice began still finishes that splice, so
                    // this cleanup must not run for it; the empty-tree check below covers only a load that never
                    // spliced. The success path has already re-indexed the new tree above, and a superseding load
                    // owns the tree it populated itself.
                    if ((cancelled || !failedFiles.IsEmpty) && treeViewInfo.Nodes.Count == 0)
                    {
                        _searchController.ClearDataSource();
                    }

                    // Reset the application state to Idle.
                    SetApplicationState(ApplicationState.Idle);
                    lblStatus.Text = cancelled
                        ? UiConstants.StatusLoadCancelled
                        : $"[READY] {loadedNodes.Count} files loaded. ({failedFiles.Count} failures)";
                }
            }
        }

        #endregion
        #region Chunked Tree Clearing
        /// <summary>
        /// Removes every node from the tree without blocking the message loop for the whole deletion.
        /// </summary>
        /// <remarks>
        /// WinForms deletes the nodes of a cleared tree one by one on the UI thread; with a large bank a single
        /// Nodes.Clear() froze the window for seconds on a reload. The nodes are therefore removed post-order - a
        /// node is removed only after its children are gone, so no removal carries a subtree - and the walk yields
        /// to the message loop between batches. Closing the window stops the walk; the close path disposes the tree
        /// and the nodes that are still attached to it.
        /// </remarks>
        private async Task ClearLoadedTreeAsync()
        {
            var stack = new Stack<TreeNode>();
            foreach (TreeNode root in treeViewInfo.Nodes)
            {
                stack.Push(root);
            }

            if (stack.Count == 0 || !CanTouchUi)
            {
                return;
            }

            lblStatus.Text = UiConstants.StatusClearingResults;

            int removedSinceYield = 0;

            treeViewInfo.BeginUpdate();
            try
            {
                while (stack.Count > 0)
                {
                    if (!CanTouchUi)
                    {
                        break;
                    }

                    TreeNode node = stack.Peek();
                    if (node.Nodes.Count > 0)
                    {
                        TreeNode child = node.Nodes[node.Nodes.Count - 1];
                        if (child.Nodes.Count > 0)
                        {
                            // Descend first: removing a node that still owns children would delete its whole
                            // subtree in one native call.
                            stack.Push(child);
                            continue;
                        }

                        node.Nodes.RemoveAt(node.Nodes.Count - 1);
                    }
                    else
                    {
                        stack.Pop();
                        if (node.Parent != null)
                        {
                            node.Parent.Nodes.Remove(node);
                        }
                        else
                        {
                            treeViewInfo.Nodes.Remove(node);
                        }
                    }

                    removedSinceYield++;
                    if (removedSinceYield >= ControlConstants.TreeClearBatchSize)
                    {
                        removedSinceYield = 0;
                        await Task.Delay(1);
                    }
                }
            }
            finally
            {
                if (!treeViewInfo.IsDisposed)
                {
                    treeViewInfo.EndUpdate();
                }
            }
        }

        #endregion
        #region Strings Bank Manual Load
        /// <summary>
        /// Allows the user to manually select and load a strings.bank file to resolve display names.
        /// </summary>
        private void LoadStringsBankManually()
        {
            if (!CanTouchUi)
            {
                return;
            }

            using (OpenFileDialog ofd = new OpenFileDialog
            {
                Filter = FileConstants.FilterStringsBank,
                Title = "Select Strings Bank (e.g. Master.strings.bank)"
            })
            {
                if (ofd.ShowDialog(this) == DialogResult.OK && CanTouchUi)
                {
                    try
                    {
                        if (_fmodManager.StudioSystem.isValid())
                        {
                            // Load the bank file into the FMOD Studio system under SyncLock to prevent data races.
                            RESULT res;
                            lock (_fmodManager.SyncLock)
                            {
                                res = _fmodManager.StudioSystem.loadBankFile(ofd.FileName, LOAD_BANK_FLAGS.NORMAL, out Bank sb);
                            }

                            if (res == RESULT.OK || res == RESULT.ERR_EVENT_ALREADY_LOADED)
                            {
                                // Refresh the names of all nodes in the TreeView.
                                treeViewInfo.BeginUpdate();
                                try
                                {
                                    RefreshNodeNamesRecursive(treeViewInfo.Nodes);
                                }
                                finally
                                {
                                    treeViewInfo.EndUpdate();
                                }

                                // The search index caches the texts and paths it was built from, so it is rebuilt here
                                // or a query would keep reporting the pre-refresh names.
                                _searchController.SetDataSource(_originalNodes);
                                MessageBox.Show("Strings Bank loaded.\n\nNode names have been refreshed.", UiConstants.MsgSuccess, MessageBoxButtons.OK, MessageBoxIcon.Information);
                            }
                            else
                            {
                                Utilities.CheckFmodResult(res);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Failed to load strings bank:\n{ex.Message}", UiConstants.MsgError, MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        #endregion
        #region Node Name Refresh
        /// <summary>
        /// Recursively traverses the TreeView and updates node names based on loaded FMOD data.
        /// </summary>
        /// <param name="nodes">The collection of nodes to refresh.</param>
        private void RefreshNodeNamesRecursive(TreeNodeCollection nodes)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.Tag is NodeData data)
                {
                    string newName = null;

                    // Attempt to get the path/name from the FMOD object.
                    if (data is EventNode eventNode && eventNode.EventObject.isValid())
                    {
                        string p;
                        lock (_fmodManager.SyncLock)
                        {
                            eventNode.EventObject.getPath(out p);
                        }

                        if (!string.IsNullOrEmpty(p))
                        {
                            newName = p.Substring(p.LastIndexOf('/') + 1);
                        }
                    }
                    else if (data is BankNode bankNode && bankNode.BankObject.isValid())
                    {
                        string p;
                        lock (_fmodManager.SyncLock)
                        {
                            bankNode.BankObject.getPath(out p);
                        }

                        if (!string.IsNullOrEmpty(p))
                        {
                            newName = Path.GetFileName(p);
                        }
                    }
                    else if (data is BusNode busNode && busNode.BusObject.isValid())
                    {
                        string p;
                        lock (_fmodManager.SyncLock)
                        {
                            busNode.BusObject.getPath(out p);
                        }

                        if (!string.IsNullOrEmpty(p))
                        {
                            newName = p.Substring(p.LastIndexOf('/') + 1);
                        }
                    }

                    // Update the node's text if a new name was found.
                    if (!string.IsNullOrEmpty(newName) && newName != node.Text)
                    {
                        node.Text = newName;
                    }
                }

                // Recurse through child nodes.
                if (node.Nodes.Count > 0)
                {
                    RefreshNodeNamesRecursive(node.Nodes);
                }
            }
        }

        #endregion
        #endregion

    }
}