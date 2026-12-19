/**
 * @file AssetLoader.Studio.cs
 * @brief Partial of the asset loader: FMOD Studio logic analysis.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * One part of the partial <c>AssetLoader</c> class (the FMOD .bank/.fsb discovery and
 * analysis engine). It holds <c>AnalyzeBankLogic</c>, which loads a bank through the Studio
 * API and attaches its events to the tree.
 * The code is a verbatim move from the former single-file AssetLoader.cs.
 *
 * Technical Environment:
 *  - FMOD Engine Version: v2.03.11 (build 158528)
 *  - Target Framework: .NET Framework 4.8
 *  - Architecture: x64, x86 Multi-Target
 *  - Key Dependencies: FMOD Core/Studio API
 *  - Last Update: 2026-11-25
 */

using System;
using System.IO;
using System.Windows.Forms;
using FMOD; // Core API
using FMOD.Studio; // Studio API

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class AssetLoader
    {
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
            // string work that follows stay outside. The loadBankFile call reads the bank file, so it is the only
            // file I/O performed inside a lock window.
            Bank bank;
            RESULT res;
            lock (_fmodLock)
            {
                res = _studioSystem.loadBankFile(path, LOAD_BANK_FLAGS.NORMAL, out bank);
            }

            // Handle cases where the bank is already loaded in memory (e.g., as a strings bank).
            if (res == RESULT.ERR_EVENT_ALREADY_LOADED)
            {
                Bank[] loaded = null;
                RESULT listResult;
                lock (_fmodLock)
                {
                    listResult = _studioSystem.getBankList(out loaded);
                }

                // The wrapper leaves the array null on failure; dereferencing it here threw out of the whole
                // post-processing loop and discarded every file that had already been analysed.
                if (listResult != RESULT.OK || loaded == null)
                {
                    Utilities.RecordDiagnostic(
                        $"Studio bank list could not be read for '{Path.GetFileName(path)}': {listResult}.");
                    return;
                }

                foreach (Bank loadedBank in loaded)
                {
                    string bankPath;
                    lock (_fmodLock)
                    {
                        loadedBank.getPath(out bankPath);
                    }

                    // The full path is compared case-insensitively. Comparing file names only, ordinally, never
                    // matched two banks that differ just in case on Windows (their events silently went missing)
                    // and matched the wrong bank when two folders held the same file name.
                    if (PathsEqual(bankPath, path))
                    {
                        bank = loadedBank;
                        res = RESULT.OK;
                        break;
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
                    EventDescription[] events = null;
                    RESULT eventResult;
                    lock (_fmodLock)
                    {
                        eventResult = bank.getEventList(out events);
                    }

                    // Both the result and the array are checked: the wrapper returns null on failure, and the
                    // foreach below used to throw for the whole analysis result in that case.
                    if (eventResult != RESULT.OK || events == null)
                    {
                        Utilities.RecordDiagnostic(
                            $"Studio event list could not be read for '{Path.GetFileName(path)}': {eventResult}.");
                        return;
                    }

                    var evtGroup = new TreeNode($"Events ({evtCount})", FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder, FSB_BANK_Extractor_Rebuilder_CS_GUI.ImageIndex.Folder);
                    root.Nodes.Insert(0, evtGroup);

                    foreach (var evt in events)
                    {
                        string eventPath;
                        GUID id;

                        // Only the event metadata read is guarded; the naming and node creation below are
                        // pure managed work and are left outside the lock window.
                        lock (_fmodLock)
                        {
                            evt.getPath(out eventPath);
                            evt.getID(out id);
                        }

                        // Use the full path if available; otherwise fall back to the GUID string.
                        string name = string.IsNullOrEmpty(eventPath) ? Utilities.GuidToString(id) : eventPath.Substring(eventPath.LastIndexOf('/') + 1);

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

        /// <summary>
        /// Compares two bank paths as the file system does.
        /// </summary>
        /// <param name="first">The first path, as reported by the Studio API. Can be <c>null</c>.</param>
        /// <param name="second">The second path, as supplied to the loader. Can be <c>null</c>.</param>
        /// <returns><c>true</c> when both names resolve to the same file.</returns>
        /// <remarks>
        /// Both sides are expanded to full paths first, so a bank loaded through a relative path still matches the
        /// absolute path the tree was built from, and the comparison is <see cref="StringComparer.OrdinalIgnoreCase"/>
        /// because the file system this runs on is case-insensitive.
        /// </remarks>
        private static bool PathsEqual(string first, string second)
        {
            if (string.IsNullOrEmpty(first) || string.IsNullOrEmpty(second))
            {
                return false;
            }

            return string.Equals(NormalizePath(first), NormalizePath(second), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Expands a path to its absolute form, falling back to the original text when it cannot be resolved.
        /// </summary>
        /// <param name="path">The path to expand. Must not be <c>null</c>.</param>
        /// <returns>The absolute path, or <paramref name="path"/> unchanged when expansion fails.</returns>
        private static string NormalizePath(string path)
        {
            try
            {
                return Path.GetFullPath(path);
            }
            catch (Exception)
            {
                // A path the loader accepted may still be unresolvable here (for example a device path), in which
                // case the text comparison is the best that can be done.
                return path;
            }
        }
    }
}