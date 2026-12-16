# D30: 남은 콘텐츠의 공개 근거 재조사

BattleLab 기준 `e547d2f99860e117ea41072a35a9d5e418500e12`. 통합 장부 **183행: 해결 37 / 부분 41 / 미해결 105**. 미해결·부분 행 중 공개 자료 우선 범위는 **13행**(source 7, source_conflict 5, content 1)이다. 일반 실측 대기 항목 120개를 다시 감사하지 않았다.

## 자료와 재현

- [GV 1.11.702 공개 생성물](https://github.com/Sevih/outerpedia/tree/907a22819d1e7e78942e856a1564f94d0be93db7/data/generated), [1.11.801](https://github.com/Sevih/outerpedia/tree/44ddcafa295d97314524c1616aa380a490c68da6/data/generated), [1.11.802 고정본](https://github.com/Sevih/outerpedia/tree/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated)과 [재조사 시 upstream HEAD](https://github.com/Sevih/outerpedia/tree/6f068d59fb86fe927c775729b191a604fb076a79/data/generated)를 비교했다. 마지막 HEAD도 게임 데이터는 GV 1.11.802다. 소유·슬롯은 `damage/characters.json.characters[].skills`, 레벨·계수·클립은 `damage/characters.json.skills`, 발동과 조건은 `damage/buffs.json.buffs`, 장비 단계의 추가/교체는 `equipment/ee.json`을 읽었다. 공개 `skills.json`의 CT와 대상 표기는 별도로 대조했다.
- 공개 생성물은 도감 운영자가 정제한 파생 데이터이므로 라이브 게임의 실행 추적이 아니다. `hits`/행의 `maxHitCount`는 가능한 정산 단서이고 `variants[].clip.events`의 실제 분기 매핑을 대신하지 못한다. 프로젝트 코드 라이선스와 게임 원자료 권리는 다르다. 외부 코드·데이터 덤프·게임 자산을 재배포하지 않았으며 필요한 원본 ID와 수치만 근거로 기록했다.
- [기존 D18 계획](OUTERPLANE_D35_DATA_REFRESH.md#구조-기반-검토-매핑-후보-d18)과 패치 보호 사용: 801→802에서 신규 행 85, 최신 802 고정본→HEAD에서 7개 입력 파일의 구조 변경 0. 두 비교에서 `refresh.files=[]`와 빈 패치를 확인했다. 기존 1.11.801 수동 보정을 자동 적용으로 덮어쓰지 않았다.

```sh
python3 scripts/compare-outerplane-snapshots.py "$old" "$new" \
  --before-ref a7143c1f85c3c0032a07f34e13ef245a4f821bd9 \
  --after-ref 6f068d59fb86fe927c775729b191a604fb076a79 --plan
python3 scripts/build-outerplane-blocker-registry.py --check
dotnet test tests/BattleLab.Dsl.Tests --filter 'FullyQualifiedName~CoreFusionLishaTests|FullyQualifiedName~CoreFusionSnowTests'
```

## 공개 근거 우선 13행 판정

| 장부 키 | 확인된 근거와 범위 | 남은 최소 판별 |
| --- | --- | --- |
| chain-clip-alice | `2005`는 143‰×7; `2006`의 변환 클립에서 동일 167‰×6 이벤트가 반복되므로 출력 배열만으로 실제 6/12타를 단정하지 않는다. | 같은 체인의 시작 조건에서 공중·지상 선택과 접촉·실피해 횟수 기록. |
| chain-clip-lily | `1105`의 200‰×3 + 400‰×1 확인. `1106`에는 1000‰ 히트 행만 있고 연결 클립이 없다. | 지상 변형 애니메이션에서 실제 타격 수와 HP를 기록. |
| chain-clip-lisha | `505/506`의 Lv1–5 850/900/950/1000/1050‰와 타격 행은 확인되나 대응 실행 클립 없음. | 두 변형의 실행 이벤트와 변형 선택 조건 확인. |
| chain-clip-core-fusion-lisha | `555`의 2700005_Skill_5 미해결 링크, `556`의 지상 500‰ 1회 클립 확인. 불완전한 한 변형을 양측에 복사하지 않는다. | 555의 전체 클립과 두 분기의 실제 선택 또는 동일 결과 확인. |
| chain-clip-demiurge-saeran | 변신 전 `12905/12906`의 333‰×2 + 334‰×1은 기존 구현과 일치; 변신 뒤 `13005/13006`에는 정량 행이 없다. | 변신 이후 동일 적 배치에서 체인 선택 가능 여부와 타격 기록. |
| lisha-s2-clip | `502/519/520`는 `2000005_Skill_2_2` hit 2만 있고 실행 클립 없음. `521` B3는 별개 클립 200‰×5. | B0/B1/B2에서 첫 타격과 클립·타깃 연결 검증. B3 클립 재사용 금지. |
| cf-lisha-b3-policy | 802에도 `571` ALL과, 치피 버프 시 B3까지 단일을 요구하는 `2700005_2_2`가 공존. [공식 출시](https://annoucements.outerplane.vagames.co.kr/2026/01/12/updateen/)의 일반 S2 단일 전환 문구가 B3 우선순위를 확정하지 않는다. | 3적 중 치피 부여 전후의 B3 입력, 접촉 대상, 범위 분류 및 반응을 각각 기록. 지금의 미확정 상태 유지. |
| cf-snow-s2-cooldown-source | GV 702/801/802 모두 `352`의 `cool`은 4/4/3/**5**/3, `startCool`은 4/4/3/**3**/3. [2026-02-24 공식](https://annoucements.outerplane.vagames.co.kr/2026/02/23/patch_note_en/)과 [도감](https://outerpedia.com/characters/core-fusion-snow)은 Lv3의 CT 단축을 설명한다. | Lv3/4/5에서 S2 사용 직후 및 다음 정상 턴의 UI CT, 동일 버전으로 대조. 기존 3 유지. |
| saeran-s3-cooldown-version | GV 702/801/802의 `2303` `cool/startCool`은 6/6/6/5/5. [2025-10-23 공식 조정](https://annoucements.outerplane.vagames.co.kr/2025/10/22/10-23%EB%AA%A9-%EC%97%85%EB%8D%B0%EC%9D%B4%ED%8A%B8-%EC%95%88%EB%82%B4-10-30-%EC%88%98%EC%A0%95/) 및 [도감](https://outerpedia.com/characters/saeran)은 단축 계열의 근거. 현재 같은 버전에서 원본/패치 설명 차이가 남는다. | Lv1/4의 첫 사용 후 실제 CT; 외부 쿨 초기화 제외. 모델 값은 변경하지 않음. |
| chain-role-dahlia, chain-role-epsilon | `2000068_chain_1_1`, `2000070_chain_1_1`은 양쪽 모두 `CHAIN_STARTER_START`, 팀 2턴, 활성 Break +500‰. 양 도감은 Starter 공격 후 효과로 설명하며 원본 트리거 이름이 실제 첫 타격 전 적용을 입증하지 않는다. | Break가 이미 활성인 적에게 Starter 자신의 첫 타격과 첫 후속 타격 비교. 공통 Find Weakness의 기존 소비 경로 유지. |
| brush-enemy-curve | 일반 브러시 `2000005`의 기본 `BT_DMG_ENEMY_TEAM_DECREASE=100‰`와 +10 단일 적 관통은 별개. [일반 도감](https://outerpedia.com/characters/lisha)은 대상 수 감소 시 피해 증가를 설명하지만 1–4적 실현 값과 분모·기준은 명시하지 않는다. | 일반/융합의 S3에서 적 1–4명과 장비 미장착·기본·+10을 같은 기준 스탯·치명/상성으로 비교. |
| ee-rank-stages | 융합 리샤의 `2700005` 기본과 `2710005` 추가 `isAdd=true`를 확인. [공식 출시](https://annoucements.outerplane.vagames.co.kr/2026/01/12/updateen/)와 `BID_CEQUIP_2700005`는 착용자 제외 마법형 아군 피해 +50% 일치. **이 한 효과만 신규 연결**; [기존 +10 중첩과 브러시를 보존](../content/packs/outerplane/observations/core-fusion-lisha.md#d30-융합-전용장비-기본-피해율). | 장착자 사망·부활과 후발 전투 진입, 다중 착용자의 중첩 및 비정량 피해는 미확인. 일반 등급 장비나 융합 스탯 조립과 분리. |

D30 이후 **해결 37 / 부분 41 / 미해결 105**로 유지한다. 기존 부분 행의 지원 범위가 1효과 늘었지만 다른 단계 및 해석 범위를 포함하는 행 전체가 해결된 것은 아니다. 사용자 확인은 PvP CP·WG·Break·체인 부재에 국한한다. PvE의 모드별 자원 정산이나 체인 범위의 독립 증거로 쓰지 않는다. C18의 산타 루나 턴 공유 예산에는 선택 행동→추가 턴→자동 S1의 계승 경계, C19 자원에는 동일 속성 1/2/3/4인의 4/6/7/8 CP와 지급 시점·정수화의 모드별 확인이 각각 남는다. 여기서는 두 엔진 계약을 추가하지 않았다.
