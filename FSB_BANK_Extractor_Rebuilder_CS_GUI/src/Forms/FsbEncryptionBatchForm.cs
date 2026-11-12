/**
 * @file FsbEncryptionBatchForm.cs
 * @brief Lists every encrypted container at once and collects a keyword for each.
 *
 * @details
 * An encrypted container hides even its signature, so its keyword has to come from the user or from the game's own
 * data. One numbered row is shown per container - the file name and its folder on separate lines, a keyword box and
 * a per-row automatic search - inside a panel that scrolls vertically only: every row is laid out from the current
 * panel width, so no horizontal scrollbar ever appears.
 *
 * A container list can hold hundreds of entries, and giving each one its own controls makes both scrolling and
 * resizing crawl, so the rows are virtualized: a tall canvas provides the scroll range and a small pool of row
 * controls is rebound to whichever rows are on screen. Keywords and search outcomes live in arrays, which keeps
 * typed values when a row is scrolled out of view and back.
 *
 * Files that still cannot be opened are handed back to the caller, which opens this dialog again with just those
 * rows.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-11-12
 */

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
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
        /// <summary>Vertical space one container row occupies.</summary>
        private const int RowHeight = 78;

        /// <summary>Gap above the first row.</summary>
        private const int TopMargin = 8;

        /// <summary>Width of the leading number column.</summary>
        private const int NumberWidth = 40;

        /// <summary>Width reserved for the search outcome on the first line.</summary>
        private const int StatusWidth = 96;

        /// <summary>Width of the per-row search button.</summary>
        private const int SearchButtonWidth = 88;

        /// <summary>Gap between the panel edge and the row content.</summary>
        private const int RowPadding = 8;

        /// <summary>Narrowest layout that still shows a usable keyword box.</summary>
        private const int MinimumContentWidth = 360;

        #endregion
        #region Row Controls & Job Types
        /// <summary>
        /// The controls of one row, reused for whichever container is currently in that slot.
        /// </summary>
        private sealed class RowControls
        {
            public Label Number;
            public Label Name;
            public Label Path;
            public TextBox Box;
            public Button Search;
            public Label Status;

            /// <summary>Index of the container currently shown, or -1 while the row is unused.</summary>
            public int BoundIndex = -1;

            /// <summary>Shows or hides the whole row.</summary>
            /// <param name="visible">Whether the row is on screen.</param>
            public void SetVisible(bool visible)
            {
                Number.Visible = visible;
                Name.Visible = visible;
                Path.Visible = visible;
                Box.Visible = visible;
                Search.Visible = visible;
                Status.Visible = visible;
            }
        }

        #endregion
        #region Form State & Result
        /// <summary>Containers shown in the list.</summary>
        private readonly List<string> _paths;

        /// <summary>Keyword typed for each container.</summary>
        private readonly string[] _values;

        /// <summary>Search outcome text of each container.</summary>
        private readonly string[] _statusText;

        /// <summary>Search outcome colour of each container.</summary>
        private readonly Color[] _statusColors;

        /// <summary>Row controls available for reuse; only the on-screen ones are bound.</summary>
        private readonly List<RowControls> _pool = new List<RowControls>();

        /// <summary>Rows waiting to be searched, guarded by <see cref="_queueLock"/>.</summary>
        private readonly Queue<int> _queue = new Queue<int>();

        /// <summary>Rows already queued, so a second click does not duplicate work.</summary>
        private readonly HashSet<int> _queued = new HashSet<int>();

        /// <summary>Guards the queue and the queued set.</summary>
        private readonly object _queueLock = new object();

        /// <summary>Scrolling container that clips the canvas.</summary>
        private readonly Panel _rowPanel;

        /// <summary>Tall canvas that provides the scroll range.</summary>
        private readonly Panel _canvas;

        /// <summary>Strip that holds the buttons.</summary>
        private readonly Panel _buttonPanel;

        /// <summary>Button that starts the automatic search for every eligible row.</summary>
        private readonly Button _searchAll;

        /// <summary>Button that accepts the keywords.</summary>
        private readonly Button _ok;

        /// <summary>Button that abandons the keywords.</summary>
        private readonly Button _cancel;

        /// <summary>Sentence shown above the list.</summary>
        private readonly Label _header;

        /// <summary>Font used for the row number and the file name.</summary>
        private readonly Font _boldFont;

        /// <summary>Index of the first container currently bound, or -1 when nothing is bound.</summary>
        private int _firstVisible = -1;

        /// <summary>Guards against re-entering the layout while a panel reports a size change.</summary>
        private bool _layingOut;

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
            _values = new string[_paths.Count];
            _statusText = new string[_paths.Count];
            _statusColors = new Color[_paths.Count];

            for (int i = 0; i < _paths.Count; i++)
            {
                _values[i] = string.Empty;
                _statusText[i] = string.Empty;
                _statusColors[i] = SystemColors.GrayText;
            }

            bool retry = rejected != null && rejected.Count > 0;
            _boldFont = new Font(Font, FontStyle.Bold);

            Text = retry ? "These files could not be opened" : "Encrypted files";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(620, 420);
            ClientSize = new Size(780, 500);
            ShowInTaskbar = false;

            _header = new Label
            {
                Dock = DockStyle.Top,
                Height = 64,
                Padding = new Padding(12, 8, 12, 0),
                Text = BuildHeaderText(retry)
            };

            _rowPanel = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BorderStyle = BorderStyle.FixedSingle
            };

            _canvas = new Panel { Location = new Point(0, 0) };
            _rowPanel.Controls.Add(_canvas);

            _buttonPanel = new Panel { Dock = DockStyle.Bottom, Height = 52 };

            _searchAll = new Button { Text = "Search All Automatically", Size = new Size(196, 30), FlatStyle = FlatStyle.System };
            _searchAll.Click += (sender, args) => SearchAll();

            _ok = new Button { Text = "OK", Size = new Size(84, 30), FlatStyle = FlatStyle.System };
            _ok.Click += (sender, args) => Accept();

            _cancel = new Button
            {
                Text = "Cancel",
                Size = new Size(84, 30),
                FlatStyle = FlatStyle.System,
                DialogResult = DialogResult.Cancel
            };

            _buttonPanel.Controls.Add(_searchAll);
            _buttonPanel.Controls.Add(_ok);
            _buttonPanel.Controls.Add(_cancel);

            AcceptButton = _ok;
            CancelButton = _cancel;

            Controls.Add(_rowPanel);
            Controls.Add(_buttonPanel);
            Controls.Add(_header);

            RebuildLayout();
            LayoutButtons();

            _rowPanel.Scroll += (sender, args) => RebindRows(FirstVisibleRow());

            // The canvas is what actually moves when the panel scrolls, so it rebinds as soon as the new position
            // is applied - the Scroll event alone can arrive before the offset is current, which would leave the
            // rows showing the previous window of containers.
            _canvas.LocationChanged += (sender, args) => RebindRows(FirstVisibleRow());

            _rowPanel.ClientSizeChanged += (sender, args) => RebuildLayout();
            _buttonPanel.ClientSizeChanged += (sender, args) => LayoutButtons();
        }

        #endregion
        #region Header Text
        /// <summary>
        /// Builds the sentence shown above the list, wrapped over a few short lines.
        /// </summary>
        /// <param name="retry">Whether this is the second pass over previously rejected files.</param>
        /// <returns>The header text.</returns>
        private string BuildHeaderText(bool retry)
        {
            string count = _paths.Count.ToString(CultureInfo.InvariantCulture);

            if (retry)
            {
                return count + " file(s) did not open with the keyword supplied." + Environment.NewLine
                    + "Correct the keyword, or press Search to look for the game's own key." + Environment.NewLine
                    + "Files left empty are skipped.";
            }

            return count + " encrypted file(s) were found." + Environment.NewLine
                + "Each numbered row is one container: type its keyword, or press Search." + Environment.NewLine
                + "A keyword that opens one file is reused for the rest of the session.";
        }

        #endregion
        #region Layout Management
        /// <summary>
        /// Sizes the canvas, grows the row pool and binds the rows that are on screen.
        /// </summary>
        private void RebuildLayout()
        {
            if (_layingOut)
            {
                return;
            }

            _layingOut = true;
            try
            {
                int width = Math.Max(MinimumContentWidth, _rowPanel.ClientSize.Width);
                var size = new Size(width, (_paths.Count * RowHeight) + (TopMargin * 2));

                int needed = Math.Max(1, (_rowPanel.ClientSize.Height / RowHeight) + 3);
                while (_pool.Count < needed)
                {
                    AddPoolRow();
                }

                if (_canvas.Size != size)
                {
                    _canvas.Size = size;
                }

                _firstVisible = -1;
                RebindRows(FirstVisibleRow());

                // The panel recomputes its scrollbars while it is being resized and would briefly show a horizontal
                // one against the previous canvas width; asking it to lay out again settles that in the same step.
                _rowPanel.PerformLayout();
            }
            finally
            {
                _layingOut = false;
            }
        }

        /// <summary>
        /// Keeps the buttons aligned with the current window width.
        /// </summary>
        private void LayoutButtons()
        {
            int width = _buttonPanel.ClientSize.Width;
            int top = Math.Max(0, (_buttonPanel.ClientSize.Height - _ok.Height) / 2);

            _searchAll.Location = new Point(12, top);
            _cancel.Location = new Point(Math.Max(12, width - _cancel.Width - 12), top);
            _ok.Location = new Point(Math.Max(12, _cancel.Left - _ok.Width - 8), top);
        }

        /// <summary>
        /// Index of the first container the scroll position shows.
        /// </summary>
        /// <returns>The row index, clamped to the list.</returns>
        private int FirstVisibleRow()
        {
            // The canvas position is the on-screen truth: the panel moves it while scrolling, which keeps this
            // correct whether the user dragged the scrollbar or the position was assigned programmatically.
            int top = _canvas.Top;
            if (top >= 0)
            {
                return 0;
            }

            int first = (-top) / RowHeight;
            return first > _paths.Count ? _paths.Count : first;
        }

        #endregion
        #region Row Pool & Binding
        /// <summary>
        /// Creates one reusable row of controls and wires its input.
        /// </summary>
        private void AddPoolRow()
        {
            var row = new RowControls
            {
                Number = new Label
                {
                    AutoSize = false,
                    TextAlign = ContentAlignment.MiddleRight,
                    Font = _boldFont
                },
                Name = new Label
                {
                    AutoSize = false,
                    AutoEllipsis = true,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Font = _boldFont
                },
                Path = new Label { AutoSize = false, AutoEllipsis = true, ForeColor = SystemColors.GrayText },
                Box = new TextBox { AutoSize = false },
                Search = new Button { Text = "Search", FlatStyle = FlatStyle.System },
                Status = new Label
                {
                    AutoSize = false,
                    TextAlign = ContentAlignment.MiddleRight,
                    ForeColor = SystemColors.GrayText
                }
            };

            // A pooled row shows different containers over time, so the handlers read the bound index instead of
            // capturing one.
            row.Box.TextChanged += (sender, args) =>
            {
                if (row.BoundIndex >= 0)
                {
                    _values[row.BoundIndex] = row.Box.Text;
                }
            };

            row.Search.Click += (sender, args) =>
            {
                if (row.BoundIndex >= 0)
                {
                    SearchRow(row.BoundIndex);
                }
            };

            _pool.Add(row);
            _canvas.Controls.Add(row.Number);
            _canvas.Controls.Add(row.Name);
            _canvas.Controls.Add(row.Status);
            _canvas.Controls.Add(row.Path);
            _canvas.Controls.Add(row.Box);
            _canvas.Controls.Add(row.Search);
        }

        /// <summary>
        /// Points the row pool at the containers starting at the given index.
        /// </summary>
        /// <param name="first">First container to show.</param>
        private void RebindRows(int first)
        {
            if (first == _firstVisible)
            {
                return;
            }

            _firstVisible = first;
            int width = _canvas.Width;

            // Moving and refilling the pooled rows is one batch: letting each control run its own layout pass would
            // multiply the cost of every scroll step.
            _canvas.SuspendLayout();

            for (int i = 0; i < _pool.Count; i++)
            {
                int index = first + i;
                RowControls row = _pool[i];

                if (index < 0 || index >= _paths.Count)
                {
                    row.BoundIndex = -1;
                    row.SetVisible(false);
                    continue;
                }

                SetRowBounds(row, (index * RowHeight) + TopMargin, width);

                // The index is stored before the text is assigned: the assignment raises TextChanged, which writes
                // the value back through that index.
                row.BoundIndex = index;
                row.Number.Text = (index + 1).ToString(CultureInfo.InvariantCulture) + ".";
                row.Name.Text = Path.GetFileName(_paths[index]);
                row.Path.Text = Path.GetDirectoryName(_paths[index]) ?? string.Empty;
                row.Box.Text = _values[index];
                row.Status.Text = _statusText[index];

                if (row.Status.ForeColor != _statusColors[index])
                {
                    row.Status.ForeColor = _statusColors[index];
                }

                // Visibility only changes at the ends of the list; skipping the redundant toggles keeps scrolling
                // from redrawing every row on each step.
                if (!row.Name.Visible)
                {
                    row.SetVisible(true);
                }
            }

            _canvas.ResumeLayout(false);
        }

        /// <summary>
        /// Places one row from the current canvas width, so nothing ever needs a horizontal scrollbar.
        /// </summary>
        /// <param name="row">Row to place.</param>
        /// <param name="top">Top edge inside the canvas.</param>
        /// <param name="width">Canvas width.</param>
        private static void SetRowBounds(RowControls row, int top, int width)
        {
            // Three columns: the number, everything describing the container, then the search button.
            int numberLeft = RowPadding;
            int middleLeft = numberLeft + NumberWidth;
            int middleWidth = Math.Max(160, width - middleLeft - RowPadding);

            int nameWidth = Math.Max(120, middleWidth - StatusWidth - RowPadding);
            int boxWidth = Math.Max(120, middleWidth - SearchButtonWidth - RowPadding);

            row.Number.SetBounds(numberLeft, top, NumberWidth, 18);
            row.Name.SetBounds(middleLeft, top, nameWidth, 18);
            row.Status.SetBounds(middleLeft + middleWidth - StatusWidth, top, StatusWidth, 18);
            row.Path.SetBounds(middleLeft, top + 19, middleWidth, 16);
            row.Box.SetBounds(middleLeft, top + 40, boxWidth, 24);
            row.Search.SetBounds(middleLeft + middleWidth - SearchButtonWidth, top + 39, SearchButtonWidth, 26);
        }

        /// <summary>
        /// Returns the pooled row currently showing a container, if any.
        /// </summary>
        /// <param name="index">Container index.</param>
        /// <returns>The row, or <c>null</c> when the container is scrolled out of view.</returns>
        private RowControls FindBoundRow(int index)
        {
            foreach (RowControls row in _pool)
            {
                if (row.BoundIndex == index)
                {
                    return row;
                }
            }

            return null;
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
            for (int i = 0; i < _values.Length; i++)
            {
                if (_values[i].Trim().Length == 0)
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

                SetRowStatus(index, "searching...", SystemColors.ControlText);

                string keyword;
                bool found = Utilities.TryFindKeyword(_paths[index], out keyword);

                lock (_queueLock)
                {
                    _queued.Remove(index);
                }

                if (found)
                {
                    SetRowStatus(index, "found", Color.ForestGreen);
                    Post(() =>
                    {
                        _values[index] = keyword;

                        RowControls row = FindBoundRow(index);
                        if (row != null)
                        {
                            row.Box.Text = keyword;
                        }
                    });
                }
                else
                {
                    SetRowStatus(index, "not found", Color.Firebrick);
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
        /// Stores a row outcome and shows it when that row is on screen.
        /// </summary>
        /// <param name="index">Container index.</param>
        /// <param name="text">Outcome text.</param>
        /// <param name="color">Outcome colour.</param>
        private void SetRowStatus(int index, string text, Color color)
        {
            Post(() =>
            {
                _statusText[index] = text;
                _statusColors[index] = color;

                RowControls row = FindBoundRow(index);
                if (row != null)
                {
                    row.Status.Text = text;
                    row.Status.ForeColor = color;
                }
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
            for (int i = 0; i < _values.Length; i++)
            {
                string value = _values[i].Trim();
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
