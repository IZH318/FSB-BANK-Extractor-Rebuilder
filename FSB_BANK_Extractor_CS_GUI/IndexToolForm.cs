using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_CS_GUI
{
    public partial class IndexToolForm : Form
    {
        // 외부에 전달할 속성들
        public string InputString { get; private set; }
        public bool IsJumpMode { get; private set; }

        public IndexToolForm()
        {
            InitializeComponent();
        }

        private void IndexToolForm_Load(object sender, EventArgs e)
        {
            // 폼이 로드될 때 텍스트 박스에 포커스를 줍니다.
            txtInput.Focus();
        }

        private void txtInput_TextChanged(object sender, EventArgs e)
        {
            string text = txtInput.Text;

            // 쉼표(,)나 하이픈(-)이 포함되면 다중 범위 입력으로 간주합니다.
            bool isMultiRange = text.Contains(",") || text.Contains("-");

            if (isMultiRange)
            {
                // 다중 범위 입력 시 'Jump to Index' 라디오 버튼을 비활성화하고,
                // 'Select Range'를 자동으로 선택하도록 강제합니다.
                if (rdoJump.Enabled)
                {
                    rdoJump.Enabled = false;
                    rdoSelect.Checked = true;
                }
            }
            else
            {
                // 단일 값 입력 상태로 돌아오면 'Jump to Index'를 다시 활성화합니다.
                if (!rdoJump.Enabled)
                {
                    rdoJump.Enabled = true;
                }
            }
        }

        private void btnOk_Click(object sender, EventArgs e)
        {
            // 입력값이 비어 있는지 확인합니다.
            if (string.IsNullOrWhiteSpace(txtInput.Text))
            {
                MessageBox.Show("Please enter a value.", "Empty Input", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return; // 입력값이 없으면 함수를 종료합니다.
            }

            // 사용자가 입력한 값과 선택한 모드를 공개 속성에 저장합니다.
            InputString = txtInput.Text;
            IsJumpMode = rdoJump.Checked;

            // 폼이 성공적으로 완료되었음을 알리기 위해 DialogResult를 OK로 설정합니다.
            // 이 값은 메인 폼에서 ShowDialog()의 반환값으로 사용됩니다.
            this.DialogResult = DialogResult.OK;

            // 폼을 닫습니다.
            this.Close();
        }
    }
}