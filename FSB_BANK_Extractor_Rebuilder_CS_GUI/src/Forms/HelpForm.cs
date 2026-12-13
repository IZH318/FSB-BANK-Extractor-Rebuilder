/**
 * @file HelpForm.cs
 * @brief Provides a form to display help and license information for the application.
 * @author (GitHub) IZH318 (https://github.com/IZH318)
 *
 * @details
 * This form uses a TabControl to separate help content by language (Korean and English).
 * The content has been thoroughly revised based on a deep analysis of the application's codebase.
 * It now accurately reflects features like the Hybrid Parsing Engine, FSB1-5 rebuilding,
 * and the automatic temp-file cleanup, ensuring users have precise technical information.
 *
 * Technical Environment:
 *  - Target Framework: .NET Framework 4.8
 *  - Key Dependencies: none
 *  - Last Update: 2026-12-14
 */

using System.Windows.Forms;

namespace FSB_BANK_Extractor_Rebuilder_CS_GUI
{
    public partial class HelpForm : Form
    {
        #region Dialog Construction
        /// <summary>
        /// Initializes a new instance of the HelpForm class.
        /// </summary>
        public HelpForm()
        {
            InitializeComponent();
            LoadHelpContent();
        }

        #endregion
        #region Language Selection & Text Loading
        /// <summary>
        /// Loads and assigns the help and license content to the form's controls.
        /// </summary>
        private void LoadHelpContent()
        {
            string helpTextKR =
                "===== FSB/BANK Extractor & Rebuilder (GUI) 사용 설명서 (KR) =====\n\n" +
                "본 프로그램은 FMOD 오디오 엔진과 자체 FSB 파서를 결합해 FSB1~5와 .bank 내부 FSB를 분석·재생·추출하고, 지원 범위에서 원본 오디오를 교체해 리빌드하는 GUI 도구입니다.\n\n\n" +

                "● 1. 파일 불러오기 및 초기화\n" +
                "  - 파일/폴더 열기: File > Open File... 또는 Open Folder...를 사용하거나, 탐색기에서 파일/폴더를 프로그램 창으로 드래그 앤 드롭합니다.\n" +
                "  - 폴더 선택: Windows 탐색기 스타일 선택기를 사용하며, 정션·심볼릭 링크 폴더는 건너뜁니다. Windows 긴 경로를 지원합니다.\n" +
                "  - 재귀 탐색: 폴더를 불러오면 하위 폴더의 .bank와 .fsb를 모두 검색합니다.\n" +
                "  - 컨테이너 열거: .bank 내부 FSB와 한 파일에 이어 붙은 여러 FSB 청크를 64MiB 이하 파일에서 컨테이너/자식 노드로 표시합니다.\n" +
                "  - 지원 컨테이너: FSB1, FSB2, FSB3, FSB4, FSB5와 .bank 내부 FSB를 읽습니다.\n" +
                "  - 다단계 진행률: 로딩 중 [SCANNING] -> [PRE-PROCESSING] -> [ANALYZING] -> [FINALIZING] 단계가 상태 표시줄에 표시됩니다.\n" +
                "  - Strings Bank:\n" +
                "    * 같은 폴더의 *.strings.bank를 자동 감지해 이벤트·버스 이름을 복원하며, File > Load Strings Bank (Manual)...로 직접 지정할 수도 있습니다.\n" +
                "  - 임시 파일 정리:\n" +
                "    * 시작 시 이전 세션의 임시 워크스페이스와 복호화 사본을 정리하며, Temporary Folder를 지정한 경우 해당 폴더 아래에서 정리합니다.\n" +
                "  - 암호화 파일:\n" +
                "    * 암호화된 FSB/BANK를 발견하면 Encrypted files 대화상자가 열리며, 키 입력·Search·Check 또는 자동 키 탐색을 사용할 수 있습니다(● 9 참조).\n" +
                "  - 로그:\n" +
                "    * 오류·크래시·추출·리빌드 로그는 실행 파일 옆 logs 폴더에 저장됩니다.\n" +
                "    * 쓰기 불가 시 %LOCALAPPDATA%\\FSB_BANK_Extractor\\logs로 폴백하며, 크래시 로그만 %TEMP%\\FSB_BANK_Extractor\\logs까지 폴백합니다.\n" +
                "    * 상세 로그는 Verbose Log Save로 켭니다.\n\n" +

                "● 2. 구조 탐색 및 하이브리드 파싱\n" +
                "  - FSB1~4는 자체 바이너리 파서, FSB5는 FMOD API와 자체 샘플 테이블 파서를 함께 사용합니다.\n" +
                "  - 지원 디코딩:\n" +
                "    * 비압축/ADPCM: PCM 8/16/24/32-bit·Float, FSB IMA·Xbox IMA, VAG, GC-ADPCM.\n" +
                "    * 압축/기타: MPEG Layer II/III(NLayer 폴백 포함), CELT 0.6.1/0.11.0, Ogg Vorbis·FSB5 Vorbis, FADPCM, ATRAC9, XMA1/XMA2, Opus.\n" +
                "  - FSB5에서 FMOD가 열지 못하는 CELT·ATRAC9·XMA·IMA·GC-ADPCM·Opus도 자체 파서로 열거하며, 샘플 테이블·코덱·주파수·채널·루프를 복원합니다.\n" +
                "  - .bank 내 단일 스트림 FSB5도 정상 열거·추출·리빌드합니다.\n" +
                "  - 선언 dataSize보다 최대 32바이트 짧은 끝 패딩도 정상 처리합니다.\n" +
                "  - FSB5 엔트리 변형: 8+4바이트 엔트리와 NonInterleaved 플래그를 처리합니다.\n" +
                "  - FSB5 특수 케이스: numSubSounds 0 단일 스트림, dataSize 0 청크, free-format MPEG 64MiB 이하를 처리합니다.\n" +
                "  - 상세 정보: 우측 패널에서 포맷, 채널, 비트 심도, 샘플레이트, 루프 구간, 데이터 오프셋/크기, GUID와 확장 메타데이터를 표시합니다.\n" +
                "  - 스마트 검색:\n" +
                "    * Ctrl+F 입력이 멈춘 뒤 500ms 디바운스 후 결과를 리스트로 표시하며, 최대 5,000건까지 표시하고 초과 시 상태 표시줄에 알립니다. 결과에서 재생·추출·리빌드·Open File Location·Copy Name/Path/GUID를 사용할 수 있습니다.\n" +
                "  - 트리/검색 결과 우클릭 메뉴는 선택한 노드 종류에 맞는 항목만 표시합니다.\n\n" +

                "● 3. 오디오 재생 시스템\n" +
                "  - 재생 경로:\n" +
                "    * FSB 오디오는 FMOD Core API, Studio 이벤트·뱅크는 Studio API로 재생합니다.\n" +
                "    * FSB3/4와 자체 디코딩 코덱은 메모리 버퍼/직접 디코드 경로를 사용합니다.\n" +
                "  - 재생/일시정지, 정지, 타임라인 탐색, 볼륨(0~100%)을 제공합니다.\n" +
                "  - 기본값: Auto-Play 켜짐, 볼륨 70%, Force Loop·Verbose Log Save 꺼짐.\n" +
                "  - Auto-Play:\n" +
                "    * 첫 선택은 즉시 재생합니다. 빠른 연속 선택은 120ms 디바운스 후 이전 세션을 정리하고, 정리 후 50ms 지연해 재생합니다.\n" +
                "  - Force Loop:\n" +
                "    * 원본 루프 설정과 무관하게 재생을 강제로 반복하며, 원본에 루프 구간이 있으면 그 구간을, 없으면 전체를 반복합니다.\n" +
                "  - 재생 실패:\n" +
                "    * 상태 표시줄과 로그에 사유를 남기며, 암호화·미지원 코덱은 먼저 추출/복호화 상태를 확인하세요.\n\n" +

                "● 4. 추출 시스템\n" +
                "  - Extract Checked / Extract All로 체크/전체 항목을 WAV로 추출하고, 컨텍스트 메뉴의 Extract This Item...은 Save As로 단일 파일을 저장합니다.\n" +
                "  - 저장 위치: Same as source file(원본 폴더 구조), Custom path(지정 폴더), Ask every time(매번 선택).\n" +
                "  - 중복 파일 이름 정책: Rename automatically(_1, _2), Overwrite, Skip. 같은 세션 안의 충돌은 정책과 무관하게 접미사를 사용할 수 있으며, 건너뛴 항목은 Skipped로 별도 집계합니다.\n" +
                "  - 파일명 규칙:\n" +
                "    * 이름 없는 사운드: Sub_{Index}.wav로 저장합니다.\n" +
                "    * Windows 예약어: _CON_ 형태로 감쌉니다.\n" +
                "    * 긴 이름: _hXXXXXXXX 해시를 포함한 120자(UTF-16) 이내로 줄입니다.\n" +
                "  - WAV 변환:\n" +
                "    * FSB1~5와 .bank 내부 FSB를 표준 WAV(RIFF)로 변환하며, 자체 디코더가 처리하는 코덱은 외부 CLI 없이 추출됩니다.\n" +
                "    * 레거시 FSB3~4 Ogg/CELT 중 자체 디코더가 처리하지 못하는 경우 vgmstream\\vgmstream-cli.exe 폴백이 필요합니다.\n" +
                "  - 진행 및 오류 처리:\n" +
                "    * 진행률과 현재 파일/용량을 상태 표시줄에 표시하고 취소를 지원하며, 손상·절단 패킷은 불완전 WAV를 저장하지 않고 실패로 기록합니다. 64MiB를 넘는 MPEG 페이로드도 유효한 선언 샘플 수가 있으면 경고 후 그 길이로 스트리밍합니다. Cancel 버튼 또는 ESC로 중단할 수 있습니다.\n" +
                "  - Verbose Log Save: ExtractionLog_*.log / ExtractionLog_Single_*.log TSV 로그를 실행 파일 옆 logs 폴더에 기록합니다.\n\n" +

                "● 5. 리빌드 및 리패킹\n" +
                "  * 공통:\n" +
                "  - 리빌드 전 원본 .bank/.fsb를 반드시 백업하세요. 결과는 임시 파일에 먼저 기록하고 검증 후 원자적으로 교체합니다.\n" +
                "  - Rebuild Manager에서 교체 파일 목록, Target format, Auto-Match, 시작/취소를 관리합니다.\n" +
                "  - START BUILD 진행:\n" +
                "    * [1/4 PREPARING] -> [2/4 BUILDING] -> [3/4 PATCHING] -> [4/4 CLEANUP].\n" +
                "  - Auto-Match: 1단계 Exact Match(내부 이름과 파일명 일치), 2단계 Smart Match(숫자 접미사 제거)로 후보를 찾고 적용 범위를 확인합니다.\n" +
                "  - 교체 오디오 적응:\n" +
                "    * 채널·샘플레이트를 원본에 맞춥니다.\n" +
                "    * 모노↔스테레오 변환과 Catmull-Rom 리샘플링을 지원합니다.\n" +
                "    * 원본 루프·이름·인덱스·샘플 테이블은 가능한 범위에서 보존합니다.\n" +
                "    * 지원 입력: .wav, .ogg, .mp3, .flac, .aif, .aiff, .m4a.\n" +
                "  - 길이 초과 처리:\n" +
                "    * 원본보다 긴 오디오는 경고 후 진행 여부를 확인합니다. 결과가 원본 데이터 창을 넘으면 FSB5 일반/Opus는 확인 후 독립 .fsb 또는 .bank 마지막 청크에 더 크게 저장할 수 있고, 중간 청크·Legacy·직접 기록은 원본 유지 또는 실패합니다.\n" +
                "  - 길이 허용 오차: 5ms 또는 원본의 0.5%, 최대 50ms. 이를 넘으면 [LONG]/[SHORT]로 표시합니다.\n" +
                "  - 루프 정리: 루프 없는 원본에 잘못 들어간 smpl 루프는 교체 시 제거합니다.\n" +
                "  - Name Table: 원본에 이름 테이블이 없던 FSB5는 빌드 도구가 붙인 임시 Name Table을 제거하고 저장합니다.\n" +
                "  * FSB5:\n" +
                "  - 일반 FSB5:\n" +
                "    * fsbankcl.exe로 Vorbis, FADPCM, PCM(16-bit), Opus 중 선택해 빌드합니다.\n" +
                "    * PCM8/24/32/Float 소스는 이 4종으로 변환합니다.\n" +
                "    * Vorbis는 원본 크기 이하가 되도록 품질을 자동 탐색합니다.\n" +
                "  - FSB5 CELT:\n" +
                "    * libcelt로 같은 코덱을 직접 재인코딩해 원본 위치에 기록합니다(1~2채널, 32~96kHz). 0.6.1/0.11.0 판별이 불확실하면 시작 시 버전 선택 창이 뜨며, 취소하면 중단합니다.\n" +
                "  - FSB5 MPEG:\n" +
                "    * MPEG 동일 코덱 splice를 지원합니다.\n" +
                "    * MPEG/Vorbis/FADPCM/PCM/Opus 대상 선택도 지원합니다.\n" +
                "    * 새 MPEG가 원본 창보다 크면 실패합니다.\n" +
                "    * 비MPEG 소스에서 MPEG로의 변환은 차단됩니다.\n" +
                "  - FSB5 IMA/GC-ADPCM:\n" +
                "    * 같은 코덱으로 재인코딩해 원본 샘플 테이블·이름·레이트·채널·샘플 수·오프셋/길이·루프를 유지하고 페이로드만 교체합니다. 인코딩 결과가 원본 영역을 넘으면 해당 항목은 원본을 유지하고 경고합니다. IMA는 1·2채널 Xbox IMA와 3채널 이상/NonInterleaved FSB IMA 레이아웃을 지원합니다.\n" +
                "  - FSB5 Opus:\n" +
                "    * Opus 소스/타깃과 Vorbis/FADPCM/PCM 변환을 지원하며, 44.1kHz 표기 소스는 48kHz로 변환해 처리합니다. Opus 유효 레이트는 8/12/16/24/48kHz입니다. Opus 소스 재빌드는 새 FSB5를 만들므로 GUID·헤더 플래그 등 컨테이너 메타데이터가 재생성됩니다.\n" +
                "  - 리빌드 불가:\n" +
                "    * FSB5 XMA/ATRAC9: 디코드·추출만 지원합니다.\n" +
                "    * FSB5 VAG: 파서/경로가 없어 지원하지 않습니다.\n" +
                "  - 실행 경로:\n" +
                "    * FSB5 일반 경로: runtime\\fmod\\fsbank의 fsbankcl.exe와 Qt/코덱 DLL이 필요합니다.\n" +
                "    * CELT/IMA/GC 전용 경로: fsbankcl 없이 동작합니다.\n" +
                "    * FSB5 MPEG: Rebuild Manager 진입에 fsbankcl.exe가 필요합니다.\n" +
                "  * 레거시 FSB:\n" +
                "  - FSB1~4: 원본 컨테이너 구조와 코덱을 유지하는 인플레이스 splice를 지원하며, fsbankcl.exe 없이 자체 인코더로 동작합니다.\n" +
                "    * 대상: PCM8/16, IMA/Xbox IMA, VAG, GC-ADPCM, CELT 0.6.1/0.11, Ogg Vorbis, MP2/MP3\n" +
                "  - 레거시 리빌드 제한:\n" +
                "    * PCM24/32/Float: 레거시 파서가 PCM8/PCM16만 읽어 리빌드할 수 없습니다.\n" +
                "    * XMA: 목록은 열릴 수 있지만 빌드 시 No encoder: XMA is decode-only로 실패하며 원본은 변경되지 않습니다.\n" +
                "    * 비인터리브 IMA/VAG/GC-ADPCM: 교체 파일의 블록 수가 원본과 같아야 합니다.\n" +
                "    * GC-ADPCM: 계수 테이블이 있는 샘플만 인코딩합니다.\n" +
                "    * 중복 서브사운드: 다른 사운드와 데이터를 공유하는 중복 항목(FSOUND_DUPLICATE)은 원본을 변경하지 않고 건너뛰며, 공유 원본을 수정하라는 안내를 표시합니다.\n" +
                "    * Vorbis/CELT는 1~2채널(CELT 32~96kHz), 다채널 MPEG는 4채널 이상 짝수 채널입니다.\n" +
                "    * 16·22.05·24kHz MPEG-2는 원본 용량에 맞춰 24·16kbps까지 내려갑니다.\n\n" +

                "● 6. 데이터 관리 및 내보내기\n" +
                "  - Select All: 현재 트리/검색 결과의 항목을 일괄 체크합니다.\n" +
                "  - Index Tools...: Jump to Index(번호로 이동), Select Range(예: 1-10, 15, 20-30, 최대 100,000개)로 대량 선택합니다.\n" +
                "  - CSV Export(Ctrl+Shift+C): 이름, 인덱스, 경로, 포맷, 채널, 비트 심도, 주파수, 루프, GUID, 확장 메타데이터를 UTF-8(BOM) CSV로 저장하며 수식 오작동을 방어합니다.\n" +
                "  - Copy Name/Path/GUID:\n" +
                "    * 노드 종류에 맞는 값을 클립보드로 복사하며, 암호화 파일의 Path는 복호화 임시 경로가 아니라 표시용 원본 경로를 사용합니다.\n" +
                "  - Details 패널: 포맷·채널·샘플레이트·비트 심도·루프·3D Sound·Music Channel·Metadata Tags·Sync Points·오프셋/크기·Bank/Event/Bus 경로·GUID를 표시합니다.\n" +
                "  - 대용량 처리:\n" +
                "    * 추출은 최대 32개 작업으로 병렬화합니다.\n" +
                "    * 4 GiB를 넘는 컨테이너 오프셋은 64비트로 계산하고, 재생·추출은 인메모리 폴백으로 처리합니다.\n" +
                "    * 트리는 100개 단위로 로드하고 1,000개 단위로 해제합니다.\n" +
                "    * 5~6배 추출 속도 향상은 작업에 사용한 PC와 테스트 데이터 기준입니다.\n\n" +

                "● 7. 오디오 분석기\n" +
                "  - Tools > Audio Analyzer...에서 열며, 재생 중인 오디오와 연동됩니다.\n" +
                "  - 분석 화면:\n" +
                "    * Oscilloscope, Spectrum, Spectrogram을 두 패널에 배치하고 분할 슬라이더로 크기를 조절하며, 정적 파형·Lissajous 벡터스코프도 표시합니다.\n" +
                "  - 채널별 RMS/Peak, 클리핑 횟수, DC Offset, 샘플 피크, 최대/최소 RMS를 표시합니다.\n" +
                "  - 라우드니스:\n" +
                "    * EBU R 128, ATSC A/85, ARIB TR-B32, OP-59, ITU-R BS.1770 표준을 지원하며, Integrated/Short-term/Momentary LUFS와 True Peak(dBTP)를 표시합니다.\n" +
                "  - 미터 제어:\n" +
                "    * Meter Response(0~99%, 기본 70%)·Peak Hold(0~3000ms, 기본 2000ms)·View Split·Loudness Standard를 조정할 수 있으며, Reset으로 누적 측정을 초기화하고 메인 볼륨 변경 시 분석 데이터가 리셋됩니다.\n" +
                "  - 클립/표시 제한:\n" +
                "    * 클립 LED는 최소 500ms 점등하며, DC Offset·LUFS·True Peak를 측정할 수 없으면 n/a로 표시합니다. 16ms 출력 버퍼와 16ms 렌더 타이머를 사용합니다.\n" +
                "  - 벡터스코프 지연과 FFT·스펙트럼·스펙트로그램 주파수 축은 출력 샘플레이트 기준으로 보정합니다.\n\n" +

                "● 8. 설정\n" +
                "  - File > Settings...에서 Temporary Folder와 Duplicate File Names를 설정합니다.\n" +
                "  - Temporary Folder:\n" +
                "    * 빈 값/Default: Windows 임시 폴더를 사용합니다.\n" +
                "    * Browse...: 실패 시 MessageBox 후 폴더 선택 창을 다시 엽니다.\n" +
                "    * 직접 입력: 실패 시 MessageBox 후 Settings를 유지하고 경로 입력으로 포커스를 돌립니다.\n" +
                "    * 거부 대상: 드라이브 루트, Windows/Program Files, 사용자 프로필 루트, 앱 설치 폴더, 쓰기 불가 폴더.\n" +
                "    * 사용 범위: 리빌드 워크스페이스, 복호화 사본, vgmstream 임시 폴더, fsbankcl 캐시.\n" +
                "  - 실행 중 Temporary Folder를 사용할 수 없으면 기본 임시 폴더로 계속할지 물어봅니다.\n" +
                "  - Duplicate File Names: Rename automatically, Overwrite, Skip 중 선택합니다.\n" +
                "  - 기타 설정:\n" +
                "    * Analyzer 표시 설정은 Analyzer 패널에서 변경합니다.\n" +
                "    * Auto-Play·Force Loop·Verbose Log Save는 각 체크박스에서 변경합니다.\n" +
                "    * 위 설정은 settings.json에 저장됩니다.\n" +
                "    * settings.json은 실행 파일 옆에 저장되고, 쓰기 불가 시 %LOCALAPPDATA%\\FSB_BANK_Extractor로 폴백합니다.\n\n" +

                "● 9. 암호화 파일 및 키 탐색\n" +
                "  - 암호화된 FSB/BANK를 불러오면 Encrypted files 대화상자에 파일 번호, 파일명, 폴더, 키 입력, Search, Check가 표시됩니다.\n" +
                "    * OK 또는 Ctrl+Enter로 진행하며, 실패 시 최대 3회까지 키를 다시 입력할 수 있습니다.\n" +
                "    * Search All Automatically는 찾은 키를 다른 항목에도 검증·적용합니다.\n" +
                "  - 키 검증:\n" +
                "    * FSB 매직·버전·샘플 수·헤더/데이터 크기·코덱 ID까지 확인하며, 64바이트 사전 확인이 실패해도 조건에 따라 전체 검증으로 폴백합니다.\n" +
                "  - 비밀번호 입력:\n" +
                "    * 입력란은 입력값을 그대로 표시하며 고해상도 DPI에서도 행이 잘리지 않도록 스케일링합니다. 키 인코딩은 Windows-1252를 사용합니다.\n" +
                "  - 복호화 사본:\n" +
                "    * %TEMP%\\FSBExtractorDecrypted 또는 설정한 Temporary Folder에 저장하며, 현재 사용자만 접근할 수 있도록 제한합니다.\n" +
                "  - Search:\n" +
                "    * 컨테이너 자체, 같은 폴더와 하위 폴더, 게임 루트를 단계적으로 탐색하며, Unity *.assets에서는 FMODStudioSettings 마커 주변 후보를 탐색합니다.\n" +
                "  - 자동 탐색 제한:\n" +
                "    * 검색 루트 1회당 15초, Unity *.assets를 1GiB·64KB 스트림으로 읽고, 후보 60,000개·파일당 2MiB·총 64MiB·깊이 12·최대 8스레드로 제한됩니다.\n" +
                "  - 키 재사용:\n" +
                "    * 검증된 키는 세션 키/공유 풀에 저장되어 같은 세션의 다른 파일에 우선 적용되며, 키를 찾지 못한 항목은 행이 빈 채로 남고 빈 행은 건너뜁니다.\n" +
                "  - 캐시/공유 키:\n" +
                "    * 폴더별 검색 캐시(최대 32개)를 재사용합니다.\n" +
                "    * 공유 키 풀(최대 256개)에서 검색당 최대 16개를 시도합니다.\n" +
                "  - 리빌드 출력:\n" +
                "    * 복호화는 임시 사본에서 수행되며, 결과는 재암호화되지 않은 평문이므로 원본을 덮어쓰지 말고 다른 이름/위치에 저장하세요.\n\n" +

                "● 10. 단축키\n" +
                "  - Ctrl+O: 파일 열기\n" +
                "  - Ctrl+Shift+O: 폴더 열기\n" +
                "  - Ctrl+E: 체크 항목 추출\n" +
                "  - Ctrl+Shift+E: 전체 항목 추출\n" +
                "  - Ctrl+Shift+C: CSV 내보내기\n" +
                "  - Ctrl+F: 검색\n" +
                "  - Alt+F4: 종료\n" +
                "  - F1: 도움말\n\n" +

                "● 11. 문제 해결\n" +
                "  - 목록이 비어 있음:\n" +
                "    * 암호화 파일이거나 FMOD/자체 파서가 지원하지 않는 레이아웃일 수 있습니다. Encrypted files와 로그를 확인하세요.\n" +
                "  - 소리가 나지 않음:\n" +
                "    * 미지원 코덱·암호화·손상된 페이로드일 수 있습니다. 먼저 WAV 추출이 되는지 확인하세요.\n" +
                "  - FSB5 리빌드 실패:\n" +
                "    * fsbankcl.exe와 Qt6Core/Gui/Network/Widgets, libfsbvorbis64, opus DLL이 runtime\\fmod\\fsbank에 있는지 확인하고, 대상 포맷과 원본 크기/창을 확인하세요.\n" +
                "  - FSB5 CELT 리빌드:\n" +
                "    * 버전 판별이 불확실하면 0.6.1/0.11.0 강제 선택 창이 뜨며, 취소하면 빌드하지 않습니다.\n" +
                "  - XMA/AT9:\n" +
                "    * 디코드·추출만 지원하며 리빌드는 인코더 부재로 실패합니다.\n" +
                "  - FMOD 초기화 실패:\n" +
                "    * 실행 파일과 같은 아키텍처의 runtime\\fmod\\native DLL이 있는지 확인하세요.\n" +
                "    * GitHub 소스 배포본에는 FMOD 런타임과 FSBank DLL이 포함되지 않으므로 별도로 준비해야 합니다.\n" +
                "  - 상세 원인:\n" +
                "    * logs의 ErrorLog/Crash/Extraction/Rebuild 로그와 Verbose Log Save를 확인하세요.\n\n" +

                "● 12. 라이선스 및 저작권 정보\n" +
                "  - 프로젝트 코드 (FMOD 엔진 제외): GNU General Public License v3.0 — LICENSE\n" +
                "  - FMOD Engine 2.03.11: Firelight Technologies Pty Ltd. — FMOD EULA — LICENSES\\FMOD_LICENSE.TXT\n" +
                "  - 아이콘: Google AI Studio의 Gemini 2.5 Flash Image 모델로 생성\n" +
                "  - MIT:\n" +
                "    * LibAtrac9 — LICENSES\\LIBATRAC9_LICENSE.txt\n" +
                "    * NLayer — LICENSES\\NLAYER_LICENSE.txt\n" +
                "    * Newtonsoft.Json — LICENSES\\NEWTONSOFT_JSON_LICENSE.txt\n" +
                "    * guessfsb — LICENSES\\GUESSFSB_LICENSE.txt\n" +
                "    * VGAudio — LICENSES\\VGAUDIO_LICENSE.txt\n" +
                "    * Fmod5Sharp — LICENSES\\FMOD5SHARP_LICENSE.txt\n" +
                "  - LGPL-2.1-or-later:\n" +
                "    * FFmpeg XMA — LICENSES\\FFMPEG_XMA_LICENSE.txt\n" +
                "    * TwoLAME — LICENSES\\TWOLAME_LICENSE.txt\n" +
                "  - LGPL-2.0-or-later: LAME — LICENSES\\LAME_LICENSE.txt\n" +
                "  - LGPLv3: Qt 6.5.3 — LICENSES\\QT_LICENSE.txt\n" +
                "  - LGPL-2.1: xma2-rs — LICENSES\\XMA2_RS_LICENSE.txt\n" +
                "  - BSD 3-Clause:\n" +
                "    * libcelt 0.6.1 — LICENSES\\LIBCELT-0061_LICENSE.txt\n" +
                "    * libvorbis — LICENSES\\LIBVORBIS_LICENSE.txt\n" +
                "    * libogg — LICENSES\\LIBOGG_LICENSE.txt\n" +
                "    * Opus — LICENSES\\OPUS_LICENSE.txt\n" +
                "  - BSD 2-Clause: libcelt 0.11.0 — LICENSES\\LIBCELT-0110_LICENSE.txt\n" +
                "  - GPL-2.0-or-later: fsbext — LICENSES\\FSBEXT_LICENSE.txt\n" +
                "  - ISC: vgmstream — LICENSES\\VGMSTREAM_LICENSE.txt\n" +
                "  - 참고용:\n" +
                "    * FMOD Ex 4.44.64 legacy tools: FMOD EULA — LICENSES\\FMOD_LICENSE.TXT\n" +
                "    * QuickBMS: GPL-2.0-or-later — 소스·바이너리 미포함\n" +
                "    * FMODSoundBankEditor: 라이선스 미표기 — 코드·자료 미사용\n" +
                "    * Sound Modding: 라이선스 없음 — 방법론 참고\n" +
                "  - 라이선스 전문: LICENSES\\ 폴더의 19개 파일\n\n" +

                "● 13. Special Thanks\n" +
                "  * 원천 아이디어·참고 구현:\n" +
                "    - id-daemon: fsb_aud_extr를 통한 FMOD API 기반 FSB 추출 아이디어\n" +
                "    - Luigi Auriemma: fsbext와 암호화 FSB의 키 노출·순열 정보\n" +
                "    - hcs64: guessfsb의 구조 기반 키 검증 방식\n" +
                "    - Invo: Guitar Hero III FSB Decryptor의 8비트 순열 원출처\n" +
                "  * 이슈·기능 제안 기여자:\n" +
                "    - Redelax (GitHub): 중복 파일명 덮어쓰기 문제와 _1/_2 접미사 제안\n" +
                "    - immortalx74 (GitHub): 원본 이하 크기·인덱스 유지 리빌드 원칙과 다중 선택 제안\n" +
                "    - TigerShota (GitHub): 대용량 BANK 중복 파일명·목록 뷰·Index Tools·Open File Location 제안\n" +
                "    - rayman3003 (GitHub): Same as source file 추출 경로 제안\n" +
                "    - ValtteriB77 (GitHub): 배치 리빌드 필요성과 Auto-Match 부분 일치 검색 제안\n" +
                "    - BekinTech (GitHub): 대용량 FSB 추출 성능 사례와 샘플 제공\n" +
                "    - Hayal11 (GitHub): Shift2VO.bank 끝부분 절단 사례와 Fmod5Sharp 비교 정보\n" +
                "    - ELKENXVI (GitHub): WRC Generations 끝부분 절단·중복 코디 음성 문제 제보\n" +
                "    - FomkaWyverno (GitHub): 시작 부분이 잘리는 7,680ms 사례와 재현 파일 제보\n" +
                "  * 코드·라이브러리 참고:\n" +
                "    * FSB 구조·추출: fsbext, guessfsb, vgmstream\n" +
                "    * 코덱: libcelt, TwoLAME, LAME, libvorbis/libogg, libopus, LibAtrac9, NLayer\n" +
                "    * XMA·FMOD: FFmpeg XMA, xma2-rs, FMOD/FSBank, FMOD Ex, FMODSoundBankEditor\n" +
                "    * 기타: QuickBMS, Sound Modding\n" +
                "  * 전체 출처: README.md의 Special Thanks & References를 참조하세요.\n";

            string helpTextEN =
                "===== FSB/BANK Extractor & Rebuilder (GUI) User Manual (EN) =====\n\n" +
                "This application combines the FMOD audio engine with an in-house FSB parser to analyze, play and extract FSB1-5 and FSB data inside .bank files, and to rebuild replacements within the supported formats.\n\n\n" +

                "● 1. File Loading & Initialization\n" +
                "  - Open File or Folder: use File > Open File... or Open Folder..., or drag files/folders from Explorer into the window.\n" +
                "  - Folder picker: uses the Windows Explorer-style picker, skips junction/symbolic-link folders and supports Windows long paths.\n" +
                "  - Recursive Scan: loading a folder scans every .bank and .fsb in its subfolders.\n" +
                "  - Container listing: embedded FSBs inside .bank files and multiple concatenated FSB chunks in files up to 64 MiB are listed as container/child nodes.\n" +
                "  - Supported Containers: FSB1, FSB2, FSB3, FSB4, FSB5 and FSB data embedded in .bank files.\n" +
                "  - Multi-Stage Progress: [SCANNING] -> [PRE-PROCESSING] -> [ANALYZING] -> [FINALIZING] is shown in the status bar while loading.\n" +
                "  - Strings Bank:\n" +
                "    * Files named *.strings.bank in the same folder are detected automatically to restore event and bus names; File > Load Strings Bank (Manual)... lets you choose one manually.\n" +
                "  - Temporary cleanup:\n" +
                "    * residual workspaces and decrypted copies from earlier sessions are cleaned at startup; when a Temporary Folder is configured, cleanup uses that folder.\n" +
                "  - Encrypted files:\n" +
                "    * when encrypted FSB/BANK files are found, the Encrypted files dialog opens; enter a key, use Search/Check, or run automatic key search (see section 9).\n" +
                "  - Logs:\n" +
                "    * Error, crash, extraction and rebuild logs are written to the logs folder beside the executable.\n" +
                "    * If that location is read-only, logs fall back to %LOCALAPPDATA%\\FSB_BANK_Extractor\\logs; only crash logs also fall back to %TEMP%\\FSB_BANK_Extractor\\logs.\n" +
                "    * Enable Verbose Log Save for detailed logs.\n\n" +

                "● 2. Structure Explorer & Hybrid Parsing\n" +
                "  - FSB1-4 are read by the in-house binary parser; FSB5 uses both the FMOD API and the in-house sample-table parser.\n" +
                "  - Decoded codecs:\n" +
                "    * Uncompressed/ADPCM: PCM 8/16/24/32-bit and Float, FSB IMA and Xbox IMA, VAG, GC-ADPCM.\n" +
                "    * Compressed/other: MPEG Layer II/III with NLayer fallback, CELT 0.6.1/0.11.0, Ogg Vorbis and FSB5 Vorbis, FADPCM, ATRAC9, XMA1/XMA2 and Opus.\n" +
                "  - FSB5 codecs that FMOD cannot open, including CELT, ATRAC9, XMA, IMA, GC-ADPCM and Opus, are still enumerated by the in-house parser, with sample table, codec, frequency, channels and loop data restored.\n" +
                "  - Single-stream FSB5 containers inside .bank files are still enumerated, extracted and rebuilt.\n" +
                "  - FSB5 data sections up to 32 bytes shorter than their declared dataSize (missing tail padding) are also supported.\n" +
                "  - FSB5 entry variants: 8+4-byte entries and the NonInterleaved flag are handled.\n" +
                "  - FSB5 special cases: single streams with numSubSounds 0, dataSize 0 chunks and free-format MPEG up to 64MiB are handled.\n" +
                "  - Details Panel: shows format, channels, bit depth, sample rate, loop points, data offset/length, GUID and extended metadata for the selected item.\n" +
                "  - Smart Search:\n" +
                "    * Ctrl+F starts a 500 ms debounced search and shows up to 5,000 results in a list, reporting truncation in the status bar. You can play, extract, rebuild, Open File Location, and Copy Name/Path/GUID from the results.\n" +
                "  - The tree/search context menu shows only actions that apply to the selected node type.\n\n" +

                "● 3. Audio Playback System\n" +
                "  - Playback paths:\n" +
                "    * FSB audio uses the FMOD Core API; Studio events and banks use the Studio API.\n" +
                "    * FSB3/4 and in-house codecs use memory-buffer or direct-decode paths.\n" +
                "  - Play/pause, stop, timeline seek and volume (0-100%) controls are provided.\n" +
                "  - Defaults: Auto-Play on, volume 70%, Force Loop and Verbose Log Save off.\n" +
                "  - Auto-Play:\n" +
                "    * the first selection starts immediately. A rapid run of selections is debounced for 120ms, then the previous session is released and playback starts after a 50ms delay.\n" +
                "  - Force Loop:\n" +
                "    * forces playback to loop regardless of the original loop setting; it uses the original loop range when present, otherwise loops the whole sound.\n" +
                "  - Playback failure:\n" +
                "    * the status bar and log record the reason; for encrypted or unsupported content, first check extraction and decryption status.\n\n" +

                "● 4. Extraction System\n" +
                "  - Extract Checked / Extract All writes checked or all items as WAV. Extract This Item... in the context menu uses Save As for a single file.\n" +
                "  - Save location: Same as source file (preserves the source folder tree), Custom path (fixed folder), or Ask every time (prompt per extraction).\n" +
                "  - Duplicate file names: Rename automatically (_1, _2), Overwrite or Skip. Collisions within one session may still use a suffix for safety; skipped items are counted separately as Skipped.\n" +
                "  - File naming:\n" +
                "    * Unnamed sounds: saved as Sub_{Index}.wav.\n" +
                "    * Windows reserved names: wrapped as _CON_.\n" +
                "    * Long names: shortened to 120 UTF-16 units with an _hXXXXXXXX hash tag.\n" +
                "  - WAV conversion:\n" +
                "    * FSB1-5 and FSB data inside .bank files are converted to standard WAV (RIFF); codecs handled by in-house decoders are extracted without an external CLI.\n" +
                "    * Legacy FSB3-4 Ogg/CELT payloads that the in-house decoder cannot handle require the vgmstream\\vgmstream-cli.exe fallback.\n" +
                "  - Progress and error handling:\n" +
                "    * progress, current file and size are shown in the status bar, and cancellation is supported; corrupt or truncated packets fail instead of saving an incomplete WAV. An MPEG payload above 64MiB with a valid declared sample count is streamed at that length with a warning. Cancel or ESC stops the operation.\n" +
                "  - Verbose Log Save writes ExtractionLog_*.log / ExtractionLog_Single_*.log TSV logs to the logs folder beside the executable.\n\n" +

                "● 5. Rebuilding & Repacking\n" +
                "  * Common:\n" +
                "  - Back up the original .bank/.fsb before rebuilding. Output is written to a temporary file, verified, and then published atomically.\n" +
                "  - Rebuild Manager manages the replacement list, Target format, Auto-Match, start and cancel actions.\n" +
                "  - START BUILD stages:\n" +
                "    * [1/4 PREPARING] -> [2/4 BUILDING] -> [3/4 PATCHING] -> [4/4 CLEANUP].\n" +
                "  - Auto-Match uses Exact Match (internal name equals filename) and Smart Match (numeric suffix removed) before asking which matches to apply.\n" +
                "  - Replacement audio adaptation:\n" +
                "    * Matches the original channels and sample rate.\n" +
                "    * Supports mono/stereo conversion and Catmull-Rom resampling.\n" +
                "    * Original loops, names, indices and sample-table entries are preserved where possible.\n" +
                "    * Supported inputs: .wav, .ogg, .mp3, .flac, .aif, .aiff, .m4a.\n" +
                "  - Length overflow handling:\n" +
                "    * longer replacements produce a warning and require confirmation. If the result exceeds the original data window, FSB5 general/Opus can be saved larger into a standalone .fsb or the last .bank chunk after confirmation; intermediate chunks, legacy and direct-record paths keep the original or fail.\n" +
                "  - Length tolerance: 5ms or 0.5% of the original, capped at 50ms. Larger differences are marked [LONG]/[SHORT].\n" +
                "  - Loop cleanup: a smpl loop in a replacement for a non-looping original is removed.\n" +
                "  - Name table: when the original FSB5 had no name table, the temporary Name Table added by the build tool is removed before saving.\n" +
                "  * FSB5:\n" +
                "  - General FSB5:\n" +
                "    * fsbankcl.exe builds Vorbis, FADPCM, PCM (16-bit) or Opus.\n" +
                "    * PCM8/24/32/Float sources are converted to one of those four.\n" +
                "    * Vorbis quality is searched automatically to stay within the original size.\n" +
                "  - FSB5 CELT:\n" +
                "    * libcelt re-encodes the same codec and writes it into the original position (1-2 channels, 32-96 kHz). If the 0.6.1/0.11.0 revision is inconclusive, Start asks for a version; cancelling stops the build.\n" +
                "  - FSB5 MPEG:\n" +
                "    * Supports same-codec MPEG splicing.\n" +
                "    * Supports MPEG/Vorbis/FADPCM/PCM/Opus targets.\n" +
                "    * A new MPEG stream larger than the original window fails.\n" +
                "    * Conversion from a non-MPEG source to MPEG is blocked.\n" +
                "  - FSB5 IMA/GC-ADPCM:\n" +
                "    * re-encodes the same codec and preserves the original sample table, names, rate, channels, sample count, offsets/lengths and loop, replacing only the payload. If the encoded result exceeds the original area, that item keeps the original and warns. IMA supports 1-2 channel Xbox IMA and 3+ channel/NonInterleaved FSB IMA layouts.\n" +
                "  - FSB5 Opus:\n" +
                "    * supports Opus source/target and Vorbis/FADPCM/PCM conversion; a 44.1kHz declared source is converted to 48kHz for processing. Valid Opus rates are 8/12/16/24/48kHz. Rebuilding an Opus source creates a new FSB5, so container metadata such as GUIDs and header flags is regenerated.\n" +
                "  - Unsupported for rebuild:\n" +
                "    * FSB5 XMA/ATRAC9: decode/extract only.\n" +
                "    * FSB5 VAG: no parser/path, so it is not supported.\n" +
                "  - Execution paths:\n" +
                "    * General FSB5 path: requires fsbankcl.exe plus the Qt and codec DLLs in runtime\\fmod\\fsbank.\n" +
                "    * CELT/IMA/GC paths: work without fsbankcl.\n" +
                "    * FSB5 MPEG: requires fsbankcl.exe to enter Rebuild Manager.\n" +
                "  * Legacy FSB:\n" +
                "  - FSB1-4: in-place splice preserves the original container and codec and works without fsbankcl.exe using the in-house encoders.\n" +
                "    * Targets: PCM8/16, IMA/Xbox IMA, VAG, GC-ADPCM, CELT 0.6.1/0.11, Ogg Vorbis and MP2/MP3.\n" +
                "  - Legacy rebuild limits:\n" +
                "    * PCM24/32/Float: the legacy parser reads only PCM8/PCM16, so these cannot be rebuilt.\n" +
                "    * XMA: may open in the manager but fails with No encoder: XMA is decode-only without changing the original.\n" +
                "    * Non-interleaved IMA/VAG/GC-ADPCM: the replacement must have the same block count as the original.\n" +
                "    * GC-ADPCM: only samples with a coefficient table can be encoded.\n" +
                "    * Duplicate sub-sounds: a duplicate sample (FSOUND_DUPLICATE) that shares another sample's data is skipped without changing the original, and a notice identifies the shared source to modify.\n" +
                "    * Vorbis/CELT are limited to 1-2 channels (CELT 32-96 kHz); multichannel MPEG needs 4 or more even channels.\n" +
                "    * 16/22.05/24 kHz MPEG-2 steps down to 24/16 kbps to fit the original capacity.\n\n" +

                "● 6. Data Management & Export\n" +
                "  - Select All checks every visible item in the tree or search results.\n" +
                "  - Index Tools... provides Jump to Index and Select Range (for example, 1-10, 15, 20-30; up to 100,000 items) for large containers.\n" +
                "  - CSV Export (Ctrl+Shift+C) writes a UTF-8(BOM) CSV with name, index, path, format, channels, bit depth, frequency, loop, GUID and extended metadata, with spreadsheet formula protection.\n" +
                "  - Copy Name/Path/GUID:\n" +
                "    * copies the applicable value for the selected node type; for encrypted files, Path shows the original display path rather than the temporary decrypted path.\n" +
                "  - Details panel: shows format, channels, sample rate, bit depth, loop, 3D Sound, Music Channel, Metadata Tags, Sync Points, offset/size, Bank/Event/Bus paths and GUID.\n" +
                "  - Large jobs:\n" +
                "    * Extraction is parallelized across up to 32 tasks.\n" +
                "    * Container offsets beyond 4 GiB are calculated in 64 bits, and playback/extraction fall back to in-memory decoding.\n" +
                "    * The tree is loaded in 100-item slices and cleared in 1,000-item batches.\n" +
                "    * The 5-6x extraction speedup was measured on the working PC and test data.\n\n" +

                "● 7. Audio Analyzer\n" +
                "  - Open with Tools > Audio Analyzer...; it follows the currently playing audio.\n" +
                "  - Analyzer view:\n" +
                "    * place Oscilloscope, Spectrum and Spectrogram in two panes and resize them with the split slider; static waveform and Lissajous vectorscope views are also available.\n" +
                "  - Per-channel RMS/Peak, clipping count, DC offset, sample peak and max/min RMS are displayed.\n" +
                "  - Loudness:\n" +
                "    * supports EBU R 128, ATSC A/85, ARIB TR-B32, OP-59 and ITU-R BS.1770; Integrated/Short-term/Momentary LUFS and True Peak (dBTP) are displayed.\n" +
                "  - Meter controls:\n" +
                "    * Meter Response (0-99%, default 70%), Peak Hold (0-3000ms, default 2000ms), View Split and Loudness Standard are adjustable; Reset clears accumulated measurements and changing the main volume resets analysis data.\n" +
                "  - Clip/display limits:\n" +
                "    * clip LEDs stay lit for at least 500ms, and DC offset, LUFS and True Peak show n/a when unmeasurable. The analyzer uses a 16ms output buffer and a 16ms render timer.\n" +
                "  - Vectorscope delay and the FFT/spectrum/spectrogram frequency axis are corrected against the output sample rate.\n\n" +

                "● 8. Settings\n" +
                "  - File > Settings... configures Temporary Folder and Duplicate File Names.\n" +
                "  - Temporary Folder:\n" +
                "    * Blank/Default: uses the Windows temp folder.\n" +
                "    * Browse...: on failure, shows a MessageBox and reopens the folder picker.\n" +
                "    * Direct input: on failure, shows a MessageBox, keeps Settings open and focuses the path field.\n" +
                "    * Rejected: drive roots, Windows/Program Files, the user profile root, the application folder and unwritable folders.\n" +
                "    * Used for: rebuild workspaces, decrypted copies, vgmstream temporary folders and the fsbankcl cache.\n" +
                "  - If the Temporary Folder becomes unavailable during an operation, the app asks whether to continue in the default temp folder.\n" +
                "  - Duplicate File Names: choose Rename automatically, Overwrite or Skip.\n" +
                "  - Other settings:\n" +
                "    * Analyzer display settings are changed in the Analyzer panel.\n" +
                "    * Auto-Play/Force Loop/Verbose Log Save are changed in their checkboxes.\n" +
                "    * These settings are saved to settings.json.\n" +
                "    * settings.json is stored beside the executable, with a fallback to %LOCALAPPDATA%\\FSB_BANK_Extractor when that location is read-only.\n\n" +

                "● 9. Encrypted Files & Key Search\n" +
                "  - When encrypted FSB/BANK files are loaded, the Encrypted files dialog lists file number, name, folder, key field, Search and Check controls.\n" +
                "    * OK or Ctrl+Enter proceeds; after a failure, the key can be re-entered up to 3 times.\n" +
                "    * Search All Automatically validates and applies a found key to other rows.\n" +
                "  - Key validation:\n" +
                "    * checks the FSB magic, version, sample count, header/data sizes and codec ID; if the 64-byte pre-check fails, a full validation fallback is used when appropriate.\n" +
                "  - Password input:\n" +
                "    * the field shows the key as typed and the row layout is DPI-scaled. Keys use Windows-1252 encoding.\n" +
                "  - Decrypted copies:\n" +
                "    * stored under %TEMP%\\FSBExtractorDecrypted or the configured Temporary Folder, restricted to the current user.\n" +
                "  - Search:\n" +
                "    * checks the container itself, its folder and subfolders, and the game root step by step; in Unity *.assets files it checks candidate tokens around the FMODStudioSettings marker.\n" +
                "  - Automatic search limits:\n" +
                "    * 15 seconds per search root; Unity *.assets is read as a 1GiB/64KB stream, bounded to 60,000 candidates, 2MiB per file, 64MiB total, depth 12 and at most 8 threads.\n" +
                "  - Key reuse:\n" +
                "    * validated keys are stored in the session/shared pool and reused for other files in the same session; rows without a validated key stay empty and empty rows are skipped.\n" +
                "  - Cache/shared keys:\n" +
                "    * Per-folder search caches (up to 32) are reused.\n" +
                "    * Up to 16 keys are tried per search from a shared pool of up to 256.\n" +
                "  - Rebuild output:\n" +
                "    * decryption uses temporary copies; rebuilt output is plaintext and is not re-encrypted, so do not overwrite the original; save to another name/location.\n\n" +

                "● 10. Shortcuts\n" +
                "  - Ctrl+O: Open File\n" +
                "  - Ctrl+Shift+O: Open Folder\n" +
                "  - Ctrl+E: Extract Checked\n" +
                "  - Ctrl+Shift+E: Extract All\n" +
                "  - Ctrl+Shift+C: Export CSV\n" +
                "  - Ctrl+F: Search\n" +
                "  - Alt+F4: Exit\n" +
                "  - F1: Help\n\n" +

                "● 11. Troubleshooting\n" +
                "  - Empty list:\n" +
                "    * the file may be encrypted, or use a layout unsupported by FMOD or the in-house parser. Check Encrypted files and the logs.\n" +
                "  - No sound:\n" +
                "    * the codec may be unsupported, encrypted or the payload may be damaged. First check whether WAV extraction succeeds.\n" +
                "  - FSB5 rebuild failure:\n" +
                "    * verify fsbankcl.exe plus Qt6Core/Gui/Network/Widgets, libfsbvorbis64 and opus DLLs in runtime\\fmod\\fsbank, then check the target format and original size/window.\n" +
                "  - FSB5 CELT rebuild:\n" +
                "    * an inconclusive revision shows a forced 0.6.1/0.11.0 choice; cancelling skips the build.\n" +
                "  - XMA/AT9:\n" +
                "    * playback and extraction only; rebuild fails because no encoder is available.\n" +
                "  - FMOD initialization failure:\n" +
                "    * Check that runtime\\fmod\\native contains DLLs matching the executable architecture.\n" +
                "    * The GitHub source distribution does not include the FMOD runtime or FSBank DLLs; prepare them separately.\n" +
                "  - Details:\n" +
                "    * inspect ErrorLog/Crash/Extraction/Rebuild logs and enable Verbose Log Save.\n\n" +

                "● 12. License Information\n" +
                "  - Project code (excluding FMOD Engine): GNU General Public License v3.0 - LICENSE\n" +
                "  - FMOD Engine 2.03.11: Firelight Technologies Pty Ltd. - FMOD EULA - LICENSES\\FMOD_LICENSE.TXT\n" +
                "  - Icon: generated with Google AI Studio's Gemini 2.5 Flash Image model\n" +
                "  - MIT:\n" +
                "    * LibAtrac9 - LICENSES\\LIBATRAC9_LICENSE.txt\n" +
                "    * NLayer - LICENSES\\NLAYER_LICENSE.txt\n" +
                "    * Newtonsoft.Json - LICENSES\\NEWTONSOFT_JSON_LICENSE.txt\n" +
                "    * guessfsb - LICENSES\\GUESSFSB_LICENSE.txt\n" +
                "    * VGAudio - LICENSES\\VGAUDIO_LICENSE.txt\n" +
                "    * Fmod5Sharp - LICENSES\\FMOD5SHARP_LICENSE.txt\n" +
                "  - LGPL-2.1-or-later:\n" +
                "    * FFmpeg XMA - LICENSES\\FFMPEG_XMA_LICENSE.txt\n" +
                "    * TwoLAME - LICENSES\\TWOLAME_LICENSE.txt\n" +
                "  - LGPL-2.0-or-later: LAME - LICENSES\\LAME_LICENSE.txt\n" +
                "  - LGPLv3: Qt 6.5.3 - LICENSES\\QT_LICENSE.txt\n" +
                "  - LGPL-2.1: xma2-rs - LICENSES\\XMA2_RS_LICENSE.txt\n" +
                "  - BSD 3-Clause:\n" +
                "    * libcelt 0.6.1 - LICENSES\\LIBCELT-0061_LICENSE.txt\n" +
                "    * libvorbis - LICENSES\\LIBVORBIS_LICENSE.txt\n" +
                "    * libogg - LICENSES\\LIBOGG_LICENSE.txt\n" +
                "    * Opus - LICENSES\\OPUS_LICENSE.txt\n" +
                "  - BSD 2-Clause: libcelt 0.11.0 - LICENSES\\LIBCELT-0110_LICENSE.txt\n" +
                "  - GPL-2.0-or-later: fsbext - LICENSES\\FSBEXT_LICENSE.txt\n" +
                "  - ISC: vgmstream - LICENSES\\VGMSTREAM_LICENSE.txt\n" +
                "  - Reference-only:\n" +
                "    * FMOD Ex 4.44.64 legacy tools: FMOD EULA - LICENSES\\FMOD_LICENSE.TXT\n" +
                "    * QuickBMS: GPL-2.0-or-later - source/binaries not included\n" +
                "    * FMODSoundBankEditor: unmarked license - no code or data used\n" +
                "    * Sound Modding: no license - methodology reference only\n" +
                "  - Full license texts: the 19 files under LICENSES\\\n\n" +

                "● 13. Special Thanks\n" +
                "  * Original ideas and references:\n" +
                "    - id-daemon: FMOD API based FSB extraction idea through fsb_aud_extr\n" +
                "    - Luigi Auriemma: fsbext and encrypted-FSB key exposure/permutation information\n" +
                "    - hcs64: structural key validation approach in guessfsb\n" +
                "    - Invo: original 8-bit permutation used by Guitar Hero III FSB Decryptor\n" +
                "  * Issue and feature contributors:\n" +
                "    - Redelax (GitHub): duplicate output filename overwrite problem and _1/_2 suffix proposal\n" +
                "    - immortalx74 (GitHub): original-or-smaller rebuild rule, index preservation and multi-select\n" +
                "    - TigerShota (GitHub): large BANK duplicate-name, list view, Index Tools and Open File Location\n" +
                "    - rayman3003 (GitHub): Same as source file extraction path proposal\n" +
                "    - ValtteriB77 (GitHub): batch rebuild need and Auto-Match partial-name search proposal\n" +
                "    - BekinTech (GitHub): large-FSB extraction performance case and sample files\n" +
                "    - Hayal11 (GitHub): Shift2VO.bank tail truncation case and Fmod5Sharp comparison\n" +
                "    - ELKENXVI (GitHub): WRC Generations tail truncation and duplicate voice report\n" +
                "    - FomkaWyverno (GitHub): 7,680ms start-truncation case and reproduction file\n" +
                "  * Code and library references:\n" +
                "    * FSB structure/extraction: fsbext, guessfsb, vgmstream\n" +
                "    * Codecs: libcelt, TwoLAME, LAME, libvorbis/libogg, libopus, LibAtrac9, NLayer\n" +
                "    * XMA/FMOD: FFmpeg XMA, xma2-rs, FMOD/FSBank, FMOD Ex, FMODSoundBankEditor\n" +
                "    * Other: QuickBMS, Sound Modding\n" +
                "  * Full sources: see README.md Special Thanks & References for all source links.\n";

            richTextBoxKorean.Text = helpTextKR;
            richTextBoxEnglish.Text = helpTextEN;

            richTextBoxKorean.Select(0, 0);
            richTextBoxEnglish.Select(0, 0);
        }
        #endregion
    }
}
