# SQLite 저장 공간

[HTTP 서버](SERVER_RUNTIME.md)는 검색에 필요한 리소스 ID, 종류, 이름, 설명, 생성·수정 시각, 버전과 원본 참조를 SQLite 열에 보관한다. 본문, Runtime 요청과 결과는 별도의 JSON 열에 저장한다. SDK 모델과 전투·DSL 값을 그대로 재현할 수 있어 내부 상태 및 이벤트마다 관계형 테이블을 만들 필요가 없다.

직접 SQL과 `Microsoft.Data.Sqlite`를 선택했다. 현재 모델은 한 리소스 테이블과 작업 공간 키, 짧은 트랜잭션으로 구현할 수 있다. Dapper는 조회 객체 매핑을 줄일 수 있지만 작은 행 매핑이 충분하다. EF Core는 관계형 도메인과 변경 추적, 생성형 마이그레이션이 늘어날 때 검토한다. 파라미터 바인딩, 제약, 트랜잭션과 버전 검사는 명시적으로 사용한다. [SQLite 연결 설정](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/connection-strings)

## HTTP 리소스

| 요청 | 계약 |
| --- | --- |
| `POST /api/v1/resources` | `kind`, `name`, 선택 `description`, `body`, `request`. 201과 Location 및 ETag |
| `GET /api/v1/resources?kind=…&offset=0&limit=20` | 메타데이터와 `nextOffset`. 최신 생성 우선, 최대 100개 |
| `GET /api/v1/resources/{id}` | 메타데이터와 JSON 본문, 보존된 실행 입력 및 응답 |
| `PUT /api/v1/resources/{id}` | 전체 수정. 같은 종류로 수정하며 `If-Match: "버전"` 사용 |
| `DELETE /api/v1/resources/{id}` | `If-Match` 사용. 참조하는 실행이 있으면 409 |
| `POST /api/v1/resources/{id}/rerun` | 저장 입력을 실행하고 201 및 새 실행 리소스의 Location과 ETag 반환 |

ETag가 없으면 428, 현재 버전과 다르면 412를 반환한다. 수정과 삭제는 트랜잭션 안에서 버전을 검사한다. 실행은 SQLite 트랜잭션 밖에서 수행하고 실행 기록을 추가하는 시점에 원본 버전을 다시 확인한다. 그 사이에 원본이 수정됐거나 사라지면 409를 반환한다. 읽기가 가능한 실패 응답도 실행 결과로 남는다. 실행 기록은 불변이며 삭제할 수 있다.

`content`는 사용자 콘텐츠, `lineup`은 편성, `analysis-definition`은 목표 및 제약 JSON을 저장한다. `scenario`와 `kifu`에는 선택한 전투 분기가 `act` 계획으로 기록된 `batch` 요청을 넣는다. `kifu`의 본문에는 전체 기보를 보존한다. 서버 재실행은 함께 보존한 선택 분기의 요청을 사용하고, 브라우저 기보의 다른 분기는 본문에서 읽을 수 있다. `analysis`는 선언적 분석이나 진단, `inverse-search`와 `gear-optimization`은 같은 이름의 Runtime 실행 요청을 보존한다. 저장 입력에는 콘텐츠 문서, Seed, 정책과 실행 예산이 그대로 포함된다.

실행 기록은 검사한 원본 ID·버전과 엔진 식별자, 실행 문서 해시를 담는다. `engineChanged`는 알려진 원본 엔진을 현재 빌드와 비교하고, `contentChanged`는 저장된 입력을 참조 원본의 현재 해시와 비교한다. 알 수 없으면 null이다. 버전 차이가 있어도 원래 입력을 사용해 현재 호스트에서 재실행하며 기록의 원래 결과는 보존된다.

## 계정 데이터

`account-snapshot`은 Import 요청을 주면 허용 필드를 가진 재실행용 파일, 정적 테이블 버전과 정규화된 장비·편성 및 조립 스탯 응답을 별도 열에 보존한다. 장비 최적화의 Import 입력도 같은 필드 선별을 적용한다. 계정 파일은 캐릭터, 장착, 스킬 강화, 장비 옵션·보석, 선물·아카이브·동기화에 필요한 필드만 보존한다. 원본 캡처는 호출자가 관리한다. 사용자가 저장하는 콘텐츠와 JSON은 로컬 자료로 취급하고 계정 원본이나 자격 증명을 본문과 DSL 주석에 넣지 않는다.

서버 프로세스는 시작 시 `BattleLab:Workspace`를 고정한다. 모든 읽기·쓰기와 원본 외래 키는 이 로컬 저장 공간을 포함한다. HTTP 호출자가 공간을 지정할 수 없다. 프로세스와 DB 파일에 대한 로컬 OS 접근이 소유권 경계이며 계정 데이터도 같은 범위에 있다. 원격 다중 사용자 접근에는 인증, 사용자별 공간 권한, HTTPS 및 DB 파일 권한을 적용한 별도 운영 구성이 필요하다.

## 실행, 이전, 재현

```powershell
dotnet run --project src/BattleLab.Server -- --BattleLab:Port 5080 --BattleLab:DatabasePath .local/battlelab.sqlite3 --BattleLab:Workspace local
dotnet build src/BattleLab.Server
node web/scripts/verify-storage.mjs
```

기본 DB 경로는 OS 사용자 로컬 애플리케이션 자료 폴더의 `BattleLab/battlelab.sqlite3`다. 개발 DB와 SQLite 보조 파일은 Git의 추적 범위 밖이다. 시작할 때 `PRAGMA user_version`을 읽고 트랜잭션에서 버전 1 테이블과 버전 2 엔진·콘텐츠 열을 순서대로 적용한다. 다음 스키마 버전도 기존 행을 유지하는 SQL과 검증 Fixture를 함께 추가한다.

[PR #430의 CI 실패](https://github.com/0xc0deab1e/BattleLab/actions/runs/49242574184/job/151492432135)는 저장소 통합 검증이 같은 v1 DB를 사용하는 두 서버를 동시에 시작할 때 발생했다. 테스트 실행 간에는 임시 DB가 분리되어 있었지만 두 서버의 `PRAGMA journal_mode = WAL` 전환이 스키마 트랜잭션보다 먼저 경합했다. 실제 같은 파일을 사용하는 서버도 같은 조건에 놓일 수 있다.

이미 WAL인 DB에는 전환을 다시 요청하지 않는다. 롤백 저널의 최초 WAL 전환에서 SQLite가 일시적인 `BUSY`를 반환하면 해당 비풀링 연결을 닫고 짧게 간격을 두어 초기화 예산 내에서 재시도한다. 일반 명령 제한시간은 변경하지 않으며 다른 오류는 감추지 않는다. 스키마 버전 조회와 마이그레이션은 별도의 즉시 쓰기 트랜잭션으로 직렬화하여, 나중에 들어온 서버가 커밋된 버전을 다시 확인하도록 한다.

`verify-storage.mjs`는 서로 다른 신규 DB와 동일 신규 DB의 병렬 기동, 롤백 저널의 읽기 잠금이 잠시 유지되는 공유 v1 DB의 동시 이전, 실행 데이터와 재시작 후 보존을 검사한다. 기동에 실패한 서버의 형제 프로세스까지 종료한 뒤 임시 파일을 삭제한다. 이전에는 서버를 정지하고 DB를 일관된 스냅샷으로 백업한다. CI는 v1에서 시작해 이전, 재시작, 동일 DB의 공간 격리, 경쟁 갱신, 참조 제약 및 재실행을 검증한다.

브라우저에서 서버 저장을 선택하고 IndexedDB와 개별 작업을 복사하려면 [D32 작업공간 연결](OUTERPLANE_D32_SERVER_WORKSPACE.md)을 참고한다.
