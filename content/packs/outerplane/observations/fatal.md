# 페이탈 (2000078)

> **현행 등록 대조:** 아래 최초 작성 시점의 WG·체인 미지원 기술은 과거 범위이다. 현재 [단위 정의](../units/fatal.battle)와 [등록 메타데이터](../registrations/fatal.json), [D5 선택 WG](selected-s1-wg-audit-d5-gv1.11.801.csv)·[D6 체인](chain-completion-d6-gv1.11.801.csv)을 기준으로 선언된 동작만 지원 범위로 읽는다. 미확인 타격 클립·자동 행동·개별 효과·실게임 정산 경계는 여전히 별도 관측 사항이다.

## 근거 및 적용

- https://kr.outerpedia.com/characters/fatal
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json

- 원본 재배포 없이 GV1.11.801 수치·클립을 대조. 수동 기본 능력치는 최대 레벨 기본값 + 진화이며, 조립 스탯이나 게임 실측이 아닙니다. 공유 성장/장비 스탯을 적용할 때 수동과 계정 조립에서 중복 보정되지 않게 분리합니다.
- 세부 효과를 확인할 수 있는 공식 명세는 확보하지 못해, 도감과 고정 원본의 일치 범위를 채택했습니다.
- S1 은신 보유 시 피해율 +200‰ 및 자기 공격 증가. S2 자기 정화 1→전부, 속도 증가 2턴과 은신 1→2턴(버스트), B3 관통 +30%p, S3 보스 관통 50/50/75/75/100%와 적 처치 추가 턴을 모델링했습니다.
- 전용장비 각 속도 계수 500‰ × 자신/대상 속도, 초월 아군 공격력 +5/10%와 6성 입장 AP +25. 장비 +10 고유 효과는 원본에서 발견되지 않았습니다.

## 계수 및 기준

- S1 (7801): 1300/1400/1500/1700/1700‰; 클립 [(100, 1), (100, 1), (200, 1), (150, 4)].
- S2 (7802): 1500/1600/1600/1800/1800‰; 클립 [(100, 1), (120, 1), (500, 1), (70, 4)].
- S2 B1 (7819): 1500/1600/1600/1800/1800‰; 클립 [(100, 1), (120, 1), (500, 1), (70, 4)].
- S2 B2 (7820): 1500/1600/1600/1800/1800‰; 클립 [(100, 1), (120, 1), (500, 1), (70, 4)].
- S2 B3 (7821): 1500/1600/1600/1800/1800‰; 클립 [(100, 1), (120, 1), (500, 1), (70, 4)].
- S3 (7803): 1800/1900/1900/1900/2100‰; 클립 [(50, 6), (200, 1), (100, 5)].

## 미지원 / 자료 제한

- **D4 해결 · 은신 S3 처치 소생·부활 차단**: `7803 / 2000078_3_3`의 조건을 행동 시작 시 사용한다. 등록된 정의의 합성 대조에서 비은신 S3의 사망 대체 소생과 사망 후 부활은 가능하고, 은신 S3으로 같은 대상을 처치하면 두 방식 모두 차단됨을 확인했다. 일반 S3와 보스 관통은 유지한다. 실게임 판정 순서를 확정하지 않으며 은신의 공격 대상 지정은 별도다.
- **화속 상대 장비 주옵션** (equipment-target-stat): 대상 속성별 장비 표준 옵션 값이 미확인입니다.
- **WG/체인** (chain-wg-cp): 약점 게이지와 체인 기술 및 CP는 실행하지 않습니다.

[공개 설명](https://kr.outerpedia.com/characters/fatal) 및 [GV903 BT_STEALTHED](https://github.com/Sevih/outerpedia/blob/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated/damage/buffs.json) 기준 2000078_2_3 / 2000078_u_2_1 · S2 자신 B0~1 1턴, B2~3 2턴. 공격 후 해제 가능한 공통 강화 `fatal-stealth`를 부여한다. 보유자 턴 종료 만료, 부여한 자기 턴 제외. 직접 공격 선택만 제한하며 자동 추가 대상·도발 충돌·고정 후 변경은 실게임 미관측이다.
