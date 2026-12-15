# 생성된 행동 정책의 실행 접두부 공유

기준은 `ef6538c0efaab8cf97fb83c7f5feb3aee1ecbc96`다. Seed 배치는 [#442](PRODUCT_SEED_PREPARATION.md)로 후보별 초기 조립과 결정적 입장을 공유한다. 기존 Seed 경로 탐색은 한 탐색 트리 안의 다음 선택들을 이미 동일 `ActionDecision`에서 평가한다. Exact는 현재 행동 구간의 확률 답을 다시 실행하며, 그 앞의 완료 체크포인트를 공유한다. [R8의 구간](RESEARCH_EXACT_RESUME.md) · [정산 상태 연구](RESEARCH_EVALUATION_REUSE.md)

제품 `batch_plans`는 이미 만들어진 복수 계획의 재평가에서 공유를 적용한다. 공통 입장 후 같은 행위자와 완전한 `ActionChoice`를 가진 경로끼리 묶고, 해당 선택을 한 번 제출한다. 다음 선택에서 그룹을 다시 나눈다. 전체 상태와 RNG, 예약 반응, 선택 전 사건이 `Simulation`과 `ActionDecision`에 들어 있으므로 키에 정규화된 상태나 선택 ID만 보관할 필요가 없다. 분기마다 이전의 불변 사건 목록을 읽고 최종 기보에 이어 붙인다. 다른 스탯·Seed·구성의 요청이나 관측에 따라 그 자리에서 선택을 바꾸는 정책에는 실행 계획을 자동으로 공유하지 않는다. [Runtime 계약](RUNTIME_PROTOCOL.md#행동-계획-일괄-실행)

기존 `Search.run`이 실제 생성한 선택 경로를 요청 입력으로 만들고, 각각을 원래 `Scenario.runDetailed` 및 Native `batch`의 단독 실행과 대조했다. 전체 상태·난수·사건 순서·승패·피해 커버리지, AP 목적함수와 선택 경로가 일치했다. 행동 누락·행위자 불일치·남은 계획과 중복 계획도 개별 결과로 검증했다.

## 같은 요청 입력의 계측

Windows x64, .NET 11 Release에서 준비 3회 뒤 7개 표본의 중앙값이다. DSL을 읽은 후 개별 계획의 준비부터 이력 반환까지 계측했고 할당은 실행 스레드 기준이다. 생성된 선택 중 32개 요청 한도를 사용한 R4 입력과, 다른 대상만 선택해 행동 접두부의 적중이 없도록 만든 대조를 사용했다. 프로세스 전체 최대 작업 집합은 약 310 MiB였다. [코드와 입력](../benchmarks/policy-prefix.fsx) · [원시 측정](../benchmarks/results/policy-prefix.json)

| 입력 / 후보 | 정산 턴 | 발생 사건 | 전체 ms | 할당 B |
| --- | ---: | ---: | ---: | ---: |
| R4, 네 번째 선택부터 분기 / 2 | 8 → 5 | 79 → 49 | 1.15 → 0.62 | 362,512 → 209,264 |
| R4, 깊이 6 / 32 | 192 → 63 | 1,904 → 601 | 45.53 → 7.48 | 8,573,112 → 2,180,048 |
| 모두 다른 첫 대상 / 7 | 7 → 7 | 154 → 106 | 3.71 → 1.25 | 888,784 → 365,312 |

마지막 대조에서 공유된 제출은 0회였다. 절감은 입장과 공통 첫 결정 생성에서 발생했다. 결과는 각 후보의 전체 기보를 계속 보내므로 Runtime 응답 크기는 후보 수의 영향을 받는다. 정책 생성 자체, Exact의 행동 내부 재개, 서로 다른 접두부가 나중에 수렴하는 경우의 상태 병합은 이 변경의 범위 밖이다.

## 재현

```sh
dotnet build src/BattleLab.Console -c Release
mkdir -p .local
dotnet fsi --optimize+ --lib:src/BattleLab.Console/bin/Release/net11.0 benchmarks/policy-prefix.fsx .local/policy-requests.json
```

두 번째 인자는 생략할 수 있으며 지정하면 테스트에 사용한 Runtime 요청을 JSON으로 얻는다.
