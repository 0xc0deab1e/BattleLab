# 데미우르고스 세이란 (2000129)

## 근거와 적용 범위
- https://annoucements.outerplane.major7.kr/2026/08/11/0812pnkr/
- https://kr.outerpedia.com/characters/demiurge-saeran
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

- 전환 전 S1/버스트 정량 피해·해제·자해·추가 턴·초기화, S3 방어/치명 피해·팀 AP·자해, 죄업 중 일부 제약과 성장·장비
- 고정 원본 최대 기본 수치에 진화 보상을 더한 수동 참조값. 실제 계정 조립값과 게임 재현은 확인하지 않았다.
- 죄업의 50% 피격 경감은 엔진 인터셉터로 표현하고 자기 고정 피해에는 적용하지 않는다. 피해 HP 0의 첫 마신 전환과 후속 사망은 아래 GV903 계약을 따른다.

## 제한
- chain-wg: 체인·협공 전용 클립·보조/약점 게이지 (체인·WG 정산과 별도 지원 행동 계약).
- equipment-main-stat: 게임 내 장비 주옵션 및 계정 합산과의 동치 (장비 수치 조립·관측).
- status-family-mitigation: 죄업의 실드·부활·소생 등 전부 금지와 강화 촉진 (효과 가족 차단 및 강화 강도 변경).

## 회귀
- 전환 전 S3 강화 지속시간·AP 및 99% 고정 자해를 검증한다.

## 정량 타격의 반응 억제 후속

6성 S1 착용 스탯 출처에 관계없이 정량 피해·버스트별 클립과 반격·복수·신속 대응 억제를 함께 적용한다. 기존 수동 관통과 조립 입력 분리는 유지한다. [GV1.11.801 원본](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [BattleLab 피해 정책](../../../../docs/DSL_GUIDE.md). 합성 전투에서 검증했으며 인게임 정산 경계는 미확인이다.

- 전용장비 조립 경계: 이미 계정 스탯에 들어간 장비 효과는 수동 스탯 시나리오에만 가산합니다. 상태·타격·반응·AP 같은 전투 효과는 기존 장비 조건을 유지합니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).

## D8 전환 전 체인 피해

- 고정 GV1.11.801 `damage/characters.json`에서 `2000129`의 슬롯 5/6 원본 `12905/12906`은 모두 적 전체이며, Lv.1–5 계수는 각각 1000/1050/1100/1150/1200‰다. 지상과 공중의 원본 클립 `2000129_Skill_5,6`이 동일하므로 분기를 추정할 필요 없이 333‰ 2타 뒤 334‰ 1타를 적용한다.
- 기존 모델의 일반 체인 판정 `normal`, Lv.1–5 WG 3/4/4/4/5, 4성 이상 WG +1, 원본 역할 `2000129_chain_1_1`의 상대 최대 HP 5% 후속 피해는 변경하지 않는다. 이 회귀는 합성 전투의 광역, 체인 피해, 타수, WG와 역할 피해를 검증하며 실게임의 체인 치명·빗나감 판정을 확정하지 않는다.
- GV903의 마신 체인 `13005/13006`은 100‰×2, 100‰×2, 150‰×4이며 기존 레벨 계수, 역할 피해 및 WG 계약을 공유한다.

## D8: 변신 전 S1 버스트 3 WG

[2026-08-12 공식 명세](https://annoucements.outerplane.major7.kr/2026/08/11/0812pnkr/)에서 버스트 3의 강화 공격 교체는 마신 형태에만 적용된다. 변신 전 S1은 단일 적을 공격한 뒤 2% 고정 자해로 변신을 유발할 수 있다. 변신 전 `12921`의 Lv.1–5 WG는 `1/2/2/3/3`이며 반동 후 생존하는 선택 B3에 적용한다. 마신 `13021`의 WG는 `1/2/2/2/2`이며 해당 광역 공격 접촉에 적용한다. 치명 반동 시 일반형 WG 생략은 기존 모델의 경계다.

## GV903 마신 전환 (#752)

형태 `2000130`은 `2000129`와 기본 스탯·진화 보상이 동일하고 전환 조건은 `ON_DIE`다. 피해 배치에서 HP 0을 확정 사망·소생보다 먼저 형태로 정산한다. 입장 효과 적용 뒤 AP를 기준으로 복구하며, 기존 조립 스탯·장착·성장·팀·배치·스킬 슬롯을 공유한다. 전환으로 지워지는 버프·디버프와 죄업은 강제 제거되고 사망·부활 사건 없이 모멸적인 시선을 실행한다. 다음 HP 0은 기존 사망 경로로 돌아간다. 복수 전환이 같은 피해 배치에 예약되면 기존 배치 순서로 진입 공격을 실행하며, 앞선 진입 공격으로 이미 사망한 다음 변환자의 예약 공격은 취소한다(합성 회귀, 개발 가정). 동시 사망, 피해 단계 불사·확정 전 소생, 입장 중 치명 피해, 최대 HP·AP 갱신의 정확한 실게임 순서는 미관측이다. [형태·스킬 원본](https://github.com/Sevih/outerpedia/blob/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated/damage/characters.json)

마신 S1·S2·S3·B3·체인은 원본 순서와 클립을 사용한다. `2000130_2_1`의 `BT_DMG_OWNER_STAT/ST_SPEED/OAT_RATE`는 기존 같은 계열의 `stat_rate` 피해율 층으로 적용한다. 예를 들어 유효 속도 100이면 피해율 250‰ 가산이며 이 계열의 1000‰ 상한을 사용한다. 상한과 절삭의 실게임 정산은 미확인이다. [효과 원본](https://github.com/Sevih/outerpedia/blob/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated/damage/buffs.json)

일반 응징은 저항을 무시하고 면역을 확인한다. 모멸적인 시선의 영구 응징은 둘 다 무시하며 일반 해제로 제거할 수 없다. 두 유형은 공격 피해율 −300‰를 한 번 공급하고 턴 시작에 시전자 공격력 400‰로 각각 틱한다. 보스용 추가 응징은 별도 틱을 공급한다. 일반 및 영구 응징의 동시 틱, 별개 시전자 사이의 갱신, 시전자 사망 시 해제 순서, 공용 스탯 강화 역전 범위 및 이동한 강화의 남은 턴 수는 미관측이다. 강화촉진 효율은 #650의 범위다. [공식 8/12 공지](https://annoucements.outerplane.major7.kr/2026/08/11/0812pnkr/)

GV903 2000129_U_1_2는 마신 조건 9996의 강화 제거에 DEBUFF_IGNORE_ALL을 표기한다. 마신 버스트의 강화 해제는 원본에 따라 면역도 무시하고 공식 설명의 저항 무시 표현과 구분한다. 실제 게임의 강화 해제 면역 경계는 미관측이다.
