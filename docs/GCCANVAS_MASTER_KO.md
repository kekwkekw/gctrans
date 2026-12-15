# GCCanvas Master 번역과 표시 검증

## 원칙

게임의 Master 레코드와 일본어 표시 원문을 유지한다. 한국어 표시는 원래 필드가 알려진 시점에 준비하고, 언어 전환 시 원문으로부터 다시 그린다. 조립된 한국어를 일본어로 역번역하지 않는다. 계정 상태, 게임의 전투 계산, 원본 언어 배열을 수정하지 않는다.

7.x는 데이터를 로드하면서 필드를 바꿨기 때문에 이후 게임 내부의 조립 과정에도 번역이 적용됐다. 반면 런타임 전환 시에는 이미 덮인 원문을 복원하기 어려웠다. GCCanvas 1.0.0은 원문을 보존했지만 표시할 때 이미 합쳐진 필드의 경계를 잃는 경우가 있었다. 이 때문에 필드 조회 검사와 조립 후 표시 검사를 따로 수행한다.

## 데이터가 지나가는 경로

| 단계 | 책임 | 실패 시 동작 |
|---|---|---|
| [MasterDataTranslator](../source/GCCanvas/Services/MasterDataTranslator.cs) | 활성 테이블의 필드와 충돌 없는 원문 인덱스를 사전 버전별로 구성 | 같은 원문이 서로 다른 한국어를 가리키면 일반 조회를 보류 |
| [MasterComposition](../source/GCCanvas/Services/MasterComposition.cs) | 결합에 참여하는 두 필드와 경계를 보존. 조합 전체를 사전으로 생성하지 않음 | 완전한 두 필드를 찾지 못하거나 분할 결과가 충돌하면 추측하지 않음 |
| [절기 설명](../source/GCCanvas/Patches/UltimateDescriptionPatch.cs) | 전투와 캐릭터 미리보기에서 공유하는 GetUltimateDescription에 전달된 두 스킬과 레벨, 도움말 옵션을 사용 | 한쪽만 번역 가능한 경우 두 레코드의 부분 조립을 생략 |
| [동적 인수](../source/GCCanvas/Patches/SkillArgumentPatch.cs) | 한국어 계산 중에만 내포된 스킬·오브젝트·보스 명칭을 조회 | 서로 다른 후보가 존재하면 해당 인수를 그대로 유지 |
| [DisplayTemplates](../source/GCCanvas/Services/DisplayTemplates.cs) | 미리 생성된 문자열은 완전한 형식과 슬롯 단위로 대조. 도움말의 유무와 양쪽의 서로 다른 수치를 보존 | 모호한 템플릿과 미확인 이름은 대체하지 않음 |
| [MasterBindings](../source/GCCanvas/Patches/MasterBindings.cs) | 필드 식별자가 빠진 표시값에서 실제 소유 컴포넌트와 텍스트 필드를 확인. 전투 효과의 색상과 수치만 원본에서 보존 | 같은 부모의 다른 텍스트나 재사용된 셀에는 이전 역할을 강제하지 않음 |
| [TypedItemPatch](../source/GCCanvas/Patches/TypedItemPatch.cs) | 행과 이름 라벨을 확인하고 원문 이름을 해당 ItemType의 테이블에서 조회 | 이름·접미사·타입이 맞지 않으면 원문 유지 |
| [TextConfigPatch](../source/GCCanvas/Patches/TextConfigPatch.cs) | [TextConfigMatcher](../source/GCCanvas/Services/TextConfigMatcher.cs)로 최근 32건을 조회 프레임부터 6프레임 후까지 대조 | 새 대입 시 해당 라벨의 이전 연결만 제거 |
| [UiPatch](../source/GCCanvas/Patches/UiPatch.cs) | 입력·스토리·모드 자체 UI를 보호하고 TMP 표시용 버퍼를 일시 교체 | 원문 버퍼를 복구. 세션 변경 시 이전 번역 힌트를 폐기 |

### 절기

게임이 본체와 파트너의 설명을 각각 계산하고 합친 뒤 도움말을 변환한다. 첫 번째 설명과 두 번째 설명의 동일한 변수명은 값이 다를 수 있다. 원래의 레벨과 옵션을 사용해 읽기 전용 포맷터만 다시 실행한다. 복제한 레코드의 언어 배열도 따로 만들어 원본과 공유하지 않는다. 스레드별 재진입 방지 범위를 벗어나면 게임의 명칭 콜백은 원문을 반환한다.

이름은 mActiveSkills.ml_name1과 ml_name2의 경계를 사용하며 한국어 조각 사이에 한 칸을 넣는다. 조합 관측 정보는 해당 사전 버전에 귀속된다. 사전보다 먼저 생성된 문구나 인라인된 호출에는 완성 문자열 양쪽을 모두 검증하는 보조 경로가 있다. 이 경로는 게임 내 장착 가능 여부를 판정하지 않는다.

### 동일 원문의 서로 다른 역할

표시 대상이 받는 원문만으로 필드가 확정되지 않을 때만 역할을 추가한다. 예를 들어 공격 상승 효과와 공격 증가 패시브는 같은 일본어여도 다른 사전을 사용한다. 프로필과 로딩 팁, 작품명과 상품명, 계열과 적 이름도 마찬가지다. 던전 조건은 현재 게임의 랭크 레코드가 참조하는 패시브에서 명칭을 가져온다. 이전 랭크 번역 자산은 유지한다.

화면 경로와 순번, 특정 캐릭터 ID, 절기 완성명 목록은 연결 규칙으로 사용하지 않는다. 새 UI가 기존 데이터 생산자 또는 공통 표시 컴포넌트를 사용하면 기존 규칙이 적용된다. 새로운 방식으로 여러 필드를 가공하거나 어느 테이블에서 왔는지 잃은 문자열에는 별도의 근거와 연결이 필요할 수 있다.

### 공용 아이템 이름

PC판 `Assembly-CSharp.dll`의 메서드 토큰과 `GameAssembly.dll`의 호출 및 문자열을 대조했다. 아래 RVA는 조사한 바이너리에서의 위치다. 패치는 메서드 시그니처를 사용한다. 이름 필드는 모두 `TextMeshProUGUI`다.

| 메서드 | RVA | 필드 | 타입과 원문 출처 | 표시 형식 |
|---|---|---|---|---|
| `Gc.PresentScrollCell.Setup(IPresent)` | `619760` | `_itemNameText` | `ItemDataToDisplayIcon`의 `ItemType`과 `Name` | 이름 뒤 공백 한 칸과 수량이 양수일 때 `×{0:#,0}` |
| `Gc.RewardListScrollCell.Setup(RewardListScrollCellData)` | `62A170` | `_itemNameText` | `IconData`의 `ItemType`과 `ItemName` | 데이터 생성자에서 `{0} x {1}`로 조립 |
| `Gc.BoxGacha.BoxGachaDetailScrollCellView.Setup(BoxGachaDetailScrollCellData)` | `AF5490` | `_itemNameText` | `ItemData`의 `ItemType`과 `ItemName` | `{0} x {1}` |
| `Gc.ItemDetailPopup.Setup()` | `5E58F0` | `_nameText` | `_dataList[_currentIndex]`의 `IconData.ItemType`과 `ItemName` | 이름 |
| `Gc.Item.ItemDetailView.UpdateView(ItemDetailViewData)` | `890760` | `_itemNameText` | `ItemType`과 `ItemName` | 이름 |
| `Gc.ExchangeInfoView.Setup(ExchangeInfoViewData)` | `5BB850` | `_nameText` | `ExchangedData`의 `ItemType`과 `ItemName` | 이름 |
| `Gc.PluralReceiptRow.Setup(ElementData)` | `6164B0` | `itemText` | `ItemType`, `ItemName`, `Rarity` | 201·202·301·401만 이름 뒤에 `(★N)` |

선물의 `OriginalItemData.Name`과 `ElementData.ItemName`은 같은 `ItemMaster.GetItemName(type, id)`을 호출한다. 팝업은 첫 로드와 좌우 페이지 이동이 모두 `Setup()`을 호출한다. 수량 표기와 공백은 원문 그대로 남긴다. 진단을 켜면 수령 행은 `receipt_mismatch`, 나머지 여섯 곳은 `typed_item_mismatch`로 구분한다.

### TextConfig 조회와 대입

매칭에 성공한 조회는 유효 기간 안에 여러 셀에서 재사용한다. 고정 문구 완전 일치, 고정 텍스트가 긴 형식, 자리표시자가 적은 형식, 최신 조회 순으로 선택한다. 한 글자 단위만 있는 형식은 확인된 카운터와 시간 표기에 한정한다. 이미 연결된 라벨은 조회 만료 후에도 F2로 전환할 수 있다. 사전을 다시 게시하면 보류 조회를 비우고 연결된 원문을 새 사전으로 다시 렌더링한다.

## 변경 시 검사

1. 먼저 Master 데이터와 네이티브 조립 함수의 입력을 대조한다. 게임의 레코드와 배열을 바꾸지 않고 완전한 표시 단위의 출처를 보존할 수 있는지 확인한다.
2. 포맷터에서 해결 가능한 경우 공통 생성 지점을 우선한다. 이미 조립된 값만 받는 경우 필드 간 결합 규칙과 완전 일치, 미등록 입력의 원문 유지까지 검증한다.
3. 충돌이 남으면 표시 필드의 실제 클래스와 멤버를 확인한다. 관련 없는 형제 라벨, 비활성 셀, 다른 데이터로 재할당, F2 왕복, 늦은 사전 로드를 함께 시험한다.
4. [Presentation](../tests/CanvasRuntime/Presentation/Program.cs)과 [UiTextScope](../tests/CanvasRuntime/UiTextScope/Program.cs)가 실제 처리 코드를 링크한다. 저장소 루트에서 `python tools/canvas/regression.py --portable`을 실행한다. 게임 참조가 있으면 `GC_GAME_DEPENDENCY_ROOT`를 지정하고 `--portable`을 제외한다.
5. 모의 검사는 IL2CPP 후킹과 실제 화면 배치를 보증하지 않는다. 실기에서 전투·미리보기, 입혼 전후, 효과 중첩·만료, 적 계열, 프로필·팁·작품명, F2 왕복을 별도로 확인한다.
