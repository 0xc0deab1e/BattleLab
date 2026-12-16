# C09 실제 Effect DSL의 IR 변환

기준은 `e547d2f99860e117ea41072a35a9d5e418500e12`의 `Scenario`와 효과 실행기다. 기존 [R1 연구](RESEARCH_EFFECT_IR.md)의 제한 AST 예제를 DSL에서 읽은 정산 효과로 넓혔다. 합성 입력은 AP 상한, 상태 부여·해제, 동적 공격력, 조건부 대상, 확률 피해·미산정 접촉, 후속 행동과 반격을 포함한다. 공개 입력은 [Relay](../examples/scenarios/relay.battle)와 [아메의 추가 턴 버스트 레시피](../examples/recipes/d5-ame-class-ap.battle)를 사용한다. 실제 콘텐츠의 수치와 적용 조건은 해당 정의의 근거 범위에 따른다.

준비 단계에서 레벨이 적용된 스킬 효과와 버스트의 변경 효과를 순서가 있는 `Apply` 또는 `Original` 명령으로 만든다. `Apply`는 기존 `EffectProgram` 컴파일러에 들어가는 효과로 복원한다. `Original`은 원래 AST를 그대로 전달한다. `Fold`는 수치 리터럴만 접고, `Specialize`는 상수 비교의 끝나는 분기와 진입하지 않는 분기를 결정한다. `Flatten`은 순서 노드를 펼쳐도 각 대상 선택과 정산의 경계를 보존한다. 동적 스탯·역할·상태·장비의 값을 미리 읽거나 조회 결과를 캐싱하지 않는다. DSL 문서·선택 스킬 레벨·장비가 효과 구성을 바꾸면 준비 표현을 다시 생성한다. C05의 재개 프레임은 실행 중 위치, 확률과 정산 정보를 보존하며 이 변환은 준비된 효과의 표현만 다룬다.

## 결과

각 입력과 변환 조합에서 Seed 32개와 Exact 잎을 검산했다. 최종 상태, RNG, 사건 순서, 피해·자원, Exact 확률 질량·미확정 결과·시도 및 분할 수가 일치했다. 과도한 명령 융합의 반례에서 AP 2, 상한 4인 상태로 `+3`과 `−2`를 실행하면 상태는 AP 2로 돌아오지만 AP 사건이 두 개 발생한다. 두 명령을 0 지급으로 합치면 최종 상태가 그대로인데도 전체 사건 수가 31개에서 29개로 바뀐다.

| 입력과 변환 | 적용 명령 / 기존 경로 | 준비 중앙값 | 기준 실행 / 변환 후 실행 | 실행 할당량 변화 |
| --- | ---: | ---: | ---: | ---: |
| 합성, 상수 접기·특수화·펼침 | 7 / 1 | 0.007 ms | 0.532 / 0.414 ms | 126,248 → 125,456 B |
| Relay, 같은 변환 | 15 / 1 | 0.012 ms | 4.581 / 4.174 ms | 동일 |
| 아메, 같은 변환 | 16 / 5 | 0.013 ms | 6.461 / 5.639 ms | 동일 |
| 아메, 상수 접기만 | 16 / 6 | 0.010 ms | 4.517 / 5.443 ms | 동일 |

Windows .NET 11 Release에서 준비·실행을 각각 7회 기록했다. 가벼운 준비 비용은 확인했으나 아메의 기준 중앙값부터 변환별 편차가 커서 속도 차이나 손익분기 횟수를 일반화할 수 없다. 표현 크기는 명령 수로 기록했다. 상태·대상 조회의 사전 계산과 서로 다른 정산을 하나로 합치는 융합은 별도 정확성 조건이 필요하다. [Native 원시 결과](../benchmarks/results/c09-content-effect-ir.json)

별도 `BattleLabC09` 빌드에서 `research_c09` 요청으로 합성·Relay·아메 Seed 실행과 합성 Exact를 두 호스트에서 비교했다. 런타임 응답이 일치했고 Exact의 성공과 미산정 미확정 질량은 각각 `1/2`였다. 아메의 전체 Runtime 중앙값은 Native 26.94 → 27.17 ms, Chromium WASM 221.8 → 222.4 ms였다. 변환 준비 중앙값은 각각 0.022 ms와 0.2 ms였다. 파싱·실행·투영을 포함한 시간이며 WASM 할당량은 측정하지 않았다. 제품 기본 빌드에는 연구 요청을 포함하지 않는다. [호스트 원시 결과](../benchmarks/results/c09-host.json)

```powershell
dotnet build src/BattleLab.Console -c Release
dotnet fsi --lib:src/BattleLab.Console/bin/Release/net11.0 benchmarks/c09-content-effect-ir.fsx
```

```powershell
dotnet build src/BattleLab.Console -c Release -p:BattleLabC09=true
dotnet publish src/BattleLab.Wasm/BattleLab.Wasm.csproj -c Release -p:BattleLabC09=true --artifacts-path .local/wasm-c09
node benchmarks/c09-host.mjs .local/wasm-c09/publish/BattleLab.Wasm/release/wwwroot
```
