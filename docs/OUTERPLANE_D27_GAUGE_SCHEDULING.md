# D27 — 행동 게이지 친선전 실험

실전 제보: 삼장법사 아메의 S3에 상대 데미우르고스 루나가 피격 게이지를 얻었다. 추가 턴 S2로 아군이 상대보다 높은 AG에 도달했다고 **예상**했으나 상대가 먼저 행동했다. 실제로 알려진 것은 행동 순서다. 내장 AG·100% 도달 순간·정산 경계는 계측되지 않았다. 이 한 장면에서 룰을 확정하지 않았다.

## 바로 할 순서와 상대 계정 최소 풀

1. **아메 S3 → 추가 턴 S2**. 내 쪽은 아메와 빠른 아군 한 명, 상대는 **기본 전용장비 이상 장착 데미우르고스 루나 한 명**이 핵심이다. E1의 아메 3★는 모델에서 잡음을 줄인 값이다. 보유한 6★로도 반응이 필요 없는 E1은 가능하다. 턴 시작의 팀 버프·속도와 장비를 기록한다.
2. **다이안 S1 Lv5**로 같은 선택의 두 효과를 비교한다. 상대 계정 최소 풀은 1번과 같다. 아군 증인이 최고 공격력이면 되며 일반 루나는 교체 가능하다. **두 실험 모두 스텔라가 필요 없다.**
3. **정말 광역으로 때리는 반응**이 필요한 E3부터 상대에 비엘라(반격) 또는 데미우르고스 스텔라(복수) 한 명을 추가한다. 일반 스텔라는 턴 종료가 섞이는 별도 복수 대조다. 데미우르고스 람다가 있으면 6★ 아메와 일반 후속 반응의 별도 대조가 가능하다. E4는 E3에서 같은 종류의 반응이 같은 그룹인지 확인한 뒤 한다.
4. **이탈**은 질주 스카디, **행동불능**은 일반 스노우를 서로 분리하여 본다. 재진입에 쓸 라이브 경로는 확보하지 못했으므로 E5에서 이탈이 확인되고, 실제 경로가 발견되기 전에는 E6을 하지 않아도 된다.

[공식 7월 21일 변경](https://annoucements.outerplane.vagames.co.kr/2026/07/20/update-2026-07-21tue-patch-note/)은 친선전에 일반 RTA 사용 불가 캐릭터가 적용되는 문제를, [공식 9월 8일 변경](https://annoucements.outerplane.vagames.co.kr/2026/09/07/0908pne/)은 친선전의 마스터즈 밴픽 적용 문제를 수정했다. 현재 클라이언트에서 미러가 허용된다는 증거는 아니다. 양 계정이 친선전에 입장해 수동 선택과 미러·최소 편성인원·리더/아레나 룰을 먼저 확인한다. 추가 슬롯은 게이지·반응 효과 없는 저속 영웅으로 채운다. 아래 블루/레드는 각각 실험/협조 계정이며 위치를 바꿔 재실행한다.

## 경쟁 가설

- **M** — 다음 일반 행동권 획득 시 현재 AG 100% 이상의 최대값 우선. 최초 통과 시점은 기억하지 않는다.
- **F** — 처음 AG≥100을 달성한 후보 우선. 나중 후보의 더 높은 값이 결과를 바꾸지 않는다.
- **T** — 먼저 마감된 사용자 선택/정산 그룹이 우선이고 같은 그룹은 초과량을 비교한다. 반응이 원래 그룹에 포함되는 **T+**와 반응을 나누는 **T−**를 구분한다. 반격 결과를 복수·신속 대응에 일반화하지 않는다. 동일 그룹을 확정한 이후에만 그룹 내 상대 순서 고정(**T-frozen**)과 다음 행동 전 재정렬(**T-live**)을 구분한다.
- **E-live/E-sticky** — 100% 아래로 감소하면 지금 후보 자격을 잃는가, 부족해도 먼저 행동할 수 있는가. 그 뒤 자격을 다시 얻을 때 최초 순번 유지 vs 새 그룹인지는 별개의 가설이다.
- **CC-consume/CC-filter** — 행동불능이어도 일반 후보로 뽑혀 턴을 소비하는가, 후보 선정 전에 제외하는가. 후자의 게이지/CT 유지도 별도로 본다.

현재 BattleLab은 추가 턴을 먼저 획득하고, 일반 획득에서는 살아 있는 후보의 현재 AG, 동률이면 유효 속도, 그래도 같으면 입력 순서를 본다. 턴 중 게이지는 정산 경계에서 적용되고, 행동불능은 선정 후 스킵·턴 소비로 보일 수 있다. [GaugeSchedule](../src/BattleLab.Engine/TurnSimulator.fs#L47)·[Battle](../src/BattleLab.Engine/Battle.fs#L1690)의 이 동작은 **모델 비교 기준**이다. 인게임 스케줄러 근거도 아니고 가설 구현도 아니다.

## 실험 표

모든 실존 캐릭터 사례의 초기 AG는 0이다. 속도·HP·공격력·효적·저항은 **합성 예시**, 숫자 AG는 %p 단위다. 일반 AP 초기값은 0으로 두고 해당 성장의 입장 AP만 유지했다. 모든 실존 Fixture는 B0만 사용한다. 속도 자체보다 아래의 **성립 불등식**과 관측 이벤트가 중요하다. 양쪽 후보가 같은 AG인 경기, 개시자보다 다른 캐릭터가 먼저 움직인 경기, 100% 도달과 +AG 이벤트를 확인하지 못한 경기는 따로 분류한다.

| 실험 / 분석 입력 | 양 계정 절차와 성립 조건 | 관측 및 경쟁 예측 |
| --- | --- | --- |
| **E1 다른 사용자 선택** · [ame-split](../examples/analysis/d27/ame-split.battle) | 블루 아메 속도 300, 빠른 일반 루나 B 270 vs 장착 데미루나 R 171. 아메 S3 Lv5 B0 → 추가 턴 S2 Lv5 B0. 모델 S3 뒤 B90/R107, S2 뒤 B115/R107. 둘 다 공격 전 <100. | **B=M**, **R=F 또는 T**. R이 실제로 먼저 문턱을 넘고, B가 S2 이후 실제로 더 높아야 판정 가능. S3 전에 맞았거나 방어·협공 등 다른 AG 변화가 겹치면 제외. |
| **E2 같은 선택의 직접 효과** · [dianne-direct](../examples/analysis/d27/dianne-direct.battle) | 블루 다이안 300(무전용장비), 공격력 최고 일반 루나 B 270 vs 장착 R 165. S1 Lv5 B0으로 R 단독 조준. R 피격 장비, B 직접 보정: 모델 R105/B110. | R의 접촉 +50이 B의 +20보다 먼저 적용됐다면 **R=F**, **B=M/T**. 한 화면에서 동시에 갱신되어 내부 순서를 못 보면 F 대조로 사용할 수 없다. 공격력 동률 및 +5/+8을 추가하는 다이안 전용장비를 피한다. |
| **E3 직접 vs 광역 반응** · [viella-reaction](../examples/analysis/d27/viella-reaction.battle) / [luna-revenge](../examples/analysis/d27/luna-revenge.battle) | 다이안 300, B 장착 데미루나 270 vs R 장착 데미루나 165·비엘라 110. 다이안 S3 B0 → 비엘라 S2 광역 **반격**. R105/B140. 미러가 불가하면 B만 기본 장착 미드나잇 스카디로 바꾼 실재 모델 변형: R105/B120. 별도 **복수** 대조는 개시자 일반 루나 300의 S3 Lv5(강화 불가) + 상대 데미 스텔라 110. | **B=M/T+**, **R=F/T−**. E1=M이면 그룹의 존재 자체를 증명하지 못한다. 실제 반응 종류·반응자가 살아 있음·광역 피격 대상·장비 발동을 확인한다. 다이안 S3 면역보다 비엘라의 독이 먼저 적용되면 상승량이 달라질 수 있다. 비엘라와 데미 스텔라는 동시에 넣지 않는다. |
| **E4 이미 충전한 두 후보 순위 역전** · [ame-reorder](../examples/analysis/d27/ame-reorder.battle) | 아메 300, 장착 B 174 vs 장착 R 210·데미 스텔라 110. *반응을 억제하지 않는* 아메 S3 → 복수 뒤 B108<R120, 둘 다 ≥100. 추가 턴 S2 뒤 B133>R120. 비엘라로 바꾸면 독이 상승 효율을 바꾸므로 같은 군이 아니다. | 같은 **복수**가 E3에서 실제 동일 그룹으로 판정된 경우만 **R=T-frozen**, **B=T-live/M**. 그룹 분리 또는 F에서도 R이 먼저라 독립 결론 불가. 6★ 아메의 S3은 반격·복수·신속 대응을 억제하므로 보유 캐릭터 그대로 강요하지 않는다. 다만 6★ 아메 + 레드 3★ 데미우르고스 람다(S2 Lv1)의 일반 반응에서는 동일 수치가 Native에서 재현됐다. 이때 E3 역시 일반 루나 S3 + 람다로 바꾸어 **같은 일반 반응 범주**를 먼저 확인한다. 실제 라이브에서 람다가 반응 억제를 통과하는지는 별도 관측이다. |
| **E5 100 아래 정산** · [skadi-drop](../examples/analysis/d27/skadi-drop.battle) | 미드나잇 스카디 300(5★ 입장 질주), 일반 델타 B 270 vs 장착 R 225. **B0** 스위티 드라이버(첫 턴 B3에 필요한 200 AP를 가정하지 않음). 정산 전 R75, +50−40 뒤 85. 질주 없는 4★ 모델 대조는 +50−20→105. B는 90에서 다음에 100, 그때 R 약 93.33. | R이 실제 100을 통과한 뒤 하락이 관측되고 **R이 즉시 다음 행동**이면 E-sticky, **B 먼저**면 E-live 후보 또는 ‘선택 마감 전이라 애초 등록 안 됨’. 중간치가 안 보이면 합산 결과만 확인 가능. 확정하려면 이미 정산된 뒤 별도 선택에서 떨어뜨리는 입력이 필요하다. 보유 캐릭터 우선 대조는 발렌타인 300의 S3 Lv5 B0, B285/R204(비우위 명속): +50−25로 R93, 모델에서는 B 먼저. 스카디가 필수는 아니다. |
| **E6 재진입** · [synthetic-reentry](../examples/analysis/d27/synthetic-reentry.battle) | **합성 비교만.** R99→110→80→106, 고측 대조는 마지막 120. 중간에 B99→114. 세 번의 별도 선택 이후 정상 행동 비교. 정상 시작의 실현 경로·필요 캐릭터·AP 모두 미확인. | E-live 확인을 전제한다. ⟨R106, R120⟩ 두 대조의 선행: **최초 순번 보존 R/R**, **새 그룹 B/B**, **현재 최대 B/R**. 현 모델은 B/R. 이탈이 안 되거나 실제 경로를 못 찾으면 이 실험을 요구하지 않는다. 막힌 것은 도달 불가 증명이 아니다. |
| **E7 행동불능** · [snow-freeze](../examples/analysis/d27/snow-freeze.battle) / [synthetic-freeze](../examples/analysis/d27/synthetic-freeze.battle) | 스노우 300, 증인 B 250 vs 전용장비 없는 비화속 R 285. 일반 스노우 S2 Lv5 B0, 고효적·상대 저저항/면역 없음. R=95에서 빙결 후 자연 100을 먼저 넘는다. 무빙결 대조는 비화속 R에 일반 S1(AG 감소 없음). **이미 후보**인 엄격한 비교는 별도 합성: R이 먼저 110, 다음 선택에서 빙결되며 110 유지. | R의 턴 시작·빙결 기간/CT 틱·게이지 리셋을 보면 **소비 vs 선정 제외**를 구분할 수 있다. 다음 선택 가능한 캐릭터만 보면 둘 다 B일 수 있다. 장착 R 180 변형에서는 같은 선택의 빙결로 장비 +50이 실행되지 않아 R60이었다(모델 관측). 실게임에서 증가가 차단되는지는 별개이고, 이 편성으로 이미 충전한 후보를 시험했다고 해석하면 안 된다. |

## 스킬 근거와 대체 후보

- [아메](https://kr.outerpedia.com/characters/mystic-sage-ame) S3는 광역과 추가 턴, S2 Lv5 B0은 다른 아군 +25%p다. B2의 별도 +10%p 및 +10 전용장비 만다라 효과를 섞지 않는다. [데미루나](https://kr.outerpedia.com/characters/demiurge-luna) 장비 피격은 +50%p, 4턴마다 한 번으로 기재되어 있다. [일반 루나](https://outerpedia.com/characters/luna)의 Lv5 S2 다른 아군 +30%p는 비공격이며, Lv5 S3는 광역과 강화 불가다.
- [다이안](https://outerpedia.com/characters/dianne) S1 Lv5의 최고 공격력 아군 +20%p가 1차 대체다. S2의 팀 증가(버스트·접촉수 의존)는 다른 조건이다. [시그마](https://outerpedia.com/characters/sigma) S3는 Lv5에서 **명중한 서로 다른 적**당 +5%p를 주는 대체 후보로 모델링되어 있으며, 적 수·명중 및 충격 조건을 따로 통제한다. [레조넌스 이한별](https://kr.outerpedia.com/characters/resonance-hanbyul-lee) S1 Lv5는 아군 +10%p와 협공을 결합하므로 E2의 깨끗한 대체는 아니다. 기본 EE 피격 +40%p와 +10 EE 적 전체 −10%p는 별개 제한의 후속 후보.
- [일반 델타](https://outerpedia.com/characters/delta) 복수 S2는 단일 대상이며 아군에 반격을 부여한다. [데미우르고스 델타](https://kr.outerpedia.com/characters/demiurge-delta) S2 Lv5는 회복형 제외 공격력 최고 아군 +70%p로, 일반 델타와 다른 편성이다. [일반 세이란](https://outerpedia.com/characters/saeran) S3 Lv5의 +100%p 단일 지원과 [데미우르고스 세이란](https://outerpedia.com/characters/demiurge-saeran)의 서로 다른 효과를 혼동하지 않는다. [모나드 요타](https://outerpedia.com/characters/monad-iota) S2 Lv5 아군 +20%p는 비공격이고, 다른 스킬의 협공은 자체 효과가 있다. [발렌타인](https://outerpedia.com/characters/valentine) S2 추가 턴·속도와 S3 광역 AG 감소(Lv5 기본 −25%p·우위 추가 −10%p, 모델 저항 무시)를 조합할 수 있지만 S2만으로 상대가 앞선 경계에 진입하는 조건을 만들지는 못한다. [스노우](https://outerpedia.com/characters/snow)는 일반 S2 Lv5 B0 80% 발동 시도 기준이다. 코어 융합형·버스트와 구분한다.
- [비엘라](https://outerpedia.com/characters/viella)는 **본인 피격**으로 광역 반격·회복·독·실드, [데미 스텔라](https://outerpedia.com/characters/demiurge-stella)는 광역 복수와 자기 +25%p다. 공개 효과 명세와 기존 정의가 정확히 같은 타이밍 증거는 아니다. 모델에서 데미 스텔라는 적의 약화 부여 후 턴 정산 경계이며, [일반 스텔라](https://outerpedia.com/characters/stella)는 약화된 아군이 있어야 적 턴 종료에 광역 복수와 약화 기간 감소를 한다. 일반 스텔라를 쓰려면 다이안 S3가 아니라 일반 루나 Lv5 S3처럼 적 약화를 남기는 개시를 쓴다.
- [데미우르고스 람다](https://outerpedia.com/characters/demiurge-lambda)의 최대 심도는 자신이 광역에 명중된 뒤 광역을 하는 **별도 후속 반응군**이다. 3★/4★에서 중첩을 확인하고 심해의 빛 5중첩의 AG −20%를 섞지 않는다. [오메가 나쟈](https://outerpedia.com/characters/omega-nadja)는 모델의 기본 반격이 단일이며, 자기 턴 감염 대상 공격이 유발한 광역 추가 공격은 다른 조건이다. [아이슬라](https://outerpedia.com/characters/aisla)의 광역 선택 기술 및 반격 버프는 광역 반격의 근거가 아니다. [미드나잇 스카디](https://outerpedia.com/characters/midnight-rush-skadi)의 기본 EE +30%p는 E3 대체로 검증했고, S2의 AG −20/−40%p 및 5★ 입장 질주는 E5에 썼다.

## 계측·재현

두 화면에서 개시자·대상·표시 AG/아이콘·장비 발동·추가 선택·반응/스킵·다음 일반 행동을 함께 기록한다. 양측 장비·초월·스킬 레벨·최종 속도·발동 당시 상태를 기입한다. 비관측인 내부 AG를 영상으로 ‘읽었다’고 하지 않는다. 막대가 100%에서 포화되면 표시 순위와 수치 추정은 별도다. 틱·AG 변동·효적/저항·명중·치명 트리거를 군마다 통제하고 버프/면역, 생존, 리더·속도 세트 효과가 다르면 결과를 별도 군으로 남긴다. 유효 3회씩 위치를 바꾸어 확인하되 통계적 확증으로 보지 않는다. 결과가 갈리면 실제 효과 순서나 누락 장면을 먼저 설명한다.

기준 main: f7006814893201cb1203b776eb7fec461e0a1899. 위 공개 스킬 자료 및 등록 콘텐츠의 고정 GV 1.11.801 근거와 공식 친선전 공지를 사용했다. 모델의 출처와 최신 모드 실측은 동일하지 않다. 기존 캐릭터·엔진·Runtime은 수정하지 않았다.

~~~bash
npm --prefix web ci
dotnet build src/BattleLab.Console
node web/scripts/verify-d27-gauge.mjs ame-reorder at1 | dotnet src/BattleLab.Console/bin/Debug/net11.0/BattleLab.Console.dll --runtime-jsonl
node web/scripts/verify-d27-gauge.mjs viella-reaction non-mirror | dotnet src/BattleLab.Console/bin/Debug/net11.0/BattleLab.Console.dll --runtime-jsonl
node web/scripts/verify-d27-gauge.mjs ame-split jitter | dotnet src/BattleLab.Console/bin/Debug/net11.0/BattleLab.Console.dll --runtime-jsonl
node web/scripts/verify-d27-gauge.mjs snow-freeze exact | dotnet src/BattleLab.Console/bin/Debug/net11.0/BattleLab.Console.dll --runtime-jsonl
node web/scripts/verify-d27-gauge.mjs --verify
~~~

실험 파일 ID 뒤에 batch(기본), at1/지원되는 at2/at3을 적어 선택별 정산을 읽는다. luna-revenge lambda와 ame-reorder ame-six(또는 ame-six-at1/at2)는 각각 람다 같은 범주의 E3/E4 대조다. skadi-drop valentine은 발렌타인 대체, synthetic-reentry high는 R120, snow-freeze equipped-at1은 장비 혼입 대조다. `state.units[].gauge`는 유리수, `events`의 `turn_started`, `skill_used`, `action_skipped`, `turn_consumed`를 비교한다. 정산 후 체크포인트는 내부 명령 사이 상태가 아니다.

| 분석 | 측정 |
| --- | --- |
| E1 초기 편차 | InverseSearch의 기존 Sweep/Seed를 사용했다. 세 참가자 초기 AG를 각각 {0, 2.5, 5}%p로 둔 **27개 유한 격자**, Seed {0,1,35,77}. 지정 정책과 S3 뒤 R≥100/B<100, S2 뒤 B≥100 제약을 만족하며 B가 먼저인 경우 **108/108**. 실제 PvP의 편차 범위·상관·분포는 미확인으로 남긴다. |
| E1 속도 경계 (speed-grid) | 초기 AG 0, 아메 300, B={246,258,270}, R={153,165,177}, Seed35. **8/9**는 B 선행, B=246/R=177은 양측 모두 ≥100이나 R109>B107로 R 선행. 그리드 외의 연속 구간 보장이나 실제 계정 최솟값이 아니다. |
| E7 Exact | 무장비 E7 첫 선택의 빙결 부여 모델 질량 **4/5**, 실패 1/5, 미확정·미탐색·오류 0. Seed35 배치에서 이어지는 R의 `ActionBlocked`와 일반 턴 소비를 확인했다. |

**먼저 확인할 관측:** E1과 E2의 실효 AG 부호와 첫 일반 행동이다. 이후 E3 같은 종류 비교로 반응 경계를 찾고 E4로 분리한다. 확정 근거 없이 게임 룰로 반영하지 않으며 E5/6/7의 미확인 내부 경계를 동일 현상으로 합치지 않는다.
