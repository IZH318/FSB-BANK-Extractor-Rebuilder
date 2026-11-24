# FSB/BANK Extractor & Rebuilder

<p align="center">
  🌐 <b>문서 언어 선택 (Select Documentation Language):</b><br>
  <a href="README.md"><img src="https://img.shields.io/badge/📖_한국어_README-(현재_문서)-blue?style=for-the-badge" alt="한국어 문서 (현재 문서)"></a>
  <a href="README_EN.md"><img src="https://img.shields.io/badge/🌐_English_README-(Switch_to_English)-lightgrey?style=for-the-badge" alt="Switch to English README"></a>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Windows-10%2B-0078D6.svg?style=flat-square&logo=windows&logoColor=white" alt="OS: Windows 10+">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.8-512BD4.svg?style=flat-square&logo=dotnet&logoColor=white" alt=".NET Framework 4.8">
  <img src="https://img.shields.io/badge/License-GPL%20v3-blue.svg?style=flat-square" alt="License: GPL v3">
  <img src="https://img.shields.io/badge/Powered%20by-FMOD-000000.svg?style=flat-square&logo=fmod&logoColor=white" alt="Powered by FMOD">
</p>

<div align="center">

|                                       CLI 버전 (v1.x)                                       |                                       GUI 버전 (v3.x)                                       |
| :-----------------------------------------------------------------------------------------: | :-----------------------------------------------------------------------------------------: |
| <img width="400" alt="CLI Screenshot" src="readme-images/캡처_2025_02_19_13_50_51_945.png"> | <img width="400" alt="GUI Screenshot" src="readme-images/캡처_2025_12_08_23_06_26_859.png"> |

</div>

FMOD Sound Bank(`.fsb`) 및 Bank(`.bank`) 파일의 오디오 스트림을 분석·탐색하고, `.wav` 파일로 추출하거나 원하는 오디오로 교체해 다시 패키징(**리빌드**)하는 프로그램입니다.

> zenhax.com 포럼의 id-daemon 님이 작성한 `fsb_aud_extr.exe`([FMOD FSB Files Extractor](https://zenhax.com/viewtopic.php@t=1901.html))에서 아이디어를 얻어 C++과 C#으로 재구현하고 확장한 프로젝트입니다.

- **주요 안내**
  - **리빌드 기능 지원**: GUI v3.0.0 이상부터 지원합니다. (CLI 및 GUI v2.x 미지원)
  - **CLI 버전 개발 상태**: C++ 및 C# CLI 버전은 신규 개발이 중단되었습니다. CLI 버전이 필요하면 마지막 릴리즈인 **[v1.1.0](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/releases/tag/v1.1.0)** 을 사용하세요.

- **목차**
  - [🔍 주요 기능 및 개선 사항](#-주요-기능-및-개선-사항)
  - [🎧 코덱별 지원 현황](#-코덱별-지원-현황)
  - [🔄 업데이트 내역](#-업데이트-내역)
  - [💾 다운로드](#-다운로드)
    - [FMOD 파일 준비](#fmod-파일-준비)
  - [🛠️ 개발 환경](#-개발-환경)
  - [⏩ 사용 방법](#-사용-방법)
  - [❓ 문제 해결 (FAQ)](#-문제-해결-faq)
  - [⚖️ 라이선스](#-라이선스)
  - [👏 Special Thanks & References](#-special-thanks--references)

<BR>

## 🔍 주요 기능 및 개선 사항

### 공통 핵심 기능 (CLI & GUI)

- **파일 컨테이너 지원 (`.fsb` / `.bank`)**: `.fsb` 파일을 직접 열거나 `.bank`(RIFF) 내부의 FSB 컨테이너를 자동 탐지합니다.
- **출력 경로 및 파일명 규칙**: 원본 경로 기준 하위 폴더 생성, Sub-Sound 이름 기반 WAV 저장, 특수 기호 치환, UTF-8 경로를 지원합니다. (CLI: `-res`·`-exe`·`-o` / GUI: 저장 위치 3종 선택)
- **상세 로그 및 진행률 표시**: CLI는 콘솔 `[INFO]`·`[WARNING]`·`[ERROR]` 및 서브사운드 진행률을, GUI는 TSV 로그·오류 로그 분리 기록과 진행률 바·처리 용량을 표시합니다.
- **구현 언어 및 FMOD 버전**: C++17과 C#으로 작성했습니다. FMOD Engine은 CLI v2.03.06, GUI v2.1.0까지 v2.03.06, v3.0.0부터 v2.03.11을 사용합니다.

### CLI 버전 기능 (v1.1.0 기준 · 신규 개발 중단)

- **명령줄 일괄 추출**: `-res`, `-exe`, `-o`, `-v`, `-h` 옵션으로 출력 디렉터리를 지정하고 배치 스크립트와 연동합니다.
- **다국어 분류 및 덮어쓰기 방지**: FMOD `language` 태그별 하위 폴더를 생성하며, 중복 파일명은 `_1`, `_2` 순번을 붙여 보호합니다.

### GUI 버전 기능 (v3.4.0 기준)

- **자체 파싱 및 17개 코덱 디코딩 (외부 CLI 불필요)**
  - FSB1~4 헤더와 FSB5 샘플 테이블을 자체 파서로 직접 읽고 열거합니다.
  - 17개 코덱(PCM 8/16/24/32/Float, FSB/Xbox IMA, MP2/MP3+NLayer 폴백, CELT 0.6.1/0.11.0, Ogg Vorbis/Vorbis/FADPCM, VAG, GC-ADPCM, ATRAC9, XMA1/2, Opus)을 외부 도구 없이 메모리에서 직접 디코딩합니다.
  - 재생과 추출이 같은 인메모리 디코드 경로를 사용하며, `vgmstream-cli.exe`는 미지원 예외 상황의 폴백으로만 사용합니다.

- **오디오 리빌드 (Rebuild Manager · FSB5 & 레거시 FSB3~4)**
  - **FSB5 일반**: `fsbankcl.exe`와 연동해 Vorbis, FADPCM, PCM(16-bit)으로 리빌드합니다. Vorbis 선택 시 원본 용량을 넘지 않도록 압축 품질을 자동 조정합니다.
  - **FSB5 CELT**: `fsbankcl.exe` 없이 내장 libcelt로 재인코딩해 원본 샘플 위치에 직접 기록합니다.
  - **레거시 FSB3~4**: 10종 인코더로 원본 컨테이너 구조와 크기를 유지한 채 샘플 페이로드만 교체합니다. 샘플레이트 변환, 모노↔스테레오 변환, 루프 메타데이터 유지를 지원합니다.
  - **다중 입력 및 자동 매칭**: 7종 포맷(`.wav`, `.ogg`, `.mp3`, `.flac`, `.aif`, `.aiff`, `.m4a`)과 파일명 일치(Exact Match) 및 접미사 제외 매칭(Smart Match)을 지원합니다.
  - **사전 검증 및 파일 보호**: 길이 차이를 `[LONG]`, `[SHORT]`, `[ERR]`로 표시하고 인코더 없는 코덱을 차단합니다. `.bank` RIFF/`SND ` 크기 갱신, 임시 파일 검증 교체, 취소 시 외부 프로세스 정리를 수행합니다.

- **암호화 파일 자동 키 탐색 및 일괄 복호화**
  - UI 가상화가 적용된 일괄 복호화 창에서 개별 검색(**Search**), 수동 확인(**Check**), 일괄 검색(**Search All Automatically**)을 지원합니다.
  - 내장 키 DB 없이 4단계(Unity `*.assets` 스캔 → 반복 바이트 역추적 → 컨테이너 탐색 → 폴더 탐색)로 키를 찾고, 앞 64바이트 확인과 헤더 구조 검증으로 유효성을 판별합니다.
  - FSB1~5 및 `.bank`를 스트리밍 복호화하며(512MB 초과 `.bank`도 64KB 청크 처리), 확인된 키는 같은 세션에 우선 재사용하고 스토리지 I/O 오류는 잘못된 키와 구분해 보고합니다.

- **실시간 오디오 분석기 및 미리듣기**
  - 파형, 스펙트럼, 스펙트로그램, 벡터스코프, 오실로스코프를 더블 버퍼링으로 표시하고 채널별 RMS/Peak, 클리핑 횟수, DC 오프셋을 측정합니다.
  - EBU R 128 등 방송 표준 프리셋 기준으로 LUFS와 True Peak(dBTP)를 계산합니다.
  - 추출 없이 재생·일시정지·정지·탐색·볼륨·강제 루프를 제어하며, 빠른 탐색 시 입력 지연을 적용해 재생 오류를 줄입니다.

- **탐색 · 메타데이터 · 내보내기 · 편의 기능**
  - `.strings.bank` 자동·수동 로드로 GUID 이름을 복원하고, 디바운싱 검색 및 **Open File Location**, Index Tools(**Jump to Index**, **Select Indices**)를 제공합니다.
  - 3D Sound, Music Channel, Metadata Tags, Sync Points 속성을 우측 패널에 표시하며, CSV 내보내기, 체크 일괄 추출, 단일 항목 추출을 지원합니다.
  - 드래그 앤 드롭, 단축키, High DPI, Windows 긴 파일 경로를 지원합니다.

- **아키텍처 분리 및 대용량 처리**
  - 64비트(`_x64.exe`)와 32비트(`_x86.exe`)로 분리 빌드하며, 아키텍처별 전용 폴더(`runtime\<lib>\<arch>\`, FMOD는 `runtime\fmod\native\<arch>\`·`runtime\fmod\fsbank\`)를 우선 참조합니다. 로드 전 비트 일치를 검사하고 ARM64 Windows에서는 x64 에뮬레이션을 허용합니다.
  - 파일 핸들 캐싱, 병렬·비동기 처리(CSV 내보내기, 레거시 및 FSB5 CELT 리빌드 포함), 전 단계 작업 취소, GB 단위 스트리밍 입출력을 지원합니다.

<BR>

## 🎧 코덱별 지원 현황

| 코덱 | 재생 | 추출 | 리빌드 | 주요 동작 |
| :--- | :---: | :---: | :---: | :--- |
| **PCM&nbsp;8-bit** | FSB1~5 | FSB1~5 | FSB3~4&nbsp;(유지)<br>FSB5&nbsp;(변환) | 인메모리 직접 WAV 래핑 (`^ 0x80` 부호 변환) · FSB5는 16-bit PCM 등으로 변환 |
| **PCM&nbsp;16-bit** | FSB1~5 | FSB1~5 | FSB3~4&nbsp;(유지)<br>FSB5&nbsp;(선택) | 무압축 직접 WAV 래핑 또는 FMOD API 디코딩 · FSB5는 Vorbis/FADPCM/PCM 선택 |
| **PCM&nbsp;24/32-bit&nbsp;·&nbsp;Float** | FSB5 | FSB5 | FSB5&nbsp;(변환) | FSB5 전용 포맷 · 16-bit PCM/Vorbis/FADPCM 중 하나로 변환 리빌드 |
| **IMA&nbsp;ADPCM&nbsp;(FSB&nbsp;IMA)** | FSB1~5 | FSB1~5 | FSB3~4&nbsp;(유지)<br>FSB5&nbsp;(변환) | 자체 C# 디코더/인코더 · FSB5는 FMOD가 여는 bank만 변환 리빌드 가능 |
| **Xbox&nbsp;IMA** | FSB1~4 | FSB1~4 | FSB3~4&nbsp;(유지) | 자체 C# 디코더/인코더 (1~2ch 전용) · 재인코딩 시 바이트 단위 일치 |
| **MPEG&nbsp;Layer&nbsp;2&nbsp;(MP2)** | FSB1~4 | FSB1~4 | FSB3~4&nbsp;(유지) | FMOD API + `NLayer` 폴백 · 다채널은 4ch 이상 짝수 채널 인코딩 지원 |
| **MPEG&nbsp;Layer&nbsp;3&nbsp;(MP3)** | FSB1~5 | FSB1~5 | FSB3~4&nbsp;(유지)<br>FSB5&nbsp;(변환) | FMOD API + `NLayer` 폴백 · FSB5는 `fsbankcl` 미지원으로 변환 리빌드 |
| **CELT&nbsp;(libcelt&nbsp;0.6.1)** | FSB1~5 | FSB1~5 | FSB3~5&nbsp;(유지) | 자체 파서 + `libcelt` DLL · FSB5는 `fsbankcl` 없이 원본 위치 직접 기록 |
| **CELT&nbsp;(libcelt&nbsp;0.11.0)** | FSB1~5 | FSB1~5 | FSB3~5&nbsp;(유지) | 자체 파서 + `libcelt` DLL · 0.6.1/0.11.0 자동 판별 · 44.1/48kHz 모노·스테레오 유지 |
| **Ogg&nbsp;Vorbis** | FSB3~4 | FSB3~4 | FSB3~4&nbsp;(유지) | FMOD API 인메모리 디코딩 · `OggS` 페이로드 및 크기 유지 |
| **Vorbis&nbsp;(FSB5)** | FSB5 | FSB5 | FSB5&nbsp;(선택) | FMOD API + 자체 샘플 테이블 · `fsbankcl.exe` 연동 및 압축 품질 자동 조정 |
| **FADPCM** | FSB5 | FSB5 | FSB5&nbsp;(선택) | FMOD API (Codec ID 16) + 자체 샘플 테이블 · `fsbankcl.exe`로 선택 빌드 |
| **VAG&nbsp;(PS-ADPCM)** | FSB1~4 | FSB1~4 | FSB3~4&nbsp;(유지) | 자체 C# 디코더/인코더 · 스테레오 인터리브 및 논인터리브(Planar) 모두 지원 |
| **GC-ADPCM** | FSB1~5 | FSB1~5 | FSB3~4&nbsp;(유지)<br>FSB5&nbsp;(불가) | 자체 C# 디코더/인코더 · 계수 정보 보유 샘플만 리빌드 · FSB5 공식 인코더 없음 |
| **ATRAC9&nbsp;(AT9)** | FSB5 | FSB5 | 불가 | 자체 C# 디코더 (`LibAtrac9`) · 256샘플 지연 보정 · 공식 인코더 없음 |
| **XMA&nbsp;(XMA1/XMA2)** | FSB3~5 | FSB3~5 | 불가 | 자체 C# 디코더 (`BASICHEADERS` 제외) · 공식 인코더 없음 |
| **Opus** | FSB5 | FSB5 | 불가 | 자체 파서 + `libopus` DLL (`opus.dll`) · `fsbankcl` 미지원 |

- <details>
  <summary><b>코덱별 검증 파일 및 세부 비고 - 클릭하여 열기</b></summary>

  > **⚠️ 안내**
  > - 게임 추출 파일, 커뮤니티 제공·제보 파일, 직접 만든 합성 테스트 파일로 검증했습니다. (실파일을 구하지 못한 코덱은 합성 파일로 대체 확인)
  > - 리빌드 파일을 실제 게임에 적용해 모두 검증하지는 못했으므로, 환경에 따라 다르게 동작할 수 있습니다.
  > - 문제가 발견되면 파일과 상세 내용을 GitHub Issue에 남겨주세요.

  - **PCM 8-bit**
    - **디코딩**: 테스트 파일 `pcm8.fsb` (서브사운드 1/1) 추출 확인
    - **인코딩**: FSB3~4 테스트 파일 원본 크기 유지 확인 (FSB1~2는 GUI 차단) / FSB5는 16-bit PCM 변환

  - **PCM 16-bit**
    - **디코딩**
      - Inversion: 47개 FSB 파일, PCM16 서브사운드 6,488/6,488 재생·추출 확인
      - Assetto Corsa Rally: 95개 bank 파일 중 오디오 2개 파일, PCM16 서브사운드 115/115 재생·추출 확인
      - `pl_FSB1` (합성 테스트): 서브사운드 2/2 추출 확인
    - **인코딩**
      - Inversion: 47개 FSB 파일, PCM16 서브사운드 6,488/6,488 리빌드 확인
      - Assetto Corsa Rally: 오디오 2개 파일, PCM16 서브사운드 115/115 리빌드 확인
      - FSB3~4 원본 크기 유지 확인 / FSB5 `Target`에서 Vorbis·FADPCM·PCM 중 선택 빌드

  - **PCM 24/32-bit · Float**
    - **디코딩**: FSB5 전용 포맷 구현 완료 (실게임·테스트 파일이 없어 실동작 미검증)
    - **인코딩**: 원본 코덱 유지 불가로 16-bit PCM·Vorbis·FADPCM 중 하나로 변환 리빌드

  - **IMA ADPCM (FSB IMA)**
    - **디코딩**
      - The Witcher 2: 283개 FSB 파일 중 IMA 서브사운드 122/122 추출 확인
      - Manhunt 2: 74개 FSB 파일, IMA 서브사운드 32,675/32,675 재생·추출 확인
    - **인코딩**
      - FSB3~4 (Manhunt 2): 74개 FSB 파일, IMA 서브사운드 32,675/32,675 리빌드 확인
      - FSB5: 변환 리빌드 (FMOD가 열지 못하는 bank 파일에서는 리빌드 불가)

  - **Xbox IMA**
    - **디코딩**: The Witcher 2 `cs306_debate.fsb` (서브사운드 12/12) 추출 확인
    - **인코딩**: 자체 C# 인코더 내장 (동일 오디오 재인코딩 시 바이트 단위 일치 확인)

  - **MPEG Layer 2 (MP2)**
    - **디코딩**
      - `airrider_113`: 5개 FSB 파일, 서브사운드 1,676/1,676 추출 확인
      - FMOD 실패·무출력 및 다채널은 `NLayer` 관리 디코더로 처리
    - **인코딩**
      - Inversion MP2 파일 원본 크기 유지 확인
      - 다채널은 Strike Suit Zero 등 4ch 이상 짝수 채널 지원

  - **MPEG Layer 3 (MP3)**
    - **디코딩**
      - Shantae: Risky's Revenge - Director's Cut: 4개 FSB 파일, MPEG 서브사운드 263/263 추출 확인
      - FMOD 실패·무출력 시 `NLayer` 관리 디코더로 처리
    - **인코딩**
      - FSB3~4 테스트 파일 원본 크기 유지 확인
      - FSB5는 `fsbankcl`이 MPEG를 지원하지 않아 변환 리빌드

  - **CELT (libcelt 0.6.1)**
    - **디코딩**: The Witcher 2: (283개 FSB 파일 중 CELT 포함 278개 FSB 파일, CELT 서브사운드 7,207/7,275) 추출 확인
    - **인코딩**
      - `fsbankcl` 없이 원본 데이터 영역 직접 기록
      - 테스트 파일 `pl_FSB4-CELT-real.fsb` (서브사운드 6/6) FSB4 리빌드 확인

  - **CELT (libcelt 0.11.0)**
    - **디코딩**: 합성 테스트 `_FSB5_CELT_Synthetic` 추출 확인
    - **인코딩**: 0.6.1/0.11.0 자동 판별 / 테스트 파일 44.1/48kHz 모노·스테레오 크기 유지 확인

  - **Ogg Vorbis**
    - **디코딩**: 테스트 파일 `synthetic_fsb3_ogg.fsb` (서브사운드 1/1) 추출 및 `OggS` 매직 확인
    - **인코딩**: FSB3 테스트 파일 크기 및 `OggS` 페이로드 유지 확인

  - **Vorbis (FSB5)**
    - **디코딩**
      - FMOD SDK 공식 샘플 `wave_vorbis.fsb` (서브사운드 1/1) 추출 확인
      - WRC Generations: 91개 bank 파일, 서브사운드 57,632/57,632 재생·추출 확인
      - Assetto Corsa Rally: 95개 bank 파일 중 오디오 25개 파일, Vorbis 서브사운드 44,214/44,214 재생·추출 확인
    - **인코딩**
      - Shantae: Risky's Revenge - Director's Cut `effects.fsb` (서브사운드 8/8) 크기 유지 및 압축 품질 조정 확인
      - WRC Generations: 91개 bank 파일, 서브사운드 57,632/57,632 리빌드 확인
      - Assetto Corsa Rally: 오디오 25개 파일, Vorbis 서브사운드 44,214/44,214 리빌드 확인

  - **FADPCM**
    - **디코딩**: 테스트 파일 `effects_fadpcm.fsb` (서브사운드 8/8), `ui_fadpcm.bank` (서브사운드 150/150) 추출 확인
    - **인코딩**
      - `fsbankcl.exe`로 `Target` 포맷 선택 빌드
      - Shantae: Risky's Revenge - Director's Cut `effects.fsb` (서브사운드 8/8) FADPCM 생성 확인

  - **VAG (PS-ADPCM)**
    - **디코딩**: 자체 C# 디코더 (스테레오 인터리브 및 논인터리브 배치 모두 지원)
    - **인코딩**: 테스트 파일 `pl_FSB3-VAG.fsb` (서브사운드 1/1) 크기 유지 및 마지막 블록 무음 처리 확인

  - **GC-ADPCM**
    - **디코딩**: 오픈소스 참조 파일 `gcadpcm.fsb` (FSB5) 추출 확인
    - **인코딩**
      - 계수 정보가 있는 샘플만 리빌드 가능 (테스트 파일 `pl_FSB4-DSP.fsb` 서브사운드 1/1 크기 유지)
      - FSB5는 공식 인코더가 없어 리빌드 불가

  - **ATRAC9 (AT9)**
    - **디코딩**: 참조 파일 `sample.at9` 추출 확인 (256샘플 인코더 지연 보정)
    - **인코딩**: 공식 인코더가 없어 리빌드 불가 (빌드 전 차단)

  - **XMA (XMA1/XMA2)**
    - **디코딩**
      - FSB3 XMA1 · FSB4/5 XMA2 지원 (레거시 `BASICHEADERS` 콤팩트 헤더 제외)
      - 무음 테스트 파일 `zero.xma`, `synthetic_fsb5_xma.fsb` 확인 (실음원 미보유)
    - **인코딩**: 공식 인코더가 없어 리빌드 불가 (빌드 전 차단)

  - **Opus**
    - **디코딩**: 테스트 파일 `opus_rep1s.fsb`, `opus_rep44k.fsb` 바이트 일치 확인
    - **인코딩**: `fsbankcl`이 지원하지 않아 리빌드 불가 (빌드 전 차단)

  </details>

<BR>

## 🔄 업데이트 내역

### v3.4.0 (2026-11-10) - GUI Only

v3.4.0에서는 외부 CLI 도구 의존성을 없애고 **자체 파싱·디코딩 코덱을 확장**했으며, **레거시 컨테이너 리빌드**와 **암호화 파일 일괄 복호화** 기능을 추가했습니다. (CLI 버전은 변경 사항 없음)

- <details>
  <summary><b>자체 파싱 및 통합 디코드 경로 - 클릭하여 열기</b></summary>

  - **FSB1~4 직접 파싱**
    - 바이너리 헤더를 직접 읽어 PCM8/16, IMA, VAG, GC-ADPCM, CELT, MP2/MP3를 자체 처리합니다. Ogg Vorbis는 `OggS` 페이로드를 인식해 FMOD 메모리 디코드로 분기합니다.
    - 단일 `.fsb` 파일에 이어붙은 여러 FSB 컨테이너(64MiB 이하)를 자식 노드로 열거합니다. `.bank` 내부에 FMOD가 열지 못하는 FSB1/2 청크가 있어도 자체 파서로 열거합니다.
  - **FSB5 파서 개선 및 열거 대상 확대**
    - FSB5 샘플 엔트리를 8바이트 단위로 순회하도록 재작성했습니다. 일부 v1 bank 파일의 8바이트 + 4바이트 구조도 자동 판별합니다.
    - FMOD가 열지 못하는 FSB5 CELT, ATRAC9, IMA, GC-ADPCM, Opus bank 파일을 자체 파서로 직접 열거합니다.
    - FSB5 MPEG은 기록된 길이가 0이거나 실제와 다르면 프레임을 스캔해 길이를 보정합니다. free-format은 64MiB 이하 페이로드에 한해 EOF까지 인메모리 디코딩합니다.
    - 64MiB를 넘고 길이 정보도 없으면 빈 WAV를 만들지 않고 실패 처리합니다. 유효한 샘플 테이블의 0바이트 엔트리는 노드로 유지합니다.
  - **인메모리 디코드 경로 통합**
    - ATRAC9 등 자체 디코딩 코덱은 모두 메모리에서 WAV로 디코딩하므로 재생과 추출 결과가 동일합니다.
    - 스트리밍·CELT·VAG·IMA·DSP 추출 WAV에 원본 루프를 `smpl` 청크로 보존합니다. 8-bit PCM 부호 변환과 PCM16/24/32/Float 직접 WAV 래핑을 지원합니다.
    - 손상·절단된 MPEG/CELT/Opus 패킷은 불완전한 WAV를 저장하지 않고 실패 처리합니다. 스트리밍 중 기록된 길이보다 짧게 읽힌 경우 실제 읽은 바이트 수에 맞춰 WAV 헤더를 재작성합니다.

  </details>

- <details>
  <summary><b>신규 코덱 및 특수 바이너리 자체 구현 상세 - 클릭하여 열기</b></summary>

  - **Xbox IMA (자체 디코더 + 인코더)**
    - 0x24바이트/채널 프레임(헤더 샘플 + 63니블) 구조를 직접 디코딩합니다. 3채널 이상 또는 다채널 플래그는 기존 다채널 FSB IMA 레이아웃으로 자동 분기합니다.
    - Xbox IMA 인코더를 추가해 원본 코덱을 유지한 채 재패키징할 수 있습니다. 동일 오디오 재인코딩 시 원본 니블·스텝 시드를 재사용해 바이트 단위로 일치합니다.
  - **ATRAC9 (FSB5)**
    - LibAtrac9(MIT) C# 소스를 `src\Atrac9\`에 포함하고 잘린 슈퍼프레임 예외 처리를 추가했습니다.
    - FSB5 샘플 부가 데이터(type 9)의 4바이트 ATRAC9 구성 값을 읽어 디코더를 초기화합니다. 인코더 지연 256샘플을 제거해 원본 PCM 시작 위치와 길이를 맞춥니다.
  - **CELT (libcelt 0.6.1 / 0.11.0)**
    - 0x17C30DF3 매직과 프레임당 512샘플 페이로드를 직접 파싱합니다.
    - 레거시 FSB는 컨테이너 비트스트림 버전에 따라, FSB5 CELT는 0.6.1과 0.11.0을 순차 확인해 자동 판별한 뒤 대응하는 libcelt DLL을 호출합니다.
  - **FSB5 GC-ADPCM & Opus**
    - **GC-ADPCM**: 샘플 헤더의 type-7 계수 테이블(채널당 0x2E 블록, 계수 16개)을 파싱해 서브사운드를 구성합니다. 참조 디코더(vgmstream)와 동일한 수식으로 PCM16(WAV)을 최대 8채널까지 직접 디코딩합니다.
    - **Opus**: 2바이트 길이 프리픽스가 붙은 패킷을 libopus DLL로 디코딩합니다. 컨테이너에 기록된 샘플 수와 실제 디코딩 샘플 수의 차이만큼 인코더 지연을 제거합니다.
  - **레거시 VAG / IMA / Ogg / FSB1·2 바이너리**
    - FSB1의 크기 필드 없는 고정 64바이트 엔트리와 FSB2의 샘플 헤더 크기 기반 오프셋 순회를 직접 파싱합니다.
    - VAG는 16바이트 블록 구조로 디코딩하며 스테레오 인터리브·논인터리브(Planar) 배치를 모두 지원합니다.
    - IMA ADPCM은 인터리브 배치 외에 Non-interleaved(Planar) 배치도 디코딩합니다.

  </details>

- <details>
  <summary><b>레거시 FSB 및 FSB5 리빌드 엔진 - 클릭하여 열기</b></summary>

  - **리빌드 아키텍처 및 지원 인코더**
    - 레거시 FSB3~4는 원본 구조와 크기를 유지한 채 대상 샘플의 페이로드만 교체합니다. (백엔드는 FSB1~2도 지원하나 GUI는 안정성을 위해 FSB3~4만 허용)
    - 남는 공간은 `0x00`으로 채워 다른 샘플의 오프셋이 밀리지 않게 합니다.
    - FSB5 CELT는 `fsbankcl.exe`를 거치지 않고 원본 샘플 데이터 위치에 CELT 페이로드를 직접 기록합니다.
    - 지원 인코더: PCM8, PCM16, IMA, Xbox IMA, VAG, GC-ADPCM, MP2, MP3, CELT 0.6.1/0.11.0, Ogg Vorbis
    - 보조 변환: `.bank` 내부 임베디드 FSB(오프셋 ≠ 0), Catmull-Rom 리샘플링, 모노↔스테레오 채널 변환, 논인터리브(NOTINTERLEAVED) 배치를 지원합니다.
  - **컨테이너 및 코덱별 리빌드 정책**
    - FSB5의 AT9, XMA, GC-ADPCM, Opus는 공식 도구 미지원으로 Rebuild Manager 실행 전에 코덱 이름과 사유를 안내하고 차단합니다.
    - 레거시 XMA(FSB3 XMA1 · FSB4 XMA2)는 공개 인코더가 없어 Rebuild Manager 목록은 열리지만, 교체 파일을 지정해 빌드하면 `No encoder: XMA is decode-only.` 오류로 실패하며 원본을 변경하지 않습니다. (내부 처리상 ATRAC9 차단 분기도 포함되어 있으나 레거시 FSB1~4에는 해당 코덱이 없습니다.)
    - FSB5 IMA는 FMOD가 열 수 있는 bank 파일에 한해 변환 리빌드가 가능합니다. 레거시 FSB3~4 CELT와 FSB5 CELT는 자체 인코더 및 직접 기록 경로로 리빌드됩니다.
    - **FSB5 CELT 직접 기록 정책**: 기록된 샘플레이트(32~96kHz)를 그대로 사용해 44.1kHz와 48kHz 모두 리샘플링 없이 처리합니다. 버전 판별이 불확실하면 **0.6.1 강제 / 0.11.0 강제 / 취소** 팝업을 띄우며, 원본 샘플 수에 맞춰 PCM을 패딩/트림하고 샘플 테이블·루프 플래그를 보존합니다. 재인코딩 결과가 원본 영역 크기를 초과하면 즉시 중단합니다.
    - **FSB5 MPEG 변환 리빌드 정책**: `fsbankcl.exe`가 MPEG 인코딩을 지원하지 않아 Vorbis, FADPCM, PCM(16-bit) 중 선택한 포맷으로 변환 리빌드합니다.
  - **리빌드 엔진 안정성 보정**
    - 전역 모드 0x40 MPEG 정렬 컨테이너에서 0번 외 모든 서브사운드의 0x20 패딩 정렬 오프셋을 보정했습니다.
    - 리빌드 결과를 임시 파일에 먼저 기록하고 검증을 통과했을 때만 최종 파일로 교체해 파일 손상을 막습니다.
    - 교체 오디오 채널 수를 WAV `fmt` 청크에서 직접 파싱해 FMOD의 8채널 보고 한계를 우회했습니다.
    - 8바이트 컴팩트 헤더 컨테이너의 헤더 탐색 기준을 파일 오프셋에서 **샘플 인덱스**로 바꿔 페이로드와 샘플 수를 갱신합니다.
    - `OggS` 헤더 감지로 CELT 오인 인코딩을 막고 `libogg64.dll`을 추가했습니다. IMA 인코더의 짝수 니블 누락 버그를 수정해 원본 FMOD 인코더와 비트 단위로 동일하게 출력합니다.
    - `.bank` 내부 FSB 크기 변경에 맞춰 RIFF 헤더 길이와 `SND ` 청크 크기를 자동 갱신합니다. 중복 인덱스 거부, 오프셋 역전 및 4GiB 초과 검사, 취소 시 임시 파일 즉시 정리를 구현했습니다.

  </details>

- <details>
  <summary><b>암호화 파일 복호화 및 자동 키 탐색 - 클릭하여 열기</b></summary>

  - **일괄 복호화 대화상자 및 UI 가상화**
    - 파일을 불러온 뒤 암호화된 컨테이너만 모아 전용 대화상자에 파일 번호, 파일명, 폴더 경로, 키 입력란, **Search**, **Check** 버튼을 한 화면에 배치했습니다.
    - 화면에 보이는 행의 컨트롤만 재사용하는 UI 가상화를 적용해 암호화 파일이 수백 개여도 스크롤 지연이 발생하지 않습니다.
  - **다단계 자동 키 탐색**
    - **1차 탐색 (컨테이너·인접 에셋)**: 동일 폴더 Unity `*.assets`의 `FMODStudioSettings` 마커 주변 키 토큰을 스캔합니다. 암호문 앞 4KB 내 반복 0 바이트 구간 역추적과 컨테이너 내부 문자열(최대 8MiB, 파일명 제외) 후보 수집도 함께 진행합니다.
    - **2차 탐색 (폴더·하위 디렉토리)**: 1차 실패 시 컨테이너 폴더(또는 사용자가 연 게임 루트 폴더)와 하위 디렉토리의 실행·설정·스크립트 파일에서 후보 토큰을 수집합니다. 폴더별 캐시(최대 32개 폴더)를 재사용합니다.
    - **탐색 상한 및 캐시**: 검색 루트 1회당 15초, 60,000후보, 파일당 2MiB, 총 64MiB, 깊이 12 상한으로 탐색합니다. 중단 시 결과가 있으면 부분 캐시(1분), 완료 시 완전 캐시(2분)를 재사용합니다.
    - **공유 키 풀 및 병렬 탐색**: 세션에서 확인된 공유 키 풀(탐색당 최대 16개)을 우선 대조합니다. 앞 64바이트만 먼저 복호화해 거른 뒤 CPU 코어 수(최대 8스레드)에 맞춰 백그라운드에서 병렬 탐색합니다.
    - 키를 찾지 못한 경우 게임 전체 폴더 드래그 앤 드롭 가이드와 제보 링크를 안내합니다.
  - **구조 검증 및 세션 캐싱**
    - `FSB` 매직 넘버뿐만 아니라 버전, 샘플 수, 헤더/데이터 크기, 코덱 ID까지 검증합니다. (FSB1: 64B 엔트리 합계와 dataSize 일치, FSB2~4: 테이블 및 샘플 범위 검사, FSB5: 샘플 테이블 구조)
    - 검증을 통과한 키는 세션 기본값으로 저장해 같은 세션의 다른 파일에도 우선 적용합니다. 키를 찾지 못한 암호화 파일은 메인 목록에 추가하지 않습니다.

  </details>

- <details>
  <summary><b>코드 품질 및 결함 수정 - 클릭하여 열기</b></summary>

  - **크래시 및 비정상 종료 해결**
    - x86 환경 Opus 디코딩 시 발생하던 P/Invoke 호출 규약 불일치로 인한 스택 손상을 수정했습니다.
    - 오디오 분석기가 FFT 파라미터에서 시간 영역 데이터를 잘못 참조해 발생하던 크래시를 수정했습니다.
  - **데이터 손상 방지 및 인코더 보정**
    - 단일 파일 추출 시 출력 파일이 잘리는 결함을 막기 위해 임시 파일에 먼저 기록한 뒤 검증 후 교체하는 방식으로 변경했습니다.
    - VAG 인코더가 마지막 오디오 블록에 END 플래그를 강제로 기록해 28샘플이 무음 처리되던 버그를 수정했습니다.
    - Vorbis 인코딩 시 스트림 마지막 페이지 유실 문제를 바로잡고 4GiB 초과 및 GB 단위 과다 메모리 할당 경로를 차단했습니다.
  - **파싱 정확성 향상**
    - 태그 무시 플래그와 GC-ADPCM 플래그 간 충돌을 수정하고, FSB5 서브사운드 탐색 시의 중복 파싱 로직을 제거했습니다.
    - 빈 FADPCM 패딩 청크 필터링, 레거시 헤더 크기 상한 확장(128바이트 → 4,096바이트), 비ASCII(한글·특수문자) 파일명 및 비밀번호 처리를 개선했습니다.
  - **동시성 및 리소스 누수 방지**
    - 외부 도구 일괄 실행 시 발생하던 파이프 버퍼 데드락을 비동기 스트림 읽기로 해결하고 전체 처리 경로에 작업 취소를 연결했습니다.
    - 오디오 재생 락 순서 역전을 해소하고 컨테이너 캐시 상한·수명을 도입했습니다. 복호화 파이프라인을 1MiB 청크 스트리밍으로 전환해 x86 대용량 복호화 시 OOM을 막았습니다.

  </details>

- <details>
  <summary><b>빌드 아키텍처 및 런타임 배포 환경 - 클릭하여 열기</b></summary>

  - **x86 / x64 네이티브 바이너리 분리 빌드**: 32비트(`..._x86.exe`)와 64비트(`..._x64.exe`) 실행 파일로 분리 빌드하며, 아키텍처별 전용 폴더(`runtime\...\<arch>`)를 우선 참조합니다.
  - **네이티브 라이브러리 폴백 탐색 경로**: 전용 폴더에 DLL이 없으면 라이브러리별 폴백 경로를 탐색합니다.
    - `libcelt`: `runtime\vgmstream\<arch>` 및 실행 폴더 하위 추가 탐색
    - `opus.dll`: `runtime\opus\<arch>` → `runtime\fmod\fsbank\opus.dll` → `runtime\fsbank\opus.dll` → 실행 폴더 순으로 확인
    - `twolame`, `libmp3lame`, `libogg` / `libvorbis`: 각 `runtime\<lib>` 및 실행 폴더 하위만 탐색
    - `vgmstream-cli.exe`: `vgmstream\vgmstream-cli.exe`만 참조
    - FSBank 도구(`fsbankcl.exe`): x86/x64 빌드 모두 `runtime\fmod\fsbank` 경로를 공용 참조

  </details>

<br>

<details>
<summary>📜 이전 업데이트 내역 - 클릭하여 열기</summary>

> <details>
> <summary>v3.3.1 (2025-12-30) - GUI Only</summary>
>
> 이번 업데이트는 **체감 성능**과 **반응 속도**를 개선하는 데 집중했습니다. 내부 엔진에 **캐싱 시스템**을 도입하여 대용량 파일을 다룰 때 발생하던 딜레이를 제거했습니다. **(CLI 버전은 변경 사항 없음)**
>
> - #### **⚡ 성능 최적화**
>   - **파일 액세스 구조 개선 (Caching)**:
>     - 파일을 분석할 때 열어둔 연결 통로(Handle)를 닫지 않고 메모리에 유지하여, 이후 재생이나 추출 요청 시 **파일을 다시 읽는 과정을 생략**합니다.
>     - 덕분에 수천 개의 오디오가 담긴 대용량 `.bank` 파일에서도 버벅임 없이 **즉시 재생**이 가능해졌으며, 불필요한 디스크 읽기 작업을 줄였습니다.
>   - **일괄 추출 방식 개선**:
>     - 파일을 하나 추출할 때마다 컨테이너를 열고 닫던 방식을 버리고, **같은 컨테이너에 속한 파일들을 한 번에 묶어서 처리**하도록 변경했습니다.
>     - 컨테이너를 단 한 번만 연 상태에서 내부 사운드를 연속으로 뽑아내기 때문에 다량의 파일을 추출할 때 속도가 빨라졌습니다.
> - #### **🖱️ 사용자 경험 및 안정성**
>   - **자동 재생 및 엔진 안정성 강화**:
>     - `Auto-Play` 옵션을 켜고 빠르게 클릭할 때 소리가 정상적으로 나오지 않던 문제를 해결했습니다.
>     - **입력 지연(Debounce) 처리**로 불필요한 재생 요청을 거르고, 엔진 내부에는 리소스 정리 시간을 확보하여 연속 재생 시 발생하던 오류를 원천 차단했습니다.
> - #### **🛠️ 코드 품질 강화**
>   - **전면적인 코드 상수화**: 프로그램 전반에 흩어져 있던 메시지나 설정값들을 별도의 내부 클래스로 분리하여 관리 효율성을 높였습니다.
>   - **방어적 코딩 적용**: 주요 기능의 실행 및 종료 단계에서 발생할 수 있는 예외 상황에 대한 처리를 강화하여 프로그램이 더욱 견고해졌습니다.
>
> </details>
>
> <details>
> <summary>v3.3.0 (2025-12-24) - GUI Only</summary>
>
> 이번 업데이트는 **시스템 안정성**과 **대용량 파일 처리 성능**을 극한으로 끌어올리는 데 중점을 두었습니다. 내부 아키텍처를 완전히 재설계하여, 수 기가바이트(GB) 단위의 파일 작업 시에도 메모리 부족 없이 안정적인 동작을 보장합니다. **(CLI 버전은 변경 사항 없음)**
>
> - #### **🏗️ 핵심 아키텍처 개선 (Major Refactoring)**
>   - **서비스 지향 아키텍처 (SOA) 도입**: 기존의 거대한 단일 코드 구조를 FMOD 제어, 파일 로딩, 추출 서비스, 리빌드 서비스 등 역할별로 모듈화하여 코드 안정성과 유지보수성을 획기적으로 개선했습니다.
>   - **스트리밍 I/O 엔진 전면 교체**: 대용량 `.bank` 파일 처리 시 발생하던 메모리 부족(OOM) 문제를 원천 차단하기 위해, 파일을 메모리에 통째로 올리는 방식에서 **스트리밍(Streaming) 방식**으로 읽고 쓰도록 변경했습니다.
>   - **프로세스 수명 주기 관리 강화**: 외부 빌드 도구(`fsbankcl.exe`) 실행 시 프로세스 상태를 엄격하게 추적하며, 작업 중단이나 강제 종료 시 백그라운드에 **좀비 프로세스**가 남지 않도록 강제 정리 로직을 추가했습니다.
> - #### **📊 성능 벤치마크 (v3.2.0 vs v3.3.0)**
>   - 38,736개의 파일을 포함하는 대용량 컨테이너 처리 테스트 결과, **메모리 사용량은 95% 이상 감소**하고 **작업 속도는 2배 가까이 향상**되었습니다. (단, 측정 결과는 테스트 환경 기준이며, 사용자의 PC 사양 및 환경에 따라 달라질 수 있습니다.)
>
>     | 구분            | 항목                  |     v3.2.0      |    v3.3.0     | 개선율 및 분석                |
>     | :-------------- | :-------------------- | :-------------: | :-----------: | :---------------------------- |
>     | **시스템 자원** | **RAM 사용량 (Peak)** |     6.2 GB      |  **278 MB**   | **메모리 사용량 95.5% 감소**  |
>     | **준비 단계**   | 추출 (38,736 파일)    |    46분 58초    | **18분 36초** | **처리 속도 2.52배 향상**     |
>     | **빌드 단계**   | 1회 빌드 평균 시간    |    2분 30초     | **2분 12초**  | 빌드 시간 12.0% 단축          |
>     | **최적화 단계** | 최적화 총 소요 시간   |    20분 03초    | **17분 53초** | 프로세스 효율화로 10.8% 단축  |
>     | **종합**        | **총 소요 시간**      | 1시간 07분 10초 | **37분 10초** | **전체 작업 시간 44.7% 단축** |
>
> - #### **🚀 기능 보완 및 최적화**
>   - **레거시 포맷(FSB3/4) 지원**: 최신 FMOD API에서 제대로 인식하지 못하는 구버전(FSB3, FSB4) 파일에 대해, 바이너리 헤더를 직접 분석하는 **하이브리드 파싱 엔진**을 탑재했습니다. API 로딩 실패 시 자동으로 수동 분석 모드로 전환되어 데이터를 복구하며, 이를 통해 **FSB3/4 파일의 구조 분석뿐만 아니라 정상적인 재생 및 추출까지 지원**합니다.
>   - **상세 정보 패널(Metadata) 강화**: 기존의 기본적인 오디오 속성 외에도 **3D Sound 설정(Min/Max 거리, 원뿔 각도), Music Channel 속성, Metadata Tags, Sync Points** 등 FMOD 내부의 심층적인 메타데이터까지 모두 분석하여 표시하도록 개선했습니다.
>   - **데이터 내보내기 확장**:
>     - **로그 파일 헤더 개편**: 추출 및 리빌드 로그 파일의 상단 헤더에 시스템 정보(OS, CPU 코어 수)와 작업 환경 정보가 자동으로 기록되도록 수정하여 문제 해결(Troubleshooting) 용이성을 높였습니다.
>     - **CSV 데이터 필드 추가**: CSV 내보내기 시, 위에서 언급된 확장 메타데이터(3D 설정, 태그 등)와 **PCM 데이터 길이, 주파수(Hz)** 등의 정보가 추가된 컬럼으로 저장되어 더욱 정밀한 데이터 분석이 가능합니다.
>   - **최적화 탐색 로직 개선**: 이진 탐색(Binary Search) 과정에서 성공적으로 빌드된 파일을 폐기하지 않고 최종 결과물로 재사용하도록 로직을 개선하여 불필요한 재빌드 과정을 생략했습니다.
>   - **메모리 누수 방지 및 최적화**: 리빌드 매니저 창을 반복적으로 열고 닫을 때 메모리가 누적되는 현상을 발견하여, 창을 닫을 때 명시적으로 리소스를 해제하고 가비지 컬렉션(GC)을 유도하도록 수정했습니다.
>   - **실시간 분석기 화면 깜빡임 해결**: 실시간 분석 그래프(파형, 스펙트럼 등)를 그릴 때 발생하던 화면 깜빡임 현상을 제거하기 위해 패널에 **더블 버퍼링(Double Buffering)** 기술을 강제로 활성화했습니다.
>   - **고해상도 디스플레이(High DPI) 지원**: 윈도우 디스플레이 배율 설정에 따라 UI가 흐려지지 않고 선명하게 렌더링되도록 개선했습니다.
>   - **지능형 오디오 추출 방식 적용**: 추출 시 기본적으로 고속 스트리밍 방식을 사용하되, 스트리밍이 불가능한 특수 포맷이 감지되면 자동으로 메모리 기반 디코딩 방식으로 전환하여 속도와 호환성을 모두 확보했습니다.
>   - **비동기 임시 파일 삭제**: 프로그램 시작 시 잔여 임시 파일을 정리할 때, 기존의 단순 삭제 방식 대신 백그라운드 명령을 통해 삭제하도록 변경했습니다. 이를 통해 파일 잠금(Lock) 문제로 인한 프로그램 실행 지연이나 오류를 원천 차단했습니다.
>   - **멀티스레드 처리 안정성 강화**: UI 반응성을 유지하면서도 백그라운드 작업(추출, 리빌드)이 동시에 수행될 때 발생할 수 있는 충돌을 방지하기 위해, 내부 엔진의 동기화 처리 로직을 대폭 개선했습니다.
>   - **아이콘 리뉴얼**: 프로그램의 아이콘이 Google AI Studio의 Gemini 2.5 Flash Image 모델을 사용하여 새롭게 제작되었습니다.
>   </details>
>
> <details>
> <summary>v3.2.0 (2025-12-13) - GUI Only</summary>
>
> 이번 업데이트는 **리빌드 시스템의 편의성**과 **분석 로직의 안정성**을 대폭 강화하는 데 중점을 두었습니다. **(CLI 버전은 변경 사항 없음)**
>
> - #### **✨ 신규 기능 및 주요 개선**
>   - **지능형 자동 매칭 (Smart Auto-Match) 기능 추가**:
>     - 리빌드 매니저의 `Auto-Match` 기능이 단순 이름 비교를 넘어, **두 단계의 지능형 검색**으로 완전히 재설계되었습니다.
>     - **1단계 (정확히 일치)**: 내부 사운드 이름과 파일명이 정확히 일치하는 경우를 우선적으로 매칭합니다. (예: `sound_01` -> `sound_01.wav`)
>     - **2단계 (스마트 매칭)**: 1단계에서 일치하는 파일이 없을 경우, 숫자 접미사를 제외한 기본 이름으로 다시 검색하여 대체 파일을 제안합니다. (예: `sound_01`, `sound_02`에 대해 `sound.wav` 파일 매칭 시도)
>     - **사용자 확인 단계**: 검색 완료 후, 매칭된 결과를 요약하여 보여주고 사용자가 적용 범위를 최종 선택할 수 있도록 하여 의도치 않은 파일 교체를 방지합니다.
>   - **사용자 중심의 단일 파일 추출 방식 도입**:
>     - 기존에 폴더를 선택하고 파일이 자동으로 생성되던 방식에서, **'다른 이름으로 저장(SaveFileDialog)' 대화상자**를 사용하도록 변경되었습니다.
>     - 이를 통해 사용자가 추출할 파일의 **이름과 저장 위치를 직접 지정**할 수 있어 훨씬 직관적이고 유연한 작업이 가능해졌습니다.
> - #### **🚀 성능 및 사용자 경험(UX) 개선**
>   - **FSB 분석 로직 강화**:
>     - 기술적으로 유효한 헤더를 가졌지만 실제 오디오 데이터가 없는 **'유령' FSB 청크(주로 FADPCM 포맷의 패딩 데이터)를 분석 단계에서 자동으로 필터링**합니다.
>     - 이를 통해 UI에 비어있거나 불필요한 항목이 표시되는 것을 방지하여 사용자 혼란을 줄이고 분석 정확도를 높였습니다.
>   - **리빌드 매니저 진행률 피드백**: `Auto-Match` 기능 사용 시, 파일 검색 및 적용 과정의 진행률을 폼 제목 표시줄에 실시간으로 표시(`Scanning... (X%)`)하여 대용량 작업 시의 응답성을 개선했습니다.
>   - **도움말 콘텐츠 대대적 개편**: `Auto-Match`의 상세 로직, `Force Loop` 옵션, 단일 추출 방식 변경 등 최신 기능에 대한 설명과 예시를 포함하여 도움말(F1) 문서를 완전히 재작성했습니다.
>   </details>
>
> <details>
> <summary>v3.1.0 (2025-12-12) - GUI Only</summary>
>
> 이번 업데이트는 기존 리빌드 시스템을 **배치(Batch) 처리**가 가능하도록 전면 개편하고, 장시간 작업 시 사용자 경험(UX)을 개선하는 데 중점을 두었습니다. **(CLI 버전은 변경 사항 없음)**
>
> - #### **✨ 신규 기능 및 주요 개선**
>   - **종합 리빌드 관리자 (Rebuild Manager) 도입**:
>     - 기존의 단일 파일 교체 팝업을 대체하는 새로운 관리자 창을 추가했습니다.
>     - **배치 리빌드 지원**: 이제 데이터 그리드 뷰를 통해 여러 개의 사운드를 한 번에 다른 파일로 교체할 수 있습니다.
>     - **자동 매칭 기능**: 특정 폴더를 지정하면, 프로그램이 내부 사운드 이름과 일치하는 파일들을 자동으로 찾아 매칭해주는 기능을 추가하여 작업 속도를 크게 향상시켰습니다.
>     - **실시간 유효성 검사**: 교체할 오디오 파일의 재생 시간을 원본과 실시간으로 비교하여, 너무 길거나([LONG]), 짧거나([SHORT]), 오류가 있을 경우([ERR]) 즉시 상태를 표시합니다.
>     - **동적 경고 시스템**: 파일 길이에 따른 문제(이벤트 타임라인 오류, 루프 깨짐 등)와 해결책을 경고 패널에 동적으로 표시하여 사용자가 실수를 방지할 수 있도록 돕습니다.
> - #### **🚀 성능 및 사용자 경험(UX) 개선**
>   - **세분화된 진행률 표시**: 파일 로딩 및 추출 시 단순 백분율(%) 표시를 넘어, **각 파일별 세부 처리 단계를 실시간으로 표시**(`Parsing FSB chunk 3/5` 등)하도록 개선하여 대용량 작업 시 응답성을 크게 높였습니다.
>   - **임시 파일 자동 정리**: 프로그램 시작 시 이전 세션에서 비정상적으로 종료되어 남은 임시 파일들을 자동으로 정리하여 시스템 안정성을 향상시켰습니다.
>   - **유연한 아키텍처 지원 (AnyCPU)**: 기존 x86 빌드에서 **AnyCPU**로 변경하여 32비트와 64비트 환경을 모두 지원합니다. 프로그램의 실제 동작 모드는 함께 제공되는 FMOD 라이브러리(`fmod.dll` 등)의 아키텍처(x86/x64)에 따라 자동으로 결정됩니다.
> - #### **🛠️ 내부 구조 및 안정성 향상**
>   - **타이머 로직 단순화**: UI 업데이트와 FMOD 엔진 처리를 위한 타이머를 하나로 통합하여 스레드 간의 복잡한 호출을 줄이고 코드 안정성을 높였습니다.
>   - **코드 리팩토링**: `AudioAnalyzerForm`, `IndexToolForm` 등 여러 클래스의 내부 코드를 리팩토링하여 가독성과 유지보수성을 개선했습니다.
>   - **로그 시스템 유연성 향상**: `LogWriter` 클래스가 다양한 형식의 로그를 더 쉽게 기록할 수 있도록 내부 구조를 개선했습니다.
>   </details>
>
> <details>
> <summary>v3.0.0 (2025-12-09) - GUI Only</summary>
>
> v3.0.0 업데이트는 핵심적인 신규 기능 추가와 함께, 내부 코드 구조를 대대적으로 개선하는 데 중점을 두었습니다. **(CLI 버전은 변경 사항 없음)**
>
> - #### **✨ 신규 기능**
>   - **오디오 리빌드 & 리패킹 시스템**:
>     - `.bank` 또는 `.fsb` 파일 내의 특정 오디오를 사용자가 제공한 다른 오디오 파일(WAV, MP3 등)로 교체하는 기능을 추가했습니다.
>     - FMOD 공식 명령줄 도구인 `fsbankcl.exe`를 사용하여 원본과 호환되는 FSB 파일을 생성합니다.
>     - **이진 탐색(Binary Search) 알고리즘**으로 원본 데이터의 크기 제한에 맞는 최적의 압축 품질(Vorbis)을 자동으로 찾아내, 파일 손상을 방지합니다.
>     - (참고) 용량이 작을 경우 **자동으로 제로 패딩(Zero-Padding)을 적용**하여 원본 파일 구조를 완벽히 유지합니다.
>   - **실시간 오디오 분석기**:
>     - 재생 중인 사운드를 상세히 분석할 수 있는 도구를 추가했습니다. (Tools 메뉴)
>     - **시각화 도구**: 파형, 스펙트럼, 스펙트로그램, 벡터스코프, 오실로스코프를 실시간으로 표시합니다.
>     - **채널 측정**: RMS/Peak 레벨, 클리핑 카운터, DC 오프셋을 포함한 채널별 상세 통계를 제공합니다.
>     - **라우드니스 분석**: EBU R 128 등 주요 방송 표준에 기반한 Integrated/Short-term/Momentary LUFS 및 True Peak(dBTP)를 측정합니다.
> - #### **🚀 편의성 개선**
>   - **추출 경로 옵션 추가**: 추출 위치를 '원본 파일과 동일한 경로', '사용자 지정 고정 경로', '매번 묻기' 중에서 선택할 수 있는 옵션을 추가했습니다.
>   - **오디오 길이 검증 추가**: 리빌드 시, 교체할 오디오의 재생 시간이 원본보다 길 경우 게임 내에서 발생할 수 있는 동작 오류(이벤트 끊김, 루프 깨짐 등)를 사전에 경고하는 기능을 추가했습니다. 용량 초과 시 경고와 함께 **독립 파일(.fsb)로 강제 저장할 수 있는 옵션**을 제공합니다.
>   - **컨텍스트 메뉴 개선**: 우클릭 시, 선택한 항목의 종류에 따라 '추출', '리빌드', 'GUID 복사' 등 관련된 메뉴만 표시되도록 변경했습니다.
> - #### **🛠️ 내부 구조 개선**
>   - **비동기 처리(Async/Await) 적용**: 파일 로딩, 추출, 리빌드 등 시간이 오래 걸리는 I/O 작업을 비동기 방식으로 전환하여, 대용량 처리 시에도 UI가 멈추지 않도록 개선했습니다.
>   - **코드 모듈화**: 관련 UI 로직을 별도 폼(`IndexToolForm` 등)으로 분리하고 `NodeData` 클래스에 다형성을 적용하는 등, 향후 기능 추가 및 유지보수가 용이하도록 코드 구조를 개선했습니다.
>   - **타이머 로직 변경**: 고정밀 백그라운드 타이머(`System.Threading.Timer`)를 사용하도록 변경하여, FMOD 엔진 업데이트와 UI 갱신 로직을 최적화하고 시스템 부하를 줄였습니다.
> - #### **⚡ 성능 및 안정성 향상**
>   - **저수준 바이너리 파싱 도입**: FMOD API에만 의존하지 않고 FSB 헤더를 직접 읽어, 일부 압축 포맷에서 더 정확한 오디오 데이터 오프셋과 길이를 가져오도록 수정했습니다.
>   - **오류 처리 및 로깅 개선**: 예외 발생 시 스택 트레이스를 포함한 상세 오류 로그를 자동으로 생성하고, 추출 및 리빌드 과정의 로그를 더욱 체계적으로 기록하도록 변경했습니다. (작업 중 오류 발생 시 **Verbose 옵션과 관계없이 상세한 에러 로그 파일이 자동으로 생성**됩니다.)
>   </details>
>
> <details>
> <summary>v2.1.0 (2025-11-26) - GUI Only</summary>
>
> 사용자의 요청과 피드백을 반영하여 **대량의 오디오 파일 관리 효율성을 극대화**하는 기능들이 추가되었습니다. **(CLI 버전은 변경 사항 없음)**
>
> - #### **🔧 인덱스 도구 (Index Tools)**
>   - **Sub-Sound Index 지원**: 이제 파일 목록에서 각 오디오의 내부 인덱스 번호를 확인할 수 있습니다.
>   - **범위 선택**: 수동으로 하나씩 체크할 필요 없이, `100-200`과 같은 범위나 `10, 20` 같은 쉼표 입력을 통해 수백 개의 파일을 한 번에 선택(Check)할 수 있습니다.
>   - **인덱스 이동**: 특정 번호(Sub-Sound Index)를 입력하면 해당 오디오 파일의 위치로 스크롤이 이동하고 포커스가 맞춰집니다.
>   - **스마트 입력 감지**: 입력창에 `,` 나 `-` 같은 기호가 포함되면 자동으로 **Select Range** 모드로, 숫자만 입력되면 **Jump to Index** 모드로 전환되어 불필요한 클릭을 줄였습니다.
> - #### **🔎 검색 기능 강화**
>   - **파일 위치 열기**: 검색 결과 리스트에서 항목을 우클릭하여 `Open File Location`을 선택하면, 트리 뷰 화면으로 전환되며 해당 파일이 위치한 실제 폴더 경로가 펼쳐지고 파일이 강조됩니다.
>   - **일관된 메뉴 UI**: 검색 결과의 우클릭 메뉴를 메인 트리 뷰와 동일한 구성(추출, 복사 등)으로 개편하여 사용자 경험(UX)을 통일했습니다.
> - #### **🛠 기타 개선 사항**
>   - **안전성 향상**: 오디오 파일이 없는 빈 컨테이너나 상위 노드에서 잘못된 작업을 시도할 때 안내 메시지를 표시하도록 예외 처리를 강화했습니다.
>   - **도움말 업데이트**: 새로운 기능(Index Tools, Context Menu)에 대한 설명이 도움말(F1)에 추가되었습니다.
>   </details>
>
> <details>
> <summary>v2.0.0 (2025-11-25) - GUI Only</summary>
>
> GUI 버전이 단순한 '추출기'를 넘어, <b>'FMOD 오디오 종합 분석 도구'</b> 로 새롭게 개편되었습니다. <b>(CLI 버전은 변경 사항 없음)</b><BR><BR>
>
> - #### **🖥️ 인터페이스 및 경험**
>   - **Structure Explorer 도입**: 기존의 평면적인 리스트 뷰를 제거하고, FMOD Bank의 내부 계층 구조를 완벽하게 시각화하는 트리 뷰 인터페이스를 적용했습니다.
>   - **통합 메인 윈도우**: 팝업 창으로 뜨던 상세 정보(Details Form)를 메인 윈도우 우측 패널로 통합하여 탐색과 정보 확인이 동시에 가능해졌습니다.
>   - **아이콘 시스템 적용**: 파일, 폴더, 이벤트, 파라미터, 오디오 등 각 노드 타입에 맞는 아이콘을 적용하여 시인성을 높였습니다.
>   - **상태 표시줄 개선**: 현재 처리 중인 파일명, 전체 진행률, 경과 시간, 볼륨 상태 등을 실시간으로 표시합니다.
> - #### **🔊 오디오 재생 및 제어**
>   - **인앱 플레이어**: 추출하지 않고도 FMOD 엔진을 통해 직접 사운드를 미리 들어볼 수 있습니다.
>   - **재생 제어**: 재생/일시정지/정지 버튼 및 탐색 바(Seek Bar)를 통한 구간 이동을 지원합니다.
>   - **루프(Loop) 지원**: 원본 파일에 루프 포인트가 있는 경우, `Force Loop` 옵션을 통해 반복 재생 여부를 테스트할 수 있습니다.
>   - **자동 재생**: `Auto-Play on Select` 옵션 활성화 시, 항목을 클릭하자마자 오디오를 재생합니다.
> - #### **💾 데이터 처리 및 추출**
>   - **Strings Bank 지원**: `.strings.bank` 파일을 로드하여 난수화된 GUID를 실제 이벤트 이름으로 복원하는 매핑 로직을 추가했습니다. (수동 로드 메뉴 지원)
>   - **CSV 내보내기**: 파일 목록, 경로, 포맷, 길이, GUID 등 상세 정보를 엑셀 호환 CSV 파일로 저장하는 기능을 추가했습니다.
>   - **선택 추출 강화**: 체크박스를 통해 원하는 파일만 선별하여 추출하거나, 검색 결과만 따로 추출할 수 있습니다.
> - #### **⚡ 성능 및 최적화**
>   - **병렬 로딩 시스템**: 폴더 단위 로드 시 `Parallel.ForEach` 멀티스레딩을 적용하여 수천 개의 파일을 분석하는 속도를 획기적으로 단축했습니다.
>   - **검색 최적화**: 검색어 입력 시 반응 속도를 높여 쾌적한 검색 환경을 제공합니다.
>   - **메모리 누수 방지**: 프로그램 종료(`OnFormClosing`) 시 FMOD 시스템 리소스를 강제로 해제하고, 임시 리소스를 정리하는 클린업 프로세스를 강화했습니다.
>   - **FMOD Studio API 통합**: 기존 Core API뿐만 아니라 Studio API를 함께 사용하여 Bank 파일의 이벤트 구조까지 분석할 수 있도록 엔진을 업그레이드했습니다.
> - #### **⌨️ 편의 기능**
>   - **단축키 추가**: `Ctrl+O`(파일 열기), `Ctrl+Shift+O`(폴더 열기), `Ctrl+E`(선택 추출), `Ctrl+Shift+E`(전체 추출), `Ctrl+Shift+C`(CSV 내보내기), `Ctrl+F`(검색), `F1`(도움말).
>   - **컨텍스트 메뉴**: 트리 노드 우클릭 시 재생, 정지, 추출, 이름/경로/GUID 복사 메뉴를 제공합니다.
>
> </details>
>
> <details>
> <summary>v1.1.0 (2025-11-18)</summary>
>
> 이번 업데이트는 파일 추출 시 발생할 수 있는 데이터 손실을 방지하고, 추출된 파일의 정리 편의성을 대폭 향상시키는 데 중점을 두었습니다.
>
> - #### **✨ 신규 기능**
>   - **FMOD 태그 기반 폴더 자동 생성**: FMOD 사운드 파일 내에 포함된 "language" 태그를 읽어, 'EN', 'JP' 등 언어 코드에 맞는 하위 폴더를 자동으로 생성하고 해당 폴더에 파일을 저장합니다. 다국어 오디오를 포함하는 파일을 보다 체계적으로 관리할 수 있습니다.
> - #### **🛠️ 개선 및 수정 사항**
>   - **파일 덮어쓰기 방지 기능 추가**: 하나의 FSB/BANK 파일 내에 동일한 이름을 가진 하위 사운드가 여러 개 있을 경우, 기존에는 파일이 덮어쓰여 데이터가 유실되었습니다. 이제 `_1`, `_2` 와 같은 숫자 접미사를 자동으로 추가하여 모든 사운드가 고유한 파일명으로 안전하게 추출됩니다.
>   - **추출 로직 리팩토링**: 파일명 생성 및 경로 처리 로직을 리팩토링하여 안정성을 높이고, 새로운 기능(태그 기반 폴더링, 덮어쓰기 방지)을 견고하게 지원하도록 구조를 개선했습니다.
>   </details>
>
> <details>
> <summary>v1.0.0 (2025-02-19)</summary>
>
> - #### **기타**
>   - `FSB/BANK Extractor` 게시
>
> </details>

</details>

<BR>

## 💾 다운로드

> **⚠️ 안내**: 라이선스 정책상 GitHub 배포 아카이브에는 FMOD API 소스와 바이너리가 포함되지 않습니다. 실행 파일 다운로드 후 아래 [FMOD 파일 준비](#fmod-파일-준비)에 따라 필요한 FMOD 파일을 복사하세요.

| Program | URL | 필수&nbsp;여부 | 비고 |
| :--- | :--- | :---: | :--- |
| **FSB/BANK Extractor & Rebuilder** | [GitHub&nbsp;Releases](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/releases) | **필수** | 최신 GUI 릴리즈 다운로드 (CLI 마지막 릴리즈: [v1.1.0](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/releases/tag/v1.1.0)) |
| .NET Framework 4.8 | [Download](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48) | 필수 | C# CLI·GUI 실행에 필요 (Windows 10/11에는 대부분 기본 포함) |
| FMOD Engine API | [Download](https://www.fmod.com/download#fmodengine) | **필수** | FMOD 계정 필요 · FMOD Engine 카테고리에서 선택 (버전 기준은 아래 참고) |
| Visual Studio 2022 (v143) | [Download](https://visualstudio.microsoft.com/) | 선택 | 솔루션 소스 빌드 시 필요 (개발자용) |

- **CLI 지원 범위**: C++/C# CLI는 v1.1.0을 마지막으로 개발이 중단되었습니다. v2.0.0 이후로는 GUI만 배포·유지보수합니다.

### FMOD 파일 준비

- **FMOD Engine 설치 안내**
  - FMOD 공식 다운로드 페이지([fmod.com/download](https://www.fmod.com/download#fmodengine))에서 로그인 후 **FMOD Engine** 카테고리에서 사용 버전에 맞는 설치 파일을 받습니다.
    - **GUI v3.0.0 이상 (최신)**: v2.03.11
    - **GUI ~v2.1.0 / CLI (v1.1.0)**: v2.03.06
  - 기본 설치 경로
    - 32비트 Windows: `C:\Program Files\FMOD SoundSystem\FMOD Studio API Windows`
    - 64비트 Windows: `C:\Program Files (x86)\FMOD SoundSystem\FMOD Studio API Windows`
- **배치 시 주의사항**
  - 실행 파일과 FMOD DLL의 아키텍처(x86/x64)를 반드시 일치시켜야 합니다.
  - CLI는 FMOD SDK의 `api` 폴더를 사용하고, CS_GUI는 `api`와 `bin` 폴더를 함께 사용합니다.
- **실행 환경 폴더 구조 (일반 사용자 / Release 기준)**

  - <details>
    <summary><b>CPP (C++ CLI) - 클릭하여 열기</b></summary>

    - Win32(x86) 구성에서 FMOD Core API를 링크하므로 `api\core\lib\x86\fmod.dll`을 실행 파일과 같은 폴더에 복사합니다. (직접 x64로 빌드한 경우 `api\core\lib\x64\fmod.dll` 사용)
    - `fmodL.dll`은 기본 실행에는 필요 없으며, 사용 중 오류가 발생할 때만 같은 아키텍처 파일을 추가합니다.
    - `fmodstudio.dll`은 C++ CLI에서 사용하지 않습니다.

    ```text
    (사용자 임의 폴더)/
    ├─ FSB_BANK_Extractor_CPP.exe
    ├─ fmod.dll    <-- (FMOD `api\core\lib\x86\fmod.dll` 복사)
    └─ fmodL.dll   <-- (FMOD `api\core\lib\x86\fmodL.dll`; 사용 중 오류 발생 시 추가)
    ```

    </details>

  - <details>
    <summary><b>CS (C# CLI) - 클릭하여 열기</b></summary>

    - Release(AnyCPU) 기준 64비트 프로세스로 실행되면 `api\core\lib\x64\fmod.dll`을 복사합니다. 32비트 프로세스나 Debug(x86) 구성에서는 `api\core\lib\x86\fmod.dll`을 실행 파일과 같은 폴더에 복사합니다.
    - `fmodL.dll`은 사용 중 오류가 발생할 때만 같은 아키텍처 파일을 추가합니다.
    - `fmodstudio.dll`은 C# CLI에서 사용하지 않습니다. (아래 예시는 64비트 프로세스 기준)

    ```text
    (사용자 임의 폴더)/
    ├─ FSB_BANK_Extractor_CS.exe
    ├─ FSB_BANK_Extractor_CS.exe.config
    ├─ fmod.dll    <-- (FMOD `api\core\lib\x64\fmod.dll`; 32비트 프로세스는 x86)
    └─ fmodL.dll   <-- (FMOD `api\core\lib\x64\fmodL.dll`; 사용 중 오류 발생 시 추가)
    ```

    </details>

  - <details>
    <summary><b>CS_GUI (C# GUI) - 클릭하여 열기</b></summary>

    - x64 실행 파일(`_x64.exe`)은 `runtime\fmod\native\x64`의 DLL을, x86 실행 파일(`_x86.exe`)은 `runtime\fmod\native\x86`의 DLL을 사용합니다.
    - `runtime\fmod\fsbank`에는 x64 FSBank 도구(`fsbankcl.exe`, `Qt6*.dll`, `libfsbvorbis64.dll`, `opus.dll`)를 복사합니다.
    - `runtime\celt`, `runtime\mp2`, `runtime\mp3`, `runtime\vorbis` 바이너리는 릴리즈 패키지에 기본 포함되어 있습니다.
    - x64 빌드는 `runtime\opus\x64\opus.dll`을 따로 복사하지 않아도 `runtime\fmod\fsbank\opus.dll`을 폴백으로 재사용합니다.

    ```text
    (사용자 임의 폴더)/
    │
    ├─ FSB_BANK_Extractor_Rebuilder_CS_GUI_x64.exe
    ├─ FSB_BANK_Extractor_Rebuilder_CS_GUI_x64.exe.config
    ├─ FSB_BANK_Extractor_Rebuilder_CS_GUI_x86.exe
    ├─ FSB_BANK_Extractor_Rebuilder_CS_GUI_x86.exe.config
    ├─ README.txt
    ├─ Newtonsoft.Json.dll
    │
    ├─ LICENSES/    <-- (19개 라이선스 파일; 상세 목록은 '⚖️ 라이선스' 참고)
    │
    └─ runtime/
        ├─ celt/
        │   ├─ x86/
        │   │   ├─ libcelt-0061.dll
        │   │   └─ libcelt-0110.dll
        │   └─ x64/
        │       ├─ libcelt-0061.dll
        │       └─ libcelt-0110.dll
        ├─ fmod/
        │   ├─ native/
        │   │   ├─ x86/
        │   │   │   ├─ fmod.dll    <-- (FMOD `api\core\lib\x86\fmod.dll` 복사)
        │   │   │   └─ fmodstudio.dll    <-- (FMOD `api\studio\lib\x86\fmodstudio.dll` 복사)
        │   │   └─ x64/
        │   │       ├─ fmod.dll    <-- (FMOD `api\core\lib\x64\fmod.dll` 복사)
        │   │       └─ fmodstudio.dll    <-- (FMOD `api\studio\lib\x64\fmodstudio.dll` 복사)
        │   └─ fsbank/
        │       ├─ fsbankcl.exe    <-- (FMOD `bin\fsbankcl.exe` 복사)
        │       ├─ libfsbvorbis64.dll    <-- (FMOD `bin\libfsbvorbis64.dll` 복사)
        │       ├─ opus.dll    <-- (FMOD `bin\opus.dll` 복사)
        │       ├─ Qt6Core.dll    <-- (FMOD `bin\Qt6Core.dll` 복사)
        │       ├─ Qt6Gui.dll    <-- (FMOD `bin\Qt6Gui.dll` 복사)
        │       ├─ Qt6Network.dll    <-- (FMOD `bin\Qt6Network.dll` 복사)
        │       └─ Qt6Widgets.dll    <-- (FMOD `bin\Qt6Widgets.dll` 복사)
        ├─ mp2/
        │   ├─ x86/
        │   │   └─ twolame.dll
        │   ├─ x64/
        │   │   └─ twolame.dll
        │   └─ SOURCE/
        │       ├─ twolame/
        │       │   └─ win32/
        │       │       ├─ libtwolame_dll.sln
        │       │       ├─ libtwolame_dll.vcproj
        │       │       └─ libtwolame_dll.vcxproj
        │       └─ twolame-0.4.0-source.zip
        ├─ mp3/
        │   ├─ x86/
        │   │   └─ libmp3lame.dll
        │   ├─ x64/
        │   │   └─ libmp3lame.dll
        │   └─ SOURCE/
        │       ├─ lame/
        │       │   └─ SMP/
        │       │       ├─ libmp3lame.sln
        │       │       └─ libmp3lame.vcxproj
        │       └─ lame-3.100-source.zip
        ├─ opus/
        │   ├─ x86/
        │   │   └─ opus.dll    <-- (FMOD `api\fsbank\lib\x86\opus.dll` 복사)
        │   └─ x64/
        │       └─ opus.dll    <-- (FMOD `api\fsbank\lib\x64\opus.dll` 복사)
        └─ vorbis/
            ├─ x86/
            │   ├─ libogg.dll
            │   └─ libvorbis.dll
            └─ x64/
                ├─ libogg.dll
                ├─ libogg64.dll
                └─ libvorbis.dll
    ```

    </details>

<BR>

## 🛠️ 개발 환경

> **⚠️ 안내**: 아래 내용은 소스 코드를 직접 빌드할 때만 필요합니다. 실행 파일만 사용할 때는 Visual Studio가 필요하지 않습니다.

| 대상 | FMOD Engine | 프레임워크 · SDK · 패키지 | 빌드 구성 · 워크로드 | 비고 |
| :--- | :--- | :--- | :--- | :--- |
| **공통** | — | Windows 10 Pro 22H2 (x64) 동작 검증<br>Windows SDK 10.0 | Visual Studio 2022 (v143) | — |
| **C++&nbsp;CLI** | v2.03.06&nbsp;(Core&nbsp;API) | ISO C++17 (`/std:c++17`) | Win32(x86) 기본 설정<br>C++를 사용한 데스크톱 개발 | 개발 중단 (v1.1.0) |
| **C#&nbsp;CLI** | v2.03.06&nbsp;(Core&nbsp;API) | .NET Framework 4.8 | Release AnyCPU / Debug x86<br>.NET 데스크톱 개발 | 개발 중단 (v1.1.0) |
| **C#&nbsp;GUI** | v2.03.11&nbsp;(Core&nbsp;+&nbsp;Studio) | .NET Framework 4.8<br>Newtonsoft.Json 13.0.4 (`packages.config`) | x64 / x86 분리 빌드<br>.NET 데스크톱 개발 | GUI v2.1.0 이하:<br>FMOD v2.03.06 (Core API) |

- **OS 요구사항**
  - GUI의 `app.manifest`는 Windows 10을 대상으로 하며, High DPI · Windows 긴 파일 경로 · `fsbankcl.exe`(Qt 6.5.3)는 Windows 10 이상이 필요합니다.
  - .NET Framework 4.8 자체는 Windows 7 SP1 이상을 지원하나 구형 OS에서는 위 기능이 제한될 수 있습니다.

- **C# GUI 솔루션 빌드**
  - `FSB_BANK_Extractor.sln`에서 **Release | x64** 또는 **Release | x86** 구성을 선택해 빌드합니다.
  - 결과물은 `FSB_BANK_Extractor_Rebuilder_CS_GUI\bin\Release\`에 생성됩니다.
  - 솔루션의 Any CPU 구성은 C++ CLI와 C# GUI를 x64로 매핑하며, GUI `.csproj`의 AnyCPU는 정리용입니다. (v3.1.0에서 AnyCPU로 전환했으나 v3.4.0 배포는 x64/x86으로 빌드)

- **C++ CLI x64 빌드 안내**
  - 기본 `.vcxproj`는 Win32(x86) 구성에만 설정되어 있습니다. `Debug|x64` · `Release|x64`로 빌드하려면 아래 항목을 직접 추가해야 합니다.
  - 언어 표준: ISO C++17 (`/std:c++17`) · 추가 종속성: `fmod_vc.lib`
  - 경로: Include `api\core\inc` · Library `api\core\lib\x64`

### 개발 환경 폴더 구조 (Project / 소스 빌드용)

- <details>
  <summary><b>CPP (C++ CLI) - 클릭하여 열기</b></summary>

  - FMOD SDK 헤더와 라이브러리는 프로젝트 폴더에 복사하지 않고 `.vcxproj`의 Include(`api\core\inc`) 및 Library(`api\core\lib\x86`) 경로에서 참조합니다.
  - FMOD SDK가 자동 인식되지 않으면 프로젝트 속성에서 경로를 직접 지정합니다.

  ```text
  FSB_BANK_Extractor_CPP/
  ├─ FSB_BANK_Extractor_CPP.cpp
  ├─ FSB_BANK_Extractor_CPP.vcxproj
  ├─ FSB_BANK_Extractor_CPP.vcxproj.filters
  ├─ Info.rc
  ├─ resource.h
  └─ unboxing_Edit.ico
  ```

  </details>

- <details>
  <summary><b>CS (C# CLI) - 클릭하여 열기</b></summary>

  - FMOD SDK의 `api\core\inc\fmod.cs`, `fmod_dsp.cs`, `fmod_errors.cs`를 `FSB_BANK_Extractor_CS` 폴더에 복사합니다.
  - 네이티브 DLL(`fmod.dll`)은 빌드 결과 폴더에 복사합니다.

  ```text
  FSB_BANK_Extractor_CS/
  ├─ FSB_BANK_Extractor_CS.cs
  ├─ FSB_BANK_Extractor_CS.csproj
  ├─ fmod.cs                           <-- (FMOD `api\core\inc\fmod.cs` 복사)
  ├─ fmod_dsp.cs                       <-- (FMOD `api\core\inc\fmod_dsp.cs` 복사)
  ├─ fmod_errors.cs                    <-- (FMOD `api\core\inc\fmod_errors.cs` 복사)
  ├─ App.config
  ├─ Properties/
  │  └─ AssemblyInfo.cs
  └─ unboxing_Edit.ico
  ```

  </details>

- <details>
  <summary><b>CS_GUI (C# GUI) - 클릭하여 열기</b></summary>

  - FMOD SDK의 `api\core\inc\fmod.cs`, `fmod_dsp.cs`, `fmod_errors.cs` 및 `api\studio\inc\fmod_studio.cs`를 `src\fmod_cs\`에 복사합니다.
  - FMOD 네이티브 DLL과 FSBank 도구는 `runtime\fmod\` 아래 아키텍처별 폴더에 배치합니다.
  - `runtime\celt`, `runtime\mp2`, `runtime\mp3`, `runtime\vorbis` 바이너리는 저장소에 포함되어 있으며 빌드 시 자동 복사됩니다.

  ```text
  FSB_BANK_Extractor_Rebuilder_CS_GUI/
  │
  ├─ App.config
  ├─ packages.config
  ├─ Program.cs
  ├─ FSB_BANK_Extractor_Rebuilder_CS_GUI.csproj
  ├─ README.txt
  │
  ├─ src/
  │   └─ fmod_cs/
  │       ├─ fmod.cs    <-- (FMOD `api\core\inc\fmod.cs` 복사)
  │       ├─ fmod_dsp.cs    <-- (FMOD `api\core\inc\fmod_dsp.cs` 복사)
  │       ├─ fmod_errors.cs    <-- (FMOD `api\core\inc\fmod_errors.cs` 복사)
  │       └─ fmod_studio.cs    <-- (FMOD `api\studio\inc\fmod_studio.cs` 복사)
  │
  ├─ 02fb9213-26ba-4ab3-83ed-a31c0ca34a49 (Edit).ico
  │
  ├─ LICENSES/    <-- (실행 환경과 동일한 19개 라이선스 파일)
  │
  └─ runtime/     <-- (실행 환경과 동일한 구성; 아래 FMOD 파일 추가)
      ├─ fmod/
      │   ├─ native/
      │   │   ├─ x86/
      │   │   │   ├─ fmod.dll    <-- (FMOD `api\core\lib\x86\fmod.dll` 복사)
      │   │   │   └─ fmodstudio.dll    <-- (FMOD `api\studio\lib\x86\fmodstudio.dll` 복사)
      │   │   └─ x64/
      │   │       ├─ fmod.dll    <-- (FMOD `api\core\lib\x64\fmod.dll` 복사)
      │   │       └─ fmodstudio.dll    <-- (FMOD `api\studio\lib\x64\fmodstudio.dll` 복사)
      │   └─ fsbank/
      │       ├─ fsbankcl.exe    <-- (FMOD `bin\fsbankcl.exe` 복사)
      │       ├─ libfsbvorbis64.dll    <-- (FMOD `bin\libfsbvorbis64.dll` 복사)
      │       ├─ opus.dll    <-- (FMOD `bin\opus.dll` 복사)
      │       ├─ Qt6Core.dll    <-- (FMOD `bin\Qt6Core.dll` 복사)
      │       ├─ Qt6Gui.dll    <-- (FMOD `bin\Qt6Gui.dll` 복사)
      │       ├─ Qt6Network.dll    <-- (FMOD `bin\Qt6Network.dll` 복사)
      │       └─ Qt6Widgets.dll    <-- (FMOD `bin\Qt6Widgets.dll` 복사)
      └─ opus/
          ├─ x86/
          │   └─ opus.dll    <-- (FMOD `api\fsbank\lib\x86\opus.dll` 복사)
          └─ x64/
              └─ opus.dll    <-- (FMOD `api\fsbank\lib\x64\opus.dll` 복사)
  ```

  </details>

<BR>

## ⏩ 사용 방법

### FSB_BANK_Extractor CLI (C++ 및 C# CLI · v1.1.0 기준 · 신규 개발 중단)

![캡처_2025_02_19_13_50_51_945](readme-images/캡처_2025_02_19_13_50_51_945.png)

> **실행 전 준비**: [FMOD 파일 준비](#fmod-파일-준비)에 따라 실행 파일과 같은 아키텍처의 FMOD DLL을 배치합니다.

<details>
<summary><b>CLI 사용 방법 - 클릭하여 열기</b></summary>

1. **명령 프롬프트(`cmd.exe`) 또는 PowerShell**을 실행하고 프로그램 폴더로 이동합니다.
   - `cd <프로그램_파일_경로>` (예: `cd D:\tools\FSB_BANK_Extractor`)
2. **다음 명령어로 프로그램을 실행**합니다.
   - 기본 실행: `프로그램.exe <audio_file_path>`
   - 옵션 포함: `프로그램.exe <audio_file_path> [Options]`
   - `프로그램.exe`는 `FSB_BANK_Extractor_CPP.exe` 또는 `FSB_BANK_Extractor_CS.exe`를 뜻합니다.
   - **입력 파일 경로 (`<audio_file_path>`): 필수** — 처리할 FSB 또는 Bank 파일 경로 (예: `C:\sounds\music.fsb`, `audio.bank`)
   - **옵션 (`[Options]`): 선택 사항** (`<audio_file_path>` 뒤에 공백으로 구분)
     - `-res`: WAV 파일을 FSB/Bank 파일과 동일한 폴더에 저장합니다. (기본 옵션, 생략 시 `-res`로 동작)
     - `-exe`: WAV 파일을 실행 파일과 동일한 폴더에 저장합니다. (예: `프로그램.exe sounds.fsb -exe`)
     - `-o <output_directory>`: 지정한 폴더에 저장합니다. (예: `프로그램.exe voices.bank -o "C:\output\audio"`, `프로그램.exe effects.fsb -o "output_wav"`)
     - `-v`: 상세 로그 기록을 활성화합니다. (예: `프로그램.exe music.bank -v`)
   - **사용 팁**
     - **출력 폴더 옵션 중 하나만 선택**: `-res`, `-exe`, `-o <output_directory>`는 동시에 사용할 수 없습니다.
     - **상세 로그 옵션과 조합**: `-v` 옵션은 출력 폴더 옵션과 함께 사용할 수 있습니다.
     - **도움말(`-h` / `-help`)**: 다른 옵션 없이 `프로그램.exe -h` 또는 `프로그램.exe -help`로 단독 실행해야 합니다.

</details>

<BR>

### FSB_BANK_Extractor_Rebuilder_CS_GUI (C# GUI 버전)

<img width="786" height="593" alt="image" src="readme-images/캡처_2025_12_08_23_06_26_859.png" />

> **실행 전 준비**: [FMOD 파일 준비](#fmod-파일-준비)에 따라 실행 파일과 같은 아키텍처의 FMOD DLL을 배치합니다.

#### 1. 실행 및 파일 불러오기
- 아키텍처에 맞는 `FSB_BANK_Extractor_Rebuilder_CS_GUI_x64.exe` 또는 `..._x86.exe`를 실행합니다.
- **File > Open File...**(`Ctrl + O`)로 여러 파일을 선택하거나 **File > Open Folder...**(`Ctrl + Shift + O`)로 폴더를 엽니다. 탐색기에서 `.fsb`, `.bank` 파일이나 폴더를 창으로 **드래그 앤 드롭**해도 열 수 있습니다.
  - Open Folder는 하위 폴더까지 재귀 탐색하며, 정션·심볼릭 링크 폴더는 건너뜁니다.
- 암호화된 파일이 포함되면 복호화 키 입력 창(**Encrypted files**)이 열립니다.
  - 행별 **Search**: 해당 파일의 키만 개별 검색합니다.
  - 행별 **Check**: 직접 입력한 키가 맞는지 검증합니다.
  - 하단 **Search All Automatically**: 직접 입력한 항목을 제외하고 전체 파일을 일괄 검색하며, 찾은 키를 다른 항목에도 교차 적용합니다.
  - 키 확인 후 **OK**(`Ctrl + Enter`)로 진행합니다. 실패 시 최대 3회까지 재입력할 수 있으며, 확인된 키는 같은 세션 안에서 자동 재사용됩니다.
- 로딩 중 상태 표시줄에 `[SCANNING] -> [PRE-PROCESSING] -> [ANALYZING] -> [FINALIZING]` 단계가 표시됩니다. **Cancel** 버튼이나 `ESC` 키로 중단할 수 있습니다.
- > **참고**: 폴더나 여러 파일을 함께 열면 동일 폴더의 `*.strings.bank` 파일을 먼저 자동 로드해 이벤트·버스 이름을 복원합니다. 이름이 GUID로 표시되면 **File > Load Strings Bank (Manual)...** 로 직접 지정하세요.

#### 2. 탐색 및 미리듣기
- **Structure Explorer**: 좌측 트리 뷰에서 Bank 내부의 이벤트·버스·오디오·파라미터 계층을 확인합니다. 상위 노드를 체크하면 하위 오디오도 일괄 체크/해제되며, 우클릭 메뉴에서 **Select All**, **Play / Pause**, **Stop**을 실행할 수 있습니다.
  - **View > Expand All** / **Collapse All** 로 트리를 모두 펼치거나 접습니다.
- **검색 필터**: 상단 **Search**(`Ctrl + F`)에 검색어를 입력하면 대소문자 구분 없이 일치하는 항목을 최대 5,000건까지 필터링합니다(500ms 디바운싱).
  - 체크박스 열 헤더를 클릭하면 검색 결과 전체를 일괄 체크/해제합니다.
  - 일반 오디오 행을 체크할 때는 목록을 다시 그리지 않아 스크롤·선택 상태가 유지됩니다. (컨테이너 행은 자식 체크 전파로 목록이 갱신될 수 있습니다.)
  - 우클릭 메뉴에서 **Open File Location**(트리 원본 위치 이동 및 펼치기), **Extract This Item...**, **Rebuild This Item...**, **Select All**, 데이터 복사를 지원합니다.
- **인덱스 도구 (Index Tools)**: 오디오 또는 상위 컨테이너 노드 우클릭 후 **Index Tools (Select/Jump)...** 를 실행합니다.
  - **Jump to Index**: 지정한 서브 사운드 번호로 이동합니다.
  - **Select Range**: `100-200, 305` 형식으로 최대 100,000개까지 일괄 체크합니다. (쉼표나 하이픈 입력 시 Select Range, 단일 숫자 입력 시 Jump to Index로 자동 전환)
- **상세 정보 (Details 패널)**: 항목 선택 시 우측 패널에 포맷, 채널, 샘플레이트, 재생 시간, 비트 심도, 루프 구간, 3D Sound 설정, 메타데이터 태그, Sync Points, 데이터 오프셋·크기, Bank/Event/Bus 경로 및 GUID를 표시합니다.
- **오디오 재생**: 하단 패널의 **Play (▶)** / **Pause (||)**, **Stop (■)**, 탐색 바(Seek Bar), 시간 표시(`00:00.000 / 00:00.000`), 볼륨 슬라이더(0~100%, 기본 70%)를 사용합니다.
  - **Force Loop**: 루프 구간(없으면 전체)을 반복 재생합니다. 체크 해제 시 루프 사운드도 1회만 재생 후 정지합니다.
  - **Auto-Play on Select**(기본 활성화): 항목 선택 후 250ms 뒤에 자동 재생합니다. 항목 더블클릭으로도 바로 재생됩니다.
- **데이터 복사**: **Copy Name**(모든 노드), **Copy Path**(트리 오디오 노드는 실제 파일 경로·암호화 파일은 임시 복호화 경로, 그 외 노드·검색 결과는 트리 계층 경로), **Copy GUID**(Event / Bank 노드)를 지원합니다.

#### 3. 파일 추출
- **일괄 추출**: 우측 하단 **Extract To** 드롭다운에서 저장 위치(Same as source file 기본값 / Custom path / Ask every time)를 선택합니다. 이후 **File > Extract Checked...**(`Ctrl + E`) 또는 **File > Extract All...**(`Ctrl + Shift + E`)을 누르면 대상 폴더 아래 `Bank 이름\FSB 이름` 또는 `FSB 이름` 하위 폴더에 저장됩니다.
- **파일명 규칙**: 이름 없는 사운드는 `Sub_{Index}.wav`로 저장되며, 중복 파일명은 `_1`, `_2` 접미사를 붙입니다. Windows 예약어(`CON`, `NUL`, `PRN`, `AUX` 등)는 `_CON_` 형태로 감싸고, 긴 이름은 확장자를 유지한 채 `_hXXXXXXXX` 해시 태그를 포함한 120자(UTF-16) 이내로 축약합니다.
- **진행률 및 중단**: 추출 중 상태 표시줄에 `[EXTRACTING] [1/5] audio.wav | 0.50 MB / 1.00 MB` 형태로 표시됩니다. **Cancel** 버튼이나 `ESC` 키로 중단할 수 있습니다.
- **단일 추출**: 특정 오디오 우클릭 후 **Extract This Item...** 을 선택하면 **Save Audio File** 대화상자에서 파일명과 저장 위치를 직접 지정할 수 있습니다.

#### 4. 오디오 리빌드 (교체)

- <img width="706" height="513" alt="Rebuild Manager 화면" src="readme-images/캡처_2025_12_08_23_07_54_614.png" />

- <details>
  <summary><b>오디오 리빌드 (교체) 상세 설명 - 클릭하여 열기</b></summary>

  - **리빌드 매니저 실행**
    - 교체할 오디오 항목 또는 **하나의 FSB 컨테이너**를 우클릭한 후 **Rebuild Manager...** 를 선택합니다. `.bank`에 FSB가 여러 개 있으면 하위 FSB 노드를 선택해야 하며, 한 번에 FSB 하나만 처리합니다.
    - **원본 백업 및 검증 주의**: 교체 전 반드시 원본 `.bank`/`.fsb`를 백업하세요. 일부 게임 엔진은 리소스 파일의 크기나 해시를 검사해 리빌드된 파일을 거부할 수 있습니다.
  - **파일 교체 및 관리**
    - **수동 교체**: Edit 열 `...` 버튼으로 교체 오디오(`.wav`, `.ogg`, `.mp3`, `.flac`, `.aif`, `.aiff`, `.m4a`)를 선택합니다. Reset 열 `X` 버튼으로 개별 취소하거나 **Batch Tools > Clear All Replacements**로 전체 초기화할 수 있습니다.
    - **폴더 자동 매칭 (Auto-Match from Folder)**: 지정한 폴더(하위 폴더 제외) 내 파일과 자동 연결합니다. Exact Matches(내부 이름 정확 일치)를 먼저 찾고, 없으면 Smart Matches(숫자 접미사 `_01`, `_02` 등 제외 기본 이름)로 검색합니다. 검색 후 확인 창에서 적용 항목을 선택할 수 있습니다.
  - **실시간 유효성 검사 및 상태 표시**
    - 상태 열은 원본 `[ORG]`, 교체 지정 `[NEW]`로 표시됩니다.
    - 길이가 원본과 다르면 `[LONG]`, `[SHORT]`, 사용 불가 파일은 `[ERR]`로 상단 경고 패널과 함께 표시됩니다. (`[LONG]`은 빌드 시작 시 확인 창 표시, `[SHORT]`는 참고 경고, `[ERR]`가 있으면 빌드 불가)
    - 원본에 루프가 있는 샘플의 길이가 달라지면 별도 루프 경고를 표시합니다. 교체 파일을 지정한 상태에서 창을 닫으면 변경 사항 폐기 여부를 확인합니다.
  - **압축 포맷 및 인코딩 옵션 (Encoding Options)**
    - Encoding Options의 제목과 Target 목록은 원본 FSB 버전·코덱에 따라 바뀝니다. FSB5 일반은 원본 코덱(Vorbis/FADPCM/PCM)을 기본값으로 자동 선택하며, Legacy와 CELT는 고정 형식으로 표시됩니다.

      | 소스 코덱 | FSB3~4 (Legacy) | FSB5 |
      | :--- | :---: | :---: |
      | PCM8 | O (유지) | △ (변환) |
      | PCM16 | O (유지) | O (선택) |
      | PCM24 · PCM32 · Float | X | △ (변환) |
      | IMA (FSB IMA / Xbox IMA) | O (유지) | △ (변환, FMOD 열기 가능 시) |
      | VAG | O (유지) | — |
      | GC-ADPCM | O (유지) | X |
      | MPEG (MP2/MP3) | O (유지) | △ (변환) |
      | Vorbis | O (유지) | O (선택) |
      | CELT (0.6.1/0.11.0) | O (유지) | O (유지) |
      | FADPCM | — | O (선택) |
      | XMA | X | X |
      | AT9 | — | X |
      | Opus | — | X |

    - **표기 안내**: `O (유지)` 원본 코덱 유지(`fsbankcl.exe` 불필요) · `O (선택)` Target에서 Vorbis/FADPCM/PCM 선택(`fsbankcl.exe` 필요) · `△ (변환)` Vorbis/FADPCM/PCM(16-bit) 중 하나로 변환 · `X` 리빌드 불가 · `—` 해당 버전 미존재 코덱
    - **FSB1~2**: GUI는 FSB3, FSB4, FSB5만 지원하므로 Rebuild Manager가 열리지 않습니다.
    - **FSB3~4 (Legacy)**: 포맷 고정 및 원본 코덱·컨테이너 구조 유지(Xbox IMA 포함). 채널은 원본 유지 또는 모노↔스테레오 변환만 지원합니다. Vorbis/CELT는 1~2채널(CELT는 32~96 kHz), 다채널 MPEG는 4채널 이상 짝수 채널, GC-ADPCM은 계수 정보 보유 샘플만 인코딩합니다.
    - **FSB5 일반**: Target에서 Vorbis, FADPCM, PCM 중 선택해 `fsbankcl.exe`로 빌드합니다. Vorbis 선택 시 원본 용량 이하가 되도록 압축 품질(0~100)을 조정합니다. MPEG, IMA, PCM8/24/32/Float는 변환 리빌드만 가능하며 FSB5 IMA는 FMOD가 여는 bank에서만 가능합니다.
    - **FSB5 CELT**: `fsbankcl.exe` 없이 내장 libcelt로 재인코딩해 원본 위치에 직접 기록합니다(1~2채널, 32~96 kHz). 0.6.1/0.11.0 자동 판별 실패 시 빌드 시작 때 버전 선택 창이 뜨며 취소 시 중단됩니다.
    - **리빌드 미지원 안내**
      - Legacy PCM24/PCM32/Float: Legacy 파서가 PCM8/PCM16만 읽어 리빌드할 수 없습니다.
      - Legacy XMA: 공개 인코더 부재로 목록은 열리나 빌드 시 `No encoder: XMA is decode-only.` 오류로 실패하며 원본을 변경하지 않습니다. (내부 처리상 AT9 차단 분기도 포함되어 있으나 Legacy FSB1~4에는 해당 코덱이 없습니다.)
      - FSB5 GC-ADPCM/XMA/AT9/Opus: Windows FMOD 미인식 및 `fsbankcl.exe` 인코더 부재로 Rebuild Manager 실행이 차단됩니다.
  - **빌드 및 저장**
    - **START BUILD** 클릭 후 새 저장 경로를 지정합니다. 진행 단계는 `[1/4 PREPARING] -> [2/4 BUILDING] -> [3/4 PATCHING] -> [4/4 CLEANUP]` 순으로 표시됩니다.
    - 임시 파일 작성·검증 후 최종 파일로 저장해 미완성 파일 잔류를 막습니다. 원본 경로 직접 덮어쓰기도 차단됩니다.
    - **용량 제한 및 패치 주의 사항**
      - **Legacy / FSB5 CELT**: 크기 확장이 불가합니다(Legacy는 용량 초과 항목을 건너뛰어 원본 유지, FSB5 CELT는 실패 중단). 원본보다 작은 경우 남는 공간은 `0x00`으로 채웁니다.
      - **FSB5 일반**: 목표 크기를 넘기면 독립 `.fsb` 또는 `.bank`의 마지막 청크에 한해 `.bank` 손상 경고 및 사용자 확인 후 크게 저장할 수 있습니다. 뒤에 다른 청크가 이어지는 중간 청크는 확인 없이 즉시 실패합니다.
      - **비인터리브(Planar) 길이 제한 (Legacy IMA · VAG · GC-ADPCM)**: 전체 크기로 채널을 나누므로 교체 파일의 블록 수가 원본과 다르면 빌드가 거부됩니다.
      - **중복 항목 제외 (Legacy)**: 다른 사운드 데이터를 공유하는 중복 항목은 건너뜁니다.
      - **교체 파일 없이 빌드**: 확인 후 진행합니다. FSB5 일반은 선택 포맷으로 재인코딩하고, Legacy·FSB5 CELT는 원본 그대로 복사합니다.
      - **암호화 파일 주의**: 복호화 임시 파일로 작업하고 재암호화하지 않으므로 평문으로 저장됩니다. 임시 파일 경로 특성상 원본 덮어쓰기 방지가 적용되지 않으니 반드시 다른 이름/위치로 저장하세요.
    - **결과 파일 구조 유지**: `.bank` 크기 변경 시 RIFF와 `SND ` 청크 크기를 맞춥니다. 원본에 이름 테이블이 없던 FSB5는 빌드 도구가 붙인 임시 Name Table을 제거하고 저장합니다.

  </details>

#### 5. 분석 도구 및 기타 옵션

- **실시간 오디오 분석기**

  - <img width="706" height="513" alt="Audio Analyzer 화면" src="readme-images/캡처_2025_12_08_23_10_36_871.png" />

  - <details>
    <summary><b>실시간 오디오 분석기 (Tools > Audio Analyzer...) - 클릭하여 열기</b></summary>

    - 오디오 재생 시 데이터가 실시간 연동됩니다.
    - 상단 타임라인 파형과 재생 위치선을 표시합니다. 2채널 이상 스테레오는 우측 Vectorscope로 좌우 위상 상관관계(Lissajous)를 표시합니다(2채널 미만 시 Stereo Required, 모노 1채널도 Oscilloscope 지원).
    - 중앙 2개 패널은 드롭다운으로 Spectrum, Spectrogram, Oscilloscope 중 원하는 화면을 선택하고 가운데 슬라이더로 분할 비율을 조절합니다.
    - 상단 슬라이더로 Smoothing(0~99%, 기본 70%)과 Peak Hold(0~3000ms, 기본 2000ms)를 설정합니다.
    - 우측 하단에서 채널별 실시간 RMS, Sample Peak Max, Clip Events(0dBFS 초과 횟수), DC Offset, **LUFS**, **True Peak(dBTP)** 를 측정합니다.
    - 방송 표준(EBU R 128, ATSC A/85, ARIB TR-B32, OP-59, ITU-R BS.1770) 선택과 **Reset** 버튼 초기화를 지원합니다. 메인 창 볼륨 변경 시 측정값 왜곡 방지를 위해 자동 초기화됩니다.

    </details>

- **CSV 내보내기 (`Ctrl + Shift + C`)**: **File > Export List to CSV...** 로 전체 목록 및 상세 속성을 UTF-8(BOM) CSV 파일로 저장합니다.
- **상세 로그 기록**: **Verbose Log Save** 체크 시 일괄 추출(`ExtractionLog_*.log`), 단일 추출(`ExtractionLog_Single_*.log`), 리빌드(`RebuildLog_*.log`) 상세 로그를 대상 폴더에 TSV(탭 구분 텍스트) 형식으로 기록합니다. 오류 로그와 크래시 로그 위치는 아래 FAQ를 참고하세요.
- **도움말 및 종료**: **File > Help**(`F1`, 단축키 및 기능 설명서) · **File > About**(버전 및 빌드 정보) · **File > Exit**(`Alt + F4`, 작업 중 종료 시 확인 창 표시)

<BR>

## ❓ 문제 해결 (FAQ)

- **실행 시 `fmod.dll` / `fmodstudio.dll` 로드 실패 또는 비트 불일치(`BadImageFormatException` / Win32 오류 193)가 발생합니다.**
  - 실행 파일과 같은 아키텍처의 FMOD DLL이 `runtime\fmod\native\x64\`(`_x64.exe`) 또는 `runtime\fmod\native\x86\`(`_x86.exe`)에 있는지 확인하세요. x86과 x64 DLL을 섞어 두면 로드에 실패합니다.
- **인터넷에서 내려받은 ZIP 압축을 푼 뒤 프로그램이나 DLL 실행이 차단됩니다.**
  - ZIP 파일 또는 압축 해제된 실행 파일·DLL의 속성에서 **차단 해제(Unblock)** 를 체크한 뒤 실행하세요. 계속 차단되면 백신/보안 프로그램의 검사·격리 기록을 확인하고 안전한 파일임을 확인한 경우에만 예외 처리 후 다시 실행하세요.
- **프로그램이 시작되지 않거나 .NET Framework 4.8 관련 오류가 납니다.**
  - Windows 10/11 환경인지 확인하세요. 구버전 환경이거나 런타임이 손상된 경우 [.NET Framework 4.8](https://dotnet.microsoft.com/en-us/download/dotnet-framework/net48)을 설치하세요. (High DPI, Windows 긴 파일 경로, `fsbankcl.exe`의 Qt 6.5.3 구성 요소는 Windows 10 이상이 필요합니다.)
- **FSB5 리빌드 시작 시 `fsbankcl.exe` 누락 또는 `Qt6Core.dll` 오류가 발생합니다.**
  - FMOD Engine `bin\` 폴더의 7개 파일(`fsbankcl.exe`, `libfsbvorbis64.dll`, `opus.dll`, `Qt6Core.dll`, `Qt6Gui.dll`, `Qt6Network.dll`, `Qt6Widgets.dll`)을 모두 `runtime\fmod\fsbank\`에 복사했는지 확인하세요. (`fsbankcl.exe`는 Windows 10 이상에서 동작합니다.)
- **암호화된 파일의 자동 키 탐색이 실패합니다.**
  - `.bank`/`.fsb` 파일 하나만 열지 말고 게임의 루트 폴더(또는 실행 파일·`*.assets`·설정 파일이 포함된 상위 폴더)를 **File > Open Folder...** 나 드래그 앤 드롭으로 다시 열면 상위 폴더까지 탐색 범위가 넓어집니다.
  - 게임 전체 루트보다 오디오·실행 파일·`*.assets`가 모인 하위 데이터 폴더를 직접 열거나, 키를 알고 있다면 직접 입력(**Check**)하는 편이 빠릅니다. 대형 폴더는 응답성을 위해 일부만 탐색하고 결과를 캐시합니다.
- **특정 Opus/CELT/MPEG 항목만 추출에 실패합니다.**
  - 손상·절단된 패킷이 있거나 길이 정보가 없는 대용량 MPEG 스트림은 불완전한 WAV를 만들지 않도록 실패 처리됩니다. 상세 사유는 `ErrorLog_*.log`에서 확인하세요.
- **오류 원인이나 크래시 세부 정보를 확인하고 싶습니다.**
  - **작업 중 오류**: 실행 파일이 있는 폴더의 `ErrorLog_*.log`에서 확인합니다. (실행 파일 폴더에 쓸 수 없으면 `%LOCALAPPDATA%\FSB_BANK_Extractor\logs`에 생성됩니다.)
  - **미처리 예외**: `%LOCALAPPDATA%\FSB_BANK_Extractor\logs`의 `crash_*.log`에서 확인합니다. (`%LOCALAPPDATA%`에 쓸 수 없으면 `%TEMP%\FSB_BANK_Extractor\logs`에 생성됩니다.)
- **문제가 해결되지 않아 GitHub Issue로 제보할 때 어떤 정보를 함께 올려야 하나요?**
  - 사용 중인 실행 파일 아키텍처(`_x64.exe` 또는 `_x86.exe`), 설치한 FMOD Engine 버전, 생성된 `ErrorLog_*.log` 또는 `crash_*.log` 파일을 첨부해 주세요.
  - 가능하다면 문제가 발생한 `.fsb`/`.bank` 파일명, 코덱 정보, 재현 절차(어떤 메뉴에서 오류가 발생했는지)를 함께 적어주시면 원인 파악에 큰 도움이 됩니다.

<BR>

## ⚖️ 라이선스

> 아래의 `LICENSES\`, `src\`, `runtime\` 경로는 `FSB_BANK_Extractor_Rebuilder_CS_GUI\` 기준입니다.

### 1. 프로젝트 코드 (GPL-3.0)

- **프로젝트 코드**: 별도 표기가 없는 부분은 루트 `LICENSE`의 GNU General Public License v3.0을 따릅니다. 대상은 이 프로젝트의 C#/C++ 코드, 빌드 스크립트, 문서입니다. (제3자 코드와 라이브러리의 라이선스는 아래 `3. 제3자 라이브러리·도구` 참고)
- **릴리즈 실행 파일**: `FSB_BANK_Extractor_Rebuilder_CS_GUI_x64.exe`, `FSB_BANK_Extractor_Rebuilder_CS_GUI_x86.exe`는 이 프로젝트의 GPL-3.0 코드로 빌드되어 릴리즈에 포함됩니다.
- **아이콘**: Google AI Studio의 Gemini 2.5 Flash Image 모델로 제작했습니다. 별도의 제3자 아이콘 없이 프로젝트 코드와 동일한 GPL-3.0 라이선스로 배포됩니다.

### 2. FMOD

- **적용 범위**: 사용자가 직접 제공한 Firelight Technologies Pty Ltd.의 FMOD Engine(CLI v2.03.06, GUI v2.1.0까지 v2.03.06 · v3.0.0부터 v2.03.11)을 사용할 수 있으며, 그 사용에는 FMOD EULA(`LICENSES\FMOD_LICENSE.TXT`)가 적용됩니다. FMOD 및 제3자 코드를 제외한 프로젝트 코드에는 GPL-3.0이 적용됩니다.
- **제외 파일** (라이선스 정책상 GitHub 저장소 및 릴리즈에서 제외):
  - `FSB_BANK_Extractor_CS`: `fmod.cs`, `fmod_dsp.cs`, `fmod_errors.cs`
  - `FSB_BANK_Extractor_Rebuilder_CS_GUI`:
    - `runtime\fmod\fsbank\`: `fsbankcl.exe`, `libfsbvorbis64.dll`, `opus.dll`, `Qt6Core.dll`, `Qt6Gui.dll`, `Qt6Network.dll`, `Qt6Widgets.dll`
    - `runtime\fmod\native\x64\` · `x86\`: `fmod.dll`, `fmodstudio.dll`, `fmodL.dll`
    - `runtime\opus\x64\` · `x86\`: `opus.dll`
    - `src\fmod_cs\`: `fmod.cs`, `fmod_dsp.cs`, `fmod_errors.cs`, `fmod_studio.cs`
- **주요 조건**
  - **배포 및 통합 형태**
    - 릴리즈에는 FMOD 바이너리를 포함하지 않으며 사용자가 별도로 준비해야 합니다.
    - FMOD Engine을 포함해 배포하는 경우 완성된 소프트웨어 또는 게임 애플리케이션의 일부로만 통합할 수 있습니다. 게임 엔진이나 개발 도구 세트 일부로 배포할 수 없습니다(EULA 1.2 i, ii).
    - FMOD 사용 제품에는 "FMOD"와 "Firelight Technologies Pty Ltd."가 포함된 게임 내 크레딧을 표시해야 합니다(EULA 3).
  - **상업적 / 비상업적 사용 구분**
    - 비상업적 사용은 수익 창출·후원·프로모션을 포함하지 않습니다(EULA 1.2 iv).
    - 제한적 상업 사용은 개발 예산 $600k USD 미만, 연간 총매출/지원금 $200k USD 미만, 게임 애플리케이션 전용, fmod.com 프로필 프로젝트 등록 조건을 모두 만족해야 합니다(EULA 1.2 i, ii, iii, vi).
    - 다른 사업자·기관의 상업적 이용을 목적으로 하는 제품에는 제한적 상업 사용이 적용되지 않으며(EULA 1.2 v), 무료 범위를 벗어난 상업적 사용에는 별도 상업 라이선스가 필요합니다(EULA 2).
  - **SDK 소스 및 래퍼 취급**: `FSB_BANK_Extractor_CS\`와 `FSB_BANK_Extractor_Rebuilder_CS_GUI\src\fmod_cs\`의 C# 래퍼 소스는 FMOD SDK에서 제공된 코드이므로 GPL-3.0 코드와 구분해 취급합니다. FMOD EULA 1.3 iii에 따라 SDK 소스 파일은 재배포하지 않으며, 컴파일된 런타임 라이브러리만 배포할 수 있습니다.
- **FSBank 번들의 제3자 구성**: Qt 6.5.3(LGPLv3), Ogg Vorbis(BSD 3-Clause), Opus(BSD 3-Clause)는 FMOD EULA와 별도로 각 구성의 라이선스도 따릅니다.

### 3. 제3자 라이브러리·도구

- **프로젝트에 포함된 코드**

  | 구성 요소 | 라이선스 | 라이선스 파일 |
  | :--- | :--- | :--- |
  | LibAtrac9 | MIT | `LICENSES\LIBATRAC9_LICENSE.txt` |
  | NLayer (`src\NLayer\`, C# MPEG 디코더) | MIT | `LICENSES\NLAYER_LICENSE.txt` |
  | FFmpeg XMA 코드 | LGPL-2.1-or-later | `LICENSES\FFMPEG_XMA_LICENSE.txt` |
  | fsbext 파생 구현 (GPL-3.0과 호환) | GPL-2.0-or-later | `LICENSES\FSBEXT_LICENSE.txt` |

- **런타임 구성 요소**

  | 구성 요소 | 라이선스 | 라이선스 파일 |
  | :--- | :--- | :--- |
  | libcelt 0.6.1 | BSD 3-Clause | `LICENSES\LIBCELT-0061_LICENSE.txt` |
  | libcelt 0.11.0 | BSD 2-Clause | `LICENSES\LIBCELT-0110_LICENSE.txt` |
  | TwoLAME | LGPL-2.1-or-later | `LICENSES\TWOLAME_LICENSE.txt` |
  | LAME 3.100 | LGPL-2.0-or-later | `LICENSES\LAME_LICENSE.txt` |
  | libvorbis | BSD 3-Clause | `LICENSES\LIBVORBIS_LICENSE.txt` |
  | libogg | BSD 3-Clause | `LICENSES\LIBOGG_LICENSE.txt` |
  | Opus (사용자 준비, 릴리즈 제외) | BSD 3-Clause | `LICENSES\OPUS_LICENSE.txt` |
  | Qt 6.5.3 (FSBank, Windows 10+) | LGPLv3 | `LICENSES\QT_LICENSE.txt` (`FMOD_LICENSE.TXT`에도 포함) |
  | Newtonsoft.Json 13.0.4 | MIT | `LICENSES\NEWTONSOFT_JSON_LICENSE.txt` |

- **소스·검증 참고용**

  | 도구 / 자료 | 라이선스 | 라이선스 파일 · 비고 |
  | :--- | :--- | :--- |
  | xma2-rs | LGPL-2.1 | `LICENSES\XMA2_RS_LICENSE.txt` |
  | guessfsb | MIT | `LICENSES\GUESSFSB_LICENSE.txt` |
  | vgmstream (r2168) | ISC | `LICENSES\VGMSTREAM_LICENSE.txt` |
  | VGAudio | MIT | `LICENSES\VGAUDIO_LICENSE.txt` |
  | Fmod5Sharp | MIT | `LICENSES\FMOD5SHARP_LICENSE.txt` |
  | FMOD Ex 4.44.64 legacy tools | FMOD EULA | `LICENSES\FMOD_LICENSE.TXT` (FMOD Ex/FMOD 3은 상업적 사용 불가·별도 라이선스 필요) |
  | QuickBMS | GPL-2.0-or-later | 참고용으로 소스·바이너리 미포함 |
  | FMODSoundBankEditor | 미표기 | 라이선스 미표기 (코드·자료 미사용, 공개된 리빌드 방식만 참고) |
  | Sound Modding | — | 리빌드 방법론 문서로만 참고 |

- **배포 시 확인 사항**
  - 위 라이선스 파일과 루트 `LICENSE`(GPL-3.0)를 배포물에 포함해야 합니다.
  - **LGPL 구성(TwoLAME, LAME, Qt)**: TwoLAME·LAME의 원본 소스와 빌드 프로젝트는 `runtime\mp2\SOURCE\twolame`, `runtime\mp3\SOURCE\lame` 및 같은 폴더의 원본 소스 압축 파일로 제공됩니다. Qt DLL 배포 시에는 Qt 소스 또는 소스 제공 안내가 별도로 필요합니다.
  - **BSD/MIT 구성**: 저작권 고지와 라이선스 전문을 유지해야 합니다.
  - **FMOD**: FMOD 구성 요소를 포함해 배포하는 경우에만 FMOD EULA의 비상업적 배포 조건과 "FMOD", "Firelight Technologies Pty Ltd." 출처·로고 표시를 지켜야 합니다.

<BR>

## 👏 Special Thanks & References

> 아래의 `LICENSES\`, `src\`, `runtime\` 경로는 `FSB_BANK_Extractor_Rebuilder_CS_GUI\` 기준입니다.

- **🙏 도움을 주신 분들**

  - **원천 아이디어 · 핵심 레퍼런스**

    | 이름 · 출처 | 내용 | 링크 |
    | :--- | :--- | :--- |
    | **id-daemon** | `fsb_aud_extr.exe`를 통해 FMOD API 기반 FSB 추출 방식을 처음 접했고, 이후 직접 파싱과 자체 디코딩까지 확장하는 데 영감을 받았습니다. | [Thread](https://zenhax.com/viewtopic.php@t=1901.html) |
    | **Luigi Auriemma** | 암호화된 FSB에서 "원래 비밀번호의 일부가 파일에 보인다"는 설명 덕분에 자동 키 탐색 아이디어를 얻었고, 실제 파일에서 PermuteFsbByte의 8비트 순열과 키 노출 위치도 확인했습니다. | [Website](https://aluigi.altervista.org/) · [Mirror 1](https://github.com/gdawg/fsbext) · [Mirror 2](https://github.com/HanabishiRecca/fsbext) |
    | **hcs64** | `guessfsb`에서 FSB 구조를 이용해 후보 키를 검증하는 접근 방식을 참고했습니다. | [Source](https://github.com/hcs64/vgm_ripping/tree/master/decryption/guessfsb) |
    | **Invo** | Guitar Hero III FSB Decryptor v1.0의 8비트 순열(SwapByteBits) 원출처로, hcs64의 `guessfsb.c`에 인용되어 있으며 이 프로젝트의 PermuteFsbByte도 같은 비트 반전을 사용합니다(라이선스 미표기). | [guessfsb.c](https://github.com/hcs64/vgm_ripping/blob/master/decryption/guessfsb/guessfsb.c#L419) |

  - **이슈 제보 · 기능 제안 기여자**

    | 기여자 | 제보 · 제안 내용 | 참고 이슈 |
    | :--- | :--- | :--- |
    | **Redelax** ([GitHub](https://github.com/Redelax)) | 동일 이름의 사운드가 여러 개 포함된 FSB/BANK에서 추출 파일이 덮어써져 유실되는 문제를 제보해 주셔서 `_1`, `_2` 접미사 규칙을 도입했습니다. | [Issue #3](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/3) |
    | **immortalx74** ([GitHub](https://github.com/immortalx74)) | "교체 사운드는 원본보다 작거나 같아야 하며 원본 순서(Index)와 바이너리 구조를 유지해야 한다"는 리빌드 원칙과 다중 선택 필요성을 제안해 주셨습니다. | [Issue #4 댓글](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/4#issuecomment-3545519361) · [Issue #5 댓글](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/5#issuecomment-3576031973) |
    | **TigerShota** ([GitHub](https://github.com/TigerShota)) | 대용량 BANK의 중복 파일명 덮어쓰기 문제·파일 목록 뷰, 인덱스 범위 선택·점프, 검색 결과의 원본 위치 열기를 요청해 주셔서 Index Tools와 Open File Location을 추가했습니다. | [Issue #5](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/5) · [Issue #6 댓글](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/6#issuecomment-3580688603) |
    | **rayman3003** ([GitHub](https://github.com/rayman3003)) | 원본 `.bank`/`.fsb`와 같은 폴더에 바로 추출하는 옵션을 요청해 주셔서 Same as source file 경로 옵션을 반영했습니다. | [Issue #7](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/7) |
    | **ValtteriB77** ([GitHub](https://github.com/ValtteriB77)) | 수백 개 파일을 교체하는 모딩 사례로 배치 리빌드 필요성을 알려주셨고, Assetto Corsa Rally 모딩 경험을 바탕으로 부분 일치 검색을 제안해 Auto-Match에 적용했습니다. | [Issue #4 댓글 1](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/4#issuecomment-3638101076) · [댓글 2](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/4#issuecomment-3647086107) |
    | **BekinTech** ([GitHub](https://github.com/BekinTech)) | 약 19,000개 오디오가 담긴 대용량 FSB에서의 추출 성능 저하 사례와 샘플 파일을 공유해 주셨습니다. | [Issue #8](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/8) |
    | **Hayal11** ([GitHub](https://github.com/Hayal11)) | `Shift2VO.bank`에서 추출 오디오 끝이 잘리는 현상과 Fmod5Sharp 추출 시 원본 `.ogg` 길이와 일치한다는 비교 정보를 제공해 주셨습니다. | [Issue #9](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/9) · [Issue #9 댓글](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/9#issuecomment-3772148728) |
    | **ELKENXVI** ([GitHub](https://github.com/ELKENXVI)) | WRC Generations의 오디오 끝부분 절단 현상과 `Pacenotes_EN.bank` 내 동일 이름 남성·여성 코디 음성 중 남성 음성만 추출되는 문제를 제보해 주셨습니다. | [Issue #9 댓글](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/9#issuecomment-3783054776) |
    | **FomkaWyverno** ([GitHub](https://github.com/FomkaWyverno)) | 원본 7,680ms 대비 7,262ms로 시작 부분이 잘려 추출되는 현상과 재현용 FSB 파일 링크를 제보해 주셨습니다. | [Issue #9 댓글](https://github.com/IZH318/FSB-BANK-Extractor-Rebuilder/issues/9#issuecomment-5568704484) |

- **📚 코드 · 라이브러리**

  | 라이브러리 / 도구 | 주요 역할 | 라이선스 |
  | :--- | :--- | :--- |
  | **fsbext** ([Source ZIP](https://aluigi.altervista.org/papers/fsbext.zip) · [Mirror 1](https://github.com/gdawg/fsbext) · [Mirror 2](https://github.com/HanabishiRecca/fsbext)) | FSB1~4 헤더 배치 기준 및 복호화 순열 이식, 키 복원 아이디어 참고 | GPL-2.0-or-later |
  | **guessfsb** ([Source](https://github.com/hcs64/vgm_ripping/tree/master/decryption/guessfsb)) | 64바이트 사전 확인 및 전체 구조 기반 후보 키 검증 방식 참고 | MIT |
  | **vgmstream r2168** ([Repository](https://github.com/vgmstream/vgmstream) · [DSP Decoder](https://github.com/vgmstream/vgmstream/blob/master/src/coding/ngc_dsp_decoder.c)) | FSB/FSB5 컨테이너 파싱 및 DSP·VAG·CELT·IMA 규격 재구현 기준 | ISC |
  | **libcelt 0.6.1 / 0.11.0** ([Repository](https://gitlab.xiph.org/xiph/celt) · [0.11.0](https://github.com/mumble-voip/celt-0.11.0) · [0.6.1](https://downloads.xiph.org/releases/celt/celt-0.6.1.tar.gz)) | CELT 디코딩·재인코딩 런타임 DLL 기준 소스 및 호출 규약 확인 | BSD 3-Clause / 2-Clause |
  | **TwoLAME** ([Repository](https://github.com/njh/twolame) · [DLL Project](https://github.com/njh/twolame/blob/main/win32/libtwolame_dll.vcproj)) | MP2 인코더 x86/x64 DLL 직접 빌드 | LGPL-2.1-or-later |
  | **LAME 3.100** ([Repository](https://github.com/ShiftMediaProject/lame)) | MP3 인코더 x86/x64 DLL 직접 빌드 | LGPL-2.0-or-later |
  | **libvorbis / libogg** ([Vorbis](https://github.com/xiph/vorbis) · [Ogg](https://github.com/xiph/ogg)) | Ogg Vorbis 인코더 DLL 동적 호출 | BSD 3-Clause |
  | **libopus** ([Repository](https://github.com/xiph/opus)) | FSB5 Opus(코덱 ID 17) 인메모리 디코딩 (`opus.dll` 사용자 준비) | BSD 3-Clause |
  | **Newtonsoft.Json 13.0.4** ([Repository](https://github.com/JamesNK/Newtonsoft.Json)) | FSB/BANK 리빌드 manifest(JSON) 생성·읽기 | MIT |
  | **LibAtrac9** ([Repository](https://github.com/Thealexbarney/LibAtrac9)) | FSB5 ATRAC9 디코딩 C# 소스 포함 및 예외 처리 보강 | MIT |
  | **NLayer** ([Repository](https://github.com/naudio/NLayer)) | FMOD가 열지 못하는 MPEG 서브사운드(예: FSB3 모노 Layer II) 직접 디코딩 | MIT |
  | **FFmpeg libavcodec / XMA** ([Website](https://ffmpeg.org/) · [xma_parser.c](https://github.com/FFmpeg/FFmpeg/blob/master/libavcodec/xma_parser.c)) | XMA1/XMA2 디코더 C# 이식 기준 소스 | LGPL-2.1-or-later |
  | **xma2-rs** ([Repository](https://github.com/echo000/xma2-rs)) | C# XMA 디코더 구조·동작 대조 참고 | LGPL-2.1 |
  | **FMOD SDK / Engine · FSBank** ([Download](https://www.fmod.com/download#fmodengine) · [FSBank API](https://fmod.com/docs/2.03/api/fsbank-api.html)) | 재생·디코딩 런타임, FSB5 리빌드(`fsbankcl.exe`) 및 C# 래퍼 | FMOD EULA / Qt LGPLv3 |
  | **FMOD Ex 4.44.64 legacy tools** ([Thread](https://qa.fmod.com/t/fmod-designer-fsbankex-has-been-made-public-fmod-ex-api-access-requests-here-only/23724)) | `fsbankexcl` 포맷 목록 및 FSB4 API 정의 확인 참고 | FMOD EULA (상업적 사용 불가) |
  | **QuickBMS** ([Website](https://aluigi.altervista.org/quickbms.htm) · [Mirror](https://github.com/LittleBigBug/QuickBMS)) | 리빌드 방법론 참고 | GPL-2.0-or-later |
  | **FMODSoundBankEditor** ([Repository](https://github.com/TheAdmiester/FMODSoundBankEditor)) | 공개된 리빌드 방식만 참고 (코드·자료 복사 없음) | 미표기 (참고 전용) |

  - <details>
    <summary><b>세부 구현 및 소스 매핑 상세 - 클릭하여 열기</b></summary>

    | 구성 요소 | 파생 파일 · 구현 세부 |
    | :--- | :--- |
    | **fsbext** | FSB1~4 헤더·샘플 헤더 배치는 v0.3.5 소스를 기준으로 삼고 0.3.8 미러를 대조했습니다. 파생 파일은 `src\Utilities.FsbCrypt.cs`(PermuteFsbByte는 fsbdec의 C# 이식)와 `src\AssetLoader.Parsing.cs`이며, 반복 패턴 기반 키 복원 자동 탐색 구현에도 아이디어를 참고했습니다. |
    | **guessfsb** | 64바이트 헤더 확인 후 전체 복호화 및 샘플 테이블 검증으로 후보 키를 채택하는 검증 방식을 참고했습니다(소스 코드 복사·이식 없음). |
    | **vgmstream (r2168)** | [Source Directory](https://github.com/vgmstream/vgmstream/tree/master/src/coding) 기준 GC-ADPCM 수식, VAG 플래그·니블 순서, CELT 프레임(0x17C30DF3, 512샘플), `src\meta\fsb.c`의 XBOX_IMA/FSB_IMA 분기, `src\coding\ima_decoder.c`, `src\meta\fsb5.c`의 코덱·샘플 테이블 및 메타데이터 청크(0x01/0x02/0x07)를 확인했습니다. |
    | **libcelt 0.6.1 / 0.11.0** | [celt.h](https://github.com/mumble-voip/celt-0.11.0/blob/master/libcelt/celt.h) 기준 LoadLibraryW + GetProcAddress로 DLL을 호출하며, celt_encoder_create / celt_encode / CELT_SET_BITRATE(6) / MAX_PACKET / 0.6.1의 optional_synthesis 인자 등 호출 규약을 확인했습니다. 실제 DLL은 vgmstream 동봉 빌드(celt_decode_0061, celt_mode_create_0110 export)를 사용합니다. 레거시 FSB3~4는 extra data(0x40/0x50)의 비트스트림 버전(0x80000009 = 0.6.1, 0x80000010 = 0.11.0)으로, FSB5는 페이로드 시험 판별로 버전을 선택합니다. |
    | **TwoLAME** | 업스트림 0.4.0 소스(`runtime\mp2\SOURCE\twolame-0.4.0-source.zip`)와 `win32\` 빌드 구성을 확인해 x86/x64 DLL을 빌드했으며([COPYING](https://github.com/njh/twolame/blob/main/COPYING)), twolame_init / twolame_set_* / twolame_encode_buffer_interleaved / twolame_encode_flush 호출 규약을 따릅니다. |
    | **LAME 3.100** | SMP Visual Studio 프로젝트를 참고해 x86/x64 DLL을 직접 빌드했습니다. |
    | **libvorbis / libogg** | `runtime\vorbis\x86`·`x64` DLL을 LoadLibraryExW + GetProcAddress로 동적 호출합니다. |
    | **libopus** | `src\Utilities.Opus.cs`가 `runtime\opus\x86`·`x64`의 `opus.dll`을 LoadLibraryW + GetProcAddress로 동적 호출합니다. x64 `opus.dll`은 FMOD FSBank 번들과 동일하며 사용자가 직접 준비해야 합니다. |
    | **LibAtrac9** | CSharp\LibAtrac9 소스를 `src\Atrac9\`에 복사해 포함하고 XML 문서 주석 보강과 잘린 슈퍼프레임 예외 처리를 추가했으며, `src\Utilities.At9.cs`에서 사용합니다. |
    | **NLayer** | 업스트림 3.0.1(82f7a92) 기준 `src\NLayer\` 소스를 포함하고 `Decoder\MpegFrame.cs`의 Layer II bitrate·channel 제한만 완화했습니다(`src\NLayer\LICENSE.txt`). |
    | **FFmpeg libavcodec / XMA** | `libavcodec\wmaprodec.c`, `wmaprodata.h` 및 `xma_parser.c`(2048바이트 패킷 분석)를 기준으로 `src\Utilities.Xma.cs`와 `src\Utilities.XmaTables.cs`를 구현했습니다. XMA 사용 기능(프레임당 512샘플, 디코드 플래그 0x10d6, 스트림당 1~2채널, XMA 패킷 헤더)만 이식했고 테이블 상수는 수정하지 않았습니다. |
    | **FMOD SDK · FSBank** | `runtime\fmod\native\x86`·`x64`의 `fmod.dll`, `fmodstudio.dll`이 재생·디코딩 런타임이며 `src\fmod_cs\`는 FMOD SDK 제공 래퍼입니다. `fsbankcl` 포맷 목록으로 FSB4/FSB5 지원 범위를 확인하고 FSB5 리빌드에 사용합니다(Qt6Core.dll, opus.dll, libfsbvorbis64.dll 사용, Qt6Gui/Network/Widgets.dll은 번들 동봉). 비공식 API 문서([FSBank_Init](https://bobthenameless.github.io/fmod-studio-docs/generated/FSBank_Init.html), [BUILDFLAGS](https://bobthenameless.github.io/fmod-studio-docs/generated/FSBANK_BUILDFLAGS.html))도 참고했습니다. |
    | **FMOD Ex 4.44.64** | `fsbankexcl` 포맷 목록과 `fsbank.h`의 FSB4 API 정의 확인용 참고 자료로만 사용했습니다. |

    </details>

- **🧪 검증 도구**

  | 도구 | 검증 내용 | 라이선스 · 파일 |
  | :--- | :--- | :--- |
  | **VGAudio** ([Repository](https://github.com/Thealexbarney/VGAudio)) | 과거 검증에서 VGAudio 디코딩 출력과 이 프로젝트의 ATRAC9 디코더 출력을 비교했으며 불일치 프레임이 없었습니다. | MIT (`LICENSES\VGAUDIO_LICENSE.txt`) |
  | **Fmod5Sharp** ([Repository](https://github.com/SamboyCoding/Fmod5Sharp)) | FSB5 IMA(코덱 ID 7)의 Xbox IMA·FSB IMA 레이아웃을 확인하고, 테스트 bank(`xbox_imaad.fsb`, `imaadpcm_short.fsb`, `imaadpcm_long.fsb`)로 디코드·재인코딩 결과를 대조했습니다. | MIT (`LICENSES\FMOD5SHARP_LICENSE.txt`) |
  | **vgmstream-cli r2168** ([Releases](https://github.com/vgmstream/vgmstream/releases)) | CELT 0.6.1과 FSB3~4 Ogg 디코딩 결과 교차 검증에 사용했습니다. `vgmstream\vgmstream-cli.exe`를 실행 파일 옆에 두면 레거시 FSB3~4 Ogg/CELT 런타임 폴백으로도 동작합니다. | ISC (`LICENSES\VGMSTREAM_LICENSE.txt`) |

- **📖 문서 · 참고 자료**

  | 자료 | 참고 내용 | 링크 |
  | :--- | :--- | :--- |
  | **FMOD / Existing FSB4 → FSB5** | FSB4와 FSB5의 세대 차이 파악 | [Thread](https://qa.fmod.com/t/existing-fsb4-fsb5/22972) |
  | **RE Wiki / FMOD Audio FSB** | FSB 컨테이너 구조 확인 기준 | [Wiki](https://rewiki.miraheze.org/wiki/FMOD_Audio_FSB) |
  | **Imagisphere / Filetype:FMOD Soundbank** | 리빌드 후에도 컨테이너 구조를 유지해야 하는 이유 확인 | [Wiki](https://wiki.imagisphere.me/Filetype:FMOD_Soundbank) |
  | **Sound Modding 가이드** | 동일 포맷 유지, 원본 이하 크기, 인덱스 유지 리빌드 방법론 참고 | [Guide](https://unofficial-modding-guide.com/posts/soundmodding/) |