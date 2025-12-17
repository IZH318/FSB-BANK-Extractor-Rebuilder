// SearchController.cs

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public class SearchController : IDisposable
    {
        private readonly TextBox _searchBox;
        private readonly ListView _searchResultsView;
        private readonly TreeView _mainTreeView;
        private readonly System.Windows.Forms.Timer _debounceTimer;

        private List<TreeNode> _dataSource = new List<TreeNode>();

        /// <summary>
        /// 생성자. 검색에 필요한 UI 컨트롤들을 주입받습니다.
        /// </summary>
        public SearchController(TextBox searchBox, ListView searchResultsView, TreeView mainTreeView)
        {
            _searchBox = searchBox;
            _searchResultsView = searchResultsView;
            _mainTreeView = mainTreeView;

            _debounceTimer = new System.Windows.Forms.Timer { Interval = 500 };
            _debounceTimer.Tick += DebounceTimer_Tick;

            // 이벤트 핸들러 연결
            _searchBox.TextChanged += OnSearchTextChanged;
        }

        /// <summary>
        /// 검색할 데이터 소스(원본 트리 노드)를 설정합니다.
        /// </summary>
        public void SetDataSource(List<TreeNode> originalNodes)
        {
            _dataSource = originalNodes ?? new List<TreeNode>();
        }

        /// <summary>
        /// 검색창의 텍스트가 변경될 때 호출됩니다. 디바운스 타이머를 시작합니다.
        /// </summary>
        private void OnSearchTextChanged(object sender, EventArgs e)
        {
            _debounceTimer.Stop();
            _debounceTimer.Start();
        }

        /// <summary>
        /// 디바운스 타이머의 Tick 이벤트가 발생하면 실제 검색을 수행합니다.
        /// </summary>
        private async void DebounceTimer_Tick(object sender, EventArgs e)
        {
            _debounceTimer.Stop();
            await PerformSearchAsync(_searchBox.Text);
        }

        /// <summary>
        /// 검색 쿼리를 기반으로 비동기 검색을 수행하고 결과를 UI에 표시합니다.
        /// </summary>
        private async Task PerformSearchAsync(string query)
        {
            string lowerQuery = query.ToLower();

            if (string.IsNullOrWhiteSpace(lowerQuery))
            {
                _searchResultsView.Visible = false;
                _mainTreeView.Visible = true;
                return;
            }

            _mainTreeView.Visible = false;
            _searchResultsView.Visible = true;
            _searchResultsView.Items.Clear();
            _searchResultsView.Columns.Clear();
            _searchResultsView.Columns.Add("", 20, HorizontalAlignment.Center);
            _searchResultsView.Columns.Add("Name", 220);
            _searchResultsView.Columns.Add("Type", 80);
            _searchResultsView.Columns.Add("Path", 300);

            if (_dataSource.Count > 0)
            {
                // UI가 잠시 멈추는 것을 방지하기 위해 Task.Run 사용
                List<ListViewItem> results = await Task.Run(() =>
                {
                    var items = new List<ListViewItem>();
                    SearchNodesRecursiveToList(_dataSource, lowerQuery, items);
                    return items;
                });

                _searchResultsView.BeginUpdate();
                _searchResultsView.Items.AddRange(results.ToArray());
                _searchResultsView.EndUpdate();
            }
        }

        /// <summary>
        /// 트리 노드를 재귀적으로 탐색하여 검색 쿼리와 일치하는 항목을 찾습니다.
        /// </summary>
        private void SearchNodesRecursiveToList(IEnumerable<TreeNode> nodes, string query, List<ListViewItem> results)
        {
            foreach (TreeNode node in nodes)
            {
                if (node.Text.ToLower().Contains(query))
                {
                    ListViewItem item = new ListViewItem("");
                    item.Checked = node.Checked;
                    item.SubItems.Add(node.Text);
                    string type = "Unknown";
                    if (node.Tag is NodeData data) type = data.Type.ToString();
                    item.SubItems.Add(type);
                    item.SubItems.Add(node.FullPath);
                    item.Tag = node;
                    results.Add(item);
                }

                if (node.Nodes.Count > 0) SearchNodesRecursiveToList(node.Nodes.Cast<TreeNode>(), query, results);
            }
        }

        /// <summary>
        /// 검색창을 초기화하고 UI를 원래 상태로 되돌립니다.
        /// </summary>
        public void ClearSearch()
        {
            _searchBox.Text = "";
            _searchResultsView.Visible = false;
            _mainTreeView.Visible = true;
        }


        public void Dispose()
        {
            _debounceTimer.Stop();
            _debounceTimer.Tick -= DebounceTimer_Tick;
            _debounceTimer.Dispose();
            _searchBox.TextChanged -= OnSearchTextChanged;
        }
    }
}