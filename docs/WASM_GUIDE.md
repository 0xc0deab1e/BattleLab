# 브라우저 WASM 실행

.NET 11 SDK, `wasm-experimental` workload, Node.js 20.19+ 또는 22.12+가 필요하다. C# Browser WASM 호스트는 `[JSExport]`로 문자열 요청을 받고 F# Runtime에 전달한다. Runtime은 같은 F# DSL·콘텐츠·엔진을 Native 콘솔과 공유한다. [Microsoft .NET WASM JavaScript interop](https://learn.microsoft.com/en-us/aspnet/core/client-side/dotnet-interop/wasm-browser-app)

저장소 루트에서 실행한다.

```powershell
dotnet workload install wasm-experimental
dotnet publish src/BattleLab.Wasm/BattleLab.Wasm.csproj -c Release
dotnet build src/BattleLab.Console
cd web
npm ci
npm run stage
npm run build
npm run dev
```

Vite가 출력한 주소에서 예제와 DSL 문서를 선택한다. **일괄 실행**은 DSL에 작성된 행동 계획을 사용한다. **단계별 준비** 후 **다음 결정**을 누르면 선택지와 상태를 볼 수 있다. Relay 예제에서 `focus → c`, `blitz → z`를 각각 제출하고 다음 결정으로 진행한 뒤, 같은 결정에서 `reset`과 `hold`를 각각 제출하면 `blitz`의 쿨타임이 0과 1인 분기를 비교할 수 있다. 단계별 실행은 DSL의 행동 계획 대신 사용자의 선택을 사용한다.

첫 실행 요청 시 TypeScript 클라이언트가 모듈 Web Worker를 시작한다. Worker가 `dotnet.js`와 런타임을 불러오고 초기화 중 요청은 하나의 시작 Promise를 공유한다. 완료된 요청은 `requestId`로 연결된다. 오류가 발생하면 원인을 표시하고 다시 실행할 수 있다. Worker 종료는 진행 중인 요청을 중단하고 그 인스턴스의 실행 값과 결정 핸들을 해제한다.

Release는 Interpreter를 사용한다. AOT 및 적극적인 Trimming은 별도 실험이다. 생성 파일은 Git에서 제외한다. 배포 시 `web/dist`를 정적 서버로 제공하고 `.wasm`에 `application/wasm`을 설정한다. 압축과 캐시 헤더의 설정은 제공하는 서버가 담당한다.

## 브라우저 검증

`web`에서 다음을 실행한다. 여러 SDK를 운영하는 경우 `BATTLELAB_DOTNET`으로 Native 검증에 쓸 실행 파일 경로를 지정할 수 있다.

```powershell
npx playwright install chromium
npm run verify
```

Chromium과 Native JSON Lines 호스트에서 같은 일곱 DSL 예제의 상태·종료 결과·이벤트를 비교한다. Relay 예제의 행동 선택, 오류 후 재시도, 반복 분기, 핸들 해제와 Worker 재시작도 확인한다. [실행 계약](RUNTIME_PROTOCOL.md) · [측정 방법 및 결과](BENCHMARKS.md)

## 별도 AOT 실험

기본 Interpreter 자산과 분리해 AOT로 게시한 뒤 같은 검증을 실행할 수 있다. 다음 PowerShell 명령은 저장소 루트에서 실행한다.

```powershell
$aotPath = Join-Path $env:TEMP ("battlelab-aot-" + [guid]::NewGuid().ToString("N"))
dotnet publish src/BattleLab.Wasm/BattleLab.Wasm.csproj -c Release --artifacts-path $aotPath -p:RunAOTCompilation=true -p:PublishTrimmed=true
$env:BATTLELAB_WEB_PUBLIC = Join-Path $aotPath "web-public"
npm --prefix web run stage -- (Join-Path $aotPath "publish/BattleLab.Wasm/release/wwwroot")
npm --prefix web run verify
Remove-Item Env:BATTLELAB_WEB_PUBLIC
```

AOT 실험은 게시 시 Trimming 설정도 바뀐다. 결과의 차이는 두 설정의 결합으로 해석한다. F# 및 FParsec의 Trimming 경고와 호환성은 별도 검토 대상으로 둔다.
