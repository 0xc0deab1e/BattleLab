# 코어 융합 노티아 (2700056)

## 근거와 적용 범위
- https://annoucements.outerplane.major7.kr/2026/03/23/260324_update_en/
- https://kr.outerpedia.com/characters/core-fusion-notia
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json
- https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/passives.json

- 축적 중독·폭발·적 행동에 반응하는 결정 쇄도·매서운 공세·S1/S3 게이지·보스 중독·성장/장비
- 고정 원본 최대 기본 수치에 진화 보상을 더한 수동 참조값. 실제 계정 조립값과 게임 재현은 확인하지 않았다.
- 12/8 공식 패치가 코어 융합 노티아 질풍검 오류 수정을 기록했으며, GV1.11.801 원본의 상태별 아군/자기 게이지 매핑을 따른다. S2는 선택 불가, 아군이 선택 행동에서 약화를 새로 적용하면 행동당 한 번만 예약한다. 전용장비 +10은 3/24 공식 공지와 `BID_CEQUIP_2700056_ADD`에 따라 아군의 적 대상 중독 피해를 +50% 증폭한다. 조립된 정적 스탯과는 별도의 전투 중 효과다. 융합 레벨 2는 포함하지 않는다.

## 제한
- chain-wg: 체인·협공 전용 클립·보조/약점 게이지 (체인·WG 정산과 별도 지원 행동 계약).
- equipment-main-stat: 게임 내 장비 주옵션 및 계정 합산과의 동치 (장비 수치 조립·관측).
- +10 중독 증폭은 아군이 적에게 준 중독 틱·폭발에만 적용되며, 실제 중첩 순서가 기존 엔진의 증폭 순서와 같은지는 미확인이다.
- fusion-stage: 융합 레벨 2의 효과 적중 고유 조정 (초월과 독립된 융합 레벨 입력 및 판정).
- reaction-on-debuff-turn-ledger: 원본의 누적 최초 1회/턴 종료와 엔진 반응 계약의 모든 모서리 (턴별 debuff 적중/스택 원장과 선택 외 행동 처리).

## 회귀
- 5성 매서운 공세 상태의 S1 Lv5 아군 게이지·중독과 결정 쇄도를 확인한다.

- GV 1.11.702→1.11.801 원본 변경과 [12/8 공식 오류 수정 공지](https://annoucements.outerplane.major7.kr/2026/12/03/12-8-tue-update-details/)를 재대조했다. 최신 main에 이미 반영된 질풍검 레벨별 계수는 일반/B1/B2 1170/1170/1320/1470/1470‰, B3 1579/1579/1729/1879/1879‰이고 타격은 각각 200‰×5와 100‰×4 + 600‰×1이다. 매서운 공세 중 아군 게이지 10/15/15/15/20%p를 재검증했다. 조립된 소유자 ATK를 다시 올리지 않으며, 다른 아군에게는 동일 +5% ATK를 준다(5성 합성 입력). 기존 정상 수치를 고치지 않았다.


## D14 매서운 공세 피해율

GV 1.11.801의 `2700056_2_4`는 보유자(`ME`)의 전 스킬(`SKT_ALL`)에 공세 상태를 조건으로 피해율 +300‰를 적용한다. 기존 19개 정수 피해 요청의 동일 항을 공통 상태의 `damage_rate_modifier`로 옮겼다. 상태 유지·공격 전후 순서와 별개 버스트·보스·장비 효과는 유지하고 고정·중독 피해로 확대하지 않는다.
