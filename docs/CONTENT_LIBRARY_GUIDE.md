# 콘텐츠 라이브러리

시나리오 빌더에서 **콘텐츠 라이브러리**를 펼쳐 패키지를 필터링하고, 표시 이름·현지화 이름·정의 ID로 검색한다. **라이브러리 정의 조회**로 현재 DSL과 함께 정의를 검증하고 기본 스탯, 스킬·강화 범위, 성장·장비 조건을 확인한다. **라이브러리 참가 추가**는 검증 후 새 인스턴스를 만든다. 같은 정의를 여러 번 추가할 수 있고, 인스턴스별 덮어쓰기와 초기 조건은 기존 빌더에서 설정한다. [시나리오 빌더 가이드](SCENARIO_BUILDER_GUIDE.md)

패키지와 등록 파일은 `content/packs/<id>/`에 둔다. 합성 패키지는 6개 객체, 공통 상태 5개, Relay 상호작용과 강화·성장·장비 조건 및 대기 검증 시나리오를 포함한다. `outerplane` 패키지에는 삼장법사 아메와 데미우르고스 루나의 부분 분석 모델을 등록했다. [아메 구현과 관측](../content/packs/outerplane/observations/mystic-sage-ame.md) · [루나 구현과 관측](../content/packs/outerplane/observations/demiurge-luna.md) 튜토리얼과 기존 회귀 예제는 `examples/`에 둔다.

## Manifest v1

배포 Manifest에는 `schemaVersion`, 디렉터리와 같은 `id`, `name`, `version`, `entries`, `scenarios`가 있다. 합성 팩은 단일 `manifest.json`을 사용한다. OUTERPLANE 팩은 메타데이터만 담은 `pack.json`과 독립된 `registrations/*.json`을 사용하며, 두 형식을 같은 팩에서 혼용하지 않는다.

등록 파일은 하나 이상의 `entries` 또는 `scenarios`를 포함한다. 캐릭터의 정의·고유 상태·회귀 시나리오는 캐릭터 ID 파일에 모으고, 공유 상태와 여러 캐릭터를 묶는 시나리오는 별도 파일에 둔다. 스테이징은 파일명 순으로 조합한 뒤 기존 Manifest v1과 전체 의존성 검사를 적용한다. 조립된 Manifest는 Git에 저장하지 않는다. 콘텐츠 PR에서 버전을 올리지 않고 릴리스에서 한 번만 변경한다. 같은 버전에서 수정된 DSL 파일은 URL의 파일 해시로 구분한다. 등록 파일을 나누는 마이그레이션 자체로는 버전을 올리지 않는다.

정의 등록에는 다음을 기록한다.

| 필드 | 역할 |
| --- | --- |
| `id`, `kind`, `file` | 정의 또는 문서 ID, `unit`·`status`·`equipment`·`rules`·`chain_opener`, 상대 `.battle` 경로 |
| `name`, `localizedNames` | 표시 이름과 선택적 언어별 이름 |
| `dependencies` | `pack-id/definition-id` 형식의 직접 의존성 |
| `implementation`, `verification` | Draft·Partial·Implemented, Untested·Tested·Observed의 두 축 |
| `sources`, `baseline`, `scope`, `evidence` | 출처, 버전 또는 관측 시점, 명세 범위, 효과별 근거 |
| `limitations`, `omissions` | 알려진 제약과 미구현 항목의 명세·필요 기능·영향·추가 관측 |
| `observations` | Observed일 때 필요한 관측 기록의 상대 경로 |

정의 한 개마다 문서 한 개를 두고 실제 스탯·스킬·효과는 DSL에 작성한다. `scenarios`의 각 항목에는 ID, 파일, 루트 정의 목록과 설명을 둔다. 등록한 시나리오와 같은 위치에 `.expected.json`을 작성해 Seed, 소비 턴, 전투 결과, 객체의 HP와 스킬 사용 순서를 고정한다.

공통 상태는 `outerplane-` ID로 등록하고 각 캐릭터의 의존성에서 참조한다. 아메와 루나는 불사를 공유하므로 같은 대상에게 다시 부여하면 기존 지속시간 갱신 정책을 따른다. 공격력 증가, 치명 확률 증가, 무적, 소생, 일반 효과 저항 증가도 공통 정의에 둔다. 델타의 입장 저항은 해제 불가와 부여 턴 차감 예외가 있는 별도 효과로 유지한다. 캐릭터 고유 형태, 만다라, 성장 보정과 내부 누적 상태는 해당 캐릭터가 소유한다.

OUTERPLANE 팩 0.4.0부터 이전 상태 ID를 직접 참조하는 사용자 DSL은 대응하는 공통 ID로 갱신해야 한다. 기절과 Ether Boost는 기존 공통 ID를 사용한다.

팩 0.5.0은 `outerplane-defense-down`(방어력 −50%), `outerplane-speed-up`(속도 +30%), `outerplane-heal-block`(회복 불가)을 제공한다. 회복 불가 상태의 `(blocks_healing true)`는 활성 상태 동안 일반 `heal` 연산을 차단한다. 부활은 별도 연산이다.

경로는 소문자 영문·숫자·하이픈·언더스코어의 상대 디렉터리와 파일 이름을 사용한다. 절대 경로, URL, 역슬래시, 상위 디렉터리 이동과 패키지 밖으로 해석되는 링크를 거부한다. 상태와 객체는 각각 DSL에 정의된 ID 공간을 유지하고, 패키지 안의 등록 ID는 고유하다. 다른 패키지에 같은 종류와 ID가 있으면 인덱스 생성을 거부한다.

## 의존성과 배포

패키지/정의 참조를 정렬해 의존성부터 순회하며 문서를 한 번씩 반환한다. 누락·순환·중복 정의를 실패로 처리한다. 사용자 문서와 등록 문서를 함께 검증하며, 같은 파일이 완전히 동일하면 한 번만 전달하고 내용이 다르면 충돌을 표시한다. 파일명이 달라도 DSL 정의 ID가 충돌하면 기존 컴파일러 오류를 표시한다. 사용자 편집 문서는 그대로 유지된다.

`npm run stage`는 Manifest와 실제 파일을 검사한 뒤 정적 인덱스와 콘텐츠를 만든다. 인덱스는 라이브러리를 열 때 읽고, DSL은 선택한 의존성만 불러온다. 요청 주소에는 버전과 파일 해시가 들어간다. WASM은 첫 Runtime 호출에서 기존 방식으로 시작한다. `npm run verify:library`는 각 정의의 의존성만으로 카탈로그를 컴파일하고 모든 등록 검증 시나리오의 기대 결과를 검사한다. 브라우저 비교는 `npm run verify`와 `npm run verify:ui`에 포함된다. [브라우저 빌드](WASM_GUIDE.md)

### 공통 장비 문서

독립 `(equipment ID ...)` 문서는 시나리오 또는 등록 정의의 DSL 의존성으로 함께 전달할 수 있다. Runtime `catalog`의 `equipment` 배열에서 ID·표시 이름·파일 위치를 확인한다. 장비만 담은 문서는 등록의 `kind: "equipment"`로 식별하며 카탈로그의 실행 원본으로 유지한다. 기존 의존성 목록에서 장비 문서를 명시하면 해당 시나리오의 실행 입력에 포함된다. 장착 ID가 장비 문서의 자동 로딩을 요청하는 것은 아니다. [실제 탈리스만 예제](../content/packs/outerplane/scenarios/ame-mages-charm.battle) 참가자의 `(equipment ...)` 장착 ID가 해당 정의를 선택한다. [공통 장비 문법](DSL_GUIDE.md#공통-장비-정의)

`rules` 등록은 `(rule …)`만 담은 문서 하나를 가리킨다. 한 문서의 여러 규칙은 카탈로그에서 각각의 DSL ID와 원본 위치를 가진다. `chain_opener` 등록은 같은 ID의 `(chain_opener …)` 한 개를 가리킨다. 두 종류 모두 장비와 같은 의존성 해석 및 버전별 문서 로더를 사용한다. 등록 시나리오의 `definitions`에 필요한 항목만 넣는다. 실행 시 활성화하는 규칙과 체인은 시나리오의 `enable_rule` 및 `enable_chain`으로 결정한다. [공통 규칙 문법](DSL_GUIDE.md#apcp-자원-규칙)

라이브러리로 실행한 결과에는 패키지 버전, 정의, 구현·검증 상태, 제약과 WASM 부팅 자산 SHA-256이 기록된다. 참가 설정의 원본은 실행 DSL이며, Seed와 실제 제출 행동 이력은 기존 결과에 함께 보관된다. 저장한 결과의 패키지 메타데이터는 새 인덱스로 다시 조회하지 않는다. 빌더에서 펼친 편집용 DSL은 독립 문서이며, 브라우저에서 다시 불러오거나 편집하면 현재 DSL 입력을 기준으로 새로 실행한다. [실행 계약](RUNTIME_PROTOCOL.md)

데미우르고스 델타는 부분 분석 모델로 등록되어 있으며, S1/S2/S3 지원 범위와 불확실성은 [델타 관측 기록](../content/packs/outerplane/observations/demiurge-delta.md)에서 관리한다. 해당 기록의 실제 적용 상태를 Manifest의 `implementation` 및 `verification`과 구분한다. 델타의 S1 대상 결속, 소생 소비, Ether Boost 단독 실행 시나리오와 Ame·Luna·Delta 조합 시나리오는 Manifest에 기대 결과와 함께 등록한다.


### 공통 체인 개시 문서

`(chain_opener ID ...)`를 담은 문서와 활성화 선언이 들어 있는 시나리오를 함께 Runtime `documents`로 전달한다. `catalog.chainOpeners`는 공통 정의의 ID·비용·인원·기본 참가 스킬·개시 조건 플래그·파일 위치를 보여 준다. Runtime의 실행 경로에서는 시나리오의 `enable_chain`이 지정한 객체만 개시 선택지를 얻는다. 계정 Import로 조립한 참가자도 같은 `fighter` 객체 ID로 활성화한다. 사용자 정의 DSL에서는 참가자 ID로 활성화 선언을 직접 추가한다. 시나리오 빌더의 관측 PvE 프로필은 아래 조건에서 이 선언을 생성한다. [공통 개시 DSL](DSL_GUIDE.md#공통-개시기)

실제 OUTERPLANE PvE 예시는 [공통 개시 문서](../content/packs/outerplane/rules/outerplane-pve-chain-open.battle)와 [D6 실행 예제](../examples/recipes/outerplane-chain-d6.battle)를 함께 로드한다. 이 문서는 기본 모드나 사용자 작성 DSL에 자동 공급되지 않으며, 50 CP는 확인된 PvE 사례에만 해당한다. [D6 감사 및 사용법](../content/packs/outerplane/observations/chain-completion-d6-gv1-11-801.md)


### 빌더 전투 모드

**시나리오 설정 → 전투 모드**는 편성을 새로 조립할 때만 적용한다. 기존 초안의 기본값인 **사용자 정의**는 공용 규칙을 자동 공급하거나 활성화하지 않는다. 모드에서 공급한 정의는 초안의 수동 라이브러리 선택에 추가하지 않는다. 모드를 바꾸면 자동 공급한 정의만 다시 결정하며, 수동으로 선택한 정의와 이미 내보낸 DSL·기보는 그대로 둔다. 가져온 계정의 조립 스탯·스킬·장비도 수정하지 않는다.

| 모드 | 공급·활성화 |
| --- | --- |
| OUTERPLANE PvP | 기존 GV1.11.801 직업별 AP 모델과 버스트를 유지한다. 사용자가 확인한 CP·체인·WG·Break 부재는 해당 빌더 프로필의 근거다. 두 팀의 CP 상한을 0으로 두어 장비나 캐릭터의 CP 효과도 적립하지 않는다. WG 입력을 전송하지 않으며 이는 WG=0(활성 Break)과 다르다. 체인 개시 선언을 생성하지 않는다. |
| OUTERPLANE PvE · 관측 규칙 예시 | 첫 진영에 관측 기반 단독 속성 CP와 50 CP 체인 예시를 연결한다. 초기 CP는 시나리오 입력(기본 0)이며, 참가자 WG는 지정한 경우만 활성화한다. 네 아군 모두 정의에 체인 참가 스킬이 있을 때, 현재 행동권을 가진 아군이 기존 개시 조건과 CP 비용에 따라 명시한 순서로 체인을 실행할 수 있다. |

기존 CP 문서는 **모두 살아 있는 경우의 일반 턴 획득**에 단독 속성 +4를 적용한다. 관측 예시의 모델이며 턴 종료라는 사용자 기억과 +4/+6/+7/+8 수치를 정밀 실측한 것이 아니다. 차이가 확인되지 않은 2~4인 동일 속성, 모드별 별도 CP 비용·장비 효과 및 정산 시점 확대는 하지 않았다. 아군 네 명의 체인 개시 설정도 기존 DSL 개시기 사용 범위이며 자동 순서 선정이 아니다. 별도로 등록한 PvE 보스와 명시적으로 작성한 DSL의 규칙은 그대로 실행한다. 자료: [D11.2 공용 정의 공급과 합성 검증](OUTERPLANE_D112_SHARED_SUPPLY.md). 추적: [#355](https://github.com/0xc0deab1e/BattleLab/issues/355), [#357](https://github.com/0xc0deab1e/BattleLab/issues/357), [#360](https://github.com/0xc0deab1e/BattleLab/issues/360), [#391](https://github.com/0xc0deab1e/BattleLab/issues/391).
