# D07 — 계정 스냅샷과 전투 데이터의 오프라인 연결

관련: [#365](https://github.com/0xc0deab1e/BattleLab/issues/365), [#382](https://github.com/0xc0deab1e/BattleLab/issues/382), [#373](https://github.com/0xc0deab1e/BattleLab/issues/373), [#437](https://github.com/0xc0deab1e/BattleLab/pull/437). 2026-12-15, BattleLab `a7b46e1` 기준. [D25 결과](OUTERPLANE_D25_LOCAL_SNAPSHOT.md)는 해당 당시 스냅샷의 역사적 결과다.

## 계정: 기존 로컬 입력을 우선

| 경로 | 이용 가능한 정보 | BattleLab에서의 판단 |
| --- | --- | --- |
| 허용된 동일 시점 로컬 계정 스냅샷 | 캐릭터 정의·성장·스킬, 장비 인스턴스와 장착, 별도 기아스·도감·싱크로 파일 | [현행 Import](OUTERPLANE_IMPORT.md) 재사용. 공급자가 내보내는 목록에 `SynchroList`가 확인되지 않으면 유효 싱크로 레벨은 별개 입력이다. |
| Gear Solver의 [로스터 내보내기](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/apps/renderer/src/lib/heroTracker.ts) | `outerpedia:hero-tracker` v1, 캐릭터 ID별 레벨·스킬·애정도·초월·전용장비·융합. 범위로 제한한 플래너용 수치이며 전용장비 0은 미보유도 뜻한다. | 성장 참고에 한정. 장착, 계정 공통 보정, 원래 경험치·인스턴스, 최종 스탯이 없어 조립 카드나 전체 계정으로 변환하지 않는다. 참조 값을 편성의 수동 실험 조건으로 사용할 수 있다. |
| [Outerpedia → Gear Solver 공개 정적 동기화](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/README.md) | Outerpedia datagen 파생 테이블, Gear Solver 고정 묶음과 해시 식별자 | 개인 스냅샷·전투 이력이 아님. 스키마 2가 같아도 버전과 참조를 모두 확인한다. 새 정적 테이블 릴리스와 계정 스냅샷 갱신은 별개다. |
| BattleLab 조립 카드/상대 편성 | 정의 ID, 스탯과 지원되는 성장·효과; 외부 계정 키 없음 | 공유/편성용. 카드로 인벤토리나 조립 전 수치를 역복원할 수 없다. |

[Gear Solver v2.5.1 고정 소스](https://github.com/Sevih/gear-solver/tree/abbd3d93ac816b162ebfa28b929e51757c11aa44), [데이터 필드 명세](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/wiki/Data-Schema.md) 기준이다. 클라이언트 1.4.23부터 일반 장비 특이점 옵션이 `SpecialOptionID`로 들어온다. 정적 정의가 여섯 일반 장비 슬롯을 확인해 준 경우에만 기존 `SingularityOptionID`와 같은 경로로 읽는다. 두 값이 다르거나 어느 한쪽이 유효하지 않으면 충돌 및 부분 조립으로 표시한다. 혼돈 모듈의 같은 필드는 다른 의미이며 미지원이다. 없는 옵션의 0 대체도 하지 않는다.

호환 묶음은 저장소 밖에서 공식적으로 허용된 기존 자료만 사용한다. 갱신할 때 정적 리소스 버전과 해시 및 스냅샷 시점을 각각 기록하고, **같은 시점의 전체 파일**로 다시 조립한다. Gear Solver의 장착 변경 저널은 해당 앱의 인벤토리 동기화 기록이지 계정 전부나 전투 사건이 아니다. BattleLab은 저널을 해석하거나 서로 다른 시점 파일을 합치지 않는다. 기존 정제 호환 파일은 재사용 비용이 낮고, 자체 수집기는 버전별 계정·스탯 검산, 정책 확인 및 배포 유지비가 추가되므로 지금 만들지 않는다.

## 전투: 계정 파일과 분리

| 요구 데이터 | 확인된 입력과 미확인 범위 |
| --- | --- |
| 시작 편성·레벨·장비·공개 상대 정보 | 사용자 입력 및 [정제 상대 편성](OUTERPLANE_GAME_INPUT_EVIDENCE.md#정제된-상대-편성을-builder로-불러오기)은 가능. 공개 코드가 부여한 전투 시작 분류는 양측 조인·정확한 초기 HP/AP/게이지·상태의 증거가 아니다. |
| 시간순 스킬·사건, HP·게이지·자원·상태 변화 | BattleLab 생성 기보는 모델의 실행이지 게임 로그가 아니다. 공개 로스터·인벤토리 내보내기나 정적 테이블에서 실제 사건 열을 확인하지 못했다. 전환 규칙 추측이나 게임 사건 Import를 추가하지 않는다. |
| 전투 이력·종료·정산 | 공개 조사에서 순서·상태를 재구성할 수 있는 정제 형식은 확인하지 못했다. 이력 요약·보상 또는 장착 변경을 기보로 복원하지 않는다. |

향후 별도 어댑터를 검토할 최소 조건은 정책상 허용된 비식별 자료와 안정적인 버전·모드, 양쪽 슬롯, 수치 단위, 사건 순서 및 스냅샷/델타 구분이다. 없으면 기존 DSL로 시작 조건을 명시하고 모델만 실행한다. 실제 게임 실행과 사용자 관측은 이번 범위가 아니다.

## 정책과 보존

확인일 2026-12-15. [MAJOR9 약관 제12조(1) 7·9·12호](https://outerplane.helpshift.com/hc/en/4-outerplane/faq/59-major9-terms-of-service/)와 [운영정책 3.2·7.1.4](https://outerplane.helpshift.com/hc/en/4-outerplane/faq/21-operation-policy/)는 미승인 프로그램, 게임에 프로그램 삽입 및 무단 정보 재배포를 제한한다. 읽기 전용이나 공개 소스만으로 허용되지는 않는다. 참고 소스·데이터는 이식하거나 재배포하지 않았다. 게임·서버·원본 캡처·실계정은 열지 않았으며, 인증·세션·개인정보 없이 단독 합성 회귀만 추가했다.

## 재현

아래는 공개 정적 버전과 **합성 계정**을 사용하는 기존 Native Import 검증이다. Gear Solver 고정 커밋 `abbd3d9`의 `data/derived`를 저장소 외부에서 제공한다. 스키마 2, GV `1.11.802`, 해시 식별자 `9e04e03d6be5`를 확인하며, 산타 걸프렌드 루나 Lv1과 예시 무기 정의 754를 조립한다. 기대 결과는 공격력 **120**, 속도 **122**, 계산 가능, 같은 레거시 입력과 동일하다. 장비 전투 패시브 및 실제 게임 수치 검증까지 뜻하지 않는다. 기본 응답에는 합성 인스턴스 ID가 없다.

```bash
dotnet build src/BattleLab.Console
dotnet test tests/BattleLab.Outerplane.Tests --filter 'FullyQualifiedName~SnapshotShapeTests|FullyQualifiedName~ImportTests'
DIR=/path/to/gear-solver/data/derived
python3 - "$DIR" <<'PY' | dotnet src/BattleLab.Console/bin/Debug/net11.0/BattleLab.Console.dll --runtime-jsonl
import json, pathlib, sys
d = pathlib.Path(sys.argv[1])
v = json.loads((d / "version.json").read_text())
assert (v["schema"], v["resVersion"], v["hash"]) == (2, "1.11.802", "9e04e03d6be5")
files = [{"file": p.name, "source": p.read_text()} for p in sorted(d.glob("*.json"))]
def append(name, body):
    files.append({"file": name + ".json", "source": json.dumps(body)})
append("user_character", {"CharList": [{
    "CharID": 2000125, "CharUID": "9007199254740993", "FusionCharID": 0, "FusionLevel": 0,
    "Exp": 0, "TransStar": 3, "LevelMaxStep": 0, "First": 1, "Second": 1, "Ultimate": 1}]})
append("user_gift", {"GiftList": []})
append("synchro_info", {"SynchroList": []})
append("user_archive", {k: [] for k in ["ArchiveCharacterRewardInfo", "ArchiveItemInfo",
    "ArchiveItemRewardInfo", "ArchiveRelationRewardInfo", "ArchiveEventDungeonInfo"]})
for field in ["SingularityOptionID", "SpecialOptionID"]:
    rows = {"ItemList": [{"ItemUID": "9007199254740995", "CharUID": "9007199254740993",
        "ItemID": 754, "Exp": 0, "BreakLimitLevel": 0, "SingularityStep": 0, "SingularityLevel": 0,
        "OptionList": [1], "SubOptionList": [], field: 0}]}
    print(json.dumps({"op": "import_outerplane", "files": files + [
        {"file": "user_item.json", "source": json.dumps(rows)}],
        "version": {"schema": v["schema"], "resource": v["resVersion"], "hash": v["hash"]}}))
PY
```
