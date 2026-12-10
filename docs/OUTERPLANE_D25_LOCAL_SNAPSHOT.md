# D25 — 로컬 계정 스냅샷 호환성 확인

[최초 명세의 읽기 전용 수집 목표](https://github.com/0xc0deab1e/BattleLab/blob/217795fc907e24d15dd02f23ce4a07dbb5145478/docs/project_spec.md)에서 **이미 확보한 로컬 파일을 분석에 쓰는 경계**만 실험했다. Steam을 설치하거나 실행하지 않았고, 플러그인·게임 프로세스·실제 계정에 접근하지 않았다. 계정/장비 스냅샷과 실전 전투 이벤트는 다른 입력이다.

**결론:** 호환 정적 키트와 기존 형식으로 정제된 적법한 로컬 파일이 이미 있다면 현행 Import를 쓸 수 있다. Gear Solver의 현재 공개 정적 묶음 및 새 클라이언트 스냅샷을 그대로 넣어 완전한 스탯을 얻는 경로는 확인되지 않았다. 수집기를 하나 더 만들어도 두 호환성 문제는 해결되지 않는다.

## 현재 Import에 연결되는 범위

Gear Solver [공개 데이터 형식](https://github.com/Sevih/gear-solver/blob/92b0de56ffdac92f7531beba3223fb06e10005db/packages/core/src/raw.ts)과 [스냅샷 파일 목록](https://github.com/Sevih/gear-solver/blob/92b0de56ffdac92f7531beba3223fb06e10005db/wiki/Capture-Pipeline.md)을 BattleLab [계정 정규화](../src/BattleLab.Outerplane/AccountImport.cs) · [Runtime Import](OUTERPLANE_IMPORT.md#runtime-요청)와 대조했다.

| 로컬 입력 | BattleLab에서 사용하는 정보 | 보존 범위 |
| --- | --- | --- |
| `user_character.json / CharList` | `CharID`/ `FusionCharID`는 기본·융합 정의, `CharUID`는 계정 내 조인 키. 경험치, 초월, 한계 돌파, 융합 단계, 스킬 레벨, 필요 시 신뢰 수치를 읽는다. | 표시명·외형·프리셋·덱은 Import 키가 아니다. 빠진 진행 값을 0으로 바꾸지 않는다. |
| `user_item.json / ItemList` | `ItemID`는 장비 정의, `ItemUID`는 장비 인스턴스, `CharUID`는 착용자(`0` 미장착). 강화·돌파·특이점, 주·부옵션과 보석 식별자를 연결한다. 슬롯·성급·세트는 정적 정의에서 읽는다. | ID를 JS `number`로 변환하지 않는다. 슬롯 충돌 또는 미확인 장비는 결과 진단으로 남긴다. 로컬에서 편집한 Gear Solver 장착안은 실측 장착 상태가 아니다. |
| `user_gift.json / GiftList`, `user_archive.json / ArchiveCharacterRewardInfo` | 기아스·도감 조립에 참고한다. | 이름이 같은 파일이라도 모양을 검사한다. 확인되지 않은 배열을 빈 배열로 만들지 않는다. 도감의 부가 배열은 [현행 형식](../src/BattleLab.Outerplane/AccountImport.cs)을 따른다. |
| `synchro_info.json / SynchroList` | `ID`와 `CharUID`로 유효 레벨 검증에 활용한다. | 공개 수집 파일 목록에서 확인하지 못했다. 실제 유효 레벨 근거가 있으면 기존 명시 입력을 사용하고, 없으면 불완전 상태를 유지한다. |
| 별도 정적 JSON 폴더 | 스키마 2, 리소스 버전, 정적 해시 식별자와 테이블·참조 검증을 모두 만족해야 한다. | 스냅샷 시점의 리소스 버전과 비교한다. Capture/Steam 버전이나 BattleLab 실행 콘텐츠 버전과 동일 개념이 아니다. |

### 재현 1: 공개 정적 묶음은 기본 검사를 통과하지 않음

[Gear Solver 고정 묶음](https://github.com/Sevih/gear-solver/tree/92b0de56ffdac92f7531beba3223fb06e10005db/data/derived)의 선언은 `schema=2`, GV `1.11.801`, `hash=ae97e3aa826f`다. 원본을 변경하지 않고 계정 데이터를 빈 합성 목록으로 대체해 검증했다. Native `--runtime-jsonl`은 `import_error / missing-option-buff`를 반환했다. 따로 대조하면 `options.json`의 270개 행이 `buffs.json`에 없는 고유 ID 112개를 참조한다. 버전과 해시가 문자열로 일치해도 참조 무결성을 대신하지 않는다. 참조 제거, 가짜 값 채우기, 검사 완화로 통과시키지 않는다.

재현 입력은 저장소 밖의 해당 공개 커밋 `data/derived`에 한정한다. 다음 명령은 게임이나 계정 파일을 사용하지 않는다.

```bash
DIR=/path/to/gear-solver/data/derived
python3 - "$DIR" <<'PY' | dotnet run --project src/BattleLab.Console -- --runtime-jsonl
import json, pathlib, sys
d = pathlib.Path(sys.argv[1])
v = json.loads((d / "version.json").read_text())
files = [{"file": p.name, "source": p.read_text()} for p in sorted(d.glob("*.json"))]
for name, keys in {
    "user_character.json": ["CharList"], "user_item.json": ["ItemList"],
    "user_gift.json": ["GiftList"], "synchro_info.json": ["SynchroList"],
    "user_archive.json": ["ArchiveCharacterRewardInfo", "ArchiveItemInfo",
                         "ArchiveItemRewardInfo", "ArchiveRelationRewardInfo", "ArchiveEventDungeonInfo"]
}.items():
    files.append({"file": name, "source": json.dumps({k: [] for k in keys})})
print(json.dumps({"op": "import_outerplane", "files": files,
                  "version": {"schema": v["schema"], "resource": v["resVersion"], "hash": v["hash"]}}))
PY
```

### 재현 2: 정적 키트가 호환되어도 새 장비 필드는 별개

[합성 Import 테스트](../tests/BattleLab.Outerplane.Tests/SnapshotShapeTests.cs)는 호환 정적 키트에서 JS 안전 정수 범위 밖의 10진 문자열 ID를 그대로 사용해 장착을 연결하고, 미장착 장비를 합산하지 않으며, 응답에 인스턴스 ID가 없음을 확인한다. 기존 `SingularityOptionID` 행은 완전 조립된다. 같은 입력을 `SpecialOptionID`만 쓰는 형태로 바꾸면 `missing-or-invalid-account-value`와 불완전 표시가 발생한다. 이것은 새 Steam 형식의 실측이 아니라 공개 스키마 변화를 기존 Import에 적용한 결과다.

Gear Solver는 Steam 클라이언트 1.4.23+에서 해당 필드의 변경을 기록한다. 일반 장비에서의 특이점 옵션과 Chaos 모듈의 고유 효과는 의미가 달라 파일 전체를 일괄 이름 바꾸면 안 된다. 후속 작업은 버전·장비 정의별 해석, 양쪽 필드 충돌 또는 미지원 모듈 표시, 공개 정적 키트의 참조 계약 해결부터 시작한다.

## 사용할 수 있는 절차와 실환경 확인 경계

1. **정책 확인부터:** [MAJOR9 이용약관 제12조(1) 7·9·12호](https://outerplane.helpshift.com/hc/en/4-outerplane/faq/59-major9-terms-of-service/)와 [OUTERPLANE 운영정책](https://outerplane.helpshift.com/hc/en/4-outerplane/faq/21-operation-policy/)은 미승인 프로그램, 게임 서비스에 프로그램 삽입, 무단 복제·배포를 제한한다(2026-12-10 확인). 읽기 전용이라는 설명이나 사용자 동의만으로 게시자의 허용을 대신하지 못한다. 허용이 확인되지 않으면 기존에 적법하게 받은 파일 또는 수동 입력만 사용한다. 공개 저장소의 관찰은 소스·게임 자료를 복제·배포할 권리를 뜻하지 않는다.
2. 호환 원본이 이미 있다면 스냅샷을 저장소 밖에 한 벌 복사한다. 서로 다른 시점의 파일·변경 저널·편집 프리셋과 섞지 않는다. 계정/Steam ID, 이름, 로그인, 세션·인증 정보, 결제·친구·길드·채팅, 원본 통신 로그, 보안 및 PC 정보는 제외한다. 인스턴스 ID는 로컬 조인에만 제한하고 외부 보고에는 건수와 진단 코드만 남긴다. 공개 또는 커밋할 회귀 입력은 새로 작성한 합성이어야 한다.
3. 제공자를 구분한 채 스냅샷 파일 시각과 허용된 로컬 내용 해시, 수집 형식/클라이언트 버전, 정적 리소스 버전/해시, BattleLab 콘텐츠/런타임 버전을 기록한다. 수집하지 않은 값은 미확인으로 둔다. 호환 스탯 키트 및 필요한 계정 JSON만 [시나리오 빌더](SCENARIO_BUILDER_GUIDE.md)에 가져온다. 완전/불완전, 매핑 누락, 장착 충돌을 먼저 확인한 뒤 편성하고, 공유가 필요하면 계정 JSON이 아닌 검토한 실행용 DSL만 공유한다.
4. 실환경에서 최소 확인할 것은 공식 허용 범위와 사용자 승인, 지원 Steam 클라이언트/리소스 버전, 전체 스냅샷의 동일 시점, 소수 캐릭터의 레벨·성급·융합·스킬 및 장비 슬롯/강화 표기와 조립 결과의 수동 대조다. 이번 작업은 이를 수행하지 않았다. 자동 수집, 증분 저널 병합, 게임 설치·프로세스 연결, 독립 수집기 작성은 이번 결과가 아니다.
