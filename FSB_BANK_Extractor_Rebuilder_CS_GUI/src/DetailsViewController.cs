/**
 * @file DetailsViewController.cs
 * @brief Manages the presentation logic for the details view ListView control.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This class acts as a controller in a pseudo-MVC pattern for WinForms. Its primary responsibility
 * is to decouple the logic for updating the details view from the main form. It receives data objects
 * and formats them for display in the associated ListView control, including grouping related properties.
 *
 * Key Features:
 *  - Decouples UI logic from the main application form.
 *  - Updates the details view based on a selected NodeData object.
 *  - Automatically groups related properties for improved readability.
 *  - Clears the view when no item is selected to prevent stale data display.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-03
 */

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Manages the logic for populating and updating the details ListView.
    /// </summary>
    public class DetailsViewController
    {
        #region Constants

        /// <summary>
        /// Defines the character used to separate a property's name from its value in a string.
        /// Expected format is "PropertyName: PropertyValue".
        /// </summary>
        private const char PROPERTY_SEPARATOR = ':';

        /// <summary>
        /// Limits the string split operation to a maximum of two parts (name and value).
        /// This prevents issues if the property value itself contains a colon.
        /// </summary>
        private const int MAX_SPLIT_PARTS = 2;

        /// <summary>
        /// The indentation a row carries in its "Property" cell. A Details view has no per-item padding, so the
        /// indentation is part of the cell text. It makes the rows read as children of the group header above them
        /// rather than as a table that happens to be split by headers.
        /// </summary>
        private const string ROW_INDENT = "    ";

        #endregion

        #region Fields

        /// <summary>
        /// The ListView control that this controller manages.
        /// </summary>
        private readonly ListView _detailsListView;

        /// <summary>
        /// The lock that serialises native FMOD calls. <see cref="NodeData.GetDetails"/> reads Studio objects and
        /// can run while a background playback thread is calling the same API; both must use this lock.
        /// </summary>
        private readonly object _syncLock;

        /// <summary>
        /// The group instances created for the current selection, keyed by category name. Reusing them keeps the
        /// per-selection repopulation from destroying and re-creating the same headers again.
        /// </summary>
        private readonly Dictionary<string, ListViewGroup> _groups = new Dictionary<string, ListViewGroup>(StringComparer.Ordinal);

        #endregion

        #region Constructor

        /// <summary>
        /// Initializes a new instance of the <see cref="DetailsViewController"/> class.
        /// </summary>
        /// <param name="detailsListView">The ListView control where details will be displayed. Must not be <c>null</c>.</param>
        /// <param name="syncLock">The lock that serialises native FMOD calls. Can be <c>null</c> for non-FMOD data.</param>
        public DetailsViewController(ListView detailsListView, object syncLock = null)
        {
            _detailsListView = detailsListView ?? throw new ArgumentNullException(nameof(detailsListView));
            _syncLock = syncLock;

            // The list is repopulated on every selection, which flickers visibly without double buffering. The
            // property is protected, so it is set through reflection the same way the analyzer window does it.
            typeof(ListView).InvokeMember(
                "DoubleBuffered",
                BindingFlags.SetProperty | BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                _detailsListView,
                new object[] { true });

            // Initialize the ListView state to ensure it starts empty.
            _detailsListView.Items.Clear();
            _detailsListView.Groups.Clear();
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Updates the details view based on the selected <see cref="NodeData"/> object.
        /// </summary>
        /// <param name="selection">The NodeData object containing the data to display. If this value is <c>null</c>, the view is cleared of all items.</param>
        /// <remarks>
        /// This method is designed to be called whenever the selection in the main TreeView changes.
        /// It is safe to call even when the provided node is stale or no longer exists in the tree.
        /// </remarks>
        public void UpdateDetails(NodeData selection)
        {
            // Handle the case where no node is selected by clearing the view.
            // This prevents the user from seeing stale details from a previously selected item.
            if (selection == null)
            {
                _detailsListView.Items.Clear();
                _detailsListView.Groups.Clear();
                return;
            }

            // Suspend layout updates to prevent UI flickering and improve performance during bulk insertion.
            _detailsListView.BeginUpdate();
            try
            {
                _detailsListView.Items.Clear();
                _detailsListView.Groups.Clear();

                // The group instances stay in _groups; AddDetailItem re-adds the ones the new selection uses.
                // Clearing that cache here destroyed and re-created the same headers on every selection.

                // Retrieve the structured details key-value pairs from the selected data node. Studio-backed nodes
                // call the native API here, so the read is serialised with background playback and analysis.
                List<KeyValuePair<string, string>> details;
                if (_syncLock != null)
                {
                    lock (_syncLock)
                    {
                        details = selection.GetDetails();
                    }
                }
                else
                {
                    details = selection.GetDetails();
                }

                // Iterate through the details and format them for display in the ListView.
                foreach (var detail in details)
                {
                    string groupName = detail.Key;

                    // Split the value string into property name and value using the defined separator.
                    // We use a predefined separator constant to ensure consistency with the NodeData format.
                    // The value is null-coalesced because GetDetails is virtual: a producer outside this assembly
                    // may legally return a null value, and Split would throw on it.
                    string[] parts = (detail.Value ?? string.Empty).Split(new[] { PROPERTY_SEPARATOR }, MAX_SPLIT_PARTS);

                    string propName = parts[0].Trim();

                    // Handle cases where the property value might be missing or empty.
                    string propValue = parts.Length > 1 ? parts[1].Trim() : "";

                    AddDetailItem(groupName, propName, propValue);
                }
            }
            finally
            {
                // WinForms suppresses auto-sizing while updates are suspended, so the widths are only adjusted once
                // the layout is live again.
                _detailsListView.EndUpdate();
            }

            // Fit the two columns to the new content once the layout is live again.
            for (int i = 0; i < _detailsListView.Columns.Count; i++)
            {
                _detailsListView.AutoResizeColumn(i, ColumnHeaderAutoResizeStyle.ColumnContent);
            }
        }

        #endregion

        #region Private Methods

        /// <summary>
        /// Adds a single property-value pair as a new item to the details view, organizing it under a specified group.
        /// </summary>
        /// <param name="groupName">The logical category header under which this item will be displayed (e.g., "General", "Format").</param>
        /// <param name="propName">The name of the property, which maps to the 'Property' column in the UI.</param>
        /// <param name="value">The value of the property, which maps to the 'Value' column in the UI.</param>
        private void AddDetailItem(string groupName, string propName, string value)
        {
            // Ensure the item is categorized correctly by locating the target group in the cache, so the lookup stays
            // a dictionary hit instead of a linear re-scan of the collection for every row.
            if (!_groups.TryGetValue(groupName, out ListViewGroup grp))
            {
                grp = new ListViewGroup(groupName, groupName);
                _groups.Add(groupName, grp);
            }

            // The view's group collection is cleared per selection, so a cached instance has to be re-attached
            // before an item can reference it.
            if (_detailsListView.Groups.IndexOf(grp) < 0)
            {
                _detailsListView.Groups.Add(grp);
            }

            // Create the new ListViewItem and assign it to the identified group. The group header already carries the
            // category, so the row holds only the property name and its value, and the name is indented to read as a
            // child of that header.
            var item = new ListViewItem(new[] { ROW_INDENT + propName, value }) { Group = grp };
            _detailsListView.Items.Add(item);
        }

        #endregion
    }
}