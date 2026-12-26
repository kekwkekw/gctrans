# GCCanvas 한국어 글꼴

PC는 `RHR_Medium_GFSAFE_ADH.bundle`을 패키지에 넣고 Android는 `rhr-medium-android`를 DLL 리소스로 넣는다. 두 파일은 서로 다른 TMP 정적 아틀라스다. 공통 문자표 `hangul.txt`에는 한글 음절 2,803자와 호환 자모 51자가 한 번씩 들어 있다. UTF-8 BOM, 구분자, 끝 개행을 넣지 않는다. 라이선스는 [Resource Han Rounded OFL](ResourceHanRounded-OFL.txt)을 참고한다.

저장소 루트에서 아래 명령으로 현재 번역의 최종 표시값을 검사한다.

```powershell
python -B -S -X utf8 tools/canvas/glyph_preflight.py
```

두 번들과 문자표의 SHA-256을 대조한 뒤 Names, Master, UI, Novel에서 한글 음절과 자모를 검사한다. 원문 키와 이미지, 한글 이외 문자는 범위 밖이다. 분해된 자모를 자동으로 합치지 않는다. 누락은 파일명, 필드, 원문 키의 UTF-8 SHA-256, 글자, 코드 포인트와 출현 횟수로 식별한다. 누락 시 종료 코드 2를 반환한다. 검증된 입력이 바뀌면 검사도 실패한다.

번역 검증, 판 생성, PC 패키징에서도 미수록 한글을 차단한다. Android 빌드는 내장할 번들의 해시를 별도로 검증한다. 설치된 이전 런타임의 글꼴은 번역 데이터 갱신으로 교체되지 않는다.

## 글꼴 교체 시

1. 양쪽 TMP 문자표의 코드 포인트, 연결된 글리프와 아틀라스 영역을 검사한다. 공통 문자표와 일치하고 기존 글자가 유지되는지 확인한다.
2. 검증을 마친 번들과 문자표의 해시를 `tools/canvas/glyph_preflight.py`, PC 제품 설정과 설치기 허용 목록, Android 프로젝트와 시드 잠금 파일에 반영한다. 기존 설치본의 업그레이드 허용 해시는 유지한다.
3. 검증기 테스트와 번역 검사를 실행한다. 새로 패키징한 PC 글꼴 및 Android DLL 내장 글꼴을 원본과 대조하고 실제 화면에서 줄바꿈과 글자 모양을 확인한다.
