// HelpForm.cs
using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace fsbcsguitest
{
    public partial class HelpForm : Form
    {
        public HelpForm()
        {
            InitializeComponent();
            LoadHelpContent();
        }

        private void LoadHelpContent()
        {
            // 도움말 내용 문자열
            string helpText =
                "FSB Extractor GUI 도움말\n\n" +
                "FSB Extractor GUI는 FSB 파일에서 사운드를 추출하여 표준 WAV 파일로 변환하는 프로그램입니다.\n\n" +

                "주요 기능\n" +
                "- FSB 파일 추가: '파일 추가' 또는 '폴더 추가' 버튼을 클릭하여 WAV 파일로 추출할 FSB 파일들을 목록에 추가합니다.\n" +
                "  - FSB 파일 목록은 프로그램 메인 화면의 파일 목록에 표시됩니다.\n" +
                "  - FSB 파일을 파일 목록으로 드래그 앤 드롭하여 추가할 수도 있습니다.\n" +
                "- FSB 파일 상세 정보 보기: 파일 목록에서 더블 클릭하면 FSB 파일의 상세 정보를 트리 구조로 보여주는 창이 열립니다.\n" +
                "  - 파일 포맷, 서브 사운드 정보, 메타데이터 태그, 3D 사운드 정보 등 다양한 정보를 확인할 수 있습니다.\n" +
                "- WAV 파일 일괄 추출: '작업 시작' 버튼을 클릭하면 파일 목록에 있는 모든 FSB 파일을 WAV 파일로 일괄 추출합니다.\n" +
                "  - 추출된 WAV 파일은 지정된 출력 폴더에 저장됩니다.\n" +
                "- 출력 폴더 설정: '출력 옵션' 그룹 박스에서 WAV 파일이 저장될 폴더를 지정할 수 있습니다.\n" +
                "  - 'FSB 파일과 동일한 경로', '프로그램과 동일한 경로', '사용자 지정 경로' 중 선택 가능합니다.\n" +
                "- Verbose 로그: 'Verbose 로그' 체크 박스를 활성화하면 추출 과정에 대한 상세 로그가 로그 파일에 기록되고 출력 폴더에 생성됩니다.\n\n" +

                "사용 방법\n" +
                "1. '파일 추가' 또는 '폴더 추가' 버튼을 클릭하거나, FSB 파일 또는 폴더를 파일 목록으로 드래그 앤 드롭하여 추출할 FSB 파일들을 추가하세요.\n" +
                "2. 필요에 따라 '출력 옵션' 그룹 박스에서 출력 폴더를 설정하세요.\n" +
                "3. (선택 사항) 'Verbose 로그' 체크 박스를 활성화하여 상세 로그 기록 여부를 선택하세요.\n" +
                "4. '작업 시작' 버튼을 클릭하여 FSB 파일을 WAV 파일로 추출하세요.\n\n" +

                "주의 사항\n" +
                "- FSB 파일은 FMOD 라이브러리에서 지원하는 형식이어야 WAV 파일로 정상적으로 추출할 수 있습니다.\n" +
                "- 추출 과정 중 오류가 발생하면 오류 메시지가 로그 텍스트 박스에 표시됩니다.\n\n" +

                "추가 정보\n" +
                "더 자세한 내용은 개발자에게 문의해주세요.";

            richTextBoxHelpContent.Text = helpText;
            richTextBoxHelpContent.Select(0, 0); // RichTextBox 시작 위치로 커서 이동
        }
    }
}