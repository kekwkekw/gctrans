# GCMod 7.4.0 — 핵심 UI·플레이 안내

기존 7.3.2와 7.2.1에서 `GCMod-7.4.0-ko-update.zip` 하나로 직접 업데이트할 수 있다.
최신 DLL과 전체 runtime 번역 데이터를 포함하며 중간 버전은 필요하지 않다.
신규 설치나 로더·Utility·한국어 폰트가 없는 환경에는 전체 설치본을 사용한다.

게임 종료 후 기존 GCMod 폴더와 cfg를 외부에 백업하고, ZIP의
`BepInEx/plugins/GCMod/` 내용을 같은 위치에 덮어쓴다. **기존 cfg는 보존한다.**
cfg가 없을 때만 기본 cfg를 복사한다. 기존 CDN/offline·사용자 경로도 유지된다.
확장 이미지에는 새 DLL이 필요하며 DLL은 번역 데이터 자동 갱신 대상이 아니다.

핵심 UI 19개와 수집 활동 배너 1개, 일반 플레이 안내 82개, 현재/예정 이벤트 안내 7개를
반영했다. `Text_Do`, `Text_I`는 실제 30×30 Sprite로 보정했다. Novel·Names·Master·UI
텍스트 정본은 이 작업에서 변경하지 않았다.

기존 v1 199개를 유지하면서 새 DLL은 v2의 289개 exact 경로를 읽는다. 고유 PNG는
288개, 105,452,907 bytes다. 우선 키 31개만 먼저 준비하고 나머지는 화면에서 요청한다.
worker 4개·대기 128개·압축 메모리 16MiB·디코드 RGBA 추정 64MiB·관리 디스크 1GiB로
제한하며 사용 중 이미지를 보호한다. 늦게 도착한 이전 페이지가 현재 페이지를 덮지 않는다.

신규 제작 90개는 원본/최종 대조, 문안·수치·작은 UI, 편집 범위 밖 RGBA와 전체 alpha를
확인했다. 큰 캡션은 built-in image_gen, 작은 UI와 원본 보존은 코드 합성으로 처리했다.
책 표지·고정 기호·예시 이름·성우 credit·물체에 가려진 작은 문구 조각의 보존 사유를 기록했다.

전체 회귀 검사(Python 177개와 .NET 6개 프로젝트), Release 빌드와 저장소 패키지 검사에
통과했다. 실제 게임에서는 최종 DLL/289개 인덱스로 던전 6페이지·퀘스트 1페이지와 재방문을
확인했다. 전체 89개 안내와 핵심 연출 19개를 전수 실기한 결과는 아니다.
[상세 검증 범위](IMAGE_LOADER_74_VALIDATION_KO.md)를 따른다.

공식 7.3.2 full ZIP을 파일별 검증한 격리 설치본에서 기본 cfg와 BOM·CRLF·offline·
사용자 키가 있는 cfg 두 경우를 검사했다. 최신 runtime 전체 적용, cfg bytes와 기존
로더·Utility·폰트 보존, 원래 파일 집합·bytes로 롤백을 확인했다. 7.2.1 직접 업데이트도
같은 방식으로 검증했다. 파일 설치 검사는 게임 실행 검사와 구분한다.
[7.3.2 직접 업데이트 영수증](validation/upgrade-7.3.2-to-7.4.0.json)을 제공한다.

공식 CDN은 `https://raw.githubusercontent.com/kekwkekw/gctrans/main`이다. 기존 7.3.2
DLL도 v1 핵심 목록 199개를 계속 읽지만, 확장 안내를 사용하려면 7.4.0 DLL을 설치해야 한다.
이전 offline 시험용 설정을 사용했다면 자동 갱신을 위해 CDN과 사용자 경로를 확인한다.
실제 게임 시험 후 기존 DLL과 사용자 설정 전체를 복원했으며 영구 설치는 수행하지 않았다.

full·update·소스/고지 ZIP, 설치 안내와 파일 SHA는
[7.4.0 릴리스](https://github.com/kekwkekw/gctrans/releases/tag/v7.4.0)에서 제공한다.
공식 배포 파일 구성과 최종 검증 결과는 릴리스의 `release-verification.json`을 따른다.
