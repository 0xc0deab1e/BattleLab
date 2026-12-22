# HTTP Native Runtime

[ASP.NET Core 서버](../src/BattleLab.Server/)는 기존 F# `RuntimeSession.Handle`에 요청을 전달한다. REST 경로는 작업과 세션을 지정하고 JSON 본문은 [Runtime 계약](RUNTIME_PROTOCOL.md)을 따른다. 단일 RPC 경로와 비교해 작업별 HTTP 정책과 OpenAPI 목록을 제공하며, 기능별 DTO를 다시 작성할 때 드는 호환 비용을 피한다.

| HTTP 경로 | 역할 |
| --- | --- |
| `POST /api/v1/execute/{operation}` | 검증, 일괄 실행, 선언적 분석, 역탐색, 장비 최적화, Import 등 |
| `POST /api/v1/sessions` | 201과 실행 세션 ID 및 유휴 만료 시간 |
| `POST /api/v1/sessions/{id}/execute/{operation}` | `prepare`, `advance`, `submit`, `inspect`, `release` |
| `DELETE /api/v1/sessions/{id}` | 204와 세션 자원 해제 |
| `GET /openapi/v1.json` | 실제 경로와 미디어 형식·상태 코드의 OpenAPI |

저장과 재실행은 별도의 [SQLite 리소스 계약](SERVER_STORAGE.md)을 사용한다.

본문의 `op`는 경로와 같아야 하며 생략하면 경로 값을 사용한다. HTTP 200은 Runtime 호출이 완료됐음을 뜻하며 내용의 `ok`로 검증·전투 오류를 구분한다. HTTP 경계는 Problem Details로 잘못된 JSON·작업 불일치 400, 세션 부재 404, 세션 사용 중 409, 본문 초과 413, 미디어 형식 415, 세션 수 초과 429, 실행 슬롯 부족 503을 반환한다.

`evaluate_opponents`와 `find_battle_boundaries`는 표준 HTTP 본문 상한인 2,000,000 바이트를 사용한다. 계정 인벤토리를 받는 `optimize_joint`와 `evaluate_opponent_team_specs`는 기존 Import·장비 배정과 같이 24 MiB다. 입력의 문서·참가자·탐색 예산은 기존 Runtime이 검증한다. 동시 실행 상한은 논리 프로세서 수의 절반을 1~4 범위로 제한한 값이다. 실행 직전 취소를 확인하고 시작한 동기 Runtime 호출은 엔진 예산까지 진행할 수 있다. 연결 종료 뒤에도 완료된 세션 변경은 유지된다. 프로세스당 최대 16개 세션이 있고 유휴 15분 이후 만료된다. 세션별 작업은 직렬화된다. Runtime 핸들은 해당 호스트와 세션에 종속된다.

`X-BattleLab-Engine`은 엔진 빌드 식별자이며 `X-BattleLab-Content`는 요청 문서 배열의 정확한 JSON 표현에 대한 SHA-256이다. `Server-Timing`의 `runtime`은 계산과 Runtime 응답 직렬화, `app`은 본문 읽기와 경계 처리까지 포함한다. 구조화 로그에 작업, 요청 ID, 세션 사용 여부와 처리 시간을 남긴다.

## 로컬 실행과 재현

```powershell
dotnet run --project src/BattleLab.Server -- --BattleLab:Port 5080
curl.exe -sS -H 'Content-Type: application/json' --data-binary '@examples/analysis/inverse-request.json' http://127.0.0.1:5080/api/v1/execute/inverse_search
curl.exe -sS http://127.0.0.1:5080/openapi/v1.json
```

[요청](../examples/analysis/inverse-request.json)과 [응답 데이터](../examples/analysis/inverse-result.json)는 같은 Runtime을 사용한다. HTTP에서는 응답 봉투와 타이밍이 추가된다. 두 호스트를 검증하려면 `dotnet build src/BattleLab.Console`, `dotnet build src/BattleLab.Server`를 실행하고 `node web/scripts/verify-server.mjs`를 실행한다.

서버는 IPv4 루프백에서 제공한다. 브라우저는 같은 Origin이나 `BattleLab:BrowserOrigin`으로 명시한 로컬 Origin과 로컬 프록시를 사용한다. 현재 범위는 로컬 OS 사용자를 신뢰하는 단일 사용자다. 원격 서비스에는 인증, 저장 공간 단위 권한, HTTPS 및 접근 경계가 필요하다. [Kestrel 엔드포인트 설정](https://learn.microsoft.com/aspnet/core/fundamentals/servers/kestrel/endpoints)
