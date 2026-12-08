# 그노시스 비엘라 (2000109)

공개 데이터: GV1.11.801. [한국어 도감](https://kr.outerpedia.com/characters/gnosis-viella) 및 [계수·클립](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/characters.json), [효과](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/buffs.json), [성장](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/damage/growth.json), [전용장비](https://github.com/Sevih/outerpedia/blob/44ddcafa295d97314524c1616aa380a490c68da6/data/generated/equipment/ee.json).
[공식 업데이트 공지](https://annoucements.outerplane.major7.kr/2026/11/16/11-2026-update-preview/).
수동 입력은 최대 기본치와 진화 보상. 계정 Import는 공식 ID 및 세 스킬을 독립 매핑한다. 실전 관측은 아니다.

## 구현과 검증
- `piercing-pleasure` (10901) 원본 단계 계수 1300/1400/1400/1500/1600‰; CT 0/0/0/0/0.
- `surging-domain` (10902) 원본 단계 계수 2500/2600/2600/2800/2800‰; CT 4/4/4/3/3.
- `cocoon-of-rebirth` (10903) 원본 단계 계수 1250/1350/1350/1450/1650‰; CT 5/5/4/4/4.
- 기본 피해 공격력 대신 HP×25%. 출처가 인정된 산성독 계수 HP×360‰. 극독의 영역을 아군 최종 피해 감소, 자기 DEF, 적 마법형 ATK 감소 상태로 분해. 입장·S3 발동 진영은 동일하다.

## 미구현·미확인
- **WG·CP·체인·연계 실행**: WG·CP 변화와 체인 스킬은 전투 계약에 포함되지 않는다.
- **DoT 계열 면역/증감·기존 부여 동적 교체**: 산성독 자체 효과와 즉시 발동을 모델링했다. 다른 중독 상태·공용 중독 면역의 산성독 치환과 부여자별 내역은 범용 정책이 필요하다.
- **공격 문맥 조건부 피해 절감**: 6성에만 반응을 차단하는 정량 타격 전체는 현재 DSL에서 성장 조건을 참조해 응답 차단을 변경할 수 없어 지원하지 않는다.
- **전용장비의 대상 속성별 수치**: 명속 대상 피해 주옵션은 현재 표현하지 않는다.
- **캐릭터별 협공 클립·협공 정책**: 협공 전용 타격과 독 부여는 일반 기본기 대체와 다르므로 별도 미지원이다.
