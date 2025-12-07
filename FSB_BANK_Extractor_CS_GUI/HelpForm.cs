/**
 * @file HelpForm.cs
 * @brief Provides a form to display help and license information for the application.
 * @author (Github) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This form uses a TabControl to separate help content by language (Korean and English).
 * Completely revised based on deep code analysis to include every feature and logic.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Last Update: 2025-12-08
 */

using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace FSB_BANK_Extractor_CS_GUI
{
    public partial class HelpForm : Form
    {
        /// <summary>
        /// Initializes a new instance of the HelpForm class.
        /// </summary>
        public HelpForm()
        {
            InitializeComponent();
            LoadHelpContent();
        }

        /// <summary>
        /// Loads and assigns the help and license content to the form's controls.
        /// </summary>
        private void LoadHelpContent()
        {
            // Define the Korean help content string based on precise code analysis.
            string helpTextKR =
                "===== FSB/BANK Extractor GUI 사용 설명서 (KR) =====\n\n" +
                "본 프로그램은 FMOD 오디오 엔진(v2.03.06)을 기반으로 .bank 및 .fsb 파일을 분석, 재생, 추출하고,\n" +
                "외부 fsbankcl 툴을 이용하여 오디오를 안전하게 교체(Rebuild)하는 통합 솔루션입니다.\n\n\n" +

                "● 1. 파일 불러오기 및 초기화\n" +
                "  - 파일 열기 (Open File): 'File' 메뉴 또는 탐색기에서 파일을 프로그램으로 드래그 앤 드롭(Drag & Drop)하여 불러옵니다.\n" +
                "  - 폴더 열기 (Open Folder): 지정된 폴더 하위의 모든 .bank, .fsb 파일을 재귀적으로 검색하여 로드합니다.\n" +
                "  - 병렬 처리: 파일 로딩 시 멀티스레드(최대 4개)를 사용하여 대량의 파일도 빠르게 분석합니다.\n" +
                "  - Strings Bank: 오디오 이름을 복원하기 위해 *.strings.bank 파일을 자동으로 감지합니다.\n" +
                "    (감지 실패 시 'File' -> 'Load Strings Bank (Manual)...'로 수동 로드 가능)\n\n" +

                "● 2. 구조 탐색 및 스마트 검색\n" +
                "  - 계층 뷰 (Tree View): Bank -> FSB -> Audio/Event 계층 구조를 아이콘과 함께 시각화합니다.\n" +
                "  - 상세 정보 (Details): 우측 패널에서 포맷, 채널, 비트 심도, 루프 구간, 데이터 크기, GUID 등을 확인합니다.\n" +
                "  - 스마트 검색 (Ctrl+F): 검색어 입력 시 0.5초 딜레이 후 리스트 뷰로 전환됩니다.\n" +
                "    * 결과 기능: 검색 결과에서 바로 재생, 추출, 리빌드가 가능합니다.\n" +
                "    * 위치 찾기: 결과 항목 우클릭 -> 'Open File Location' 시 트리 구조의 원본 위치로 이동합니다.\n" +
                "    * 데이터 복사: 우클릭 메뉴에서 이름, 경로, GUID를 클립보드로 복사할 수 있습니다.\n\n" +

                "● 3. 오디오 재생 시스템\n" +
                "  - 재생 엔진: FMOD Core(Raw Audio) 및 Studio(Event) 시스템을 모두 지원합니다.\n" +
                "  - 제어 패널: 재생/일시정지, 정지, 탐색 바(Seek Bar), 볼륨 슬라이더를 제공합니다.\n" +
                "  - Loop (반복): 체크 시 파일 헤더에 기록된 Loop Start/End 지점을 반영하여 완벽하게 루프 재생합니다.\n" +
                "  - Auto-Play: 체크 시 리스트에서 항목을 선택할 때마다 자동으로 재생을 시작합니다.\n\n" +

                "● 4. 추출 시스템 (Extraction)\n" +
                "  - 추출 포맷: 모든 오디오는 표준 WAV 헤더(RIFF)가 포함된 파일로 변환됩니다.\n" +
                "  - 추출 모드:\n" +
                "    1. Extract Checked (Ctrl+E): 체크박스에 선택된 항목들만 추출합니다.\n" +
                "    2. Extract All (Ctrl+Shift+E): 현재 로드된 모든 파일의 오디오를 추출합니다.\n" +
                "    3. Single Extract: 특정 오디오 우클릭 -> 'Extract This Item...'으로 즉시 추출합니다.\n" +
                "  - 저장 경로 옵션 (Combo Box): 추출할 기준 위치(Base Path)를 설정합니다.\n" +
                "    1. Same as source file: 원본 파일이 위치한 경로를 기준으로 잡습니다.\n" +
                "    2. Custom path: 사용자가 설정한 고정 폴더를 기준으로 잡습니다.\n" +
                "    3. Ask every time: 매번 기준 위치를 묻습니다.\n" +
                "  - 자동 폴더 생성 규칙:\n" +
                "    선택한 경로 옵션과 무관하게, 파일 정리를 위해 다음과 같은 하위 폴더가 자동으로 생성됩니다.\n" +
                "    * 단일 FSB 인식 시: '[파일명]' 이름의 폴더를 생성하여 저장합니다.\n" +
                "    * 다중 FSB(2개 이상) 인식 시: '[파일명]_[내부FSB명]' 형식의 폴더를 생성하여 구분 저장합니다.\n" +
                "  - 상세 로그 (Verbose Log): 체크 시 추출 성공 여부, 포맷, 소요 시간 등이 기록된 로그 파일을 생성합니다.\n\n" +

                "● 5. 리빌드 및 리패킹 (Rebuilding) [고급 기능]\n" +
                "  * 필수 조건: 프로그램 실행 폴더에 'fsbankcl.exe' 파일이 존재해야 합니다.\n" +
                "  - 개요: 원본 .bank/.fsb 파일 구조를 유지한 채 특정 사운드만 교체합니다.\n" +
                "  - 프로세스: 작업 공간 생성 -> 전체 서브 사운드 분해 -> 타겟 사운드 교체 -> 재압축 -> 원본 파일 패치.\n" +
                "  - 용량 최적화 알고리즘 (Size Patching Logic):\n" +
                "    원본 파일의 오프셋 구조를 깨지 않기 위해, 교체되는 FSB 데이터는 원본 청크 크기보다 작거나 같아야 합니다.\n" +
                "    1. 품질 조절 가능 포맷 (Vorbis):\n" +
                "       - '이진 탐색(Binary Search)' 알고리즘이 작동하여, 원본 용량 제한에 딱 맞출 때까지\n" +
                "         압축 품질(Quality 0~100)을 자동으로 조절하며 반복 빌드합니다.\n" +
                "    2. 고정 포맷 (PCM, FADPCM):\n" +
                "       - 결과물이 원본보다 작을 경우: 남은 공간을 0(Padding)으로 채워 오프셋을 맞춥니다.\n" +
                "       - 결과물이 원본보다 클 경우: .bank 파일 파손 위험 경고창을 띄우며, 사용자 동의 하에 진행 가능합니다.\n" +
                "         (주의: 원본보다 큰 데이터는 독립적인 .fsb 파일로 저장할 때만 안전합니다.)\n\n" +

                "● 6. 데이터 관리 도구\n" +
                "  - Index Tools (폴더 우클릭): 많은 오디오가 들어있는 FSB에서 유용합니다.\n" +
                "    * Jump: 특정 인덱스 번호로 즉시 이동합니다.\n" +
                "    * Select Range: '1-10, 15, 20-30' 형식으로 범위를 입력하여 일괄 체크합니다.\n" +
                "  - CSV 내보내기 (Ctrl+Shift+C): 현재 트리 구조의 모든 메타데이터(경로, 인덱스, 포맷, 채널, 루프, GUID 등)를 엑셀 호환 CSV 파일로 내보냅니다.\n\n" +

                "● 7. 단축키 (Keyboard Shortcuts)\n" +
                "  - Ctrl + O : 파일 열기\n" +
                "  - Ctrl + Shift + O : 폴더 열기\n" +
                "  - Ctrl + E : 체크 항목 추출\n" +
                "  - Ctrl + Shift + E : 전체 추출\n" +
                "  - Ctrl + Shift + C : CSV 내보내기\n" +
                "  - Ctrl + F : 검색창 포커스\n" +
                "  - F1 : 도움말 창 열기\n\n" +

                "● 8. 문제 해결 (Troubleshooting)\n" +
                "  - 리빌드 실패: 'fsbankcl.exe'가 없거나, 교체할 파일이 너무 커서 최저 품질로도 원본 크기를 맞출 수 없는 경우입니다.\n" +
                "  - 재생 소리가 안 남: 지원되지 않는 코덱이거나 암호화된 파일일 수 있습니다. (FMOD 에러 로그 확인)\n\n" +

                "● 9. 라이선스 및 저작권 정보 (License Information)\n" +
                "  - FMOD Engine: 본 프로그램은 FMOD Engine (Core/Studio API) 2.03.06 버전을 사용하였습니다.\n" +
                "    - FMOD Engine 저작권: © Firelight Technologies Pty Ltd.\n" +
                "    - FMOD Engine은 라이선스 계약에 따라 사용되었습니다. 자세한 사항은 FMOD_LICENSE.TXT를 참조하십시오.\n" +
                "  - 아이콘 출처: 'Unboxing icons' created by Graphix's Art - Flaticon.\n" +
                "    - URL: https://www.flaticon.com/free-icons/unboxing\n" +
                "  - 프로그램 라이선스: 본 프로그램의 소스 코드(FMOD 엔진 제외)는 GNU General Public License v3.0 하에 배포됩니다.";

            // Define the English help content string based on precise code analysis.
            string helpTextEN =
                "===== FSB/BANK Extractor GUI User Manual (EN) =====\n\n" +
                "This application utilizes the FMOD Engine (v2.03.06) to analyze, play, and extract .bank/.fsb files.\n" +
                "It integrates with 'fsbankcl' to provide a robust audio rebuilding/replacement feature.\n\n\n" +

                "● 1. File Loading & Initialization\n" +
                "  - Open File: Use 'File' menu or Drag & Drop files from Explorer onto the application.\n" +
                "  - Open Folder: Recursively scans a directory for all .bank and .fsb files.\n" +
                "  - Performance: Uses multi-threaded scanning (max 4 threads) for fast loading.\n" +
                "  - Strings Bank: Automatically detects *.strings.bank files to resolve filenames.\n" +
                "    (If detection fails, use 'File' -> 'Load Strings Bank (Manual)...')\n\n" +

                "● 2. Structure Explorer & Smart Search\n" +
                "  - Tree View: Visualizes the hierarchy (Bank -> FSB -> Audio/Events) with icons.\n" +
                "  - Details Panel: Displays Format, Channels, Bit-depth, Loop Points, Data Size, and GUIDs.\n" +
                "  - Smart Search (Ctrl+F): Filters items into a list view after a short typing delay.\n" +
                "    * Actions: You can Play, Extract, and Rebuild directly from search results.\n" +
                "    * Locate: Right-click -> 'Open File Location' jumps to the node in the main tree.\n" +
                "    * Copy Data: Right-click to copy Name, Path, or GUID to clipboard.\n\n" +

                "● 3. Audio Playback System\n" +
                "  - Engine: Supports both Raw FSB streams (Core) and FMOD Studio Events.\n" +
                "  - Controls: Play/Pause, Stop, Seek Bar, and Volume Slider.\n" +
                "  - Loop: When checked, playback adheres to the loop start/end points defined in the file.\n" +
                "  - Auto-Play: When checked, selecting an item in the list starts playback immediately.\n\n" +

                "● 4. Extraction System\n" +
                "  - Format: All audio is converted to standard WAV files with proper RIFF headers.\n" +
                "  - Modes:\n" +
                "    1. Extract Checked (Ctrl+E): Exports only checked items.\n" +
                "    2. Extract All (Ctrl+Shift+E): Exports all loaded audio assets.\n" +
                "    3. Single Extract: Right-click item -> 'Extract This Item...'.\n" +
                "  - Path Options (Combo Box): Sets the base directory for extraction.\n" +
                "    1. Same as source file: Uses the directory where the source file is located.\n" +
                "    2. Custom path: Uses a user-defined fixed directory.\n" +
                "    3. Ask every time: Prompts for the base location on each operation.\n" +
                "  - Automatic Folder Generation:\n" +
                "    Regardless of the path option, subfolders are created automatically:\n" +
                "    * Single FSB detected: Creates a folder named '[FileName]'.\n" +
                "    * Multiple FSBs detected: Creates folders named '[FileName]_[InternalFSBName]'.\n" +
                "  - Verbose Log: Generates a detailed log file with timestamp, success status, and format info.\n\n" +

                "● 5. Rebuilding & Repacking [Advanced]\n" +
                "  * Requirement: 'fsbankcl.exe' must be in the app directory.\n" +
                "  - Concept: Replaces specific audio data while preserving the original Bank structure.\n" +
                "  - Process: Create Workspace -> Extract Subsounds -> Replace -> Repack -> Patch Original.\n" +
                "  - Size Optimization Logic:\n" +
                "    To avoid corrupting the .bank file offsets, the new data must fit within the original chunk size.\n" +
                "    1. Variable Quality Formats (Vorbis):\n" +
                "       - Uses a 'Binary Search' algorithm to automatically find the highest Quality (0-100)\n" +
                "         that fits within the original size limit.\n" +
                "    2. Fixed Formats (PCM, FADPCM):\n" +
                "       - If Smaller: The remaining space is filled with zeros (Padding) to match offsets.\n" +
                "       - If Larger: A Warning is displayed. You can proceed at your own risk.\n" +
                "         (Warning: Oversized data is unsafe for .bank files, but okay for standalone .fsb files.)\n\n" +

                "● 6. Data Management Tools\n" +
                "  - Index Tools (Right-click Folder): Useful for FSBs with many subsounds.\n" +
                "    * Jump: Scroll to a specific index number immediately.\n" +
                "    * Select Range: Batch check items using syntax like '1-10, 15, 20-30'.\n" +
                "  - CSV Export (Ctrl+Shift+C): Exports all tree metadata (Path, Index, Format, Loop, GUID, etc.)\n" +
                "    to an Excel-compatible CSV file.\n\n" +

                "● 7. Keyboard Shortcuts\n" +
                "  - Ctrl + O : Open File\n" +
                "  - Ctrl + Shift + O : Open Folder\n" +
                "  - Ctrl + E : Extract Checked\n" +
                "  - Ctrl + Shift + E : Extract All\n" +
                "  - Ctrl + Shift + C : Export CSV\n" +
                "  - Ctrl + F : Focus Search\n" +
                "  - F1 : Open Help\n\n" +

                "● 8. Troubleshooting\n" +
                "  - Rebuild Failed: 'fsbankcl.exe' is missing, or the file is too large to fit even at lowest quality.\n" +
                "  - No Sound: Codec might be unsupported or file is encrypted (Check FMOD error logs).\n\n" +

                "● 9. License Information\n" +
                "  - FMOD Engine: This program uses FMOD Engine (Core/Studio API) version 2.03.06.\n" +
                "    - Copyright © Firelight Technologies Pty Ltd.\n" +
                "    - Used under license agreement. Refer to FMOD_LICENSE.TXT for details.\n" +
                "  - Icon Attribution: 'Unboxing icons' created by Graphix's Art - Flaticon.\n" +
                "    - URL: https://www.flaticon.com/free-icons/unboxing\n" +
                "  - Source Code License: The code for this program (excluding FMOD Engine) is distributed under the GNU General Public License v3.0.";

            // Assign the help text to the RichTextBox control in each tab.
            richTextBoxKorean.Text = helpTextKR;
            richTextBoxEnglish.Text = helpTextEN;

            // Set the selection start to the beginning to ensure the scrollbar is at the top.
            richTextBoxKorean.Select(0, 0);
            richTextBoxEnglish.Select(0, 0);
        }
    }
}