# Core Fusion Veronica / 코어 융합 베로니카

- [Korean skill page](https://kr.outerpedia.com/characters/core-fusion-veronica) · [pinned per-level JSON](https://github.com/Sevih/outerpediaV2/blob/b9e5e8b44a219d4742fd46d4a9518319f42c5cab/data/character/2700037.json) · [official Core Fusion launch](https://annoucements.outerplane.major7.kr/2025/11/17/11-18%ED%99%94-%EC%97%85%EB%8D%B0%EC%9D%B4%ED%8A%B8-%EC%95%88%EB%82%B4/)
- Source-derived: Core Fusion route (original 2000037, fusion 2700037), available from 5★. The site's gearless 6★ display is the manual fixture's base-stat anchor, not a claim that 5★ stats are identical in game. The displayed 4.8% reduction is excluded from base stats and modeled via the growth gates. Imported assembled stats retain their pre-applied own reduction, while other allies still receive both eligible increments.
- Source-derived: S1 taunt 50/50/60/60/70%; Burst 2 adds 30 percentage points and ignores resistance, not immunity. S1 calls the highest-ATK other ally before attempting the 1t attack-down while Veronica is DEF-buffed (current pinned data 100% at all levels; launch listed 80→100%). The short status uses the shared −30% ATK magnitude but will not overwrite an already active shared 2t status. Overlap if a shared status is applied second remains unvalidated. Burst 3 calls two other allies only if exactly two are eligible; selection among three was not invented.
- Source-derived: S2 self + lowest-HP ally cleanse 1/1/1/1/2, then an independent hit response aimed at the fastest enemy (CT 4/4/4/3/3, taunt 80/80/100/100/100%). Hypotheses: lowest HP means ratio and excludes self; incoming attack contact gates response and Asphodel +10 (+30% gauge; once per 2 owner turns); selection follows the engine's Speed comparator. These may differ from shielded hits or game tick boundaries.
- Source-derived: S3 removes 1/1/2/2/2 enemy buffs before contact, with resistance bypass and immunity checked; DEF up for the party and effectiveness for self last 2/2/2/2/3 turns (CT 5). Core Fusion passive grants 2t critical damage up at entry; growth adds team damage reduction +2.4 percentage points at inherited 4★ (first playable at 5★) and again at 6★ plus self AP +25.
- Omitted: uncalibrated normal/Burst 1 damage and boss-specific DEF ignore and baseline equipment damage, Lv2 Fusion passive damage increase while DEF-buffed, WG/chain, and unresolved multiple-candidate Burst 3 selection. Contact-only scenarios are timing and status tests, not damage or shield predictions.


## 공격계수 보완

[추출 데이터](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/characters.json), GV 1.11.702. 피해 증가 보정은 [효과 데이터](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/data/generated/damage/buffs.json)의 발동 단계와 계층을 따른다. 클립 표기는 계수와 반복 횟수다.
- S1 (`resolute-command`, 원본 3751): Lv.1–5 1000/1100/1100/1200/1300‰, 클립 [(250, 1), (75, 2), (100, 1), (100, 5)]
  - B1 원본 3769: 1000/1100/1100/1200/1300‰, 클립 [(250, 1), (75, 2), (100, 1), (100, 5)]. 피해율 +300‰.
  - B2 원본 3770: 1000/1100/1100/1200/1300‰, 클립 [(250, 1), (75, 2), (100, 1), (100, 5)]. 피해율 +300‰.
  - B3 원본 3771: 1000/1100/1100/1200/1300‰, 클립 [(250, 1), (75, 2), (100, 1), (100, 5)]. 피해율 +300‰.
- S2 (`sword-destroyer`, 원본 3752): Lv.1–5 1000/1100/1100/1100/1200‰, 클립 [(100, 4), (600, 1)]
- S3 (`guardian-sword-of-the-kingdom`, 원본 3753): Lv.1–5 2120/2220/2220/2420/2420‰, 클립 [(200, 1), (100, 4), (50, 8)]

모든 공격은 ATK 대신 시전자 유효 최대 HP×200‰를 기준으로 하며 S1 B1–B3 모두 +300‰를 가산한다. 자동 반격 S2는 수동 시전으로 바꾸지 않고 반응 발동으로 검증했다.

고정 원본 S2 턴 시작 실드는 시전자 최대 HP의 20/20/20/35/35%로 1턴이다. 기존 해제와 같은 최저 HP 비율 다른 아군을 사용한다. 자기 선택 포함 여부와 보스 전용 관통의 대상별 범위는 별도 검수한다.
