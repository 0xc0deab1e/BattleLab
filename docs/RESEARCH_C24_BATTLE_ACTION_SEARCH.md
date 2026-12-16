# C24 전투 행동 선택의 승률 탐색

기준은 `fd895761a561cf6999809663cab58a8521669391`이다. [R4](RESEARCH_SEARCH_COMPARISON.md)는 AP를 목적으로 저장된 트리에서 탐색 알고리즘을 비교했다. [C08](RESEARCH_C08_PARETO.md)은 편성과 스탯 후보의 여러 척도를 비교했다. 이 연구의 목적은 실제 DSL 엔진에서 한 편성과 장비를 고정하고, 가능한 스킬·대상 중 어느 행동을 고르면 최종 승리 확률이 높은지 확인하는 것이다.

합성 전술은 다음 상대 행동을 받으면 패배하는 두 유닛 전투다. `blast`는 바로 70 피해를 주지만 상대를 살려 둔다. `prepare`는 즉시 피해 없이 상태와 추가 턴을 얻고, 다음 `blast`가 110 피해를 줄 수 있다. 확정 입력의 강화 피해는 항상 발생하며 `gamble`은 고정 55 피해다. 확률 입력은 강화 피해 확률 75%, `gamble`의 즉시 처치 확률 50%, 약한 스킬 여섯 개를 사용한다. 상대는 `punish` 하나로 고정했고, 어느 쪽도 비교 실행 중 편성·장비·초기 상태를 바꾸지 않는다. 게임 콘텐츠의 관측이나 AI 룰 추정은 포함하지 않는다. [연구 코드와 DSL 입력](../benchmarks/c24-battle-action-search.fsx)

기존 `Battle.enumerateChoices`로 대상까지 포함한 합법 행동을 얻는다. 정책은 현재 행위자와 제시된 선택만 사용한다. 학습 Seed 10~25와 독립 검산 Seed 1000~1063은 전투 준비 단계에 입력하며 정책에 제공하지 않는다. `Exact`는 선택으로 고정한 개시 행동과 후속 `blast`를 평가한다. 기존 `Expectimax`는 플레이어의 후속 선택까지 분기하고 상대 행동은 고정한다. 두 분석이 최적 승률에 합의했고 Expectimax 선택 정책의 Exact 재평가도 일치했다.

| 입력 | 고정 `blast` | `gamble` | `prepare → blast` | 검산 Seed의 준비 전략 승리 |
| --- | ---: | ---: | ---: | ---: |
| 확정 | 0 | 0 | 1 | 64/64 |
| 확률·넓은 분기 | 0 | 1/2 | 3/4 | 50/64 |

확률 입력에서 후보당 학습 1회는 세 방식 모두 `gamble`을 골라 최적값 대비 1/4 손실을 냈다. 4회와 16회에서 즉시 피해 순위는 `blast`로 바뀌어 3/4를 잃었다. 추가 턴에 80점을 부여한 우선순위 및 고정 후속 행동 Rollout은 두 예산에서 `prepare`를 찾아 손실이 0이었다. 80점은 이 입력에서 효과를 비교하기 위한 정렬 가중치다. 그 값으로 승률을 추정하지 않는다.

| 넓은 입력, 후보당 16회 | 선택 | 실제 행동 평가 | 중앙값 | 스레드 할당 |
| --- | --- | ---: | ---: | ---: |
| 피해 순위 | blast | 144회 제출 | 14.30 ms | 5.09 MB |
| 추가 턴 순위 | prepare | 144회 제출 | 13.51 ms | 5.09 MB |
| 고정 후속 Rollout | prepare | 285회 제출 | 40.72 ms | 12.10 MB |
| 완전 Expectimax | prepare | 91회 Exact 시도 | 5.42 ms | 1.89 MB |

Expectimax는 확정 입력에서 트리 노드 9개·Exact 시도 22회·확률 분할 0개, 넓은 입력에서 40개·91회·3개를 기록했다. 넓은 입력의 최대 분기는 9, 선택 깊이는 3이었다. Exact 시도는 확률 재실행을 포함하므로 Rollout의 행동 제출과 같은 단위가 아니다. 시도 예산 1·8·32에서 넓은 입력의 최적 승률 범위는 여전히 `[0,1]`이었다. 일부 선택 정책의 미탐색 질량이 0이어도 대안까지 검증되지 않으면 최적성은 열려 있다. 고정 정책은 확정 승리·확정 실패로 평가했으며 제한 트리의 미탐색 질량은 그대로 기록했다.

Windows .NET 11 Native에서 1회 워밍업, 7개 표본의 중앙값을 사용했다. 넓은 입력도 깊은 트리를 대표하기에는 작다. 이 범위에서는 기존 Expectimax만으로 증명 비용이 낮아서 별도 Beam·MCTS 구현과 상대의 최적 응답은 비교하지 않았다. 여러 합법 대상, 자원·쿨타임 조합, 다른 상대 정책과 장기 지평에서 추가 턴 평가의 효용은 별도 검증이 필요하다. [원시 결과](../benchmarks/results/c24-action-search.json)

```powershell
dotnet build src/BattleLab.Console -c Release
dotnet fsi --optimize+ --lib:src/BattleLab.Console/bin/Release/net11.0 benchmarks/c24-battle-action-search.fsx
dotnet test tests/BattleLab.Dsl.Tests -c Release --filter "FullyQualifiedName~ExpectimaxTests|FullyQualifiedName~ExactTests"
```
