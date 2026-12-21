# 그노시스 비엘라 (2000109)

공개 데이터: GV1.11.801. [한국어 도감](https://kr.outerpedia.com/characters/gnosis-viella) 및 [계수·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [성장](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json), [전용장비](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json).
[공식 업데이트 공지](https://annoucements.outerplane.major7.kr/2026/11/16/11-2026-update-preview/).
수동 입력은 최대 기본치와 진화 보상. 계정 Import는 공식 ID 및 세 스킬을 독립 매핑한다. 실전 관측은 아니다.

## 구현과 검증
- `piercing-pleasure` (10901) 원본 단계 계수 1300/1400/1400/1500/1600‰; CT 0/0/0/0/0.
- `surging-domain` (10902) 원본 단계 계수 2500/2600/2600/2800/2800‰; CT 4/4/4/3/3.
- `cocoon-of-rebirth` (10903) 원본 단계 계수 1250/1350/1350/1450/1650‰; CT 5/5/4/4/4.
- 기본 피해 공격력 대신 HP×25%. 출처가 인정된 산성독 계수 HP×360‰. 극독의 영역을 아군 최종 피해 감소, 자기 DEF, 적 마법형 ATK 감소 상태로 분해. 입장·S3 발동 진영은 동일하다.
- 극독의 영역의 아군 상태는 수신 최종 피해 감소 300‰ 후보를 제공한다. 방어력 0인 합성 대상에 기본 피해 1,000인 같은 광역 정수 공격을 가하면 상태가 있는 대상은 700, 상태가 없는 대상은 1,000을 받는다. 백야가 함께 있으면 750‰가 선택돼 피해는 250이다. 배율 공격에서 극독의 영역만 적용된 피해는 기존과 같은 700이다.

## 미구현·미확인
- **WG·CP·체인·연계 실행**: WG·CP 변화와 체인 스킬은 전투 계약에 포함되지 않는다.
- **DoT 계열 면역/증감·기존 부여 동적 교체**: 산성독 자체 효과와 즉시 발동을 모델링했다. 다른 중독 상태·공용 중독 면역의 산성독 치환과 부여자별 내역은 범용 정책이 필요하다.

## 정량 타격의 반응 억제 후속

D4에서 B3는 광역만 바꾸고 6성은 반격·복수·신속 대응만 막도록 분리했다. 5/6성과 일반/B1/B2/B3, 적 1/2명을 대조했다. B3는 양쪽 성급에서 광역으로 유지되며 적의 세 반응은 6성에서만 차단한다. 실제 피해, 광역 경감, AP·WG, 부활 허용 및 +10 관통을 보존했다. 자동·체인 적용 범위와 조립 관통은 별도 원본 확인이 필요하다. [D4 감사](damage-policy-audit-gv1-11-801.md)

## GV 1.11.801 협공 보완

- [원본 스킬 10909/10910](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json)의 지상·공중 타격 구성과 단계별 계수가 일치합니다. 별도 협공 스킬의 Lv.1~5 계수는 1000/1050/1100/1150/1200‰입니다. 부가 효과: 최대 HP 기반 계수와 기존 맹독 조건 피해 보정; 2턴 맹독.
- 수동 시나리오에서 협공 스킬 레벨을 명시할 수 있습니다. 계정 Import는 일반 3슬롯 레벨만 읽으므로 협공은 별도 입력이 없으면 Lv.1로 실행합니다. 실제 계정의 협공 강화값 상속은 확인하지 않았습니다.

### 전용장비 +10 대상 피해

- 고정 GV1.11.801 `BID_CEQUIP_MAIN_DMG_DARK`의 강화 +10(원본 level 11) 피해 +230‰를 명속성 표적 정량 공격에 가산합니다. [강화 테이블](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/pools.json)과 [버프 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json)을 대조했습니다. 조립 스탯에 미포함인 전투 효과여서 수동·Import 둘 다 적용합니다.
- 강화 +0~+9는 현재 전투 장비 식별자로 구분되지 않습니다. 보조 AP, 비정량·주기 피해는 제외합니다.
