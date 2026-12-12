# GCCanvas 독립판 실기 후보

Windows x64용 1.0.0-rc.5 개발 기록이다. 커뮤니티 배포본은 **GCMod 7.3.2**다. 7.4.x는 내부 검증본이다. main 병합만으로 현재 사용자의 설치나 CDN을 전환하지 않는다. 이 문서의 절차는 공개 릴리스, 실게임 실행, CDN 변경을 수행하지 않는다.

## 구조와 경계

- [제품 명세](../source/GCCanvas/product.json)에서 GCCanvas.dll의 식별자와 버전, 배포 주소, 번들 해시를 정한다. BepInEx GUID는 `io.github.kekwkekw.gccanvas`이며 Harmony 소유자는 GUID와 모듈명으로 구분한다. GCMod와 동시에 로드하지 않는다.
- Core는 BepInEx 수명과 설정, Patches는 게임 어댑터, Services는 표시 상태와 데이터·폰트·알림을 담당한다. 이전 GCMod에서 이어받은 코드와 번역의 출처는 [기존 고지](UPSTREAM_ATTRIBUTION_KO.md) 및 라이선스를 유지한다. 7.x 소스는 비교·복구용으로 남아 있으며 독립판의 빌드 입력에 섞이지 않는다.
- FontService는 메인 스레드에서 TMP 번들을 열고 자신이 등록한 폴백만 제거한다. 폰트가 준비되기 전에는 원문 표시를 유지한다. NotificationService는 입력을 가로채지 않는 자체 표시창을 사용하며 F12 캡처 중 숨는다. 폰트 로드가 실패하면 로그를 우선 확인한다.
- F2는 세션 전환, 설정의 언어는 저장 기본값이다. 장비·스킬 등은 표시 시점의 원문을 유지한다. 휠 위와 아래는 CG 확대와 축소, 왼쪽 드래그는 이동이다. 클릭만 한 경우 진행을 보존한다. Space와 A는 게임에 맡긴다.
- [설치 안내](../tools/canvas/INSTALL_KO.txt)와 [이관 코드](../tools/canvas/setup/Preferences.cs)를 따른다. 이전 설정은 유지하고 새 설정은 BepInEx/config/io.github.kekwkekw.gccanvas.cfg에 기록한다. 이전의 폐기 키는 이관하지 않는다. 개인 번역은 사용자가 지정한 절대 경로 아래 ko를 읽기 전용으로 유지하며 누락된 텍스트를 공식 자료와 혼합하지 않는다. 수정한 구 폰트 경로는 유지하므로 구 폴더를 수동 삭제하지 않는다.

## 재현

Windows x64, Python 3, .NET SDK 9, 기존 프로젝트의 .NET 6 참조 팩과 게임 interop, .NET Framework 4.x가 필요하다. 설치 사용자는 SDK나 Python을 준비할 필요가 없다. 아래 명령은 저장소 루트에서 실행한다. [기준 해시](../tools/canvas/baselines.json)에 맞는 두 ZIP과 로컬 참조 경로를 지정한다. 출력은 각각 새 경로를 사용한다.

- GC_COMMUNITY_ZIP은 7.3.2 전체 ZIP이다. CDN 호환 검사와 이관 중단 복구의 기준이다. v7.3.2 태그와 해당 Git 개체가 필요하다.
- GC_BASE_ZIP은 내부 7.4.1 전체 ZIP이다. 설치기에 필요한 로더, 보완한 폰트와 고지의 공급원으로만 쓴다. 7.3.2와 동일한 BepInEx.Core.dll을 사용한다. 구 DLL, Utility와 구 번역을 독립판에 묶지 않는다.
- GC_GAME_DEPENDENCY_ROOT는 게임의 참조용 루트다. 공개 CI에는 이 경로나 게임 파일을 제공하지 않는다.

~~~powershell
python tools/canvas/product.py --check
dotnet build source/GCCanvas -c Release
python tools/canvas/regression.py
python tools/canvas/edition.py ../canvas-data --phase bridge --snapshot "$env:GC_COMMUNITY_ZIP"
python tools/canvas/verify_channel.py "$env:GC_COMMUNITY_ZIP"
python tools/canvas/verify_legacy.py "$env:GC_COMMUNITY_ZIP" --live
python tools/canvas/package.py ../canvas-full ../canvas-data "$env:GC_BASE_ZIP" full
python tools/canvas/package.py ../canvas-migrate ../canvas-data "$env:GC_BASE_ZIP" migrate
python tools/canvas/package.py ../canvas-update ../canvas-data "$env:GC_BASE_ZIP" update
python tools/canvas/verify_archive.py ../canvas-full ../canvas-migrate ../canvas-update
python tools/canvas/verify_update.py ../canvas-full ../canvas-update
python tools/canvas/package.py ../canvas-fault ../canvas-data "$env:GC_BASE_ZIP" migrate --test-faults
python tools/canvas/verify_recovery.py "$env:GC_COMMUNITY_ZIP" ../canvas-fault ../canvas-migrate
~~~

이관판은 7.1.0, 7.2.0, 7.2.1, 7.3.0, 7.3.1, 7.3.2와 내부 7.4.0, 7.4.1의 알려진 DLL을 검사한다. R2 개발판은 별도 보관한 파일을 `--internal-baseline <R2 DLL 경로>`로 지정한 내부 이관판만 허용한다. main의 candidate/GCMod.dll은 R2가 아니다. 테스트 중단 기능은 `--test-faults` 전용이며 배포 ZIP을 생성하지 않는다. 두 옵션 모두 안정판 빌드에서 거부한다. update는 기존 GCCanvas 전용이다. 향후 다른 빌드에서 올 때 baselines.json의 upgrades에 지원할 이전 GCCanvas 해시를 등록하고 업데이트와 복구를 다시 검증한다.

다중 버전 재현 시 별도 시험 디렉터리의 각 하위 폴더에 해당 배포본을 풀고 0바이트 GC.exe를 둔다. 신규 설치용 fresh 폴더에는 0바이트 GC.exe만 둔다. `python tools/canvas/verify_setup.py <시험디렉터리> ../canvas-migrate ../canvas-full`은 plan, apply, 변경한 설정 보존, 재설치, 복구 두 번을 확인한다. 실제 게임 폴더에는 이 시험을 실행하지 않는다.

## 독립 CI와 최종 감사

[Windows 워크플로](../.github/workflows/gccanvas.yml)는 PR과 main에서 `python tools/canvas/regression.py --portable`을 실행한다. 읽기 권한만 사용하며 릴리스와 CDN 쓰기 단계는 없다. 7.x 운영본 내보내기에서 GCCanvas 경로를 제외하고 GCMod.dll만 허용한다. 기존 7.x 워크플로와 런타임, 번역 원본은 유지한다.

- 런타임 프로젝트 9개가 실제 제품 코드를 직접 참조한다. 실행 중 기존 GCMod 테스트를 치환하지 않는다. 로컬 BepInEx.Core를 사용하는 설정 통합 시험만 공개 검사에서 제외한다. 별도로 판본·설정 이관 검사와 실제 설치기를 컴파일한 최소 설치·복구 시험이 있다.
- F2는 원문과 표시값을 분리한다. 시나리오와 선택지는 원래 객체와 콜백을 보존한다. 용어 사전에서는 정렬과 색인, 선택 위치, 후리가나 복원 및 화면 해제를 함께 확인한다. 새 표시 형식은 원문 소유자와 번역 범위를 먼저 확인한다.
- Git 체크아웃 여부에 따라 달라지는 디버그 정보를 제외했다. 검증한 RC5와 로컬 재빌드의 DLL SHA-256은 `f22b933be59c990a0c96281ad2a06be9369460bb095d47f08f0452508f304f3d`다.
- 제품 정보를 수정할 때는 `python tools/canvas/product.py`로 식별자를 생성한다. 새 소스의 Release 빌드와 DLL을 대조한 뒤 `python tools/canvas/product.py --record-build`로 파일 해시를 기록하고 회귀 검사를 실행한다. [기록](../tools/canvas/artifacts.json)은 파일 변경 탐지용이다. 공개 CI는 게임 의존성이 필요한 전체 런타임을 다시 빌드하지 않는다.
- 7.3.2에서는 빈 잠금 파일 외에 손상된 패키지가 남긴 파일이 없는지 검사한다. 구 DLL 비활성화 직후와 마지막 파일 적용 직후에 강제 종료하고 파일 해시를 원본과 대조한다. update 시험은 같은 버전의 누락·변조 자료 복구와 설정 보존, 재실행, 원상 복구를 다룬다.

## 데이터 채널

현재 작성 루트는 translations/ko로 유지한다. 전환 시 검수 도구의 작성 루트를 content/ko로 함께 옮긴 후 이전 경로에는 호환 산출물만 제공한다. 전환 전에는 원본 경로에 내보내기 결과를 덮어쓰지 않는다.

- sequence 0은 오프라인 검증판이다. rc 빌드는 사용자의 stable 설정을 보존하고 원격 요청을 끈다. 실제 채널을 사용하려면 정식 빌드 및 별도 발행 검증이 필요하다.
- 발행 준비 시 edition.py에 `--root content/ko --commit <40자 커밋> --sequence <증가하는 양수>`를 지정한다. 선택한 Git 커밋의 content/ko 파일과 바이트가 일치해야 한다. 인벤토리와 고정 커밋 자료를 먼저 검증한 뒤 마지막으로 data-stable의 v1/ko.json을 공개한다. 같은 순번을 재사용하지 않는다. 복구도 더 높은 순번으로 발행한다.
- RC5의 [추가 UI 28건](../tools/canvas/preview-ui.json)은 로컬 시험 판본에만 포함한다. 같은 키의 충돌은 거부한다. 정식 전환 전에는 이 항목을 새 정식 작성 원본에 반영하고 대조한 뒤 미리보기 목록을 비운다.
- `verify_legacy.py`는 7.3.2 태그의 원래 캐시 코드를 사용한다. ZIP에서 임시 캐시를 만들고 시작 시 Names, Master, UI, 이미지 자료를 받은 뒤 바뀐 시나리오를 열어 전체 의미 해시를 대조한다. 기본값은 로컬 응답이다. `--live`는 기본 CDN을 읽기만 하며 해당 main과 같은 소스에서 실행한다.
- bridge는 7.3.2의 manifest 형식에 최신 승인 문장과 현재 제공 중인 v1 이미지 목록을 묶는다. 7.3.2 ZIP의 179개로 되돌리지 않고 CDN의 199개를 유지한다. v2 전용 색인은 호환본에서 제외한다. v1 목록을 수정하면 7.3.2 호환성 검증 후 기준 해시를 갱신한다. 마지막 bridge의 legacy.zip과 체크섬을 보존하고 frozen은 이 ZIP을 snapshot으로 사용한다. closed는 새 형식만 내보낸다. 도구는 원격에 푸시하거나 기존 트리를 삭제하지 않는다.
- D+30 동결과 D+90 종료는 운영 제안이다. 배포 전 구버전에서 채널 장애 시 동작과 이전 URL 유지를 확인하고 일정을 확정한다.

## 실기 수정 이력

- RC2부터 IL2CPP가 제공하는 번들 비동기 요청을 사용하고 메인 스레드에서 완료를 확인한다. 실제 게임에서 기존 폰트 로드 API가 MissingMethodException을 일으켰다.
- RC3부터 로딩 팁의 제목과 본문은 해당 테이블과 필드로 조회한다. 전역 조회로 확정할 수 없는 필드도 검사한다.
- RC4부터 시나리오 본문은 소유 창의 파서에서 원문을 보존한다. 선택지 뒤 대사가 원문으로 돌아가지 않던 문제를 수정했다. 같은 창의 표시값과 요청값이 다르고 캐시만 일치하면 다시 그린다.
- RC5에서 용어 사전의 색인과 목록을 언어별로 갱신한다. 화면을 닫을 때 보관한 목록을 해제한다.

## 실기 순서

1. 게임 종료 후 기존 상태와 백업을 확인하고 내부 이관판으로 전환한다. 로그에서 GCCanvas 단일 로드, 폰트 등록, 판본, 실제 적용 건수와 오류를 확인한다.
2. 시나리오 본문·화자·루비·선택지·로그를 먼저 본다. 같은 화면에서 F2 왕복 후 장비·스킬·도움말·옵션 화면 및 이미지 재사용을 확인한다. 사전에서 중간 항목을 선택해 후리가나, 색인과 선택 유지를 양쪽 언어로 확인한다.
3. 확대 화면의 느린 드래그, 정지 클릭, 휠과 로그 충돌, Space와 A, F12 결과와 알림, FPS와 설정 저장·재실행을 확인한다.
4. 별도 신규 환경에서 Utility 없이 표시를 확인하고, 기존 Utility를 쓰는 타 플러그인과의 공존을 확인한다. 복구 시 구 DLL과 설정 해시를 대조한다. 게임 내 성공 근거는 설치기 검사와 따로 남긴다.
