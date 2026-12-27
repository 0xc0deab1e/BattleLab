# 그노시스 베스 (2000092)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/gnosis-beth.battle)와 [등록 메타데이터](../registrations/gnosis-beth.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

영원한 출혈 확률/지속과 단일 생존 중복, 출혈 폭발과 징벌 영역, 확정 입장 출혈·버스트·장비

## 원본과 검증 범위

- https://annoucements.outerplane.vagames.co.kr/2025/12/01/update-12-02-tue-patch-note/
- https://kr.outerpedia.com/characters/gnosis-beth
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

공개 원본을 대조한 합성 재현이다. 인게임과 계정 샘플을 검증한 것은 아니다. 편성 스탯 기본값은 최대 원본 기본값+진화 보상이며, 문서에 명시하지 않은 별·신뢰·장비 조립 스탯은 직접 가산하지 않았다.

| 슬롯 | 원본 스킬 ID | Lv1–5 계수(‰) | Lv1–5 CT |
|---|---|---|---|
| 1 | `9201` | 1200/1300/1300/1450/1600 | 0/0/0/0/0 |
| 2 | `9202` | 750/850/850/1000/1150 | 4/4/3/3/3 |
| 3 | `9203` | 980/1080/1080/1080/1280 | 5/5/4/4/4 |
| 19 | `9219` | 1200/1300/1300/1450/1600 | 0/0/0/0/0 |
| 20 | `9220` | 1200/1300/1300/1450/1600 | 0/0/0/0/0 |
| 21 | `9221` | 1200/1300/1300/1450/1600 | 0/0/0/0/0 |

## 적용과 경계

- 출혈은 원본 ST_BUFF_CHANCE×7000‰를 상태 수치로 저장하고 스택을 독립 관리한다. 출처 사망 시 해제한다. +50% 피해 보정은 적용 시점에서 합산 가산한다.
- S3 영역이 이미 있을 때 폭발 후 영역을 갱신하며 B2/B3는 기존 영역에서만 폭발, 효과가 더해진 뒤 영역을 부여한다.
- 4성 원본: +50% 영원한 출혈의 피해 · +1 체인 패시브의 WG 감소량 · 영원한 출혈 보유 대상에게 자신이 받는 피해 감소
- 5성 원본: +25 입장 시 AP · +4% 아군 피해 증가 · 버스트 3단계 해금
- 6성 원본: 징벌의 영역 상시 보유 · 전투 시작 시 적 전체에게 영원한 출혈 +2턴 부여 (면역 및 효과 저항 무시)

## 제외

- **weakness-gauge-chain-backup**: WG·체인 공격/패시브와 전투 백업 계약은 엔진에서 실행하지 않는다.
- **source-conditional-damage-mitigation**: 4성 출혈 대상에게 받는 피해 감소를 피해자에게 조건 없이 가산하면 범위가 달라져 생략했다.
- **dynamic-periodic-source-stat**: 영원한 출혈의 효과 적중(7000‰)을 적용 시점에 스냅샷으로 취급했다. 틱 시점 원본 재평가, 강화 보정 합산 및 폭발 소비·잔여 턴 정산은 실전 대조가 필요하다.
- **source-conflict**: B3 묘사의 광역화와 원본의 버스트 3 대상 레인지가 충돌한다. 광역은 공개 명세를 채택하고 계수는 원본을 사용했다.

## 정량 타격의 반응 억제 후속

전용장비 +10에서 S3 정량 타격에 반격·복수·신속 대응 억제를 적용한다. 기본 장비의 기존 효과는 유지한다. [GV1.11.801 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [BattleLab 피해 정책](../../../../docs/DSL_GUIDE.md). 등록된 정의에서 미장착·+9는 세 반응을 모두 허용하고, 강화 단계 +10 및 기존 +10 별칭은 세 반응을 모두 막는다. 합성 전투에서 검증했으며 인게임 정산 경계와 S2 은신 대상 지정은 별도다.

[공개 설명](https://kr.outerpedia.com/characters/gnosis-beth) 및 [GV903 BT_STEALTHED](https://github.com/Sevih/outerpedia/blob/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated/damage/buffs.json) 기준 2000092_2_3 · S2 자신 제외 아군 Lv1~4 1턴, Lv5 2턴. 공격 후 해제 가능한 공통 강화 `fatal-stealth`를 부여한다. 보유자 턴 종료 만료, 부여한 자기 턴 제외. 직접 공격 선택만 제한하며 자동 추가 대상·도발 충돌·고정 후 변경은 실게임 미관측이다.
