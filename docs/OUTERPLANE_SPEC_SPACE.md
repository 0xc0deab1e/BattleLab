# OUTERPLANE 유효 스펙 공간: 1차 검증

[#425](https://github.com/0xc0deab1e/BattleLab/issues/425) · [기계 판독 감사표](data/OUTERPLANE_SPEC_SPACE.json) · [기존 Import 및 조립](OUTERPLANE_IMPORT.md)

스탯을 **계산할 수 있음**, 확인된 규칙에 **위배됨**, 인게임에서 **획득 가능한 조합임**은 서로 다른 판정이다. 이번 검증은 두 번째를 일부 자동화한다. 오류가 없어도 상태는 `Undetermined`다. 수치별 독립 최대값을 합치거나, 확인 불가를 비용 0·도달 가능으로 바꾸지 않는다.

## 자료 및 재사용

- BattleLab 기준: `39438b910481a72c2be0f31479be35c73a49019b`. Import, StaticData, StatAssembly, GearAssembly, StatMath와 기존 장비 탐색 경로를 대조했다. 기존 계산과 기본 Import 동작은 유지한다.
- [Gear Solver 기준 커밋](https://github.com/Sevih/gear-solver/tree/abbd3d93ac816b162ebfa28b929e51757c11aa44), derived 스키마 2, GV 1.11.802, `9e04e03d6be5`: 정적 데이터는 [동기화 스크립트](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/sync.mjs)로 공급한다. 정적 정의를 읽는 현재 BattleLab 조립기를 재사용하되, upstream의 누락값 기본값을 관측으로 승격하지 않는다. 이번에 원본 `options.json` 1,704개와 `buffs.json` 174개 키의 참조를 대조한 결과 dangling `buffId`는 0이었다. GV 1.11.801의 [D25 기록](OUTERPLANE_D25_LOCAL_SNAPSHOT.md)과 다른 결과이며, GV802 전체 Import 성공을 뜻하지 않는다.
- Gear Solver에서 재배포 라이선스를 확인하지 못했으므로 소스·테스트·파생 데이터를 복사하지 않았다. [Outerpedia 코드의 MIT](https://github.com/Sevih/outerpedia/blob/main/LICENSE)도 게임 표, 이미지, 원본에 대한 포괄적 재배포 허가로 해석하지 않는다. 아래 비교는 외부 코드 실행 또는 별도로 작성한 합성 입력을 사용한다.
- [공식 특이점 안내](https://annoucements.outerplane.vagames.co.kr/2026/05/04/260506_update_kr/)와 [공식 재련·특이점 확률 안내](https://outerplane.helpshift.com/hc/en/4-outerplane/faq/36-in-game-equipment-reforge-and-rico-s-supply-shop-and-singularity-enhancement-15-option-probabilities-1779770763/)는 일반 장비를 혼돈 장비와 구분한다. 일반 장비의 활성화에는 최대 강화와 최대 재련이 필요하고, 활성화 직후 주옵션이 증가하며 재련 기회가 3회 추가된다. 이후 +15까지의 강화에는 확률과 별도 효과가 있다. Gear Solver의 [`ascended10` 투영](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/apps/renderer/src/lib/solver/engine.ts)은 주옵션 계산에서는 미활성 ceiling을 사용하면서 재련 여유는 추가한다. 이는 편의상 만든 탐색 후보이며, 실제 활성화된 +10 장비의 관측값으로 사용할 수 없다.
- 특정 [트랜스톤·상점·특이점 확률](https://outerplane.helpshift.com/hc/en/4-outerplane/faq/36-in-game-equipment-reforge-and-rico-s-supply-shop-and-singularity-enhancement-15-option-probabilities-1779770763/)을 전체 출처에 적용하지 않는다. [차원 공급 공식 안내](https://annoucements.outerplane.vagames.co.kr/2026/08/24/0825pnkr/) 역시 일반 재련과 다른 획득 경로의 조합을 제시한다. 예를 들어 특정 트랜스톤의 초기 Lv4 제한은 모든 보상 장비의 제한이 아니다.
- [Gear Solver 탐색 문서](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/docs/solver.md)의 후보 필터, Top% 축소, 조합 검사, 참조 전수 열거 대조는 탐색 검증의 참고가 된다. Top%=100도 필터를 통과한 보유 후보 공간 안에서만 전수 비교다. 미래 성장·획득, 계정 비용, 상대의 미공개 스펙과는 별도 문제다.

Gear Solver의 이 버전 `enhance.json`에서 보석 슬롯 기본 1/2/3/4개와 전용·탈리스만 +5의 추가 슬롯, 성급별 재련 예산 및 활성화 +3이 확인된다. 이는 프로젝트의 파생 표를 읽은 결과이며, 누락 시 fallback 값을 가져오거나 전체 보석·장비 조합을 확정하지 않는다. 특히 원시 `SmeltingCount`와 현재 부옵션의 합계 `Σ(Level−BaseLevel)`를 같다고 가정하지 않는다. 새 줄이 열리는 재련의 카운터 의미를 별도 관측한다.

## 사용 경계

`BattleLab.Outerplane.SpecSpace.Validate(tables, character, gear, effectiveLevel, gearRules)`는 입력 테이블 버전, 거부 여부와 진단을 반환한다. 규칙 검사는 현재 스탯 조립의 선택적 전처리이며 Runtime·DSL을 변경하지 않는다.

- 기본 `TableOnly`: 같은 인스턴스나 슬롯의 중복, 음수 카운터, 비활성 특이점에서 양의 레벨, 알려진 옵션의 역전된 틱, 조립 범위 밖 일반 스킬과 유효 레벨을 검사한다. 알 수 없는 정의나 계산표는 미확인이다. 레벨 상한·강화 해석·틱 산술은 기존 함수에 위임한다.
- `OrdinaryReforge2026`: 호출자가 해당 인스턴스가 공식 일반 재련 규칙의 범위라고 밝힌 경우에만 적용한다. 보석은 재련 줄로 세지 않고 주옵션과 동일한 부옵션, 동일 타입의 복수 부옵션, 4줄 또는 6칸(원시 레벨 5) 초과, 일반 장비 범위 밖의 일부 특수 슬롯 활성화, +15 초과를 거부한다. 타입의 정규화는 `(Stat, Apply)`를 사용한다. 원본 미확인, 전체 제약 및 성장 이력은 남는다. 혼돈·전용·탈리스만을 임의로 일반 장비로 분류하지 않는다.
- 기존 보유 장비 배정은 그대로 실행한다. 미래 장비/성장 최적화, 상대 추정, 실현 가능한 공간의 특이점 탐색은 **각자 사용하는 범위의 추가 검증**을 선행 조건으로 삼는다. 합성·가설 입력의 알고리즘 연구는 차단하지 않는다.

## 재현 및 실게임 관측 계획

독립 주옵션 대조는 Node.js 24와 .NET 11에서 실행한다. Gear Solver를 별도로 체크아웃하고 아래 명령에 경로를 넘긴다. 외부 함수와 동일한 합성 값·원본 계수를 BattleLab에 입력하며, 현재 커밋/버전이 다르거나 결과가 다르면 실패한다. 기준 버전에서 평탄 주옵션 510건(+0~+10, 돌파 0~4, 활성화 및 특이점 0~5)이 일치했다. 이는 조립 함수의 동치이며 실게임 획득 가능성이나 비율·세트·보석 합성 전체의 동치를 입증하지 않는다.

```sh
node tools/outerplane/compare-spec-main-option.mjs /path/to/gear-solver
```


`dotnet test tests/BattleLab.Outerplane.Tests`로 조립 회귀 및 새 검증을 실행한다. Ground truth를 어느 구현에도 부여하지 않는다.

| 관측·대조 | 준비 및 기록 | 판정 |
| --- | --- | --- |
| 강화·돌파·특이점 | 동일한 6성 일반 무기 한 개를 고정, +9 → +10 → 최대 재련 → 활성화 직후 → +11 → +15 순서로 전후 주옵션, 남은 재련 횟수, XP·골드·소모품을 기록 | 활성화 직후 주옵션 변화와 두 구현의 차이를 분리; 단계별 난수·비용을 추측하지 않음 |
| 재련·보석·세트 | 평범한 장비와 별도 출처 보상 장비를 분리. 원래/현재 줄 레벨, 보석을 따로 기록. 같은 세트 돌파 [4,4,3,3]으로 2·4세트 전후 스탯과 전투 효과 기록 | 타입·평탄/비율·표시 레벨과 0부터 시작하는 원시 틱을 구분. 혼합 세트와 확률 분기를 별도 확인 |
| 캐릭터 성장 | 장비 없는 동일 캐릭터를 Lv99/100/101 등 진화·돌파 경계 전후로 비교. 표시별과 내부 초월 랭크, 획득/싱크로 레벨, 도감·기아스·융합·호감도·전용장비를 하나씩 고정 또는 토글 | 전투 전 표시 HP/공격/방어/속도와 비율 스탯을 기록. 실게임 표시, 계산 순서, 적용 단위, 절삭의 차이를 따로 체크 |
| 코드 간 동일 입력 | Gear Solver의 테스트와 BattleLab의 명시적 동일 리소스 버전·장비 옵션·성장 상태 사용. 누락된 초월·레벨·도감에 최대 기본값을 사용하지 않음 | 주옵션 float32 단위 누적, 미장착 캐릭터, 2·4세트 따로 대조. 설명되지 않는 차이는 어느 쪽도 정답으로 고정하지 않음 |

게임 버전과 촬영 단계만 보존하고 계정 원본·식별자·인벤토리는 커밋하지 않는다. 현재 근거로 **전체 장비와 캐릭터 조합의 달성 가능한 스탯 범위**, 비용 그래프, 강화 선행 조건의 일괄 증명 및 실제 게임 수치 동치는 완성되지 않았다. Chaos `SpecialOptionID`와 이전 `SingularityOptionID`의 버전 중립적 별칭도 추가하지 않았다. 원본 상태와 비용이 확보된 뒤 정책 설계 및 Runtime/탐색 요구를 #425에서 범위별로 분리한다.

## 후속: 인스턴스 없이 조회하는 영역

| 경로 또는 조회 | 확인 범위 |
| --- | --- |
| 일반 드롭·전설 확정 제작·정밀 제작 | 최신 공지에서 6성 전설의 Lv4 한 줄 제한. GV802 생성기의 정렬 상한 `4/3/3/3`은 공동 제약이지 그 이하 모든 옵션 조합의 존재 증명이 아니다. [10월 패치](https://annoucements.outerplane.major7.kr/2026/10/19/1020pne/) |
| 차원 물자 픽업 최고 / 6월 지급 불규칙 액세서리 | 문서로 확인한 해당 후보는 각각 `4/4/3/2`, `4/4/3/3`이다. 일반 획득과 합치지 않는다. 초기 합계 15+는 이번 근거로 확인되지 않았고 불가능하다고 단정하지 않는다. [8월 픽업](https://annoucements.outerplane.major7.kr/2026/08/24/0825pnen/) · [6월 지급](https://annoucements.outerplane.vagames.co.kr/2026/06/01/developer_note_2026june_en/) |
| 트랜스톤 | 전체와 개별을 분리했다. 대응하는 줄이 알려진 경우 기존 재련 증가량을 비교하고 개별 변환의 다른 줄 변경을 거부한다. 6칸을 넘길 때의 손실·이월, 줄 개방 카운터, 줄을 대응시킬 수 없는 경우는 미확인이다. |
| 특이점 | 5월 도입 때는 +11 이상 확률 강화, **8월 12일부터는 강화 전 단계 성공률 100%**다. +15 추가 옵션의 추첨은 별개다. GV802의 활성화 `0.15`는 주옵션 원시 수치에 적용되는 계수이지 표시된 +10 수치의 15%가 아니다. Gear Solver 실제 장비 계산에는 적용되지만, +10R9 가상 투영에서만 빠진다. [8월 패치](https://annoucements.outerplane.major7.kr/2026/08/11/0812pnkr/) |

### 인터페이스와 남은 경계

- `SpecGearSpace.Affixes`, `Check`, `EnumerateFinals`는 줄 슬롯을 고정한 작은 참조 공간을 제공한다. 예: 초기 `4/3/3/3`에서 네 줄을 모두 6칸으로 올리려면 **11회** 증가가 필요하므로 공유 예산 9회를 위반한다. 열거는 장비 종류·드롭 확률을 열거하지 않는다. 일반 6성 전설의 시작 네 줄을 전제하며 원시 `SmeltingCount`와 증가량 합의 등식을 강제하지 않는다.
- `SpecSpace.Validate(..., gearRules:, origins:)`에서 지정한 장비만 출처 검사를 적용한다. 알려진 다섯 직업의 명시적 제한 불일치는 거부한다. 직업 코드, 획득 경로 또는 버전별 예산표가 없으면 판정 보류이며 Gear Solver fallback을 적용하지 않는다.
- `Describe`, `DescribeOption`, `ProjectMain`, `GemSlotsAt`, `DescribeSet`는 슬롯·성급·성장표·평탄/퍼밀 축·세트의 정적/전투 효과를 구분해 제공한다. `ProjectMain`은 **호출자가 제시한 옵션 ID**에 GearAssembly와 같은 절삭·적용식을 사용한다. 게임에서 그 ID가 해당 슬롯에 등장하는지는 이 함수가 증명하지 않는다. `null` 특이점 단계는 미활성, `0`은 활성화 직후다.
- `SpecCharacterSpace.Describe`는 테이블의 레벨·초월·진화 조건을 구분하고, `ComposeUnequipped`는 같은 계정의 도감·기아스·싱크로 정보와 미확인 상태를 유지한 채 장비 없이 조립한다. 이 결과를 장비 점수에 단순 합산하지 않는다. 후보 실측용 스탯은 여전히 StatAssembly에서 조립한다.
- 출처 URL·버전·원본 테이블 식별자·키·증거 수준은 같은 [17개 항목의 감사표](data/OUTERPLANE_SPEC_SPACE.json)에 추가했다. 고정 Outerpedia→Gear Solver JSON 6개의 파싱 결과 일치는 **동기화 계보 확인**이지 별도의 실게임 관측이 아니다. 공개 원본 테이블 파일을 확보하지 못한 경로는 생성기 및 파생 데이터 근거를 명시했다.

### 실게임 추가 관측

1. 일반 6성 전설·차원 픽업·고정 보상을 분리하여 획득 직후 초기/현재 줄 랭크를 기록한다. 합계 15+ 사례에는 획득처와 해당 줄이 아직 재련되지 않았다는 근거를 함께 남긴다.
2. 같은 장비에서 새 줄이 열리기 전후 `SmeltingCount`, 4개 줄의 `Level/BaseLevel`, 남은 횟수를 비교한다. 개별/전체 트랜스톤으로 6칸 초과가 예상되는 사례는 일반 보존 사례와 분리하여 이월·절삭 여부를 본다.
3. 동일 장비의 +10 최대 재련 직후와 특이점 활성화 직후 주옵션·남은 재련 횟수를 비교한다. +15 옵션의 실제 슬롯 적합성과 재추첨은 별도로 확인한다.
4. 보석 슬롯은 파생 표의 등급·단계만 조회한다. 보석 장착 제약과 혼돈 모듈의 슬롯·직업·중복, 혼합 돌파 세트와 계정 공통 보정 합성은 기존 수치 계산과 게임의 허용 조건을 따로 대조한다. 이 후속 PR은 전체 출처·옵션 풀, 보석/혼돈 생성 규칙, 실제 계정에서의 동시 성장 가능성 또는 탐색 최적화를 완성하지 않는다.

## 구체 후보: 보유 근거와 규칙 검사 분리

`SpecLoadout.Assess(tables, character, gear, snapshot?, gearRules?, origins?)`는 Builder·역탐색에서 **구체 캐릭터와 장비 구성이 주어졌을 때** 호출할 수 있는 선택적 사전 검사다. 기존 Import·보유 장비 최적화·시뮬레이션은 변경하지 않았다.

| 후보 판정 | 뜻 |
| --- | --- |
| `SnapshotEquipped` | 같은 입력 스냅샷에서 캐릭터 성장과 각 장비 레코드가 일치하고 현재 장착 조합과 같다. |
| `SnapshotInventory` | 같은 스냅샷의 변경되지 않은 보유 장비로 제안한 재배정 조합을 구성한다. 다른 장착자와의 동시 사용·게임 내 현재 상태를 보장하지 않는다. 전용장비·탈리스만 등의 신규 장착은 소유자 제한이 확인되지 않으면 미확인이다. |
| `ConformsToCheckedRules` | 아직 보유·성장 경로가 확인되지 않았으나 수행한 검사를 위반하지 않았다. 전체 합법성이나 도달 가능성의 증명이 아니다. |
| `RejectedByCheckedRules` | 중복 슬롯, 초과 예산 등 확인된 검사 조건을 위반했다. 사유는 `Validation.Diagnostics`에 있다. |
| `Undetermined` | 매핑·입력·근거 부족으로 검사 범위 안에서도 판정이 불완전하다. |

스냅샷 비교는 ID만 비교하지 않고 강화, 재련, 주·부옵션 등 장비 레코드와 캐릭터 성장 필드까지 비교한다. 주어진 스냅샷은 호출자가 같은 버전의 테이블로 Import해야 한다. 소유 위치만 바꾼 복사본을 `StatAssembly`에 넘겨 조립하고 원본 계정은 수정하지 않는다. 기존 유효 레벨·싱크로 불확실성과 조립 진단의 의미도 유지한다. 보유 증인과 조립 스탯의 완전성은 별개다. 미보유·미래 후보에 대해서는 가능한 수치나 필요한 자원을 추정하지 않는다.

유효성 검사가 추가로 확인하는 범위:

- **특이점 발동 전:** `SpecGearSpace.CheckAscensionPrerequisites`는 일반 6성 Legendary의 활성화 전 레코드를 사용한다. 현재 강화와 재련 카운터를 같은 버전의 최대 단계·예산과 대조한다. 표시 옵션의 증가량 합으로 재련 카운터를 대신하지 않고, 이미 활성화된 값으로 과거를 복구하지 않는다. 두 조건을 충족해도 소모품·재화 보유나 +15 옵션 결과까지 검증한 것은 아니다. [5월 도입 안내](https://annoucements.outerplane.vagames.co.kr/2026/05/04/260506_update_en/) · [8월 순차 강화 안내](https://annoucements.outerplane.major7.kr/2026/08/24/0825pnen/)
- **전체 트랜스톤:** [공식 공개표](https://outerplane.helpshift.com/hc/en/4-outerplane/faq/36-in-game-equipment-reforge-and-rico-s-supply-shop-and-singularity-enhancement-15-option-probabilities-1779770763/)의 13개 타입을 기존 조립 축과 대조한다. 호출자가 일반 6성 Legendary의 전체 변환이라고 지정한 경우만 적용한다. 개별 변환의 유지 줄·드롭·제작 및 다른 파생 풀에는 적용하지 않는다.
- **보석:** 고정 Gear Solver 파생 `enhance.json`의 `gemSlots` 및 [해당 버전 캡처 스키마](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/wiki/Data-Schema.md#substats--gems)에 따른 전용장비·`ooparts`(탈리스만 표기) 보석 소켓의 *위치*를 비교한다. 빈 칸 패딩은 유지한다. 동일 보석 중복, 장비별 보석 종류 제한, 보석 획득·이동 비용은 판정하지 않는다. 누락된 파생 표를 슬롯 0개로 가정하지 않는다.
- **캐릭터:** 프로필은 유효 정의의 융합 및 계정 기아스 스탯 행을 노출한다. 미등록 융합 단계는 미확인이다. 레벨·초월·스킬 조건과 함께 검사할 수 있으나, 희소한 스탯 행을 모든 레벨의 해금표나 재료표로 간주하지 않는다.

가상 스탯만 존재하는 역탐색 결과에는 장비/성장 증인이 없다. 특정 수치에서 행동 순서가 만족됐다는 사실은 해당 스탯의 실현 가능성을 알려주지 않는다. 이 PR은 Runtime/Builder를 연결하거나 범용 역풀이를 추가하지 않는다. 성장 거래의 도달 가능성을 증명하려면 출처가 명확한 전이·재료표, 미확인 +15·혼돈 옵션 및 획득 사례, 계정 재료 스냅샷과 실게임 검증이 필요하다.
