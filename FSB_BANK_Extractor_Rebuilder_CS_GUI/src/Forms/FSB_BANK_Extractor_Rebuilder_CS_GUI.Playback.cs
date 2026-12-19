/**
 * @file FSB_BANK_Extractor_Rebuilder_CS_GUI.Playback.cs
 * @brief Partial of the main form: Playback, Selection & Details.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>FSB_BANK_Extractor_Rebuilder_CS_GUI</c> class (the main window).
 * It holds the playback members, the selection and details logic, and the details view / property
 * members that feed the details panel.
 * The code is a verbatim move from the former single-file FSB_BANK_Extractor_Rebuilder_CS_GUI.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: x64, x86 Multi-Target
 *  - Key Dependencies: FMOD Core API
 *  - Last Update: 2026-12-03
 */

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using FMOD;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI
    {
        #region 6. Playback Logic

        #region Playback Status & Transport
        /// <summary>
        /// Updates the playback status, including the time label and seek bar position.
        /// </summary>
        private void UpdatePlaybackStatus()
        {
            var (isPlaying, currentPos, totalLength) = _fmodManager.GetPlaybackStatus();
            btnPlay.Text = isPlaying ? UiConstants.BtnTextPause : UiConstants.BtnTextPlay;

            if (totalLength > 0)
            {
                lblTime.Text = string.Format(UiConstants.LblFormatTime, TimeSpan.FromMilliseconds(currentPos), TimeSpan.FromMilliseconds(totalLength));

                // Update the seek bar only if the user is not actively dragging it.
                if (!_isDraggingSeek)
                {
                    int newVal = (int)((float)currentPos / totalLength * ControlConstants.SeekBarMax);
                    trackSeek.Value = Math.Min(Math.Max(0, newVal), ControlConstants.SeekBarMax);
                }
            }
        }

        /// <summary>
        /// Handles the Click event of the btnPlay control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void btnPlay_Click(object sender, EventArgs e)
        {
            TogglePause();
        }

        /// <summary>
        /// Handles the Click event of the btnStop control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void btnStop_Click(object sender, EventArgs e)
        {
            _fmodManager.Stop();

            // Stop tears down the active session, so GetPlaybackStatus already reports a neutral
            // (false, 0, 0) status; the seek bar and time label are reset here to clear the previous display.
            var (isPlaying, currentPos, totalLength) = _fmodManager.GetPlaybackStatus();
            btnPlay.Text = UiConstants.BtnTextPlay;
            trackSeek.Value = trackSeek.Minimum;
            lblTime.Text = totalLength > 0
                ? string.Format(
                    UiConstants.LblFormatTime,
                    TimeSpan.FromMilliseconds(0),
                    TimeSpan.FromMilliseconds(totalLength))
                : UiConstants.LblFormatTimeZero;
        }

        /// <summary>
        /// Toggles the pause state of the current playback or starts playback if stopped.
        /// </summary>
        private void TogglePause()
        {
            // If FMOD manager reports that toggling pause did nothing (i.e., not playing), start new playback.
            if (!_fmodManager.TogglePause())
            {
                PlaySelection();
            }
        }

        #endregion
        #region Playback Start
        /// <summary>
        /// Asynchronously starts playback for the currently selected item.
        /// </summary>
        private async void PlaySelection()
        {
            // Keep the item this attempt was started for. The selection can change while the await below runs,
            // and the continuation must describe the sound that actually started, not whatever is selected by then.
            NodeData selection = _currentSelection;
            if (selection == null || _isClosing)
            {
                return;
            }

            float targetVolume = trackVol.Value / 100.0f;
            bool isLooping = chkLoop.Checked;

            lblStatus.Text = UiConstants.StatusPlaybackLoading;

            try
            {
                // Capture the identity of the selected audio item (null for events) so the analyzer can
                // attach its vectorscope reader to the same container and sub-sound.
                AudioInfo? playbackInfo = (selection as AudioDataNode)?.CachedAudio;

                // Define a callback to attach the audio analyzer when playback starts.
                Action<FMOD.System, FMOD.Channel, FMOD.Sound> onPlaybackStart = (core, channel, sound) =>
                {
                    if (_audioAnalyzer != null && !_audioAnalyzer.IsDisposed)
                    {
                        // Invoke on the UI thread to prevent cross-thread exceptions. The callback can run while the
                        // window is closing, so the guard every Progress<ProgressReport> handler uses applies here
                        // too, and BeginInvoke itself is wrapped: it throws once the handle is gone, and that would
                        // escape the async void that started the playback.
                        try
                        {
                            if (this.IsDisposed || !this.IsHandleCreated || _isClosing)
                            {
                                return;
                            }

                            this.BeginInvoke(new Action(() =>
                            {
                                if (_audioAnalyzer != null && !_audioAnalyzer.IsDisposed && !_isClosing)
                                {
                                    // Fall back to the identity-less form when the item identity is unavailable (e.g., events).
                                    if (playbackInfo != null)
                                    {
                                        _audioAnalyzer.AttachToAudio(
                                            core,
                                            channel,
                                            sound,
                                            playbackInfo.Value.SourcePath,
                                            playbackInfo.Value.FileOffset,
                                            playbackInfo.Value.Index,
                                            _fmodManager.SyncLock,
                                            _fmodManager.CreateSoundLivenessCheck(sound, channel)
                                        );
                                    }
                                    else
                                    {
                                        // Still pass the shared lock and the liveness check: without them the static
                                        // waveform worker would have no way to tell that the session was torn down.
                                        _audioAnalyzer.AttachToAudio(
                                            core,
                                            channel,
                                            sound,
                                            null,
                                            0,
                                            -1,
                                            _fmodManager.SyncLock,
                                            _fmodManager.CreateSoundLivenessCheck(sound, channel)
                                        );
                                    }
                                }
                            }));
                        }
                        catch (InvalidOperationException)
                        {
                            // The window handle disappeared between the guard above and the call; nothing is left to
                            // attach the analyzer to, so the playback itself is unaffected.
                        }
                    }
                };

                // Start playback via the FMOD manager. The result distinguishes a started sound from a selection
                // that has nothing to play and from an engine failure, so the status line no longer claims a
                // sound is playing after a failed load or open.
                PlaybackAttemptResult playback = await _fmodManager.PlaySelectionAsync(
                    selection, targetVolume, isLooping, onPlaybackStart);

                // A close that landed during the await may already have disposed the form.
                if (_isClosing || IsDisposed || !IsHandleCreated)
                {
                    return;
                }

                // A late continuation must not overwrite the status line of a load/extract/rebuild that started
                // while this attempt was preparing.
                if (_currentState != ApplicationState.Idle)
                {
                    return;
                }

                if (playback.Outcome == PlaybackAttemptOutcome.Failed)
                {
                    lblStatus.Text = $"[ERROR] Playback failed: {playback.Error}";
                    return;
                }

                if (playback.Outcome == PlaybackAttemptOutcome.NothingToPlay)
                {
                    // An audio item that produced no session is a decode/open failure; every other selection
                    // (container, bus, invalid Studio event) simply has nothing the engine can start.
                    lblStatus.Text = selection is AudioDataNode
                        ? "[ERROR] Playback failed: the audio could not be decoded."
                        : UiConstants.StatusNoPlayableAudio;
                    return;
                }

                // Playback started for the captured selection. Name that item, not the one selected by now.
                if (selection is AudioDataNode adn)
                {
                    lblStatus.Text = $"[PLAYBACK] Now Playing: {adn.CachedAudio.Name}";
                }
                else if (selection is EventNode)
                {
                    lblStatus.Text = "[PLAYBACK] Playing FMOD Event";
                }
            }
            catch (Exception ex)
            {
                if (_isClosing || IsDisposed || !IsHandleCreated)
                {
                    return;
                }

                lblStatus.Text = $"[ERROR] Playback failed: {ex.Message}";
            }
        }

        #endregion
        #region Volume, Seek & Loop Controls
        /// <summary>
        /// Handles the Scroll event of the trackVol control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void trackVol_Scroll(object sender, EventArgs e)
        {
            lblVol.Text = string.Format(UiConstants.LblFormatVolume, trackVol.Value);
            float vol = trackVol.Value / 100.0f;
            _fmodManager.SetVolume(vol);
        }

        /// <summary>
        /// Handles the MouseDown event of the trackSeek control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseEventArgs"/> instance containing the event data.</param>
        private void trackSeek_MouseDown(object sender, MouseEventArgs e)
        {
            _isDraggingSeek = true;
        }

        /// <summary>
        /// Handles the MouseUp event of the trackSeek control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseEventArgs"/> instance containing the event data.</param>
        private void trackSeek_MouseUp(object sender, MouseEventArgs e)
        {
            uint totalLength = _fmodManager.GetPlaybackStatus().TotalLength;
            if (totalLength > 0)
            {
                // Calculate and set the new playback position.
                uint newPos = (uint)((float)trackSeek.Value / ControlConstants.SeekBarMax * totalLength);
                _fmodManager.SetPosition(newPos);
            }
            _isDraggingSeek = false;
        }

        /// <summary>
        /// Clears the seek-drag flag when the control loses the mouse capture.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        /// <remarks>
        /// MouseUp is not guaranteed: a modal dialog or a focus change during a drag swallows it, and the flag then
        /// stayed set forever, which froze the position slider because every tick assumed a drag was in progress.
        /// </remarks>
        private void trackSeek_MouseCaptureChanged(object sender, EventArgs e)
        {
            if (!trackSeek.Capture && _isDraggingSeek)
            {
                _isDraggingSeek = false;
            }
        }

        /// <summary>
        /// Handles the CheckedChanged event of the chkLoop control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void chkLoop_CheckedChanged(object sender, EventArgs e)
        {
            _fmodManager.SetLooping(chkLoop.Checked);
        }

        #endregion
        #endregion

        #region 7. Selection & Details Logic

        #region Tree Events & Context Menu
        /// <summary>
        /// Handles the AfterCheck event of the treeViewInfo control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="TreeViewEventArgs"/> instance containing the event data.</param>
        private void TreeViewInfo_AfterCheck(object sender, TreeViewEventArgs e)
        {
            // Use a flag to prevent recursive event firing.
            if (_isUpdatingChecks)
            {
                return;
            }

            // Use a flag to prevent recursive event firing. It must be cleared even when propagation throws,
            // otherwise every later check stays silently unpropagated.
            _isUpdatingChecks = true;
            treeViewInfo.BeginUpdate();
            try
            {
                CheckAllChildren(e.Node, e.Node.Checked);
            }
            finally
            {
                // The flag is cleared first so a failure in EndUpdate cannot leave every later check suppressed.
                _isUpdatingChecks = false;
                treeViewInfo.EndUpdate();
            }

            // A check made here also applies to the children just propagated, so the search rows have to be re-seeded
            // from their nodes: the panel used to keep showing the previous state and disagreed with what is extracted.
            _searchController?.SyncCheckedFromNodes();
        }

        /// <summary>
        /// Recursively sets the checked state of all child nodes.
        /// </summary>
        /// <param name="node">The parent node.</param>
        /// <param name="isChecked">The checked state to apply.</param>
        private void CheckAllChildren(TreeNode node, bool isChecked)
        {
            foreach (TreeNode child in node.Nodes)
            {
                child.Checked = isChecked;
                CheckAllChildren(child, isChecked);
            }
        }

        /// <summary>
        /// Handles the NodeMouseClick event of the treeViewInfo control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="TreeNodeMouseClickEventArgs"/> instance containing the event data.</param>
        private void treeViewInfo_NodeMouseClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            // Show context menu on right-click.
            if (e.Button == MouseButtons.Right)
            {
                treeViewInfo.SelectedNode = e.Node;
                if (e.Node.Tag is NodeData data)
                {
                    SetupContextMenu(data);
                }
            }
        }

        /// <summary>
        /// Rebuilds the tree context menu for the node that is selected when the menu opens.
        /// </summary>
        private void TreeViewContextMenu_Opening(object sender, CancelEventArgs e)
        {
            if (_isClosing)
            {
                e.Cancel = true;
                return;
            }

            if (treeViewInfo.SelectedNode?.Tag is NodeData data)
            {
                SetupContextMenu(data);
            }
            else
            {
                ResetContextMenuState();
            }
        }

        /// <summary>
        /// Disables every node-specific menu item so a node without <see cref="NodeData"/> cannot reuse the
        /// enablement of the node that was selected before it.
        /// </summary>
        private void ResetContextMenuState()
        {
            extractContextMenuItem.Enabled = false;
            copyGuidContextMenuItem.Enabled = false;
            copyPathContextMenuItem.Enabled = false;

            ToolStripMenuItem managerItem = treeViewContextMenu.Items
                .OfType<ToolStripMenuItem>()
                .FirstOrDefault(item => item.Text == UiConstants.MenuRebuildManager);
            if (managerItem != null)
            {
                managerItem.Enabled = false;
            }
        }

        /// <summary>
        /// Configures the visibility and enabled state of context menu items based on the selected node type.
        /// </summary>
        /// <param name="data">The <see cref="NodeData"/> of the selected node.</param>
        private void SetupContextMenu(NodeData data)
        {
            // Determine the type of the selected node.
            bool isAudio = data is AudioDataNode;
            bool isContainer = data is FsbFileNode || data is BankNode;

            // A GUID only exists when the Studio object behind the node was actually attached. A bank the
            // runtime refused (FSB-only container, incompatible Studio version, load failure) leaves the
            // node with a default handle, and enabling Copy GUID for it produced a menu item that did nothing.
            bool guidAvailable = (data is EventNode eventNode && eventNode.EventObject.isValid())
                || (data is BankNode bankNode && bankNode.BankObject.isValid());

            // Enable/disable menu items based on context.
            extractContextMenuItem.Enabled = isAudio;
            copyGuidContextMenuItem.Enabled = guidAvailable;

            // Only an audio node has a filesystem path to copy; for a container the handler can only produce the
            // TreeView breadcrumb, which reads like a path but is not one.
            copyPathContextMenuItem.Enabled = isAudio;

            // Dynamically add or find the "Rebuild Manager" menu item.
            var managerItem = treeViewContextMenu.Items.OfType<ToolStripMenuItem>().FirstOrDefault(item => item.Text == UiConstants.MenuRebuildManager);
            if (managerItem == null)
            {
                managerItem = new ToolStripMenuItem(UiConstants.MenuRebuildManager);
                managerItem.Click += RebuildManagerContextMenuItem_Click;
                treeViewContextMenu.Items.Insert(4, managerItem);
            }

            managerItem.Visible = true;
            managerItem.Enabled = (isContainer || isAudio);
        }

        /// <summary>
        /// Handles the AfterSelect event of the treeViewInfo control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="TreeViewEventArgs"/> instance containing the event data.</param>
        private void treeViewInfo_AfterSelect(object sender, TreeViewEventArgs e)
        {
            // A queued selection event can still be delivered while shutting down, and a node-less event (raised when
            // the tree is cleared) carries no tag, so both are ignored here.
            if (_isClosing || e.Node == null)
            {
                return;
            }

            // Do NOT call Stop() immediately.
            // The logic inside FmodManager's PlaySelectionAsync handles cleanup, and calling Stop() here
            // can cause race conditions during rapid selection changes.
            _currentSelection = e.Node.Tag as NodeData;
            UpdateDetailsView();
        }

        /// <summary>
        /// Handles the NodeMouseDoubleClick event of the treeViewInfo control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="TreeNodeMouseClickEventArgs"/> instance containing the event data.</param>
        private void treeViewInfo_NodeMouseDoubleClick(object sender, TreeNodeMouseClickEventArgs e)
        {
            PlaySelection();
        }

        #endregion
        #region Search Results Selection Events
        /// <summary>
        /// Handles the SelectedIndexChanged event of the lvSearchResults control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void LvSearchResults_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (lvSearchResults.SelectedItems.Count > 0)
            {
                if (lvSearchResults.SelectedItems[0].Tag is TreeNode node)
                {
                    _currentSelection = node.Tag as NodeData;
                    UpdateDetailsView();
                }
            }
            else
            {
                // The list is emptied whenever the query changes, which raises this event with nothing selected. The
                // previous selection must not survive that: it points at a node the view no longer shows, so the
                // details panel kept stale data and the auto-play debounce could replay it.
                _currentSelection = null;
                UpdateDetailsView();
            }
        }

        /// <summary>
        /// Handles the DoubleClick event of the lvSearchResults control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void LvSearchResults_DoubleClick(object sender, EventArgs e)
        {
            if (lvSearchResults.SelectedItems.Count > 0)
            {
                PlaySelection();
            }
        }

        /// <summary>
        /// Handles the ItemCheck event of the lvSearchResults control.
        /// </summary>
        /// <remarks>
        /// Writes the user's row selection back to the <see cref="TreeNode"/> stored in the item's Tag so the
        /// TreeView remains the single source of truth for the checked state. The write-back is skipped while
        /// <see cref="_isUpdatingSearchChecks"/> is set, i.e. during programmatic row population.
        /// </remarks>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="ItemCheckEventArgs"/> instance containing the event data.</param>
        private void LvSearchResults_ItemCheck(object sender, ItemCheckEventArgs e)
        {
            // Skip programmatic population / bulk updates: the nodes are written explicitly there.
            if (_isUpdatingSearchChecks)
            {
                return;
            }

            // Bounds guard; an index can go stale if the list is rebuilt in the same message loop.
            if (e.Index < 0 || e.Index >= lvSearchResults.Items.Count)
            {
                return;
            }

            // ItemCheck fires BEFORE the ListView applies the new state, so e.NewValue is the
            // authoritative value here (ListViewItem.Checked is still the old one).
            if (lvSearchResults.Items[e.Index].Tag is TreeNode node)
            {
                bool newChecked = e.NewValue == CheckState.Checked;
                if (node.Checked != newChecked)
                {
                    // The clicked row is written first so a leaf row is already correct when the node write below
                    // raises AfterCheck. That handler runs synchronously: it propagates the state to the node's
                    // children and then calls SyncCheckedFromNodes, which still regenerates the whole list (and
                    // resets the selection and the details panel) from inside the ItemCheck event whenever a child
                    // row now differs from its node.
                    _searchController?.SyncCheckedFromNode(node, newChecked);
                    node.Checked = newChecked;
                }
            }
        }

        #endregion
        #region Search Results Context Menu & Clipboard
        /// <summary>
        /// Handles the MouseClick event of the lvSearchResults control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="MouseEventArgs"/> instance containing the event data.</param>
        private void LvSearchResults_MouseClick(object sender, MouseEventArgs e)
        {
            // Show context menu for search results on right-click.
            if (e.Button == MouseButtons.Right)
            {
                // Retrieve the item directly under the mouse cursor to ensure accurate selection.
                ListViewItem targetItem = lvSearchResults.GetItemAt(e.X, e.Y);

                if (targetItem != null)
                {
                    TreeNode targetNode = targetItem.Tag as TreeNode;
                    NodeData data = targetNode?.Tag as NodeData;

                    // Create and configure a dynamic context menu.
                    ContextMenuStrip searchMenu = new ContextMenuStrip();

                    // The menu is not owned by the form, so a new one per right-click would stay alive for the whole
                    // session; it is released as soon as it closes.
                    searchMenu.Closed += (s, args) => searchMenu.Dispose();

                    ToolStripMenuItem selectAllItem = new ToolStripMenuItem(UiConstants.MenuSelectAll);
                    selectAllItem.Click += (s, args) => CheckAllInCurrentView();
                    searchMenu.Items.Add(selectAllItem);
                    searchMenu.Items.Add(new ToolStripSeparator());

                    ToolStripMenuItem openLocItem = new ToolStripMenuItem(UiConstants.CtxMenuOpenFileLocation);
                    openLocItem.Click += (s, args) =>
                    {
                        if (targetNode != null)
                        {
                            // Clear the search query to exit search mode and properly restore the TreeView.
                            txtSearch.Text = string.Empty;

                            // Switch back to the TreeView and select the corresponding node.
                            lvSearchResults.Visible = false;
                            treeViewInfo.Visible = true;
                            treeViewInfo.SelectedNode = targetNode;
                            targetNode.EnsureVisible();
                            treeViewInfo.Focus();
                        }
                    };
                    searchMenu.Items.Add(openLocItem);
                    searchMenu.Items.Add(new ToolStripSeparator());

                    // Configure extraction and rebuild options.
                    ToolStripMenuItem extractItem = new ToolStripMenuItem(UiConstants.CtxMenuExtractItem);
                    if (data is AudioDataNode)
                    {
                        extractItem.Click += (s, args) =>
                        {
                            treeViewInfo.SelectedNode = targetNode;
                            extractContextMenuItem_Click(s, args);
                        };
                    }
                    else
                    {
                        extractItem.Enabled = false;
                    }
                    searchMenu.Items.Add(extractItem);

                    ToolStripMenuItem rebuildItem = new ToolStripMenuItem(UiConstants.CtxMenuRebuildItem);
                    if (data is AudioDataNode)
                    {
                        rebuildItem.Click += (s, args) =>
                        {
                            treeViewInfo.SelectedNode = targetNode;
                            _currentSelection = data;
                            RebuildManagerContextMenuItem_Click(s, args);
                        };
                    }
                    else
                    {
                        rebuildItem.Enabled = false;
                    }
                    searchMenu.Items.Add(rebuildItem);
                    searchMenu.Items.Add(new ToolStripSeparator());

                    // Configure "Copy" options.
                    ToolStripMenuItem copyName = new ToolStripMenuItem(UiConstants.CtxMenuCopyName);
                    copyName.Click += (s, args) => CopyToClipboard(targetNode != null ? targetNode.Text : targetItem.Text);
                    searchMenu.Items.Add(copyName);

                    ToolStripMenuItem copyPath = new ToolStripMenuItem(UiConstants.CtxMenuCopyPath);
                    copyPath.Click += (s, args) => CopyToClipboard(targetNode != null ? targetNode.FullPath : targetItem.SubItems[3].Text);

                    // Only an audio row points at a real file; the FullPath of any other row is a breadcrumb, so the
                    // item is disabled rather than copying something that looks like a path but is not one.
                    copyPath.Enabled = data is AudioDataNode;
                    searchMenu.Items.Add(copyPath);

                    ToolStripMenuItem copyGuid = new ToolStripMenuItem(UiConstants.CtxMenuCopyGuid);
                    bool hasGuid = false;
                    if (data is EventNode eventNode && eventNode.EventObject.isValid())
                    {
                        eventNode.EventObject.getID(out GUID id);
                        copyGuid.Click += (s, args) => CopyToClipboard(Utilities.GuidToString(id));
                        hasGuid = true;
                    }
                    else if (data is BankNode bankNode && bankNode.BankObject.isValid())
                    {
                        bankNode.BankObject.getID(out GUID id);
                        copyGuid.Click += (s, args) => CopyToClipboard(Utilities.GuidToString(id));
                        hasGuid = true;
                    }
                    copyGuid.Enabled = hasGuid;
                    searchMenu.Items.Add(copyGuid);

                    // Display the context menu at the cursor's position.
                    searchMenu.Show(Cursor.Position);
                }
            }
        }

        /// <summary>
        /// Copies text to the clipboard, reporting a failure instead of letting it escape.
        /// </summary>
        /// <param name="text">The text to copy. A null or empty value does nothing.</param>
        /// <remarks>
        /// The clipboard is a shared OS resource, so another process can hold it and make SetText throw
        /// ExternalException. That exception used to escape the Click handler and reach the application-level handler,
        /// which reports an unexpected fatal error for what is a failed copy.
        /// </remarks>
        private void CopyToClipboard(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            try
            {
                Clipboard.SetText(text);
                lblStatus.Text = "[COPIED] " + text;
            }
            catch (Exception ex)
            {
                // Another process is holding the clipboard; retrying once covers the common transient case.
                try
                {
                    System.Threading.Thread.Sleep(50);
                    Clipboard.SetText(text);
                    lblStatus.Text = "[COPIED] " + text;
                }
                catch (Exception)
                {
                    lblStatus.Text = "[WARNING] Could not access the clipboard: " + ex.Message;
                }
            }
        }

        #endregion
        #region Check-All & Search Results Population
        /// <summary>
        /// Handles the ColumnClick event of the lvSearchResults control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="ColumnClickEventArgs"/> instance containing the event data.</param>
        private void LvSearchResults_ColumnClick(object sender, ColumnClickEventArgs e)
        {
            // Allow checking all items by clicking the checkbox column header.
            if (e.Column == 0)
            {
                CheckAllInCurrentView();
            }
        }

        /// <summary>
        /// Checks or unchecks all visible items in either the search results or the main TreeView.
        /// </summary>
        private void CheckAllInCurrentView()
        {
            if (lvSearchResults.Visible)
            {
                // Determine the target state (check all if any are unchecked).
                bool anyUnchecked = false;
                foreach (ListViewItem item in lvSearchResults.Items)
                {
                    if (!item.Checked)
                    {
                        anyUnchecked = true;
                        break;
                    }
                }

                // Apply the new checked state to all rows and write it through to the backing
                // TreeNodes, so the nodes stay the single source of truth in search mode too.
                lvSearchResults.BeginUpdate();
                _isUpdatingSearchChecks = true;
                _isUpdatingChecks = true;
                try
                {
                    foreach (ListViewItem item in lvSearchResults.Items)
                    {
                        item.Checked = anyUnchecked;

                        // Mirror the state onto the node (and its children) that the row represents.
                        if (item.Tag is TreeNode searchNode)
                        {
                            searchNode.Checked = anyUnchecked;
                            CheckAllChildren(searchNode, anyUnchecked);
                        }
                    }
                }
                finally
                {
                    _isUpdatingChecks = false;
                    _isUpdatingSearchChecks = false;
                    lvSearchResults.EndUpdate();
                }
            }
            else
            {
                // Determine the target state for the TreeView over the recursive audio set. Looking at the root nodes
                // only said "all checked" for a tree whose leaves were partly unchecked, and the decision was then
                // applied to the whole tree, so Select All unchecked everything.
                var allAudioNodes = new List<TreeNode>();
                FindCheckedAudioNodesRecursive(treeViewInfo.Nodes, allAudioNodes, false);

                bool anyUnchecked = false;
                foreach (TreeNode node in allAudioNodes)
                {
                    if (!node.Checked)
                    {
                        anyUnchecked = true;
                        break;
                    }
                }

                // Apply the new checked state recursively. The flag must be cleared even when propagation throws,
                // otherwise every later check stays silently unpropagated.
                treeViewInfo.BeginUpdate();
                _isUpdatingChecks = true;
                try
                {
                    foreach (TreeNode node in treeViewInfo.Nodes)
                    {
                        node.Checked = anyUnchecked;
                        CheckAllChildren(node, anyUnchecked);
                    }
                }
                finally
                {
                    _isUpdatingChecks = false;
                    treeViewInfo.EndUpdate();
                }
            }
        }

        /// <summary>
        /// Updates the search results ListView based on data from the SearchController.
        /// </summary>
        private void UpdateSearchResultsUI()
        {
            // A queued callback can still be delivered while shutting down, and there is nothing left to update then.
            if (this.IsDisposed || !this.IsHandleCreated || _isClosing)
            {
                return;
            }

            // Suppress the ItemCheck write-back while repopulating: every row is seeded from its
            // backing node here, so no feedback into the tree must be triggered by this method.
            _isUpdatingSearchChecks = true;
            lvSearchResults.BeginUpdate();
            try
            {
                lvSearchResults.Items.Clear();

                var results = _searchController.Results;

                if (results.Count > 0)
                {
                    // Populate the ListView with search results.
                    foreach (var item in results)
                    {
                        var lvItem = new ListViewItem("");
                        lvItem.SubItems.Add(item.Name);
                        lvItem.SubItems.Add(item.Type);
                        lvItem.SubItems.Add(item.FullPath);
                        lvItem.Tag = item.Tag; // Store reference to original TreeNode.

                        // Seed the row from the backing node so the node stays the single source of
                        // truth and a later search never discards the user's earlier choices.
                        lvItem.Checked = (item.Tag is TreeNode tagNode) ? tagNode.Checked : item.Checked;

                        lvSearchResults.Items.Add(lvItem);
                    }
                }

                // Toggle visibility between search results and the main tree view.
                bool hasQuery = !string.IsNullOrWhiteSpace(txtSearch.Text);
                lvSearchResults.Visible = hasQuery;
                treeViewInfo.Visible = !hasQuery;
            }
            finally
            {
                // The flag is cleared first so a failure in EndUpdate cannot leave every later check suppressed.
                _isUpdatingSearchChecks = false;

                // The control stays in its updating state only if this is skipped, which froze the list.
                lvSearchResults.EndUpdate();
            }
        }

        #endregion
        #endregion

        #region 8. Details View & Properties

        #region Details Panel & Auto-Play Trigger
        /// <summary>
        /// Updates the details view with information about the currently selected node.
        /// </summary>
        private void UpdateDetailsView()
        {
            // Delegate UI updates to the DetailsViewController.
            _detailsViewController.UpdateDetails(_currentSelection);

            if (_currentSelection == null)
            {
                _autoPlayDebounceTimer.Stop();
                _fmodManager.SetCurrentTotalLength(0);
                lblTime.Text = UiConstants.LblFormatTimeZero;
                return;
            }

            // Update playback length information based on the selection.
            uint len = 0;
            if (_currentSelection is AudioDataNode audioNode)
            {
                len = audioNode.CachedAudio.LengthMs;
            }
            else if (_currentSelection is EventNode eventNode && eventNode.EventObject.isValid())
            {
                eventNode.EventObject.getLength(out int l);
                len = (uint)l;
            }

            // Set the total length in the FMOD manager and update the time label.
            _fmodManager.SetCurrentTotalLength(len);
            lblTime.Text = string.Format(UiConstants.LblFormatTime, TimeSpan.FromMilliseconds(0), TimeSpan.FromMilliseconds(len));

            // Automatically start playback if the auto-play option is enabled.
            // The debounce exists for a user scrolling through the tree (held arrow key, repeated clicks), where
            // starting a playback per item would make a burst of sounds. A deliberate selection of one item is not
            // that case: waiting for the timer there delayed the first sound by the whole interval, which is why the
            // first item of a freshly loaded bank was heard noticeably late while a second play (no debounce) was
            // immediate. So the timer is only armed when this selection continues a run of quick changes.
            if (chkAutoPlay.Checked)
            {
                bool continuesRapidRun = IsRapidSelectionChange();

                // The previous debounce, if any, must not fire for a selection that is played right away.
                _autoPlayDebounceTimer.Stop();

                if (continuesRapidRun)
                {
                    _autoPlayDebounceTimer.Start();
                }
                else
                {
                    PlaySelection();
                }
            }
            else
            {
                _autoPlayDebounceTimer.Stop();
            }
        }

        #endregion
        #region Rapid Selection Detection
        /// <summary>
        /// Whether the selection that just happened continues a burst of quick changes.
        /// </summary>
        /// <returns><c>true</c> when the previous change was less than the debounce interval ago.</returns>
        /// <remarks>
        /// Two changes inside one interval mean the user is moving through the tree (a held key repeats every few
        /// tens of milliseconds), so coalescing them is what the timer is for. A single change has nothing to
        /// coalesce and is played at once.
        /// </remarks>
        private bool IsRapidSelectionChange()
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            long previous = System.Threading.Interlocked.Exchange(ref _lastSelectionTimestamp, now);
            if (previous == 0)
            {
                return false;
            }

            double sinceMs = (now - previous) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            return sinceMs < ControlConstants.AutoPlayDebounceTimerInterval;
        }

        /// <summary>Timestamp of the previous selection change, used to detect a run of quick changes.</summary>
        private long _lastSelectionTimestamp;

        #endregion
        #endregion

    }
}