/**
 * @file SearchController.cs
 * @brief Manages the user interface logic for the search functionality.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This class encapsulates the logic for real-time search within the application. It decouples search-related
 * responsibilities from the main form, handling user input, debouncing, asynchronous searching, and updating
 * the search results view. This approach improves code organization and maintains UI responsiveness.
 *
 * Key Features:
 *  - Decoupled Logic: Isolates search functionality from the main UI form.
 *  - Debounced Input: Uses a timer to delay search execution, preventing performance issues from rapid typing.
 *  - Asynchronous Searching: Performs search operations on a background thread to keep the UI responsive.
 *  - UI State Management: Toggles visibility between the main TreeView and the search results ListView.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Last Update: 2025-12-18
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Manages the search functionality, including input handling, debouncing, and results display.
    /// </summary>
    public class SearchController : IDisposable
    {
        #region 1. Fields & State

        /// <summary>
        /// The TextBox control where the user enters search queries.
        /// </summary>
        private readonly TextBox _searchBox;

        /// <summary>
        /// The ListView control used to display search results.
        /// </summary>
        private readonly ListView _searchResultsView;

        /// <summary>
        /// The main TreeView control, which is hidden when search results are shown.
        /// </summary>
        private readonly TreeView _mainTreeView;

        /// <summary>
        /// The ToolStripStatusLabel control for displaying status messages during search.
        /// </summary>
        private readonly ToolStripStatusLabel _statusLabel;

        /// <summary>
        /// The ToolStripProgressBar control for indicating search progress.
        /// </summary>
        private readonly ToolStripProgressBar _progressBar;

        /// <summary>
        /// A timer to debounce user input, delaying search execution to improve performance.
        /// </summary>
        private readonly System.Windows.Forms.Timer _debounceTimer;

        /// <summary>
        /// The complete list of original TreeNodes that serves as the data source for searching.
        /// </summary>
        private List<TreeNode> _dataSource = new List<TreeNode>();

        #endregion

        #region 2. Initialization & Cleanup

        /// <summary>
        /// Initializes a new instance of the <see cref="SearchController"/> class.
        /// </summary>
        /// <param name="searchBox">The TextBox control for search input.</param>
        /// <param name="searchResultsView">The ListView for displaying results.</param>
        /// <param name="mainTreeView">The main TreeView to be hidden during search.</param>
        /// <param name="statusLabel">The ToolStripStatusLabel for displaying status messages.</param>
        /// <param name="progressBar">The ToolStripProgressBar for indicating progress.</param>
        public SearchController(TextBox searchBox, ListView searchResultsView, TreeView mainTreeView, ToolStripStatusLabel statusLabel, ToolStripProgressBar progressBar)
        {
            _searchBox = searchBox;
            _searchResultsView = searchResultsView;
            _mainTreeView = mainTreeView;
            _statusLabel = statusLabel;
            _progressBar = progressBar;

            // Initialize the debounce timer with a 500ms interval.
            _debounceTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _debounceTimer.Tick += DebounceTimer_Tick;

            // Subscribe to the TextChanged event to trigger the debounce logic.
            _searchBox.TextChanged += OnSearchTextChanged;
        }

        /// <summary>
        /// Releases resources used by the controller, such as the timer and event handlers.
        /// </summary>
        public void Dispose()
        {
            _debounceTimer.Stop();
            _debounceTimer.Tick -= DebounceTimer_Tick;
            _debounceTimer.Dispose();
            _searchBox.TextChanged -= OnSearchTextChanged;
        }

        #endregion

        #region 3. Public Methods

        /// <summary>
        /// Sets the data source of original tree nodes to be used for searching.
        /// </summary>
        /// <param name="originalNodes">A list of the root TreeNodes from the main view.</param>
        public void SetDataSource(List<TreeNode> originalNodes)
        {
            _dataSource = originalNodes ?? new List<TreeNode>();
        }

        /// <summary>
        /// Clears the search input and resets the UI to its default state.
        /// </summary>
        public void ClearSearch()
        {
            _searchBox.Text = "";

            // Hide the search results and show the main tree view.
            _searchResultsView.Visible = false;
            _mainTreeView.Visible = true;
        }

        #endregion

        #region 4. Event Handlers & Search Logic

        /// <summary>
        /// Handles the TextChanged event of the _searchBox control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private void OnSearchTextChanged(object sender, EventArgs e)
        {
            // Reset and start the debounce timer each time the user types.
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }

        /// <summary>
        /// Handles the Tick event of the _debounceTimer control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="EventArgs"/> instance containing the event data.</param>
        private async void DebounceTimer_Tick(object sender, EventArgs e)
        {
            // Stop the timer and execute the search asynchronously.
            _debounceTimer.Stop();
            await PerformSearchAsync(_searchBox.Text);
        }

        /// <summary>
        /// Performs an asynchronous search based on the provided query and updates the UI.
        /// </summary>
        /// <param name="query">The search string entered by the user.</param>
        private async Task PerformSearchAsync(string query)
        {
            string lowerQuery = query.ToLower();

            // If the query is empty, revert to the main tree view.
            if (string.IsNullOrWhiteSpace(lowerQuery))
            {
                _searchResultsView.Visible = false;
                _mainTreeView.Visible = true;
                _statusLabel.Text = "[READY] Waiting for next operation.";
                _progressBar.Value = 0;
                return;
            }

            // Switch the UI to show the search results view.
            _mainTreeView.Visible = false;
            _searchResultsView.Visible = true;
            _statusLabel.Text = "[SEARCH] Searching for matching items...";
            _progressBar.Style = ProgressBarStyle.Marquee;

            // Clear previous results and configure columns for the new search.
            _searchResultsView.Items.Clear();
            _searchResultsView.Columns.Clear();
            _searchResultsView.Columns.Add("", 20, HorizontalAlignment.Center);
            _searchResultsView.Columns.Add("Name", 220);
            _searchResultsView.Columns.Add("Type", 80);
            _searchResultsView.Columns.Add("Path", 300);

            // Perform the search only if a data source is available.
            if (_dataSource.Count > 0)
            {
                // Execute the recursive search on a background thread to prevent UI freezing.
                List<TreeNode> matchedNodes = await Task.Run(() =>
                {
                    var nodes = new List<TreeNode>();
                    SearchNodesRecursive(_dataSource, lowerQuery, nodes);
                    return nodes;
                });

                _progressBar.Style = ProgressBarStyle.Blocks;
                _progressBar.Value = 0;

                if (matchedNodes.Count > 0)
                {
                    _progressBar.Maximum = matchedNodes.Count;
                    _statusLabel.Text = $"[SEARCH] Found {matchedNodes.Count} items. Populating list...";
                }
                else
                {
                    _statusLabel.Text = "[SEARCH] No matching items found.";
                    _progressBar.Value = 0;
                    return;
                }

                // Update the ListView with the results in batches to avoid freezing.
                _searchResultsView.BeginUpdate();
                var itemsToAdd = new List<ListViewItem>(100);
                const int batchSize = 100;

                for (int i = 0; i < matchedNodes.Count; i++)
                {
                    var node = matchedNodes[i];

                    // Create a new ListViewItem with an empty string for the first column (for the checkbox).
                    ListViewItem item = new ListViewItem("");
                    item.Checked = node.Checked;

                    // Add sub-items for the Name, Type, and Path columns.
                    item.SubItems.Add(node.Text);

                    string type = "Unknown";
                    if (node.Tag is NodeData data)
                    {
                        type = data.Type.ToString();
                    }
                    item.SubItems.Add(type);
                    item.SubItems.Add(node.FullPath);

                    // Store the original TreeNode in the item's Tag for future reference.
                    item.Tag = node;
                    itemsToAdd.Add(item);

                    // Add items in batches and update progress.
                    if (itemsToAdd.Count >= batchSize || i == matchedNodes.Count - 1)
                    {
                        _searchResultsView.Items.AddRange(itemsToAdd.ToArray());
                        itemsToAdd.Clear();

                        _progressBar.Value = i + 1;
                        _statusLabel.Text = $"[SEARCH] Displaying results... ({i + 1}/{matchedNodes.Count})";
                        await Task.Delay(1); // Yield to UI thread to allow repaint.
                    }
                }

                _searchResultsView.EndUpdate();
            }

            _statusLabel.Text = $"[READY] Search complete. {_searchResultsView.Items.Count} items found.";
            _progressBar.Value = 0;
        }

        /// <summary>
        /// Recursively searches a collection of TreeNodes for matches against the search query.
        /// </summary>
        /// <param name="nodes">The collection of TreeNodes to search through.</param>
        /// <param name="query">The lowercased search query.</param>
        /// <param name="results">A list to which matched TreeNodes will be added.</param>
        private void SearchNodesRecursive(IEnumerable<TreeNode> nodes, string query, List<TreeNode> results)
        {
            foreach (TreeNode node in nodes)
            {
                // Check if the node's text contains the search query (case-insensitive).
                if (node.Text.ToLower().Contains(query))
                {
                    results.Add(node);
                }

                // Recursively search through all child nodes.
                if (node.Nodes.Count > 0)
                {
                    SearchNodesRecursive(node.Nodes.Cast<TreeNode>(), query, results);
                }
            }
        }

        #endregion
    }
}