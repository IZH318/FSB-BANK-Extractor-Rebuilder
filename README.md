# FSB/BANK Extractor & Rebuilder

<p align="center">
  <img src="https://img.shields.io/badge/Windows-7%2B-0078D6.svg?style=flat-square&logo=windows&logoColor=white" alt="OS: Windows 7+">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4.svg?style=flat-square&logo=dotnet&logoColor=white" alt=".NET Framework 4.8">
  <img src="https://img.shields.io/badge/License-GPL%20v3-blue.svg?style=flat-square" alt="License: GPL v3">
  <img src="https://img.shields.io/badge/Powered%20by-FMOD-000000.svg?style=flat-square&logo=fmod&logoColor=white" alt="Powered by FMOD">
</p> <BR>

<div align="center">

| CLI 버전 (v1.x) | GUI 버전 (v3.x) |
| :---: | :---: |
| <img width="400" alt="CLI Screenshot" src="readme-images/캡처_2025_02_19_13_50_51_945.png"> | <img width="400" alt="GUI Screenshot" src="readme-images/캡처_2025_12_08_23_06_26_859.png"> |

</div>

<BR>

FMOD Sound Bank(`.fsb`) 및 Bank(`.bank`) 파일의 오디오 스트림을 분석하고, 내용을 탐색하며, Waveform Audio(`.wav`) 파일로 추출하는 프로그램입니다. 명령줄(CLI) 버전과 그래픽 사용자 인터페이스(GUI) 버전을 모두 제공합니다. <BR> <BR>

**GUI v3.0.0 버전부터는** 단순 추출을 넘어, 원하는 오디오로 교체하여 다시 패키징하는 **'리빌드(Rebuild)' 기능이 추가**되었습니다. 이에 맞춰 프로젝트 이름도 **FSB/BANK Extractor & Rebuilder**로 변경되었습니다. <BR> <BR>

⚠️ **참고:** 이 프로그램은 zenhax.com 포럼의 id-daemon 님이 작성한 `fsb_aud_extr.exe` ([게시글 링크](https://zenhax.com/viewtopic.php@t=1901.html))에서 아이디어를 얻어, C++과 C#으로 재구현한 프로젝트입니다. <BR> <BR>

---

📢 **개발 상태 안내**<BR>
현재 C++ 및 C#으로 작성된 **CLI 버전**의 신규 기능 개발은 **중단**된 상태입니다. <BR>
CLI 환경에서의 사용이 필요하시다면, 마지막 안정 버전인 **[v1.1.0](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/releases/tag/v1.1.0)** 릴리스를 사용해 주시기 바랍니다. <BR>
추후 CLI 버전 업데이트가 재개될 경우 다시 안내해 드리겠습니다. <BR>

---

**영문 버전의 README는 [README_EN.md](README_EN.md)에서 확인하실 수 있습니다.** <BR>
**You can find the English version of the README in [README_EN.md](README_EN.md).**

<BR>

## 🔍 주요 기능 및 개선 사항

- **공통 개선 사항**

   - **확장된 파일 처리 기능:**
       - **Bank 파일 지원 (.bank):** FSB 파일뿐만 아니라, `.bank` 파일에 포함된 내부 FSB 데이터까지 직접 분석하고 처리합니다. (기존 프로그램은 FSB 파일만 지원) <BR> <BR>

   - **향상된 출력 제어:**
       - **다양한 출력 디렉토리 옵션:** 명령줄 인수 또는 GUI 옵션을 통해 WAV 저장 위치를 유연하게 선택할 수 있습니다 (`-res`, `-exe`, `-o` 옵션).
       - **자동 하위 폴더 생성:** 원본 파일명을 기준으로 하위 폴더를 자동으로 생성하여 추출된 파일을 체계적으로 분류 및 저장합니다.
       - **개선된 WAV 파일 이름 생성:** FSB 내부의 Sub-Sound 이름을 활용하여 파일명을 지정하므로, 추출 후 파일 식별이 용이합니다.
       - **사용자 맞춤형 출력, 체계적인 파일 구성, 효율적인 워크플로우 지원.** <BR> <BR>

   - **강력한 오류 처리 및 검증:**
       - **Verbose Logging:** 상세 로그(명령줄 인수 `-v` 또는 GUI 체크박스 활성화)를 통해 심층 분석 및 디버깅을 지원합니다.
       - **로그 레벨 구분:** INFO, WARNING, ERROR 레벨로 로그를 분류하여 효율적인 문제 식별이 가능합니다.
       - **진행률 표시 (CLI & GUI):** CLI 환경에서는 텍스트로, GUI에서는 시각적인 바로 작업 진행 상태를 명확하게 제공합니다.
       - **향상된 디버깅, 오류 추적, 사용자 피드백 강화.** <BR> <BR>

   - **국제화 지원:**
       - **유니코드 완벽 지원:** UTF-8 인코딩을 사용하여 다국어 파일 경로와 내부 사운드 이름을 완벽하게 호환합니다.
       - **파일명 호환성 강화:** 파일 이름에 사용할 수 없는 특수 기호를 호환 가능한 문자로 자동 변환하여 파일 시스템 오류를 예방합니다.
       - **글로벌 호환성, 데이터 손실 방지, 폭넓은 사용자 지원.** <BR> <BR>

   - **향상된 코드 품질 및 유지보수성:**
       - **최신 언어 (C++, C#) 및 OOP 디자인:** 확장 용이성을 고려한 객체 지향 설계로 작성되었습니다.
       - **안정적인 리소스 관리 (RAII/using):** 자동 리소스 관리 기법을 적용하여 메모리 누수를 방지하고 프로그램 안정성을 높였습니다.
       - **최신 FMOD Engine 버전 사용:** 최신 FMOD Engine(CLI: v2.03.06, GUI: v2.03.11)을 사용하여 최신 기능과 안정성을 활용합니다.
       - **향상된 코드 품질, 쉬운 유지보수, 프로그램 안정성 증대, 최신 FMOD 엔진 기능 활용.** <BR> <BR>

- **CLI 버전 개선 사항**

   - **명령줄 옵션을 통한 출력 제어:** `-res`, `-exe`, `-o` 명령줄 인수를 통해 유연한 출력 디렉토리 선택 기능을 제공합니다.
   - **텍스트 기반 진행률 표시기:** 대용량 파일 처리 시, 텍스트 기반의 진행률 업데이트를 제공합니다.
   - **명령줄 제어 강화, CLI 환경 피드백 개선, 명령줄 워크플로우 및 자동화 작업 최적화.** <BR> <BR>

- **GUI 버전 개선 사항**

   - **리빌드 시스템 전면 개편 (Rebuild Manager 도입):**
       -   `.bank` 또는 `.fsb` 파일 내의 특정 오디오를 사용자가 원하는 다른 오디오 파일(WAV, MP3, OGG 등)로 **교체**하는 기능을 추가했습니다.
       -   FMOD 공식 명령줄 도구인 `fsbankcl.exe`와의 통합을 통해 원본과 완벽하게 호환되는 FSB 파일을 안정적으로 생성합니다.
       -   **배치(Batch) 리빌드:** 데이터 그리드 뷰를 통해 여러 사운드를 한 번에 교체할 수 있습니다.
       -   **지능형 자동 매칭 (Auto-Match):**
           -   **정확히 일치(Exact Match):** 지정한 폴더 내에서 내부 사운드 이름과 파일명이 정확히 일치하는 파일을 우선적으로 찾아 매칭합니다. (예: `sound_01` -> `sound_01.wav`)
           -   **스마트 매칭(Smart Match):** 정확한 파일이 없을 경우, 숫자 접미사를 제외한 기본 이름으로 다시 검색하여 대체 파일을 제안합니다. (예: `sound_01`, `sound_02`에 대해 `sound.wav`를 매칭)
           -   **사용자 확인 단계:** 검색 완료 후, 매칭 결과를 요약하여 보여주고 사용자가 적용 범위를 최종 선택할 수 있도록 하여 안정성을 높였습니다.
       -   **실시간 유효성 검사:** 교체할 오디오 파일의 길이를 원본과 **실시간으로 비교**하여, 너무 길거나 짧을 경우 UI에 즉시 경고([LONG], [SHORT])를 표시합니다. 루프(Loop)가 깨질 가능성도 함께 경고하여 안정성을 높였습니다.
       -   **이진 탐색(Binary Search) 알고리즘**을 도입하여, 원본 파일의 데이터 크기를 초과하지 않는 최적의 압축 품질을 자동으로 찾아냅니다.
       -   **프로세스 수명 주기 관리:** 외부 빌드 도구의 실행 상태를 엄격하게 추적하여, 작업 중단이나 강제 종료 시 백그라운드에 **좀비 프로세스**가 남지 않도록 관리 로직을 강화했습니다.
   - **실시간 오디오 분석기 추가 (Tools 메뉴):**
       - **종합 시각화:** 파형, 스펙트럼, 스펙트로그램, 벡터스코프, 오실로스코프를 실시간으로 렌더링하며, 화면 깜빡임 현상을 제거하기 위해 **더블 버퍼링(Double Buffering)** 기술을 적용했습니다.
       - **정밀 측정:** 채널별 RMS/Peak 미터링, 클리핑 카운터, DC 오프셋을 제공합니다.
       - **라우드니스 분석:** EBU R 128 등 방송 표준에 기반한 LUFS 및 True Peak(dBTP)를 측정하며, 볼륨 변경 시 측정을 자동 초기화하여 데이터 무결성을 보장합니다.
   - **대량 파일 관리 및 인덱스 도구 (Index Tools):** 
       -   수천 개의 오디오 파일 중 특정 번호(Index)로 즉시 이동하는 **Jump to Index** 기능과, 범위(`100-200`) 입력을 통해 대량의 파일을 한 번에 선택하는 **Select Indices** 기능을 지원하여 작업 효율을 극대화했습니다.
   - **오디오 미리듣기 시스템:** 
       -   추출 과정을 거치지 않고도 프로그램 내에서 즉시 오디오를 재생(Play), 일시정지(Pause), 정지(Stop)할 수 있습니다.
       -   **탐색 바**와 **볼륨 조절**, **루프(Loop) 강제 재생** 옵션을 통해 오디오 데이터를 세밀하게 검증할 수 있습니다.
       -   **자동 재생 안정성 강화:** 빠른 목록 스크롤 시 발생하던 재생 끊김 및 엔진 오류를 방지하기 위해 입력 지연(Debounce) 처리와 리소스 정리 대기 로직을 적용했습니다.
   - **Strings Bank 통합 지원:** 
       -   `.strings.bank` 파일을 자동으로 감지하거나 **수동으로 로드**하여, 암호화된 GUID(예: `{a1b2...}`)로 표시되던 항목들을 개발자가 지정한 **실제 이벤트 이름**으로 자동 변환하여 표시합니다.
   - **실시간 검색 및 고급 내비게이션:** 
       -   최적화된 검색 엔진을 탑재하여, 수천 개의 오디오 노드 중 이름이 일치하는 항목만 리스트 형태로 신속하게 필터링하여 보여줍니다.
       -   **디바운싱(Debouncing) 기술**을 적용하여, 사용자가 타이핑을 멈출 때만 검색을 수행함으로써 불필요한 연산을 줄이고 대량의 데이터에서도 쾌적한 반응 속도를 제공합니다.
       -   검색 결과에서 **Open File Location** 기능을 사용하면, 트리 구조 내의 원본 위치로 즉시 이동하여 파일의 맥락을 파악할 수 있습니다.
   - **통합 상세 정보 패널:** 
       -   별도의 팝업 창을 띄우는 불편함 없이, 항목을 클릭하면 우측 패널에서 오디오의 상세 메타데이터를 즉시 확인할 수 있습니다.
       -   **확장된 정보 표시:** 기존의 포맷, 채널, 비트레이트 정보뿐만 아니라 **3D Sound 설정(Min/Max 거리, 원뿔 각도), Music Channel 속성, Metadata Tags, Sync Points** 등 FMOD 내부의 심층적인 데이터까지 분석하여 표시합니다.
   - **데이터 관리 및 내보내기:** 
       -   **CSV 파일 추출:** 현재 로드된 모든 파일의 구조와 상세 속성을 CSV 파일로 내보낼 수 있습니다. (3D 설정, 태그 등 확장된 메타데이터 포함)
       -   **체크박스 기반 추출:** 원하는 항목만 체크박스로 선택하여 일괄 추출할 수 있습니다.
       -   **사용자 중심 추출 방식:** 일괄 추출 시에는 폴더 구조를 유지하지만, **단일 파일 추출 시에는 '다른 이름으로 저장' 대화상자**를 통해 사용자가 직접 경로와 파일명을 지정할 수 있도록 개선되었습니다.
       -   추출 위치를 '원본 파일과 동일한 경로', '사용자 지정 고정 경로', '매번 묻기' 중에서 유연하게 선택할 수 있습니다.
       -   **로그 파일 개선:** 추출 및 리빌드 작업 로그 파일의 헤더에 시스템 정보와 작업 환경을 상세히 기록하도록 개선되었습니다.
   - **사용자 편의성 및 워크플로우:**
       - **드래그 앤 드롭 지원:** 탐색기에서 파일 및 폴더를 프로그램 창으로 직접 끌어와 간편하게 로드할 수 있습니다.
       - **단축키 지원:** 파일 열기(Ctrl+O), 검색(Ctrl+F), 추출(Ctrl+E) 등 주요 기능에 대한 단축키를 완벽하게 지원합니다.
       - **High DPI 지원:** 고해상도 모니터 사용 시 UI가 흐려지지 않고 선명하게 표시되도록 개선했습니다.
   - **성능 최적화 및 안정성 강화:** 
       -   **파일 액세스 구조 개선 (Caching):** 파일 분석 시 열어둔 핸들을 메모리에 유지하여, 재생이나 추출 시 파일을 다시 읽는 과정을 생략함으로써 대용량 파일에서의 반응 속도를 극대화했습니다.
       -   **일괄 추출 방식 개선:** 동일한 컨테이너 내의 파일들을 한 번에 묶어서 처리하는 로직을 적용하여, 컨테이너를 반복적으로 열고 닫는 오버헤드를 제거하고 대량 추출 속도를 비약적으로 높였습니다.
       -   **대용량 파일 스트리밍 처리:** 수 기가바이트(GB) 단위의 대용량 `.bank` 파일을 처리할 때 발생하던 메모리 부족(OOM) 문제를 해결하기 위해, 파일을 메모리에 통째로 적재하지 않고 **스트리밍(Streaming) 방식**으로 읽고 쓰도록 입출력 엔진을 전면 교체했습니다.
       -   **레거시 포맷(FSB3/4) 지원:** 최신 FMOD API에서 제대로 인식하지 못하는 구버전(FSB3, FSB4) 파일에 대해, 바이너리 헤더를 직접 분석하는 **하이브리드 파싱 엔진**을 탑재하여 정상적인 구조 분석뿐만 아니라 재생 및 추출까지 지원합니다.
       -   **FMOD 스레드 안전성 강화:** UI 스레드와 백그라운드 작업 간의 충돌을 방지하기 위해 FMOD API 호출에 대한 동기화 잠금(Lock) 처리를 고도화했습니다.
       -   **임시 파일 정리 로직 고도화 (Non-blocking Cleanup):** 프로그램 시작 시 잔여 임시 파일을 정리할 때, 파일 잠금(Lock) 문제로 인한 실행 지연을 방지하기 위해 백그라운드 프로세스를 활용한 비동기 삭제 방식을 적용했습니다.
       -   **메모리 누수 방지:** 반복적인 작업 시에도 메모리가 누적되지 않도록 가비지 컬렉션(GC) 최적화 및 리소스 해제 로직을 강화했습니다.
       -   **병렬 스캔 및 비동기 처리:** `Parallel.ForEach`와 `async/await`를 전면 도입하여 대량의 파일/폴더를 불러올 때 UI 프리징 없이 고속으로 분석합니다.
       -   **세분화된 진행률 표시:** 전체 진행률만 표시하던 방식에서 **각 파일 단위의 세부 진행률**(`Parsing FSB chunk 3/5` 등)을 표시하도록 개선하여 대용량 작업 시 응답성을 높였습니다.
       -   **FSB 분석 로직 강화:** 유효하지만 내용이 없는 '유령' FSB 청크(주로 FADPCM의 패딩 데이터)를 분석 단계에서 필터링하여 UI에 불필요한 항목이 표시되지 않도록 안정성을 향상시켰습니다.
       -   **저수준 바이너리 파싱:** FSB 헤더를 직접 분석하여 일부 압축 포맷에서 더 정확한 오디오 데이터 정보를 확보하고, 분석 오류를 줄였습니다.
       -   **유연한 아키텍처 지원 (AnyCPU):** 기존 x86 빌드에서 **AnyCPU**로 변경하여, 32비트와 64비트 운영체제에서 모두 네이티브로 실행됩니다. 프로그램의 동작 모드(32비트/64비트)는 사용자가 애플리케이션 폴더에 복사하는 FMOD 라이브러리(fmod.dll 등)의 아키텍처에 따라 자동으로 결정됩니다.

<BR>

## 🔄 업데이트 내역

### v3.3.1 (2025-12-30) - GUI Only
이번 업데이트는 **체감 성능**과 **반응 속도**를 개선하는 데 집중했습니다. 내부 엔진에 **캐싱 시스템**을 도입하여 대용량 파일을 다룰 때 발생하던 딜레이를 제거했습니다. **(CLI 버전은 변경 사항 없음)**

-   #### **⚡ 성능 최적화**
    -   **파일 액세스 구조 개선 (Caching):**
        -   파일을 분석할 때 열어둔 연결 통로(Handle)를 닫지 않고 메모리에 유지하여, 이후 재생이나 추출 요청 시 **파일을 다시 읽는 과정을 생략**합니다.
        -   덕분에 수천 개의 오디오가 담긴 대용량 `.bank` 파일에서도 버벅임 없이 **즉시 재생**이 가능해졌으며, 불필요한 디스크 읽기 작업을 줄였습니다.
    -   **일괄 추출 방식 개선:**
        -   파일을 하나 추출할 때마다 컨테이너를 열고 닫던 방식을 버리고, **같은 컨테이너에 속한 파일들을 한 번에 묶어서 처리**하도록 변경했습니다.
        -   컨테이너를 단 한 번만 연 상태에서 내부 사운드를 연속으로 뽑아내기 때문에 다량의 파일을 추출할 때 속도가 빨라졌습니다.

-   #### **🖱️ 사용자 경험 및 안정성**
    -   **자동 재생 및 엔진 안정성 강화:**
        -   `Auto-Play` 옵션을 켜고 빠르게 클릭할 때 소리가 정상적으로 나오지 않던 문제를 해결했습니다.
        -   **입력 지연(Debounce) 처리**로 불필요한 재생 요청을 거르고, 엔진 내부에는 리소스 정리 시간을 확보하여 연속 재생 시 발생하던 오류를 원천 차단했습니다.

-   #### **🛠️ 코드 품질 강화**
    -   **전면적인 코드 상수화:** 프로그램 전반에 흩어져 있던 메시지나 설정값들을 별도의 내부 클래스로 분리하여 관리 효율성을 높였습니다.
    -   **방어적 코딩 적용:** 주요 기능의 실행 및 종료 단계에서 발생할 수 있는 예외 상황에 대한 처리를 강화하여 프로그램이 더욱 견고해졌습니다.

<BR>

<details>
<summary>📜 이전 업데이트 내역 - 클릭하여 열기</summary>

> <details>
> <summary>v3.3.0 (2025-12-24) - GUI Only</summary>
>
>
> 이번 업데이트는 **시스템 안정성**과 **대용량 파일 처리 성능**을 극한으로 끌어올리는 데 중점을 두었습니다. 내부 아키텍처를 완전히 재설계하여, 수 기가바이트(GB) 단위의 파일 작업 시에도 메모리 부족 없이 안정적인 동작을 보장합니다. **(CLI 버전은 변경 사항 없음)**
>
> -   #### **🏗️ 핵심 아키텍처 개선 (Major Refactoring)**
>     -   **서비스 지향 아키텍처 (SOA) 도입:** 기존의 거대한 단일 코드 구조를 FMOD 제어, 파일 로딩, 추출 서비스, 리빌드 서비스 등 역할별로 모듈화하여 코드 안정성과 유지보수성을 획기적으로 개선했습니다.
>     -   **스트리밍 I/O 엔진 전면 교체:** 대용량 `.bank` 파일 처리 시 발생하던 메모리 부족(OOM) 문제를 원천 차단하기 위해, 파일을 메모리에 통째로 올리는 방식에서 **스트리밍(Streaming) 방식**으로 읽고 쓰도록 변경했습니다.
>     -   **프로세스 수명 주기 관리 강화:** 외부 빌드 도구(`fsbankcl.exe`) 실행 시 프로세스 상태를 엄격하게 추적하며, 작업 중단이나 강제 종료 시 백그라운드에 **좀비 프로세스**가 남지 않도록 강제 정리 로직을 추가했습니다.
>
> -   #### **📊 성능 벤치마크 (v3.2.0 vs v3.3.0)**
>     -   38,736개의 파일을 포함하는 대용량 컨테이너 처리 테스트 결과, **메모리 사용량은 95% 이상 감소**하고 **작업 속도는 2배 가까이 향상**되었습니다. (단, 측정 결과는 테스트 환경 기준이며, 사용자의 PC 사양 및 환경에 따라 달라질 수 있습니다.)
>
>         | 구분 | 항목 | v3.2.0 | v3.3.0 | 개선율 및 분석 |
>         | :--- | :--- | :---: | :---: | :--- |
>         | **시스템 자원** | **RAM 사용량 (Peak)** | 6.2 GB | **278 MB** | **메모리 사용량 95.5% 감소** |
>         | **준비 단계** | 추출 (38,736 파일) | 46분 58초 | **18분 36초** | **처리 속도 2.52배 향상** |
>         | **빌드 단계** | 1회 빌드 평균 시간 | 2분 30초 | **2분 12초** | 빌드 시간 12.0% 단축 |
>         | **최적화 단계** | 최적화 총 소요 시간 | 20분 03초 | **17분 53초** | 프로세스 효율화로 10.8% 단축 |
>         | **종합** | **총 소요 시간** | 1시간 07분 10초 | **37분 10초** | **전체 작업 시간 44.7% 단축** |
>
> -   #### **🚀 기능 보완 및 최적화**
>     -   **레거시 포맷(FSB3/4) 지원:** 최신 FMOD API에서 제대로 인식하지 못하는 구버전(FSB3, FSB4) 파일에 대해, 바이너리 헤더를 직접 분석하는 **하이브리드 파싱 엔진**을 탑재했습니다. API 로딩 실패 시 자동으로 수동 분석 모드로 전환되어 데이터를 복구하며, 이를 통해 **FSB3/4 파일의 구조 분석뿐만 아니라 정상적인 재생 및 추출까지 지원**합니다.
>     -   **상세 정보 패널(Metadata) 강화:** 기존의 기본적인 오디오 속성 외에도 **3D Sound 설정(Min/Max 거리, 원뿔 각도), Music Channel 속성, Metadata Tags, Sync Points** 등 FMOD 내부의 심층적인 메타데이터까지 모두 분석하여 표시하도록 개선했습니다.
>     -   **데이터 내보내기 확장:**
>         -   **로그 파일 헤더 개편:** 추출 및 리빌드 로그 파일의 상단 헤더에 시스템 정보(OS, CPU 코어 수)와 작업 환경 정보가 자동으로 기록되도록 수정하여 문제 해결(Troubleshooting) 용이성을 높였습니다.
>         -   **CSV 데이터 필드 추가:** CSV 내보내기 시, 위에서 언급된 확장 메타데이터(3D 설정, 태그 등)와 **PCM 데이터 길이, 주파수(Hz)** 등의 정보가 추가된 컬럼으로 저장되어 더욱 정밀한 데이터 분석이 가능합니다.
>     -   **최적화 탐색 로직 개선:** 이진 탐색(Binary Search) 과정에서 성공적으로 빌드된 파일을 폐기하지 않고 최종 결과물로 재사용하도록 로직을 개선하여 불필요한 재빌드 과정을 생략했습니다.
>     -   **메모리 누수 방지 및 최적화:** 리빌드 매니저 창을 반복적으로 열고 닫을 때 메모리가 누적되는 현상을 발견하여, 창을 닫을 때 명시적으로 리소스를 해제하고 가비지 컬렉션(GC)을 유도하도록 수정했습니다.
>     -   **실시간 분석기 화면 깜빡임 해결:** 실시간 분석 그래프(파형, 스펙트럼 등)를 그릴 때 발생하던 화면 깜빡임 현상을 제거하기 위해 패널에 **더블 버퍼링(Double Buffering)** 기술을 강제로 활성화했습니다.
>     -   **고해상도 디스플레이(High DPI) 지원:** 윈도우 디스플레이 배율 설정에 따라 UI가 흐려지지 않고 선명하게 렌더링되도록 개선했습니다.
>     -   **지능형 오디오 추출 방식 적용:** 추출 시 기본적으로 고속 스트리밍 방식을 사용하되, 스트리밍이 불가능한 특수 포맷이 감지되면 자동으로 메모리 기반 디코딩 방식으로 전환하여 속도와 호환성을 모두 확보했습니다.
>     -   **비동기 임시 파일 삭제:** 프로그램 시작 시 잔여 임시 파일을 정리할 때, 기존의 단순 삭제 방식 대신 백그라운드 명령을 통해 삭제하도록 변경했습니다. 이를 통해 파일 잠금(Lock) 문제로 인한 프로그램 실행 지연이나 오류를 원천 차단했습니다.
>     -   **멀티스레드 처리 안정성 강화:** UI 반응성을 유지하면서도 백그라운드 작업(추출, 리빌드)이 동시에 수행될 때 발생할 수 있는 충돌을 방지하기 위해, 내부 엔진의 동기화 처리 로직을 대폭 개선했습니다.
>     -   **아이콘 리뉴얼:** 프로그램의 아이콘이 Google AI Studio의 Gemini 2.5 Flash Image 모델을 사용하여 새롭게 제작되었습니다.
> </details>
>
> <details>
> <summary>v3.2.0 (2025-12-13) - GUI Only</summary>
>
>
> 이번 업데이트는 **리빌드 시스템의 편의성**과 **분석 로직의 안정성**을 대폭 강화하는 데 중점을 두었습니다. **(CLI 버전은 변경 사항 없음)**
>
> -   #### **✨ 신규 기능 및 주요 개선**
>     -   **지능형 자동 매칭 (Smart Auto-Match) 기능 추가:**
>         -   리빌드 매니저의 `Auto-Match` 기능이 단순 이름 비교를 넘어, **두 단계의 지능형 검색**으로 완전히 재설계되었습니다.
>         -   **1단계 (정확히 일치):** 내부 사운드 이름과 파일명이 정확히 일치하는 경우를 우선적으로 매칭합니다. (예: `sound_01` -> `sound_01.wav`)
>         -   **2단계 (스마트 매칭):** 1단계에서 일치하는 파일이 없을 경우, 숫자 접미사를 제외한 기본 이름으로 다시 검색하여 대체 파일을 제안합니다. (예: `sound_01`, `sound_02`에 대해 `sound.wav` 파일 매칭 시도)
>         -   **사용자 확인 단계:** 검색 완료 후, 매칭된 결과를 요약하여 보여주고 사용자가 적용 범위를 최종 선택할 수 있도록 하여 의도치 않은 파일 교체를 방지합니다.
>     -   **사용자 중심의 단일 파일 추출 방식 도입:**
>         -   기존에 폴더를 선택하고 파일이 자동으로 생성되던 방식에서, **'다른 이름으로 저장(SaveFileDialog)' 대화상자**를 사용하도록 변경되었습니다.
>         -   이를 통해 사용자가 추출할 파일의 **이름과 저장 위치를 직접 지정**할 수 있어 훨씬 직관적이고 유연한 작업이 가능해졌습니다.
>
> -   #### **🚀 성능 및 사용자 경험(UX) 개선**
>     -   **FSB 분석 로직 강화:**
>         -   기술적으로 유효한 헤더를 가졌지만 실제 오디오 데이터가 없는 **'유령' FSB 청크(주로 FADPCM 포맷의 패딩 데이터)를 분석 단계에서 자동으로 필터링**합니다.
>         -   이를 통해 UI에 비어있거나 불필요한 항목이 표시되는 것을 방지하여 사용자 혼란을 줄이고 분석 정확도를 높였습니다.
>     -   **리빌드 매니저 진행률 피드백:** `Auto-Match` 기능 사용 시, 파일 검색 및 적용 과정의 진행률을 폼 제목 표시줄에 실시간으로 표시(`Scanning... (X%)`)하여 대용량 작업 시의 응답성을 개선했습니다.
>     -   **도움말 콘텐츠 대대적 개편:** `Auto-Match`의 상세 로직, `Force Loop` 옵션, 단일 추출 방식 변경 등 최신 기능에 대한 설명과 예시를 포함하여 도움말(F1) 문서를 완전히 재작성했습니다.
> </details>
>
> <details>
> <summary>v3.1.0 (2025-12-12) - GUI Only</summary>
>
>
> 이번 업데이트는 기존 리빌드 시스템을 **배치(Batch) 처리**가 가능하도록 전면 개편하고, 장시간 작업 시 사용자 경험(UX)을 개선하는 데 중점을 두었습니다. **(CLI 버전은 변경 사항 없음)**
>
> -   #### **✨ 신규 기능 및 주요 개선**
>     -   **종합 리빌드 관리자 (Rebuild Manager) 도입:**
>         -   기존의 단일 파일 교체 팝업을 대체하는 새로운 관리자 창을 추가했습니다.
>         -   **배치 리빌드 지원:** 이제 데이터 그리드 뷰를 통해 여러 개의 사운드를 한 번에 다른 파일로 교체할 수 있습니다.
>         -   **자동 매칭 기능:** 특정 폴더를 지정하면, 프로그램이 내부 사운드 이름과 일치하는 파일들을 자동으로 찾아 매칭해주는 기능을 추가하여 작업 속도를 크게 향상시켰습니다.
>         -   **실시간 유효성 검사:** 교체할 오디오 파일의 재생 시간을 원본과 실시간으로 비교하여, 너무 길거나([LONG]), 짧거나([SHORT]), 오류가 있을 경우([ERR]) 즉시 상태를 표시합니다.
>         -   **동적 경고 시스템:** 파일 길이에 따른 문제(이벤트 타임라인 오류, 루프 깨짐 등)와 해결책을 경고 패널에 동적으로 표시하여 사용자가 실수를 방지할 수 있도록 돕습니다.
>
> -   #### **🚀 성능 및 사용자 경험(UX) 개선**
>     -   **세분화된 진행률 표시:** 파일 로딩 및 추출 시 단순 백분율(%) 표시를 넘어, **각 파일별 세부 처리 단계를 실시간으로 표시**(`Parsing FSB chunk 3/5` 등)하도록 개선하여 대용량 작업 시 응답성을 크게 높였습니다.
>     -   **임시 파일 자동 정리:** 프로그램 시작 시 이전 세션에서 비정상적으로 종료되어 남은 임시 파일들을 자동으로 정리하여 시스템 안정성을 향상시켰습니다.
>     -   **유연한 아키텍처 지원 (AnyCPU):** 기존 x86 빌드에서 **AnyCPU**로 변경하여 32비트와 64비트 환경을 모두 지원합니다. 프로그램의 실제 동작 모드는 함께 제공되는 FMOD 라이브러리(`fmod.dll` 등)의 아키텍처(x86/x64)에 따라 자동으로 결정됩니다.
>
> -   #### **🛠️ 내부 구조 및 안정성 향상**
>     -   **타이머 로직 단순화:** UI 업데이트와 FMOD 엔진 처리를 위한 타이머를 하나로 통합하여 스레드 간의 복잡한 호출을 줄이고 코드 안정성을 높였습니다.
>     -   **코드 리팩토링:** `AudioAnalyzerForm`, `IndexToolForm` 등 여러 클래스의 내부 코드를 리팩토링하여 가독성과 유지보수성을 개선했습니다.
>     -   **로그 시스템 유연성 향상:** `LogWriter` 클래스가 다양한 형식의 로그를 더 쉽게 기록할 수 있도록 내부 구조를 개선했습니다.
> </details>
>
> <details>
> <summary>v3.0.0 (2025-12-09) - GUI Only</summary>
>
>
> v3.0.0 업데이트는 핵심적인 신규 기능 추가와 함께, 내부 코드 구조를 대대적으로 개선하는 데 중점을 두었습니다. **(CLI 버전은 변경 사항 없음)**
>
> -   #### **✨ 신규 기능**
>     -   **오디오 리빌드 & 리패킹 시스템:**
>         -   `.bank` 또는 `.fsb` 파일 내의 특정 오디오를 사용자가 제공한 다른 오디오 파일(WAV, MP3 등)로 교체하는 기능을 추가했습니다.
>         -   FMOD 공식 명령줄 도구인 `fsbankcl.exe`를 사용하여 원본과 호환되는 FSB 파일을 생성합니다.
>         -   **이진 탐색(Binary Search) 알고리즘**으로 원본 데이터의 크기 제한에 맞는 최적의 압축 품질(Vorbis)을 자동으로 찾아내, 파일 손상을 방지합니다.
>         -   (참고) 용량이 작을 경우 **자동으로 제로 패딩(Zero-Padding)을 적용**하여 원본 파일 구조를 완벽히 유지합니다.
>     -   **실시간 오디오 분석기:**
>         -   재생 중인 사운드를 상세히 분석할 수 있는 도구를 추가했습니다. (Tools 메뉴)
>         -   **시각화 도구:** 파형, 스펙트럼, 스펙트로그램, 벡터스코프, 오실로스코프를 실시간으로 표시합니다.
>         -   **채널 측정:** RMS/Peak 레벨, 클리핑 카운터, DC 오프셋을 포함한 채널별 상세 통계를 제공합니다.
>         -   **라우드니스 분석:** EBU R 128 등 주요 방송 표준에 기반한 Integrated/Short-term/Momentary LUFS 및 True Peak(dBTP)를 측정합니다.
>
> -   #### **🚀 편의성 개선**
>     -   **추출 경로 옵션 추가:** 추출 위치를 '원본 파일과 동일한 경로', '사용자 지정 고정 경로', '매번 묻기' 중에서 선택할 수 있는 옵션을 추가했습니다.
>     -   **오디오 길이 검증 추가:** 리빌드 시, 교체할 오디오의 재생 시간이 원본보다 길 경우 게임 내에서 발생할 수 있는 동작 오류(이벤트 끊김, 루프 깨짐 등)를 사전에 경고하는 기능을 추가했습니다. 용량 초과 시 경고와 함께 **독립 파일(.fsb)로 강제 저장할 수 있는 옵션**을 제공합니다.
>     -   **컨텍스트 메뉴 개선:** 우클릭 시, 선택한 항목의 종류에 따라 '추출', '리빌드', 'GUID 복사' 등 관련된 메뉴만 표시되도록 변경했습니다.
>
> -   #### **🛠️ 내부 구조 개선**
>     -   **비동기 처리(Async/Await) 적용:** 파일 로딩, 추출, 리빌드 등 시간이 오래 걸리는 I/O 작업을 비동기 방식으로 전환하여, 대용량 처리 시에도 UI가 멈추지 않도록 개선했습니다.
>     -   **코드 모듈화:** 관련 UI 로직을 별도 폼(`IndexToolForm` 등)으로 분리하고 `NodeData` 클래스에 다형성을 적용하는 등, 향후 기능 추가 및 유지보수가 용이하도록 코드 구조를 개선했습니다.
>     -   **타이머 로직 변경:** 고정밀 백그라운드 타이머(`System.Threading.Timer`)를 사용하도록 변경하여, FMOD 엔진 업데이트와 UI 갱신 로직을 최적화하고 시스템 부하를 줄였습니다.
>
> -   #### **⚡ 성능 및 안정성 향상**
>     -   **저수준 바이너리 파싱 도입:** FMOD API에만 의존하지 않고 FSB 헤더를 직접 읽어, 일부 압축 포맷에서 더 정확한 오디오 데이터 오프셋과 길이를 가져오도록 수정했습니다.
>     -   **오류 처리 및 로깅 개선:** 예외 발생 시 스택 트레이스를 포함한 상세 오류 로그를 자동으로 생성하고, 추출 및 리빌드 과정의 로그를 더욱 체계적으로 기록하도록 변경했습니다. (작업 중 오류 발생 시 **Verbose 옵션과 관계없이 상세한 에러 로그 파일이 자동으로 생성**됩니다.)
> </details>
>
> <details>
> <summary>v2.1.0 (2025-11-26) - GUI Only</summary>
>
>
> 사용자의 요청과 피드백을 반영하여 **대량의 오디오 파일 관리 효율성을 극대화**하는 기능들이 추가되었습니다. **(CLI 버전은 변경 사항 없음)**
>
> -   #### **🔧 인덱스 도구 (Index Tools)**
>     -   **Sub-Sound Index 지원:** 이제 파일 목록에서 각 오디오의 내부 인덱스 번호를 확인할 수 있습니다.
>     -   **범위 선택:** 수동으로 하나씩 체크할 필요 없이, `100-200`과 같은 범위나 `10, 20` 같은 쉼표 입력을 통해 수백 개의 파일을 한 번에 선택(Check)할 수 있습니다.
>     -   **인덱스 이동:** 특정 번호(Sub-Sound Index)를 입력하면 해당 오디오 파일의 위치로 스크롤이 이동하고 포커스가 맞춰집니다.
>     -   **스마트 입력 감지:** 입력창에 `,` 나 `-` 같은 기호가 포함되면 자동으로 **Select Range** 모드로, 숫자만 입력되면 **Jump to Index** 모드로 전환되어 불필요한 클릭을 줄였습니다.
>
> -   #### **🔎 검색 기능 강화**
>     -   **파일 위치 열기:** 검색 결과 리스트에서 항목을 우클릭하여 `Open File Location`을 선택하면, 트리 뷰 화면으로 전환되며 해당 파일이 위치한 실제 폴더 경로가 펼쳐지고 파일이 강조됩니다.
>     -   **일관된 메뉴 UI:** 검색 결과의 우클릭 메뉴를 메인 트리 뷰와 동일한 구성(추출, 복사 등)으로 개편하여 사용자 경험(UX)을 통일했습니다.
>
> -   #### **🛠 기타 개선 사항**
>     -   **안전성 향상:** 오디오 파일이 없는 빈 컨테이너나 상위 노드에서 잘못된 작업을 시도할 때 안내 메시지를 표시하도록 예외 처리를 강화했습니다.
>     -   **도움말 업데이트:** 새로운 기능(Index Tools, Context Menu)에 대한 설명이 도움말(F1)에 추가되었습니다.
> </details>
>
> <details>
> <summary>v2.0.0 (2025-11-25) - GUI Only</summary>
>
> GUI 버전이 단순한 '추출기'를 넘어, <b>'FMOD 오디오 종합 분석 도구'</b> 로 새롭게 개편되었습니다. <b>(CLI 버전은 변경 사항 없음)</b><BR><BR>
>
> -   #### **🖥️ 인터페이스 및 경험**
>     -   **Structure Explorer 도입**: 기존의 평면적인 리스트 뷰를 제거하고, FMOD Bank의 내부 계층 구조를 완벽하게 시각화하는 트리 뷰 인터페이스를 적용했습니다.
>     -   **통합 메인 윈도우**: 팝업 창으로 뜨던 상세 정보(Details Form)를 메인 윈도우 우측 패널로 통합하여 탐색과 정보 확인이 동시에 가능해졌습니다.
>     -   **아이콘 시스템 적용**: 파일, 폴더, 이벤트, 파라미터, 오디오 등 각 노드 타입에 맞는 아이콘을 적용하여 시인성을 높였습니다.
>     -   **상태 표시줄 개선**: 현재 처리 중인 파일명, 전체 진행률, 경과 시간, 볼륨 상태 등을 실시간으로 표시합니다.
>
> -   #### **🔊 오디오 재생 및 제어**
>     -   **인앱 플레이어**: 추출하지 않고도 FMOD 엔진을 통해 직접 사운드를 미리 들어볼 수 있습니다.
>     -   **재생 제어**: 재생/일시정지/정지 버튼 및 탐색 바(Seek Bar)를 통한 구간 이동을 지원합니다.
>     -   **루프(Loop) 지원**: 원본 파일에 루프 포인트가 있는 경우, `Force Loop` 옵션을 통해 반복 재생 여부를 테스트할 수 있습니다.
>     -   **자동 재생**: `Auto-Play on Select` 옵션 활성화 시, 항목을 클릭하자마자 오디오를 재생합니다.
>
> -   #### **💾 데이터 처리 및 추출**
>     -   **Strings Bank 지원**: `.strings.bank` 파일을 로드하여 난수화된 GUID를 실제 이벤트 이름으로 복원하는 매핑 로직을 추가했습니다. (수동 로드 메뉴 지원)
>     -   **CSV 내보내기**: 파일 목록, 경로, 포맷, 길이, GUID 등 상세 정보를 엑셀 호환 CSV 파일로 저장하는 기능을 추가했습니다.
>     -   **선택 추출 강화**: 체크박스를 통해 원하는 파일만 선별하여 추출하거나, 검색 결과만 따로 추출할 수 있습니다.
>
> -   #### **⚡ 성능 및 최적화**
>     -   **병렬 로딩 시스템**: 폴더 단위 로드 시 `Parallel.ForEach` 멀티스레딩을 적용하여 수천 개의 파일을 분석하는 속도를 획기적으로 단축했습니다.
>     -   **검색 최적화**: 검색어 입력 시 반응 속도를 높여 쾌적한 검색 환경을 제공합니다.
>     -   **메모리 누수 방지**: 프로그램 종료(`OnFormClosing`) 시 FMOD 시스템 리소스를 강제로 해제하고, 임시 리소스를 정리하는 클린업 프로세스를 강화했습니다.
>     -   **FMOD Studio API 통합**: 기존 Core API뿐만 아니라 Studio API를 함께 사용하여 Bank 파일의 이벤트 구조까지 분석할 수 있도록 엔진을 업그레이드했습니다.
>
> -   #### **⌨️ 편의 기능**
>     -   **단축키 추가**: `Ctrl+O`(파일 열기), `Ctrl+Shift+O`(폴더 열기), `Ctrl+E`(선택 추출), `Ctrl+Shift+E`(전체 추출), `Ctrl+Shift+C`(CSV 내보내기), `Ctrl+F`(검색), `F1`(도움말).
>     -   **컨텍스트 메뉴**: 트리 노드 우클릭 시 재생, 정지, 추출, 이름/경로/GUID 복사 메뉴를 제공합니다.
>
> </details>
>
> <details>
> <summary>v1.1.0 (2025-11-18)</summary>
>
> 이번 업데이트는 파일 추출 시 발생할 수 있는 데이터 손실을 방지하고, 추출된 파일의 정리 편의성을 대폭 향상시키는 데 중점을 두었습니다.
>
> -   #### **✨ 신규 기능**
>     -   **FMOD 태그 기반 폴더 자동 생성**: FMOD 사운드 파일 내에 포함된 "language" 태그를 읽어, 'EN', 'JP' 등 언어 코드에 맞는 하위 폴더를 자동으로 생성하고 해당 폴더에 파일을 저장합니다. 다국어 오디오를 포함하는 파일을 보다 체계적으로 관리할 수 있습니다.
> -   #### **🛠️ 개선 및 수정 사항**
>     -   **파일 덮어쓰기 방지 기능 추가**: 하나의 FSB/BANK 파일 내에 동일한 이름을 가진 하위 사운드가 여러 개 있을 경우, 기존에는 파일이 덮어쓰여 데이터가 유실되었습니다. 이제 `_1`, `_2` 와 같은 숫자 접미사를 자동으로 추가하여 모든 사운드가 고유한 파일명으로 안전하게 추출됩니다.
>     -   **추출 로직 리팩토링**: 파일명 생성 및 경로 처리 로직을 리팩토링하여 안정성을 높이고, 새로운 기능(태그 기반 폴더링, 덮어쓰기 방지)을 견고하게 지원하도록 구조를 개선했습니다.
> </details>
>
> <details>
> <summary>v1.0.0 (2025-02-19)</summary>
>
>
> -   #### **기타**
>     -   `FSB/BANK Extractor` 게시
>
> </details>
</details>

<BR>

## 💾 다운로드 <BR>
**⚠️ 저작권 및 라이선스 정책 준수를 위해, 이 리포지토리와 배포 파일에는 FMOD API 관련 소스 코드 및 바이너리 파일이 포함되어 있지 않습니다.** <BR> <BR>
프로그램을 **개발(Dev)** 하거나 **사용(Build / Release)** 하려면, 아래 표를 참고하여 필요한 파일들을 직접 해당 폴더에 복사해야 합니다. <BR>

| Program                                | URL                                                | 필수여부 | 비고                                                                                           |
|----------------------------------------|----------------------------------------------------|----------|------------------------------------------------------------------------------------------------|
| `.NET Framework 4.8`             | [Download](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48)   | 선택     | ◼ (오류 발생시 설치) GUI 사용 |
| `Visual Studio 2022 (v143)`            | [Download](https://visualstudio.microsoft.com/)   | 선택     | ◼ (개발자용) 솔루션(프로젝트) 작업 |
| `FMOD Engine API`             | [Download](https://www.fmod.com/download#fmodengine)   | **필수**     | ◼ (공통) 소스 빌드 및 프로그램 실행 시 FMOD SDK의 `api` 폴더와 `bin` 폴더 파일이 필요합니다. |

<BR>

**[ FMOD 파일 배치 현황표 ]**
- **FMOD API 다운로드 경로:** `C:\Program Files (x86)\FMOD SoundSystem\FMOD Studio API Windows` (기본값)
- **O 표기:** 해당 환경에서 정상 작동하기 위해 사용자가 직접 파일을 복사해 넣어야 함을 의미합니다.
- **아키텍처 선택 (v3.1.0 이상 GUI):** `CS_GUI` v3.1.0부터는 **AnyCPU**로 빌드되어 32비트와 64비트 환경을 모두 지원합니다.
  - 프로그램의 동작 모드는 사용자가 어떤 아키텍처의 FMOD 라이브러리(`.dll`)를 복사하는지에 따라 자동으로 결정됩니다.
  - **아래 표는 x64(64비트) 기준**이며, **32비트로 실행하려면 `api\...\lib\x86` 폴더의 `.dll` 파일을 사용**해야 합니다.

| 파일명 | 원본 경로 (FMOD 설치 폴더 기준) | `CS` | `CS_GUI` | `CS_GUI (Build / Release)` |
|---|---|:---:|:---:|:---:|
| **fmod.cs** | `api\core\inc` | O | O | |
| **fmod_dsp.cs** | `api\core\inc` | O | O | |
| **fmod_errors.cs** | `api\core\inc` | O | O | |
| **fmod_studio.cs** | `api\studio\inc` | | O | |
| **fmod.dll** | `api\core\lib\x64` | O | O | O |
| **fmodL.dll** | `api\core\lib\x64` | O | | |
| **fmodstudio.dll** | `api\studio\lib\x64` | | O | O |
| **fsbankcl.exe** | `bin` | | O | O |
| **libfsbvorbis64.dll** | `bin` | | O | O |
| **opus.dll** | `bin` | | O | O |
| **Qt6Core.dll** | `bin` | | O | O |
| **Qt6Gui.dll** | `bin` | | O | O |
| **Qt6Network.dll** | `bin` | | O | O |
| **Qt6Widgets.dll** | `bin` | | O | O |

<BR>

**[ 1. 개발 환경 폴더 구조 예시 (Project) ]** <BR>
소스 코드를 수정하거나 빌드하기 위해 `FSB_BANK_Extractor_Rebuilder_CS_GUI` 프로젝트 폴더를 구성할 때의 모습입니다.

```text
FSB_BANK_Extractor_Rebuilder_CS_GUI/
│
├─ App.config
├─ packages.config
│
├─ # Project Code Folder
├─ src
│
├─ 02fb9213-26ba-4ab3-83ed-a31c0ca34a49 (Edit).ico
├─ FMOD_LICENSE.TXT
│
├─ # FMOD C# Wrapper Files (복사 필요)
├─ fmod.cs
├─ fmod_dsp.cs
├─ fmod_errors.cs
├─ fmod_studio.cs
│
├─ # FMOD Runtime Binaries (복사 필요)
├─ fmod.dll
├─ fmodstudio.dll
│
├─ # FMOD Bank Tool & Dependencies (복사 필요)
├─ fsbankcl.exe
├─ libfsbvorbis64.dll
├─ opus.dll
├─ Qt6Core.dll
├─ Qt6Gui.dll
├─ Qt6Network.dll
└─ Qt6Widgets.dll
```

<BR>

**[ 2. 실행 환경 폴더 구조 예시 (Build / Release) ]** <BR>
프로그램을 다운로드하여 실제로 사용할 때(ZIP 해제 후)의 폴더 모습입니다.
사용자는 아래 목록에 있는 `dll` 및 `exe` 파일들을 직접 구해서 넣어야 합니다.

```text
(사용자 임의 폴더)/
│
├─ FSB_BANK_Extractor_Rebuilder_CS_GUI.exe
├─ FMOD_LICENSE.TXT
├─ README.txt
├─ Newtonsoft.Json.dll
│
├─ # FMOD Runtime Binaries (FMOD Engine 설치 폴더에서 복사)
├─ fmod.dll
├─ fmodstudio.dll
│
├─ # FMOD Bank Tool & Dependencies (FMOD Engine 설치 폴더에서 복사)
├─ fsbankcl.exe
├─ libfsbvorbis64.dll
├─ opus.dll
├─ Qt6Core.dll
├─ Qt6Gui.dll
├─ Qt6Network.dll
└─ Qt6Widgets.dll
```

<BR>

## 🛠️ 개발 환경

**[ 공통 ]**
1. **OS: Windows 10 Pro 22H2 (x64)** <BR>
2. **IDE: Visual Studio 2022 (v143)** <BR> <BR>

**[ C++ CLI 및 C# CLI 버전 ]**
- **API: FMOD Engine (v2.03.06)** <BR>
- C++ 를 사용한 데스크톱 개발 워크로드 필요 <BR>
- C++ 컴파일러는 ISO C++17 표준으로 설정 <BR>
- .NET 데스크톱 개발 워크로드 필요 <BR>
- Windows SDK 버전 10.0 (최신 설치 버전) <BR> <BR>

**[ C# GUI 버전 ]**
- **API: FMOD Engine (v2.03.11)**
- **필요한 NuGet 패키지:**
  - **Newtonsoft.Json:** 이 프로젝트는 Newtonsoft.Json 패키지를 사용합니다. Visual Studio에서 솔루션을 처음 빌드할 때 **자동으로 설치**됩니다.
  - 빌드 오류 발생 시, **솔루션 탐색기**에서 솔루션 파일을 우클릭한 후 **'NuGet 패키지 복원'** 을 실행하거나, **패키지 관리자 콘솔**에서 `Update-Package -reinstall` 명령을 사용하세요.
- .NET 데스크톱 개발 워크로드 필요
- C# 컴파일러는 .NET Framework 4.8 타겟으로 설정

<BR>

## ⏩ 사용 방법

**[ ===== FSB_BANK_Extractor_CLI (C++ 및 C# CLI 버전) ===== ]**

![캡처_2025_02_19_13_50_51_945](readme-images/캡처_2025_02_19_13_50_51_945.png) <BR> <BR>

**1. 명령 프롬프트 (cmd.exe) 또는 PowerShell** 을 실행합니다. <BR> <BR>

**2. 프로그램이 위치한 디렉토리로 이동**합니다. <BR>  `cd <프로그램_파일_경로>` 명령어 사용 (예: `cd D:\tools\FSB_BANK_Extractor`) <BR> <BR>

**3. 다음 명령어를 입력하여 프로그램 실행**: <BR>

   - **기본 사용법**: `프로그램.exe <audio_file_path>` <BR>
   
   - **옵션과 함께 사용**: `프로그램.exe <audio_file_path> [Options]` <BR>
   
       - **※ `프로그램.exe`는 C++ CLI exe 파일 또는 C# CLI exe 파일을 지칭합니다.** <BR>
           - C++ 버전: `FSB_BANK_Extractor_CPP_CLI.exe` <BR>
           - C# 버전: `FSB_BANK_Extractor_CS_CLI.exe` <BR> <BR>

   - `<audio_file_path>`: **필수**,  처리할 FSB 또는 Bank 파일의 경로를 입력합니다. <BR>
     **FSB 또는 Bank 파일의 경로**를 입력해야 합니다. <BR>
     (예시: `C:\sounds\music.fsb` 또는 `audio.bank`) <BR> <BR>

   - `[Options]`: **선택 사항**, 필요에 따라 다음 옵션을 선택적으로 사용할 수 있습니다. 각 옵션은 `<audio_file_path>` 뒤에 공백으로 구분하여 추가합니다. <BR>
     - `-res`: **WAV 파일을 FSB/Bank 파일과 동일한 폴더에 저장**합니다. (기본 옵션, 옵션 생략 시 `-res` 와 동일하게 동작) <BR>
       **사용 예시**: `프로그램.exe audio.fsb -res` (`-res` 옵션 생략 가능, `프로그램.exe audio.fsb` 와 동일) <BR>

     - `-exe`: **WAV 파일을 프로그램 실행 파일과 동일한 폴더에 저장**합니다. <BR>
       **사용 예시**: `프로그램.exe sounds.fsb -exe` <BR>

     - `-o <output_directory>`: **WAV 파일을 사용자가 지정한 폴더에 저장**합니다. `<output_directory>` 에는 WAV 파일을 저장할 폴더의 경로를 입력해야 합니다. <BR>
       **사용 예시 (절대 경로)**: `프로그램.exe voices.bank -o "C:\output\audio"` <BR>
       **사용 예시 (상대 경로)**: `프로그램.exe effects.fsb -o "output_wav"` <BR>

     - `-v`: **Verbose Logging 기능을 활성화**합니다. <BR>
       **사용 예시**: `프로그램.exe music.bank -v` <BR> <BR>

   - **[ 💡 사용 팁 ]**
     - **기본 옵션**: 옵션을 생략하고 `프로그램.exe <audio_file_path>` 와 같이 실행하면, `-res` 옵션이 적용됩니다. <BR>
     - **출력 폴더 옵션 중 하나만 선택**: `-res`, `-exe`, `-o <output_directory>` 옵션은 **동시에 사용할 수 없습니다**. <BR>
     - **Verbose Logging 옵션과 조합**: `-v` 옵션은 출력 폴더 옵션과 **함께 사용 가능**합니다. <BR>
     - **-h 또는 -help 옵션**: `프로그램.exe -h` 또는 `프로그램.exe -help` 를 입력하면 도움말을 볼 수 있습니다. <BR> <BR> <BR>



**[ ===== FSB_BANK_Extractor_CS_GUI (C# GUI 버전) ===== ]**

<img width="786" height="593" alt="image" src="readme-images/캡처_2025_12_08_23_06_26_859.png" /> <BR> <BR>

**1. `FSB_BANK_Extractor_CS_GUI.exe` 파일을 실행**합니다. <BR> <BR>

**2. GUI 조작**:

   - **파일 및 폴더 불러오기**:
      - 상단 메뉴의 **`File` > `Open File...`** 또는 **`Open Folder...`** 를 클릭하여 파일을 불러옵니다.
      - 또는, 윈도우 탐색기에서 FSB/Bank 파일을 프로그램 화면으로 **드래그 앤 드롭**합니다.
      - **[ 💡 참고 ]** 파일명이 암호화된 GUID로 보인다면 `.strings.bank` 파일을 함께 로드하거나, **`File` > `Load Strings Bank (Manual)...`** 메뉴를 사용하세요. <BR> <BR>

   - **탐색 및 미리듣기**:
      - **Structure Explorer**: 좌측 트리 뷰에서 Bank 내부의 이벤트, 버스, 오디오 등 실제 계층 구조를 확인합니다.
      - **검색 필터**: 상단 **`Search`** 입력창에 텍스트를 입력하면, 일치하는 항목만 리스트 형태로 필터링되어 표시됩니다. 검색 결과에서 항목을 우클릭하여 **`Open File Location`** 을 선택하면 트리 뷰의 원본 위치로 이동할 수 있으며, **즉시 추출 및 리빌드도 수행**할 수 있습니다.
      - **인덱스 도구**: FSB/Bank 노드를 우클릭하여 **`Index Tools...`** 를 실행하면, 특정 인덱스 번호로 점프하거나(`Jump to Index`), 범위(`100-200, 305`)를 지정하여 여러 항목을 한 번에 체크(`Select Indices`)할 수 있습니다.
      - **상세 정보**: 항목을 클릭하면 우측 **Details** 패널에서 포맷, 채널, 루프 구간 등의 정보를 실시간으로 확인할 수 있습니다.
      - **오디오 재생**: 하단 패널의 `Play(▶)`, `Stop(■)` 버튼과 탐색 바, 볼륨 슬라이더, `Force Loop` 체크박스를 사용하여 추출 전 사운드를 확인합니다. `Auto-Play` 체크 시 항목을 선택할 때마다 자동으로 재생됩니다.
      - **데이터 복사**: 트리 뷰 또는 검색 결과에서 항목을 **우클릭**하여 이름(`Copy Name`), 전체 경로(`Copy Path`), 또는 GUID(`Copy GUID`)를 클립보드로 쉽게 복사할 수 있습니다.
      - **트리 뷰 제어**: 아무 곳이나 우클릭하여 **`Expand All`** 또는 **`Collapse All`** 메뉴로 모든 폴더를 한 번에 열거나 닫을 수 있습니다. <BR> <BR>
   
   - **오디오 리빌드 (교체)**:
      - <img width="706" height="513" alt="image" src="readme-images/캡처_2025_12_08_23_07_54_614.png" />
      - **리빌드 매니저 실행**: 교체하고 싶은 오디오 파일, 또는 여러 오디오가 담긴 FSB/Bank 컨테이너를 **우클릭**한 후 **`Rebuild Manager...`** 메뉴를 선택합니다.
      - **파일 교체 및 옵션 지정**:
         - **수동 교체:** 각 항목의 `Edit` 버튼을 눌러 교체할 오디오 파일(WAV, MP3 등)을 개별적으로 선택합니다.
         - **지능형 자동 매칭:** `Batch Tools`의 **`Auto-Match from Folder`** 버튼을 누릅니다. 특정 폴더를 지정하면, 프로그램이 **두 단계(정확히 일치(Exact Matches), 스마트 매칭(Smart Matches))** 에 걸쳐 이름이 일치하는 파일들을 자동으로 찾아 한 번에 교체할 파일을 제안합니다.
         - **압축 포맷**을 선택(Vorbis, FADPCM, PCM)하고 **`START BUILD`** 버튼을 누릅니다.
      - **자동 최적화 (Vorbis 옵션 전용)**: 프로그램이 원본 파일의 데이터 크기에 맞춰 압축 품질을 **자동으로 최적화**하여 파일 구조 손상 없이 안전하게 오디오를 교체하고 새 파일로 저장합니다.
      - **실시간 유효성 검사**: 교체할 파일의 길이가 원본과 다를 경우, 상태 열([LONG], [SHORT])과 상단 경고 패널을 통해 잠재적인 문제를 즉시 알려줍니다. <BR> <BR>

   - **파일 추출**:
      - **일괄 추출**:
        - **추출 경로 설정**: 메인 화면 우측 하단의 콤보박스에서 추출 파일이 저장될 기본 위치를 '원본과 동일한 경로(Same as source file)', '사용자 지정 경로(Custom path)', '매번 묻기(Ask every time)' 중에서 선택합니다.
        - **선택 추출**: **Structure Explorer**(트리 뷰) 또는 **검색 결과 리스트**에서 원하는 항목의 **체크박스**를 선택합니다. 이후 **`File` > `Extract Checked...`** 를 클릭하여 저장할 폴더를 지정합니다. (단축키: `Ctrl + E`)
        - **전체 추출**: **`File` > `Extract All...`** 를 클릭하여 현재 로드된 모든 항목을 한 번에 추출합니다. (단축키: `Ctrl + Shift + E`)
      - **단일 추출**:
        - 추출하고 싶은 특정 오디오 항목을 **우클릭**한 후 **`Extract This Item...`** 메뉴를 선택합니다.
        - **'다른 이름으로 저장'** 대화상자가 나타나면, 원하는 위치와 파일명을 직접 지정하여 저장합니다. <BR> <BR>

   - **분석 도구 및 기타 옵션**:
      - **실시간 오디오 분석기**:
         - <img width="706" height="513" alt="image" src="readme-images/캡처_2025_12_08_23_10_36_871.png" />
         - 상단 메뉴의 **`Tools` > `Audio Analyzer...`** 를 클릭하여 분석 창을 엽니다. 오디오 재생 시 파형, FFT 스펙트럼, **LUFS**, **True Peak(dBTP)** 등 전문적인 데이터를 실시간으로 확인할 수 있습니다.
      - **CSV 내보내기**: **`File` > `Export List to CSV...`** 를 통해 파일 목록을 엑셀 호환 파일로 저장합니다. (단축키: `Ctrl + Shift + C`)
      - **Verbose Logging**: 하단의 **`Verbose Log`** 체크 박스를 활성화하면 추출 또는 리빌드 과정의 상세 로그가 파일로 저장됩니다.
      - **도움말 및 정보**: 메뉴의 **`Help`**(단축키 F1) 또는 **`About`** 을 통해 프로그램의 전체 기능 설명과 버전 정보를 확인할 수 있습니다. <BR>

<BR>

## ⚖️ 라이선스

- **FMOD**
   - 본 프로젝트는 개인적, 비상업적 용도로 제작되었으며, Firelight Technologies Pty Ltd.에서 제공하는 **FMOD 엔진 라이선스 계약**의 적용을 받는 FMOD 엔진을 포함하고 있습니다.
   
   - 본 프로젝트에 대한 **FMOD 엔진 라이선스 계약 전문**은 **FMOD_LICENSE.TXT** 파일에 포함되어 있습니다.
   
   - **본 프로젝트에 적용되는 FMOD 엔진 라이선스의 구체적인 조건 및 조항은 FMOD_LICENSE.TXT 파일을 참조하시기 바랍니다.**
   
   - FMOD 라이선스에 대한 일반적인 정보는 공식 FMOD 웹사이트 ([FMOD Licensing](https://www.fmod.com/licensing)) 및 일반적인 **FMOD 최종 사용자 라이선스 계약 (EULA)** ([FMOD End User License Agreement](https://www.fmod.com/licensing#fmod-end-user-license-agreement)) 에서 확인하실 수 있습니다.
   
   - **본 프로젝트에서 FMOD 엔진 사용과 관련된 주요 사항 (요약 - 자세한 내용은 FMOD_LICENSE.TXT 파일 참조):**
     
      - **라이선스:** **FMOD_LICENSE.TXT** 파일은 본 프로젝트의 FMOD 엔진 라이선스에 대한 최종적인 라이선스 조건을 담고 있습니다.
      - **비상업적 용도:** 본 프로젝트는 개인적, 교육적 또는 취미 목적으로만 사용될 수 있으며, 첨부된 **FMOD_LICENSE.TXT** 파일의 조건에 따라 비상업적 용도로 라이선스가 허여되었습니다. 상업적 사용, 수익 창출 또는 어떠한 형태의 금전적 이익을 위한 용도로는 사용될 수 없습니다.
      - **저작자 표시 (프로그램 배포 시):** 라이선스에서 허용하는 비상업적 목적으로 FMOD 엔진으로 빌드된 프로그램을 배포하는 경우, 일반적인 FMOD EULA 및 **FMOD_LICENSE.TXT** 파일에 명시된 바에 따라 프로그램 내에 "FMOD" 및 "Firelight Technologies Pty Ltd." 저작자 표시를 포함해야 합니다.
      - **재배포 제한:** 본 프로젝트에서 FMOD 엔진 구성 요소의 배포는 **FMOD_LICENSE.TXT** 파일 및 일반적인 FMOD EULA에 명시된 조건을 따릅니다. 일반적으로 비상업적 맥락에서 런타임 라이브러리만 재배포가 허용됩니다. <BR> <BR>

- **본 프로젝트에서 사용 된 아이콘:**

   - **생성 모델:** Gemini 2.5 Flash Image
   - **플랫폼:** Google AI Studio <BR> <BR>

- **프로젝트 코드 라이선스**

   - FMOD Engine 및 아이콘 자체를 제외한 본 프로젝트의 코드는 **GNU General Public License v3.0** 하에 라이선스가 부여됩니다.

<BR>

## 👏 Special Thanks To & References

-   **[FMOD FSB files extractor (through their API)](https://zenhax.com/viewtopic.php@t=1901.html)**
    -   zenhax.com 포럼의 **id-daemon** 님이 제작한 `fsb_aud_extr.exe`는 본 도구의 핵심 아이디어를 제공한 중요한 레퍼런스입니다.
-   **[fsbext by Luigi Auriemma](http://aluigi.altervista.org/) ([GitHub Mirror](https://github.com/gdawg/fsbext))**
    -   본 프로젝트에서 사용된 Legacy FSB 포맷(FSB3/4) 파싱 및 폴백(Fallback) 디코딩 로직은 **Luigi Auriemma** 님의 `fsbext` v0.3.5 소스 코드를 참고하여 C#으로 재구현되었습니다.
-   **[Redelax](https://github.com/Redelax)**
    -   파일명 중복 시 데이터가 덮어쓰여 유실되는 문제점을 제보해주셨습니다. 덕분에 프로그램을 더욱 안정적으로 개선할 수 있었습니다.
-   **[TigerShota](https://github.com/TigerShota)**
    -   Sub-Sound Index 기반의 범위 선택 기능, 인덱스로 바로 이동하는 기능, 검색 결과에서 파일 위치를 여는 기능을 제안해주셨습니다.
-   **[immortalx74](https://github.com/immortalx74)**
    -   대량 파일 처리를 위한 다중 선택 기능의 필요성을 제안해주셨습니다. 해당 피드백을 참고하여 Sub-Sound Index 범위 선택 기능으로 적절히 구현했습니다.
    -   오디오 데이터를 교체하는 리빌드(Rebuild) 기능의 핵심 원리를 제안해주셨습니다. "교체될 사운드는 원본과 크기가 같거나 작아야 하며, 원본 순서(Index)를 유지한 채 바이너리 단위에서 교체해야 한다"는 아이디어를 제공해주셨고, 이 개념은 현재의 안정적인 리빌드 시스템을 구현하는 데 결정적인 기반이 되었습니다.
-   **[ValtteriB77](https://github.com/ValtteriB77)**
    -   수백 개의 파일을 한 번에 교체해야 하는 실제 모딩 사례를 통해, 단일 파일 교체 방식의 비효율성을 지적하며 배치(Batch) 리빌드 기능의 필요성을 제안해주셨습니다. 이 피드백은 현재의 `Rebuild Manager`를 구현하는 데 중요한 동기가 되었습니다.
    -   완성된 `Auto-Match` 기능에 대해 'AC Rally' 모딩 사례를 바탕으로 심층적인 피드백을 제공해주셨습니다. 단순 이름 비교를 넘어, 하나의 파일로 여러 버전의 사운드(`_1`, `_2` 등)를 한 번에 교체하거나, 이름의 일부만 일치시켜 유연하게 파일을 찾는 등 더욱 발전된 매칭 로직의 필요성을 제안해주셨습니다. 이 제안은 향후 `Auto-Match` 기능을 더욱 지능적으로 개선하는 데 중요한 로드맵이 되었습니다.
-   **[BekinTech](https://github.com/BekinTech)**
    -   19,597개의 오디오가 포함된 대용량 FSB 파일에서 발생하는 추출 속도 저하 문제를 구체적인 사례와 함께 제보해 주셨고, 원인 분석에 결정적인 샘플 파일까지 제공해 주셨습니다. 덕분에 WAV 헤더 표준화 로직을 반복 적용하는 과정에서 심각한 속도 저하가 발생하던 구간을 정확히 짚어낼 수 있었고, 해당 처리 흐름을 최적화하여 대용량 파일에서도 안정적인 추출 속도를 확보할 수 있었습니다.

<BR>

---

## 📚 [작성 중] 출처 · 라이선스 · 다운로드 대장 (v3.4.0)

> ⚠️ 위 본문은 수정하지 않았고 이 블록만 추가했습니다. 추후 `👏 Special Thanks To & References` + `⚖️ 라이선스`로 **그대로 옮겨** 정리하면 됩니다.

| 구분 | 출처 | 링크 | 사용한 내용 / 목적 | 반영 방식 | 받은 파일 | 라이선스 | 표기 상태 |
| :---: | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **코드** | fsbext 0.3.8a (Luigi Auriemma) | [원본 zip](http://aluigi.altervista.org/papers/fsbext.zip) · [GitHub 미러](https://github.com/HanabishiRecca/fsbext) · [다른 미러](https://github.com/gdawg/fsbext) | FSB1~4 샘플 헤더 배치, FSB5 테이블·chunk 타입(DSP `0xe`, XMA `0xc`), 암호화 `fsbdec0`/`fsbdec1`, CELT 버전 위치 | **C# 포팅** | `fsbext.zip` → `fsbext.c`, `fsb.h` (재다운로드) | GPL-2.0-or-later | ✅ 6개 파일에 표기 |
| **코드** | vgmstream | [저장소](https://github.com/vgmstream/vgmstream) · [DSP 디코더](https://github.com/vgmstream/vgmstream/blob/master/src/coding/ngc_dsp_decoder.c) · [src/coding](https://github.com/vgmstream/vgmstream/tree/master/src/coding) · [릴리스](https://github.com/vgmstream/vgmstream/releases) | DSP 디코드 수식, DSP 계수 16개/채널·`0x2E` 간격, CELT 프레임(`0x17C30DF3`, 512샘플), VAG 바이트1=플래그·니블 순서 | **C# 재구현** | `vgmstream` clone · Windows 릴리스(동봉 `libcelt-0061/0110.dll` 출처) | ISC | ⚠️ `Utilities.Dsp.cs`·`Utilities.Vag.cs` 표기 없음 → **수정 필요** |
| **코드** | libcelt 0.6.1 / 0.11.0 (Xiph) | [Xiph GitLab](https://gitlab.xiph.org/xiph/celt) · [0.11.0 소스](https://github.com/mumble-voip/celt-0.11.0) · [0.11.0 celt.h](https://github.com/mumble-voip/celt-0.11.0/blob/master/libcelt/celt.h) · [0.6.1 tarball](https://downloads.xiph.org/releases/celt/celt-0.6.1.tar.gz) | 인코더·디코더 API 시그니처, `CELT_SET_BITRATE(6)`/`SET_COMPLEXITY(2)`, `MAX_PACKET` 제약, 0.6.1 `optional_synthesis` 인자 | **P/Invoke 호출** | `celt-0.6.1.tar.gz` (422,769 B) · `celt-0.11.0` clone | BSD 계열 | ⚠️ 라이선스 명칭 미기재 → **갱신 필요** |
| **코드** | TwoLAME (njh/twolame) | [저장소](https://github.com/njh/twolame) · [DLL 프로젝트](https://github.com/njh/twolame/blob/main/win32/libtwolame_dll.vcproj) · [COPYING](https://github.com/njh/twolame/blob/main/COPYING) | MP2 인코더 소스 / `win32/` MSVC DLL 프로젝트 | **소스 clone → x86/x64 DLL 직접 빌드** | `twolame` clone(`6fced852d4d5cfad58cf9dbe3ea619b08e87d398`) → `twolame_x64.dll`(290,304 B) · `twolame_x86.dll`(251,392 B) | LGPL-2.1 | ⚠️ 코드 주석에 LGPL 표기 없음 → **갱신 필요** |
| **코드** | LAME 3.100 (ShiftMediaProject) | [소스](https://github.com/ShiftMediaProject/lame) · [릴리스](https://github.com/ShiftMediaProject/lame/releases) | MP3 인코더 소스 / `SMP` VS 프로젝트 | **소스 clone → VS2019(v142) x86/x64 DLL 직접 빌드** | `lame` clone → `mp3lame.dll` (x86 296,960 B · x64 371,712 B) | LGPL-2.1 | ✅ `mp3\LICENSE.txt` 동봉 |
| **코드** | libvorbis / libogg (Xiph) | [vorbis](https://github.com/xiph/vorbis) · [ogg](https://github.com/xiph/ogg) | Ogg Vorbis 인코더 라이브러리 | **P/Invoke 호출** (FMOD Ex 4.44 패키지의 DLL을 `vorbis\x86|x64`에 배치) | `libvorbis.dll` · `libogg.dll` (x86/x64 각 1쌍) | BSD 계열 | ⚠️ 라이선스 명칭 표기 → **갱신 필요** |
| **코드** | FMOD SDK 2.03.11 | [다운로드](https://www.fmod.com/download#fmodengine) · [FSBank API](https://fmod.com/docs/2.04/api/fsbank-api.html) · [FSBank_Init](https://bobthenameless.github.io/fmod-studio-docs/generated/FSBank_Init.html) · [FSBANK_BUILDFLAGS](https://bobthenameless.github.io/fmod-studio-docs/generated/FSBANK_BUILDFLAGS.html) · [라이선스](https://www.fmod.com/licensing) | `fmod.cs` 래퍼 원본, `fsbankcl` 포맷 목록, FSB4/FSB5 지원 범위 확인 | **API·문서 참고** (정품 SDK) | `fmodstudioapi20311win-installer` | FMOD EULA (`FMOD_LICENSE.TXT`) | ✅ |
| **참고** | FMOD Ex 4.44.64 레거시 툴 | [공개 안내](https://qa.fmod.com/t/fmod-designer-fsbankex-has-been-made-public-fmod-ex-api-access-requests-here-only/23724) · [다운로드](https://www.fmod.com/download#fmodengine) | `fsbankexcl` 포맷 목록, `fsbank.h`(FSB4 API), 인코더 DLL 구성 확인 | 검증·참고 (인코더는 직접 구현/직접 빌드) | `(FSBankEx)_fmodtools44464win.zip` (8,263,382 B) 사용 · `(FMOD Designer)_fmoddesigner44464win-installer.zip` (34,873,418 B) 미사용 | FMOD EULA | — |
| **검증** | FFmpeg | [ffmpeg.org](https://ffmpeg.org/) | VAG·Ogg 기준 WAV 생성, MP2 인코더 보유 확인 | 결과 비교(코드 미반영) | 리포 동봉 `ffmpeg.exe` | GPL/LGPL | — |
| **검증** | vgmstream-cli | [릴리스](https://github.com/vgmstream/vgmstream/releases) | 초기 CELT/기타 출력 교차 검증 | 결과 비교(현재 미사용) | vgmstream Windows 패키지 | ISC | — |
| **참고** | FMOD 포럼 · rewiki · Imagisphere | [FSB4→FSB5](https://qa.fmod.com/t/existing-fsb4-fsb5/22972) · [rewiki](https://rewiki.miraheze.org/wiki/FMOD_Audio_FSB) · [Imagisphere](https://wiki.imagisphere.me/Filetype:FMOD_Soundbank) | FSB4/FSB5 세대 차이, 컨테이너 유지 필요성 | 문서 참고 | — | — | — |
| **참고** | 모딩 가이드 · QuickBMS · FMODSoundBankEditor | [가이드](https://unofficial-modding-guide.com/posts/soundmodding/) · [QuickBMS](https://github.com/LittleBigBug/QuickBMS) · [문서](https://mirror.aluigi.org/quickbms.htm) · [Editor](https://github.com/TheAdmiester/FMODSoundBankEditor) | "같은 포맷·같거나 작은 크기·인덱스 유지" 방법론 | 문서 참고 | (선택) `QuickBMS`, `FMODSoundBankEditor` clone | 각 프로젝트 | — |
| **참고** | TwoLAME SourceForge 배포 | [파일 목록](https://sourceforge.net/projects/twolame/files/) · [0.4.0 tarball](https://sourceforge.net/projects/twolame/files/twolame/0.4.0/twolame-0.4.0.tar.gz/download) | Windows 바이너리 미배포 확인, 0.4.0 `win32/` 구성 확인 | 문서·압축 확인 (빌드 미사용) | `twolame-0.4.0.tar.gz` (890,908 B, 보관 선택) | LGPL-2.1 | — |
| **문서** | README `👏 Special Thanks` | — | fsbext 버전이 **v0.3.5**로 적혀 있으나 실제 기준은 **0.3.8a** | — | — | — | **수정 필요** |
| **문서** | README `💾 다운로드` / `⚖️ 라이선스` | [FMOD 라이선스](https://www.fmod.com/licensing) | "AnyCPU 단일 exe · FMOD 바이너리 미포함" 문구가 현재 구성과 불일치 | — | — | — | **갱신 필요** |
| **저장소** | git 추적 상태 | — | `obj\x64|obj\x86\Release\*` 등 빌드 산출물이 추적 중 | — | — | — | **정리 필요(별도 작업)** |

**배포 시 유의**

- **TwoLAME(LGPL-2.1)**: DLL을 동봉하므로 **라이선스 전문(`COPYING`)과 출처**를 함께 배포해야 합니다(우리 코드의 GPL-3.0과 호환).
- **LAME(LGPL-2.1)**: 소스에서 직접 빌드한 DLL을 `mp3\x86|x64`에 동봉하며 **`mp3\LICENSE.txt`(COPYING)** 를 함께 배포합니다.
- **libvorbis / libogg(BSD 계열)**: 런타임에 직접 호출하며, 라이선스 고지에 **원본 배포처·버전**을 명시해야 합니다.
- **libcelt(BSD 계열)**: 런타임에 직접 호출(별도 프로세스 실행 아님). 라이선스 고지에 **원본 배포처·버전(0.6.1 / 0.11.0)** 을 명시합니다.
- **fsbext(GPL-2.0-or-later)**: 포팅한 파일에 출처와 라이선스를 표기했고, 우리 GPL-3.0과 호환됩니다.
- **vgmstream(ISC)**: 디코드 수식·프레임 규격만 재구현했으며, 위 표의 두 파일에 출처 표기를 추가해야 합니다.

### 🧩 v3.4.0 추가 구현 — Xbox IMA / ATRAC9 / XMA

| 구분 | 내용 | 출처 | 구현 파일 | 검증 |
| :--- | :--- | :--- | :--- | :--- |
| **Xbox IMA** | 1~2채널 Xbox IMA 프레임(0x24바이트/채널, 헤더 샘플 + 63니블) 디코더·인코더. 3채널 이상 또는 `FSOUND_MULTICHANNEL`은 기존 FSB IMA 레이아웃 유지 | vgmstream `src/meta/fsb.c`(XBOX_IMA/FSB_IMA 분기), `src/coding/ima_decoder.c`; Fmod5Sharp `FmodImaAdPcmRebuilder`(교차 확인) | `src/Utilities.XboxIma.cs`, `src/Utilities.LegacyEncoders.cs` | **813/813** 실게임 IMA 샘플 재인코딩 바이트 일치(Witcher 2·Hard Reset·Manhunt 2·3ch 합성), 전체 FSB4 리빌드 12/12 페이로드 동일 |
| **ATRAC9 (FSB5)** | FSB5 코덱 13 열거 + 타입 9 extra flag의 config로 슈퍼프레임 디코딩. 256샘플 인코더 지연 제거 | [LibAtrac9](https://github.com/Thealexbarney/LibAtrac9) (MIT, Alex Barney) `CSharp/LibAtrac9` 이식 | `src/Utilities.At9.cs`, `src/Atrac9/*`, `src/Utilities.Fsb5Table.cs` | `.at9` 실샘플을 VGAudio와 교차 검증: 475,908프레임 **0 diff** |
| **XMA1/XMA2** | 2048바이트 XMA 패킷 스케줄러 + WMA Pro 코어. FSB3=XMA1, FSB4/FSB5=XMA2. 다채널은 2ch 스트림으로 분해 | FFmpeg `libavcodec/wmaprodec.c`(LGPL-2.1+), [xma2-rs](https://github.com/echo000/xma2-rs)(Rust 이식본) | `src/Utilities.Xma.cs`, `src/Utilities.XmaTables.cs` | 합성 FSB4/FSB5 XMA 컨테이너 파싱·무예외 디코드 확인. **실제 XMA 픽스처 없음 → 미확인(3)** |
| **정책** | XMA·ATRAC9는 공개 인코더가 없어 **디코딩 전용**. `CanEncodeLegacyPayload`/`TryEncodeLegacyPayload`가 `"인코더 없음: … 디코딩만 지원"` 사유로 거부 | — | `src/Utilities.LegacyEncoders.cs` | 합성 FSB4 XMA·FSB5 AT9에서 `encode=False` 확인 |

- **FSB5 파서 보강**: 샘플 엔트리를 8바이트 `u64` 기준으로 다시 걷고, 일부 v1 뱅크의 `u64 + u32` 형태를 자동 판별합니다. extra flag 타입은 `(word >> 25) & 0x7F`로 읽어 채널(1)·샘플레이트(2)·AT9 config(9)를 정확히 해석합니다.
- **디코드 경로**: `RequiresInMemoryDecoding`이 `SOUND_TYPE.AT9`/`SOUND_TYPE.XMA`를 항상 인메모리로 보내고, `GetDecodedWavBytes`가 FMOD 앞에서 `TryDecodeAt9ToWav`/`TryDecodeXmaToWav`를 호출합니다. FMOD가 열지 못하는 FSB5 CELT/AT9/XMA 뱅크는 `ParseFsb5CeltFallback`이 인하우스로 열거합니다.
- **FSB5 IMA**: FSB5 코덱 7도 같은 인하우스 열거 경로로 등록해 `Mode=ImaAdpcm`으로 표시하고, 1~2채널은 Xbox IMA, 3채널 이상은 FSB IMA 디코더로 PCM을 만듭니다. Fmod5Sharp의 `xbox_imaad.fsb` / `imaadpcm_short.fsb` / `imaadpcm_long.fsb`에서 디코드·재인코딩 3/3 일치를 확인했습니다.
