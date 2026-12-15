# 브라우저와 서버 실행 클라이언트

## 화면에서 사용하기

화면 상단의 **실행 위치**에서 브라우저 WASM(기본값) 또는 서버 Native를 선택한다. 서버 설정이 없거나 서버 실행에 실패하면 오류를 표시한다. 요청을 다른 위치로 자동 전달하지 않는다. 새 탭이나 새로고침에서는 브라우저가 기본값이다. 콘텐츠·편성 검증, 일괄·단계 전투, 기보 복원/분기, 접두부·행동 순서·목표/제약 분석, 스탯 역탐색, 장비 배정, 파티·장비 통합 최적화, 복수 상대 가설 평가, 전투 변곡점 탐색 및 계정 Import가 모두 선택한 실행 위치를 사용한다.

**작업공간 → 저장 위치**는 별도 선택이다. 브라우저 실행과 서버 저장, 서버 실행과 로컬 저장을 포함한 네 조합을 사용할 수 있다. 실행만으로 작업공간에 저장하지 않는다. 서버 실행에서는 현재 문서와 분석 요청이 같은 주소의 서버로 전송된다. 계정 Import와 장비 배정은 **계정 원본 및 인벤토리를 실행 서버로 보내기 허용**을 선택해야 전송된다. 이 선택은 현재 탭에서 서버 실행을 사용하는 동안만 유지되며 저장 동의가 아니다.

**실행 정보 및 두 위치 비교**에서 최근 요청의 엔진, 전체 왕복, Runtime 실행, 그리고 해당 호스트에서 제공한 전달·해석 시간을 확인한다. 검증과 일괄 실행은 현재 편집 문서를 두 위치에 명시적으로 보내고, 결과·오류의 일치 여부를 측정한다. 이 동작은 주 실행 위치나 기보를 바꾸지 않는다. 한쪽 호스트 응답을 받지 못하면 동치 여부는 확인 불가다. 양쪽 Runtime이 같은 오류를 반환하더라도 성공이라고 표시하지 않는다.

[공통 클라이언트](../web/src/execution/client.ts)와 [TypeScript Runtime 계약](../web/src/contracts/protocol.ts)을 사용한다. 비교는 계산 결과와 Runtime 오류를 사용하며 엔진 식별자와 타이밍은 별도로 표시한다. 각 호스트의 `roundTripMs`는 해당 클라이언트의 요청 왕복이다. HTTP의 `headersMs`에는 네트워크·프록시·서버 실행이 함께 포함된다. `bodyMs`는 헤더 이후 본문 읽기이며, `decodeMs`는 클라이언트 해석과 계약 검사를 포함한다. `httpRuntimeMs`는 서버 Runtime 호출의 JSON 직렬화까지 포함한다. 시간 구간은 겹칠 수 있으며, 왕복 차이를 순수 엔진 성능 차이로 해석할 수 없다.

## 단계 실행과 복원

단계 실행은 선택한 호스트의 클라이언트에서 `prepare → advance → submit`으로 실행한다. 서버 클라이언트는 첫 단계 요청에서 세션을 생성한다. WASM Worker의 핸들과 HTTP 세션의 핸들은 공유하지 않는다. 요청 중에는 위치 변경과 세션 종료를 막는다. 위치 변경 또는 종료 후 이전 클라이언트를 닫고 핸들은 폐기하지만 편집 문서, 확인된 기보, 마지막 결과와 저장 자료는 보존한다. 서버 연결 종료를 확인할 수 없으면 경고를 표시하며 서버 유휴 세션은 기존 15분 한도로 만료된다. 탭 종료의 세션 정리는 서버 만료에 의존한다.

**기보 실행 상태 복원**은 선택한 경계까지 원본 문서, Seed와 확인된 행동만으로 새 호스트에서 실행하며 기존 엔진 버전과 관측 지문을 검사한다. 기록 이후 처리 여부가 불확실한 요청은 자동으로 재전송하지 않는다. 서버 세션 만료/종료, HTTP 거부, 연결/응답 오류, Runtime 오류를 구분한다. 실패한 세션에서 진행한 마지막 확인되지 않은 행동은 기보에 추가하지 않는다. 다른 분기의 기록은 보존한다.

기보 엔진 식별자가 다른 빌드라면 일반 복원은 거부한다. 이 탭의 같은 기보를 이어서 실행하려는 경우 **다른 빌드에서 모든 분기 검증 후 복원**을 명시적으로 선택할 수 있다. 저장된 분기 각각의 상태와 사건 지문이 일치하는지 확인하고, 모두 일치한 경우에만 이 탭의 기보에 새 빌드 ID를 적용한다. 원래 내보낸 파일과 작업공간 기록은 바꾸지 않는다. 엔진 식별자가 없거나, 관측이 다르거나, 검증 한도(말단 분기 64개 또는 준비·진행·제출 합계 3,000회)를 넘으면 복원하지 않는다. 아직 실행하지 않은 경로의 동치성을 보장하지 않는다.

[저장 클라이언트](../web/src/execution/storage.ts) 및 [서버 OpenAPI](SERVER_RUNTIME.md)의 실행 경로와 별도로 [저장 계약](SERVER_STORAGE.md)을 사용한다. HTTP 요청 예제는 [검증 요청](../examples/server/validate-request.json), [응답](../examples/server/validate-response.json), [시나리오 저장 요청](../examples/server/save-scenario-request.json), [응답](../examples/server/save-scenario-response.json)에 있다. 분석은 [역탐색](../examples/analysis/inverse-request.json)과 [장비 최적화](../examples/analysis/gear-request.json) 예제를 참고한다.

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

`node web/scripts/verify-execution.mjs`는 같은 입력으로 Console, HTTP Native, Chromium WASM의 일괄 실행과 Relay 단계별 정산, Seed·Exact, 역탐색, 장비 배정, Import를 대조하고 SQLite 재실행을 확인한다. 같은 검증에서 UI의 실행 전환 잠금, 실제 서버 세션 종료/만료 응답, 응답을 받지 못한 제출, 기보 복원, 네 저장 조합 및 계정 전송 선택을 검사한다. Release 콘솔·서버와 Release WASM을 준비한 뒤 `node web/scripts/benchmark-analysis.mjs --extended --http --samples 7 --warmup 2`로 [A4.1 측정 계약](BENCHMARKS.md)을 HTTP까지 확장한다. 호스트 순서를 회전하며 같은 결과를 검사한다.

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
