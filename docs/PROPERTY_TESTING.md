# 속성 기반 테스트

`BattleLab.PropertyTests`는 FsCheck 3.3.2를 NUnit에서 실행한다. 기존 예제 기반 테스트와 함께 실행한다. Rational 산술과 피해 회계 테스트는 friend assembly로 엔진 내부를 읽는다. 실행 프로젝트에는 테스트 패키지 의존성이 없다.

```powershell
foreach ($suite in 'Engine','Content','Dsl') {
    dotnet test "tests/BattleLab.$suite.Tests/BattleLab.$suite.Tests.fsproj"
}
dotnet test tests/BattleLab.PropertyTests/BattleLab.PropertyTests.fsproj
```

각 속성은 기본 100개 표본을 검사한다. 생성기는 유효 상태를 직접 구성한다. 잘못된 RNG 입력은 별도 생성기를 쓰고, 잘못된 행동은 유효한 결정에서 개수·중복·ID만 바꿔 제출한다.

| 검증 대상 | 생성 범위 및 불변식 |
| --- | --- |
| Rational | 분자 −200~200, 분모 절댓값 1~100. 정규화, 덧셈·곱셈의 대수 법칙, 나눗셈, 비교, 분모 0 거부. |
| 턴 스케줄러 | 2~8개 객체, 속도 1~240, 게이지 0~240, 최대 12턴. 단조 시간, 게이지 하한, 행동권 임계값, 추가 턴의 시간·게이지 보존, 사망 제외, 행동 불가의 턴 및 상태 차감. |
| 피해 | HP 1~100, 피해 0~300, 실드와 하한 0~100. 원본과 분담 결과의 회계를 각각 검사한다. HP 증가 금지, 피해 분담 중복 금지, 실드 용량, 비치명 분담을 확인한다. |
| 상태 | 최대 중첩 1~6. 재부여 시 ID 보존, 교체·독립 인스턴스의 신규 ID, 단순 연장의 캡처 및 발동 이력 보존, 재부여 재평가 정책. |
| 난수와 적용 판정 | 전투 Seed 0~1,000,000, 난수 상한 1~10,000. 경계 확률에서 난수 소비 없음, 범위 준수와 재현, 적용 제한·면역으로 막힌 판정의 난수 미사용, 난수 Trace와 판정·피해 ID 연결, 중복 없는 무작위 대상 선택. |
| 행동과 콘텐츠 | 실제 `SkillOption.EligibleTargets`에서 분기를 생성한다. 제출 거부 전후 결정 재사용, 분기 순서 독립성, 전투 사건 포함 일괄·단계별 동치, 강화·성장·장비 적용 순서, 파일 순서 독립성, 분수 및 소수의 직접 AST 동치와 정수 절삭. |

축소기는 수치를 0 또는 범위 하한과 중간값으로 줄이고, 스케줄러는 최소 두 객체까지 줄인다. 실패 메시지에는 원래 입력, 축소 결과 및 FsCheck의 재생 난수 값이 표시된다. 전투 Seed는 생성된 입력의 일부로 따로 표시된다.

```powershell
$env:BATTLELAB_FS_CHECK_SAMPLES = '1000'
dotnet test tests/BattleLab.PropertyTests/BattleLab.PropertyTests.fsproj
Remove-Item Env:BATTLELAB_FS_CHECK_SAMPLES
```

특정 속성을 재실행할 때 실패 출력의 생성 Seed와 Gamma를 `BATTLELAB_FS_CHECK_REPLAY='seed,gamma'`에 넣고 `dotnet test tests/BattleLab.PropertyTests/BattleLab.PropertyTests.fsproj --filter "Name~normalization"`을 실행한다. 출력에 표본 크기가 있으면 세 번째 항목으로 지정할 수 있다. 축소 입력은 고정 NUnit 회귀 사례로도 옮길 수 있다. 작업 뒤에는 환경 변수를 제거한다.

동률, 상태 지속시간 및 적용 순서는 현재 엔진 정책의 회귀를 검사한다. 게임 실측 검증, 분포 동일성 검정, 전체 Parser Fuzzing, 브라우저 재현성은 이 테스트 범위 밖이다. 전투 종료·턴 한도 구분과 개별 반응 경계의 구체적인 예는 기존 NUnit 테스트에서도 다룬다.

피해 분담 속성은 분담자 시작 HP를 1~20으로 생성해 비치명 분담의 HP 하한에 도달하는 입력도 검사한다. 부모·자식 피해 회계와 기존 분담 제한에 더해, 자식 피해가 적용된 HP와 하한 1을 비교한다. [Chromium과 Native 비교 검증](WASM_GUIDE.md)은 별도 명령으로 실행한다.
