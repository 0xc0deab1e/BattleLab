# 요타 (2000069)

## 근거 및 적용

- https://kr.outerpedia.com/characters/iota
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/transcend.json

- 원본 재배포 없이 GV1.11.801 수치·클립을 대조. 수동 기본 능력치는 최대 레벨 기본값 + 진화이며, 조립 스탯이나 게임 실측이 아닙니다. 공유 성장/장비 스탯을 적용할 때 수동과 계정 조립에서 중복 보정되지 않게 분리합니다.
- 세부 효과를 확인할 수 있는 공식 명세는 확보하지 못해, 도감과 고정 원본의 일치 범위를 채택했습니다.
- S1/S2는 최대 체력 10%를 최대 현재 체력−1까지 지불합니다. 세 공격은 잃은 체력 비율 × 50%를 피해율에 더합니다. S1/2 행동 게이지 감소량과 S3 기절 확률은 단계별 원본을 사용했습니다.
- S2 버스트는 별도 클립, +30% 피해율, 2단계부터 속도 증가 1턴, 3단계 불사 1턴. S3 자신 불사와 대상 무적 여부별 기절, 전용장비 입장 불사, 초월 아군 효과 적중과 6성 AP를 적용했습니다.

## 계수 및 기준

- S1 (6901): 1310/1410/1410/1510/1510‰; 클립 [(100, 2), (100, 2), (200, 3)].
- S2 (6902): 950/1000/1100/1100/1200‰; 클립 [(80, 8), (360, 1)].
- S2 B1 (6919): 950/1000/1100/1100/1200‰; 클립 [(80, 8), (360, 1)].
- S2 B2 (6920): 950/1000/1100/1100/1200‰; 클립 [(80, 8), (360, 1)].
- S2 B3 (6921): 950/1000/1100/1100/1200‰; 클립 [(80, 8), (360, 1)].
- S3 (6903): 1240/1340/1340/1340/1540‰; 클립 [(50, 6), (140, 5)].

## 미지원 / 자료 제한

- **장비 +10 수동 효과 적중** (equipment-stat-assembly): 계정 스탯 조립에서 +100을 조립하므로 콘텐츠는 중복 가산하지 않습니다. 수동으로 실행할 때 효과 적중 수치에 직접 반영해야 합니다.
- **명속 상대 효과 적중 주옵션** (equipment-target-stat): 전용장비의 대상 속성별 적용 계층을 공용 정적 스탯과 분리하지 못했습니다.
- **별도 협공 클립/일반 AP** (assist-clips): 게임 협공 경계와 일반 기술 AP 자동생성은 공용으로 미확인이라 기본 공격 경로만 활성화했습니다.
- **WG/체인** (chain-wg-cp): 약점 게이지와 체인 기술 및 CP는 실행하지 않습니다.
