# OUTERPLANE 콘텐츠 blocker 재검토

> 아래는 고정 커밋 시점의 역사적 검토다. 이후 #534/#536/#537/#538/#569/#582/#599/#604/#634에서 확인된 실행 범위는 [현행 D7 장부](../content/packs/outerplane/observations/d7-blocker-registry.csv)와 [후속 갱신](OUTERPLANE_D7_FOLLOWUP.md)을 참조한다. 여기의 당시 미지원 여부를 현재 완료·차단 상태로 재사용하지 않는다.

기준 `ef6538c0efaab8cf97fb83c7f5feb3aee1ecbc96`. [D7 통합표](../content/packs/outerplane/observations/d7-blocker-registry.csv), [D7 실험](OUTERPLANE_D7_FOLLOWUP.md), [D19 인계](OUTERPLANE_D19_CONTENT_CONTRACT_HANDOFF.md)를 현재 [DSL](DSL_GUIDE.md)·[엔진 계약](ENGINE_GUIDE.md)에 대조했다. 기존 이슈는 아래 남은 조건을 충족하지 않았으므로 닫지 않는다.

## 원본 대조

- Outerpedia GV1.11.801 (`44ddcaf`) → GV1.11.802 (`a7143c1`)의 [캐릭터 피해 스킬](https://github.com/Sevih/outerpedia/blob/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated/damage/characters.json) 및 [효과](https://github.com/Sevih/outerpedia/blob/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated/damage/buffs.json) JSON 키·행을 구조적으로 비교했다. 기존 스킬·효과 행의 값에는 변화가 없었다. 두 테이블만으로 게임의 실제 정산 단위를 확정하지 않는다.
- [12/8 공식 업데이트](https://annoucements.outerplane.major7.kr/2026/12/03/12-8-tue-update-details/)는 코어 융합 노티아 첫 스킬 수정을 명시하지만 어떤 경계가 달라졌는지 설명하지 않는다. 명시적으로 재현 가능한 `2700056_1_2` 등의 계수·효과는 그대로 두었다. [12/11 공식 패치](https://annoucements.outerplane.major7.kr/2026/12/11/notice-12-11-fri-rolling-patch/)의 난이도 조정은 이 플레이어블 효과 조사와 독립이다.
- [산타 루나 공개 가이드](https://outerpedia.com/characters/santa-sweetheart-luna)의 전용장비 주옵션과 원본 파생행 `BID_CEQUIP_MAIN_DMG_WATER`의 11개 단계는 일치한다. 현재의 공통 장비 피해율 계약을 연결했다. +0~+10은 수속 대상 **170/175/180/185/191/197/203/209/216/223/230‰**, 착용자의 정량 공격만 해당한다. 장비 +10의 옛 별칭과 명시 강화는 중복되지 않는다. 스탯 조립값·아군·비수속·고정 피해에는 이 옵션을 가산하지 않는다. 45% 수신 상한의 구현과는 독립이다.

## 남은 게임 경계와 최소 재현

| 이슈 | 현재 표현 범위 | 남은 근거/계약 및 재현 |
| --- | --- | --- |
| [#344](https://github.com/0xc0deab1e/BattleLab/issues/344) | 아카리 S3 Lv5는 C4의 확정 억제를 사용한다. Lv1~4는 원본 `2000064_3_1`에 800‰가 있으나 추첨 단위가 미확인이고, 벨 크라넬 S2 Lv5 비공격 억제에도 일반 피해 정책을 확대하지 않았다. | 동일 시드의 아카리 Lv4 광역과 Lv5 확정 대조에 반격/복수/신속 대응 적 2명을 둔다. 첫 대상과 두 번째 대상의 억제가 함께 갈리는지 기록한다. 벨 S2는 피해 없이 반응 가능한 적, S1은 피해 대조. 필요한 경우 피해 요청과 별도로 원인 행동별 확률 결정·반응 마스크를 보존한다. |
| [#346](https://github.com/0xc0deab1e/BattleLab/issues/346) | 원본 `BT_LIMIT_DMG_TURN` 450‰와 공개 설명의 협공/추가타 포함·DoT 제외를 재확인했다. 개별 타격 피해율과 상한 예산은 다른 계약이다. | [D7 실험 1](OUTERPLANE_D7_FOLLOWUP.md#1-산타-루나-45-타격자동-행동루트턴-분리-최우선): HP 25%씩 3회. 동일 다단 / 선택→협공→후속 / 반응 / 추가 턴을 나누고 DoT·실드를 독립 대조한다. 후속으로 수신자별 잔여 예산, 공유 원인·리셋, 실드 앞/뒤 차감을 선언해야 한다. |
| [#357](https://github.com/0xc0deab1e/BattleLab/issues/357) | C5의 원인과 지급 제한, 명시 정수화는 사용 가능하다. 서버가 택하는 지급 단위나 홀수 WG의 절삭을 증명하지 않는다. | 동일 보스 WG에서 일반 델타 반격의 짝수·홀수 기본 WG를 교차하고, 속도형/비속도형 선택→추가 턴의 AP 및 동일·고립 속성 팀의 CP를 한 번에 하나씩 바꿔 관측한다. [기존 정산 대조](../tests/BattleLab.Dsl.Tests/OuterplaneResourceTests.fs)를 양성 대조로 사용한다. |
| [#359](https://github.com/0xc0deab1e/BattleLab/issues/359) | C7.3의 피해 결과별 해석 우위는 SKILL_START 지급과 동일하지 않다. 기존 탈리스만의 검증된 WG 효과는 유지한다. | 6★ 기본/강화10 전술가·현자를 각각 끼고 같은 적 1명·혼합 광역(우위 1/2명)에서 버스트 직전·시작·피격 후 AP/팀 CP 기록. 팀 주옵션의 동일·상이 조합과 장착 순서 교환은 별도 실험. [D19 §5](OUTERPLANE_D19_CONTENT_CONTRACT_HANDOFF.md#5-전술가현자-해석된-상성의-시작-지급). |
| [#360](https://github.com/0xc0deab1e/BattleLab/issues/360) | 명시 체인 개시와 참가 순서/C6 타이밍은 지원한다. 클립 선택·치명·빗나감, 모드별 실제 자격은 증거 부족이다. | 동일 성급·공격력·대상으로 같은 참가자의 공중/지상과 형태를 비교한다. PvE/친선전에서 CP와 Break를 하나씩 바꾸고 시작 가능 여부·소비·취소를 기록한다. [체인 경계 감사](../content/packs/outerplane/observations/chain-audit-gv1-11-801.md). |
| [#362](https://github.com/0xc0deab1e/BattleLab/issues/362) | 피해율 조건은 상태 ID를 조회한다. 일반 중독과 산성독을 구분하는 원본 `TARGET_HAS_BUFF=4` 범주는 DSL `dot_count … poison`과 다르다. | [비엘라 입력](repro/outerplane-d19/viella-poison-identity.battle)에서 라인/코어 융합 노티아/산성독과 미장착 대조. 일반 2종만 130, 산성독·미장착 100이 되어야 한다(게임 실측 아님). 범주 계약을 별도로 두고, 아군 초기 HP와 넬라 손실 HP 기반 속도는 [D19 §1~2](OUTERPLANE_D19_CONTENT_CONTRACT_HANDOFF.md)의 HP·스케줄러 경계를 각각 검증한다. |
| [#363](https://github.com/0xc0deab1e/BattleLab/issues/363) | C8.1의 유일 생존·실접촉 부여와 유일 표식 리다이렉트, 복수 시 fallback은 유지한다. | 같은 스킬에서 적 둘의 표식 부여 순서·현재 HP·배치만 각각 바꾸고 실제 선택·WG·반응 귀속을 비교. [기존 합성 재현](../content/packs/outerplane/scenarios/d11-marked-role.battle). |
| [#364](https://github.com/0xc0deab1e/BattleLab/issues/364) | 영구 수신 상태와 출처 사망 종료 양쪽을 표현 가능하지만 엠버·비엘라의 실제 수명은 미확인이다. | [엠버 재현](repro/outerplane-d19/ember-source-death.battle)에서 동일 보스·물 아군의 공격을 장착/미장착 및 착용자 사망/부활 후에 비교한다. 가능한 게임 모드가 확인되면 후발 참가자와 생존 공급자가 둘인 조건도 별도로 기록한다. |
