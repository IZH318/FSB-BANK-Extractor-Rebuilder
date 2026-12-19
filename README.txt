================================================================================
FSB/BANK Extractor & Rebuilder - README
================================================================================


===== [ 한국어 / Korean ] =====

1. 프로그램 개요
--------------------------------------------------------------------------------
FMOD Sound Bank(.fsb) 및 Bank(.bank) 파일의 오디오 스트림을 분석·탐색하고,
.wav 파일로 추출하거나 원하는 오디오로 교체해 다시 패키징(리빌드)하는 프로그램입니다.

- zenhax.com 포럼의 id-daemon 님이 작성한 fsb_aud_extr.exe에서 아이디어를 얻어
  C++과 C#으로 재구현하고 확장한 프로젝트입니다.
- 리빌드 기능은 GUI v3.0.0 이상부터 지원합니다. (CLI 및 GUI v2.x 미지원)
- C++ 및 C# CLI 버전은 신규 개발이 중단되었습니다. CLI가 필요한 경우
  GitHub Releases의 마지막 CLI 릴리즈인 v1.1.0을 사용하십시오.


2. 시스템 요구사항 및 아키텍처 선택
--------------------------------------------------------------------------------
- 필수 런타임: Microsoft .NET Framework 4.8 (Windows 10/11에는 대부분 기본 포함)
- 지원 및 권장 OS: Windows 10 이상 (64-bit 권장)
  * High DPI, Windows 긴 파일 경로, 리빌드 도구(fsbankcl.exe / Qt 6.5.3) 동작에는
    Windows 10 이상이 필요합니다.
- 아키텍처 선택:
  * 본 배포 패키지에는 64비트(_x64.exe)와 32비트(_x86.exe) 실행 파일이 모두 포함되어 있습니다.
  * 일반적인 64비트 Windows 환경에서는 _x64.exe 실행을 권장합니다.
  * 실행 파일과 FMOD DLL의 비트 수(x64 / x86)는 반드시 일치해야 합니다.


3. FMOD 파일 준비 (중요: 필수 수동 복사)
--------------------------------------------------------------------------------
라이선스 정책상 본 배포 아카이브에는 FMOD API 바이너리가 포함되어 있지 않습니다.
프로그램을 정상적으로 사용하려면 FMOD 공식 웹사이트에서 FMOD Engine을 설치한 후,
필요한 파일들을 아래 안내에 맞춰 프로그램 폴더로 직접 복사해야 합니다.

[다운로드 및 설치]
- 공식 다운로드: https://www.fmod.com/download#fmodengine (FMOD 계정 로그인 필요)
- 대상 버전: FMOD Engine v2.03.11 (GUI v3.0.0+ 기준)
- 기본 설치 경로:
  * 64비트 Windows: C:\Program Files (x86)\FMOD SoundSystem\FMOD Studio API Windows
  * 32비트 Windows: C:\Program Files\FMOD SoundSystem\FMOD Studio API Windows

[복사해야 할 파일 상세 목록]
A. 실행용 FMOD 라이브러리 (FMOD 설치 폴더의 'api' 디렉터리에서 복사)
   - runtime\fmod\native\x64\ 에 복사:
     * api\core\lib\x64\fmod.dll
     * api\studio\lib\x64\fmodstudio.dll
   - runtime\fmod\native\x86\ 에 복사:
     * api\core\lib\x86\fmod.dll
     * api\studio\lib\x86\fmodstudio.dll
   * 참고: fmodL.dll은 기본 실행에는 필요 없으며, 오류 분석 시에만 추가합니다.

B. FSB5 리빌드 도구 및 DLL (FMOD 설치 폴더의 'bin' 디렉터리에서 복사)
   - runtime\fmod\fsbank\ 에 아래 7개 파일 전부 복사:
     * bin\fsbankcl.exe
     * bin\libfsbvorbis64.dll
     * bin\opus.dll
     * bin\Qt6Core.dll
     * bin\Qt6Gui.dll
     * bin\Qt6Network.dll
     * bin\Qt6Widgets.dll

C. Opus 디코딩 라이브러리 (FMOD 설치 폴더의 'api\fsbank\lib' 디렉터리에서 복사)
   - runtime\opus\x64\ 에 복사:
     * api\fsbank\lib\x64\opus.dll
   - runtime\opus\x86\ 에 복사:
     * api\fsbank\lib\x86\opus.dll
   * 참고: x64 빌드는 runtime\fmod\fsbank\opus.dll을 폴백으로 자동 재사용할 수 있으나,
     두 폴더 모두 복사해 두는 것을 권장합니다.

[최종 실행 환경 폴더 구조]
(사용자 임의 폴더)\
+-- FSB_BANK_Extractor_Rebuilder_CS_GUI_x64.exe
+-- FSB_BANK_Extractor_Rebuilder_CS_GUI_x64.exe.config
+-- FSB_BANK_Extractor_Rebuilder_CS_GUI_x86.exe
+-- FSB_BANK_Extractor_Rebuilder_CS_GUI_x86.exe.config
+-- Newtonsoft.Json.dll
+-- README.txt
+-- LICENSES\    <-- (19개 라이선스 파일)
+-- runtime\
    +-- celt\
    |   +-- x86\ (libcelt-0061.dll, libcelt-0110.dll)
    |   +-- x64\ (libcelt-0061.dll, libcelt-0110.dll)
    +-- fmod\
    |   +-- native\
    |   |   +-- x86\
    |   |   |   +-- fmod.dll          <-- (FMOD api\core\lib\x86\fmod.dll 복사)
    |   |   |   +-- fmodstudio.dll    <-- (FMOD api\studio\lib\x86\fmodstudio.dll 복사)
    |   |   +-- x64\
    |   |       +-- fmod.dll          <-- (FMOD api\core\lib\x64\fmod.dll 복사)
    |   |       +-- fmodstudio.dll    <-- (FMOD api\studio\lib\x64\fmodstudio.dll 복사)
    |   +-- fsbank\
    |       +-- fsbankcl.exe          <-- (FMOD bin\fsbankcl.exe 복사)
    |       +-- libfsbvorbis64.dll    <-- (FMOD bin\libfsbvorbis64.dll 복사)
    |       +-- opus.dll              <-- (FMOD bin\opus.dll 복사)
    |       +-- Qt6Core.dll           <-- (FMOD bin\Qt6Core.dll 복사)
    |       +-- Qt6Gui.dll            <-- (FMOD bin\Qt6Gui.dll 복사)
    |       +-- Qt6Network.dll        <-- (FMOD bin\Qt6Network.dll 복사)
    |       +-- Qt6Widgets.dll        <-- (FMOD bin\Qt6Widgets.dll 복사)
    +-- mp2\
    |   +-- x86\ (twolame.dll)
    |   +-- x64\ (twolame.dll)
    |   +-- SOURCE\ (TwoLAME 0.4.0 source/build project)
    +-- mp3\
    |   +-- x86\ (libmp3lame.dll)
    |   +-- x64\ (libmp3lame.dll)
    |   +-- SOURCE\ (LAME 3.100 source/build project)
    +-- opus\
    |   +-- x86\
    |   |   +-- opus.dll              <-- (FMOD api\fsbank\lib\x86\opus.dll 복사)
    |   +-- x64\
    |       +-- opus.dll              <-- (FMOD api\fsbank\lib\x64\opus.dll 복사)
    +-- vorbis\
    |   +-- x86\ (libogg.dll, libvorbis.dll)
    |   +-- x64\ (libogg.dll, libogg64.dll, libvorbis.dll)


4. 코덱별 지원 현황 요약
--------------------------------------------------------------------------------
17개 코덱을 외부 CLI 없이 자체 파싱 및 인메모리 디코딩합니다.

- PCM 8-bit / PCM 16-bit: 재생 O / 추출 O / 리빌드 O (FSB1~4 유지, FSB5 선택 또는 변환)
- PCM 24/32-bit, Float: 재생 O / 추출 O / 리빌드 O (FSB5 전용, 변환 리빌드, 실제 파일 미검증)
- IMA ADPCM (FSB IMA): 재생 O / 추출 O / 리빌드 O (FSB1~4 유지, FSB5 동일 코덱 직접 기록)
- Xbox IMA: 재생 O / 추출 O / 리빌드 O (FSB1~4 유지, 1~2채널, 바이트 단위 일치 재인코딩)
- MPEG Layer 2 (MP2): 재생 O / 추출 O / 리빌드 O (FSB1~4 유지, 4채널 이상 짝수 다채널 지원)
- MPEG Layer 3 (MP3): 재생 O / 추출 O / 리빌드 O (FSB1~4 유지, FSB5 MPEG 동일 코덱 직접 기록(LAME) 또는 변환, FSB5 MPEG는 Rebuild Manager 진입에 fsbankcl.exe 필요)
- CELT (0.6.1 / 0.11.0): 재생 O / 추출 O / 리빌드 O (FSB3~5 원본 위치 직접 기록 유지)
- Ogg Vorbis (FSB3~4): 재생 O / 추출 O / 리빌드 O (원본 페이로드 크기 유지)
- Vorbis (FSB5): 재생 O / 추출 O / 리빌드 O (fsbankcl 연동 및 품질 자동 탐색)
- FADPCM (FSB5): 재생 O / 추출 O / 리빌드 O (fsbankcl 선택 빌드)
- VAG (PS-ADPCM): 재생 O / 추출 O / 리빌드 O (FSB1~4 유지, 인터리브/논인터리브 지원, FSB5 VAG는 리빌드 불가)
- GC-ADPCM: 재생 O / 추출 O / 리빌드 O (계수 보유 샘플 대상, FSB1~4 유지, FSB5 동일 코덱 직접 기록)
- ATRAC9 (AT9): 재생 O / 추출 O / 리빌드 X (공식 인코더 부재로 리빌드 불가)
- XMA (XMA1/XMA2): 재생 O / 추출 O / 리빌드 X (공식 인코더 부재로 리빌드 불가)
- Opus: 재생 O / 추출 O / 리빌드 O (FSB5 선택: Opus/Vorbis/FADPCM/PCM, fsbankcl 연동)


5. 사용 방법
--------------------------------------------------------------------------------
[파일 열기 및 일괄 복호화]
- File > Open File... (Ctrl + O) 또는 Open Folder... (Ctrl + Shift + O)를 사용하거나,
  윈도우 탐색기에서 파일/폴더를 창으로 드래그 앤 드롭합니다.
- 동일 폴더의 *.strings.bank가 있으면 이벤트/버스 이름을 자동으로 복원합니다.
- 암호화된 파일이 감지되면 일괄 복호화(Encrypted files) 대화상자가 표시됩니다.
  * Search: 개별 행 자동 검색
  * Check: 직접 입력한 키 검증
  * Search All Automatically: 전체 파일 일괄 다단계 키 탐색
  * 유효 키 확인 후 OK(Ctrl + Enter)를 누르면 세션 내 다른 파일에도 자동 적용됩니다.
  * 실패 시 최대 3회까지 다시 시도합니다.

[탐색 및 재생]
- 좌측 트리 뷰(Structure Explorer)에서 계층 구조를 탐색합니다.
- 상단 Search(Ctrl + F)로 최대 5,000건까지 실시간 필터링할 수 있습니다.
- 오디오 항목 우클릭 메뉴의 Index Tools(Select/Jump)... 로 인덱스 번호 이동 및
  대량 범위 선택(예: 100-200, 305)이 가능합니다.
- 하단 재생 컨트롤 또는 항목 더블클릭으로 미리듣기가 가능하며, Loop Playback 체크 시 루프 테스트를
  지원합니다.

[추출]
- 일괄 추출: 우측 하단 'Extract To'에서 경로 기준을 선택(Same as source file 등)한 뒤,
  File > Extract Checked... (Ctrl + E) 또는 Extract All... (Ctrl + Shift + E)을 누릅니다.
- 단일 추출: 오디오 항목 우클릭 > Extract This Item... 선택 후 저장 경로와 이름을 지정합니다.

[환경 설정]
- File > Settings...에서 Temporary Folder와 중복 파일명 처리(Rename automatically / Overwrite / Skip)를 설정합니다.
- 설정은 실행 파일 옆 settings.json에 저장되며, 쓰기 불가 시 %LOCALAPPDATA%\FSB_BANK_Extractor\settings.json으로 폴백합니다.

[오디오 리빌드 (Rebuild Manager)]
- 교체할 오디오 노드 또는 FSB 컨테이너 우클릭 > Rebuild Manager... 실행.
  * 지원 포맷: .wav, .ogg, .mp3, .flac, .aif, .aiff, .m4a
  * Auto-Match from Folder: 지정 폴더에서 정확 일치(Exact) 및 스마트(Smart) 자동 매칭.
  * 실시간 검증: 원본 대비 길이 차이를 [LONG], [SHORT], [ERR]로 표시합니다.
  * 주의: 레거시 FSB와 FSB5 직접 기록 경로(CELT·IMA·GC-ADPCM·MPEG)는 원본 크기보다 확장할 수
    없습니다. 초과 시 레거시·IMA·GC-ADPCM은 해당 항목을 건너뛰어 원본을 유지하며(교체 시도
    전건 초과 시 실패), FSB5 CELT·MPEG는 실패로 중단됩니다. FSB5 일반/Opus는 원본 창을
    넘으면 확인 후 독립 .fsb 또는 .bank 마지막 청크로 확장 저장할 수 있습니다. 반드시 원본
    파일을 백업한 후 작업하십시오.
- START BUILD 클릭 후 새 파일 경로를 지정하여 빌드를 수행합니다.

[실시간 오디오 분석기]
- 상단 메뉴 Tools > Audio Analyzer... 실행.
- 파형, 벡터스코프(위상), 스펙트럼, 스펙트로그램, 오실로스코프를 실시간 표시하며
  채널별 RMS/Peak, 클리핑 횟수, DC Offset, EBU R 128 기반 LUFS 및 True Peak(dBTP)를 측정합니다.


6. 문제 해결 (FAQ)
--------------------------------------------------------------------------------
Q1. 실행 시 fmod.dll / fmodstudio.dll 로드 실패 또는 BadImageFormatException 오류 발생
-> 실행 파일과 FMOD DLL의 비트 수(x64 / x86)가 맞지 않는 문제입니다.
   _x64.exe는 runtime\fmod\native\x64\, _x86.exe는 runtime\fmod\native\x86\ 에
   동일 비트의 DLL이 올바르게 들어있는지 확인하십시오.

Q2. 다운로드한 ZIP 압축 해제 후 실행 및 DLL이 차단되는 현상
-> Windows 보안 기능에 의해 외부 파일이 차단된 경우입니다.
   ZIP 파일 또는 압축 해제된 실행 파일/DLL을 우클릭 -> 속성 -> '차단 해제(Unblock)'를
   체크하고 적용하십시오.

Q3. FSB5 리빌드 시 fsbankcl.exe 누락 또는 Qt6Core.dll 오류 발생
-> runtime\fmod\fsbank\ 폴더에 fsbankcl.exe, libfsbvorbis64.dll, opus.dll,
   Qt6Core.dll, Qt6Gui.dll, Qt6Network.dll, Qt6Widgets.dll 7개 파일이 모두 복사되었는지
   확인하십시오. (fsbankcl.exe는 Windows 10 이상에서 동작합니다.)

Q4. Opus 오디오 재생·추출 또는 Opus 소스 리빌드에 실패하는 경우
-> opus.dll이 실행 파일 아키텍처에 맞게 배치되어 있는지 확인하십시오.
   runtime\opus\<arch>\opus.dll -> runtime\fmod\fsbank\opus.dll -> runtime\fsbank\opus.dll ->
   실행 파일 폴더 순으로 찾으며, _x86.exe는 runtime\opus\x86\opus.dll이 필요합니다.

Q5. 암호화 파일 자동 키 탐색이 실패하는 경우
-> 단일 .bank 파일만 열지 말고, 실행 파일·*.assets·설정 파일이 포함된 게임 데이터
   폴더 전체를 File > Open Folder... 로 열어 탐색 범위를 넓혀 보십시오.

Q6. 오류 원인 및 크래시 로그 확인 위치
-> 작업 중 발생 오류: 실행 파일 폴더의 logs\ErrorLog_*.log
   (쓰기 불가 시 %LOCALAPPDATA%\FSB_BANK_Extractor\logs)
-> 미처리 치명적 예외: 실행 파일 폴더의 logs\crash_*.log
   (접근 불가 시 %LOCALAPPDATA%\FSB_BANK_Extractor\logs -> %TEMP%\FSB_BANK_Extractor\logs)

Q7. 문제가 해결되지 않아 GitHub Issue로 제보할 때
-> 문제 해결이 어려우면 아래 저장소 이슈 페이지로 제보해 주십시오:
   https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues
   제보 시 사용 중인 실행 파일 아키텍처(_x64.exe 또는 _x86.exe), 설치한 FMOD Engine 버전,
   생성된 ErrorLog 또는 crash 로그 파일, 문제 발생 파일명 및 재현 단계를 함께 남겨주시면
   빠른 원인 분석에 큰 도움이 됩니다.


7. 라이선스 고지
--------------------------------------------------------------------------------
- 본 프로그램 자체 코드: GNU General Public License v3.0 (GPL-3.0)
- FMOD Engine: Firelight Technologies Pty Ltd.의 EULA가 적용됩니다. (FMOD 바이너리 미포함, 사용자가 직접 준비)
- 제3자 라이선스 전문은 LICENSES\ 폴더의 19개 라이선스 파일을 참조하십시오.
  (FMOD, Qt LGPLv3, LibAtrac9, libcelt 0.6.1/0.11.0, TwoLAME, LAME, libvorbis, libogg,
   Opus, Newtonsoft.Json, FFmpeg XMA, fsbext, guessfsb, vgmstream, xma2-rs, VGAudio,
   Fmod5Sharp, NLayer)
- LGPL 구성(TwoLAME·LAME): 원본 소스와 빌드 프로젝트를 runtime\mp2\SOURCE\twolame, runtime\mp3\SOURCE\lame 및 같은 폴더의 소스 압축 파일로 함께 배포합니다.
- 프로그램 아이콘: Google AI Studio의 Gemini 2.5 Flash Image 모델로 제작되었으며, 프로그램 소스 코드와 동일한 GPL-3.0으로 배포됩니다.



===== [ English ] =====

1. Overview
--------------------------------------------------------------------------------
A desktop utility to inspect, extract, and rebuild audio streams contained within
FMOD Sound Bank (.fsb) and Bank (.bank) files.

- Inspired by id-daemon's fsb_aud_extr.exe on the zenhax.com forum, reimagined
  and extensively expanded in C++ and C#.
- Rebuilding is supported in GUI v3.0.0 and above. (CLI and GUI v2.x do not support rebuild)
- Development of the CLI version (C++/C#) has been discontinued. If you need the CLI,
  please download v1.1.0 from GitHub Releases.


2. System Requirements & Architecture Selection
--------------------------------------------------------------------------------
- Required Runtime: Microsoft .NET Framework 4.8 (Built-in on most Windows 10/11)
- Recommended OS: Windows 10 or later (64-bit recommended)
  * High DPI, Windows long paths, and the rebuilding tool (fsbankcl.exe / Qt 6.5.3)
    require Windows 10 or later.
- Architecture:
  * Both 64-bit (_x64.exe) and 32-bit (_x86.exe) builds are included.
  * For standard 64-bit Windows, running _x64.exe is strongly recommended.
  * The bitness of the executable and the FMOD DLLs must match exactly.


3. FMOD Files Setup (CRITICAL: Manual Copy Required)
--------------------------------------------------------------------------------
Due to licensing restrictions, FMOD API binaries are NOT bundled in this release.
To use this software, install FMOD Engine from the official website and copy the
required files into the corresponding directories as detailed below.

[Download & Install]
- Official Download: https://www.fmod.com/download#fmodengine (Free account required)
- Target Version: FMOD Engine v2.03.11 (For GUI v3.0.0+)
- Default Installation Paths:
  * 64-bit Windows: C:\Program Files (x86)\FMOD SoundSystem\FMOD Studio API Windows
  * 32-bit Windows: C:\Program Files\FMOD SoundSystem\FMOD Studio API Windows

[List of Files to Copy Manually]
A. FMOD Runtime Libraries (Copy from the 'api' directory of FMOD installation)
   - Copy to runtime\fmod\native\x64\:
     * api\core\lib\x64\fmod.dll
     * api\studio\lib\x64\fmodstudio.dll
   - Copy to runtime\fmod\native\x86\:
     * api\core\lib\x86\fmod.dll
     * api\studio\lib\x86\fmodstudio.dll
   * Note: fmodL.dll is only needed for diagnostic debugging.

B. FSB5 Rebuilding Tool & DLLs (Copy from the 'bin' directory of FMOD installation)
   - Copy all 7 files below into runtime\fmod\fsbank\:
     * bin\fsbankcl.exe
     * bin\libfsbvorbis64.dll
     * bin\opus.dll
     * bin\Qt6Core.dll
     * bin\Qt6Gui.dll
     * bin\Qt6Network.dll
     * bin\Qt6Widgets.dll

C. Opus Decoding Library (Copy from the 'api\fsbank\lib' directory of FMOD installation)
   - Copy to runtime\opus\x64\:
     * api\fsbank\lib\x64\opus.dll
   - Copy to runtime\opus\x86\:
     * api\fsbank\lib\x86\opus.dll
   * Note: The 64-bit build can reuse runtime\fmod\fsbank\opus.dll as a fallback,
     but copying to both locations is recommended.

[Expected Directory Layout]
(Your Program Folder)\
+-- FSB_BANK_Extractor_Rebuilder_CS_GUI_x64.exe
+-- FSB_BANK_Extractor_Rebuilder_CS_GUI_x64.exe.config
+-- FSB_BANK_Extractor_Rebuilder_CS_GUI_x86.exe
+-- FSB_BANK_Extractor_Rebuilder_CS_GUI_x86.exe.config
+-- Newtonsoft.Json.dll
+-- README.txt
+-- LICENSES\    <-- (19 license files)
+-- runtime\
    +-- celt\
    |   +-- x86\ (libcelt-0061.dll, libcelt-0110.dll)
    |   +-- x64\ (libcelt-0061.dll, libcelt-0110.dll)
    +-- fmod\
    |   +-- native\
    |   |   +-- x86\
    |   |   |   +-- fmod.dll          <-- (Copy from FMOD api\core\lib\x86\fmod.dll)
    |   |   |   +-- fmodstudio.dll    <-- (Copy from FMOD api\studio\lib\x86\fmodstudio.dll)
    |   |   +-- x64\
    |   |       +-- fmod.dll          <-- (Copy from FMOD api\core\lib\x64\fmod.dll)
    |   |       +-- fmodstudio.dll    <-- (Copy from FMOD api\studio\lib\x64\fmodstudio.dll)
    |   +-- fsbank\
    |       +-- fsbankcl.exe          <-- (Copy from FMOD bin\fsbankcl.exe)
    |       +-- libfsbvorbis64.dll    <-- (Copy from FMOD bin\libfsbvorbis64.dll)
    |       +-- opus.dll              <-- (Copy from FMOD bin\opus.dll)
    |       +-- Qt6Core.dll           <-- (Copy from FMOD bin\Qt6Core.dll)
    |       +-- Qt6Gui.dll            <-- (Copy from FMOD bin\Qt6Gui.dll)
    |       +-- Qt6Network.dll        <-- (Copy from FMOD bin\Qt6Network.dll)
    |       +-- Qt6Widgets.dll        <-- (Copy from FMOD bin\Qt6Widgets.dll)
    +-- mp2\
    |   +-- x86\ (twolame.dll)
    |   +-- x64\ (twolame.dll)
    |   +-- SOURCE\ (TwoLAME 0.4.0 source/build project)
    +-- mp3\
    |   +-- x86\ (libmp3lame.dll)
    |   +-- x64\ (libmp3lame.dll)
    |   +-- SOURCE\ (LAME 3.100 source/build project)
    +-- opus\
    |   +-- x86\
    |   |   +-- opus.dll              <-- (Copy from FMOD api\fsbank\lib\x86\opus.dll)
    |   +-- x64\
    |       +-- opus.dll              <-- (Copy from FMOD api\fsbank\lib\x64\opus.dll)
    +-- vorbis\
    |   +-- x86\ (libogg.dll, libvorbis.dll)
    |   +-- x64\ (libogg.dll, libogg64.dll, libvorbis.dll)


4. Codec Support Summary
--------------------------------------------------------------------------------
17 codecs are parsed and decoded in-memory without external CLI tools:

- PCM 8-bit / PCM 16-bit: Play O / Extract O / Rebuild O (FSB1-4 kept, FSB5 choice/convert)
- PCM 24/32-bit, Float: Play O / Extract O / Rebuild O (FSB5-only, convert rebuild, untested on real files)
- IMA ADPCM (FSB IMA): Play O / Extract O / Rebuild O (FSB1-4 kept, FSB5 same-codec direct patch)
- Xbox IMA: Play O / Extract O / Rebuild O (FSB1-4 kept, 1-2ch, byte-identical re-encoding)
- MPEG Layer 2 (MP2): Play O / Extract O / Rebuild O (FSB1-4 kept, 4+ even multichannel supported)
- MPEG Layer 3 (MP3): Play O / Extract O / Rebuild O (FSB1-4 kept, FSB5 same-codec MPEG LAME patch or convert; FSB5 MPEG needs fsbankcl.exe to enter Rebuild Manager)
- CELT (0.6.1 / 0.11.0): Play O / Extract O / Rebuild O (FSB3-5 direct in-place injection)
- Ogg Vorbis (FSB3-4): Play O / Extract O / Rebuild O (Preserves original OggS payload size)
- Vorbis (FSB5): Play O / Extract O / Rebuild O (Integrated fsbankcl + auto quality tuning)
- FADPCM (FSB5): Play O / Extract O / Rebuild O (Target selection build via fsbankcl)
- VAG (PS-ADPCM): Play O / Extract O / Rebuild O (FSB1-4 kept, interleaved/planar support; FSB5 VAG cannot be rebuilt)
- GC-ADPCM: Play O / Extract O / Rebuild O (Samples with coeff only; FSB1-4 kept, FSB5 same-codec direct patch)
- ATRAC9 (AT9): Play O / Extract O / Rebuild X (No public encoder available)
- XMA (XMA1/XMA2): Play O / Extract O / Rebuild X (No public encoder available)
- Opus: Play O / Extract O / Rebuild O (FSB5 choice: Opus/Vorbis/FADPCM/PCM via fsbankcl)


5. Quick Usage Guide
--------------------------------------------------------------------------------
[Opening Files & Batch Decryption]
- Use File > Open File... (Ctrl + O) or Open Folder... (Ctrl + Shift + O), or drag and drop.
- Accompanying *.strings.bank files are auto-loaded to restore event and bus paths.
- If encrypted containers are detected, the batch decryption dialog will open:
  * Search: Auto-search key for a single file.
  * Check: Validate manually entered key.
  * Search All Automatically: Multi-stage heuristic search across containers and folders.
  * Press OK (Ctrl + Enter) to cache validated keys for subsequent files in the session.
  * Up to 3 attempts per row.

[Navigation & Playback]
- Navigate hierarchy in the left Structure Explorer tree.
- Use top Search bar (Ctrl + F) with debounced real-time filtering (up to 5,000 matches).
- Right-click an audio item and select Index Tools (Select/Jump)... to jump or select ranges.
- Use the bottom transport bar or double-click an item to preview audio. Enable Loop Playback to test loop points.

[Extraction]
- Batch: Select extraction path mode (Extract To: Same as source file, etc.) and click
  File > Extract Checked... (Ctrl + E) or Extract All... (Ctrl + Shift + E).
- Single: Right-click an audio item > Extract This Item... to pick exact path and filename.

[Settings]
- File > Settings... configures the Temporary Folder and duplicate filename handling (Rename automatically / Overwrite / Skip).
- Settings are saved in settings.json next to the executable, falling back to %LOCALAPPDATA%\FSB_BANK_Extractor\settings.json.

[Audio Rebuilding]
- Right-click an audio item or FSB container > Rebuild Manager...
  * Supported replacements: .wav, .ogg, .mp3, .flac, .aif, .aiff, .m4a
  * Auto-Match from Folder: Matches files via Exact or Smart (stripping numeric suffixes) search.
  * Real-time Validation: Length differences are flagged as [LONG], [SHORT], or [ERR].
  * Note: Legacy FSB and FSB5 direct-patch paths (CELT, IMA, GC-ADPCM, MPEG) cannot expand
    beyond the original byte size. On overflow, Legacy, IMA, and GC-ADPCM skip the item to
    keep the original (or fail if every attempted replacement overflows), while FSB5 CELT and
    MPEG fail immediately. General FSB5/Opus can be saved larger (standalone .fsb or the last
    .bank chunk) after confirmation. Always back up original game files before applying
    rebuilt banks.
- Click START BUILD to produce the repacked archive.

[Real-time Audio Analyzer]
- Open Tools > Audio Analyzer... during playback.
- Offers real-time Waveform, Vectorscope (Lissajous phase), Spectrum, Spectrogram,
  Oscilloscope, RMS/Peak meters, clip counter, DC offset, and EBU R 128 LUFS / True Peak (dBTP).


6. Troubleshooting (FAQ)
--------------------------------------------------------------------------------
Q1. Startup fails with DLL load error or BadImageFormatException (Win32 Error 193)
-> Mismatched bitness between executable and FMOD DLLs.
   Verify that 64-bit DLLs reside in runtime\fmod\native\x64\ for _x64.exe, and
   32-bit DLLs reside in runtime\fmod\native\x86\ for _x86.exe.

Q2. Executable or DLLs blocked by Windows Security
-> Downloaded archives may be marked with the 'Zone.Identifier' alternate data stream.
   Right-click the ZIP or extracted EXE/DLL -> Properties -> Check 'Unblock' -> Apply.

Q3. FSB5 rebuild fails with missing fsbankcl.exe or Qt6Core.dll error
-> Ensure all 7 files (fsbankcl.exe, libfsbvorbis64.dll, opus.dll, Qt6Core.dll, Qt6Gui.dll,
   Qt6Network.dll, Qt6Widgets.dll) exist in runtime\fmod\fsbank\.
   (Note that fsbankcl.exe requires Windows 10 or later.)

Q4. Opus playback, extraction, or Opus-source rebuilding fails
-> Check that opus.dll matches the executable's architecture. The program searches
   runtime\opus\<arch>\opus.dll -> runtime\fmod\fsbank\opus.dll -> runtime\fsbank\opus.dll ->
   the executable folder in order; _x86.exe requires runtime\opus\x86\opus.dll.

Q5. Automatic key search fails on encrypted files
-> Instead of opening a single .bank file, open the entire game data root directory
   containing executables, *.assets, and config files via File > Open Folder...

Q6. Where to find diagnostic logs
-> Operational errors: <exe>\logs\ErrorLog_*.log
   (fallback: %LOCALAPPDATA%\FSB_BANK_Extractor\logs)
-> Unhandled crashes: <exe>\logs\crash_*.log
   (fallback: %LOCALAPPDATA%\FSB_BANK_Extractor\logs -> %TEMP%\FSB_BANK_Extractor\logs)

Q7. Reporting issues on GitHub
-> If you encounter unresolvable issues, please report them to our repository issue tracker:
   https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues
   Please include your executable architecture (_x64 or _x86), installed FMOD Engine version,
   relevant ErrorLog / crash log files, the target file name, and reproduction steps.


7. Licenses & Credits
--------------------------------------------------------------------------------
- Project Source Code: GNU General Public License v3.0 (GPL-3.0)
- FMOD Engine: Governed by the FMOD EULA from Firelight Technologies Pty Ltd. (FMOD binaries not included; must be provided by user).
- Third-Party Licenses: See the 19 individual license files located in the LICENSES\ directory
  (FMOD, Qt LGPLv3, LibAtrac9, libcelt 0.6.1/0.11.0, TwoLAME, LAME, libvorbis, libogg,
   Opus, Newtonsoft.Json, FFmpeg XMA, fsbext, guessfsb, vgmstream, xma2-rs, VGAudio,
   Fmod5Sharp, NLayer).
- LGPL components (TwoLAME, LAME): The original sources and build projects are redistributed under runtime\mp2\SOURCE\twolame and runtime\mp3\SOURCE\lame, together with the source archives in the same folders.
- Application Icon: Generated with Google AI Studio's Gemini 2.5 Flash Image model, and distributed under the same GPL-3.0 license as the project source code.
================================================================================