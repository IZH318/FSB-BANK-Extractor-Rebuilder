/**
 * @file FSB_BANK_Extractor_Rebuilder_CS_GUI.Helpers.cs
 * @brief Partial of the main form: Helper Methods & Dialogs.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>FSB_BANK_Extractor_Rebuilder_CS_GUI</c> class (the main window).
 * It holds the shared UI helper methods and the remaining dialogs (log, details, about, index
 * selection, ...).
 * The code is a verbatim move from the former single-file FSB_BANK_Extractor_Rebuilder_CS_GUI.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: x64, x86 Multi-Target
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-03
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class FSB_BANK_Extractor_Rebuilder_CS_GUI
    {
        #region 11. Helper Methods & Dialogs

        #region Index Range Parsing
        /// <summary>
        /// Extracts the first numerical value from a string.
        /// </summary>
        /// <param name="input">The string to parse.</param>
        /// <returns>The first integer found, or -1 if none is found.</returns>
        private int ExtractFirstNumber(string input)
        {
            var match = System.Text.RegularExpressions.Regex.Match(input, @"\d+");
            if (match.Success && int.TryParse(match.Value, out int val))
            {
                return val;
            }
            return -1;
        }

        /// <summary>
        /// Parses a string containing numbers and ranges (e.g., "1, 3, 5-10") into a set of integers.
        /// </summary>
        /// <param name="input">The string to parse.</param>
        /// <param name="tooLarge">Receives <c>true</c> when the input was well formed but exceeded the limit.</param>
        /// <returns>
        /// A <see cref="HashSet{T}"/> containing all parsed integers, or <c>null</c> when the input is malformed or
        /// would expand to more than <c>MaxIndexSelectionCount</c> indices in total.
        /// </returns>
        private HashSet<int> ParseRangeString(string input, out bool tooLarge)
        {
            tooLarge = false;
            HashSet<int> result = new HashSet<int>();
            string[] parts = input.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

            foreach (string part in parts)
            {
                string p = part.Trim();
                if (string.IsNullOrEmpty(p))
                {
                    continue;
                }

                // Handle ranges (e.g., "5-10").
                if (p.Contains("-"))
                {
                    string[] rangeParts = p.Split('-');
                    if (rangeParts.Length != 2 ||
                        !int.TryParse(rangeParts[0], out int start) ||
                        !int.TryParse(rangeParts[1], out int end))
                    {
                        // A malformed part used to be skipped, which selected a partial set while the caller
                        // reported success, so it is rejected as a whole instead.
                        return null;
                    }

                    int min = Math.Min(start, end);
                    int max = Math.Max(start, end);

                    // Reject input that would expand to an unreasonably large set instead of stalling the UI.
                    long count = (long)max - min + 1;
                    if (count > ControlConstants.MaxIndexSelectionCount)
                    {
                        tooLarge = true;
                        return null;
                    }

                    // Use a 64-bit counter so a range ending at int.MaxValue cannot overflow and loop forever.
                    for (long i = min; i <= max; i++)
                    {
                        result.Add((int)i);

                        // The limit is on the whole selection, so several ranges cannot add up past it either.
                        if (result.Count > ControlConstants.MaxIndexSelectionCount)
                        {
                            tooLarge = true;
                            return null;
                        }
                    }
                }
                else
                {
                    // Handle single numbers.
                    if (!int.TryParse(p, out int val))
                    {
                        return null;
                    }

                    result.Add(val);
                    if (result.Count > ControlConstants.MaxIndexSelectionCount)
                    {
                        tooLarge = true;
                        return null;
                    }
                }
            }
            return result;
        }

        #endregion
        #region Index Selection Actions
        /// <summary>
        /// Selects and focuses an audio node within a parent container by its index.
        /// </summary>
        /// <param name="parent">The parent container node.</param>
        /// <param name="targetIndex">The index of the audio node to find.</param>
        private void PerformJumpToIndex(TreeNode parent, int targetIndex)
        {
            foreach (TreeNode node in parent.Nodes)
            {
                if (node.Tag is AudioDataNode nd)
                {
                    if (nd.CachedAudio.Index == targetIndex)
                    {
                        treeViewInfo.SelectedNode = node;
                        node.EnsureVisible();
                        treeViewInfo.Focus();
                        return;
                    }
                }
            }
            MessageBox.Show($"Index {targetIndex} not found in this file.", "Not Found", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        /// <summary>
        /// Checks all audio nodes within a parent container whose indices are in the target set.
        /// </summary>
        /// <param name="parent">The parent container node.</param>
        /// <param name="targets">A set of indices to select.</param>
        private void PerformSmartSelect(TreeNode parent, HashSet<int> targets)
        {
            int count = 0;

            // The redraw is suspended for the whole walk and restored in a finally block: the check state changes below
            // raise AfterCheck, which runs its own recursion over the tree, and an exception anywhere in it would
            // otherwise leave the TreeView frozen for every later update.
            treeViewInfo.BeginUpdate();
            try
            {
                foreach (TreeNode node in parent.Nodes)
                {
                    if (node.Tag is AudioDataNode nd)
                    {
                        if (targets.Contains(nd.CachedAudio.Index))
                        {
                            node.Checked = true;
                            count++;
                        }
                    }
                }
            }
            finally
            {
                treeViewInfo.EndUpdate();
            }

            MessageBox.Show($"{count} items selected.", "Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        #endregion
        #region Save Dialog Start Directory
        /// <summary>
        /// Resolves the folder a save dialog should open in, taken from the loaded container.
        /// </summary>
        /// <param name="nodeData">The node the dialog is about, or <c>null</c> to use the first loaded container.</param>
        /// <returns>The directory of the source .bank/.fsb file, or an empty string when none is known.</returns>
        /// <remarks>
        /// Without this the dialog opens wherever the previous save happened to be, which is rarely next to the bank
        /// the user is working on.
        /// </remarks>
        private string GetInitialSaveDirectory(NodeData nodeData = null)
        {
            var selectedAudio = nodeData as AudioDataNode;
            string sourcePath = selectedAudio != null
                ? Utilities.GetDisplaySourcePath(selectedAudio.CachedAudio)
                : null;
            if (string.IsNullOrEmpty(sourcePath))
            {
                // Fall back to the first audio node found anywhere in the loaded set: the walk below starts at
                // every loaded root, so the node it picks may belong to a different .bank/.fsb than the item this
                // dialog is about.
                var audioNodes = new List<TreeNode>();
                FindCheckedAudioNodesRecursive(_originalNodes, audioNodes, false);
                if (audioNodes.Count > 0 && audioNodes[0].Tag is AudioDataNode firstAudio)
                {
                    sourcePath = Utilities.GetDisplaySourcePath(firstAudio.CachedAudio);
                }
            }

            if (string.IsNullOrEmpty(sourcePath))
            {
                return string.Empty;
            }

            string directory = Path.GetDirectoryName(sourcePath);
            return string.IsNullOrEmpty(directory) || !Directory.Exists(directory) ? string.Empty : directory;
        }

        #endregion
        #region Help & About Dialogs
        /// <summary>
        /// Displays the Help form as a modal dialog.
        /// </summary>
        private void ShowHelpForm()
        {
            using (HelpForm helpForm = new HelpForm())
            {
                helpForm.ShowDialog(this);
            }
        }

        /// <summary>
        /// Displays the About dialog with application information.
        /// </summary>
        private void ShowAboutDialog()
        {
            string copyrightYear = AppLastUpdate.Length >= 4 ? AppLastUpdate.Substring(0, 4) : DateTime.Now.Year.ToString();
            MessageBox.Show($"FSB/BANK Extractor & Rebuilder (GUI)\n" +
                $"Version: {AppVersion}\n" +
                $"Update: {AppLastUpdate}\n\n" +
                $"Developer: {AppDeveloper}\n" +
                $"Website: {AppWebsite}\n\n" +
                $"Using FMOD Studio API version {FmodApiVersion}\n" +
                $" - Studio API minor release (build {FmodBuildNumber})\n\n" +
                $"© {copyrightYear} {AppDeveloper}. All rights reserved.", UiConstants.TitleProgramInfo);
        }

        #endregion
        #region Error Log Writing & UI Recovery
        /// <summary>
        /// Asynchronously logs details of exceptions that occurred during an operation.
        /// </summary>
        /// <param name="operationName">The name of the operation where the error occurred.</param>
        /// <param name="failedItems">A collection of tuples containing context and the exception object.</param>
        /// <returns>The path that was written, or <c>null</c> when the report could not be saved anywhere.</returns>
        private async Task<string> LogOperationErrorAsync(string operationName, IEnumerable<(string Context, Exception ex)> failedItems)
        {
            string logFileName = string.Format(FileConstants.NameFormatErrorLog, DateTime.Now);

            // Every log belongs to the shared "logs" folder beside the executable, with the user profile as the
            // fallback for a read-only installation.
            string logDirectory = Utilities.GetLogDirectory();
            if (string.IsNullOrEmpty(logDirectory))
            {
                logDirectory = Utilities.GetFallbackLogDirectory();
            }

            // No usable folder means there is nothing to write into; the caller learns that through the null return
            // rather than being handed a path that was never created.
            string logFilePath = string.IsNullOrEmpty(logDirectory)
                ? null
                : Path.Combine(logDirectory, logFileName);

            if (logFilePath == null)
            {
                if (IsHandleCreated && !IsDisposed)
                {
                    MessageBox.Show(
                        this,
                        "Failed to create the log file.\n\nNo writable log folder was found beside the program " +
                        "or in the user profile.",
                        "Log Creation Failed",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error
                    );
                }

                return null;
            }

            var sb = new StringBuilder();

            try
            {
                // The body is built before the folder is touched: creating the directory first meant a read-only
                // installation failed before a single line was written, and the fallback then produced an empty
                // error log that callers presented as holding the details.
                sb.AppendLine(LogConstants.SeparatorLine);
                sb.AppendLine($"[SESSION] {operationName} Error Log Started at {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
                sb.AppendLine(LogConstants.SeparatorLine);
                sb.AppendLine($"[TOOL]    App Version:     {AppVersion} ({AppLastUpdate})");
                sb.AppendLine($"[TOOL]    Developer:       {AppDeveloper}");
                sb.AppendLine($"[ENGINE]  FMOD API:        {FmodFullVersion}");
                sb.AppendLine($"[SYSTEM]  OS Version:      {Environment.OSVersion}");
                sb.AppendLine($"[SYSTEM]  Processor Count: {Environment.ProcessorCount} Cores");
                sb.AppendLine($"[PATH]    Exec Path:       {AppDomain.CurrentDomain.BaseDirectory}");
                sb.AppendLine($"[REPORT]  Total Errors:    {failedItems.Count()}");
                sb.AppendLine(LogConstants.SeparatorLine);
                sb.AppendLine("");

                int errorCount = 1;
                foreach (var (context, ex) in failedItems)
                {
                    sb.AppendLine($"[ERROR ITEM #{errorCount++}]");
                    sb.AppendLine($"Timestamp : {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
                    sb.AppendLine($"Context   : {context}");
                    sb.AppendLine($"Exception : {ex.GetType().Name}");
                    sb.AppendLine($"Message   : {ex.Message}");
                    sb.AppendLine("Stack Trace :");
                    sb.AppendLine(ex.StackTrace ?? "No stack trace available.");
                    sb.AppendLine(LogConstants.ItemSeparatorLine);
                    sb.AppendLine("");
                }

                // Write the log content to a file. The folder is created here, once the body is complete, so a
                // failure at this point still leaves the full text for the fallback below.
                string targetDirectory = Path.GetDirectoryName(logFilePath);
                if (!string.IsNullOrEmpty(targetDirectory))
                {
                    Directory.CreateDirectory(targetDirectory);
                }

                await Utilities.WriteAllTextAsync(logFilePath, sb.ToString());
            }
            catch (Exception writeEx)
            {
                // Report where the log could not be written, not the whole session dump: the text below is a full
                // stack trace and the internal installation path, which must not be pasted into a dialog. The
                // %LOCALAPPDATA% fallback is tried next, since the installation folder is often read-only
                // (Program Files with asInvoker).
                string fallbackPath = TryWriteLogToLocalAppData(logFileName, sb.ToString());
                if (fallbackPath != null)
                {
                    return fallbackPath;
                }

                MessageBox.Show(
                    this,
                    $"Failed to create the log file.\n\nError:\n{writeEx.Message}\n\n" +
                    $"Tried:\n{logFilePath}\n\nThe %LOCALAPPDATA% fallback folder was tried as well.",
                    "Log Creation Failed",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );

                // Nothing holds the report, so the callers must not tell the user that it was saved. Returning the
                // path here announced a file that was never written, right after the dialog above said it failed.
                return null;
            }

            return logFilePath;
        }

        /// <summary>
        /// Writes a log to the <c>%LOCALAPPDATA%</c> folder used when the installation directory is not writable.
        /// </summary>
        /// <param name="fileName">The log file name. Must not be null.</param>
        /// <param name="contents">The text to write. Must not be null.</param>
        /// <returns>The path that was written, or <c>null</c> when the folder is unavailable.</returns>
        private static string TryWriteLogToLocalAppData(string fileName, string contents)
        {
            try
            {
                string directory = Utilities.GetFallbackLogDirectory();
                if (string.IsNullOrEmpty(directory))
                {
                    return null;
                }

                Directory.CreateDirectory(directory);

                string path = Path.Combine(directory, fileName);
                File.WriteAllText(path, contents, new UTF8Encoding(false));
                return path;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Restores the UI to a safe, idle state after a critical error.
        /// </summary>
        private void RestoreUiAfterError()
        {
            if (_currentState != ApplicationState.Idle)
            {
                SetApplicationState(ApplicationState.Idle);
                lblStatus.Text = "Ready after encountering an error.";
                Cursor = Cursors.Default;
            }
        }

        #endregion
        #region Startup Temp Cleanup
        /// <summary>
        /// How many days must pass without a write before the startup temp cleanup removes a folder.
        /// </summary>
        private const int TempCleanupStaleAgeDays = 1;

        /// <summary>
        /// Cleans up temporary files and directories left over from previous application sessions.
        /// </summary>
        /// <remarks>
        /// The shared root folder also holds the per-rebuild workspaces of every running instance, so the root itself
        /// is never moved or deleted. Subfolders of that root that have not been written to for
        /// <see cref="TempCleanupStaleAgeDays"/> days are removed, which leaves a workspace another instance is
        /// still using untouched. Trash folders an earlier cleanup left in the system temp folder are swept
        /// there too, with no age check.
        /// </remarks>
        private void CleanupOrphanedTempFiles()
        {
            // Perform the actual deletion in a background thread so it doesn't slow down the UI. The paths are resolved
            // inside the task as well, so no I/O error can escape this method to the caller's argument evaluation.
            Task.Run(() =>
            {
                try
                {
                    string tempPath = Path.GetTempPath();
                    string targetDir = Path.Combine(tempPath, FileConstants.TempDirName);

                    if (Directory.Exists(targetDir))
                    {
                        DateTime staleBefore = DateTime.UtcNow.AddDays(-TempCleanupStaleAgeDays);

                        foreach (string folder in Directory.GetDirectories(targetDir))
                        {
                            try
                            {
                                // A live workspace is written to constantly, so a folder that has seen no write for a
                                // whole day belongs to a session that is gone and can be removed.
                                if (GetNewestWriteTimeUtc(folder) < staleBefore)
                                {
                                    Utilities.TryDeleteDirectory(folder);
                                }
                            }
                            catch
                            {
                                // Silently ignore errors for individual folders; they will be retried on the next run.
                            }
                        }
                    }

                    // Trash folders left behind by the previous version of this cleanup live in the system temp
                    // folder, not under the current rebuild root, so they are still swept here.
                    foreach (string trash in Directory.GetDirectories(tempPath, $"{FileConstants.TempCleanupDirPrefix}*"))
                    {
                        try
                        {
                            Utilities.TryDeleteDirectory(trash);
                        }
                        catch
                        {
                            // Silently ignore errors for individual folders; they will be retried on the next run.
                        }
                    }
                }
                catch (Exception)
                {
                    // Silently ignore errors during directory enumeration.
                }
            });
        }

        /// <summary>
        /// Finds the most recent write time of a directory tree.
        /// </summary>
        /// <param name="directory">The root of the tree to inspect. Must not be null.</param>
        /// <returns>The newest write time found, either of the directory itself or of any entry below it.</returns>
        /// <remarks>
        /// A folder's own timestamp is only refreshed when an entry is added or removed directly inside it, so a
        /// workspace whose files are rewritten in place would look abandoned. Every level is therefore inspected and
        /// an unreadable entry keeps the newest time seen so far.
        /// </remarks>
        private static DateTime GetNewestWriteTimeUtc(string directory)
        {
            DateTime newest = Directory.GetLastWriteTimeUtc(directory);

            try
            {
                foreach (string file in Directory.GetFiles(directory))
                {
                    DateTime written = File.GetLastWriteTimeUtc(file);
                    if (written > newest)
                    {
                        newest = written;
                    }
                }

                foreach (string child in Directory.GetDirectories(directory))
                {
                    DateTime written = GetNewestWriteTimeUtc(child);
                    if (written > newest)
                    {
                        newest = written;
                    }
                }
            }
            catch
            {
                // A folder that cannot be enumerated keeps the newest time found so far, so it is never removed
                // on the strength of a failed read.
            }

            return newest;
        }

        #endregion
        #region Tree Icon Setup
        /// <summary>
        /// Populates the ImageList with system icons for the TreeView and ListView.
        /// </summary>
        /// <remarks>
        /// The images are added in the order of <see cref="ImageIndex"/>, which is the only thing that ties an index to
        /// an icon: a slot without a matching constant is never selected, so only the four used kinds are seeded.
        /// </remarks>
        private void SetupIcons()
        {
            // This check prevents re-adding icons if the method is called multiple times.
            if (imageList1.Images.Count == 0)
            {
                // Using system icons provides a familiar look and feel.
                imageList1.Images.Add("file", SystemIcons.WinLogo);
                imageList1.Images.Add("folder", SystemIcons.Shield);
                imageList1.Images.Add("event", SystemIcons.Exclamation);
                imageList1.Images.Add("audio", SystemIcons.Information);
            }
        }

        #endregion
        #endregion
    }
}