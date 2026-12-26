# 에델바이스 (2000072)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/edelweiss.battle)와 [등록 메타데이터](../registrations/edelweiss.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

## 근거 및 적용

- https://kr.outerpedia.com/characters/edelweiss
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json

- 원본 재배포 없이 GV1.11.801 수치·클립을 대조. 수동 기본 능력치는 최대 레벨 기본값 + 진화이며, 조립 스탯이나 게임 실측이 아닙니다. 공유 성장/장비 스탯을 적용할 때 수동과 계정 조립에서 중복 보정되지 않게 분리합니다.
- 세부 효과를 확인할 수 있는 공식 명세는 확보하지 못해, 도감과 고정 원본의 일치 범위를 채택했습니다.
- S1 기본·버스트 강화 불가 확률, S2 약화 반응·팀 정화·회복 불가 확률/기간과 입장의 피해 분담 25%를 적용했습니다. S3 1명일 때 관통 50/50/75/75/100%, 여럿일 때 30%와 최대/잃은 체력 보정을 적용했습니다.
- S3는 피해 전에 단일 대상을 확인하고, 피해 후 남은 대상에게 공통 전체 강탈을 시도합니다. 복수 대상 중 하나를 처치했다고 단일 조건으로 바꾸지 않습니다. 적용 판정은 공통 저항·면역을 사용하며 실제 내부 판정 단위는 미확인입니다. S2 약화 반응 타이밍은 공용 신속 대응 경계를 사용합니다.

## 계수 및 기준

- S1 (7201): 1200/1300/1300/1450/1450‰; 클립 [(100, 1), (100, 1), (150, 1), (150, 1), (100, 5)].
- S1 B1 (7219): 1200/1300/1300/1450/1450‰; 클립 [(100, 1), (100, 1), (150, 1), (150, 1), (100, 5)].
- S1 B2 (7220): 1200/1300/1300/1450/1450‰; 클립 [(100, 1), (100, 1), (150, 1), (150, 1), (100, 5)].
- S1 B3 (7221): 1620/1720/1720/1870/1870‰; 클립 [(167, 6)].
- S3 (7203): 980/1080/1080/1280/1280‰; 클립 [(143, 7)].

## 미지원 / 자료 제한

- **전용장비 화속 상대 적중**: 공격 대상의 속성과 장비 강화 단계에 따른 대상별 보정은 보류했습니다.
- **WG/체인** (chain-wg-cp): 약점 게이지와 체인 기술 및 CP는 실행하지 않습니다.

- 전용장비 조립 경계: 장비 최대 HP +35%는 수동 스탯에 한 번만 적용하고 조립 최대 HP는 그대로 사용합니다. 이 기본 키는 보정을 받는 강화 단계 1 이상을 나타냅니다. [GV 1.11.801 조립 원본](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/solver/ee-passives.json).

[공개 설명](https://kr.outerpedia.com/characters/edelweiss) 및 [GV903 BT_STEALTHED](https://github.com/Sevih/outerpedia/blob/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated/damage/buffs.json) 기준 BID_CEQUIP_2000072_ADD · 장비 +10 S3 자신 1턴. 공격 후 해제 가능한 공통 강화 `fatal-stealth`를 부여한다. 보유자 턴 종료 만료, 부여한 자기 턴 제외. 직접 공격 선택만 제한하며 자동 추가 대상·도발 충돌·고정 후 변경은 실게임 미관측이다.
