# 변경 영향 기반 CI

`BattleLab CI`의 `Build and verify` 잡은 `main` 대상 PR, `main` push 및 merge queue에서 항상 실행된다. 워크플로에 경로 필터를 적용하지 않는다. 기존 잡 내에서 검사를 조건부 실행하며 필요한 단계가 실패하면 같은 상태 검사가 실패한다. 실행 요약에서 선택된 영역, 실행·생략한 검사 묶음과 이유를 확인할 수 있다.

| 변경 | PR 필수 검사 범위 |
| --- | --- |
| README 또는 Markdown 문서만 | 새로 추가한 단순 인라인 저장소 상대 링크 대상 확인. `docs/OUTERPLANE_*.md`는 Python 감사도 실행 |
| 루트 `dev.sh`만 | Bash 문법·도움말·입력 검증, 대체 명령으로 Native/WASM 분기 및 서버 프로세스 정리 확인. .NET, npm, 소켓은 사용하지 않음 |
| Web UI 소스만 | TypeScript·Web 빌드, 기존 Chromium UI와 Native/WASM 검증, Web HTTP/WASM 클라이언트 회귀. 독립 Native 테스트와 HTTP 계약 테스트는 생략 |
| 개별 OUTERPLANE 캐릭터 DSL만 | Python 콘텐츠 감사, Native 테스트, Web 빌드와 기존 Native/WASM·콘텐츠 및 클라이언트 회귀. 독립 HTTP 계약 테스트는 생략 |
| Import·StatAssembly, Engine·Runtime·공통 계약, CI·빌드 설정, 등록/예제/공통 콘텐츠, 분류되지 않은 경로 | 기존 전체 검증 |
| 문서+런처+Web 등 복합 | 필요한 검사 합집합. 하나라도 전체 대상이면 전체 검증 |

모든 실행에서 분류 테스트와 범위 판정을 수행한다. PR은 체크아웃된 테스트 병합 커밋의 부모가 이벤트의 base/head와 일치할 때에만 base에서 병합 결과까지의 Git diff를 사용한다. PR의 base 변경 이벤트도 감지한다. push는 실제 이벤트의 이전 커밋부터 현재 커밋까지 비교하며, 제품 변경이 포함되면 통합 검증을 위해 전체를 실행한다. 파일 이동은 삭제와 추가로 각각 검사한다. 검증할 범위를 확정할 수 없거나 빈 diff, 비정규 파일 변경이면 전체로 돌아간다. 분류기 자체 실행 오류는 잡을 실패시킨다. base 최신화 강제 여부나 필수 검사 정책은 저장소 설정의 책임이며 이 변경은 해당 설정을 수정하지 않는다.

Actions에서 **Run workflow**를 선택하면 변경 범위와 관계없이 전체 검사를 실행한다. `verify_ui`를 켜면 기존 Extended UI regression까지 실행한다. 수동 실행은 일반 PR 검사를 대체하지 않는다. 제품 변경이 main에 들어올 때 전체 검증을 유지하므로 선택 경로에 별도 주기 작업을 추가하지 않았다. 링크 확인은 새로 추가한 단순 인라인 상대 링크만 다룬다. 외부 사이트, 앵커, 참조 스타일, 기존 문서의 역방향 참조를 전수 검사하지 않는다.

## 비용과 재현

[PR #223의 기존 실행](https://github.com/0xc0deab1e/BattleLab/actions/runs/49057625528)에서 잡 실행은 **386초**. [다른 기존 전체 실행](https://github.com/0xc0deab1e/BattleLab/actions/runs/48742995315)은 **409초**였다. 큐 대기 제외, GitHub Actions 단계 시작·종료 시각 기준이다.

| 단계 | #223 | 비교 실행 |
| --- | ---: | ---: |
| Native 테스트 | 85초 | 89초 |
| WASM 도구 설치 + 게시 | 68초 | 71초 |
| Chromium 설치 | 32초 | 37초 |
| Native/WASM·콘텐츠·UI 검증 | 95초 | 101초 |
| Web HTTP/WASM 클라이언트 회귀 | 53초 | 56초 |
| HTTP Runtime·OpenAPI (서버 빌드 포함) | 11초 | 12초 |
| Web 패키지 설치 | 2초 | 2초 |

#223은 npm 다운로드 캐시 적중이었지만 Chromium·WASM 설치와 전체 실행은 반복됐다. 이 PR은 기존 npm 캐시를 유지하고 가벼운 변경일 때 설치 자체를 생략한다. 독립 HTTP 검사를 건너뛰어도 Web 회귀의 실제 HTTP 호스트를 위해 서버 빌드는 필요하다. 표의 기존 소요 시간은 비용의 근거이지 새 실행의 절감 시간을 보장하지 않는다. 전체 이력 checkout을 사용하므로 저장소가 성장하면 checkout 비용을 다시 측정한다.

```sh
python3 -m unittest discover -s tools/ci -p 'test_impact.py' -v
bash tools/ci/verify-dev.sh
```
