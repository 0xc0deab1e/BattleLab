# OUTERPLANE 성장 비용 미리보기

**시나리오 빌더 → 내 계정 → 성장 재료·골드 계산**에서
[Outerpedia GV 1.11.802의 hero-growth.json](https://raw.githubusercontent.com/Sevih/outerpedia/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated/hero-growth.json)을 파일로 열고 성장 종류, 현재 및 목표 단계를 고른다.
이 파일은 버전 필드가 없으므로 표시된 파일의 버전은 직접 확인한다. 외부 데이터와 보유량을 앱에서 자동 다운로드, 서버 전송, 디스크 저장하지 않는다.

| 종류 | 근거 및 해석 |
|---|---|
| 레벨·애정도 | 누적 경험치 차이. 현재 단계 시작 경험치 기준이며 음식·선물 또는 그 가치로 환산하지 않는다. 애정도 보상 스탯을 추론하지 않는다. |
| 한계 돌파 | 기본 성급별 상한 전환의 피스와 골드. 경험치 비용, 상한 내 레벨업과 별개다. 추가 초월은 다른 성장 체계다. |
| 스킬 및 전용장비·탈리스만 | 목표 단계까지 표에 기록된 재료와 골드를 합한다. 스킬 비용 등급은 사용자가 고른다. [8/12 공식 패치](https://annoucements.outerplane.major7.kr/2026/08/11/0811pnen/)에서 전용장비·탈리스만 확률 제거 및 확정 비용 변경을 확인했다. |
| 코어 융합 | 원본 또는 융합 캐릭터 ID별 단계 재료. 표의 성급 조건을 별도로 표시한다. [공식 노티아 예](https://annoucements.outerplane.major7.kr/2026/03/23/260324_update_en/)에서는 당시 5성·특정 스테이지 클리어를 요구한 반면, 현재 고정 파생 표의 노티아 항목은 `requiredStar: 6`이다. 판본 차이의 이유는 미확인이며 실제 잠금 해제를 판정하지 않는다. |

숫자의 생성 출처는 [Outerpedia의 고정 datagen](https://github.com/Sevih/outerpedia/blob/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/datagen/generators/hero-growth.ts)이다.
[Gear Solver의 계산 계약](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/wiki/Engine-Reference.md)은 경험치 및 장착 스탯과 비용을 동일시하지 않는 보조 근거다.
별도 전투 스탯이나 장비 효과를 추가하지 않으며 **개인·편성 전투력 비교**의 기존 조립 결과를 그대로 쓴다.
누락 단계는 계산하지 않고, 보유량을 비워 두면 부족량을 0으로 가정하지 않는다.

추가 초월의 영웅별 재화·보정, 일반 장비 강화·재련·돌파·특이점의 재료와 확률, 영웅별 애정도 보상 매핑은 이 계산에서 제외한다.
단계별 일시 할인, 부가 재료 및 초과 경험치는 반영하지 않는다.
기존 [전투력 비교](OUTERPLANE_BATTLE_POWER.md)와 별개로 자료를 읽으며 편성/전투를 자동 수정하지 않는다.

로컬 검증: `cd web && node scripts/verify-growth-cost.mjs`. Chromium 플로우는 스테이징한 공개 파일 경로를 `BATTLELAB_WEB_PUBLIC`으로 지정하고 같은 명령에 `--browser`를 붙인다.
