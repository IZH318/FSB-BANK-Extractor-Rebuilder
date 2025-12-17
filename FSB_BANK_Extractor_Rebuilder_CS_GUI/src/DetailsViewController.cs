// DetailsViewController.cs

using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public class DetailsViewController
    {
        private readonly ListView _detailsListView;

        /// <summary>
        /// 생성자. 세부 정보를 표시할 ListView 컨트롤을 주입받습니다.
        /// </summary>
        /// <param name="detailsListView">세부 정보가 표시될 ListView 컨트롤</param>
        public DetailsViewController(ListView detailsListView)
        {
            _detailsListView = detailsListView;
            // 초기 UI 설정
            _detailsListView.Items.Clear();
            _detailsListView.Groups.Clear();
        }

        /// <summary>
        /// 선택된 NodeData를 기반으로 세부 정보 뷰를 업데이트합니다.
        /// </summary>
        /// <param name="selection">표시할 데이터가 담긴 NodeData 객체</param>
        public void UpdateDetails(NodeData selection)
        {
            if (selection == null)
            {
                _detailsListView.Items.Clear();
                return;
            }

            _detailsListView.BeginUpdate();
            _detailsListView.Items.Clear();
            _detailsListView.Groups.Clear();

            List<KeyValuePair<string, string>> details = selection.GetDetails();

            foreach (var detail in details)
            {
                string groupName = detail.Key;
                string[] parts = detail.Value.Split(new[] { ':' }, 2);
                string propName = parts[0].Trim();
                string propValue = parts.Length > 1 ? parts[1].Trim() : "";

                AddDetailItem(groupName, propName, propValue);
            }

            _detailsListView.AutoResizeColumns(ColumnHeaderAutoResizeStyle.ColumnContent);
            _detailsListView.EndUpdate();
        }

        /// <summary>
        /// ListView에 그룹화된 항목을 추가하는 헬퍼 메서드.
        /// </summary>
        private void AddDetailItem(string groupName, string propName, string value)
        {
            ListViewGroup grp = _detailsListView.Groups.Cast<ListViewGroup>().FirstOrDefault(x => x.Header == groupName);
            if (grp == null)
            {
                grp = new ListViewGroup(groupName, groupName);
                _detailsListView.Groups.Add(grp);
            }
            var item = new ListViewItem(new[] { groupName, propName, value }) { Group = grp };
            _detailsListView.Items.Add(item);
        }
    }
}