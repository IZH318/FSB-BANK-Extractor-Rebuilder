/**
 * @file FsbEncryptionBatchForm.cs
 * @brief Lists every encrypted container at once and collects a keyword for each.
 *
 * @details
 * An encrypted container hides even its signature, so its keyword has to come from the user or from the game's own
 * data. One row is shown per container - the file name, a keyword box and a per-row automatic search - inside a
 * scrolling panel. Files that still cannot be opened are handed back to the caller, which opens this dialog again
 * with just those rows.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-12
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Dialog that collects a keyword for every encrypted container in a single pass.
    /// </summary>
    internal sealed class FsbEncryptionBatchForm : Form
    {
        #region Layout Constants
        /// <summary>Vertical space one file row occupies.</summary>
        private const int RowHeight = 58;

        #endregion
        #region Form State & Result
        /// <summary>Containers shown in the list.</summary>
        private readonly List<string> _paths;

        /// <summary>Keyword box of each row, in the same order as <see cref="_paths"/>.</summary>
        private readonly List<TextBox> _boxes = new List<TextBox>();

        /// <summary>Outcome label of each row, in the same order as <see cref="_paths"/>.</summary>
        private readonly List<Label> _statuses = new List<Label>();

        /// <summary>Scrolling container that holds the rows.</summary>
        private readonly Panel _rows;

        /// <summary>Rows waiting to be searched, guarded by <see cref="_queueLock"/>.</summary>
        private readonly Queue<int> _queue = new Queue<int>();

        /// <summary>Rows already queued, so a second click does not duplicate work.</summary>
        private readonly HashSet<int> _queued = new HashSet<int>();

        /// <summary>Guards the queue and the queued set.</summary>
        private readonly object _queueLock = new object();

        /// <summary>Whether the worker pool is draining the queue.</summary>
        private bool _workerRunning;

        /// <summary>Set when the dialog closes, so the worker stops touching the controls.</summary>
        private volatile bool _stopped;

        /// <summary>
        /// Gets the keyword chosen for each file; files left empty are absent from the map.
        /// </summary>
        public Dictionary<string, string> Keys { get; private set; }

        #endregion
        #region Dialog Construction
        /// <summary>
        /// Initializes the dialog for the containers that still need a keyword.
        /// </summary>
        /// <param name="paths">Containers to show.</param>
        /// <param name="rejected">Files whose keyword already failed, which switches the dialog to its retry wording.</param>
        public FsbEncryptionBatchForm(IList<string> paths, IList<string> rejected)
        {
            _paths = new List<string>(paths);
            bool retry = rejected != null && rejected.Count > 0;

            Text = retry ? "These files could not be opened" : "Encrypted files";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(660, 430);

            var header = new Label
            {
                AutoSize = false,
                Location = new Point(10, 8),
                Size = new Size(640, 44),
                Text = retry
                    ? _paths.Count + " file(s) did not open with the keyword supplied. Correct the keyword or use "
                        + "Search. Files left empty are skipped."
                    : _paths.Count + " encrypted file(s) were found. Type a keyword for each file, or press Search "
                        + "to look for the game's own key."
            };

            _rows = new Panel
            {
                Location = new Point(10, 56),
                Size = new Size(640, 326),
                AutoScroll = true,
                BorderStyle = BorderStyle.FixedSingle
            };

            var searchAll = new Button
            {
                Text = "Search All Automatically",
                Location = new Point(10, 392),
                Size = new Size(190, 30)
            };
            searchAll.Click += (sender, args) => SearchAll();

            var ok = new Button
            {
                Text = "OK",
                Location = new Point(478, 392),
                Size = new Size(80, 30)
            };
            ok.Click += (sender, args) => Accept();

            var cancel = new Button
            {
                Text = "Cancel",
                DialogResult = DialogResult.Cancel,
                Location = new Point(564, 392),
                Size = new Size(86, 30)
            };

            AcceptButton = ok;
            CancelButton = cancel;

            Controls.Add(header);
            Controls.Add(_rows);
            Controls.Add(searchAll);
            Controls.Add(ok);
            Controls.Add(cancel);

            BuildRows();
        }

        #endregion
        #region Row Building & Path Shortening
        /// <summary>
        /// Creates one label, keyword box, search button and status label per container.
        /// </summary>
        private void BuildRows()
        {
            for (int i = 0; i < _paths.Count; i++)
            {
                int top = (i * RowHeight) + 4;
                string path = _paths[i];

                var label = new Label
                {
                    Text = Path.GetFileName(path) + "   -   " + Shorten(Path.GetDirectoryName(path)),
                    AutoSize = false,
                    AutoEllipsis = true,
                    Location = new Point(6, top),
                    Size = new Size(620, 18)
                };

                var box = new TextBox
                {
                    Location = new Point(6, top + 22),
                    Size = new Size(430, 24)
                };

                var search = new Button
                {
                    Text = "Search",
                    Location = new Point(444, top + 21),
                    Size = new Size(84, 26)
                };

                int index = i;
                search.Click += (sender, args) => SearchRow(index);

                var status = new Label
                {
                    AutoSize = false,
                    Location = new Point(536, top + 26),
                    Size = new Size(100, 18),
                    ForeColor = SystemColors.GrayText
                };

                _boxes.Add(box);
                _statuses.Add(status);

                _rows.Controls.Add(label);
                _rows.Controls.Add(box);
                _rows.Controls.Add(search);
                _rows.Controls.Add(status);
            }
        }

        /// <summary>
        /// Keeps a long folder path short enough for the row label.
        /// </summary>
        /// <param name="directory">Folder to shorten.</param>
        /// <returns>The shortened folder.</returns>
        private static string Shorten(string directory)
        {
            const int MaxLength = 68;
            if (string.IsNullOrEmpty(directory))
            {
                return string.Empty;
            }

            return directory.Length <= MaxLength ? directory : "..." + directory.Substring(directory.Length - MaxLength);
        }

        #endregion
        #region Search Requests & Worker Pool
        /// <summary>
        /// Queues one row for the background search.
        /// </summary>
        /// <param name="index">Row to search.</param>
        private void SearchRow(int index)
        {
            lock (_queueLock)
            {
                if (_stopped || !_queued.Add(index))
                {
                    return;
                }

                _queue.Enqueue(index);
            }

            StartWorker();
        }

        /// <summary>
        /// Queues every row that still has no keyword for the background search.
        /// </summary>
        private void SearchAll()
        {
            for (int i = 0; i < _paths.Count; i++)
            {
                if (_boxes[i].Text.Trim().Length == 0)
                {
                    SearchRow(i);
                }
            }
        }

        /// <summary>
        /// Starts the worker threads when they are not already draining the queue.
        /// </summary>
        private void StartWorker()
        {
            lock (_queueLock)
            {
                if (_workerRunning || _stopped)
                {
                    return;
                }

                _workerRunning = true;
            }

            // A search reads whole asset files and decrypts containers, so it must stay off the UI thread. Results
            // are posted back one row at a time, which keeps the list scrollable while the work continues.
            Task.Run((Action)WorkerLoop);
        }

        /// <summary>
        /// Runs queued search and verification jobs, one at a time per worker.
        /// </summary>
        private void WorkerLoop()
        {
            while (true)
            {
                int index;
                lock (_queueLock)
                {
                    if (_stopped || _queue.Count == 0)
                    {
                        _workerRunning = false;
                        return;
                    }

                    index = _queue.Dequeue();
                }

                MarkSearching(index);

                string keyword;
                bool found = Utilities.TryFindKeyword(_paths[index], out keyword);

                lock (_queueLock)
                {
                    _queued.Remove(index);
                }

                if (found)
                {
                    MarkFound(index, keyword);
                }
                else
                {
                    MarkNotFound(index);
                }
            }
        }

        #endregion
        #region Outcome Reporting & UI Dispatch
        /// <summary>
        /// Runs a row update on the UI thread without blocking the worker.
        /// </summary>
        /// <param name="update">Update to run.</param>
        private void Post(Action update)
        {
            if (_stopped || IsDisposed || !IsHandleCreated)
            {
                return;
            }

            try
            {
                BeginInvoke(update);
            }
            catch (Exception)
            {
                // The dialog closed between the check and the post; there is nothing left to update.
            }
        }

        /// <summary>
        /// Marks a row as being searched.
        /// </summary>
        /// <param name="index">Row to mark.</param>
        private void MarkSearching(int index)
        {
            Post(() =>
            {
                _statuses[index].Text = "searching...";
                _statuses[index].ForeColor = SystemColors.ControlText;
            });
        }

        /// <summary>
        /// Fills the keyword of a row that the search opened.
        /// </summary>
        /// <param name="index">Row that was searched.</param>
        /// <param name="keyword">Keyword that opened the container.</param>
        private void MarkFound(int index, string keyword)
        {
            Post(() =>
            {
                _boxes[index].Text = keyword;
                _statuses[index].Text = "found";
                _statuses[index].ForeColor = Color.ForestGreen;
            });
        }

        /// <summary>
        /// Marks a row whose search found nothing.
        /// </summary>
        /// <param name="index">Row that was searched.</param>
        private void MarkNotFound(int index)
        {
            Post(() =>
            {
                _statuses[index].Text = "not found";
                _statuses[index].ForeColor = Color.Firebrick;
            });
        }

        #endregion
        #region Shutdown & Dialog Result
        /// <summary>
        /// Stops the worker pool so no update reaches a closing dialog.
        /// </summary>
        private void StopWorker()
        {
            lock (_queueLock)
            {
                _stopped = true;
                _queue.Clear();
                _queued.Clear();
            }
        }

        /// <summary>
        /// Collects the keyword of every filled row and closes the dialog.
        /// </summary>
        private void Accept()
        {
            StopWorker();

            var keys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _paths.Count; i++)
            {
                string value = _boxes[i].Text.Trim();
                if (value.Length > 0)
                {
                    keys[_paths[i]] = value;
                }
            }

            Keys = keys;
            DialogResult = DialogResult.OK;
            Close();
        }

        /// <inheritdoc />
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopWorker();
            base.OnFormClosing(e);
        }
        #endregion
    }
}
