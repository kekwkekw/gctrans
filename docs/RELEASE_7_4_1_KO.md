# GCMod 7.4.1 — 한국어 폰트 글리프 보완 및 Master 정비

기존 7.4.0·7.3.2·7.2.1에서 `GCMod-7.4.1-ko-update.zip` 하나로 직접 업데이트할 수 있다.
이번 업데이트 ZIP은 최신 DLL과 전체 runtime 번역 데이터뿐 아니라 **갱신된 한국어 폰트 번들(`fonts/RHR_Medium_GFSAFE_ADH.bundle`)까지 포함**한다(`public-font-update`).
신규 설치나 로더·Utility가 없는 환경에는 전체 설치본(`GCMod-7.4.1-ko-full-win-x64.zip`)을 사용한다.

게임 종료 후 기존 GCMod 폴더와 cfg를 외부에 백업하고, ZIP의
`BepInEx/plugins/GCMod/` 내용을 같은 위치에 덮어쓴다. **기존 cfg는 보존한다.**
cfg가 없을 때만 기본 cfg를 복사한다. 기존 CDN/offline·사용자 경로·대화창 설정도 유지된다.
DLL과 폰트 번들은 번역 데이터 자동 갱신 대상이 아니므로 이번 ZIP으로 직접 덮어써야 반영된다.

## 주요 변경 사항

- **한국어 TMP 폰트 글리프 전면 보완 (`RHR_Medium_GFSAFE_ADH.bundle`)**:
  - 기존 폰트 번들은 4096×4096 아틀라스(`PointSize 90 / Padding 9`)에 과거 코퍼스 기준 1,638자만 정적으로 수록돼 있어 KS X 1001 755자와 현재 번역 본문의 70자(140개 파일, 189회 — `22003701.json`의 `륙`, UI 튜토리얼 건너뛰기의 `뜁`, Master 보스명의 `옭` 등)가 게임에서 `□`로 깨지는 문제가 있었다.
  - 동일 원본 서체(`Resource Han Rounded KR Medium 0.990`)를 Unity `6000.3.8f1`에서 단일 4096×4096 `Alpha8` Static SDFAA 아틀라스(`PointSize 70 / Padding 7 / _GradientScale 8.0`)로 재빌드해 **총 2,438자**(KS X 1001 2,350자 전체 + 코퍼스/기존 번들 비-KSX 음절 37자 + 현대 호환 자모 51자)를 수록했다.
  - 기존과 동일한 4096×4096 단일 텍스처(VRAM 16 MB, 증가 0)와 `GFSAFE_ADH` FaceInfo 비율(`ascent 0.88em`, `descent -0.12em`, `lineHeight 40/29em`, 전 글리프 0.02em 안전 여유 이내)을 유지하며, 원본 TTF는 번들에 포함하지 않는다.
  - 새 번들 SHA-256: `402a0b490a838d2ce4515f096b70884ef44eb72df8c01d2343824fa4798915cc` (`5,381,868` bytes).
- **Master 번역 외국어 토큰 누출 10건 정비 (`translations/ko/master.json`)**:
  - `mUnitWords.ml_word[]` 3건과 `mSubunitWords.ml_word[]` 7건에 잔존하던 베트남어·키릴 문자·아랍어 물음표 오염 문구를 원문에 맞게 한국어로 교정하고 manifest/인덱스를 재빌드했다.
- **런타임 버전 메타데이터·테스트·검증 도구 정비**:
  - `MyPluginInfo.cs`, `AssemblyInfo.cs`, `Plugin.cs`의 버전을 `7.4.1` / `7.4.1.0`으로 일치시켜 DLL 파일 버전과 로그 버전 불일치를 해소했다.
  - `tests/DialogueSettingsTests`의 `ImagePatch` 어댑터 누락으로 인한 컴파일 오류를 수정했다.
  - `tools/check_font_glyphs.py`를 추가해 폰트 커버리지·`GFSAFE_ADH` 지표·NFD 자모·외국어 누출을 자동 검증하도록 했고, `tools/gcmod_release.py`와 `tools/assemble_release.py`가 폰트 갱신 업데이트(`public-font-update`) 및 전체 설치본 폰트 교체를 지원하도록 확장했다.

## 검증 범위

- 전체 회귀 검사(Python 218개와 .NET 9개 프로젝트), `check_font_glyphs.py --check-foreign-leaks` (`missing_corpus_count: 0`, `missing_ksx1001_count: 0`, `foreign_leak_count: 0`), Release 빌드(`FileVersion 7.4.1.0`, 오류 0)와 패키지 검증에 통과했다.
- 공식 7.4.0 전체 설치 ZIP의 모든 파일을 검증한 격리 설치본에서 기본 cfg와 BOM·CRLF·offline·사용자 키가 있는 cfg 두 경우로 **직접 업데이트·새 폰트 번들 및 최신 runtime 적용·cfg 바이트 보존·로더/Utility 보존·원래 파일 집합과 바이트로 롤백**을 확인했다([7.4.0 직접 업데이트 영수증](validation/upgrade-7.4.0-to-7.4.1.json)).
- 파일 설치·롤백 검사는 게임 실행 검사와 구분한다. 7.4.0의 핵심 UI·플레이 안내 289개 이미지 구성([7.4.0 안내](RELEASE_7_4_0_KO.md))은 그대로 유지한다.

full·update·소스/고지 ZIP, 설치 안내와 파일 SHA는
[7.4.1 릴리스](https://github.com/kekwkekw/gctrans/releases/tag/v7.4.1)에서 제공한다.
공식 배포 파일 구성과 최종 검증 결과는 릴리스의 `release-verification.json`을 따른다.
