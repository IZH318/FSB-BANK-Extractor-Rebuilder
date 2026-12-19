/**
 * @file HelpForm.cs
 * @brief Provides a form to display help and license information for the application.
 * @author (GitHub) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This form uses a TreeView outline combined with a styled RichTextBox viewer.
 * The content is maintained in plain text for effortless editing and parsed into
 * sections, sub-sections, and indented items to ensure clean visual readability.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-16
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class HelpForm : Form
    {
        #region Native Interop, Language State & Fields
        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wp, IntPtr lp);
        private const int WM_SETREDRAW = 0x000B;

        private enum HelpLanguage
        {
            Korean,
            English
        }

        private HelpLanguage _language = HelpLanguage.Korean;
        private List<HelpSection> _sections = new List<HelpSection>();

        #endregion
        #region Dialog Construction
        /// <summary>
        /// Initializes a new instance of the HelpForm class.
        /// </summary>
        public HelpForm()
        {
            InitializeComponent();
            InitializeHelpUi();
        }

        #endregion
        #region UI Initialization, Language Selection & Text Loading
        private void InitializeHelpUi()
        {
            cmbLanguage.Items.Clear();
            cmbLanguage.Items.Add("한국어(Korean)");
            cmbLanguage.Items.Add("English");
            cmbLanguage.SelectedIndex = 0;

            btnExpandAll.Click += (sender, args) => treeViewSections.ExpandAll();
            btnCollapseAll.Click += (sender, args) => treeViewSections.CollapseAll();
            btnGitHubIssues.Click += (sender, args) => OpenGitHubIssues();
            treeViewSections.AfterSelect += TreeViewSections_AfterSelect;
            cmbLanguage.SelectedIndexChanged += CmbLanguage_SelectedIndexChanged;
            lblLanguage.SizeChanged += (sender, args) => cmbLanguage.Left = lblLanguage.Right + 6;

            ApplyLanguage(HelpLanguage.Korean, 0);
        }

        private void CmbLanguage_SelectedIndexChanged(object sender, EventArgs e)
        {
            HelpLanguage targetLanguage = cmbLanguage.SelectedIndex == 1 ? HelpLanguage.English : HelpLanguage.Korean;
            if (targetLanguage == _language)
            {
                return;
            }

            int sectionIndex = GetSelectedTopSectionIndex();
            ApplyLanguage(targetLanguage, sectionIndex);
        }

        private void ApplyLanguage(HelpLanguage language, int sectionIndex)
        {
            _language = language;
            _sections = ParseHelpText(GetHelpText(language), language);

            bool isKorean = language == HelpLanguage.Korean;
            Text = isKorean ? "도움말 및 라이선스 정보" : "Help & License Information";
            lblLanguage.Text = isKorean ? "언어(Language):" : "Language:";
            lblLanguage.PerformLayout();
            cmbLanguage.Left = lblLanguage.Right + 6;
            btnExpandAll.Text = isKorean ? "모두 펼치기" : "Expand All";
            btnCollapseAll.Text = isKorean ? "모두 접기" : "Collapse All";
            btnGitHubIssues.Text = isKorean ? "GitHub 피드백" : "GitHub Feedback";

            BuildTree(sectionIndex);
        }

        #endregion
        #region GitHub Issues Link
        private const string GitHubIssuesUrl = "https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues";

        private void OpenGitHubIssues()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = GitHubIssuesUrl,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        #endregion
        #region Navigation Tree
        private int GetSelectedTopSectionIndex()
        {
            TreeNode node = treeViewSections.SelectedNode;
            if (node == null)
            {
                return 0;
            }

            while (node.Parent != null)
            {
                node = node.Parent;
            }

            return node.Index;
        }

        private void BuildTree(int sectionIndex)
        {
            treeViewSections.BeginUpdate();
            try
            {
                treeViewSections.Nodes.Clear();

                foreach (HelpSection section in _sections)
                {
                    TreeNode sectionNode = new TreeNode(section.Title)
                    {
                        Tag = section,
                        ToolTipText = section.Title
                    };

                    if (section.SubSections.Count > 1)
                    {
                        foreach (HelpSubSection sub in section.SubSections)
                        {
                            if (!string.IsNullOrEmpty(sub.Title))
                            {
                                TreeNode subNode = new TreeNode(sub.Title)
                                {
                                    Tag = sub,
                                    ToolTipText = sub.Title
                                };
                                sectionNode.Nodes.Add(subNode);
                            }
                        }
                    }

                    treeViewSections.Nodes.Add(sectionNode);
                }
            }
            finally
            {
                treeViewSections.EndUpdate();
            }

            if (treeViewSections.Nodes.Count == 0)
            {
                richTextBoxContent.Clear();
                return;
            }

            int safeIndex = Math.Max(0, Math.Min(sectionIndex, treeViewSections.Nodes.Count - 1));
            TreeNode targetNode = treeViewSections.Nodes[safeIndex];
            targetNode.Expand();
            treeViewSections.SelectedNode = targetNode;
        }

        #endregion
        #region Content Rendering
        private void TreeViewSections_AfterSelect(object sender, TreeViewEventArgs e)
        {
            if (e.Node == null)
            {
                return;
            }

            if (e.Node.Tag is HelpSection section)
            {
                ShowSection(section);
            }
            else if (e.Node.Tag is HelpSubSection subSection)
            {
                HelpSection parent = e.Node.Parent?.Tag as HelpSection;
                ShowSubSection(parent, subSection);
            }
        }

        private void ShowSection(HelpSection section)
        {
            SuspendUpdate();
            try
            {
                richTextBoxContent.Clear();

                AppendContent(section.Title + "\n", FontStyle.Bold, 12.0f, Color.FromArgb(16, 54, 120));
                AppendDivider();

                if (!string.IsNullOrEmpty(section.Overview))
                {
                    AppendContent(section.Overview + "\n", FontStyle.Regular, 9.5f, Color.FromArgb(40, 40, 40));
                    if (section.SubSections.Count > 0)
                    {
                        AppendContent("\n", FontStyle.Regular, 9.5f);
                    }
                }

                for (int i = 0; i < section.SubSections.Count; i++)
                {
                    HelpSubSection sub = section.SubSections[i];

                    if (!string.IsNullOrEmpty(sub.Title))
                    {
                        AppendContent("[" + sub.Title + "]\n", FontStyle.Bold, 10.0f, Color.FromArgb(30, 80, 150));
                    }

                    for (int j = 0; j < sub.Items.Count; j++)
                    {
                        RenderItem(sub.Items[j]);

                        if (j < sub.Items.Count - 1)
                        {
                            AppendContent("\n", FontStyle.Regular, 9.5f);
                        }
                    }

                    if (i < section.SubSections.Count - 1)
                    {
                        AppendContent("\n", FontStyle.Regular, 9.5f);
                    }
                }

                richTextBoxContent.SelectionStart = 0;
                richTextBoxContent.SelectionLength = 0;
                richTextBoxContent.ScrollToCaret();
            }
            finally
            {
                ResumeUpdate();
            }
        }

        private void ShowSubSection(HelpSection parent, HelpSubSection subSection)
        {
            SuspendUpdate();
            try
            {
                richTextBoxContent.Clear();

                string title = parent != null ? parent.Title + " > " + subSection.Title : subSection.Title;
                AppendContent(title + "\n", FontStyle.Bold, 12.0f, Color.FromArgb(16, 54, 120));
                AppendDivider();

                for (int j = 0; j < subSection.Items.Count; j++)
                {
                    RenderItem(subSection.Items[j]);

                    if (j < subSection.Items.Count - 1)
                    {
                        AppendContent("\n", FontStyle.Regular, 9.5f);
                    }
                }

                richTextBoxContent.SelectionStart = 0;
                richTextBoxContent.SelectionLength = 0;
                richTextBoxContent.ScrollToCaret();
            }
            finally
            {
                ResumeUpdate();
            }
        }

        private void RenderItem(HelpItem item)
        {
            if (!string.IsNullOrEmpty(item.Label))
            {
                AppendContent(item.Label + ":\n", FontStyle.Bold, 9.5f, Color.FromArgb(20, 20, 20));

                if (!string.IsNullOrEmpty(item.Description))
                {
                    AppendContent("  • " + item.Description + "\n", FontStyle.Regular, 9.5f, Color.FromArgb(50, 50, 50));
                }
            }
            else if (!string.IsNullOrEmpty(item.Description))
            {
                AppendContent("• " + item.Description + "\n", FontStyle.Regular, 9.5f, Color.FromArgb(50, 50, 50));
            }

            foreach (string subText in item.SubItems)
            {
                AppendContent("  • " + subText + "\n", FontStyle.Regular, 9.5f, Color.FromArgb(60, 60, 60));
            }
        }

        #endregion
        #region Rich Text Styling & Redraw
        private void AppendContent(string text, FontStyle style, float emSize = 9.5f, Color? color = null)
        {
            using (Font font = new Font(richTextBoxContent.Font.FontFamily, emSize, style))
            {
                richTextBoxContent.SelectionFont = font;
                richTextBoxContent.SelectionColor = color ?? Color.Black;
                richTextBoxContent.AppendText(text);
            }
        }

        private void AppendDivider()
        {
            using (Font dividerFont = new Font("Consolas", 8.0f, FontStyle.Regular))
            {
                richTextBoxContent.SelectionFont = dividerFont;
                richTextBoxContent.SelectionColor = Color.FromArgb(210, 215, 225);
                richTextBoxContent.AppendText(new string('─', 60) + "\n");
            }
        }

        private void SuspendUpdate()
        {
            SendMessage(richTextBoxContent.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        }

        private void ResumeUpdate()
        {
            SendMessage(richTextBoxContent.Handle, WM_SETREDRAW, new IntPtr(1), IntPtr.Zero);
            richTextBoxContent.Invalidate();
        }

        #endregion
        #region Help Text Parsing
        private static List<HelpSection> ParseHelpText(string text, HelpLanguage language)
        {
            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] lines = normalized.Split('\n');

            List<HelpSection> sections = new List<HelpSection>();
            List<string> preamble = new List<string>();

            HelpSection currentSection = null;
            HelpSubSection currentSubSection = null;
            HelpItem currentItem = null;

            foreach (string rawLine in lines)
            {
                string line = rawLine.TrimEnd();

                if (line.StartsWith("● ", StringComparison.Ordinal))
                {
                    currentSection = new HelpSection
                    {
                        Title = line.Substring(2).Trim()
                    };
                    sections.Add(currentSection);

                    currentSubSection = new HelpSubSection { Title = string.Empty };
                    currentSection.SubSections.Add(currentSubSection);
                    currentItem = null;
                    continue;
                }

                if (currentSection == null)
                {
                    if (!line.StartsWith("=====", StringComparison.Ordinal))
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                        {
                            preamble.Add(line);
                        }
                        else if (preamble.Count > 0)
                        {
                            preamble.Add(string.Empty);
                        }
                    }
                    continue;
                }

                if (IsSubGroupLine(line))
                {
                    string groupTitle = line.Substring(4).Trim();
                    if (groupTitle.EndsWith(":", StringComparison.Ordinal) || groupTitle.EndsWith("：", StringComparison.Ordinal))
                    {
                        groupTitle = groupTitle.Substring(0, groupTitle.Length - 1).Trim();
                    }

                    currentSubSection = new HelpSubSection { Title = groupTitle };
                    currentSection.SubSections.Add(currentSubSection);
                    currentItem = null;
                    continue;
                }

                if (line.StartsWith("  - ", StringComparison.Ordinal) ||
                    line.StartsWith("  * ", StringComparison.Ordinal))
                {
                    currentItem = new HelpItem();
                    SplitItemText(line.Substring(4).Trim(), currentItem);
                    currentSubSection.Items.Add(currentItem);
                    continue;
                }

                if (line.StartsWith("    * ", StringComparison.Ordinal) ||
                    line.StartsWith("    - ", StringComparison.Ordinal))
                {
                    if (currentItem != null)
                    {
                        currentItem.SubItems.Add(line.Substring(6).Trim());
                    }
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(line) && currentSubSection.Items.Count == 0)
                {
                    if (string.IsNullOrEmpty(currentSection.Overview))
                    {
                        currentSection.Overview = line;
                    }
                    else
                    {
                        currentSection.Overview += "\n" + line;
                    }
                }
            }

            string overview = string.Join("\n", preamble).Trim();
            if (overview.Length > 0)
            {
                HelpSection intro = new HelpSection
                {
                    Title = language == HelpLanguage.Korean ? "0. 프로그램 개요" : "0. Overview",
                    Overview = overview
                };
                intro.SubSections.Add(new HelpSubSection());
                sections.Insert(0, intro);
            }

            foreach (HelpSection sec in sections)
            {
                sec.SubSections.RemoveAll(s => string.IsNullOrEmpty(s.Title) && s.Items.Count == 0);
                if (sec.SubSections.Count == 0)
                {
                    sec.SubSections.Add(new HelpSubSection());
                }
            }

            return sections;
        }

        private static bool IsSubGroupLine(string line)
        {
            if (!line.StartsWith("  * ", StringComparison.Ordinal))
            {
                return false;
            }

            string text = line.Substring(4).Trim();
            return text.EndsWith(":", StringComparison.Ordinal) || text.EndsWith("：", StringComparison.Ordinal);
        }

        private static void SplitItemText(string text, HelpItem item)
        {
            int colon = text.IndexOf(':');
            int fullWidthColon = text.IndexOf('：');
            if (fullWidthColon >= 0 && (colon < 0 || fullWidthColon < colon))
            {
                colon = fullWidthColon;
            }

            if (colon > 0)
            {
                item.Label = text.Substring(0, colon).Trim();
                item.Description = text.Substring(colon + 1).Trim();
            }
            else
            {
                item.Label = string.Empty;
                item.Description = text.Trim();
            }
        }

        #endregion
        #region Help Content Models
        private sealed class HelpSection
        {
            public string Title;
            public string Overview;
            public readonly List<HelpSubSection> SubSections = new List<HelpSubSection>();
        }

        private sealed class HelpSubSection
        {
            public string Title = string.Empty;
            public readonly List<HelpItem> Items = new List<HelpItem>();
        }

        private sealed class HelpItem
        {
            public string Label;
            public string Description;
            public readonly List<string> SubItems = new List<string>();
        }

        #endregion
        #region Help Text Content
        /// <summary>
        /// Returns the documentation text for the selected language.
        /// </summary>
        private string GetHelpText(HelpLanguage language)
        {
            string helpTextKR =
                "===== FSB/BANK Extractor & Rebuilder (GUI) 사용 설명서 (KR) =====\n\n" +
                "FSB1~5와 .bank 내부 FSB를 분석·재생·추출하고, 지원 범위에서 원본 오디오를 교체해 리빌드하는 GUI 프로그램입니다.\n\n" +
                "이 프로그램은 Firelight Technologies Pty Ltd.의 FMOD Engine을 사용합니다. FMOD Engine 사용에는 FMOD EULA(LICENSES\\FMOD_LICENSE.TXT)가 적용됩니다.\n\n" +
                "사용 조건과 크레딧 요구 사항은 12. 라이선스와 LICENSES\\FMOD_LICENSE.TXT를 확인하세요. 이 프로젝트의 배포물에는 FMOD 바이너리가 포함되지 않으므로 사용자가 직접 준비해야 합니다.\n\n\n" +

                "● 1. 파일 불러오기 및 초기화\n" +
                "  - 파일/폴더 열기: File > Open File... / Open Folder... 또는 탐색기에서 파일/폴더를 창으로 드래그 앤 드롭.\n" +
                "  - 폴더 선택: Windows 탐색기 스타일 선택기, Windows 긴 경로 지원.\n" +
                "  - 재귀 탐색: 폴더 로드 시 하위 폴더의 .bank·.fsb 검색(정션·심볼릭 링크 폴더는 건너뜀).\n" +
                "  - 컨테이너 열거: .bank 내부 FSB는 파일 크기와 무관하게, 같은 파일에 이어 붙은 FSB 청크는 64MiB 이하 .fsb에서 컨테이너/자식 노드로 표시(컨테이너 스캔당 최대 4,096개 청크).\n" +
                "  - 지원 컨테이너: FSB1~5, .bank 내부 FSB.\n" +
                "  - 진행 단계: 로딩 중 [SCANNING] -> [PRE-PROCESSING] -> [ANALYZING] -> [FINALIZING]를 상태 표시줄에 표시.\n" +
                "  - Strings Bank: 같은 폴더의 *.strings.bank 자동 감지로 이벤트·버스 이름 복원. File > Load Strings Bank (Manual)...로 직접 지정.\n" +
                "  - 임시 파일 정리: 시작 시 이전 세션의 임시 워크스페이스·복호화 사본 정리. Temporary Folder 지정 시 해당 폴더 아래에서 정리.\n" +
                "  - 암호화 파일: 암호화된 FSB/BANK 발견 시 Encrypted files 창. 행별 키 입력·Check·Search, 하단 Search All Automatically(빈 행 포함 검색). 찾은 키는 다른 행에 재사용하며, OK 적용 시 빈 행은 건너뜀(9. 암호화 파일 및 키 탐색 참조).\n" +
                "  - 로그:\n" +
                "    * 오류·크래시·추출·리빌드 로그: 실행 파일 옆 logs 폴더.\n" +
                "    * 쓰기 불가 시 %LOCALAPPDATA%\\FSB_BANK_Extractor\\logs로 폴백, 크래시 로그는 %TEMP%\\FSB_BANK_Extractor\\logs까지 폴백.\n" +
                "    * 상세 로그: Save Detailed Logs.\n\n" +

                "● 2. 구조 탐색 및 파싱\n" +
                "  - 파싱: FSB1~4는 자체 바이너리 파서, FSB5는 FMOD API + 자체 샘플 테이블 파서.\n" +
                "  - 비압축 및 ADPCM 코덱: PCM 8/16/24/32-bit·Float, FSB IMA·Xbox IMA, VAG, GC-ADPCM.\n" +
                "  - 압축 및 특수 코덱: MPEG Layer II/III(NLayer 폴백 포함), CELT 0.6.1/0.11.0, Ogg Vorbis·FSB5 Vorbis, FADPCM, ATRAC9, XMA1/XMA2, Opus.\n" +
                "  - 자체 파서:\n" +
                "    * FMOD가 열지 못하는 CELT·ATRAC9·XMA·IMA·GC-ADPCM·Opus도 자체 파서로 열거.\n" +
                "    * 샘플 테이블·코덱·주파수·채널·루프 메타데이터 복원.\n" +
                "  - 단일 스트림: .bank 내 단일 스트림 FSB5도 열거·추출·리빌드.\n" +
                "  - 끝 패딩: 선언 dataSize보다 최대 32바이트 짧은 끝 패딩 처리.\n" +
                "  - FSB5 엔트리 변형: 8+4바이트 엔트리, NonInterleaved 플래그.\n" +
                "  - FSB5 특수 케이스: numSubSounds 0 단일 스트림, dataSize 0 청크, free-format MPEG 64MiB 이하.\n" +
                "  - Details 패널: 포맷, 채널, 비트 심도, 샘플레이트, 루프 구간, 데이터 오프셋/크기, GUID, 확장 메타데이터.\n" +
                "  - 검색 필터 (Ctrl+F):\n" +
                "    * 500ms 디바운스 후 결과를 리스트로 표시.\n" +
                "    * 최대 5,000건, 초과 시 상태 표시줄 알림.\n" +
                "    * 결과에서 재생·추출·리빌드·Open File Location·Copy Name/Path/GUID.\n" +
                "  - 우클릭 메뉴: 선택한 노드 종류에 맞는 항목만 표시.\n\n" +

                "● 3. 오디오 재생\n" +
                "  - 재생 경로: FSB 오디오는 FMOD Core API, Studio 이벤트·뱅크는 Studio API, FSB3/4·자체 디코딩 코덱은 메모리 버퍼/직접 디코드. 5ms 믹서 타이머.\n" +
                "  - 재생 제어: 재생/일시정지, 정지, 타임라인 탐색, 볼륨(0~100%).\n" +
                "  - 기본값: Auto-Play on Select 켜짐, 볼륨 70%, Loop Playback·Save Detailed Logs 꺼짐.\n" +
                "  - Auto-Play (자동 재생):\n" +
                "    * 첫 선택 즉시 재생.\n" +
                "    * 빠른 연속 선택은 120ms 디바운스 후 이전 세션 정리, 50ms 지연 후 재생.\n" +
                "  - Loop Playback:\n" +
                "    * 체크: 루프 구간이 있으면 해당 구간, 없으면 전체를 반복.\n" +
                "    * 해제: 루프 사운드도 1회만 재생 후 정지.\n" +
                "  - 재생 실패: 상태 표시줄·로그에 원인 기록. 암호화·미지원 코덱은 추출/복호화 상태 먼저 확인.\n\n" +

                "● 4. 파일 추출\n" +
                "  - 추출: Extract Checked / Extract All → WAV. 우클릭 메뉴의 Extract This Item...은 Save As로 단일 저장.\n" +
                "  - 저장 위치: Same as source file(원본 폴더 구조), Custom path(지정 폴더), Ask every time(매번 선택).\n" +
                "  - 중복 파일 정책:\n" +
                "    * Rename automatically(_1, _2), Overwrite, Skip.\n" +
                "    * 같은 세션 충돌은 정책과 무관하게 접미사.\n" +
                "    * 건너뛴 항목은 Skipped로 별도 집계.\n" +
                "  - 파일명 정규화 규칙:\n" +
                "    * 이름 없는 사운드: Sub_{Index}.wav.\n" +
                "    * Windows 예약어: _CON_ 형태로 감쌈.\n" +
                "    * 긴 이름: _hXXXXXXXX 해시 포함 120자(UTF-16) 이내.\n" +
                "  - WAV 변환:\n" +
                "    * FSB1~5·.bank 내부 FSB를 RIFF WAV로 변환.\n" +
                "    * 자체 디코더 코덱은 외부 CLI 없이 직접 추출.\n" +
                "    * 레거시 FSB3~4 Ogg/CELT 중 미지원은 vgmstream\\vgmstream-cli.exe 폴백.\n" +
                "  - 진행 및 오류 처리:\n" +
                "    * 상태 표시줄에 진행률·현재 파일/용량, Cancel/ESC로 중단.\n" +
                "    * 손상·절단 패킷은 불완전 WAV를 저장하지 않고 실패 기록.\n" +
                "    * 64MiB 초과 MPEG는 유효한 선언 샘플 수가 있으면 경고 후 스트리밍.\n" +
                "  - 상세 로그 (Save Detailed Logs): ExtractionLog_*.log / ExtractionLog_Single_*.log TSV를 실행 파일 옆 logs 폴더에 기록.\n\n" +

                "● 5. 오디오 리빌드 (교체)\n" +
                "  * 공통 규칙:\n" +
                "  - 원본 백업: 리빌드 전 원본 .bank/.fsb를 백업하십시오. 일부 게임 엔진은 크기·해시 검사로 거부할 수 있음. 임시 파일 작성·검증 후 최종 파일 교체.\n" +
                "  - Rebuild Manager: 교체 파일 목록, Target format, Auto-Match, 시작/취소.\n" +
                "  - 빌드 단계: [1/4 PREPARING] -> [2/4 BUILDING] -> [3/4 PATCHING] -> [4/4 CLEANUP].\n" +
                "  - Auto-Match: 1단계 Exact Match(내부 이름·파일명 일치), 2단계 Smart Match(숫자 접미사 제거). 검색 후 확인 창에서 적용 항목 선택.\n" +
                "  - 교체 파일 적용:\n" +
                "    * 채널·샘플레이트를 원본에 맞춤.\n" +
                "    * 모노↔스테레오 변환, Catmull-Rom 리샘플링.\n" +
                "    * 원본 루프·이름·인덱스·샘플 테이블은 가능한 범위에서 유지.\n" +
                "    * 지원 입력 포맷: .wav, .ogg, .mp3, .flac, .aif, .aiff, .m4a.\n" +
                "  - 길이 초과 처리:\n" +
                "    * 원본보다 긴 오디오는 경고 후 진행 여부 확인.\n" +
                "    * 결과가 원본 창을 넘으면 FSB5 일반/Opus는 확인 후 독립 .fsb 또는 .bank 마지막 청크에 확장 저장.\n" +
                "    * 중간 청크·레거시 FSB·직접 기록은 창 확장 불가 → 원본 유지 또는 실패.\n" +
                "  - 길이 허용 오차: 5ms 또는 원본의 0.5%, 최대 50ms. 초과 시 [LONG]/[SHORT], 사용 불가 [ERR].\n" +
                "  - 루프 정리: 루프 없는 원본에 잘못 들어간 smpl 루프는 교체 시 제거.\n" +
                "  - 이름 테이블: 원본에 이름 테이블이 없던 FSB5는 빌드 도구가 붙인 임시 이름 테이블을 제거하고 저장.\n" +
                "  - 2-컨테이너 .bank: 선택한 FSB만 다시 만들고, 다른 컨테이너 인덱스는 경고 후 건너뜀.\n" +
                "  * FSB5 리빌드:\n" +
                "  - 일반 FSB5:\n" +
                "    * fsbankcl.exe로 Vorbis, FADPCM, PCM(16-bit), Opus 중 선택해 빌드.\n" +
                "    * PCM8/24/32/Float 소스는 이 4종으로 변환.\n" +
                "    * Vorbis는 원본 크기 이하가 되도록 품질 자동 조정.\n" +
                "  - FSB5 CELT: libcelt로 같은 코덱을 직접 재인코딩해 원본 위치에 기록(1~2채널, 32~96kHz). 0.6.1/0.11.0 자동 판별 실패 시 버전 선택 창, 취소 시 중단.\n" +
                "  - FSB5 MPEG:\n" +
                "    * MPEG 동일 코덱 재인코딩 후 원본 데이터 창에 직접 기록(LAME). Rebuild Manager 진입에는 fsbankcl.exe 필요. 대상 MPEG/Vorbis/FADPCM/PCM/Opus 선택.\n" +
                "    * 새 MPEG가 원본 창보다 크면 실패.\n" +
                "    * 비MPEG → MPEG 변환 차단.\n" +
                "  - FSB5 IMA / GC-ADPCM:\n" +
                "    * 같은 코덱으로 재인코딩, 샘플 테이블·이름·레이트·채널·샘플 수·오프셋/길이·루프 유지, 페이로드만 교체.\n" +
                "    * 인코딩 결과가 원본 영역을 넘으면 해당 항목은 원본 유지 + 경고. 교체 시도가 모두 초과하면 Failed.\n" +
                "    * IMA: 1·2채널 Xbox IMA, 3채널 이상/NonInterleaved FSB IMA 레이아웃.\n" +
                "  - FSB5 Opus:\n" +
                "    * Opus 소스/타깃, Vorbis/FADPCM/PCM 변환.\n" +
                "    * 44.1kHz 표기 소스는 48kHz로 변환(Opus 유효 레이트: 8/12/16/24/48kHz).\n" +
                "    * Opus 소스 재빌드는 새 FSB5를 만들므로 GUID·헤더 플래그 등 메타데이터 재생성. 44.1→48kHz 변환 시 루프 포인트를 시간 기준으로 조정.\n" +
                "  - 리빌드 불가: FSB5 XMA/ATRAC9(디코드·추출만 지원), FSB5 VAG(파서/경로 미지원).\n" +
                "  - 필요 DLL: FSB5 일반 경로는 runtime\\fmod\\fsbank의 fsbankcl.exe와 Qt/코덱 DLL, CELT/IMA/GC 경로는 fsbankcl 없이 동작. 기본 %TEMP% 사용 시 fsbankcl 캐시는 Documents\\FMOD SoundBank Generator\\Cache.\n" +
                "  * 레거시 FSB (FSB1~4):\n" +
                "  - 인플레이스 splice: 원본 구조·코덱 유지, fsbankcl 없이 자체 인코더로 패치.\n" +
                "    * 대상 포맷: PCM8/16, IMA/Xbox IMA, VAG, GC-ADPCM, MP2/MP3. CELT 0.6.1/0.11·Ogg Vorbis는 FSB3~4만.\n" +
                "  - 레거시 리빌드 제한:\n" +
                "    * PCM24/32/Float: 레거시 파서는 PCM8/PCM16만 읽어 리빌드 불가.\n" +
                "    * XMA: 'No encoder: XMA is decode-only'로 실패, 원본 유지.\n" +
                "    * Non-interleaved IMA/VAG/GC-ADPCM: 교체 파일 블록 수가 원본과 같아야 함.\n" +
                "    * GC-ADPCM: 계수 테이블이 있는 샘플만 인코딩.\n" +
                "    * 중복 서브사운드: 다른 사운드와 데이터를 공유하는 중복 항목(FSOUND_DUPLICATE)은 원본 유지·건너뜀.\n" +
                "    * Vorbis/CELT: 1~2채널(CELT 32~96kHz), 다채널 MPEG: 4채널 이상 짝수.\n" +
                "    * 16·22.05·24kHz MPEG-2는 원본 용량에 맞춰 24·16kbps까지 하향.\n\n" +

                "● 6. 탐색 · 메타데이터 · 내보내기\n" +
                "  - Select All: 현재 트리/검색 결과 전체 체크.\n" +
                "  - Index Tools (Select/Jump)...: Jump to Index(번호 이동), Select Range(예: 1-10, 15, 20-30, 최대 100,000개).\n" +
                "  - CSV 내보내기 (Ctrl+Shift+C): 이름·인덱스·경로·포맷·채널·비트 심도·주파수·루프·GUID·확장 메타데이터를 UTF-8(BOM) CSV로 저장. 엑셀 수식 오작동 방어, 암호화 원본 경로 유지.\n" +
                "  - 클립보드: 노드 종류에 맞는 Name / Path / GUID. 암호화 파일 Path는 표시용 원본 경로.\n" +
                "  - Details 패널: 포맷·채널·샘플레이트·비트 심도·루프·3D Sound·Music Channel·Metadata Tags·Sync Points·오프셋/크기·Bank/Event/Bus 경로·GUID.\n" +
                "  - 대용량 데이터 처리:\n" +
                "    * 추출은 최대 32개 작업 병렬.\n" +
                "    * 4GiB 초과 컨테이너 오프셋은 64비트, 재생·추출은 인메모리 폴백.\n" +
                "    * 트리는 100개 단위 로드, 1,000개 단위 해제.\n\n" +

                "● 7. 오디오 분석기\n" +
                "  - 실행: Tools > Audio Analyzer..., 재생 중 오디오와 실시간 연동.\n" +
                "  - 화면 구성:\n" +
                "    * Oscilloscope/Spectrum/Spectrogram 2개 패널, 슬라이더로 분할 비율 조절.\n" +
                "    * 정적 파형 + 위상 Lissajous 벡터스코프.\n" +
                "  - 측정 항목: 채널별 RMS/Peak, Clip Events(렌더 틱 기준), DC Offset, 샘플 피크, 최대/최소 RMS.\n" +
                "  - 방송 표준: EBU R 128, ATSC A/85, ARIB TR-B32, OP-59, ITU-R BS.1770. Integrated/Short-term/Momentary LUFS, True Peak(dBTP).\n" +
                "  - 미터 제어:\n" +
                "    * Meter Response(0~99%, 기본 70%), Peak Hold(0~3000ms, 기본 2000ms), View Split, Loudness Standard.\n" +
                "    * Reset으로 누적 측정 초기화, 메인 볼륨 변경 시 분석 데이터 리셋.\n" +
                "  - 클립/표시: 클립 LED 최소 500ms 점등, DC Offset·LUFS·True Peak 측정 불가 시 n/a. 16ms 출력 버퍼·16ms 렌더 타이머.\n\n" +

                "● 8. 환경 설정\n" +
                "  - 접근: File > Settings...에서 Temporary Folder, Duplicate File Names 설정.\n" +
                "  - Temporary Folder:\n" +
                "    * 빈 값/Default: Windows 기본 임시 폴더.\n" +
                "    * Browse...: 실패 시 MessageBox 후 폴더 선택 창 재오픈.\n" +
                "    * 직접 입력: 실패 시 MessageBox 후 Settings 유지 + 경로 입력 포커스.\n" +
                "    * 거부 대상: 드라이브 루트·Windows/Program Files·사용자 프로필 루트·앱 설치 폴더·파일 경로·쓰기 불가 경로·워크스페이스명 포함 260자 초과.\n" +
                "    * 사용 범위: 리빌드 워크스페이스, 복호화 사본, vgmstream 임시 폴더, fsbankcl 캐시.\n" +
                "  - Temporary Folder 확인: 실행 중 사용할 수 없으면 기본 임시 폴더로 계속할지 확인.\n" +
                "  - Duplicate File Names: Rename automatically, Overwrite, Skip.\n" +
                "  - 저장: settings.json(실행 파일 옆, 쓰기 불가 시 %LOCALAPPDATA%\\FSB_BANK_Extractor 폴백).\n\n" +

                "● 9. 암호화 파일 및 키 탐색\n" +
                "  - Encrypted files 창: 암호화된 FSB/BANK를 열면 파일 번호·이름·폴더·키 입력·Search·Check·Search All Automatically 표시.\n" +
                "    * OK/Ctrl+Enter, 실패 시 최대 3회까지 다시 시도.\n" +
                "    * Search All Automatically: 찾은 키를 다른 항목에도 교차 적용.\n" +
                "  - 키 검증:\n" +
                "    * FSB 매직·버전·서브사운드 수·헤더/데이터 크기·코덱 ID 유효성 확인.\n" +
                "    * 64바이트 사전 확인이 판정 보류(inconclusive)면 전체 검증으로 폴백. 양쪽 64바이트 검사가 -1이면 폴백 안 함.\n" +
                "  - 비밀번호 입력: 입력값 그대로 표시, High DPI 스케일링, Windows-1252 인코딩. Windows-1252 밖 문자는 ?로 변환될 수 있음.\n" +
                "  - 복호화 사본: %TEMP%\\FSBExtractorDecrypted 또는 설정한 Temporary Folder에 저장, 현재 사용자만 접근 가능. FSB 전체 컨테이너는 1MiB, .bank 내장 페이로드는 64KB 청크로 스트리밍.\n" +
                "  - Search (자동 탐색):\n" +
                "    * 1차: 동일 폴더 Unity *.assets, 컨테이너 내부 문자열·4자 이상 반복 0 바이트.\n" +
                "    * 2차: 폴더·하위 디렉터리·게임 설치 루트.\n" +
                "  - 자동 탐색 제한:\n" +
                "    * 검색 루트 1회 15초, Unity *.assets 1GiB·64KB 스트림.\n" +
                "    * 후보 60,000개, 파일당 2MiB, 총 64MiB, 깊이 12, 최대 8스레드.\n" +
                "    * 폴더 4,096개, Unity asset당 마커 32개와 후보 64개, 폴더당 후보 4,096개.\n" +
                "  - 키 재사용: 검증된 키는 세션/공유 풀에 저장해 같은 세션의 다른 파일에 우선 사용. 공유 키 풀(최대 256개, 탐색당 16개)을 먼저 대조하고, 폴더 캐시(부분 1분·완전 2분, 최대 32개)를 재사용.\n" +
                "  - 리빌드 출력: 복호화는 임시 사본에서 수행, 결과는 재암호화되지 않은 평문. 원본 덮어쓰기 금지, 다른 이름/위치에 저장.\n\n" +

                "● 10. 단축키 모음\n" +
                "  - Ctrl+O: 파일 열기 (Open File)\n" +
                "  - Ctrl+Shift+O: 폴더 열기 (Open Folder)\n" +
                "  - Ctrl+E: 체크 항목 추출 (Extract Checked)\n" +
                "  - Ctrl+Shift+E: 전체 항목 추출 (Extract All)\n" +
                "  - Ctrl+Shift+C: CSV 내보내기 (Export CSV)\n" +
                "  - Ctrl+F: 검색 창 포커스 (Search)\n" +
                "  - ESC: 진행 중인 추출 또는 작업 취소 (Cancel)\n" +
                "  - F1: 도움말 열기 (Help)\n" +
                "  - Alt+F4: 프로그램 종료 (Exit)\n\n" +

                "● 11. 문제 해결 (FAQ)\n" +
                "  * 실행 및 초기화:\n" +
                "  - FMOD 초기화 실패: fmod.dll·fmodstudio.dll 로드 실패, BadImageFormatException, Win32 오류 193이 발생하면 실행 파일과 같은 아키텍처의 FMOD DLL이 runtime\\fmod\\native\\x64\\(_x64.exe) 또는 runtime\\fmod\\native\\x86\\(_x86.exe)에 있는지 확인합니다. x86/x64 DLL을 섞어 두면 로드되지 않으며, GitHub 릴리스 ZIP·소스 트리에는 FMOD 런타임·FSBank DLL이 없으므로 별도로 준비합니다.\n" +
                "  - ZIP 실행 파일·DLL 차단: Windows가 실행 파일이나 DLL을 차단하면 파일 속성에서 차단 해제(Unblock)를 적용합니다. 그래도 차단되면 백신·보안 프로그램의 검사·격리 기록을 확인하고, 안전한 파일임을 확인한 경우에만 예외 처리한 뒤 다시 실행합니다.\n" +
                "  - 프로그램 시작 실패·.NET Framework 오류: Windows 10/11 환경인지 확인합니다. 구버전 Windows 환경이거나 런타임이 손상된 경우 .NET Framework 4.8을 설치합니다. High DPI, Windows 긴 파일 경로, fsbankcl.exe의 Qt 6.5.3 구성 요소는 Windows 10 이상이 필요합니다.\n" +
                "  * 파일 로딩·복호화·추출:\n" +
                "  - 목록이 비어 있음: 암호화 파일이거나 지원하지 않는 레이아웃일 수 있으므로 Encrypted files 창과 logs\\ErrorLog_*.log를 확인합니다.\n" +
                "  - 소리가 나지 않음: 지원하지 않는 코덱·암호화·손상된 페이로드일 수 있으므로 먼저 WAV 추출이 성공하는지 확인합니다.\n" +
                "  - 암호화 파일 자동 키 탐색 실패: 파일 하나만 열지 말고 게임 루트 폴더나 실행 파일·*.assets·설정 파일이 포함된 상위 폴더를 File > Open Folder... 또는 드래그 앤 드롭으로 열어 탐색 범위를 넓힙니다. 오디오·실행 파일·*.assets가 모인 하위 데이터 폴더를 직접 열거나, 키를 알고 있으면 직접 입력해 Check하는 편이 더 빠릅니다. 대형 폴더는 응답성을 위해 일부만 탐색하고 결과를 캐시합니다.\n" +
                "  - 대용량 리빌드·복호화 중 디스크 공간 부족: 기본 %TEMP%(주로 C: 드라이브)의 여유 공간이 부족할 때 발생할 수 있습니다. File > Settings...의 Temporary Folder에서 여유 공간이 충분한 다른 드라이브(예: D: 드라이브)의 작업 폴더를 지정합니다. 드라이브 루트, Windows/Program Files, 사용자 프로필 루트, 앱 설치 폴더는 보안상 지정할 수 없습니다.\n" +
                "  - 특정 Opus/CELT/MPEG 항목만 추출 실패: 손상·절단된 패킷이 있거나 길이 정보가 없는 64MiB 초과 MPEG 스트림은 불완전한 WAV를 남기지 않도록 실패 처리됩니다. 상세 사유는 logs\\ErrorLog_*.log에서 확인합니다.\n" +
                "  * 오디오 리빌드:\n" +
                "  - FSB5 리빌드 실패(fsbankcl.exe·Qt6Core.dll 누락): FMOD Engine bin 폴더의 7개 파일(fsbankcl.exe, libfsbvorbis64.dll, opus.dll, Qt6Core.dll, Qt6Gui.dll, Qt6Network.dll, Qt6Widgets.dll)이 runtime\\fmod\\fsbank에 모두 있는지 확인합니다. fsbankcl.exe는 Windows 10 이상에서 동작합니다.\n" +
                "  - FSB5 리빌드 실패(대상 포맷·크기): 원본 FSB 버전·코덱에 맞는 대상 포맷인지, 원본 크기 제한을 넘지 않는지 확인합니다. 포맷별 지원 범위와 크기 제한은 5. 오디오 리빌드 (교체) 섹션을 참고합니다.\n" +
                "  - FSB5 CELT 리빌드 오류: CELT 0.6.1/0.11.0 판별이 불확실하면 버전 선택 창이 표시되며, 취소하면 빌드를 중단합니다.\n" +
                "  - XMA/AT9 리빌드 불가: XMA와 ATRAC9(AT9)은 재생·추출만 가능하며 인코더가 없어 리빌드할 수 없습니다.\n" +
                "  - Opus DLL 누락: x86은 runtime\\opus\\x86\\opus.dll, x64는 runtime\\opus\\x64\\opus.dll을 우선 확인합니다. 없으면 runtime\\fmod\\fsbank\\opus.dll → runtime\\fsbank\\opus.dll → 실행 파일 폴더의 opus.dll 순으로 찾습니다. FSBank용 Opus DLL은 runtime\\fmod\\fsbank\\opus.dll입니다.\n" +
                "  * 로그 및 오류 제보:\n" +
                "  - 오류·크래시·상세 로그: 작업 중 오류(ErrorLog_*.log), 미처리 예외(crash_*.log), 추출·리빌드 상세 로그(ExtractionLog_*.log, ExtractionLog_Single_*.log, RebuildLog_*.log)는 실행 파일 옆 logs 폴더에 저장됩니다. 실행 파일 폴더에 쓸 수 없으면 %LOCALAPPDATA%\\FSB_BANK_Extractor\\logs로, 크래시 로그는 이 경로도 쓸 수 없을 때 %TEMP%\\FSB_BANK_Extractor\\logs로 저장됩니다. 상세 로그는 Save Detailed Logs를 체크한 경우에만 기록됩니다.\n" +
                "  - GitHub Issue 제보 시 첨부 정보: 실행 파일 아키텍처(_x64.exe 또는 _x86.exe), 설치한 FMOD Engine 버전, 생성된 ErrorLog_*.log 또는 crash_*.log를 첨부합니다. 문제가 발생한 .fsb/.bank 파일명, 코덱 정보, 재현 절차를 함께 적으면 원인 파악에 도움이 됩니다.\n\n" +

                "● 12. 라이선스\n" +
                "  * 프로그램:\n" +
                "  - 프로그램 소스 코드: GNU General Public License v3.0 (GPLv3) — LICENSE\n" +
                "  - FMOD Engine 2.03.11: Firelight Technologies Pty Ltd. — FMOD EULA — LICENSES\\FMOD_LICENSE.TXT\n" +
                "    * 완성된 소프트웨어나 게임 애플리케이션의 일부로만 통합·배포할 수 있고, 게임 엔진·개발 도구 세트로는 배포할 수 없습니다.\n" +
                "    * 개인·교육·비상업적 용도는 EULA 1.2에 따라 무료로 사용할 수 있습니다. 다만 비상업적 사용은 수익 창출·후원·프로모션을 포함하지 않아야 합니다.\n" +
                "    * 상업 기업·상업 제작·하도급 용도는 상업 제품의 평가·개발 목적이 아니면 EULA 1.2의 무료 사용 범위 밖입니다.\n" +
                "    * 제한적 상업적 사용은 프로젝트 개발 예산 $600k USD 미만, 개발자 기준 연간 총매출/지원금 $200k USD 미만(비용 차감 전), 게임 애플리케이션 전용, 다른 사업자·기관의 상업적 이용 목적이 아닌 제품, fmod.com 프로필 프로젝트 등록 등 EULA 1.2의 조건을 모두 충족해야 합니다.\n" +
                "    * 무료 사용 범위를 벗어난 상업적 사용이나 EULA가 허용하지 않는 비상업적 사용에는 별도 라이선스가 필요합니다.\n" +
                "    * FMOD를 사용하는 제품에는 \"FMOD\"와 \"Firelight Technologies Pty Ltd.\"가 들어간 게임 내 크레딧을 표시해야 합니다.\n" +
                "    * FMOD SDK 파일은 재배포할 수 없고, 컴파일된 FMOD Engine 런타임 라이브러리만 배포할 수 있습니다.\n" +
                "    * 이 프로젝트의 배포물에는 FMOD 바이너리가 들어 있지 않으므로 사용자가 직접 준비해야 합니다.\n" +
                "  - 프로그램 아이콘: Google AI Studio의 Gemini 2.5 Flash Image로 제작. 프로그램 소스 코드와 동일한 GPL-3.0으로 배포.\n" +
                "  * 서드파티:\n" +
                "  - MIT License: LibAtrac9, NLayer, Newtonsoft.Json, guessfsb, VGAudio, Fmod5Sharp\n" +
                "  - LGPL-2.1-or-later: FFmpeg XMA, TwoLAME\n" +
                "  - LGPL-2.0-or-later: LAME\n" +
                "  - LGPLv3: Qt 6.5.3\n" +
                "  - LGPL-2.1: xma2-rs\n" +
                "  - BSD 3-Clause: libcelt 0.6.1, libvorbis, libogg, Opus\n" +
                "  - BSD 2-Clause: libcelt 0.11.0\n" +
                "  - GPL-2.0-or-later: fsbext\n" +
                "  - ISC License: vgmstream\n" +
                "  - 라이선스 전문: LICENSES\\ 폴더의 19개 텍스트 파일.\n\n" +

                "● 13. Special Thanks & References\n" +
                "  * 원천 아이디어 · 핵심 레퍼런스:\n" +
                "  - id-daemon: fsb_aud_extr를 통한 FMOD API 기반 FSB 추출 아이디어\n" +
                "  - Luigi Auriemma: fsbext와 암호화 FSB의 키 노출·순열 정보\n" +
                "  - hcs64: guessfsb의 구조 기반 키 검증 방식\n" +
                "  - Invo: Guitar Hero III FSB Decryptor의 8비트 순열 원출처\n" +
                "  * 이슈 제보 · 기능 제안 기여자:\n" +
                "  - Redelax: 중복 파일명 덮어쓰기 문제와 _1/_2 접미사 제안\n" +
                "  - immortalx74: 원본 이하 크기·인덱스 유지 리빌드 원칙과 다중 선택 제안\n" +
                "  - TigerShota: 대용량 BANK 중복 파일명·목록 뷰·Index Tools·Open File Location 제안\n" +
                "  - rayman3003: Same as source file 추출 경로 제안\n" +
                "  - ValtteriB77: 배치 리빌드 필요성과 Auto-Match 부분 일치 검색 제안\n" +
                "  - BekinTech: 대용량 FSB 추출 성능 사례와 샘플 제공\n" +
                "  - Hayal11: Shift2VO.bank 끝부분 절단 사례와 Fmod5Sharp 비교 정보\n" +
                "  - ELKENXVI: WRC Generations 끝부분 절단·중복 코디 음성 문제 제보\n" +
                "  - FomkaWyverno: 시작 부분이 잘리는 7,680ms 사례와 재현 파일 제보\n" +
                "  * 코드 · 라이브러리:\n" +
                "  - FSB 구조 및 디코딩: fsbext, guessfsb, vgmstream, QuickBMS\n" +
                "  - 오디오 코덱: libcelt, TwoLAME, LAME, libvorbis/libogg, libopus, LibAtrac9, NLayer\n" +
                "  - XMA 및 FMOD: FFmpeg XMA, xma2-rs, FMOD/FSBank, FMOD Ex, FMODSoundBankEditor\n";

            string helpTextEN =
                "===== FSB/BANK Extractor & Rebuilder (GUI) User Manual (EN) =====\n\n" +
                "Analyzes, plays, and extracts FSB1-5 and FSB data inside .bank files, and rebuilds replacements within the supported formats.\n\n" +
                "This program uses the FMOD Engine by Firelight Technologies Pty Ltd. Use of the FMOD Engine is governed by the FMOD EULA (LICENSES\\FMOD_LICENSE.TXT).\n\n" +
                "See section 12, License, and LICENSES\\FMOD_LICENSE.TXT for usage conditions and attribution requirements. FMOD binaries are not included in this project's distribution and must be prepared by the user.\n\n\n" +

                "● 1. File Loading & Initialization\n" +
                "  - Open File or Folder: File > Open File... / Open Folder..., or drag files/folders from Explorer into the window.\n" +
                "  - Folder Picker: Windows Explorer-style picker, supports Windows long paths.\n" +
                "  - Recursive Scan: Loading a folder scans every .bank and .fsb in its subfolders recursively (junctions and symbolic-link folders are skipped).\n" +
                "  - Container Listing: Embedded FSBs inside .bank files (any file size) and multiple concatenated FSB chunks in .fsb files up to 64 MiB are listed as container/child nodes (up to 4,096 chunks per container scan).\n" +
                "  - Supported Containers: Reads FSB1, FSB2, FSB3, FSB4, FSB5, and FSB data embedded in .bank files.\n" +
                "  - Progress: [SCANNING] -> [PRE-PROCESSING] -> [ANALYZING] -> [FINALIZING] in the status bar while loading.\n" +
                "  - Strings Bank: Files named *.strings.bank in the same folder are detected automatically to restore event and bus names; File > Load Strings Bank (Manual)... lets you choose one manually.\n" +
                "  - Temporary Cleanup: Residual workspaces and decrypted copies from earlier sessions are cleaned at startup; uses the configured Temporary Folder when set.\n" +
                "  - Encrypted Files: When encrypted FSB/BANK files are found, the Encrypted files window opens. Use per-row key entry, Check, and Search; Search All Automatically also searches empty rows. Found keys are reused, and empty rows are skipped on OK (see section 9, Encrypted Files & Key Search).\n" +
                "  - Logs:\n" +
                "    * Error, crash, extraction, and rebuild logs are written to the logs folder beside the executable.\n" +
                "    * Falls back to %LOCALAPPDATA%\\FSB_BANK_Extractor\\logs when read-only; crash logs also fall back to %TEMP%\\FSB_BANK_Extractor\\logs.\n" +
                "    * Enable Save Detailed Logs to write detailed extraction and rebuild logs.\n\n" +

                "● 2. Structure Explorer & Parsing\n" +
                "  - Parsing: FSB1-4 use the built-in binary parser; FSB5 uses the FMOD API + built-in sample-table parser.\n" +
                "  - Decoded Codecs (Uncompressed/ADPCM): PCM 8/16/24/32-bit and Float, FSB IMA and Xbox IMA, VAG, GC-ADPCM.\n" +
                "  - Decoded Codecs (Compressed): MPEG Layer II/III with NLayer fallback, CELT 0.6.1/0.11.0, Ogg Vorbis and FSB5 Vorbis, FADPCM, ATRAC9, XMA1/XMA2, and Opus.\n" +
                "  - Built-in Parser:\n" +
                "    * Codecs FMOD cannot open (CELT, ATRAC9, XMA, IMA, GC-ADPCM, Opus) are enumerated by the built-in parser.\n" +
                "    * Restores sample table, codec, frequency, channels, and loop data.\n" +
                "  - Single-Stream FSB5: Single-stream FSB5 inside .bank files is enumerated, extracted, and rebuilt.\n" +
                "  - Tail Padding: FSB5 data up to 32 bytes shorter than declared dataSize is handled.\n" +
                "  - Entry Variants: 8+4-byte entries and the NonInterleaved flag are supported.\n" +
                "  - Special Cases: Handles single streams with numSubSounds 0, dataSize 0 chunks, and free-format MPEG up to 64MiB.\n" +
                "  - Details panel: Shows format, channels, bit depth, sample rate, loop points, data offset/length, GUID, and extended metadata.\n" +
                "  - Search filter (Ctrl+F):\n" +
                "    * 500ms debounce; up to 5,000 results in a list.\n" +
                "    * Truncation alert in the status bar.\n" +
                "    * Playback, extraction, rebuild, Open File Location, and Copy Name/Path/GUID.\n" +
                "  - Right-click menu: Shows only actions for the selected node type.\n\n" +

                "● 3. Playback\n" +
                "  - Playback Engine: FSB audio uses the FMOD Core API; Studio events and banks use the Studio API; legacy/custom codecs use memory-buffer decoding. 5ms mixer timer.\n" +
                "  - Transport: Play/Pause, Stop, timeline seek bar, Volume (0-100%).\n" +
                "  - Defaults: Auto-Play on Select, volume 70%, Loop Playback and Save Detailed Logs off.\n" +
                "  - Auto-Play:\n" +
                "    * First selection plays immediately.\n" +
                "    * Rapid selections: 120ms debounce, previous session release, 50ms delay, then playback.\n" +
                "  - Loop Playback:\n" +
                "    * On: repeats the loop range, or the entire sound when no loop exists.\n" +
                "    * Off: plays once, even for looped sounds.\n" +
                "  - Playback Failure: Detailed reasons are reported to the status bar and logs; for encrypted or unsupported content, check extraction and decryption status first.\n\n" +

                "● 4. Extraction\n" +
                "  - Extraction Modes: Extract Checked / Extract All writes checked or all items as WAV. Extract This Item... in the right-click menu uses Save As for a single file.\n" +
                "  - Save Location: Same as source file (preserves folder tree), Custom path (fixed folder), or Ask every time (prompt per extraction).\n" +
                "  - Collision Policies:\n" +
                "    * Choose between Rename automatically (_1, _2), Overwrite, or Skip.\n" +
                "    * Collisions within one session use numeric suffixes regardless of policy.\n" +
                "    * Skipped items are counted separately in the summary.\n" +
                "  - File Naming Rules:\n" +
                "    * Unnamed sounds: saved as Sub_{Index}.wav.\n" +
                "    * Windows reserved names: wrapped as _CON_.\n" +
                "    * Long names: shortened to 120 UTF-16 units with an _hXXXXXXXX hash tag.\n" +
                "  - WAV Conversion:\n" +
                "    * FSB1-5 and FSB data inside .bank files are converted to standard RIFF WAV.\n" +
                "    * Codecs handled by built-in decoders are extracted without external CLI dependencies.\n" +
                "    * Legacy FSB3-4 Ogg/CELT payloads that the built-in decoder cannot handle require the vgmstream\\vgmstream-cli.exe fallback.\n" +
                "  - Progress:\n" +
                "    * Progress and current file/size are shown in the status bar; Cancel or ESC stops the operation.\n" +
                "    * Corrupt or truncated packets fail without saving incomplete WAVs.\n" +
                "    * MPEG payloads above 64MiB stream with a warning when valid sample counts exist.\n" +
                "  - Save Detailed Logs: Writes ExtractionLog_*.log / ExtractionLog_Single_*.log TSV logs to the logs folder beside the executable.\n\n" +

                "● 5. Rebuild\n" +
                "  * Common Rules:\n" +
                "  - Backup: Back up original .bank/.fsb. Some game engines reject rebuilt files based on size/hash. Write and verify a temporary file, then replace the original.\n" +
                "  - Rebuild Manager: Manages replacement lists, Target format, Auto-Match, build execution, and cancellation.\n" +
                "  - Build stages: [1/4 PREPARING] -> [2/4 BUILDING] -> [3/4 PATCHING] -> [4/4 CLEANUP].\n" +
                "  - Auto-Match: Exact Match (internal name equals filename) and Smart Match (numeric suffix normalization) search for candidates.\n" +
                "  - Replacement handling:\n" +
                "    * Matches original channels and sample rate.\n" +
                "    * Mono/stereo conversion, Catmull-Rom resampling.\n" +
                "    * Original loops, names, indices, and sample-table entries are preserved where possible.\n" +
                "    * Supported inputs: .wav, .ogg, .mp3, .flac, .aif, .aiff, .m4a.\n" +
                "  - Length Variance:\n" +
                "    * Longer replacements warn and require user confirmation before proceeding.\n" +
                "    * If output exceeds data window, FSB5 general/Opus can be saved larger (with user confirmation) into standalone .fsb or the last .bank chunk.\n" +
                "    * Intermediate chunks, legacy FSB, and direct-record paths cannot expand windows and will keep original or fail.\n" +
                "  - Length Tolerance: 5ms or 0.5% of original, capped at 50ms. Larger differences are marked [LONG]/[SHORT]; unsupported files [ERR].\n" +
                "  - Loop Sanitization: Unwanted smpl chunks in replacements for non-looping originals are removed.\n" +
                "  - Name table: temporary name tables added by the build tool are removed if the original FSB5 lacked one.\n" +
                "  - Two-container .bank: Rebuilds only the selected FSB; other container indices are skipped with a warning.\n" +
                "  * FSB5 Rebuilding:\n" +
                "  - General FSB5:\n" +
                "    * fsbankcl.exe builds Vorbis, FADPCM, PCM (16-bit), or Opus.\n" +
                "    * PCM8/24/32/Float sources are converted to one of these four supported formats.\n" +
                "    * Vorbis quality auto-searches iteratively to stay within original capacity.\n" +
                "  - FSB5 CELT: libcelt re-encodes the same codec directly in-place (1-2 channels, 32-96 kHz). If 0.6.1/0.11.0 detection is inconclusive, a selection dialog prompts before building; cancel stops the build.\n" +
                "  - FSB5 MPEG:\n" +
                "    * Same-codec MPEG re-encode and direct write into the original data window (LAME). Rebuild Manager entry requires fsbankcl.exe. Target MPEG/Vorbis/FADPCM/PCM/Opus.\n" +
                "    * New MPEG streams larger than the original window fail.\n" +
                "    * Converting non-MPEG sources to MPEG is blocked.\n" +
                "  - FSB5 IMA / GC-ADPCM:\n" +
                "    * Re-encodes the same codec while preserving sample tables, names, rates, channels, sample counts, offsets/lengths, and loops.\n" +
                "    * If the result exceeds the original area, the item keeps the original and warns. If all attempted replacements overflow, the rebuild fails.\n" +
                "    * 1-2ch Xbox IMA and 3ch+/NonInterleaved FSB IMA layouts are supported.\n" +
                "  - FSB5 Opus:\n" +
                "    * Supports Opus source/target and Vorbis/FADPCM/PCM conversion.\n" +
                "    * 44.1kHz sources resample to 48kHz (valid Opus rates: 8/12/16/24/48kHz).\n" +
                "    * Opus-source rebuilding creates a new FSB5 container, regenerating GUID and header flags. Loop points are adjusted by time when resampling 44.1→48kHz.\n" +
                "  - Unsupported: FSB5 XMA/ATRAC9 (decode/extract only), FSB5 VAG (no parser/path).\n" +
                "  - Required DLLs: General FSB5 requires runtime\\fmod\\fsbank\\fsbankcl.exe plus Qt/codec DLLs; CELT/IMA/GC paths work without fsbankcl. With default %TEMP%, fsbankcl cache uses Documents\\FMOD SoundBank Generator\\Cache.\n" +
                "  * Legacy FSB (FSB1-4):\n" +
                "  - In-Place Splice: Preserves original container structure and codecs without fsbankcl.exe using built-in encoders.\n" +
                "    * Supported Targets: PCM8/16, IMA/Xbox IMA, VAG, GC-ADPCM, MP2/MP3. CELT 0.6.1/0.11 and Ogg Vorbis only for FSB3-4.\n" +
                "  - Legacy Constraints:\n" +
                "    * PCM24/32/Float: Legacy parser reads only PCM8/PCM16, so these cannot be rebuilt.\n" +
                "    * XMA: Fails with 'No encoder: XMA is decode-only' without modifying the original.\n" +
                "    * Non-interleaved IMA/VAG/GC-ADPCM: Replacements must have the same block count as the original.\n" +
                "    * GC-ADPCM: Only samples with coefficient tables can be encoded.\n" +
                "    * Duplicate Sub-Sounds: Shared samples (FSOUND_DUPLICATE) are skipped without modifying the original.\n" +
                "    * Vorbis/CELT are limited to 1-2 channels (CELT 32-96 kHz); multichannel MPEG requires 4 or more even channels.\n" +
                "    * 16/22.05/24 kHz MPEG-2 steps down to 24/16 kbps to fit original capacity.\n\n" +

                "● 6. Exploration · Metadata · Export\n" +
                "  - Bulk Selection: Select All checks every visible item in the tree or search results.\n" +
                "  - Index Tools (Select/Jump)...: Jump to Index and Select Range (e.g. 1-10, 15, 20-30; up to 100,000 items) for large archives.\n" +
                "  - CSV export (Ctrl+Shift+C): name, index, path, format, channels, bit depth, frequency, loop, GUID, and metadata as UTF-8(BOM) CSV. Prevents spreadsheet formula injection; preserves encrypted original paths.\n" +
                "  - Clipboard Copy: node-appropriate Name, Display Path (encrypted files use the original display path), or GUID.\n" +
                "  - Details panel: Shows format, channels, sample rate, bit depth, loop, 3D Sound, Music Channel, Metadata Tags, Sync Points, offset/size, Bank/Event/Bus paths, and GUID.\n" +
                "  - High-Capacity Engine:\n" +
                "    * Parallel extraction across up to 32 partitions.\n" +
                "    * 64-bit offsets for >4GiB archives; playback and extraction use in-memory fallback.\n" +
                "    * Tree loads 100 items at a time and clears 1,000 at a time.\n\n" +

                "● 7. Audio Analyzer\n" +
                "  - Access: Open with Tools > Audio Analyzer...; runs in real-time sync with active playback.\n" +
                "  - Visualizers:\n" +
                "    * Oscilloscope, Frequency Spectrum, and Spectrogram across two resizable panes.\n" +
                "    * Static waveform view and Lissajous phase vectorscope.\n" +
                "  - Measurements: Per-channel RMS/Peak, Clip Events (per render tick), DC offset, sample peak, and max/min RMS.\n" +
                "  - Broadcast standards: Supports EBU R 128, ATSC A/85, ARIB TR-B32, OP-59, and ITU-R BS.1770 (Integrated, Short-term, Momentary LUFS, and True Peak dBTP).\n" +
                "  - Meter Controls:\n" +
                "    * Adjustable Meter Response (0-99%, default 70%), Peak Hold (0-3000ms), View Split, and Loudness Standard.\n" +
                "    * Reset clears accumulated statistics; main volume adjustments reset analysis data.\n" +
                "  - Clip/display: clip LEDs stay lit at least 500ms; unmeasurable metrics show n/a; 16ms output buffers and 16ms render timers.\n\n" +

                "● 8. Settings\n" +
                "  - Access: File > Settings... configures Temporary Folder and Duplicate File Names.\n" +
                "  - Temporary Folder:\n" +
                "    * Blank/Default: Uses Windows temporary directory.\n" +
                "    * Browse...: Shows an error message and re-opens on selection failure.\n" +
                "    * Direct Input: shows a MessageBox, keeps Settings open, and re-focuses the field on validation failure.\n" +
                "    * Rejected: Drive roots, Windows/Program Files, user profile root, app install folder, file paths, unwritable paths, and names over 260 chars including workspace.\n" +
                "    * Used for: Rebuild workspaces, decrypted copies, vgmstream caches, and fsbankcl cache.\n" +
                "  - Temporary Folder check: If unavailable, confirm whether to continue in the default temp folder.\n" +
                "  - Duplicate File Names: Choose Rename automatically, Overwrite, or Skip.\n" +
                "  - Persistence: Saved in settings.json beside the executable, falling back to %LOCALAPPDATA%\\FSB_BANK_Extractor.\n\n" +

                "● 9. Encrypted Files & Key Search\n" +
                "  - Encrypted files window: opening encrypted FSB/BANK shows file number, name, folder, key field, Search, Check, and Search All Automatically.\n" +
                "    * OK/Ctrl+Enter; up to 3 attempts per row.\n" +
                "    * Search All Automatically: found keys are applied to other rows.\n" +
                "  - Key Validation:\n" +
                "    * Verifies FSB magic, version, sample count, header/data sizes, and codec ID.\n" +
                "    * Full verification is used when the 64-byte pre-check is inconclusive. No fallback when both 64-byte checks return -1.\n" +
                "  - Password input: shown as typed, DPI-aware, Windows-1252. Characters outside Windows-1252 may become '?'.\n" +
                "  - Decrypted Copies: Stored in %TEMP%\\FSBExtractorDecrypted or configured Temporary Folder, current-user only. Whole FSB containers use 1MiB chunks; .bank embedded payloads use 64KB chunks.\n" +
                "  - Search:\n" +
                "    * First: same-folder Unity *.assets; container strings and 4+ repeated zero bytes.\n" +
                "    * Second: folder, subfolder, and game root.\n" +
                "  - Search limits:\n" +
                "    * 15s per search root; Unity assets 1GiB/64KB streams.\n" +
                "    * 60,000 candidates, 2MiB per file, 64MiB total, depth 12, 8 threads.\n" +
                "    * Folders 4,096; per-asset markers 32 and candidates 64; per-folder candidates 4,096.\n" +
                "  - Key reuse: Validated keys are cached in the session/shared pool and tried on remaining files. The shared key pool (max 256, 16 per search) is checked first; the folder cache (partial 1 min, complete 2 min, max 32) is reused.\n" +
                "  - Rebuild output: Decrypted outputs are plaintext, not re-encrypted. Do not overwrite originals; save to a new name/location.\n\n" +

                "● 10. Keyboard Shortcuts\n" +
                "  - Ctrl+O: Open File\n" +
                "  - Ctrl+Shift+O: Open Folder\n" +
                "  - Ctrl+E: Extract Checked\n" +
                "  - Ctrl+Shift+E: Extract All\n" +
                "  - Ctrl+Shift+C: Export CSV\n" +
                "  - Ctrl+F: Search filter\n" +
                "  - ESC: Cancel active extraction or operation\n" +
                "  - F1: Help\n" +
                "  - Alt+F4: Exit\n\n" +

                "● 11. Troubleshooting (FAQ)\n" +
                "  * Startup & Initialization:\n" +
                "  - FMOD initialization failure: If fmod.dll or fmodstudio.dll fails to load, or BadImageFormatException / Win32 error 193 occurs, check that the FMOD DLLs matching the executable architecture are in runtime\\fmod\\native\\x64\\ (for _x64.exe) or runtime\\fmod\\native\\x86\\ (for _x86.exe). Mixing x86 and x64 DLLs prevents loading; GitHub release ZIPs and source trees do not include FMOD runtime or FSBank DLLs, so prepare them separately.\n" +
                "  - Blocked ZIP executable/DLL: If Windows blocks an executable or DLL, clear Unblock in the file Properties. If it is still blocked, check your antivirus/security program's scan and quarantine logs, add an exclusion only after confirming the file is safe, and try again.\n" +
                "  - Startup failure / .NET Framework error: Confirm that you are running Windows 10/11, and install .NET Framework 4.8 if you are on an older Windows version or the runtime is corrupted. High DPI, Windows long paths, and Qt 6.5.3 used by fsbankcl.exe require Windows 10 or later.\n" +
                "  * File Loading, Decryption & Extraction:\n" +
                "  - Empty list: The file may be encrypted or use an unsupported layout; check the Encrypted files window and logs\\ErrorLog_*.log.\n" +
                "  - No sound: The codec may be unsupported, encrypted, or have a corrupted payload; check whether WAV extraction succeeds first.\n" +
                "  - Automatic key search fails: Instead of opening a single file, open the game root folder or the parent folder containing executables, *.assets, and config files via File > Open Folder... or drag-and-drop to widen the search scope. Opening the data subfolder containing audio, executables, and *.assets, or checking a known key directly with Check, is faster; large folders are partially scanned and cached for responsiveness.\n" +
                "  - Out of disk space during large rebuilds/decryption: The default %TEMP% drive (usually C:) may have insufficient free space. Open File > Settings... and set Temporary Folder to a working folder on a drive with sufficient free space (e.g., D:). Drive roots, Windows/Program Files, the user profile root, and the app install folder cannot be selected for safety.\n" +
                "  - Only specific Opus/CELT/MPEG items fail to extract: Corrupt or truncated packets, or MPEG streams over 64MiB without length metadata, fail without saving incomplete WAV files; check logs\\ErrorLog_*.log for details.\n" +
                "  * Audio Rebuild:\n" +
                "  - FSB5 rebuild failure (missing fsbankcl.exe / Qt6Core.dll): Verify that all 7 files from the FMOD Engine bin folder (fsbankcl.exe, libfsbvorbis64.dll, opus.dll, Qt6Core.dll, Qt6Gui.dll, Qt6Network.dll, Qt6Widgets.dll) are in runtime\\fmod\\fsbank\\. fsbankcl.exe requires Windows 10 or later.\n" +
                "  - FSB5 rebuild failure (target format/size): Verify that the target format matches the source FSB version and codec and that the original size limit is not exceeded; see section 5, Rebuild, for supported formats and size limits.\n" +
                "  - FSB5 CELT revision error: If CELT 0.6.1/0.11.0 detection is inconclusive, a version-selection dialog appears; canceling aborts the build.\n" +
                "  - XMA/AT9 rebuild unavailable: XMA and ATRAC9 (AT9) are decode/extract-only and cannot be rebuilt because no encoder is provided.\n" +
                "  - Missing Opus DLL: Check runtime\\opus\\x86\\opus.dll (x86) and runtime\\opus\\x64\\opus.dll (x64) first. If missing, the loader tries runtime\\fmod\\fsbank\\opus.dll, runtime\\fsbank\\opus.dll, then opus.dll in the executable folder, in that order. The FSBank copy is runtime\\fmod\\fsbank\\opus.dll.\n" +
                "  * Logs & Issue Reporting:\n" +
                "  - Error, crash, and detailed logs: Runtime errors (ErrorLog_*.log), unhandled exceptions (crash_*.log), and detailed extraction/rebuild logs (ExtractionLog_*.log, ExtractionLog_Single_*.log, RebuildLog_*.log) are saved in the logs folder next to the executable. If the executable folder is not writable, logs go to %LOCALAPPDATA%\\FSB_BANK_Extractor\\logs; crash logs go to %TEMP%\\FSB_BANK_Extractor\\logs when that location is also unwritable. Detailed logs are written only when Save Detailed Logs is enabled.\n" +
                "  - GitHub Issue information: Attach the executable architecture used (_x64.exe or _x86.exe), installed FMOD Engine version, and the generated ErrorLog_*.log or crash_*.log. Include the affected .fsb/.bank filename, codec information, and reproduction steps if possible; they help with diagnosis.\n\n" +

                "● 12. License\n" +
                "  * Program:\n" +
                "  - Program source code: GNU General Public License v3.0 (GPLv3) — LICENSE\n" +
                "  - FMOD Engine 2.03.11: Firelight Technologies Pty Ltd. — FMOD EULA — LICENSES\\FMOD_LICENSE.TXT\n" +
                "    * FMOD Engine may only be integrated and distributed as part of a finished software application or game application, and may not be distributed as part of a game engine or development toolset.\n" +
                "    * EULA 1.2 permits personal, educational, and non-commercial use free of charge. Non-commercial use must not involve monetisation, sponsorship, or promotion.\n" +
                "    * Use in a commercial enterprise, commercial production, or subcontracting is outside the EULA 1.2 free-use scope, except for evaluation or development of a commercial product.\n" +
                "    * Limited commercial use requires meeting all EULA 1.2 conditions, including a project development budget under $600k USD, developer's annual gross revenue/funding under $200k USD before expenses, game-application-only scope, no commercial exploitation by another business or institution, and project registration on your fmod.com profile.\n" +
                "    * Commercial use outside the free-use scope, or non-commercial use not permitted by this EULA, requires a separate license.\n" +
                "    * Products using FMOD must include an in-game credit line containing \"FMOD\" and \"Firelight Technologies Pty Ltd.\".\n" +
                "    * FMOD SDK files may not be redistributed; only compiled FMOD Engine runtime libraries may be distributed.\n" +
                "    * FMOD binaries are not included in this project's distribution and must be prepared by the user.\n" +
                "  - Program icon: Made with Google AI Studio's Gemini 2.5 Flash Image. Distributed under the same GPL-3.0 as the program source code.\n" +
                "  * Third-party:\n" +
                "  - MIT License: LibAtrac9, NLayer, Newtonsoft.Json, guessfsb, VGAudio, Fmod5Sharp\n" +
                "  - LGPL-2.1-or-later: FFmpeg XMA, TwoLAME\n" +
                "  - LGPL-2.0-or-later: LAME\n" +
                "  - LGPLv3: Qt 6.5.3\n" +
                "  - LGPL-2.1: xma2-rs\n" +
                "  - BSD 3-Clause: libcelt 0.6.1, libvorbis, libogg, Opus\n" +
                "  - BSD 2-Clause: libcelt 0.11.0\n" +
                "  - GPL-2.0-or-later: fsbext\n" +
                "  - ISC License: vgmstream\n" +
                "  - License Notices: Full legal texts are available in the 19 files located under LICENSES\\.\n\n" +

                "● 13. Special Thanks & References\n" +
                "  * Foundational ideas & references:\n" +
                "  - id-daemon: FMOD API based FSB extraction idea through fsb_aud_extr\n" +
                "  - Luigi Auriemma: fsbext and encrypted-FSB key exposure/permutation information\n" +
                "  - hcs64: structural key validation approach in guessfsb\n" +
                "  - Invo: original 8-bit permutation used by Guitar Hero III FSB Decryptor\n" +
                "  * Issue reports & feature suggestions:\n" +
                "  - Redelax: duplicate output filename overwrite problem and _1/_2 suffix proposal\n" +
                "  - immortalx74: original-or-smaller rebuild rule, index preservation, and multi-select\n" +
                "  - TigerShota: large BANK duplicate-name handling, list view, Index Tools, and Open File Location\n" +
                "  - rayman3003: Same as source file extraction path proposal\n" +
                "  - ValtteriB77: batch rebuild need and Auto-Match partial-name search proposal\n" +
                "  - BekinTech: large-FSB extraction performance case and sample files\n" +
                "  - Hayal11: Shift2VO.bank tail truncation case and Fmod5Sharp comparison\n" +
                "  - ELKENXVI: WRC Generations tail truncation and duplicate voice report\n" +
                "  - FomkaWyverno: 7,680ms start-truncation case and reproduction file\n" +
                "  * Code & libraries:\n" +
                "  - FSB Structure & Extraction: fsbext, guessfsb, vgmstream, QuickBMS\n" +
                "  - Codecs: libcelt, TwoLAME, LAME, libvorbis/libogg, libopus, LibAtrac9, NLayer\n" +
                "  - XMA & FMOD: FFmpeg XMA, xma2-rs, FMOD/FSBank, FMOD Ex, FMODSoundBankEditor\n";

            return language == HelpLanguage.Korean ? helpTextKR : helpTextEN;
        }
        #endregion
    }
}