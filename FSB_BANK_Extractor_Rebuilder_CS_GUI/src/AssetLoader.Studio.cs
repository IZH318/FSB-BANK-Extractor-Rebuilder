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
 *  - Architecture: Any CPU (Optimized for x64)
 *  - Key Dependencies: FMOD Core/Studio API
 *  - Last Update: 2026-11-06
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
    }
}