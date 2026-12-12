# Girls’ Creation 한국어 패치 · GCCanvas

**[GCCanvas 1.0.0 설치 파일 다운로드](https://github.com/kekwkekw/gctrans/releases/tag/gccanvas-v1.0.0)** · [설치 및 데이터 채널 운영 문서](https://github.com/kekwkekw/gctrans/blob/main/docs/GCCANVAS_RC_KO.md)

Girls’ Creation Windows x64용 한국어 모드입니다. GCMod 7.3.2에서 바로 이관할 수 있습니다. 7.4.x를 먼저 설치할 필요가 없습니다.

## 설치 파일 선택

| 지금 사용하는 환경 | 받을 파일 |
|---|---|
| 로더가 없는 첫 설치 | `GCCanvas-1.0.0-full-win-x64.zip` |
| GCMod 7.1.0, 7.2.0~7.2.1, 7.3.0~7.3.2, 7.4.0~7.4.1 | `GCCanvas-1.0.0-migrate-win-x64.zip` |
| GCCanvas 1.0.0-rc.5 또는 1.0.0 복구 설치 | `GCCanvas-1.0.0-update-win-x64.zip` |

1. 게임을 완전히 종료하고 해당 ZIP 전체를 게임 폴더 밖의 새 폴더에 풉니다. GitHub의 Source code 파일은 개발용입니다.
2. `Setup.exe`를 실행해 게임의 `GC.exe`를 선택합니다. ‘예’를 누르고 변경 내역을 확인합니다.
3. 평소 사용하던 런처로 시작합니다. 설치가 중단됐거나 이전 상태로 돌아가려면 게임을 종료하고 같은 설치기에서 ‘아니요’를 선택하세요.

기존 설정과 번역 파일, 다른 모드가 사용할 수 있는 Utility는 보존합니다. 이전 DLL은 게임 폴더의 `.GCCanvas-recovery`에 보관하므로 복구가 필요하면 이 폴더를 유지하세요. 인식되지 않는 DLL이나 개인용 CDN 설정이 감지되면 자동 이관이 중단됩니다. ZIP에 포함된 `INSTALL_KO.txt`를 확인하세요.

## 주요 변경

- F2로 이번 실행의 한국어와 일본어를 전환합니다. 시나리오 본문·선택지·로그와 장비·스킬 설명, 용어 사전, 지원 이미지를 함께 갱신합니다.
- CG에서 휠 위·아래로 확대·축소하고 확대 상태에서 왼쪽 버튼을 누른 채 끌어 이동합니다. Space와 A는 게임 기본 동작을 유지합니다. F12로 화면을 저장합니다.
- 시나리오 1,978편, UI 14,093개, Names 1,105개, Master 68개 테이블, 이미지 표시 대상 289개가 포함됩니다.
- 기본 설정에서 번역 데이터는 별도 채널에서 확인하고 검증된 판본을 사용합니다. DLL과 폰트는 설치 파일로 갱신하세요. GCMod 7.3.2의 기존 CDN은 유지됩니다.

지원 범위는 번역 데이터에 포함된 항목입니다. 일부 원문 표기나 미번역 이미지가 남을 수 있습니다. 신규 설치에는 별도 Utility가 필요하지 않습니다.

## 작업 흐름

```text
게임 원문 수집 → current Names·Knowledge로 문맥 준비
             → Codex 초벌·지식 후보 → ChatGPT PRO 의미검수
             → 승인 위치만 적용 → UI export·package 검사 → GitHub 배포
```

Novel·Master·UI는 기존 파일 구조를 유지합니다. 통합 corpus는 서로 다른 위치의 번역을 함께
조회·검수하는 도구이며, 같은 일본어를 무조건 같은 한국어로 치환하지 않습니다.
Knowledge는 명시된 scope 안에서 사용하고, 과거 원장과 변경 이력은 정상 번역 입력에서 제외합니다.
새 Novel 본문에는 34 UTF-16칸 × 최대 3줄과 태그·변수 보호 규칙을 적용합니다.

| 살펴볼 내용 | 진입점 |
|---|---|
| 전체 운영·역할·신규 Novel 번역 | [OPERATOR_KO.md](docs/OPERATOR_KO.md) |
| corpus 교정·Knowledge 변경·줄배치 규칙 | [CORPUS_WORKFLOW_KO.md](docs/CORPUS_WORKFLOW_KO.md) |
| Master/UI 수집·검수·적용 | [TRANSLATION_PIPELINE_KO.md](docs/TRANSLATION_PIPELINE_KO.md) |
| 전 자산 crawler와 남은 범위 | [CRAWLER_ALL_ASSETS_KO.md](docs/CRAWLER_ALL_ASSETS_KO.md) |
| 독립판 빌드·이관 | [GCCanvas](https://github.com/kekwkekw/gctrans/blob/main/docs/GCCANVAS_RC_KO.md) |
| 전체 문서·현재와 과거 자료 구분 | [문서 안내](docs/INDEX.md) |

## 저장소 구조

| 경로 | 역할 |
|---|---|
| `translations/ko/` | 게임이 읽는 Novel·Names·Master·UI·이미지 및 UI 작성 원본 |
| `translation/` | current Knowledge, 콘텐츠 HOLD와 번역 정책 |
| `tools/`, `scripts/`, `contracts/`, `tests/` | 수집·검수·반영·패키지 도구와 회귀 검사 |
| `source/GCMod.Candidate/`, `candidate/` | 이전 GCMod 소스 및 버전별 DLL·cfg |
| `source/GCCanvas/`, `tools/canvas/` | 독립판 런타임과 채널·설치기 도구 |
| `knowledge-layer/provenance/` | 승인 변경의 이전·이후 값과 정책 해소 이력. 번역 입력 아님 |
| `staging/` | [미해결 검수·후속 근거](staging/README.md) |
| `work/`, `source-state/`, `private-source-cache/`, `source-out/` | 로컬 작업·원문·캐시. 공개 저장소 밖에서 관리 |

현재 권장 런타임은 GCCanvas입니다. GCMod 6.1 지원은 종료됐으며 6.1에서의 직접 이관은 지원하지 않습니다. [과거 소스와 데이터](docs/HISTORY_INDEX_KO.md) · [출처와 라이선스](docs/UPSTREAM_ATTRIBUTION_KO.md)

## 현재 범위와 한계

2026-12-07 이 tree 기준: Novel 사전 1,978개, Master exact 35,468개, UI exact 14,065개,
이미지 매핑 289개(고유 PNG 288개), current Knowledge 3,535개입니다. UI 수에는 유한 숫자·시간 범위에서 생성한
exact도 포함합니다. 파일·키 수는 전편 신규 번역량이나 전수 의미검수·실기 완료 수가 아닙니다.

통합 corpus 정비와 볼칸 표기 정책은 완료했고 이후 변경은 증분 검수합니다.
**Crawler 보완 캠페인은 완료**했습니다. 전 자산 선택·취득·추출, raw·실패 근거 보존,
텍스트 재조사와 coverage 측정을 갖췄습니다. 미해석 객체·서식·크레딧·전투 실기는
[종료 기록과 재개 조건](docs/CRAWLER_CLOSEOUT_20261103_KO.md)에 남겼습니다.
원문 전체가 영문 표기인 Master·UI는 대소문자·공백·변수까지 원문 그대로 유지합니다.
[96개 정리와 재유입 방지 정책](docs/UI_ENGLISH_AUDIT_20261119.md)을 적용했으며, 전체 완역이나 모든 에셋의 해석 성공을 뜻하지 않습니다.

[지원 범위](docs/SUPPORT_SCOPE_KO.md) · [재현](docs/REPRODUCE_KO.md) ·
[현재 자료와 과거 기록](docs/HISTORY_INDEX_KO.md)

## 라이선스

Copyright (c) 2026 kekwkekw. 이 저장소의 자체 코드·도구·스크립트 및 독자 작성 번역 데이터는 **AGPL-3.0-only**로 제공합니다. [LICENSE](LICENSE)를 참고하세요.
게임 원문·고유 명칭 및 가공 UI 이미지의 원작 권리는 각 게임 권리자에게 있으며, 이 저장소의 오픈소스 라이선스로 재허가하지 않습니다.
원본 GCMod (MIT, Copyright 2024 Jitsu) 등 외부 구성요소의 저작권과 라이선스는 [THIRD_PARTY_LICENSES/GCMod-upstream-LICENSE](THIRD_PARTY_LICENSES/GCMod-upstream-LICENSE) 및 [출처와 라이선스](docs/UPSTREAM_ATTRIBUTION_KO.md)에 보존합니다.
