# 변경 영향 기반 CI

PR과 main 통합에 필요한 검사는 `BattleLab CI`의 **Build and verify**입니다. 워크플로 자체는 경로로 건너뛰지 않습니다. 각 실행의 요약이 판정 근거, 선택된 검사, 생략된 검사와 빌드 선행 조건을 보여 줍니다. **영향 검증 통과는 전체 통합 검증 통과와 다릅니다.**

## 실행표

| 변경 | 실행 | 실행하지 않는 주요 검사 |
| --- | --- | --- |
| 일반 Markdown, 독립 `dev.sh` | 새 상대 링크 확인 또는 런처 문법·실행 분기 테스트. OUTERPLANE 감사 Markdown은 Python 감사도 실행 | 제품 SDK·패키지 설치 및 빌드 |
| 연구 결과 JSON·CSV 및 보고서 | JSON 구조와 중복 키, CSV 열 구조, 문서 링크 | Node/.NET 설치, 제품 빌드, 실험 재측정 |
| 연구 스크립트 | JS는 Node 문법 검사, F#은 SDK 파서로 구문만 검사. 구조 검사도 필요한 경우 결과 파일 검사와 합침 | 제품 빌드와 전체 실험 실행. 파싱은 타입 검사나 실험 결론 재현이 아님 |
| 벤치마크 전용 프로젝트 소스·프로젝트 파일 | 전용 프로젝트 빌드 | 제품 회귀, 벤치마크 실행 |
| HTTP 서버·API·SQLite 소스 또는 전용 테스트 | Debug 서버와 비교 기준인 Console 각 한 번 빌드, HTTP/OpenAPI 및 SQLite 실제 검증 | 전체 Native 테스트, npm·Chromium 설치, WASM 게시·동치, Web 빌드 |
| Native Console 코드 | Native 파티 요청과 Console↔WASM 동치 검증. Console은 동치 검증의 기준 호스트 | HTTP 서버·SQLite와 Web 빌드. Console 전용 테스트만 바꾸면 Native 요청 검증만 실행 |
| 일반 Web UI·상태 관리 | TypeScript/Vite, Web 단위 테스트, 실제 HTTP Native를 사용하는 Chromium 브라우저 흐름. 합성 편성·계정 Import·설정 원복·분석 및 모바일 화면 포함 | WASM workload·게시, Native/WASM 동치, 전체 Native 테스트 |
| WASM 호스트나 핵심 Web 실행 경계(Worker·실행 클라이언트·공통 실행 스토어·진입점) | 게시, Native↔WASM 동치, 실제 브라우저의 HTTP/WASM 전환·세션·저장 검증, Web 컴파일 | 별도 HTTP API 스위트와 전체 Native 테스트. 공통 요청 계약 변경은 아래 전체 제품 검증 |
| 캐릭터 및 지원 팩의 DSL·JSON | Python 콘텐츠 감사, Native 테스트, 실제 Native/WASM 콘텐츠 동치 | 별도 HTTP 서버·Web 클라이언트 검사 |
| Engine·Content/Dsl·공용 Runtime·공용 계약·Import/StatAssembly·공용 테스트 입력 | **전체 제품 검사**: Python 감사, Native, HTTP/OpenAPI, WASM 게시·동치, Web 단위/빌드/양 호스트 브라우저 | 변경 영역에 무관한 도구 검사만 생략 가능 |
| CI·빌드 설정·도구 공용 경로·미분류 파일·비정규 파일 | 전체 검증. 예컨대 공유 도우미나 패키지 lockfile은 좁게 분류하지 않음 | Extended UI와 벤치마크 재현은 명시적으로 선택 |

일반 UI 경로는 라이브러리와 합성 편성만 스테이징하고 실제 서버로 실행합니다. 이 빌드는 **제품 WASM 산출물**이 아니며 배포하지 않습니다. WASM 호출·Worker·호스트 계약 변경은 별도 브라우저/동치 검증에서 잡습니다. 동치 검사 본체는 Console·Chromium을 사용합니다. 기존 동치 스크립트에 포함돼 있던 브라우저↔SQLite 저장 검사는 브리지 선택 시에만 같이 실행하고, 기존 로컬 `npm run verify`에서는 계속 실행합니다.

## 필수 검사와 주기

- PR: 이벤트 base/head와 실제 체크아웃 합성 병합 커밋의 두 부모가 일치해야 합니다. Merge Queue는 이벤트의 실제 base→group HEAD를, main push는 before→after 범위를 검증합니다. 가능한 범위를 증명하지 못하거나 빈 diff이면 전체로 돌아갑니다. 이동은 삭제와 추가로 각각 평가합니다. 유효한 범위의 모든 파일을 합집합으로 검사합니다. 판정 프로그램 오류는 체크를 실패시킵니다.
- 공개 main ruleset 확인 결과 필수 상태 검사는 `Build and verify`이며 최신 base 강제는 꺼져 있었습니다. 변경하지 않았습니다. PR 결과를 재사용하려면 검사된 **통합 트리**, 검증 선택 및 설정/도구가 실제 병합 결과와 같아야 합니다. SHA 또는 동일한 PR 번호만으로는 증명할 수 없고, 다른 PR이 끼면 최종 조합을 다시 검사해야 합니다. 이 변경은 이전 PR의 성공 상태를 복사하지 않습니다. main에서는 해당 통합 델타만 재검증하고 주간 전체 실행으로 나머지 조합을 확인합니다. 서로 다른 main push는 하나로 취소·합치지 않습니다. 이전 before→after 구간이 후속 실행에서 사라지기 때문입니다.
- 주간 예약: 전체 제품 및 기본 도구 검증 (월요일 04:37 KST 예정, GitHub 큐 지연 가능). 수동 **Run workflow**에서 `full`(기본), `wasm-publish`(게시만, Node·Chromium 없음), `parity`(게시+Native/WASM), `research`(벤치마크 프로젝트 빌드 및 문서화된 두 합성 실험 재현)을 선택할 수 있습니다. `full`에 `verify_ui`를 켜면 기존 Extended UI regression도 실행됩니다. 수동·주간 결과는 별도 체크 이름으로 표시되어 PR의 필수 상태를 대신하지 않습니다.
- 연구 재현은 스펙 공간 탐색과 불완전 정보 예제의 결과·불변식 확인입니다. CPU 시간과 메모리 측정값의 동일성은 요구하지 않습니다. 다른 실험은 해당 연구 문서의 명령으로 재현합니다.

## 과거 실측 및 새 실행 계획 재생

GitHub Actions API의 최초 시도 job 시작~종료와 workflow 시작~갱신 시각으로 계산했습니다. 기존에는 하나의 job이므로 Runner 사용 시간은 아래 job 시간과 같습니다. 최초 등록 전 큐 대기는 포함하지 않습니다.

| 실측 실행 | Workflow 경과 / Runner | Native 테스트 | WASM 설치·게시 | Chromium 설치 | Native/WASM | Web 양 호스트 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| [#432 SQLite](https://github.com/0xc0deab1e/BattleLab/actions/runs/49245302674) | 408 / 399초 | 88 | 17+51 | 38 | 94 | 59 |
| [#428 연구](https://github.com/0xc0deab1e/BattleLab/actions/runs/49242542396) | 408 / 404초 | 84 | 20+50 | 40 | 91 | 57 |
| [#430 연구, 수정 반영 후](https://github.com/0xc0deab1e/BattleLab/actions/runs/49247819174) | 413 / 410초 | 85 | 21+51 | 37 | 94 | 60 |
| [#430 main 통합](https://github.com/0xc0deab1e/BattleLab/actions/runs/49249131628) | 418 / 398초 | 88 | 21+51 | 27 | 93 | 58 |
| [#414 UI와 공용 검증 코드 PR](https://github.com/0xc0deab1e/BattleLab/actions/runs/49192496916) | 378 / 374초 | 76 | 19+50 | 28 | 87 | 57 |
| [#414 main 통합](https://github.com/0xc0deab1e/BattleLab/actions/runs/49193422728) | 508 / 504초 | 120 | 19+67 | 21 | 133 | 82 |
| [#424 Markdown](https://github.com/0xc0deab1e/BattleLab/actions/runs/49197582507) | 11 / 9초 | — | — | — | — | — |

**계획 재생이지 새 GitHub 실측이 아닙니다.** 실제 병합 트리의 델타를 새 분류기에 넣었을 때 #432는 HTTP+문서, #428·#429·#430은 JS 구문+결과 구조+문서, #431은 F# 구문+결과 구조+문서가 선택됐습니다. 일반 UI는 기존과 달리 실제 Native 브라우저에만 연결됩니다. 내용 DSL과 공통 엔진의 동치 검증은 유지됩니다.

- #432의 기존 시간 중 새 HTTP 경로에 남는 측정 단계 합계는 약 **37초**입니다(Checkout·SDK·Console·Server·HTTP 등, 새 실행 예측의 기준). 빠지는 WASM 설치/게시·동치·양 호스트 단계만 합쳐도 **221초**였으며, 새 Runner의 실제 경과 시간은 아직 측정하지 않았습니다.
- #428·#430 연구 경로는 제품 .NET 빌드·WASM 게시·npm·Chromium을 모두 제거합니다. 순수 Markdown·결과 데이터는 Node 설정도 하지 않습니다. 위 표의 성공 실행과 동일 장비에서 개선 경로를 교차 실행한 수치는 아닙니다.
- 로컬 Native 기반 Chromium 흐름은 이미 설치된 브라우저·패키지·빌드 결과를 사용해 **26.2초**였습니다(스테이징 2.6초, TypeScript/Vite 18.8초 별도). 새 CI에서 npm·Chromium 설치와 서버 빌드를 포함한 시간을 별도 확인해야 합니다.
- 기존 #432에서 npm 다운로드 캐시는 실제로 적중했지만 `npm ci`(3초), Chromium 설치(38초), WASM workload·게시(68초)는 반복됐습니다. npm 다운로드 캐시는 유지합니다. Chromium·NuGet·WASM 바이너리의 새 교차 실행 캐시는 추가하지 않았습니다. 캐시 미적중의 비교 실측은 없습니다.
- Debug 호스트와 WASM 산출물은 필요한 경우 경로별 각 한 번만 빌드하여 이후 단계에서 재사용합니다. Native 테스트 프로젝트의 restore/빌드 확인은 일부 중첩되나 같은 Runner의 공용 산출물을 사용합니다. HTTP·독립 Native 테스트·WASM 게시를 병렬 Job으로 나누면 전체 경과 시간은 줄 수 있지만 checkout/SDK/의존성 및 호스트 산출물 전달이 중복됩니다. 이 PR은 분할 비용 없이 실제 불필요한 검사를 줄이기 위해 단일 필수 Job을 유지합니다.

## 남은 위험과 로컬 확인

좁은 Web 검사와 HTTP 검사만으로 모든 프론트엔드–WASM–서버 조합을 검증하지 않습니다. 실행 연결부·공용 입력 변경, 주간 전체, 수동 전체 및 Extended UI에서 해당 검사를 수행합니다. 문서 링크는 새로 추가한 단순 인라인 저장소 상대 대상만 확인하며 외부 URL·앵커와 기존 역방향 참조는 검사하지 않습니다. 검증 가능한 Git 델타가 없는 수동·예약 실행에서는 이 링크 판정을 생략합니다.

```sh
python3 -m unittest discover -s tools/ci -p 'test_*.py' -v
python3 tools/ci/verify_research.py
dotnet fsi --exec tools/ci/verify-research-syntax.fsx benchmarks/*.fsx
bash tools/ci/verify-dev.sh
```
