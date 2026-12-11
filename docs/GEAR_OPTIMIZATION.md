# A5 장비 배정

`optimize_gear`는 보유 장비의 유한 후보를 슬롯별로 배정하고 [Import와 StatAssembly](OUTERPLANE_IMPORT.md)를 통해 매 조합의 스탯을 조립한다. 이후 [A3.1과 같은 분석 목표, 제약, 정책과 예산](INVERSE_RUNTIME.md)을 적용해 전투를 평가한다. 입력은 정적 데이터 및 계정 JSON 파일을 명시적으로 전달하며 로컬 수집 환경이나 Gear Solver API에 의존하지 않는다.

## 요청

- `inventory`에 기존 `import_outerplane`의 `version`, `files`, 선택적 `overrides`를 넣는다. `user_item.json`의 장착 및 미장착 장비 인스턴스를 모두 사용한다. 장비 정의, 인스턴스 ID, 소유자, 강화, 돌파, 특이점, 주옵션, 부옵션과 보석은 기존 Import 형식 및 단위를 따른다. D25에서 보고한 외부 형식은 기존 [호환성 범위](OUTERPLANE_IMPORT.md)를 따른다.
- 후보를 구성할 때는 로컬 `import_outerplane`에 `includeInventory: true`를 전달할 수 있다. `inventory.characters`가 현재 Import의 행 위치와 캐릭터 인스턴스 ID를 연결하고, `inventory.items`가 각 장비의 인스턴스 ID와 현재 소유자, 슬롯, 세트 및 옵션 ID를 제공한다. 소유자 값 null은 미장착 상태다. 인벤토리 응답에는 캐릭터·장비 인스턴스 ID가 포함되므로 계정의 원본 요청과 같은 보존 범위를 적용한다.
- `actors`는 시나리오 참가자 `actorId`와 계정 내 `characterId`를 연결한다. 참가자의 콘텐츠 정의가 Import 매핑과 일치해야 한다. 인스턴스 ID는 부호 없는 정수 문자열이다.
- `slots`의 각 행은 `actorId`, `slot`, `candidates`를 지정한다. `candidates`에는 해당 슬롯 장착이 확인된 장비 ID와 빈 슬롯을 뜻하는 null을 넣을 수 있다. 명시하지 않은 슬롯의 장비는 고정한다. 현재 장착된 후보를 옮기려면 원래 슬롯도 교체 대상으로 지정한다. `ooparts`와 `talisman`은 같은 슬롯이다. 같은 인스턴스의 중복 사용을 제외하고 슬롯 및 전용 장비 호환을 검사한다.
- `objective.kind`는 `attack`, `speed`, `success_probability` 중 하나다. 첫 두 목적함수는 `actorId`에 지정한 참가자의 조립 공격력 또는 속도를 최대화한다. 확률 목적함수는 성공 하한을 최대화한다. 선호도가 같으면 먼저 평가한 조합을 반환한다.

조립된 정적 스탯은 매핑 참가자의 기존 스탯을 대체한다. 체력 최대치와 현재 체력이 같았다면 조립 후에도 최대치에서 시작한다. 그 외 현재 체력은 입력을 사용하며 새 최대치를 상한으로 적용한다. 성장 게이트에는 Import의 표시 별 수를 사용한다. 스킬 레벨, 시작 게이지와 AP는 시나리오에서 가져온다. 매핑 밖 참가자는 문서 정의로 실행한다. 정적 스탯은 `assembled` 모드로 적용하고, 매핑된 전용 장비와 탈리스만의 전투 효과는 DSL 정의와 강화 등급을 사용한다. 사용한 공유 장비의 콘텐츠 정의를 문서에 포함해야 한다. 기타 미지원 효과는 `deferred`에 표시한다.

## 결과와 완전성

`baseline`은 원래 장착 상태의 평가다. `candidates`의 각 행은 배정, 원래 편성과의 장비 차이, 조립 스탯, 목표 판정, 실행 중 관측된 목표별 판정과 목적함수 결과를 반환한다. 목표 관측 목록은 평가된 경로에서 나타난 판정의 집합이다. 확률은 각 후보의 Seed 또는 Exact 증거를 읽는다. 조립 오류와 평가 오류는 후보를 미확정으로 남긴다.

`slotProduct`는 중복 검사 전 카테시안 곱, `assignmentNodes`는 중복 선택을 걸러 내며 방문한 접두부 수, `legalAssignments`는 장비 중복이 없는 전체 조합 수다. 후보 목록의 선언 순서를 유지한다. `untested`는 예산으로 평가하지 못한 조합이다. `bestIndex`는 기준을 충족한 후보 중 목적함수가 가장 높은 행을 가리킨다. 미탐색이나 미확정 후보가 있으면 최적성을 증명하지 않는다. 확률 목적함수는 성공한 후보들의 성공 상·하한이 일치해야 최적성을 증명한다. 최적성은 제공 데이터와 지원되는 전투 모델 내에서의 결론이다.

교체 슬롯 12개, 매핑 참가자 8명, 슬롯당 후보 32개, 전체 곱 4,096을 지원한다. `budget.maxCombinations` 기본 32, 최대 128이며 기존 예상 실행량 한도에 기본 편성 평가 1회를 포함한다. 점수나 스탯을 기준으로 후보를 제거하지 않는다. 속도, AP, 세트와 반응이 상호작용하므로 목표 충족 여부를 조립 결과와 전투로 확인한다. 역탐색에서 숫자 최솟값을 확인했다면 장비 배정에서 실제로 만들 수 있는 조합을 별도로 확인한다.

### 탐색 규모와 비용

Windows 10 빌드 19045, Ryzen 3 3200G, .NET 11 Native Debug, Node 24.12.0에서 D24 입력을 워밍업 2회와 표본 7회로 측정했다. 중앙값과 범위는 Import, 조립, 실행과 결과 투영을 합친 `analysisMs`이며 콘텐츠 파싱과 최종 응답의 직렬화는 별도다.

| 교체 대상 | 곱 | 접두부 | 합법 배정 | 중앙값 (범위), ms |
| --- | ---: | ---: | ---: | ---: |
| 산타 무기 1슬롯, 후보 2개 | 2 | 3 | 2 | 5.60 (5.21–8.82) |
| 산타·델타 무기 2슬롯, 후보 각 2개 | 4 | 5 | 2 | 5.75 (5.22–8.35) |
| 무기와 탈리스만 4슬롯, 후보 각 2개 | 16 | 15 | 6 | 17.54 (14.87–19.13) |
| 두 무기 슬롯에 세트 없는 공용 후보 1개 추가 | 36 | 40 | 18 | 46.30 (43.95–49.14) |

슬롯별 후보 수의 곱만큼 조합이 늘고, 중복 인스턴스가 지정된 접두부를 제거하면 조립할 배정 수가 줄어든다. 공용 후보는 속도형과 동일 옵션의 별도 인스턴스다. 산타 루나가 이를 사용하면 속도 4세트가 해제되어 230에서 187이 된다. 네 번째 측정에서는 배정 수와 세트 상태가 함께 바뀌었다. 이 구현의 가지치기는 장비 인스턴스 중복 제약을 사용한다. R4는 조립이 끝난 스탯을 상한으로 사용하는 별도 대조를 다룬다.

## 호출

[합성 요청](../examples/analysis/gear-request.json)과 [응답 데이터](../examples/analysis/gear-result.json)는 D24의 산타 루나·델타 장비 경쟁을 재현한다. 샘플에는 합성 장비 ID만 있다. 응답에는 재현용 `input`과 정적 테이블 `inventoryVersion`이 들어간다. 같은 계정·인벤토리 입력을 기존 요청에서 보존해 재현한다.

[TypeScript 계약](../web/src/contracts/protocol.ts)의 `GearOptimizationRequest`를 [BattleLabClient](../web/src/wasm/client.ts)의 `request`에 넘긴다. 결과는 `ok`와 `data.kind === "gear_optimization"`을 확인해 `GearOptimizationResult`로 읽는다. Native에서 [A3.1 예제와 같은 JSON Lines 실행](INVERSE_RUNTIME.md#호출-예제와-검증)을 사용할 수 있다.

```powershell
dotnet test tests/BattleLab.Outerplane.Tests --filter FullyQualifiedName~D24GearCandidateTests
dotnet build src/BattleLab.Console
node web/scripts/benchmark-gear.mjs
```
