# 개발 명령 실행과 대기

## 커밋의 GitHub Actions 결과 확인

푸시한 SHA 또는 `gh pr view <PR> --json headRefOid`에서 확인한 PR의 전체 SHA를 사용한다. [BattleLab CI](../.github/workflows/ci.yml)는 `main` 대상 PR, `main`으로의 push와 수동 실행을 구분한다. 일반 기능 브랜치 push는 PR에서 `pull_request` 실행으로 확인한다. 이벤트와 워크플로 파일명 또는 ID를 명시하고, 확인해야 하는 워크플로가 여럿이면 각각에 같은 SHA를 전달한다.

```text
node tools/ci/wait.mjs --repo OWNER/BattleLab --sha FULL_SHA --workflow ci.yml --event pull_request
```

- Node.js와 인증된 GitHub CLI를 사용한다. 스크립트는 `gh run list`로 대상 조합의 최신 실행을 선택한다. 등록 전에는 최대 3분 동안 15초 간격으로 확인하고, 등록 후에는 `gh run watch --interval 30 --exit-status --compact`로 대기한다. 전체 기본 제한은 45분이며 `--timeout-seconds`로 1~3600초 사이에서 설정할 수 있다. 기존 실행이 완료된 경우 조회 결과로 바로 종료한다.
- 결과 한 줄에 결론, SHA, 실행 ID, 시도 번호와 URL을 출력한다. 종료 코드 `0`은 성공, `1`은 워크플로 실패, `2`는 취소, `3`은 GitHub 실행 시간 초과, `4`는 명령·접근 오류 또는 기타 결론, `124`는 로컬 대기 제한이다. 대기 제한에 도달하면 실행을 GitHub에서 취소하지 않는다.
- 실패한 실행은 `gh run view RUN_ID --repo OWNER/BattleLab --attempt ATTEMPT --log-failed`로 실패 단계부터 확인한다. 범위를 좁히려면 `--job JOB_ID`를 추가한다. 실패 원인과 재시도 근거를 확인한 뒤 검증을 다시 실행한다.
- Windows에서 `gh`를 설치한 뒤 기존 IDE의 PATH가 갱신되지 않으면 IDE를 다시 시작하거나 해당 프로세스에서 설치 디렉터리를 PATH에 반영한다. 인증은 기존 CLI 인증이나 승인된 자격 증명 저장소를 사용한다. 저장소·PR·Actions 접근이 확인되면 다른 목적의 권한을 추가할 필요가 없다. 개인 PATH·자격 증명 연결은 로컬 환경에서 관리한다. 공식 설치와 명령 옵션은 [Windows 설치 가이드](https://github.com/cli/cli/blob/trunk/docs/install_windows.md), [run watch](https://cli.github.com/manual/gh_run_watch), [run view](https://cli.github.com/manual/gh_run_view)를 참고한다.
- 이 저장소의 관리형 Windows 환경에서 로컬 헬퍼 `.local/battlelab-github.mjs`가 이미 준비되어 있으면 위 명령 앞에 `node .local/battlelab-github.mjs`를 붙여 실행한다. 헬퍼는 필요한 경우 기존 Git Credential Manager 인증을 자식 프로세스에 전달한다. `.local/`은 Git에서 제외되며 헬퍼의 존재는 필수 조건이 아니다. 샌드박스가 네트워크나 자격 증명 접근을 제한하면 해당 명령의 실행 권한을 요청한다.
- CLI 또는 네트워크를 사용할 수 없는 세션에서는 GitHub MCP로 SHA와 이벤트를 지정해 현재 상태를 한 번 확인한다. 완료를 계속 확인할 도구가 없으면 실행 링크와 후속 확인 조건을 남긴다. GitHub MCP의 실행·작업·로그 조회는 개별 시점의 결과를 반환한다.

## 로컬 명령과 외부 작업

| 작업 | 대기 방식 |
| --- | --- |
| 로컬 테스트, Native/WASM 빌드, 패키지 복원·설치 | 기존 `dotnet`·`npm` 명령의 종료 코드와 로그를 사용한다. Windows PowerShell에서 npm 스크립트 실행이 제한되면 `npm.cmd`를 사용한다. |
| 서버·브라우저 | 자동 검증은 `web`의 기존 `verify` 및 `verify:ui`가 Vite와 Playwright 시작을 기다린다. 수동 서버는 시작 로그나 한 번의 제한된 readiness 확인 후 연결한다. |
| 파일 생성·변환 | 기존 명령 종료 후 필요한 산출물만 확인한다. 독립 명령은 병렬 실행하고, 소비 명령은 생산 명령 성공에 연결한다. |
| GitHub API 반영 지연, 네트워크 장애 | 등록 대기는 위 스크립트를 사용한다. 그 밖의 일시적 오류는 기존 CLI의 재시도 기능을 우선 사용한다. 재시도가 필요하면 재시도 가능한 오류에 한해 횟수와 총 시간을 제한한다. 인증·권한 실패는 원인부터 확인한다. |
| PR 병합 가능 상태 | 필요할 때 현재 PR 상태를 한 번 읽는다. GitHub 계산이 진행 중이라면 독립 작업을 진행하고 예상 계산 시점 뒤에 한 번 다시 확인한다. |
| 사람의 승인·결정이나 다른 작업자의 PR 병합 | 독립 작업을 마치고 필요한 후속 조건을 보고한다. |

Codex 명령 실행에서 `yield_time_ms`는 최초 반환까지의 대기 시간이다. 세션 ID를 받으면 기존 프로세스가 계속 실행된다. 예상 소요 시간 동안 독립 작업을 진행한 뒤 빈 입력으로 세션의 종료와 출력을 기다린다. 도구가 한 번에 기다릴 수 있는 시간보다 긴 작업은 제한 시간을 작업 프로세스에 두고, 예상 완료 시점에 맞춰 결과를 받는다. 대기 반환에 출력이 없으면 그 결과를 CI 상태로 해석하지 않는다.

## 작업환경 측정에 따른 적용

- 한 작업의 계약·구현·테스트 위치를 확인하는 독립 검색은 묶어서 실행한다. 이미 읽은 본문은 변경이나 새 단서가 있을 때 필요한 줄만 다시 읽는다.
- 실행 직후 종료될 가능성이 높은 검증에는 기본 최초 대기 시간을 사용한다. 대기 세션을 받으면 유효한 독립 작업을 진행하고, 예상 완료 시점에 동일 세션으로 돌아온다. 독립 검증이 여러 개면 기존 세션의 최종 결과 수신을 한 번의 도구 호출로 묶을 수 있다.
- 검증마다 현재 변경을 직접 검사하는 로컬 명령과 해당 SHA의 CI 범위를 먼저 확인한다. 같은 환경에서 이미 성공한 검증을 다시 호출할 때는 코드·입력·도구 변화와 실패 원인을 확인한다. 실패 시 관련 단계의 로그만 먼저 읽는다.

측정값과 추정 절감, 원복 조건은 [개발 작업 기준선](CODEX_WORKFLOW_MEASUREMENT.md)에 둔다.
