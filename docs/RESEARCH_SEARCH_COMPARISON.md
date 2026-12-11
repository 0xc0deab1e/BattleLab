# R4 탐색 알고리즘 비교

[실험 스크립트](../benchmarks/search-comparison.fsx)는 합성 [PvP 입력](../examples/analysis/expectiminimax-pvp.battle)의 두 선택을 비교한다. 공격자는 최종 AP를 최대화하고 방어자는 최소화한다. 기준 `Expectiminimax`의 확정 결과는 안전한 행동의 AP 60이다. 위험 행동의 방어 정책 적용 후 정확 기댓값은 18.75다. 행동을 고정한 상대 모델의 `Expectimax` 최댓값은 100이다. Seed 기반 `Search`의 경로 확장과 Exact의 확률 분리는 서로 다른 작업량이다.

동일한 확률·행동 트리를 저장하고 풀이 비용을 비교했다. 표는 Windows 10 19045, Ryzen 3 3200G, .NET 11 Native Release에서 사전 생성된 트리의 비용이다. 각 작업을 1,000회씩 7개 표본으로 측정했다. 기준 트리의 생성은 6개 선택 노드와 1개 확률 분할을 사용한다.

| 풀이 | AP 결과 | 방문 노드 | 중앙값 (µs) |
| --- | ---: | ---: | ---: |
| DFS Exact | 60 | 8 | 1.14 |
| BFS Exact | 60 | 8 | 4.72 |
| DFS와 Transposition Table | 60 | 8 | 6.02 |
| 확률 질량 상한으로 가지치기 | 60 | 7 | 0.84 |
| AP 평가 함수로 폭 1 Beam | 18.75 | 5 | 0.76 |
| 최빈 확률 결과를 고정한 DFS | 60 | 6 | 0.75 |
| 같은 결정적 트리의 Alpha-Beta | 60 | 6 | 0.41 |

정확 가지치기는 모든 말단 AP가 0~100인 이 사례에서 남은 확률 질량으로 상한을 계산한다. 결정적 트리의 Alpha-Beta 수치는 확률 결과를 단일 최빈값으로 바꾼 대조군이다. Transposition Table은 이번 트리에서 확장을 줄이지 못했다. 장기 트리에서 이득을 내려면 정규화된 키와 목표·예산에 맞는 재사용 조건을 먼저 검증해야 한다. Beam은 상대 행동 전의 높은 AP를 좋은 점수로 평가해 AP 41.25의 최적값 손실을 냈다.

MCTS는 Chance 노드에서 확률대로 표본을 뽑고 두 결정 주체의 탐색 방향을 달리한다. Seed 17에서는 16/64/512 rollout이 모두 안전 행동을 선택해 regret이 0이었다. 위험 행동의 값 추정 오차는 20.54/13.60/8.17 AP, 방문은 53/206/1,582개, 중앙값은 0.197/0.757/5.343 ms였다. 공개 상태를 사용하는 이 실험에서 최적성 증명, 숨겨진 장비, 미공개 상대 입력 또는 비공개 정책 모델링은 다루지 않는다.

선택적으로 A5의 합성 결과를 사용해 장비 탐색의 완전탐색 결과를 대조한다. D24에서는 슬롯 곱 16개 중 중복 제약을 통과한 배정이 6개이며, 속도와 첫 광역기의 AP 목표를 동시에 통과한 배정이 1개였다. 장비 점수 상한의 안전성은 재조립, 세트와 발동 효과, 장비 경쟁을 별도로 포함해야 한다.

```powershell
dotnet build src/BattleLab.Console -c Release
dotnet fsi --lib:src/BattleLab.Console/bin/Release/net11.0 benchmarks/search-comparison.fsx
# A5의 예제가 있는 경우 같은 명령 끝에 examples/analysis/gear-result.json을 추가한다.
```
