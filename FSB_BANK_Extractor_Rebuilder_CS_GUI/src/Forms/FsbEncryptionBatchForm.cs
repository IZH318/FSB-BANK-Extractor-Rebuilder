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
 *  - Last Update: 2026-11-14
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

        /// <summary>Left offset of the number column.</summary>
        private const int NumberLeft = 4;

        /// <summary>Gap between the number column and the column that describes the container.</summary>
        private const int NumberGap = 6;

        /// <summary>Width reserved for the search outcome on the first line.</summary>
        private const int StatusWidth = 110;

        /// <summary>Width of a button at its default designer size.</summary>
        private const int DefaultButtonWidth = 75;

        /// <summary>Height of a button at its default designer size.</summary>
        private const int DefaultButtonHeight = 23;

        /// <summary>Gap between the two buttons of a row.</summary>
        private const int ButtonGap = 6;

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
            public Button Check;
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
                Check.Visible = visible;
                Status.Visible = visible;
            }
        }

        /// <summary>
        /// One unit of background work: either a search for the game's key or a check of a keyword the user typed.
        /// </summary>
        private struct Job
        {
            public int Index;
            public bool Verify;
            public string Keyword;

            /// <summary>
            /// Gets the identity of this job's slot in the queue: one row can hold a pending search and a pending
            /// check at the same time, so the row index alone would drop the second request.
            /// </summary>
            public (int Index, bool Verify) Key
            {
                get { return (Index, Verify); }
            }
        }

        /// <summary>
        /// What a row is currently reporting. The visible wording is derived from this, so nothing has to compare
        /// display strings to decide whether a container already has a working keyword.
        /// </summary>
        private enum RowOutcome
        {
            /// <summary>Nothing has been reported for the container yet.</summary>
            None,

            /// <summary>Check was pressed with an empty box.</summary>
            MissingKeyword,

            /// <summary>The search is running inside the container.</summary>
            Searching,

            /// <summary>The search moved on to the containing folder.</summary>
            SearchingFolder,

            /// <summary>No key was found for the container.</summary>
            NotFound,

            /// <summary>A search produced a working keyword.</summary>
            Found,

            /// <summary>A keyword is being tested.</summary>
            Checking,

            /// <summary>The keyword opens the container.</summary>
            Valid,

            /// <summary>The keyword does not open the container.</summary>
            Invalid,

            /// <summary>The user's keyword was left alone because the box already held one.</summary>
            KeywordKept,

            /// <summary>The same request for the same container is already waiting in the queue.</summary>
            AlreadyQueued,

            /// <summary>The background work threw.</summary>
            Failed
        }

        #endregion
        #region Form State & Result
        /// <summary>Containers shown in the list.</summary>
        private readonly List<string> _paths;

        /// <summary>Keyword typed for each container.</summary>
        private readonly string[] _values;

        /// <summary>Current outcome of each container, which decides both its wording and its solved state.</summary>
        private readonly RowOutcome[] _outcomes;

        /// <summary>Search outcome text of each container.</summary>
        private readonly string[] _statusText;

        /// <summary>Whether each container already has a working keyword.</summary>
        private readonly bool[] _solved;

        /// <summary>Strip that shows how many containers are solved.</summary>
        private readonly Label _summary;

        /// <summary>Panel holding one label per header line, so the line gap can be set explicitly.</summary>
        private readonly Panel _headerPanel;

        /// <summary>Search outcome colour of each container.</summary>
        private readonly Color[] _statusColors;

        /// <summary>Row controls available for reuse; only the on-screen ones are bound.</summary>
        private readonly List<RowControls> _pool = new List<RowControls>();

        /// <summary>Work waiting for the worker threads, guarded by <see cref="_queueLock"/>.</summary>
        private readonly Queue<Job> _queue = new Queue<Job>();

        /// <summary>Rows already queued, so a second click does not duplicate work.</summary>
        private readonly HashSet<(int Index, bool Verify)> _queued = new HashSet<(int Index, bool Verify)>();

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

        /// <summary>Font used for the row number and the file name.</summary>
        private readonly Font _boldFont;

        /// <summary>Width of the number column, sized for the longest index in the list.</summary>
        private readonly int _numberColumnWidth;

        /// <summary>Height of a single text line, measured so the number and the file name are never clipped.</summary>
        private readonly int _lineHeight;

        /// <summary>Index of the first container currently bound, or -1 when nothing is bound.</summary>
        private int _firstVisible = -1;

        /// <summary>Guards against re-entering the layout while a panel reports a size change.</summary>
        private bool _layingOut;

        /// <summary>Whether the worker pool is draining the queue.</summary>
        private bool _workerRunning;

        /// <summary>How many worker threads are still draining the queue.</summary>
        private int _activeWorkers;

        /// <summary>Set when the dialog closes, so the worker stops touching the controls.</summary>
        private volatile bool _stopped;

        /// <summary>Whether the automatic pass has already shown its no-key guidance.</summary>
        private int _batchHelpShown;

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
            _outcomes = new RowOutcome[_paths.Count];
            _statusText = new string[_paths.Count];
            _statusColors = new Color[_paths.Count];
            _solved = new bool[_paths.Count];

            for (int i = 0; i < _paths.Count; i++)
            {
                _values[i] = string.Empty;
                _outcomes[i] = RowOutcome.None;
                _statusText[i] = string.Empty;
                _statusColors[i] = SystemColors.GrayText;
            }

            bool retry = rejected != null && rejected.Count > 0;
            _boldFont = new Font(Font, FontStyle.Bold);

            // The number column and the first text line are sized from the actual font and the highest index, so a
            // list of a hundred or more rows does not clip "100." and the number lines up with the file name.
            string widestNumber = Math.Max(1, _paths.Count).ToString(CultureInfo.InvariantCulture) + ".";
            _numberColumnWidth = Math.Max(20, TextRenderer.MeasureText(widestNumber, _boldFont).Width + 6);
            _lineHeight = Math.Max(16, TextRenderer.MeasureText("Ag", _boldFont).Height);

            Text = retry ? "These files could not be opened" : "Encrypted files";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(620, 420);
            ClientSize = new Size(780, 500);
            ShowInTaskbar = false;

            _headerPanel = new Panel { Dock = DockStyle.Top };

            const int LineSpacing = 2;
            const int IndentStep = 14;
            int lineTop = 10;
            bool isTitle = true;

            foreach (string rawLine in BuildHeaderText(retry).Replace("\r\n", "\n").Split('\n'))
            {
                string line = rawLine.TrimEnd();
                int indent = 0;
                while (indent < line.Length && line[indent] == ' ')
                {
                    indent++;
                }

                string text = line.TrimStart();

                // Three levels only: the headline, the bullets, and the detail line that belongs to a bullet. The
                // number of leading spaces in the source picks the level, so the detail line sits exactly two steps
                // in from the headline instead of wherever its space count happened to land.
                int level = indent >= 12 ? 2 : (indent >= 4 ? 1 : 0);
                int left = 12 + (level * IndentStep);

                // The headline keeps its count bold while the rest of that sentence stays regular.
                int split = isTitle ? text.IndexOf(" — ", StringComparison.Ordinal) : -1;
                if (split > 0)
                {
                    var strong = new Label
                    {
                        AutoSize = true,
                        Font = _boldFont,
                        Text = text.Substring(0, split),
                        Left = left,
                        Top = lineTop
                    };

                    var rest = new Label
                    {
                        AutoSize = true,
                        Font = Font,
                        Text = text.Substring(split),
                        Left = left + strong.PreferredWidth,
                        Top = lineTop
                    };

                    _headerPanel.Controls.Add(strong);
                    _headerPanel.Controls.Add(rest);
                }
                else
                {
                    var lineLabel = new Label
                    {
                        AutoSize = true,
                        Font = Font,
                        Text = text,
                        Left = left,
                        Top = lineTop
                    };

                    _headerPanel.Controls.Add(lineLabel);
                }

                isTitle = false;
                lineTop += Font.Height + LineSpacing;
            }

            _headerPanel.Height = lineTop + 4;

            _summary = new Label
            {
                Dock = DockStyle.Top,
                Height = 34,
                Padding = new Padding(12, 10, 12, 4),
                Font = _boldFont,
                Text = "Solved 0 / " + _paths.Count + "   ·   Remaining " + _paths.Count
            };

            // The container list is a vertically scrolling panel: the canvas inside it supplies the scroll range,
            // and every row is laid out from the current panel width so no horizontal scrollbar is needed.
            _rowPanel = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BorderStyle = BorderStyle.FixedSingle
            };

            _canvas = new Panel { Location = new Point(0, 0) };
            _rowPanel.Controls.Add(_canvas);

            _searchAll = new Button
            {
                Text = "Search All Automatically",
                FlatStyle = FlatStyle.System
            };
            _searchAll.Click += (sender, args) => SearchAll();
            ApplyDefaultButtonSize(_searchAll);

            _ok = new Button
            {
                Text = "OK",
                FlatStyle = FlatStyle.System
            };
            _ok.Click += (sender, args) => Accept();
            ApplyDefaultButtonSize(_ok);

            _cancel = new Button
            {
                Text = "Cancel",
                FlatStyle = FlatStyle.System,
                DialogResult = DialogResult.Cancel
            };
            ApplyDefaultButtonSize(_cancel);

            _buttonPanel = new Panel { Dock = DockStyle.Bottom, Height = DefaultButtonHeight + 18 };

            _buttonPanel.Controls.Add(_searchAll);
            _buttonPanel.Controls.Add(_ok);
            _buttonPanel.Controls.Add(_cancel);

            AcceptButton = _ok;
            CancelButton = _cancel;

            ApplyAccessibility();

            Controls.Add(_rowPanel);
            Controls.Add(_buttonPanel);
            Controls.Add(_summary);
            Controls.Add(_headerPanel);

            RebuildLayout();
            LayoutButtons();

            Shown += (sender, args) => SearchAll();

            _rowPanel.Scroll += (sender, args) => RebindRows(FirstVisibleRow());

            // The canvas is what actually moves when the panel scrolls, so it rebinds as soon as the new position
            // is applied - the Scroll event alone can arrive before the offset is current, which would leave the
            // rows showing the previous window of containers.
            _canvas.LocationChanged += (sender, args) => RebindRows(FirstVisibleRow());

            _rowPanel.ClientSizeChanged += (sender, args) => RebuildLayout();
            _buttonPanel.ClientSizeChanged += (sender, args) => LayoutButtons();
        }

        #endregion
        #region Accessibility Text
        /// <summary>
        /// Gives the dialog and the controls it builds in code the names and descriptions assistive technology reads
        /// out. Nothing in this form comes from the designer, so every one of them has to be set here.
        /// </summary>
        private void ApplyAccessibility()
        {
            AccessibleName = "Encrypted files";
            AccessibleDescription = "One keyword per encrypted container, with a per-row check and search.";

            _summary.AccessibleName = "Progress";
            _summary.AccessibleDescription = "Number of containers that already have a working keyword.";
            _rowPanel.AccessibleName = "Container list";
            _rowPanel.AccessibleDescription = "Scrollable list of encrypted containers and their keyword boxes.";

            _searchAll.AccessibleName = "Search all automatically";
            _searchAll.AccessibleDescription = "Looks for the game's own key for every row whose keyword box is empty.";
            _ok.AccessibleName = "OK";
            _ok.AccessibleDescription = "Accepts the keywords and closes the dialog.";
            _cancel.AccessibleName = "Cancel";
            _cancel.AccessibleDescription = "Closes the dialog without accepting any keyword.";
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
                    + "    •  Check — tests the keyword you type." + Environment.NewLine
                    + "    •  Search — looks for the game's own key." + Environment.NewLine
                    + "    •  Rows left empty are skipped.";
            }

            // Each line becomes its own label so the gap between lines can be set explicitly; a single wrapped label
            // always draws with the font's tight line pitch.
            return count + " encrypted file(s) were found — one keyword per file." + Environment.NewLine
                + "    •  Check  — tests the keyword you type." + Environment.NewLine
                + "    •  Search — tries the file, then its folder and subfolders." + Environment.NewLine
                + "    •  Empty rows are skipped; the first working keyword is reused for the rest." + Environment.NewLine
                + "    •  If every file fails, load the whole game folder:" + Environment.NewLine
                + "            File > Open Folder... (Ctrl+Shift+O), or drag the folder into the window.";
        }

        /// <summary>
        /// Refreshes the solved counter strip.
        /// </summary>
        private void UpdateSummary()
        {
            int solved = 0;
            for (int i = 0; i < _solved.Length; i++)
            {
                if (_solved[i])
                {
                    solved++;
                }
            }

            _summary.Text = "Solved " + solved + " / " + _paths.Count
                + "   ·   Remaining " + (_paths.Count - solved);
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

                bool needsRebind = _firstVisible < 0;

                // The extra rows cover the partially scrolled rows at the top and bottom; keeping the pool
                // small keeps the number of controls - and so the cost of every resize step - low.
                int needed = Math.Max(1, (_rowPanel.ClientSize.Height / RowHeight) + 2);
                while (_pool.Count < needed)
                {
                    AddPoolRow();
                    needsRebind = true;
                }

                if (_canvas.Size != size)
                {
                    _canvas.Size = size;
                }

                if (needsRebind)
                {
                    _firstVisible = -1;
                    RebindRows(FirstVisibleRow());
                }
                else
                {
                    // Only the width moved, so the rows just take their new bounds and keep their text: refilling
                    // every row on each resize message is what makes a window drag stutter.
                    RelayoutBoundRows(width);
                }

                // The panel computed its scrollbars from the previous canvas width while it was resizing, which
                // shows a horizontal one for a frame; asking it to lay out again settles that immediately.
                _rowPanel.PerformLayout();
            }
            finally
            {
                _layingOut = false;
            }
        }

        /// <summary>
        /// Gives the rows that are on screen their new bounds without touching their content.
        /// </summary>
        /// <param name="width">Canvas width.</param>
        private void RelayoutBoundRows(int width)
        {
            _canvas.SuspendLayout();

            foreach (RowControls row in _pool)
            {
                if (row.BoundIndex >= 0)
                {
                    SetRowBounds(row, (row.BoundIndex * RowHeight) + TopMargin, width);
                }
            }

            _canvas.ResumeLayout(false);
        }

        /// <summary>
        /// Gives a button its default designer size, widening it only when the caption would be clipped.
        /// </summary>
        /// <param name="button">Button to size.</param>
        private static void ApplyDefaultButtonSize(Button button)
        {
            int captionWidth = TextRenderer.MeasureText(button.Text, button.Font).Width + 20;

            button.Size = new Size(Math.Max(DefaultButtonWidth, captionWidth), DefaultButtonHeight);
        }

        /// <summary>
        /// Keeps the buttons aligned with the current window width.
        /// </summary>
        private void LayoutButtons()
        {
            int width = _buttonPanel.ClientSize.Width;
            int middle = _buttonPanel.ClientSize.Height / 2;

            _searchAll.Location = new Point(12, Math.Max(0, middle - (_searchAll.Height / 2)));
            _cancel.Location = new Point(
                Math.Max(12, width - _cancel.Width - 12), Math.Max(0, middle - (_cancel.Height / 2)));
            _ok.Location = new Point(
                Math.Max(12, _cancel.Left - _ok.Width - 8), Math.Max(0, middle - (_ok.Height / 2)));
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

            // The last row is the highest index the list holds: returning the count itself named a row that does not
            // exist, and the rebind then hid every pooled row for a frame at the bottom of the list.
            int first = (-top) / RowHeight;
            return Math.Max(0, Math.Min(first, _paths.Count - 1));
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
                Check = new Button { Text = "Check", FlatStyle = FlatStyle.System },
                Status = new Label
                {
                    AutoSize = false,
                    TextAlign = ContentAlignment.MiddleRight,
                    Font = _boldFont,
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

            // The box is single line, and AcceptButton would otherwise take Enter away from it and close the dialog
            // while the user was still typing. Ctrl+Enter keeps a keyboard route to OK.
            row.Box.KeyDown += (sender, args) =>
            {
                if (args.KeyCode != System.Windows.Forms.Keys.Enter)
                {
                    return;
                }

                // Swallowed in both cases so the dialog's accept button never sees the key.
                args.SuppressKeyPress = true;

                if ((args.Modifiers & System.Windows.Forms.Keys.Control) == System.Windows.Forms.Keys.Control)
                {
                    Accept();
                }
            };

            // The descriptions are fixed; the names follow the container the row currently shows and are assigned
            // when the row is bound.
            row.Box.AccessibleDescription = "Keyword for the container named by the labels of the same row.";
            row.Search.AccessibleName = "Search for the game's key";
            row.Search.AccessibleDescription = "Looks for the game's own key for this container.";
            row.Check.AccessibleName = "Check the typed keyword";
            row.Check.AccessibleDescription = "Tests the keyword typed in this row.";

            row.Search.Click += (sender, args) =>
            {
                if (row.BoundIndex >= 0)
                {
                    SearchRow(row.BoundIndex);
                }
            };

            // Check verifies what the user typed instead of looking for the key, so a keyword can be tried on the
            // spot without closing the dialog and re-running the analysis.
            row.Check.Click += (sender, args) =>
            {
                if (row.BoundIndex >= 0)
                {
                    CheckRow(row.BoundIndex, row.Box.Text.Trim());
                }
            };

            ApplyDefaultButtonSize(row.Search);
            ApplyDefaultButtonSize(row.Check);
            _pool.Add(row);
            _canvas.Controls.Add(row.Number);
            _canvas.Controls.Add(row.Name);
            _canvas.Controls.Add(row.Status);
            _canvas.Controls.Add(row.Path);
            _canvas.Controls.Add(row.Box);
            _canvas.Controls.Add(row.Search);
            _canvas.Controls.Add(row.Check);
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

            // A pooled box can hold the keyboard focus while the list is scrolled. Rebinding moves that control to
            // another container, which used to drop the caret into a field belonging to a different file, so the
            // focus and its selection are taken before the rebind and restored on the slot that shows the same row.
            int focusedIndex = -1;
            int selectionStart = 0;
            int selectionLength = 0;
            foreach (RowControls pooled in _pool)
            {
                if (pooled.Box.Focused)
                {
                    focusedIndex = pooled.BoundIndex;
                    selectionStart = pooled.Box.SelectionStart;
                    selectionLength = pooled.Box.SelectionLength;
                    break;
                }
            }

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

                // A pooled box shows a different container over time, so its name has to follow the row it shows.
                row.Box.AccessibleName = "Keyword for " + row.Name.Text;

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

            RestoreRowFocus(focusedIndex, selectionStart, selectionLength);
        }

        /// <summary>
        /// Returns the keyboard focus to the row that shows a given container after the pool has been rebound.
        /// </summary>
        /// <param name="index">Container whose field had the focus, or -1 when none did.</param>
        /// <param name="selectionStart">Caret position to restore.</param>
        /// <param name="selectionLength">Selection length to restore.</param>
        private void RestoreRowFocus(int index, int selectionStart, int selectionLength)
        {
            if (index < 0)
            {
                return;
            }

            foreach (RowControls row in _pool)
            {
                if (row.BoundIndex != index || !row.Box.Visible)
                {
                    continue;
                }

                row.Box.Focus();

                int start = Math.Max(0, Math.Min(selectionStart, row.Box.TextLength));
                row.Box.SelectionStart = start;
                row.Box.SelectionLength = Math.Max(0, Math.Min(selectionLength, row.Box.TextLength - start));
                return;
            }

            // The container scrolled out of view. Its keyword is kept in the value array, but the keyboard must not
            // stay in a field that now belongs to a different container.
            ActiveControl = null;
        }

        /// <summary>
        /// Places one row from the current canvas width, so nothing ever needs a horizontal scrollbar.
        /// </summary>
        /// <param name="row">Row to place.</param>
        /// <param name="top">Top edge inside the canvas.</param>
        /// <param name="width">Canvas width.</param>
        private void SetRowBounds(RowControls row, int top, int width)
        {
            // Three columns: the number, everything describing the container, then the search button.
            int middleLeft = NumberLeft + _numberColumnWidth + NumberGap;
            int middleWidth = Math.Max(160, width - middleLeft - RowPadding);

            int nameWidth = Math.Max(120, middleWidth - StatusWidth - RowPadding);
            int buttonsWidth = row.Search.Width + ButtonGap + row.Check.Width;
            int boxWidth = Math.Max(120, middleWidth - buttonsWidth - RowPadding);

            int pathTop = top + _lineHeight + 1;
            int actionTop = pathTop + 16 + 5;

            row.Number.SetBounds(NumberLeft, top, _numberColumnWidth, _lineHeight);
            row.Name.SetBounds(middleLeft, top, nameWidth, _lineHeight);
            row.Status.SetBounds(middleLeft + middleWidth - StatusWidth, top, StatusWidth, _lineHeight);
            row.Path.SetBounds(middleLeft, pathTop, middleWidth, 16);
            row.Box.SetBounds(middleLeft, actionTop, boxWidth, DefaultButtonHeight);
            row.Check.SetBounds(
                middleLeft + middleWidth - row.Check.Width, actionTop, row.Check.Width, DefaultButtonHeight);
            row.Search.SetBounds(
                row.Check.Left - ButtonGap - row.Search.Width, actionTop, row.Search.Width, DefaultButtonHeight);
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
            // The automatic pass leaves a filled row alone, because the keyword in it is the user's. A per-row Search
            // has to behave the same way: overwriting what was typed without asking discarded their input.
            if (_values[index].Trim().Length > 0)
            {
                SetRowOutcome(index, RowOutcome.KeywordKept);
                return;
            }

            Enqueue(new Job { Index = index });
        }

        /// <summary>
        /// Queues a check of the keyword the user typed for one row.
        /// </summary>
        /// <param name="index">Row to check.</param>
        /// <param name="keyword">Keyword to try.</param>
        private void CheckRow(int index, string keyword)
        {
            if (string.IsNullOrEmpty(keyword))
            {
                SetRowOutcome(index, RowOutcome.MissingKeyword);
                return;
            }

            Enqueue(new Job { Index = index, Verify = true, Keyword = keyword });
        }

        /// <summary>
        /// Adds one unit of work to the queue and makes sure the worker is running.
        /// </summary>
        /// <param name="job">Work to queue.</param>
        private void Enqueue(Job job)
        {
            bool alreadyQueued;

            lock (_queueLock)
            {
                // The row and the kind of work together identify the queue slot: a search and a check for the same
                // row are two independent requests, and keying on the row alone silently dropped whichever of the
                // two was clicked second.
                alreadyQueued = !_queued.Add(job.Key);

                if (alreadyQueued)
                {
                    // The request is already waiting, so the click only has an effect if the row says so.
                }
                else if (_stopped)
                {
                    _queued.Remove(job.Key);
                    return;
                }
                else
                {
                    _queue.Enqueue(job);
                }
            }

            if (alreadyQueued)
            {
                SetRowOutcome(job.Index, RowOutcome.AlreadyQueued);
                return;
            }

            StartWorker();
        }

        /// <summary>
        /// Queues every row that still has no keyword for the background search.
        /// </summary>
        private void SearchAll()
        {
            int queued = 0;
            for (int i = 0; i < _values.Length; i++)
            {
                if (_values[i].Trim().Length == 0)
                {
                    SearchRow(i);
                    queued++;
                }
            }

            if (queued > 0)
            {
                WatchBatchCompletion();
            }
        }

        /// <summary>
        /// Shows the game-folder guidance once the automatic pass has finished without opening anything.
        /// </summary>
        private void WatchBatchCompletion()
        {
            Task.Run(async () =>
            {
                while (true)
                {
                    await Task.Delay(100);

                    bool busy;
                    lock (_queueLock)
                    {
                        busy = _stopped || (_activeWorkers > 0 || _queue.Count > 0);
                    }

                    if (!busy)
                    {
                        break;
                    }

                    if (_stopped)
                    {
                        return;
                    }
                }

                Post(() =>
                {
                    if (_stopped || System.Threading.Interlocked.Exchange(ref _batchHelpShown, 1) != 0)
                    {
                        return;
                    }

                    for (int i = 0; i < _solved.Length; i++)
                    {
                        if (_solved[i])
                        {
                            return;
                        }
                    }

                    Utilities.ShowEncryptionHelp(_paths.Count > 0 ? _paths[0] : null);
                });
            });
        }

        /// <summary>
        /// Starts the worker threads when they are not already draining the queue.
        /// </summary>
        private void StartWorker()
        {
            // Every search is dominated by decrypting and by walking the game files, which are independent per row,
            // so the queue is drained by one worker per core (capped, since more than that only adds contention).
            int workers = Math.Max(1, Math.Min(Environment.ProcessorCount, 8));

            lock (_queueLock)
            {
                if (_workerRunning || _stopped)
                {
                    return;
                }

                _workerRunning = true;
                _activeWorkers = workers;
            }

            for (int i = 0; i < workers; i++)
            {
                Task.Run((Action)WorkerLoop);
            }
        }

        /// <summary>
        /// Runs queued search and verification jobs, one at a time per worker.
        /// </summary>
        private void WorkerLoop()
        {
            while (true)
            {
                Job job;
                lock (_queueLock)
                {
                    if (_stopped || _queue.Count == 0)
                    {
                        _activeWorkers--;
                        if (_activeWorkers <= 0)
                        {
                            _workerRunning = false;
                        }

                        return;
                    }

                    job = _queue.Dequeue();
                }

                try
                {
                    if (job.Verify)
                    {
                        RunVerification(job);
                    }
                    else
                    {
                        RunSearch(job.Index);
                    }
                }
                catch (Exception ex)
                {
                    // Without this catch an exception escaped the thread pool task and left the worker count raised:
                    // _workerRunning stayed true, StartWorker returned early on every later click and the dialog
                    // silently stopped responding to Search and Check for the rest of its life.
                    SetRowOutcome(job.Index, RowOutcome.Failed, "error: " + ex.Message, Color.Firebrick);
                }
                finally
                {
                    lock (_queueLock)
                    {
                        _queued.Remove(job.Key);
                    }
                }
            }
        }

        #endregion
        #region Search & Verification Runs
        /// <summary>
        /// Looks for the key the game itself carries for one container.
        /// </summary>
        /// <param name="index">Container to search for.</param>
        private void RunSearch(int index)
        {
            SetRowOutcome(index, RowOutcome.Searching);

            string keyword;
            bool found = Utilities.TryFindKeyword(_paths[index], out keyword);

            if (!found)
            {
                // File-internal candidates failed. The next stage is the containing folder and its subfolders.
                SetRowOutcome(index, RowOutcome.SearchingFolder);
                found = Utilities.TryFindKeywordWithFolder(_paths[index], out keyword);
            }

            if (!found)
            {
                SetRowOutcome(index, RowOutcome.NotFound);
                return;
            }

            SetRowOutcome(index, RowOutcome.Found);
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

        /// <summary>
        /// Tries the keyword the user typed against one container.
        /// </summary>
        /// <param name="job">Verification to run.</param>
        private void RunVerification(Job job)
        {
            SetRowOutcome(job.Index, RowOutcome.Checking);

            string decrypted;
            bool valid = Utilities.TryDecryptFsbFile(_paths[job.Index], job.Keyword, out decrypted);

            SetRowOutcome(job.Index, valid ? RowOutcome.Valid : RowOutcome.Invalid);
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
        /// <param name="outcome">Outcome to record.</param>
        private void SetRowOutcome(int index, RowOutcome outcome)
        {
            DescribeOutcome(outcome, out string text, out Color color);
            SetRowOutcome(index, outcome, text, color);
        }

        /// <summary>
        /// Stores a row outcome with wording that depends on more than the outcome alone, such as a failure message.
        /// </summary>
        /// <param name="index">Container index.</param>
        /// <param name="outcome">Outcome to record.</param>
        /// <param name="text">Outcome text.</param>
        /// <param name="color">Outcome colour.</param>
        private void SetRowOutcome(int index, RowOutcome outcome, string text, Color color)
        {
            Post(() =>
            {
                _outcomes[index] = outcome;
                _statusText[index] = text;
                _statusColors[index] = color;

                // The solved state comes from the outcome, never from the wording: comparing the displayed text made
                // any later rewording of a message silently change which containers counted as solved.
                _solved[index] = outcome == RowOutcome.Found || outcome == RowOutcome.Valid;

                RowControls row = FindBoundRow(index);
                if (row != null)
                {
                    row.Status.Text = text;
                    row.Status.ForeColor = color;
                }

                UpdateSummary();
            });
        }

        /// <summary>
        /// Returns the wording and colour a row shows for an outcome.
        /// </summary>
        /// <param name="outcome">Outcome to describe.</param>
        /// <param name="text">Receives the outcome text.</param>
        /// <param name="color">Receives the outcome colour.</param>
        private static void DescribeOutcome(RowOutcome outcome, out string text, out Color color)
        {
            switch (outcome)
            {
                case RowOutcome.MissingKeyword:
                    text = "enter a keyword";
                    color = SystemColors.GrayText;
                    break;
                case RowOutcome.Searching:
                    text = "searching...";
                    color = SystemColors.ControlText;
                    break;
                case RowOutcome.SearchingFolder:
                    text = "searching folder...";
                    color = SystemColors.ControlText;
                    break;
                case RowOutcome.NotFound:
                    text = "not found";
                    color = Color.Firebrick;
                    break;
                case RowOutcome.Found:
                    text = "found";
                    color = Color.ForestGreen;
                    break;
                case RowOutcome.Checking:
                    text = "checking...";
                    color = SystemColors.ControlText;
                    break;
                case RowOutcome.Valid:
                    text = "valid";
                    color = Color.ForestGreen;
                    break;
                case RowOutcome.Invalid:
                    text = "invalid";
                    color = Color.Firebrick;
                    break;
                case RowOutcome.KeywordKept:
                    text = "keyword kept";
                    color = SystemColors.ControlText;
                    break;
                case RowOutcome.AlreadyQueued:
                    text = "already queued";
                    color = SystemColors.ControlText;
                    break;
                case RowOutcome.Failed:
                    text = "error";
                    color = Color.Firebrick;
                    break;
                default:
                    text = string.Empty;
                    color = SystemColors.GrayText;
                    break;
            }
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
            // Every non-empty box is handed back, including one the user typed but never checked or that failed its
            // check. Closing silently would present an unverified keyword as if it had been proven to work.
            int unverified = 0;
            for (int i = 0; i < _values.Length; i++)
            {
                if (_values[i].Trim().Length > 0 && !_solved[i])
                {
                    unverified++;
                }
            }

            if (unverified > 0)
            {
                string question = unverified + " keyword(s) not verified.\n\n"
                    + "Those files may fail to open. Accept the keywords anyway?";
                if (MessageBox.Show(question, "Unverified Keywords", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.No)
                {
                    return;
                }
            }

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

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // The bold font belongs to this form alone and no control owns it. It is released here rather than in
                // OnFormClosing, which runs while the window still exists: the pooled labels and the summary strip
                // keep painting with it during the close, and a disposed font drew garbage.
                _boldFont?.Dispose();
            }

            base.Dispose(disposing);
        }
        #endregion
    }
}
