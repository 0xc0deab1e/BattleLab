# Roadmap

이 문서는 현재 기반에서 다음에 검증하거나 확장할 기능과 기술 실험을 관리한다. 우선순위는 실제 플레이 요구, 관측과 개발 비용에 따라 바뀐다. 범위와 확정된 기술 결정은 [프로젝트 명세](project_spec.md), 모듈 경계는 [아키텍처](ARCHITECTURE.md), 작업별 조회 경로는 [문서 탐색](README.md)에 둔다. 아래 후보는 확정 명세나 구현 완료 약속이 아니다.

## 장기 목표: 통합 의사결정 지원

장기 목표는 사용자가 입력한 단일 시나리오를 분석하는 데서 나아가, 지금 가진 캐릭터와 장비, 게임 상황으로 어떤 선택을 할지 비교하는 것이다. [현재 분석](SIMULATION_GUIDE.md), [장비 배정](GEAR_OPTIMIZATION.md), [파티 편성](PARTY_OPTIMIZATION.md)은 각각 정해진 후보 공간을 평가하는 기반이다. 파티·장비·행동 정책을 결합해 추천하거나 실제 계정의 모든 대안을 다룬다는 뜻은 아니다.

| 목표 | 비교할 선택 | 남은 검증 |
| --- | --- | --- |
| [PvP](https://github.com/0xc0deab1e/BattleLab/issues/417) | 아레나 상대 선택, 보유 파티·장비 재배분, 행동과 확률 분기 후 대응, 공격 또는 리롤 | 정확한 상대 스탯을 쓰는 실험과 허용된 공개 정보만 쓰는 분석을 분리한다. 후자는 스탯 범위·복수 가설·확률분포를 비교한다. 탐색 중 승리 경로를 찾지 못한 것과 해당 범위의 불가능성 증명을 구분한다. |
| [PvE](https://github.com/0xc0deab1e/BattleLab/issues/418) | 미클리어 스테이지와 보스의 안정적인 공략, 제한 턴·행동의 누적 피해, 점수, 반복 파밍 효율, 이레귤러 침투전 노드 및 출전 자원 관리 | 보스 기믹, 실제 점수·시간·자원 비용과 웨이브 제약을 확인한 범위에서 평가한다. 이레귤러 침투전은 캐릭터별 침식 게이지·회복·노드 진행이 자원 제약이며 장비 재사용은 허용한다. |
| [계정 성장](https://github.com/0xc0deab1e/BattleLab/issues/419) | 목표 승률·클리어를 위한 스탯 경계, 성장·스킬 강화·초월·특수장비, 장비 강화·재련·교체, 신규 캐릭터의 전략적 가치와 한정 자원 배분 | 가상 스탯과 실제 조립 가능한 장비를 구분한다. 성장과 획득 비용의 근거를 남기고 서로 다른 PvP·PvE 목표 사이의 절충을 표시한다. |

[통합 목표](https://github.com/0xc0deab1e/BattleLab/issues/416)는 현재의 사용 범위를 넓히는 장기 방향이며 일정이나 알고리즘을 확정하지 않는다. 사용자가 다음 개발 영역을 판단할 수 있도록 확보한 기반, 새로 가능해지는 결정, 미충족 조건을 함께 기록한다. 개선 가능성이 있다는 사실만으로 구현 우선순위가 올라가지는 않는다. 작업 수가 늘거나 일부 PR이 병합되어도 목표의 달성 조건은 자동으로 바뀌지 않는다.

## 현재 기반 (2026-12-23)

기준은 [main ab77a01](https://github.com/0xc0deab1e/BattleLab/commit/ab77a01a679b7621d87a4a747e3a9ddc2737ec6c)이다. 구현 존재, 합성 재현, 실제 게임과의 동치는 구분한다. 변경별 상세 근거는 관련 Issue·PR 및 책임 문서에 둔다.

| 영역 | 확보한 기반 | 남은 범위 |
| --- | --- | --- |
| 엔진·Effect DSL | 공통 일반 공격 정산 경로, 수신자 최종 감소, 광역 대상별 방어 무시, 턴 종료 Break, 수신자별 연계 피해 예산, 장비·스킬 성장 효과, 실행/반응/협공 계약 ([#546](https://github.com/0xc0deab1e/BattleLab/pull/546), [#547](https://github.com/0xc0deab1e/BattleLab/pull/547), [#534](https://github.com/0xc0deab1e/BattleLab/pull/534), [#582](https://github.com/0xc0deab1e/BattleLab/pull/582)) | 게임 규칙 동치 및 미지원 효과. AG 최고값과 동적 후보 재정렬은 채택 개발 규칙이며 미확인 동률 등은 관측과 분리 |
| 콘텐츠·관측 | 버전별 정의·수치·등록·실행 근거, 수동 관측·기보 비교, GV903 구조 비교([#619](https://github.com/0xc0deab1e/BattleLab/pull/619)). 현행 상태는 [D7 장부](../content/packs/outerplane/observations/d7-blocker-registry.csv)에서 확인 | 개별 효과 누락·원본 충돌·실게임 검증. 장부 수는 전체 효과 또는 플레이어블 완성률이 아님 |
| 분석·PvP | 로비 JSON의 4자리 상대 가설과 양측 정책·편성 비교, Exact/Seed 및 초기 AG 층화 추정, 선택한 조건의 승패 기보, 동일 Seed 속도 교체 민감도. [#596](https://github.com/0xc0deab1e/BattleLab/pull/596) · [#625](https://github.com/0xc0deab1e/BattleLab/pull/625) · [#632](https://github.com/0xc0deab1e/BattleLab/pull/632) · [#642](https://github.com/0xc0deab1e/BattleLab/pull/642) | 실제 상대 정책·숨은 스탯·초기 AG 분포 및 승률 보정, 실제 공격/리롤 판단. 층화 표본은 Exact 보장이 아님 |
| PvE | 구스타프·키메라 13·글리시스 13·시치후샤 VH 부분 모델과 보유 편성 오프닝. 시치후샤 WG·독·피해 상한([#602](https://github.com/0xc0deab1e/BattleLab/pull/602), [#609](https://github.com/0xc0deab1e/BattleLab/pull/609), [#630](https://github.com/0xc0deab1e/BattleLab/pull/630), [#637](https://github.com/0xc0deab1e/BattleLab/pull/637)) | 전체 전투·점수·클리어, 월드 보스의 턴 제한·팀 전환·서포터 및 실제 모드 제약 [#645](https://github.com/0xc0deab1e/BattleLab/issues/645)–[#647](https://github.com/0xc0deab1e/BattleLab/issues/647) |
| 계정·성장 | 장비·스킬·재련·돌파·특이점 후보, [목표 스탯별 재련 우선 평가](OUTERPLANE_SPEC_SPACE.md)와 최소 장비 교체, 특수장비 비용 비교, 분쇄·입장·조건부 피해·손실 HP 방어구 세트([#563](https://github.com/0xc0deab1e/BattleLab/pull/563), [#622](https://github.com/0xc0deab1e/BattleLab/pull/622), [#641](https://github.com/0xc0deab1e/BattleLab/pull/641), [#643](https://github.com/0xc0deab1e/BattleLab/pull/643), [#644](https://github.com/0xc0deab1e/BattleLab/pull/644)) | 반격·흡혈 세트 [#639](https://github.com/0xc0deab1e/BattleLab/issues/639)·[#640](https://github.com/0xc0deab1e/BattleLab/issues/640), 일반 무기·장신구 전투 패시브 [#652](https://github.com/0xc0deab1e/BattleLab/issues/652), 실제 성장/획득 비용 및 표시값 동치 |
| UI·실행·저장 | 시나리오/기보/조건/비교 UI, Native/WASM/HTTP Native, IndexedDB/SQLite 작업공간. PvP 평가 보관·복원과 실제 경기 결과 입력([#600](https://github.com/0xc0deab1e/BattleLab/pull/600)), 동일 로비 편성 대조([#601](https://github.com/0xc0deab1e/BattleLab/pull/601)), 실제 로비 구조 기반 제한 검수([D374](D374_PVP_LOBBY_DOGFOOD.md)) | 실제 보유 편성의 추천 및 결과 검증, 원격 운영은 필요 시 |
| 검증·성능·연구 | Native 회귀·속성 테스트·Chromium Native/WASM/HTTP 비교 및 변경 영향 선택 CI. 탐색 및 데이터 모델링·물리 질의·저장 연구를 별도 기록 | 실제 문제가 드러난 부분만 개선. 미확정 실게임 수치·모드와 병목은 확인이 선행되며 기술 실험의 제품 도입과 구분 |

관련 문서: [Runtime](RUNTIME_PROTOCOL.md), [엔진](ENGINE_GUIDE.md), [DSL](DSL_GUIDE.md), [시뮬레이션](SIMULATION_GUIDE.md), [Import](OUTERPLANE_IMPORT.md), [UI](UI_GUIDE.md), [벤치마크](BENCHMARKS.md), [콘텐츠 장부](../content/packs/outerplane/observations/d7-blocker-registry.csv). 원본 관측·사용자의 계정 및 장비 식별 정보는 저장소에 공개하지 않는다.

### 개발 의제의 구체화

현재 최우선 제품 흐름은 아레나의 로비 상대를 내 편성으로 비교하는 것이다. 우선순위는 인출 시 평가하며 다른 분야의 독립적인 착수 가능 작업을 제외하지 않는다. 다음은 기존 목표를 실제 판단 흐름으로 구체화한 것이지 신규 기능의 구현 완료나 고정 일정을 뜻하지 않는다.

- **PvP** — 상대별 조건부 결과를 정책·성장 가설과 연결하고, 결과 차이의 원인을 기보에서 설명한다. 예측 당시 입력/가정과 이후 실제 결과의 대조, 공격·리롤 기준 및 편성 대안을 분리한다. 실제 게임 상대의 행동 정책 또는 스탯을 확정하지 않는다.
- **PvE** — 사용자가 선택한 실제 콘텐츠의 목표를 먼저 정의하고, 기존 공개 부분 모델과 보유 편성의 연결 [#587](https://github.com/0xc0deab1e/BattleLab/issues/587)을 사용한다. 부분 오프닝과 전체 보스 전투·클리어 가능성을 구분하고, 확인되지 않은 피해·웨이브·점수 공식을 임의 구현하지 않는다. 시치후샤의 실제 목표와 대표 보스/스테이지를 구체화한다. 이레귤러 침투전은 노드 침식률에 따른 캐릭터 출전 게이지 소모(0%에서 출전 불가), 회복 및 제한 쿼터의 노드 완료 문제다. 장비는 재사용한다. 일반화한 장비 재사용 금지·다전투 공동 배정 연구의 확대는 12/18 결정에 따라 중단한다. 이전 #494 등의 결과는 이력으로 보존하되 이 목적의 완료 근거로 보지 않는다.
- **성장** — 기존 전투 후보와 비용 표시를 조합해 실제 사용하는 교본·골드·확인된 장비 성장 대안을 비교한다. 미확인 비용·실현 가능성은 분리하고 비용 모델이나 획득 경로 연구를 불필요하게 확대하지 않는다.
- **실사용·작업공간** — #584 및 #586의 로비 정책·가설 평가와 비교 저장·복원 및 실제 승패 입력을 제공한다. [D374](D374_PVP_LOBBY_DOGFOOD.md)는 실제 로비 구조와 합성 아군으로 흐름을 확인한 기록이며 실제 사용자 편성의 공격 추천 성공을 뜻하지 않는다. 별도 입력·결과를 현재 계정과 혼동하지 않는다.
- **콘텐츠 유지보수** — 기존 D35 버전 비교 및 D7 blocker 검수 경로를 실제 공개 패치의 변경 대상에 적용한다. 실패한 증거나 새 규칙은 해당되는 기존 장부·이슈에 반영하고, 변경 없는 데이터의 재구축 및 전체 장부의 일괄 Issue 변환을 피한다.

다음 절 및 기술 후보의 과거 D/C 번호와 수치는 해당 작업 당시의 근거다. 최신 상태 판정은 위의 기준·관련 Issue·책임 문서·장부로 확인한다.

## 가까운 시일 내 탐색할 문제

### 콘텐츠 정합성과 게임 관측

- 캐릭터별 공격 계수 보완 및 기존 효과의 독립 검수. 진행 중인 별도 콘텐츠 작업은 완료로 간주하지 않는다.
- [피해 데이터](DAMAGE_DATA.md)의 출처·버전 경계를 유지하고, 고정된 Outerpedia `characters.json`과 `buffs.json`의 레벨별 수치·타격 구성·효과 참조를 대조한다. 회복/실드의 기준 스탯, 쿨타임, 대상, AP·게이지, 지속시간, 버스트 대체/계승, 초월 및 장비를 구분한다.
- [콘텐츠 검수](OUTERPLANE_CONTENT_AUDIT.md)와 캐릭터별 관측 문서의 미지원 항목을 최신 DSL과 다시 대조한다. 자동 비교는 반복 가능한 수치·참조 규칙부터 도입하고 불일치, 미지원, 자료 충돌, 관측 필요를 구분한다. 공개 자료와 최신 공식 설명이 충돌하면 근거 없이 덮어쓰지 않는다. 이용 조건 및 데이터 재사용 범위를 확인한다.
- 소수 캐릭터의 속도·초기 게이지·동률·추가 턴·반응 순서를 실제 게임에서 관측하고 기준 엔진과 다른 상태 전이를 고정 Fixture로 남긴다.
- 회피·치명타의 타격 간 공유, 다단 히트의 피해 상한 및 반응 단위, 복합 상태 전환·분담 우선순위는 [통합 검수](ENGINE_INTEGRATION_AUDIT.md)의 후속 실측 후보다. 피해 실측 계획은 아래 절을 따른다.
- AP·CP의 초기값·상한·발동 경계를 합성 시나리오에서 선언할 수 있다. 직업별 수급, 동일 속성 편성 보정, 장비·탈리스만 효과, 자동 행동과 클립의 획득 단위는 실제 관측을 확보해 콘텐츠에 반영한다. [AP·CP 자원 규칙](DSL_GUIDE.md#apcp-자원-규칙)
- D3는 탈리스만 15계열과 원본 장비 ID 82개를 등록·매핑한다. 실행 가능한 효과와 강화 경계, 당시 미지원이던 동적 피해 범위·자동 행동·팀 주옵션·일반 장착 문서 공급의 기준은 [D3 감사](../content/packs/outerplane/observations/talisman-audit-gv1-11-801.md)에 구분한다. 현행은 [Import](OUTERPLANE_IMPORT.md)와 통합 장부를 참조한다.
- D2는 OUTERPLANE 132종의 숨은 참가 스킬, 역할별 효과 및 시나리오 수동 개시를 제공한다. 확인한 공통 클립과 Finisher 전용 피해만 정량화했으며, 공중/지상 선택·실제 다음 참가자 조건·모드별 CP·PvP·체인 고유 브레이크는 확인 대상으로 남긴다. C6의 체인 수명을 사용하는 원본 효과 반영은 D6에서 수행한다. [D2 체인 감사와 작성 예제](../content/packs/outerplane/observations/chain-audit-gv1-11-801.md) · [C2 실행 계약](ENGINE_GUIDE.md#체인-공격-실행-경계)
- C8.4는 사망·부활·명시적 WG 회복과 중간 결정 재개에서 활성 Break를 검증한다. 번호 슬롯의 최초 선언, 슬롯 미지정 및 현재 궁극기 참조를 합성 시나리오에서 확인한다. [효과 DSL](DSL_GUIDE.md#궁극기-강화-효과-해제와-후속-공격)

### 분석 조건과 결과 설명

기존 [Analysis](../src/BattleLab.Content/Analysis.fs)의 함수형 Predicate/Metric과 제약·목적함수, [Search](../src/BattleLab.Content/Search.fs), [Sweep](../src/BattleLab.Content/Sweep.fs), [SeedAnalysis](../src/BattleLab.Content/SeedAnalysis.fs), [ExactAnalysis](../src/BattleLab.Content/ExactAnalysis.fs)를 재사용한다. 기존 실행·정책 모델을 중복 구현하지 않는다.

[Analysis AST](SIMULATION_GUIDE.md#선언적-사건-조건)는 사건 순서와 N번째 사건 경계, 체크포인트 상태·수치 비교, AND/OR/NOT 및 수치 지표의 최대화·최소화를 지원한다. 기존 분석 경로에서 미산정 HP, 관측되지 않은 경계와 탐색 제한을 구분한다.

| 작업 항목 | 최소 검증 가능한 결과 |
| --- | --- |
| 반례·실패 진단 | 실패한 조건, 관련 사건 및 입력, 재현 가능한 Seed 또는 정확 확률 경로를 출력. 탐색 제한·미완료·미산정 피해를 실패나 성공으로 단정하지 않음 |
| 정규화된 자연어 표현 | 유효한 AST를 자연어로 표시해 대상, 스킬, 시간·확률 조건과 최적화 목적의 해석을 확인 |
| 통제 자연어 파서 | [D36 제한 문법](ANALYSIS_TEXT.md)으로 기존 분석 AST를 왕복하고 현재 편성의 참조 오류와 모호성을 진단. 자유 문장이나 동의어 추측은 미포함 |
| 외부 Analysis DSL·GUI | 같은 분석 모델을 공유하는 텍스트/조건 빌더를 필요에 따라 도입. Effect DSL과 책임을 분리 |
| A3 [스탯 역탐색](SIMULATION_GUIDE.md#목표에서-입력-스탯-역탐색) | 기존 Sweep·Seed·Exact 결과로 최소 확인 후보, 격자 증명, 인접 실패 경계와 미탐색 범위를 제시 |
| 장비·편성·정책 최적화 | 실제 Import 장비 제약을 연결하고 탐색 공간, 목적함수, 정책 정보 접근 범위와 계산 비용을 명시 |

자연어 및 외부 표현 문법은 향후 사용 사례에 맞춰 설계한다. LLM을 도입할 경우 자연어를 검증 가능한 분석 조건으로 변환하는 선택적 인터페이스로 활용할 수 있다.

A2의 [실패 진단과 반례](SIMULATION_GUIDE.md#실패-진단과-반례)는 실패 조건과 관련 사건을 표시하고, 입력과 Seed 또는 정확 확률 분기 경로를 반환한다. 대표 사례는 기존 분석 집계와 함께 조회한다.

A2.1은 명명된 조건에 A1의 삼값 판정을 연결한다. [Runtime 계약](RUNTIME_PROTOCOL.md)은 미확정·제약 제외와 정확 확률의 성공 상·하한을 구분한다.

## 기능 확장 방향

A2.3은 [상태 인스턴스·스택·내부 값](ANALYSIS_RUNTIME_AST.md#목표와-제약)을 각각 조회하며 스택 변경 사건을 분석한다. D17의 산타 걸프렌드 루나 상자 누적을 회귀 검증에 사용한다.

- **전투와 데이터** — 기존 AST와 Interpreter를 필요한 효과에 맞춰 확장하고 캐릭터·장비·초월 및 전투 전용 옵션을 정합하게 조립한다. 등록된 계정 Import와 UI를 기반으로 실제 스탯 대조, 수집 가능성 및 읽기 전용 수집·갱신을 검토한다. Gear Solver 및 Outerpedia의 구조·이용 조건을 참고하되 계정 자료와 전투 동적 자료를 별도로 취급한다.
- **시나리오 분석** — 기존 행동 순서 비교를 바탕으로 상태·이벤트 로그 탐색, 가설별 결과 비교, 탐색 반례 및 분석 조건 UX를 확장한다. 피해 미산정 여부와 탐색 완전성을 별도 표시한다.
- **성능** — [벤치마크](BENCHMARKS.md)의 기존 기준을 반복 측정하고 할당, 상태 복사, Trace, 정확 수치 연산, DTO 투영 및 Interop의 기여를 분리한다. 탐색 노드 수와 메모리 비용을 측정한 뒤 최적화하며 Native/WASM 동치성을 검증한다.
- **애플리케이션** — 채택한 REST/OpenAPI·SQLite·EC2 방향은 실제 중앙 저장 및 기기 간 조회 요구에 따라 연결한다. 브라우저 실행을 대체해야 한다는 전제는 두지 않는다.

### 공통 장비 콘텐츠

- C8.5는 [장비 계열의 강화별 정적 스탯](DSL_GUIDE.md#초월-hp-보정)을 합성한다. [D12에서 보류한 여섯 종의 정적 스탯](OUTERPLANE_D13_STATIC_EQUIPMENT.md)에 적용했다.

공통 장비 정의 한 개를 여러 캐릭터가 장착할 수 있다. D3는 탈리스만 효과를 공통 문서에 등록하고 성급·강화별 교체와 추가 효과를 선언한다. C5의 팩 공통 자원 규칙도 장비와 같은 Trigger 목록 구성 및 ID 범위 부여 방식을 사용한다. [공통 장비 정의](DSL_GUIDE.md#공통-장비-정의)

### 피해 정책의 동적 합성

C4에서 스킬 단계·해금·버스트·공통 장비의 속성별 패치, 행동 시작 조건, 개별 피해·접촉의 정책 재정의를 제공한다. D4는 [132종 피해 정책 감사](../content/packs/outerplane/observations/damage-policy-audit-gv1-11-801.md)와 실제 콘텐츠 실행 예제를 제공한다. 루나 형태와 비엘라 초월·버스트 합성을 실제 피해·반응·탈리스만과 대조했다. 확률형 억제, 실제 게임의 추가타 및 체인 경계는 남은 관측 또는 실행 계약 과제다. 다른 캐릭터의 자동 행동에 전달되는 WG 보정은 C5, 체인 전체 종료 시점은 C6에서 제공하고, 실제 치명·빗나감 정책은 관측 대상으로 남긴다. [C4 DSL과 합성 예제](DSL_GUIDE.md#피해-정책-패치)

### 공통 자원 규칙과 자동 행동

C5에서 팩 공통 Trigger의 시나리오 활성화, 참가자·팀별 발동 이력, 직접 부모 행동 참조, 자동 행동을 실행하는 아군에 대한 WG 가산·비율 보정을 제공한다. D1 이후 일반 S1과 자동 기본기의 분기는 C3의 행동 종류로, 스킬별 강화·버스트 값은 기존 스킬 변경으로, 광역 수급은 C4의 피해 사건 범위로 표현할 수 있다. [D5 감사](../content/packs/outerplane/observations/resource-auto-action-d5-gv1.11.801.md)는 선택 S1 WG 131종, 제한적으로 선택하는 직업 AP·관측 CP, 캐릭터와 장비의 확인된 자동 WG 분기를 반영한다. 마법형 내재 AP·버스트 CP 지급 경계, 추가 턴·팀 편성 CP, 비율 WG의 정수화와 레이 전용장비의 적 표지는 여전히 검증 대상이다. [C5 DSL](DSL_GUIDE.md#팩-공통-자원-규칙) · [D1 원본 대조](../content/packs/outerplane/observations/resource-audit-gv1.11.801.md)

### 공통 체인 개시와 전체 종료

C6에서 공통 개시 정의를 시나리오와 기존 Import 참가자에 결합한다. 실행 기록은 예약 순서, 실행·취소 결과, 전체 완료 사건과 체인 전용 상태 수명을 제공한다. [D6](../content/packs/outerplane/observations/chain-completion-d6-gv1-11-801.md)는 실제 PvE 공통 개시 문서와 리샤·로나·베스·브린·카논의 전체 종료 상태를 반영했다. 데미우르고스 루나 백야의 체인 타격은 정량, 극야는 비정량이다. 다음 참가자 효과의 실제 대상, 모드별 개시 자격·CP, 일반 PvP 지원, 치명·빗나감·공중/지상 클립과 미확인 계수는 추가 관측이 필요하다. [C6 DSL](DSL_GUIDE.md#공통-개시기) · [D2 감사 기록](../content/packs/outerplane/observations/chain-audit-gv1-11-801.md)

## 필요가 생겼을 때 도입할 기능

기본 입력 검증은 Import와 외부 DSL에 포함되어 있다. 범용 검증 프레임워크나 추가 서비스는 실제 필요를 근거로 결정한다.

| 실제 필요 | 검토 대상 |
| --- | --- |
| 스냅샷 사이에 계정 상태를 갱신해야 함 | 변경 저널과 Fold, 누락·중복 처리, 전체 스냅샷 재동기화 |
| 여러 스키마 버전을 동시에 운영하거나 반복 갱신이 필요해짐 | 다중 버전 지원, 자동 마이그레이션, 하위 호환성 계약, Expand and Contract, 자동 갱신·충돌·승인 처리 |
| 캐릭터·장비·스킬·효과의 읽기 관계가 복잡해짐 | 조회 영역의 GraphQL 및 필요한 범위의 계약 정리 |
| 서버 실행 경로가 추가됨 | 기존 브라우저 실행과 서버 실행 선택·비교, 측정 후 자동 실행 위치 검토 |
| 큰 결과나 반복 실행으로 저장·계산 비용이 커짐 | IndexedDB, 결과 캐시, 네트워크·직렬화 비용 측정 |
| 장시간 분석과 동시 작업이 생김 | 진행 상태·취소, 작업 큐, 필요한 경우 서비스 분리·Redis·S3 |
| WASM 다운로드 용량이 사용성을 제한함 | 기존 AOT+Trimming 실험을 바탕으로 개별 효과와 배포 압축 검증 |

기존 CI와 [속성 기반 테스트](PROPERTY_TESTING.md)는 유지한다. 추가 Lint, UI 검증 범위 또는 콘텐츠 정적 검사 게이트는 반복적으로 발생하는 결함과 비용을 근거로 확대한다.

## 기술 실험 및 장기 연구 후보

아래 주제는 독립적으로 선택할 수 있다. 실험에서는 관측 또는 검증 사례를 정하고 기준 구현과 결과를 비교한다.

| 주제 | 실험 후보 |
| --- | --- |
| 함수형 모델링 | Discriminated Union, Pattern Matching, Recursion·Tail Recursion, Fold, Function Composition, Computation Expression, Immutable State와 Mutable State 비교 |
| DSL과 의미론 | 기존 외부 DSL(FParsec)의 표현과 의미 검증 확장, Internal DSL, IR 도입과 AST·IR Transformation |
| 명령 수준 최적화 | Instruction Fusion, Constant Folding, Partial Evaluation, Dead Operation Elimination. 동치성 기준은 [아키텍처](ARCHITECTURE.md)의 검증 원칙을 따른다. |
| 자료구조와 실행 | Array·Record·Struct, Bitmask, List·Deque·Ring Buffer, 가변·불변 상태, 병렬 처리 및 SIMD |
| 반복 실행 최적화 | Cycle Detection, 반복 콤보 감지, Fast-forward, Memoization 및 State Hashing. 이후 계산에 영향을 주는 전체 상태와 종료 조건을 포함할 수 있는지 평가한다. |
| 게임 트리와 탐색 | DFS·BFS, Branch and Bound, Minimax, Alpha-Beta Pruning, Expectimax, Monte Carlo Tree Search, Beam Search, Transposition Table, Evaluation Function. 행동 주체, 확률과 목표에 맞춰 전제가 성립하는 알고리즘을 선택한다. |
| 검증과 성능 | Property-based Testing, Differential Testing, 관측 기반 Regression Fixture, BenchmarkDotNet, 브라우저 성능 측정, Native .NET·WASM 비교, WASM Interpreter·AOT 비교 |
| 애플리케이션과 인프라 | SQLite에서 PostgreSQL로 전환, Native·WASM 공통 실행 계약, 자동·수동 데이터 갱신, 클라이언트 캐싱, 네트워크·직렬화 비용 최적화 |

### 통합 의사결정에서 파생되는 연구 질문

| 연구 범위 | 현재 기반과 검증할 질문 |
| --- | --- |
| [통합 최적화 및 의사결정 이론](https://github.com/0xc0deab1e/BattleLab/issues/420) | 유한 장비·파티 후보 비교를 기준선으로, 편성·장비·행동 정책을 결합할 때 제약 충족, 정수·조합 최적화가 어떤 이점을 주는지 본다. Robust/Stochastic 비교, Pareto Frontier, 민감도 및 정보 가치, 장기 성장 자원 배분은 평가할 후보이지 채택한 해법이 아니다. |
| [불확실성과 탐색](https://github.com/0xc0deab1e/BattleLab/issues/421) | [R4](RESEARCH_SEARCH_COMPARISON.md)의 합성 정책·게임 트리 대조에서 시작한다. Belief State, 상대 스탯·정책 추정, 확률 분기 예산·조건부 표본 추출·분산 감소 및 실전 평가 함수는 공개 정보와 숨은 상태를 구분한 동일 입력에서 비교한다. |
| [실행 재개와 분기 공유](https://github.com/0xc0deab1e/BattleLab/issues/422) | [R8](RESEARCH_EXACT_RESUME.md)은 제품 Exact의 구간 재실행을 관측하고 AP 중심 제한 모델을 Native에서 비교했다. Continuation-Passing Style, 명시적 상태 머신, 중단·재개와 체크포인트·접두부 공유, 컴파일 결과·실행 계획 재사용은 제품 채택과 별개다. 상태·사건·난수·질량·예산을 같은 의미로 보존하는지 검증한다. |
| [기보 기반 역탐색과 관측](https://github.com/0xc0deab1e/BattleLab/issues/423) | 결과 비교와 스탯 역탐색을 바탕으로 가능한 입력·행동 경로, 주요 사건·변곡점을 조사한다. 최초 차이는 인과관계가 아니다. 규칙·계수 보정은 별도 실게임 관측과 기존 피해량 보정 연구로 검증한다. |

기술 탐구는 실사용과 별개의 목적이다. 현재 불필요한 기술 연구의 인출은 유보하며, 구체적인 실제 문제의 해결을 우선한다. 특정 접근법의 실험 가치가 곧 실제 플레이 지원 기능의 필요성이나 구현 약속을 뜻하지 않는다. 기존 탐색·편성·관측 연구와 연결하되 같은 기술을 여러 곳에서 별도 작업으로 관리하지 않는다.

### 데이터 모델링·저장·분석 연구

[T-DATA](https://github.com/0xc0deab1e/BattleLab/issues/453)는 대량 전투 데이터와 게임 정의를 대상으로 하는 독립적인 기술 탐구 목표다. 제품의 저장소 교체나 운영 부하를 착수 조건으로 삼지 않는다.

| 연구 후보 | 비교 및 검증 범위 |
| --- | --- |
| [전투 데이터 모델링](https://github.com/0xc0deab1e/BattleLab/issues/454) | 기존 Runtime에서 재현 가능한 데이터셋을 생성하고 JSON, 정규화 관계형 모델, 비정규화 이벤트, Snapshot/Delta, 컬럼 저장의 의미·적재·조회·복원 비용을 비교한다. |
| [질의 실행 및 물리적 최적화](https://github.com/0xc0deab1e/BattleLab/issues/455) | 복합·커버링 인덱스, 조인, 카디널리티 추정, 윈도 함수, 파티셔닝, 사전 집계를 실제 데이터 분포와 규모별 실행 계획 및 비용으로 비교한다. |
| [전투 데이터 마이닝](https://github.com/0xc0deab1e/BattleLab/issues/456) | 승패·피해·행동·상태별 집계, 조건부 결과와 순차 패턴을 분석한다. 입력 분포·선택 편향을 기록하고 독립 실행과 통제 비교로 가설을 검증한다. 상관관계는 인과나 실게임 검증이 아니다. |
| [시간적 데이터 모델링](https://github.com/0xc0deab1e/BattleLab/issues/457) | 게임·콘텐츠·엔진 버전 및 관측·기록·실행 시점을 구분하고 Temporal/Bitemporal, Snapshot/Delta, 내용 주소화 및 과거 조회·재현을 비교한다. |
| [영속 결과 재사용](https://github.com/0xc0deab1e/BattleLab/issues/458) | 전체 실행, 후보 평가, 중간 상태, 접두부, 집계의 저장·조회와 재계산 비용 및 적중률·무효화·보존 정책을 비교한다. 기존 실행 내부 재사용 연구와 구분한다. |
| [저장·분석 기술 비교](https://github.com/0xc0deab1e/BattleLab/issues/459) | SQLite, PostgreSQL, DuckDB, 컬럼형 DB, Parquet 및 F# 메모리 집계를 동일 데이터·질의 의미에서 비교한다. 기술 선택은 실험 결과에 따른다. |
| [동시성·트랜잭션](https://github.com/0xc0deab1e/BattleLab/issues/460) | 단건/배치 적재, 트랜잭션 크기, 동시 읽기·쓰기, WAL/MVCC, 경합·복구 및 멱등적 갱신을 비교한다. 계정 증분 갱신 연구에는 정제·합성 입력을 사용한다. |

공통 데이터셋과 대표 질의를 먼저 정의하면 모델링·질의·패턴 분석·저장 기술·동시성 연구에서 재사용할 수 있다. 시간적 모델링과 영속 결과 재사용은 별도로 진행할 수 있다. 기존 Runtime 결과와 F# 집계를 기준선으로 삼고, 데이터 규모·분포·측정 환경·실행 계획·원시 결과·재현 명령을 기록한다. 사건 순서, 미산정 값, 종료 조건, Seed, 정확 확률 질량과 탐색 예산의 의미를 보존하며 실제 계정 데이터는 저장소에 포함하지 않는다.

T-INFRA(#403)는 제품 운영과 저장 기술 채택, PLAY-CATALOG(#377)는 공개 정의 갱신, PLAY-PERSIST(#384)는 작업공간 복원, T-REPEAT(#405)와 T-EXECUTION(#422)는 실행 내부 재사용, T-OBS-INFERENCE(#423)는 관측 역추론을 담당한다. T-DATA는 이들의 기존 계약을 재사용하고 영속 데이터의 표현·질의·분석 비용을 연구한다. 제품 적용은 별도의 결정이며 기존 SQLite 및 엔진 I/O 독립성을 변경하지 않는다.

## 피해량 보정 연구

- 동일한 스킬·스탯·상태·대상 조건을 고정해 피해를 반복 측정한다. 게임 버전, 공격·방어 스탯, 강화, 치명타·버프 조건과 실제 피해를 기록한다.
- 동일 조건의 편차에서 난수 보정 가능성을 조사한다. 공통 피해 공식과 스킬별 계수를 역추정하고, 추정에 쓰지 않은 관측과 기존 순방향 시뮬레이션을 비교한다.
- 조건별 잔차로 후보 모델을 비교하고 식별하기 어려운 계수와 적용 계층은 가설로 남긴다. 기본 공식과 출처는 [피해 공식](game/DAMAGE_FORMULA.md)에 둔다.

## 결정 시점과 문서 확장

새로운 추상화·자료구조·최적화는 구체적인 요구나 측정에서 출발하고, 변경 전후 상태·사건·난수·절삭 결과의 동치성을 검증한다. 기존 엔진, 콘텐츠, Import 및 Runtime의 책임을 유지한다. 분석의 게임 규칙과 의미를 바꾸는 결정은 근거와 대안을 기록한다.

상세 구현·관측 결과는 각 책임 문서에 두고 이 로드맵에는 남은 과제와 실험 방향을 기록한다. 데이터 갱신 방식, DTO/DB 접근, EC2 운영 및 서비스 공개 범위 등 전체 미결정 사항은 [프로젝트 명세](project_spec.md)에 둔다.

## OUTERPLANE 콘텐츠 잔여 작업

[통합 blocker 관리표](../content/packs/outerplane/observations/d7-blocker-registry.csv)를 현재 상태의 기준으로 사용한다. 과거 D0~D6 감사 문서는 당시 근거와 회귀 이력을 보존한다. 현재 분모·재현 명령은 [D7 지원 현황](OUTERPLANE_D7_CONTENT_STATUS.md), 신규 엔진 계약과 인게임 관측 순서는 [후속 작업](OUTERPLANE_D7_FOLLOWUP.md)을 참조한다.

[D7.1 검증기 경계](OUTERPLANE_D71_VERIFIER.md)와 [네 축 지원 지표](OUTERPLANE_D71_COVERAGE.md)는 선언 형태, 원본 대응, 실행 근거, 실게임 동치를 서로 다른 증거로 관리한다.

[D8 콘텐츠 재검토](OUTERPLANE_D8_CONTENT_REVIEW.md)와 [후속 엔진 계약 인계](OUTERPLANE_D8_ENGINE_HANDOFF.md)는 현 계약에서 반영한 효과와 읽기 계약·실게임 관측이 필요한 경계를 구분한다.
