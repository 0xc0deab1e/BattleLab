# OUTERPLANE D20: 실제 콘텐츠 Runtime 분석 검증

캐릭터 정의는 실제 팩, 편성과 수치는 합성 입력이다. 계정 및 실게임 통계가 아니다. 분석·Runtime·콘텐츠는 변경하지 않았다.

| 검증 기준 커밋 | 도달한 계약 |
| --- | --- |
| `main` `ab759e81ff5d6520919d40090edb74b048b35e97` | A2.1 [#177](https://github.com/0xc0deab1e/BattleLab/pull/177), A2.2 [#178](https://github.com/0xc0deab1e/BattleLab/pull/178), D16–D18 |
| A2.2 작업 브랜치 `fa4bb0b0a0a9cafb03744f2c0379ead9406e1ead` (별도 읽기 전용 체크아웃) | A2.3 [#179](https://github.com/0xc0deab1e/BattleLab/pull/179): 브랜치에는 병합됐지만 위 `main` 조상에는 없음 |

## main의 회귀: 목표 달성과 경계 관측은 다르다

[공통 Runtime 라이브러리 검증](../web/scripts/verify-library.mjs)은 Native JSONL과 Chromium WASM에 같은 입력을 보낸다. [D18 일반 델타 편성](OUTERPLANE_D18_LINEUP_ANALYSIS.md#1-일반-델타--아메--데미우르고스-루나-상대-첫-행동-전-극야-s3-두-번)의 Seed 35를 사용한다.

| D18 입력과 깊이 | 관측 범위 내 S3 정확히 2회 | 첫 `foe/hold` **이전** S3 정확히 2회 | 후속 재현 |
| --- | --- | --- | --- |
| `d18-ame-delta-polar-early`, 루나 AG 45%, 깊이 5 | Yes | Unknown (미확정 1, 실패 0): 첫 적 선택이 기록되지 않음 | 배치 결과는 S3 두 번을 포함함 |
| `d18-ame-delta-polar-late`, 루나 AG 43%, 깊이 6 | Yes | No (실패 1): 적이 실제로 먼저 선택 | 반환 Seed 35와 입력 문서로 배치 재실행. 반례 선택과 배치의 실제 선택이 일치하고, 관련 순서는 `hold → S3 → S3` |

엄격한 선후 관계 조건을 단순 횟수나 적 사건 부재로 대체하면 두 편성이 모두 성공처럼 보인다. 깊이 5의 `Unknown`은 시뮬레이션 오류나 실행 예산 초과가 아니다. D17 이후 관측된 경계의 Yes/No/Unknown과 AP·AG·CT 정산 체크포인트를 실제 Runtime에서 표현할 수 있게 됐다. 기존 D16 회귀는 노티아 선후 관계, 아브락사스와 두 번째 극야 S3 **사이** 1회, 첫 극야 S3 **이후** 1회 및 첫 극야 S3 정산 AP 225/AG 125%/CT 0을 AND/OR/NOT으로 확인한다. 시간순서는 선택·추가 공격·만다라 반응의 사건을 구분한다.

[리샤 기존 회귀](OUTERPLANE_D17_ANALYSIS_VALIDATION.md#runtime-진단-실패-미산정-피해와-탐색-한도)의 같은 입력에서는 A2.1 이후 확률 질량이 달라졌다. 정량 피해를 요구한 미산정 접촉 3회는 `indeterminate=1`, `constraintExcluded=0`, `failure=0`, `unexplored=0`, 총량 1과 성공 범위 [0,1]이다. 정량 공격만 남긴 광역 입력의 분기 예산 부족은 `unexplored>0`으로 따로 남는다. 불가능한 AP를 명시 제약으로 넣었을 때의 `constraint_excluded`와도 구분한다.

D16 `d16-notia-mandala`의 Seed 44에서 노티아 B3 정산 직후 적의 `laine-poison` 인스턴스는 2개다. 적의 원래 대기만 합성 정화로 바꾸면 노티아 체크포인트는 여전히 2개, 적 행동 정산 뒤에는 0개이며 제거 사건은 2개다. `main` 회귀가 검사하는 것은 인스턴스 수이고, 내부 스택이나 값이 아니다.

## A2.3 작업 브랜치에서만 검증한 결과

Native Console의 `--runtime-jsonl`을 빌드·실행해 아래를 확인했다. 브랜치를 main에 체리픽하거나 포팅하지 않았다. 아래 A2.3 항목은 main의 WASM/CI 통과로 보고하지 않는다.

| 입력 | 결과 |
| --- | --- |
| D17 최소 산타(Seed 77, 5★, Lv1 `santa-cannon` B0 1회) | 깊이 0에서 상자 상태 1 인스턴스·2 스택. Exact 깊이 1에서 동일 인스턴스 유지, 스택 3 및 `status_stacks_changed` 2→3을 요구하면 성공 3/5·실패 2/5, 전체 1, 성공 범위 [3/5, 3/5]. |
| 같은 Exact 요청 재실행 | 실패 반례에 `santa-cannon` 선택·Bernoulli(3/5) false·가지 질량 2/5가 포함된다. 요청 재실행 시 동일 분기 기록을 받았다. Exact 반례가 Seed는 아니며, Runtime에 기록된 루트를 강제로 주입하는 별도 재생 요청을 확인하지 못했다. |
| 같은 산타에서 3스택을 명시 제약으로만 이동 | 성공 3/5, 제외 2/5, 실패 0, 미확정 0, 미탐색 0. 동일 실패 가지가 목표 실패가 아니라 `constraint_excluded`로 분류된다. |
| 같은 산타, `budget.maxSplits: 0` | `limit_reached`, 미탐색 1, 전체 1, 성공 범위 [0,1]. 실패와 제약 제외는 0. |
| D16 노티아 원본과 정화 변이 | 부여자 `notia`의 독립 중독에서 인스턴스 2·스택 합 2, `ame` 부여분 0. 부여자로만 고른 `status_value`는 복수라 Unknown. 배치가 보여 준 한 인스턴스 ID로 지정하면 실제 내부 값 0. 정화 뒤 인스턴스·스택은 모두 0, 사라진 ID의 내부 값은 0이 아니라 Unknown. |
| D16 노티아의 대기를 지속시간 갱신으로 변이 | `notia-attack-down-short`의 같은 인스턴스에서 지속시간 1→3, 인스턴스 수·스택 합은 1/1. 배치 이벤트는 `status_refreshed`를 반환한다. `analyze_conditions`의 목표에 직접 넣으면 `invalid_analysis: Unknown analysis event kind.`로 거부된다. 갱신 **후** 상태 검사는 되지만 갱신 자체를 앵커로 삼을 수 없다. |

### 요청 재현

1. `main`에서는 Console Debug 빌드 후 `npm --prefix web run verify:library`를 실행한다. 최종 Native/WASM은 기존 `npm --prefix web run verify`와 PR CI에서 실행한다.
2. A2.3은 `fa4bb0b0a0a9cafb03744f2c0379ead9406e1ead`의 별도 체크아웃에서 Console을 빌드한다. 상자 시나리오 입력(정의와 합성 스탯), 의존성 및 목표는 [A2.3 고정 검증의 `santaSource`/`giftExact`](https://github.com/0xc0deab1e/BattleLab/blob/fa4bb0b0a0a9cafb03744f2c0379ead9406e1ead/web/scripts/verify-library.mjs#L129-L146) 그대로다. 동일 JSONL 요청을 두 번 보내 `counterexamples[0].replay`를 비교한다. 제외 대조군은 1인스턴스만 목표, 3스택만 제약으로 두고 2→3 사건 목표는 뺀다.
3. 노티아는 해당 체크아웃의 `content/packs/outerplane/scenarios/d16-notia-mandala.battle`와 D16 등록 의존성을 `documents`로 보내고, [기존 Runtime AST 형식](ANALYSIS_RUNTIME_AST.md)의 `analyze_conditions`와 `horizon.maxDepth: 3`을 사용한다. 노티아 공격 앵커는 아래와 같다. 정화 변이에서는 적 대기의 `(skill wait (input_targets none))`를 `(skill wait (input_targets none) (effect clean (targets self (clear_debuffs all))))`로 바꾼다. 갱신 변이는 같은 위치에 `(effect refresh (targets self (apply_for notia-attack-down-short 3)))`를 넣는다. `op: "batch"`의 `state.units`에서 확인한 `instanceId`를 내부 값 조건에 사용한다.

```json
{
  "name": "Notia poison stacks after B3",
  "checkpointAfter": {
    "event": { "kind": "skill_used", "actorId": "notia", "skillId": "nimble-dance", "actionKind": "selected" },
    "number": 1
  },
  "condition": {
    "kind": "compare",
    "metric": { "kind": "state", "field": "status_stacks", "actorId": "foe", "statusId": "laine-poison", "sourceId": "notia" },
    "operator": "eq",
    "value": 2
  }
}
```

## 인계

A2.3이 실제 `main`에 들어온 후 상자·중독의 스택/값 목표를 공통 호스트 회귀에 넣을 수 있다. `status_refreshed`를 직접 경계로 삼는 분석이 필요한 경우 사건 필터 지원을 Codex에 인계한다. 정확 분기 기록과 입력으로 동일 탐색 결과는 재현되지만, 선택한 정확 반례만 강제로 재생하는 사용자 경로와는 구분한다.
