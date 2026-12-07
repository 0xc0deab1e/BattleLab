# ADR-0020 · 콘텐츠 등록과 실행 DSL

- **상태** Accepted · 구현됨
- **결정일** 2026-12-02 KST
- **관련 기록** [ADR-0012](0012-content-and-external-dsl.md), [ADR-0015](0015-runtime-protocol-and-handles.md), [ADR-0019](0019-scenario-builder-input-and-provenance.md)

버전 있는 Manifest는 정의의 경로와 의존성, 출처, 구현 범위 및 검증 상태를 관리한다. 실제 계산 입력은 기존 DSL에서 컴파일한다. 의존성 참조에 패키지 ID를 사용하고 실제 정의 ID는 DSL 그대로 전달한다. 선언 중복, 누락, 순환과 사용자 입력 충돌은 명시적으로 실패한다. Manifest의 Partial과 Tested는 서로 다른 속성이며, Observed에는 관측 기록이 필요하다.

배포는 Vite 정적 자산을 공유한다. 파일 경로와 실제 위치를 확인하고 선택한 의존성만 읽을 수 있게 해시 기반 경로를 스테이징한다. 실행 스냅샷에는 실제 DSL, 패키지 버전·구현 범위 및 부팅 자산 해시를 함께 보관한다. 패키지 등록 시 해당 패키지의 재현 입력과 기대 결과를 추가하며, 호스트 간 검증에는 기존 Runtime을 사용한다.

OUTERPLANE 팩의 소스 등록은 여러 캐릭터 PR이 같은 JSON 배열과 버전 줄을 수정하지 않도록 `pack.json`과 독립적인 등록 조각으로 관리한다. 배포 스키마와 저장한 실행 기록은 그대로 유지한다. [콘텐츠 라이브러리 가이드](../CONTENT_LIBRARY_GUIDE.md)
