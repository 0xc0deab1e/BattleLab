# 피해 데이터 변환

변환기는 Outerpedia 소스 스킬 ID와 BattleLab의 유닛·스킬 ID를 연결할 수 있는 피해 데이터 JSON을 만든다. 스키마 버전 `1`과 원본 리소스 버전, 소스 커밋을 별도로 기록한다. 엔진의 공식 버전은 [피해 공식 문서](game/DAMAGE_FORMULA.md)에서 관리한다.

## 입력과 실행

소스 커밋에서 `data/generated/damage/`의 `characters.json`, `buffs.json`, `config.json` 및 `datagen/damage/anim-events.json`을 같은 로컬 디렉터리에 준비한다. 다음 예는 Node.js로 변환 결과를 Git에서 제외된 `.local`에 쓴다. 버전이 다른 입력을 섞으면 변환이 실패한다. 애니메이션 파일에는 리소스 버전이 없으므로 세 JSON과 같은 커밋에서 준비한다. [소스 커밋](https://github.com/Sevih/outerpedia/tree/50e55644f7920289204c03c473d4527cf89df2c0)

```powershell
node tools/damage/convert.mjs .local/damage-source 50e55644f7920289204c03c473d4527cf89df2c0 tools/damage/example-overrides.json .local/damage-data.json
node --test tools/damage/convert.test.mjs
```

원본과 수동 매핑은 읽기 전용 입력이다. 다른 경로의 출력 JSON만 교체되며, 동일한 입력은 동일한 결과를 생성한다. 수동 파일 없이 실행하려면 세 번째 인수에 `-`를 지정한다. Outerpedia 소프트웨어는 MIT 라이선스다. 게임에서 추출한 원본 및 디컴파일 자료의 재배포 권한은 확인되지 않았다. 저장소에는 변환기, ID 연결 예제와 합성 테스트만 포함한다. [소프트웨어 라이선스](https://github.com/Sevih/outerpedia/blob/50e55644f7920289204c03c473d4527cf89df2c0/LICENSE)

## 데이터와 수동 매핑

- `characters.<원본 ID>.slots`는 슬롯과 원본 스킬 ID를 보존한다. 슬롯 19–21의 버스트 단계와 BattleLab 스킬 ID는 별개다. 예제에는 기존 Import의 루나 S1–S3 ID와 콘텐츠에 선언된 S1 버스트 3단계를 명시했다. [Import ID](../src/BattleLab.Runtime/OuterplaneImport.fs) · [루나 스킬](../content/packs/outerplane/units/demiurge-luna.battle)
- `skills.<원본 스킬 ID>.levels`의 `originalFactor`는 원본 계수다. 0은 정의된 0이며, `null`은 계수 미확인이다. 0인 스킬도 고정 피해나 역회복을 포함할 수 있다. `skillFactors.<스킬 ID>.<레벨>` 수동 값은 `factor`에 적용하며 원본 계수를 함께 보존한다.
- 타격 정의, 기본·변형·추가 클립의 이름과 이벤트 순서를 보존한다. `count`와 실제 적용 횟수인 `repetitions`를 기록하며 원본 계수 총합을 정규화하지 않는다. 별도 양수 이벤트는 클립 총계에 포함할 수 있지만, 타격 ID와 연결되지 않으면 실행 시점은 미해결이다. `isAdditive`는 원본 증거로 남는다.
- 피해 관련 Buff 후보의 레벨별 수치, 조건, 시점 및 부가 필드를 보존한다. `interpretation`은 범용 계산 입력을 만들 수 있는지 표시한다. Buff의 적용·제거 시점, 조건, 대상 및 효과 결합에는 수동 검토가 필요하다. `unresolved-buff`는 현재 해석이 없는 유형이다. 분류는 타입·스탯명 기반 후보 탐색이므로 별도 피해가 있는 모든 효과를 찾아냈다고 보장할 수 없다.

## 리소스 1.11.702 변환 결과

| 항목 | 수 |
| --- | ---: |
| 캐릭터 / 스킬 정의 | 131 / 1,629 |
| 양수 계수 스킬 / 타격 정의 보유 | 1,377 / 1,245 |
| 양수 계수 기본 슬롯 / 타격 정의 / 클립 | 331 / 331 / 322 |
| 정의된 0 계수 레벨 / 미확인 계수 레벨 | 1,039 / 0 |
| 예제 연결 기본·버스트 슬롯 / 미연결 슬롯 | 6 / 780 |
| 피해 관련 Buff ID 후보 | 3,496 |

`diagnostics`에는 ID와 조건을 확인할 수 있는 미해결 행을 기록한다. 예제 변환에서는 타격 정의 132건, 클립 체인 16건, 클립 없는 양수 기본 슬롯 9건, 연결되지 않은 클립 이벤트 4건, 해석 없는 Buff 레벨 3,681건, 수동 연결이 필요한 Buff 레벨 789건을 검출했다. 집계 단위가 다른 항목에 같은 정의가 포함될 수 있다. 원본을 두 번 변환한 결과의 SHA-256이 일치했다. 범용 변환 결과를 캐릭터 DSL에 적용하는 콘텐츠 작업은 별도로 진행한다.

두 공개 원본 버전을 비교해 갱신 후보를 만드는 절차는 [D35 공통 데이터 갱신](OUTERPLANE_D35_DATA_REFRESH.md)을 참고한다.
