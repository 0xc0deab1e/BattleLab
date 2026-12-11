# 브라우저와 서버 실행 클라이언트

기존 시나리오 빌더는 Web Worker의 WASM Runtime을 계속 사용한다. 후속 UI는 같은 [TypeScript Runtime 요청·응답](../web/src/contracts/protocol.ts)으로 브라우저 또는 HTTP Native를 선택할 수 있다. [클라이언트](../web/src/execution/client.ts)는 실행 위치, 엔진 버전, Runtime 응답, 전달과 실행 시간 정보를 공통 형식으로 제공한다.

```ts
const wasm = new WasmExecutionClient();
const server = new ServerExecutionClient();
const result = await compareExecution({ op: 'batch', documents }, [wasm, server]);
await Promise.all([wasm.close(), server.close()]);
```

비교 실행은 상태 없는 작업을 두 위치에 전달한다. 계산 결과의 동치 비교에는 결정적 Runtime 데이터와 오류를 사용하고, 엔진 빌드 식별자와 타이밍은 각 실행의 메타데이터로 표시한다. HTTP Problem Details, 네트워크 오류와 Worker 전송 오류는 Runtime의 `ok: false`와 구분된다. 타이밍의 `headersMs`에는 네트워크·프록시·서버 실행이 함께 포함된다. `bodyMs`는 헤더 이후 본문 읽기이며 `decodeMs`는 클라이언트의 JSON 해석과 계약 검사를 포함한다. `httpRuntimeMs`는 서버 Runtime 호출의 JSON 직렬화까지 포함한다. 전체 전달 시간의 차를 엔진 성능 차이로 추정할 수 없다.

단계 실행은 위치별 별도 클라이언트를 만들고 각 위치에서 `prepare` → `advance` → `submit`을 실행한다. 서버 클라이언트는 처음 단계 작업 시 HTTP 세션을 생성하고 `close()`에서 종료한다. Worker 인스턴스와 HTTP 세션은 서로 다른 핸들 공간이다. UI는 실행 위치를 변경할 때 원본 문서와 행동 선택으로 새 세션을 처음부터 시작한다. HTTP 취소 신호를 사용하면 클라이언트 대기가 중단될 수 있으므로 완료 여부가 알려지지 않은 상태 변경을 자동 재전송하지 않는다.

[저장 클라이언트 및 타입](../web/src/execution/storage.ts)은 목록·조회·등록·수정·삭제와 재실행을 지원한다. 수정과 삭제에는 마지막으로 받은 버전을 전달한다. UI 인계에 [서버 OpenAPI](SERVER_RUNTIME.md)와 [저장 계약](SERVER_STORAGE.md)을 사용한다.

공통 JSON 계약을 확인할 수 있는 실제 HTTP 예제는 [검증 요청](../examples/server/validate-request.json)과 [응답](../examples/server/validate-response.json), [시나리오 저장 요청](../examples/server/save-scenario-request.json)과 [응답](../examples/server/save-scenario-response.json)이다. 타이밍, 리소스 ID와 생성 시점은 실행마다 달라질 수 있다. 분석 기능은 [역탐색](../examples/analysis/inverse-request.json)과 [장비 최적화](../examples/analysis/gear-request.json) 예제로 확인할 수 있다.

## 로컬 연결

개발 시 Native 서버와 Vite 모두 루프백에 바인딩한 뒤 Vite의 같은 Origin 프록시를 사용한다.

```powershell
# 서버 터미널
dotnet run --project src/BattleLab.Server -- --BattleLab:Port 5080 --BattleLab:BrowserOrigin http://127.0.0.1:5173 --BattleLab:DatabasePath .local/battlelab.sqlite3

# Web 터미널
$env:BATTLELAB_WORKSPACE_SERVER = 'http://127.0.0.1:5080'
npm.cmd --prefix web run dev -- --host 127.0.0.1 --port 5173 --strictPort
```

빌드된 UI를 서버와 함께 제공할 때는 WASM을 게시하고 `npm --prefix web run stage`, `npm --prefix web run build`를 실행한다. 서버 인자 `--BattleLab:StaticRoot`에 생성된 `web/dist`의 절대 경로를 지정하면 루프백에서 UI와 API를 같은 Origin으로 제공한다. 환경 변수의 키는 `BattleLab__Port`, `BattleLab__StaticRoot`, `BattleLab__DatabasePath`, `BattleLab__Workspace`, `BattleLab__BrowserOrigin`이다.

## 사설 EC2 실행 준비

대상 Linux 아키텍처의 .NET 11 ASP.NET Core Runtime, 서버의 Release 게시물, `web/dist`, 서비스 전용 OS 계정, 영속 DB 디렉터리를 준비한다. `dotnet publish src/BattleLab.Server -c Release -o artifacts/server`로 게시하고, 서비스에서 `dotnet BattleLab.Server.dll`을 루프백 포트, 절대 정적 경로와 서비스 계정 전용 SQLite 경로로 실행한다. 서비스 단위에 재시작 정책과 작업 디렉터리, 환경 설정을 넣고 별도로 DB 백업을 수행한다.

개인용 원격 접속에서는 예를 들어 SSH 로컬 터널 `ssh -N -L 5080:127.0.0.1:5080 ec2-user@<host>`로 로컬 주소를 이용할 수 있다. 서버의 포트를 인터넷에 개방할 필요가 없다. 여러 사용자가 이용하는 HTTPS 프록시를 도입할 때는 인증과 사용자별 저장 권한, 프록시 신뢰 범위, 요청·세션 한도, 계정 데이터 접근 검사를 별도로 설계해야 한다. 현재 로컬 호스트와 SQLite 저장 계약은 그 서비스의 인증 계층을 제공하지 않는다.

## 검증

`node web/scripts/verify-execution.mjs`는 같은 입력으로 Console, HTTP Native, Chromium WASM의 일괄 실행과 Relay 단계별 정산, Seed·Exact, 역탐색, 장비 배정, Import를 대조하고 SQLite 재실행을 확인한다. Release 콘솔·서버와 Release WASM을 준비한 뒤 `node web/scripts/benchmark-analysis.mjs --extended --http --samples 7 --warmup 2`로 [A4.1 측정 계약](BENCHMARKS.md)을 HTTP까지 확장한다. 호스트 순서를 회전하며 같은 결과를 검사한다.

Windows 10, Ryzen 3 3200G, .NET 11 Release, Chromium 145에서 초기 S3 구현을 워밍업 2회 뒤 7회 측정한 중앙값이다. HTTP는 로컬 Vite 프록시 경유다.

| 요청 | Console 왕복 ms | HTTP 왕복 ms | WASM 왕복 ms | HTTP 서버 Runtime 호출 ms | HTTP 헤더 이후 본문 / 디코드 ms |
| --- | ---: | ---: | ---: | ---: | ---: |
| D16 노티아 | 15.44 | 24.10 | 122.10 | 15.80 | 0.30 / 0.30 |
| D16 루나 | 13.33 | 23.20 | 152.80 | 16.77 | 0.30 / 0.30 |
| D17 리샤 Exact | 8.02 | 14.10 | 102.70 | 7.59 | 0.50 / 0.30 |
| 합성 동전 Exact | 1.15 | 5.60 | 10.20 | 0.85 | 0.20 / 0.30 |
| AP 역탐색 | 1.17 | 5.90 | 10.70 | 0.97 | 0.20 / 0.30 |
| D24 장비 배정 | 12.77 | 21.50 | 148.90 | 12.21 | 0.40 / 0.60 |

TCP 루프백, 프록시, 클라이언트 인코딩과 경계 검증은 왕복에 포함된다. 각 중앙값 차이는 독립적으로 계측한 순수 전송 비용과 다르다. 이 측정은 실행 위치 자동 선택의 임계값으로 사용하지 않는다.
