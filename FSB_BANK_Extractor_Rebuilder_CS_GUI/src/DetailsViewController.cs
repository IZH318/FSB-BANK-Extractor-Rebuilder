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
 *  - Clears the view when no item is selected.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Last Update: 2025-12-22
 */

using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    /// <summary>
    /// Manages the logic for populating and updating the details ListView.
    /// </summary>
    public class DetailsViewController
    {
        /// <summary>
        /// The ListView control that this controller manages.
        /// </summary>
        private readonly ListView _detailsListView;

        /// <summary>
        /// Initializes a new instance of the <see cref="DetailsViewController"/> class.
        /// </summary>
        /// <param name="detailsListView">The ListView control where details will be displayed.</param>
        public DetailsViewController(ListView detailsListView)
        {
            _detailsListView = detailsListView;

            // Perform initial UI setup for the managed ListView.
            _detailsListView.Items.Clear();
            _detailsListView.Groups.Clear();
        }

        /// <summary>
        /// Updates the details view based on the selected NodeData object.
        /// </summary>
        /// <param name="selection">The NodeData object containing the data to display. If null, the view is cleared.</param>
        public void UpdateDetails(NodeData selection)
        {
            // If the selection is null, clear the view and exit immediately.
            if (selection == null)
            {
                _detailsListView.Items.Clear();
                return;
            }

            // Suspend layout updates for performance during bulk updates.
            _detailsListView.BeginUpdate();
            _detailsListView.Items.Clear();
            _detailsListView.Groups.Clear();

            // Retrieve the structured details from the selected data node.
            List<KeyValuePair<string, string>> details = selection.GetDetails();

            // Parse each key-value pair and format it for display in the list.
            foreach (var detail in details)
            {
                string groupName = detail.Key;
                string[] parts = detail.Value.Split(new[] { ':' }, 2);
                string propName = parts[0].Trim();
                string propValue = parts.Length > 1 ? parts[1].Trim() : "";

                AddDetailItem(groupName, propName, propValue);
            }

            // Auto-resize columns to fit the new content and resume layout updates.
            _detailsListView.AutoResizeColumns(ColumnHeaderAutoResizeStyle.ColumnContent);
            _detailsListView.EndUpdate();
        }

        /// <summary>
        /// Adds a single, grouped item to the ListView.
        /// </summary>
        /// <param name="groupName">The header of the group for this item.</param>
        /// <param name="propName">The name of the property being displayed.</param>
        /// <param name="value">The value associated with the property.</param>
        private void AddDetailItem(string groupName, string propName, string value)
        {
            // Find an existing group or create a new one if it doesn't exist.
            ListViewGroup grp = _detailsListView.Groups.Cast<ListViewGroup>().FirstOrDefault(x => x.Header == groupName);
            if (grp == null)
            {
                grp = new ListViewGroup(groupName, groupName);
                _detailsListView.Groups.Add(grp);
            }

            // Create the new ListViewItem and assign it to the correct group.
            var item = new ListViewItem(new[] { groupName, propName, value }) { Group = grp };
            _detailsListView.Items.Add(item);
        }
    }
}