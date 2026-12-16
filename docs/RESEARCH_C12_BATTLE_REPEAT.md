# C12 실제 엔진의 반복 전투 상태

`e547d2f99860e117ea41072a35a9d5e418500e12`의 선택·제출과 배치 실행을 기준으로 삼았다. 합성 입력은 같은 행동을 반복하는 짧은 주기, 14턴 CT를 포함한 주기, AP가 계속 달라지는 대조군, 난수에 따라 AP가 달라지는 입력이다. 공개 콘텐츠는 기존 [아메의 추가 턴 버스트 재현](../examples/recipes/d5-ame-class-ap.battle)을 사용했다. 두 턴의 초기 AP와 장비는 해당 레시피의 조건이다.

| 입력 | 정산 상태 | 사건 | 구조적으로 같은 전체 상태 | HP·AP·게이지·CT·추가 턴 투영의 재등장 |
| --- | ---: | ---: | ---: | ---: |
| 짧은 반복 | 49 | 386 | 0 | 47 |
| 긴 반복 | 97 | 770 | 0 | 82 |
| AP 누적 | 97 | 866 | 0 | 0 |
| 확률 분기 | 49 | 462 | 0 | 20 |
| 아메 | 3 | 63 | 0 | 0 |

전체 `BattleState` 비교에는 시간, 유닛별·전투 턴 수, RNG, 상태 및 자원 정보가 들어간다. 같은 해시가 나와도 구조적으로 같은 상태만 재등장으로 판정했다. 모든 해시값을 의도적으로 0으로 바꿔도 결과는 같았다. 긴 입력의 중앙값은 전투 실행 7.20 ms, 구조적 해시와 동등성 검사 1.52 ms, 전체 충돌을 강제한 비교 39.64 ms, 제한 투영 0.41 ms였다. 투영에는 약 139 kB를 할당했다. 재사용 적중이 없어 제품 경로의 연산 절약은 0이다.

합성 짧은 주기의 `SkillUsed` 횟수는 접두부 1턴과 1턴 주기에서 합성한 48회가 전체 기록과 같았다. 합성은 동일 정책과 종료 한도가 주어졌을 때 이 가산 지표에만 적용했다. 사건 배열을 만들려면 턴 번호·시각·행동 및 상태 인스턴스 계보를 보존해야 한다. 첫 사건의 경계, 정산 피해, 남은 예산, 중간 사망과 활성 상태 등은 투영이 같아도 달라질 수 있다.

현재 턴 안에서 재사용하려면 C05의 재개 프레임과 마찬가지로 효과 진행 위치, 예약된 반응·추가 행동, 원인 계보 및 정산 중 상태를 함께 확인해야 한다. 정산 지점에서도 상태 지속시간, 발동 한도, 정책 진행 위치, RNG 및 탐색 예산이 후속 동작에 영향을 준다. 관측 등가만 필요한 경우에는 질의별 누적값과 최초 사건 여부, 남은 지평을 별도 보존할 수 있다. 확률 입력의 Exact 3회 결과는 AP 0·1·2·3의 질량 `1/8, 3/8, 3/8, 1/8`이었다. 분할 한도 1에서는 질량 1이 모두 미탐색이었다. 서로 다른 예산과 RNG 위치를 같은 제한 상태에 대응시키면 이 차이를 잃는다.

시간과 할당량은 Windows .NET 11 Release의 7회 측정이며 원시 결과는 사례별로 남겼다. 공개 콘텐츠 한 레시피에서 배치와 단계별 상태·사건이 일치했다. 제품 캐시와 자동 순환 생략은 이 실험에 포함하지 않았다. [엔진 원시 결과](../benchmarks/results/c12-repeat-battle.json)

대표 두 입력을 Native JSONL과 Chromium WASM에서 같은 `batch` 요청으로 실행해 전체 투영의 동치를 확인했다. 짧은 48턴의 Runtime 중앙값은 Native 5.16 ms, WASM 51.9 ms였으며 아메의 두 턴은 각각 26.12 ms와 295.2 ms였다. 아메 요청에는 상태 정의 묶음의 파싱이 포함된다. 이 비교는 Runtime 기준 경로를 측정한다. 구조적 키와 투영 키의 비용은 위 Native FSI 실험에 해당한다. [호스트 원시 결과](../benchmarks/results/c12-host.json)

```powershell
dotnet build src/BattleLab.Console -c Release
dotnet fsi --lib:src/BattleLab.Console/bin/Release/net11.0 benchmarks/c12-repeat-battle.fsx
```

```powershell
dotnet publish src/BattleLab.Wasm/BattleLab.Wasm.csproj -c Release --artifacts-path .local/wasm-c12
npm --prefix web run stage -- (Resolve-Path .local/wasm-c12/publish/BattleLab.Wasm/release/wwwroot).Path
dotnet fsi --lib:src/BattleLab.Console/bin/Release/net11.0 benchmarks/c12-repeat-battle.fsx benchmarks/results/c12-repeat-battle.json .local/c12-host-inputs.json
node web/scripts/benchmark-analysis.mjs --input .local/c12-host-inputs.json --output benchmarks/results/c12-host.json
```
