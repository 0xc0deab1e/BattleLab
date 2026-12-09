# OUTERPLANE 미확인 원본 추가 조사 (D4.1)

D4 병합 직후 main `ee98607` 기준에서 착수하고, 제출은 작업 중 C5가 병합된 최신 main `cab58c7`에 맞췄다. C5의 새 계약에 의존하는 변경은 없다. [#130 감사](content-completion-gv1.11.801.md), [D1 자원](resource-audit-gv1.11.801.md), [D2 체인](chain-audit-gv1-11-801.md), [D3 탈리스만](talisman-audit-gv1-11-801.md), [D4 피해 정책](damage-policy-audit-gv1-11-801.md)에서 다시 풀 수 있는 미해결 항목을 선별했다. 이미 정량화된 캐릭터·공통 자원·전체 체인을 처음부터 다시 모델링하지 않았다.

- [Blocker CSV](remaining-source-audit-d41-gv1.11.801.csv): **20건 조사 / 9건 해결 / 3건 부분 해결 / 8건 미해결**. 부분 해결 3건 중 블라다 보호 랩터의 가산만 실제 구현했고, 스카디의 두 항목은 원본 근거만 추가했다.
- **정량 전환 1개 공격**(징벌 랩터), **기존 정량 계수·클립 수정 1개**(극야 S3). 다른 **상태/조건부 효과 7건**과 탈리스만 Import 원본 슬롯 연결 1건을 수정했다. 같은 공용 브러시를 일반·융합 두 콘텐츠가 사용하더라도 원본 효과는 1건으로 셌다.
- **신규 0종, 전체 132종**. 최신 공식 [12/8 공지](https://annoucements.outerplane.vagames.co.kr/2026/12/03/12-8-tue-update-details/) 및 [공개 로스터](https://outerpedia.com/characters)를 대조했다. 산타 걸프렌드 루나 `2000125`와 미드나잇 러시 스카디 `2000114`는 이미 등록 및 Import 연결되어 있다. 공식 공지의 코어 융합 노티아 수정은 기존 main 관측에 반영되어 있으며 세부 행동을 추가로 추정하지 않았다.

## 추가 원본과 검증 방법

- 고정 `44ddcafa`와 [확인 당시 공개 `6e8e010`](https://github.com/Sevih/outerpedia/tree/6e8e010063fe97577c43704db61b107abe914c6c/data/generated)는 모두 GV 1.11.801이다. 캐릭터, 스킬, 피해/클립, Buff, 장비 두 파일, 버전의 7개 파일이 바이트 단위로 같다. 팩 버전을 일괄 변경하지 않았다.
- 정규화 목록에 없는 연결은 공개 [애니메이션 이벤트](https://github.com/Sevih/outerpedia/blob/6e8e010063fe97577c43704db61b107abe914c6c/datagen/damage/anim-events.json)와 기존 V2 아카이브 `b9e5e8b`의 [형태 변경](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/admin/json2/CharacterChangeTemplet.json), [캐릭터 슬롯·모델](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/admin/json2/CharacterTemplet.json), [스킬 트리거](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/admin/json2/CharacterSkillTemplet.json), [타격](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/admin/json2/CharacterDamageTemplet.json), [원본 효과](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/admin/json2/BuffTemplet.json)로 교차 검증했다. V2 아카이브는 **이전 버전**이며, 최신 스킬 ID·레벨 수치와 애니메이션 연결이 함께 일치하는 행에만 보조 근거로 썼다. 원본 파일은 저장소에 복제하지 않았다.
- `python3 scripts/verify-outerplane-recovered-hits.py ANIM_EVENTS SKILLS V2_RAW_DIR`로 모델→스킬→트리거→이벤트→타격 ID/반복 수→레벨별 계수를 재검증한다. 단순 검색 결과나 비슷한 이름의 다른 스킬을 복사하지 않는다.

## 실제 변경과 기대 피해

| 대상 | 바뀐 내용 |
|---|---|
| 데미우르고스 루나 극야 S3 `12003` | 극야 모델 `2000120`의 `Skill3`는 전용 클립 `2000120_Skill_3`에 연결된다. 타격 이벤트 6개의 계수는 모두 50‰, 반복은 1/1/1/1/1/15로 총 20타다. Lv.1–5는 1790/1890/2040/2190/2390‰. 백야 `11903`, 형태별 범위·타깃, +10 반격만 억제, CT 및 WG는 유지했다. 예를 들어 공격력 100·방어력 0의 한 적 D4 시나리오에서 피해 300→179, 적 HP 700→821이다. |
| 데미우르고스 블라다 랩터 `7502` | 징벌이 랩터의 별도 공격 ID를 예약한다는 근거는 없으며, 같은 `Skill2`와 클립에서 세 반응만 억제한다. 실제 계수 750/850/950/950/1100‰, 50‰×8→300‰→300‰ 타격, 징벌 피해 +100‰를 적용했다. [공식 3/24](https://annoucements.outerplane.vagames.co.kr/2026/03/23/260324_update_kr/)와 일치한다. [실제 시나리오](../scenarios/d41-raptor-punishment.battle)에서 공격력 100·방어력 0, 적 두 명의 S3 Lv5 189와 랩터 Lv2 93으로 각 HP 10000→9718, WG 20→15다. |
| 일반/융합 리샤 | 공용 일반 EE 브러시 +10, 살아 있는 적이 한 명일 때 S3 관통 +30%p. 융합 장비 +10과 혼동하지 않는다. 융합 S3 지속성 대상에게만 추가 +30%p를 더한다. 기존 관통 증가 상태에 따른 보정과 합성하되 부가율을 다른 속성에 넓히지 않는다. [1/13 공식 KR](https://annoucements.outerplane.vagames.co.kr/2026/01/12/260113_update_kr/) |
| 엡실론 | 원본 `BID_CEQUIP_2000070` 및 코어 융합의 기존 실행 계약을 사용해 광역 피해 피격 후 장비 소유자 행동 게이지 +50%p를 구현했다. 단일 공격에는 발동하지 않고 다단 타격 및 기본/+10 장착 별칭으로 중복되지 않는다. |
| 티티아 | 장비의 지속성 대상 피해 +50%는 상성 배율 변경이 아니다. 일반·+10 양쪽에서 같은 전투 효과가 한 번만 적용된다. S3 독립 보스 관통은 +30%p로 반영했다. [9/8 공식 KR](https://annoucements.outerplane.vagames.co.kr/2026/09/07/0908pnk/) |
| 미드나잇 러시 스카디 | S3의 일반 보스 대상 보정은 Lv.1–4 +30%, Lv.5 +50%. 질주 피해와 별도로 합산한다. 이레귤러/특이점 +100%는 일반 보스 조건으로 확대하지 않았다. [5/19 공식](https://annoucements.outerplane.vagames.co.kr/2026/05/18/0519pne/) |
| 탈리스만 Import | 원본 슬롯 `ooparts`와 기존 별칭 `talisman`을 같은 장착 후보로 인정한다. 소유 여부·정확한 원본 정의 ID·강화 단계는 기존 계약을 사용한다. 별칭 두 개로 동시에 들어온 동일 슬롯도 모호한 장착으로 남긴다. 수정 전 실패한 합성 `ooparts` 장착을 수동 장착과 비교해 CP·WG·조립 공격력까지 검증했다. 실제 계정 및 자동 문서 공급을 검증했다는 뜻은 아니다. |

## 보류 및 회귀 범위

- **원본 조사 부족/클립 미확인:** 일반 리샤 502/519/520은 타격 한 레코드만 있다. 별개 B3와 융합 클립은 사용하지 않는다. 공용 브러시 기본의 적 수별 배율 곡선도 임의 모델링하지 않는다. 정규화 자료에 없는 다른 모델을 실제 데이터 0으로 해석하지 않았다.
- **자료 충돌:** 융합 리샤 B3의 기본 ALL 및 치피 증가 중 SINGLE이 같은 스킬에 매핑된다. 다수 적이 있을 때 두 조건이 겹치는 실제 게임 관측이 필요하다.
- **엔진 또는 관측:** 아카리 Lv1–4 확률형 전체 억제는 RNG 소비 시점과 범위가 필요하다. 벨 비공격 S2 Lv5 효과는 레벨별 비공격 대응 경계가 필요하다. 스카디 S1 증폭 중첩이 S3 사용 후 어떻게 소모되는지, 스카디 특정 모드 표식, 산타 루나 장비 최초 발동/후속 대상/턴 합산 피해 상한, 블라다 징벌 전 행동의 +100‰ 적용 및 CT 처리 순서는 그대로 보류한다.
- 기존 피해 정책, AP·CP·WG, 브레이크, 체인 등록과 역할을 유지했다. 조건이 확인되지 않은 협공·체인 치명타·빗나감·지상/공중 선택을 새로 확정하지 않았다. 범용 전투 엔진·DSL·분석·UI는 변경하지 않았다. 전투 결과의 변화는 정량 원본이나 확인된 보정에 근거한다.
