# A5 장비 배정

`optimize_gear`는 보유 장비의 유한 후보를 슬롯별로 배정하고 [Import와 StatAssembly](OUTERPLANE_IMPORT.md)를 통해 매 조합의 스탯을 조립한다. 이후 [A3.1과 같은 분석 목표, 제약, 정책과 예산](INVERSE_RUNTIME.md)을 적용해 전투를 평가한다. 입력은 정적 데이터 및 계정 JSON 파일을 명시적으로 전달하며 로컬 수집 환경이나 Gear Solver API에 의존하지 않는다.

## 요청

- `inventory`에 기존 `import_outerplane`의 `version`, `files`, 선택적 `overrides`를 넣는다. `user_item.json`의 장착 및 미장착 장비 인스턴스를 모두 사용한다. 장비 정의, 인스턴스 ID, 소유자, 강화, 돌파, 특이점, 주옵션, 부옵션과 보석은 기존 Import 형식 및 단위를 따른다. D25에서 보고한 외부 형식은 기존 [호환성 범위](OUTERPLANE_IMPORT.md)를 따른다.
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
| 산타 무기 1슬롯, 후보 2개 | 2 | 3 | 2 | 5.92 (5.34–9.94) |
| 산타·델타 무기 2슬롯, 후보 각 2개 | 4 | 5 | 2 | 6.34 (5.18–8.06) |
| 무기와 탈리스만 4슬롯, 후보 각 2개 | 16 | 15 | 6 | 17.77 (15.52–19.20) |

슬롯별 후보 수의 곱만큼 조합이 늘고, 중복 인스턴스가 지정된 접두부를 제거하면 조립할 배정 수가 줄어든다. D24의 각 슬롯에서 사용하는 무기는 같은 속도 세트의 인스턴스다. 세트가 다른 아이템을 후보에 추가할 때도 조합 수 공식은 같고, 조립 단계에서 실제 장착 부위와 돌파 단계에 따라 발동 세트가 달라진다. 세트 완성을 무시한 개별 장비 스탯으로 목적함수의 상한을 만들 수 없어 이 구현에서는 점수에 따른 Branch and Bound를 적용하지 않았다.

## 호출

[합성 요청](../examples/analysis/gear-request.json)과 [응답 데이터](../examples/analysis/gear-result.json)는 D24의 산타 루나·델타 장비 경쟁을 재현한다. 샘플에는 합성 장비 ID만 있다. 응답에는 재현용 `input`과 정적 테이블 `inventoryVersion`이 들어간다. 같은 계정·인벤토리 입력을 기존 요청에서 보존해 재현한다.

[TypeScript 계약](../web/src/contracts/protocol.ts)의 `GearOptimizationRequest`를 [BattleLabClient](../web/src/wasm/client.ts)의 `request`에 넘긴다. 결과는 `ok`와 `data.kind === "gear_optimization"`을 확인해 `GearOptimizationResult`로 읽는다. Native에서 [A3.1 예제와 같은 JSON Lines 실행](INVERSE_RUNTIME.md#호출-예제와-검증)을 사용할 수 있다.

```powershell
dotnet test tests/BattleLab.Outerplane.Tests --filter FullyQualifiedName~D24GearCandidateTests
dotnet build src/BattleLab.Console
node web/scripts/benchmark-gear.mjs
```
