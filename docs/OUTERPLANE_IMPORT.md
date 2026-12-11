# OUTERPLANE Import 및 스탯 조립

`BattleLab.Outerplane`은 정적 정의, 보유·성장·장착 상태, 계산 결과를 분리한다. Native Runtime과 WASM은 같은 모듈에 JSON 문자열과 기대 버전을 전달한다. 브라우저 시나리오 빌더의 **OUTERPLANE 계정 가져오기**에서 로컬 정적 테이블과 계정 JSON을 선택할 수 있다.

[Gear Solver 로컬 스냅샷의 호환 범위와 검증](OUTERPLANE_D25_LOCAL_SNAPSHOT.md)은 별도로 기록한다. 스탯 조립 후에는 [게임 화면 스탯 대조](OUTERPLANE_D34_STAT_COMPARISON.md)에서 수동 관측이나 별도 관측 JSON과 비교할 수 있다.

가져온 계정 자료와 전체 보유 목록은 현재 탭 메모리에 둔다. 편성에 추가한 참가자는 조립된 스탯, 유효 레벨, 내부 초월 단계, 실제 표시 성급, 스킬 강화, 장착 정보와 계산 근거를 초안에 복사한다. 기보의 실행 원본은 생성된 DSL과 사용한 콘텐츠 문서로 재현한다. 실행 원본에는 계정 파일, 인스턴스 ID, 전체 인벤토리가 들어가지 않는다.

전투 콘텐츠는 게임의 기본 정의 ID와 융합 정의 ID 조합을 명시적으로 매핑한다. 지원 캐릭터와 스킬 슬롯의 원본 매핑은 [OuterplaneImport.fs](../src/BattleLab.Runtime/OuterplaneImport.fs)의 `definitions`에 둔다. 매핑되지 않은 캐릭터도 계산 가능 여부를 확인할 수 있다. 부분 결과는 선택한 캐릭터마다 사용 동의가 필요하다. 유효 레벨을 입력하면 로컬 자료로 다시 계산한다.

## 호출 순서

1. `StaticImport.Read(supply, expectedVersion)`에 파일명으로 JSON을 제공하는 함수를 전달한다. 스키마 2의 형태와 호출자가 지정한 리소스 버전 및 해시 식별자를 확인한다. 장비의 세트 참조, 옵션의 버프 참조, 진행도 테이블의 레벨 범위를 검사한다. 해시는 공급자가 선언한 버전 식별자다.
2. `AccountImport.Read(json, staticData)`로 정의 ID와 인스턴스 ID, 융합, 장착, 성장, 보유 상태를 정규화한다. 장비 정의에 있는 아이템만 장비로 분류하며, 정적 아이템 목록에서 확인되는 나머지는 비장비로 분류한다. 식별하거나 매핑할 수 없는 값과 장착 슬롯 충돌은 진단에 남긴다. 충돌한 슬롯의 아이템은 스탯 합산에서 제외한다.
3. `StatAssembly.Compose(staticData, account, instanceId, options)`가 계산 가능한 스탯, 진행 단계, 도감 보너스, 진단, 가정과 전투 전용 효과 후보를 반환한다. 도감 단계 또는 집계값을 명시하면 자동 산정보다 우선한다. 싱크로의 유효 레벨은 근거를 붙인 명시 입력으로 제공할 수 있다.
4. `BattleStatInput.FromAssembly(result)`로 완결된 계산값을 전투 참가자 스칼라로 변환한다. 불완전한 결과 사용은 `allowPartial: true`로 명시한다. 빌더는 `(stat_source assembled)`를 생성한다. 이 경우 드레이칸의 전용장비 최대 HP 보정과 델타·아스테이의 자기 상시 보정은 이미 계산된 값으로 처리한다. 델타·아스테이가 다른 아군에게 주는 효과, 초월·장비 해금, 입장 효과와 전투 중 효과는 일반 전투 처리 경로에서 실행한다.

## 계산 범위

레벨·한계 돌파, 진화, 초월, 직업·스킬·융합 상시 패시브, 기아스, 도감의 적용 기준을 분리한다. 장비는 강화 임계값, 돌파, 특이점, 주옵션, 부옵션, 보석, 전용 장비 상시 효과와 방어구 세트를 처리한다. 성장 보간은 두 항을 따로 내림하며, 강화 배율은 순서대로 단정밀도로 연산한다. 스탯 결과의 비율 필드는 천분율이고 DSL 변환은 이를 비율 값으로 바꾼다.

계산 근거는 `FormulaDerived`로 표시한다. 결과의 `IsComplete`는 수치 계산에 필요한 입력을 해석했다는 뜻이다. 가져오기 키트에 포함된 `STAT_SPEC.md`, `source-anchors.json`, `calculation-cases.json`을 기준으로 리소스 버전 1.11.702의 정적 입력을 검증했다. 실제 게임에서 관측한 최종 스탯은 별도로 대조해야 한다.

도감은 캐릭터 도감의 `RewardList` 원소를 합산한다. 완료 수가 충족하는 가장 높은 `archive-bonus` 레벨에서 `codex-curve` 보정률을 읽고 기본 스탯에 적용한다. 빈 캐릭터 목록은 완료 수 0이며, 누락되거나 잘못된 목록은 미확인으로 진단한다.

S1·S2·S3 및 초월 상시 패시브의 유효한 단계에 행이 없으면 상시 스탯 증가량은 0이다. 단계 범위를 벗어난 입력과 손상된 테이블은 진단한다. 싱크로 자동 산정과 호감도 전투 효과는 별도 근거가 필요하며, 전투 전용 옵션은 기본 스탯과 분리해 효과 참조로 남긴다.

## Runtime 요청

### 장착 효과와 강화 입력

스탯 조립은 확인된 장비 스탯과 상시 보정을 결과에 포함한다. 전투 발동 효과는 콘텐츠 ID로 연결하여 엔진의 기존 패시브·효과를 실행한다. 기존 매핑이 있는 전용장비의 기본 ID에는 가능한 성급과 강화 단계를 `equipmentRanks`로 함께 전달하며, 기존 `-ee-plus10` 별칭은 보존한다. 빌더는 장착 ID와 확인된 값을 `(equipment (ID (stars N) (enhancement N)))` 형태로 생성한다. 계정 인스턴스 식별자는 이 입력에 포함되지 않는다. 삼장법사 아메도 확인된 장착 단계에서 기본 ID와 강화 정보를 제공한다. 청운의 꿈 엠버의 정규 ID는 `summer-knights-dream-ember-ee`이며, 기존 수동 +10 별칭은 콘텐츠가 계속 받는다. 코어 융합 리샤의 일반 브러시(장비 정의 ID `2000005`)는 융합 전용장비가 아니라 `lisha-ee`로 공급한다. 다른 캐릭터의 장비나 여러 전용장비가 같은 슬롯에 있으면 이 예외가 적용되지 않는다.

수동 DSL도 같은 필드를 사용한다. `(stat_source assembled)`는 기존 최대 HP·방어력 조립 보정의 중복 적용을 막는다. 해당 장비 효과가 스탯 출처를 따로 요구하지 않으면 두 경로에서 같은 Trigger와 WG 보정이 활성화된다. D3의 탈리스만은 실제 장착한 원본 정의 ID 82개를 공통 장비 15계열로 연결한다. 원본 `ooparts`와 `talisman`은 동일 슬롯으로 평가한다. 슬롯이 충돌하거나 강화값이 미확인일 때는 장착이나 상위 조건을 추측하지 않는다. 팀 주옵션은 이 매핑으로 추가 조립하지 않는다. [장비 효과 DSL](DSL_GUIDE.md#장비-성급강화와-전투-효과)

공통 장비도 수동·Import 장착 ID와 카탈로그의 `equipment` ID를 그대로 일치시킨다. Import의 `equipmentRanks`는 C3 형식을 사용한다. 공통 장비 문서는 실행 요청의 콘텐츠 의존성으로 공급한다. 그 정의가 없는 장착 ID는 기존 캐릭터 내부의 조건에 계속 사용할 수 있다. 일반 시나리오 빌더와 Import에서 ID만으로 장비 문서를 자동 추가하지 않는다. [탈리스만 매핑 및 검증](../content/packs/outerplane/observations/talisman-audit-gv1-11-801.md#import와-계약-한계) [공통 장비 정의](DSL_GUIDE.md#공통-장비-정의)

`import_outerplane`은 `files: [{ file, source }]`, `version: { schema, resource, hash }`, 선택 입력 `overrides: [{ position, level }]`을 받는다. `position`은 해당 요청의 정규화된 목록에서 1부터 시작하는 순번이다. [장비 배정](GEAR_OPTIMIZATION.md)에 필요한 인스턴스 ID와 전체 정규화 장비 목록은 로컬 요청에서 `includeInventory: true`를 지정할 때 제공한다. Import는 파일당 4 MiB, 합계 16 MiB, 최대 32개 파일을 허용한다. DSL과 Import의 한도는 별도 계약을 사용한다.

Import 응답의 선택 필드 `sharedEquipment`는 기존 `equipment` 목록에서 공통 전투 효과 정의가 필요한 ID를 식별한다. 빌더에서 해당 공통 장비 문서를 명시적으로 선택하거나 참가자의 **공통 장비 효과** 체크를 해제한다. 체크를 해제하면 생성 DSL에서 해당 장비 효과만 빠진다. Import가 이미 조립한 스탯, 장비 상세, 강화 정보는 유지된다. 기존 장비 게이트는 이전과 동일하게 처리한다. [빌더에서 문서 선택](SCENARIO_BUILDER_GUIDE.md#등록된-정의-사용)

## 검증

합성 테스트는 외부 자료 없이 실행한다.

```powershell
dotnet test tests/BattleLab.Outerplane.Tests
```

로컬 키트가 준비된 경우 정적 앵커, 기대 계산값, 계정 전체의 매핑 및 스탯 조립도 검증할 수 있다. 테스트 로그에는 건수와 진단 유형만 보고한다.

```powershell
$env:BATTLELAB_IMPORT_KIT = (Resolve-Path ../battlelab-import-kit).Path
dotnet test tests/BattleLab.Outerplane.Tests --logger 'console;verbosity=normal'
```

Native 콘솔 빌드와 WASM 스테이징 후 `npm --prefix web run verify:import`로 같은 계정의 Runtime 응답과 빌더 편성 경로를 비교할 수 있다.

필요하면 `BATTLELAB_IMPORT_REPORT`에 저장소 밖의 JSON 경로를 지정한다. 이 로컬 보고서는 목록 순번별 스탯·계산 가정·진단을 제공하며 계정이나 보유 인스턴스 식별자를 포함하지 않는다.
