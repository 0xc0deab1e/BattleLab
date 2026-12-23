# D35: OUTERPLANE 공통 데이터 갱신 후보

이 절차는 **공개 정적 자료만** 비교한다. 계정 스냅샷, 인벤토리, 게임 프로세스, BattleLab Import 입력을 사용하지 않는다. [Outerpedia 공개 생성물](https://github.com/Sevih/outerpedia/tree/f22523849a0265ed747401053f75a92e983b9aa3/data/generated)과 [코드 라이선스](https://github.com/Sevih/outerpedia/blob/f22523849a0265ed747401053f75a92e983b9aa3/LICENSE)는 별개 범위다. 코드 라이선스가 게임 데이터·이미지·스킬 설명의 재배포까지 허용한다고 가정하지 않는다. 적법하게 확보한 자료를 Git 밖에 보관한다. 예제와 테스트의 내용은 합성이다. 정책 경계는 [D25](OUTERPLANE_D25_LOCAL_SNAPSHOT.md#사용할-수-있는-절차와-실환경-확인-경계)를 참고한다.

## 입력과 명령

각 버전의 동일한 커밋에서 아래 7개 파일을 같은 상대 경로로 받는다. 승인된 로컬 파일을 직접 사용해도 된다. `main` URL을 섞지 않는다.

- `data/generated/{game-version,characters,skills}.json`
- `data/generated/damage/{characters,buffs,equipment,growth}.json`

```bash
base=907a22819d1e7e78942e856a1564f94d0be93db7  # GV 1.11.702
next=f22523849a0265ed747401053f75a92e983b9aa3  # GV 1.11.801
external=$(mktemp -d)
for rev in "$base" "$next"; do
  mkdir -p "$external/$rev/damage"
  for file in game-version.json characters.json skills.json \
      damage/characters.json damage/buffs.json damage/equipment.json damage/growth.json; do
    curl --fail --silent --show-error --location \
      "https://raw.githubusercontent.com/Sevih/outerpedia/$rev/data/generated/$file" \
      --output "$external/$rev/$file" || exit 1
  done
done
python3 scripts/compare-outerplane-snapshots.py "$external/$base" "$external/$next" \
  --before-ref "$base" --after-ref "$next" > "$external/review.json"
# 기존 검증기와 새 비교 도구 자체 회귀
python3 -m unittest discover -s scripts -p 'test_*.py'
python3 scripts/build-outerplane-blocker-registry.py --check
python3 scripts/verify-outerplane-content.py --witnesses-only
python3 scripts/verify-outerplane-content.py --source "$external/$next"
```

보고서는 스키마·GV·입력 파일별 SHA-256·선택한 커밋 표기를 남긴다. 커밋 표기는 호출자의 출처 기록이며 SHA-256은 받은 바이트를 식별한다. CLI는 오프라인 실행과 stdout JSON 출력을 지원하며, 기본 실행은 읽기 전용이다. 고정 JSON 구조, GV 일치, 필수 필드, ID 중복·형식, 스킬 슬롯, 알려진 스킬/버프/특수 장비 참조를 검사한다. 오류는 stdout 없이 종료 코드 2다. 변경 보고와 기존 전체 감사 결과는 각각 원본 간 변경과 DSL 상태를 설명하므로 같은 지표가 아니다.

공개 자료에 포함되지 않은 일반 장비 주·부 옵션 그룹은 양쪽 보고서의 `unresolvedOptionGroups`에 표시한다. 일부 장비 티어의 추출 범위를 알고 있다고 가정하거나 0으로 대체하지 않는다. 미확인 링크가 다음 버전에 새로 생기면 종료 코드 2로 멈추고 원본을 검토한다. 이 도구는 [Gear Solver용 version.json·장비/옵션 묶음](OUTERPLANE_D25_LOCAL_SNAPSHOT.md)과 섞어 쓰거나 해당 묶음의 Import 호환성을 인증하지 않는다. 스키마가 바뀌면 추측으로 읽지 않고 명시적인 어댑터 검토를 선행한다.

## 보고서 검토

1. **changes**: 원본 행 추가·삭제, 표시 문구, 수치 및 성장, 초월·장비·버스트·효과, 참조 변경을 구분한다. 알려진 가용성 플래그 변경만 별도로 분류한다. 스냅샷에 행이 없다는 것이 게임에서 삭제됐다는 증거는 아니다. 스킬 타격·발동 순서처럼 의미가 있는 배열은 정렬하거나 유사도에 따라 끼워 맞추지 않는다. 분류하지 못한 경로는 수동 검토 대상이다. 공개/정량 자료의 같은 ID가 양쪽에 존재하므로 전체 변경 수를 새 플레이어블 캐릭터 수로 쓰지 않는다.
2. **sourceIdReplacements**: 같은 캐릭터의 같은 원본 슬롯에서 ID가 바뀐 경우만 후보로 표시한다. 같은 이름, 설명, 숫자가 우연히 일치한다고 동일 항목이라고 판단하지 않는다. ID 바뀜과 추가/삭제 행을 명시적으로 확인한 뒤 기존 BattleLab ID 및 Import 매핑을 보존한다.
3. **updateCandidates**: Manifest와 기존 D1 원본 ID로 연결되는 기본 스탯 범위, 또는 소유자가 하나이며 타깃·히트·레벨·효과 링크 변경 없이 양수 계수만 바뀐 스킬 수치를 검토 가능한 원본 값으로 출력한다. 연결된 버프 데이터 행이 따로 바뀐 경우 표시한다. 변형·버스트·장비 효과·성장 적용 순서나 실게임 동작 전체를 자동 변환하지 않는다. 기존 값과 수동 보정 및 관측을 대조해 필요한 변경만 반영한다.
4. **registrationCandidates**: 새로 관측된 원본 캐릭터·스킬·장비 행을 기존 항목 수정 후보와 분리한다. 새 버전에서 생긴 행이지만 이미 BattleLab에 등록됐거나 연결된 소유자가 있으면 기존 정의를 먼저 검토한다. 새 DSL·Manifest·회귀 입력을 만들거나 패치하지 않는다.
5. 아래 검토된 수치 연결에만 명시적으로 적용할 수 있다. 그 외 변경은 수동 검토 후 별도 반영한다. 게임 패치 감시, 실제 계정 갱신, 원본 자료 커밋은 하지 않는다.

## 검토된 수치의 선택 적용 (D06)

```bash
python3 scripts/compare-outerplane-snapshots.py "$external/$base" "$external/$next" \
  --before-ref "$base" --after-ref "$next" --plan > "$external/plan.json"
# refresh.patch, refresh.outcomes, changes[].refreshDisposition 검토 후:
python3 scripts/compare-outerplane-snapshots.py "$external/$base" "$external/$next" \
  --before-ref "$base" --after-ref "$next" --apply > "$external/applied.json"
git diff --check
git diff -- content/packs/outerplane/
```

[검토 매핑](../scripts/outerplane-static-bindings.json)의 첫 범위는 **산타 걸프렌드 루나 S2**의 직접 피해 계수, 일반 쿨타임, WG 감소 및 **코어 융합 엡실론**의 고정 속도다. 같은 DSL 숫자를 공유하는 스킬 레벨이나 고정 범위 양끝은 모두 같은 값으로 움직여야 한다. 숫자가 우연히 일치한다는 이유로 다른 스킬·참가자·효과를 매핑하지 않는다. AP·CP, 시작 쿨타임, 애니메이션 변경, 새 장비·성장 효과, 장비 옵션 그룹, 변환식이 필요한 수치는 현재 자동 적용하지 않는다. 레벨·계수·쿨타임·WG가 바뀌어도 현재 계약에서 알 수 없는 실제 적용 시점을 입증하지 않는다.

원본 슬롯/소유자와 전체 수치 외 구조(연결된 효과 행 포함), 현재 등록 ID·DSL 파일 해시 및 수정할 숫자의 기존 값을 확인한다. 이 중 하나라도 다르거나 목표 구문이 여러 곳에 나타나면 해당 연결의 모든 변경을 수동 검토로 돌린다. 알려진 스키마가 바뀌거나 새 미결 참조가 생기면 전체 입력을 거절한다. `refresh.patch`는 실제 수정 가능한 구문만 표시하며 `--apply`는 단일 Git 패치를 작업 트리에 적용한다. 매핑과 콘텐츠를 스테이징·커밋하거나 원격에 반영하지 않는다. 적용 또는 로컬 편집 이후 같은 파일을 갱신할 때는 다음 패치 전에 새 DSL과 원본의 대응을 다시 검토하고 새 해시 및 앵커를 명시적으로 기록한다. 보고서의 새 해시는 검토 참고값이지 자동 승인 값이 아니다.

`refresh.verification`은 바뀐 DSL 경로에 대한 [기존 영향 분류기](../tools/ci/impact.py)의 검사 묶음이며, 도구가 실제 검사를 실행한 결과가 아니다. 위 Python 비교기 테스트와 관련 콘텐츠 감사·전투 회귀를 먼저 실행하고, 변경 후 필요한 호스트 동치성은 기존 CI 절차로 확인한다. 데이터에 새 참조가 추가되어도 Outerpedia 묶음을 [Gear Solver Import](OUTERPLANE_D25_LOCAL_SNAPSHOT.md)로 대체할 수 없으며, 실행 중인 분석이나 개인 스냅샷도 바꾸지 않는다.

## 실제 버전 비교

위 고정 GV 1.11.702 → 1.11.801에서 정량 캐릭터 1행, 스킬 12행, 장비 1행이 추가됐고 기존 정량 스킬 계수 11개가 바뀌었다. 산타 걸프렌드 루나(원본 `2000125`)는 BattleLab에 이미 등록됐고 기존 연결을 보고한다. 코어 융합 노티아의 예로 `5651` Lv2 `1270 → 1170`과 `5671` Lv5 `1985 → 1879`를 감지하지만, [이미 반영한 DSL 정의와 관측](../content/packs/outerplane/observations/core-fusion-notia.md)을 다시 변경하지 않는다. 버프와 전용장비 규칙은 별도 근거가 필요하다. 이 비교는 실제 공개 파일의 데이터 대조이며 인게임 실행 결과의 관측은 아니다.

중간 공개 커밋 [c2802c2](https://github.com/Sevih/outerpedia/tree/c2802c2d5f362a7d79fcaff0219af4ca449edab4/data/generated)는 damage/solver 쪽이 GV 1.11.801이지만 최상위 `game-version.json`은 GV 1.11.702여서 검사에서 거절됐다. 일관된 고정 커밋을 받아야 한다.

D06에서 위 두 버전과 [GV 1.11.802 공개 커밋](https://github.com/Sevih/outerpedia/tree/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated)을 같은 CLI로 확인했다. 1.11.702 → 1.11.801의 202개 필드/행 변경 중 11개는 계수 변경이며, 1.11.801 → 1.11.802의 85개는 새 행이다. 두 실제 비교에서 검토 매핑에 해당하는 변경은 없었다. 최신 확인한 [생성물 커밋](https://github.com/Sevih/outerpedia/tree/12ff9ee19b96d693d4d159ff3ddec22dbebe644f/data/generated)의 7개 입력도 GV 1.11.802이며, 이 범위의 구조 비교에서 고정 802 입력과의 차이는 없었다. 실제 변경이 없었던 안전 적용, 레벨 충돌, 수동 수정 보존 경계는 합성 입력으로 별도 검증한다.

## 구조 기반 검토 매핑 후보 (D18)

캐릭터마다 긴 문자열 앵커를 복사하는 대신, 이전 원본과 그 버전의 DSL 체크아웃에서 검토용 바인딩을 생성할 수 있다. 같은 입력을 양쪽에 넣어 기준본 전체 후보를 열거나, 두 버전을 비교하면서 이전 버전의 후보를 확인한다.

    python3 scripts/compare-outerplane-snapshots.py "$external/$base" "$external/$base" \
      --before-ref "$base" --after-ref "$base" --suggest-bindings > "$external/bindings-review.json"

1. 출력의 `bindingProposals`는 **승인되지 않은 제안**이다. 원본 ID와 단일 소유자, 등록된 유닛, 일치하는 슬롯·레벨·기존 값을 기준으로 찾는다. 표시 이름으로 연결하지 않는다. 줄 번호는 검토용이다.
2. 발동 조건, 원본·DSL 단위, 공유 레벨, 수동 예외를 대조해 승인한 항목만 `scripts/outerplane-static-bindings.json`에 옮기고, 검토한 버전과 근거를 `basis`에 기록한다. 기존 행은 중복 제안하지 않는다. 같은 유닛의 여러 원본 행을 한 번에 검토할 수 있다.
3. 위와 동일한 `--plan` → `--apply` 절차를 따른다. 출력의 후보를 그대로 적용하는 옵션은 없다. 실제 수정은 승인된 원본 문맥과 정확한 파일 SHA-256 및 숫자 토큰이 일치할 때만 이루어진다. 생성된 스킬 바인딩은 정량 원본뿐 아니라 공개 스킬의 비표시 속성 및 정량 원본과 공개 원본 간 중복 수치 일치도 확인한다. 같은 파일의 변경은 하나의 preimage에서 합치고 중첩 수정은 거절한다.

| 유형 | 자동화 범위 |
| --- | --- |
| 정량 피해 계수 | 단일 직접 `integer_damage`와 레벨 승계. 조건부·복수 경로, 별도 타격 및 변형은 수동 검토. |
| 일반 쿨타임 / WG | 해당 슬롯의 직접 일반 쿨타임 및 기존 `source-wg` 접촉 효과만. 시작 쿨타임, 복합 WG, 장비·상태·각종 이벤트의 별도 수급은 수동 검토. |
| 스탯 | 원본 범위의 양끝이 같은 고정 속도와 직접 DSL 값이 일치할 때만 제안. 성장 합성·반올림 및 다른 스탯을 추측하지 않는다. |
| AP / CP | 같은 세 단계의 버스트 AP 비용만 제안한다. AP·CP 지급, 요구량, 자원 단위 및 지급 시점은 추론하지 않는다. |
| 확률, 지속시간, 장비·강화·초월 | 원본 변경은 기존 보고서에 나타나지만 타깃·발동 단위·효과·성장 분기 매핑이 필요하므로 수동 검토. |
| 구조와 의미 변경 | 참조 및 소유 관계 불일치, 변형 또는 미승인 행, 새 효과와 수동 override는 자동 적용하지 않는다. |

GV1.11.802의 [고정 생성물](https://github.com/Sevih/outerpedia/tree/a7143c1f85c3c0032a07f34e13ef245a4f821bd9/data/generated)과 D18 기준 DSL(`b55d648`)에서 새 검토 후보는 **132명에 걸친 원본 행 323개, 숫자 토큰 1,497개**였다. 토큰별로 피해 301, 일반 쿨타임 432, WG 351, 버스트 AP 비용 396, 고정 속도 17이다. 이는 자동 반영 범위가 아니라 검토 후보이며, 에어 S1/2의 11개 토큰만 기존 승인 목록에 추가했다. GV702→801에서 검출된 실제 계수 변경 11개는 코어 융합 노티아 분기에 해당하며 이미 수동 반영됐고, GV801→802의 새 행은 기존 수치 수정이 아니므로 두 쌍에서 실제 자동 적용은 없었다. 합성 테스트는 여러 원본 행을 같은 DSL에 적용하고 수동 수치·문자 주석·버스트 해금 값이 보존되는지 확인한다.

## GV 1.11.802 → 1.11.903 스키마 확장 검토 (#615, 2026-12-23)

GV902/903의 고정 생성물은 `damage/characters.json`의 `forms`, `damage/buffs.json`의 `groups`·`tooltipGroups`, `damage/growth.json`의 `personalGift`를 추가한다. D35는 기본/확장 프로필의 정확한 필드 집합을 검사하고 반쪽만 확장된 입력, 알 수 없는 키, 혼합 GV를 거절한다. 각 파일의 SHA-256과 원본 리비전 기록은 유지한다.

- `forms`의 ID·기본 캐릭터 참조·스킬 슬롯을 검증하지만 별도 원본 테이블로 둔다. 플레이어블 ID나 기존 슬롯에 병합하지 않는다. 변형 전용 스킬과 기존 캐릭터 간 공유 스킬을 구분하고 변형 전용 스킬은 플레이어블 `registrationCandidates`에서 제외한다. 변형을 함께 소유한 스킬의 수치 연결은 수동 검토로 둔다.
- `groups`는 순서 있는 버프 참조, 선택 비율 벡터 및 `all` 플래그를 검증한다. 확장 프로필의 `BT_GROUP` 참조는 해당 그룹의 존재를 확인한다. 승인 바인딩이 참조하는 그룹/하위 버프 문맥도 검사하므로 새로 추출되었거나 변경된 관련 그룹은 기존 수치 패치를 막는다. 선택 비율의 정규화 방식이나 게임 적용 순서를 추론하지 않는다.
- `tooltipGroups`는 숫자 툴팁 ID 목록이며 실행 버프 ID로 해석하지 않는다. `personalGift`는 노드 ID, 같은 그룹 내 선행 노드, 레벨·값·버프 참조를 검사한다. `dailyGiftBuffId`도 버프 참조를 검사하지만 계정 성장 또는 입장 효과로 자동 연결하지 않는다.
- `sourceProfile`, `extensionRows`, `reviewScope`, `formOwnerIds`는 원본 확장 범위와 검토 대상을 구분한다. 신규 자료는 모두 수동 검토 대상이며 자동 플레이어블 등록/수치 반영을 하지 않는다. 레벨 배열 내 표시 문구만 바뀌거나 버프의 `noIcon`/툴팁 ID만 바뀐 경우에는 나머지 데이터가 그대로일 때만 표시 변경으로 분류한다. 툴팁 변수나 발동 조건의 변화는 여전히 의미 검토 대상이다.

### 고정 입력 재현

위 다운로드 절차의 `base`·`next`를 아래 원본 커밋으로 바꾸고 7개 파일을 각각 받아 비교한다. 추가로 같은 절차에서 `next`를 GV902로 바꾸거나, 이전/다음 경로에 동일한 802 또는 903을 넣어 재현할 수 있다.

- [GV802: ad64f76f62e5d28b7d4255e523d896e9c151658c](https://github.com/Sevih/outerpedia/tree/ad64f76f62e5d28b7d4255e523d896e9c151658c/data/generated)
- [GV902: 5b248d85fb1e21e4e6a42139d40daba771308289](https://github.com/Sevih/outerpedia/tree/5b248d85fb1e21e4e6a42139d40daba771308289/data/generated)
- [GV903: d452d70179fb55dbaaddfde650fa76ea4ffc15ce](https://github.com/Sevih/outerpedia/tree/d452d70179fb55dbaaddfde650fa76ea4ffc15ce/data/generated)

```bash
base=ad64f76f62e5d28b7d4255e523d896e9c151658c
next=d452d70179fb55dbaaddfde650fa76ea4ffc15ce
python3 scripts/compare-outerplane-snapshots.py "$external/$base" "$external/$next" \
  --before-ref "$base" --after-ref "$next" --plan > "$external/802-903-plan.json"
python3 - "$external/802-903-plan.json" <<'PY'
import json, sys
from collections import Counter
r = json.load(open(sys.argv[1], encoding="utf-8"))
print(r["counts"])
print(sorted(Counter((row["table"], row["change"]) for row in r["changes"]).items()))
print(r["refresh"]["files"], r["refresh"]["manualReviewCount"])
PY
```

아래 집계는 실제 위 7파일의 구조 비교 결과이며 게임의 실제 실행 변경 수가 아니다. 원본과 전체 JSON 보고서는 Git 밖에 보존한다. 위 `--plan` 결과에는 각 변경의 ID·경로·분류와 입력 SHA-256가 포함된다. 기준 코드 `5c0131e`의 등록/바인딩에서 생성한 802→903 계획 JSON의 SHA-256은 `a47c8b6158a2017e5e3738e1374fffec7c85112bf17131247588cb69e8d43f54`이다.

| 원본 테이블 | 802 → 903 |
| --- | --- |
| 공개 캐릭터 / 정량 플레이어블 캐릭터 | 각 132행 유지. 공개 행과 기본 스탯·진화·슬롯 동일. 정량 20행에 `dailyGiftBuffId`만 추가. |
| 변형 캐릭터 | 2행 새로 노출 (`2000120` → 기본 `2000119` 데미우르고스 루나, `2000130` → 기본 `2000129` 데미우르고스 세이란). 별도 플레이어블 추가로 세지 않는다. |
| 정량 스킬 | 1,641 → 1,665행. 기존 1,641행 동일, 24개 신규 행은 모두 위 변형 전용 슬롯에만 연결. |
| 공개 스킬 | 1,687행 유지, 16행 변화(표시 필드/배열 47개와 수동 의미 검토 경로 4개). |
| 장비 | 3,157개 조각, 525개 옵션 그룹, 305개 특수 그룹 및 기타 장비 테이블 값 동일. |
| 버프 | 신규 911행, 제거 4행, 기존 변경 119행(표시 메타데이터만 74, 값·조건·분류 등 검토 45). 소스에서 행이 제거됐음을 게임 효과 삭제와 동일시하지 않는다. |
| 버프 그룹 / 툴팁 그룹 / 개인 선물 성장 | 150 / 82 / 15행 새로 노출. 기존 성장 테이블 값 동일. |

전체는 **1,378개 경로/행 변화**: 추가 1,184, 제거 4, 표시 121, 확장 필드 20, 효과 45, 수동 분류 4다. 새 플레이어블 등록·단일 수치 갱신·슬롯 ID 교체 후보는 각각 0건이다. `--plan`은 수동 검토 1,257개 경로/행을 유지하며 패치 파일·수정 구문은 모두 0건이다. 이 수치는 작업 Issue 또는 캐릭터 수가 아니다. 기존 미결 일반 장비 그룹 3건(`mainOptionGroups/1504`, `subOptionGroups/12004`, `subOptionGroups/12010`)은 그대로, 신규 미결 그룹과 미결 버프는 없었다.

### 등록 콘텐츠와 실제 의미의 분리

- 기존 데미우르고스 람다 `12402/12403/12408` 및 산타 루나 `12501/12508/12519–12521`가 참조하는 기존 버프 11행에 `CASTER_STACK_OVER`의 `conditionValue2` 5 또는 10이 채워졌다. 현재 [람다](../content/packs/outerplane/units/demiurge-lambda.battle)와 [산타 루나](../content/packs/outerplane/units/santa-sweetheart-luna.battle) 정의에 이미 5/10 스택 조건이 있으므로 새 게임 효과 또는 전투 밸런스 변경이라고 결론 내리지 않는다. 산타 전용 장비 버프 `BID_CEQUIP_2000125`는 `isEquip`/`isEquipBuff` 메타데이터 추가이며 기존 장비 수치 행은 그대로다.
- 시그마의 공개 강화 스킬 `5219/5220/5221`에서 변수 `2000052_u_1_2.t`가 1→2, `5221` 효과에는 툴팁 ID가 추가됐다. 대응 정량 스킬과 버프 `2000052_u_1_2`는 변경되지 않았다. 표시 변수와 실제 지속시간을 같다고 가정하지 않고 수동 검토로 남긴다.
- 기존 `chaos_lift_dmg_reduce_1` 3000→2000, `chaos_random_action_gauge` 300→100, `very_hard_ep1_dmg_down1` 3000→1500 등 PvE 관련 원본 값 변화는 실제 추출 데이터의 수치 변경이다. 다만 어떤 모드·단계에서 발동하며 어떤 단위/조합으로 적용되는지는 이 비교만으로 확정할 수 없다. 미등록 효과와 원본 조건의 별도 확인 대상이며 일반 피해식이나 기존 콘텐츠를 자동 수정하지 않는다.
- 공개 이름·문구 변경과 `noIcon` 등은 표시 변경이며 번역이 바뀌었다고 게임 동작이 확인된 것은 아니다. 911개 신규 버프, 변형·그룹·개인 선물 자료 역시 이전 버전에서 추출되지 않았을 수 있다. 신규 기능 개발은 실제 사용자 목표와 독립 명세가 있을 때 별도 판정한다.

### 검증 결과

GV802→902와 802→903의 분류·집계가 일치하고 902→903은 GV 및 파일 해시 차이 외 구조 변경이 없다. 802→802와 903→903 동일 입력 비교의 변경/후보/계획은 모두 0건이다. 802와 903을 기존 콘텐츠 감사기(`verify-outerplane-content.py --source ... --rows ...`)에 입력한 CSV는 바이트 단위로 동일했다. 기존 4개 불일치(코어 융합 스노우·세이란 쿨타임과 PvE 시험 유닛 2개의 공개 ID 미대응)는 새 스키마 회귀가 아니며 별도로 유지한다. `--strict-structure`는 기존 PvE 시험 유닛의 공개 ID 불일치 때문에 통과했다고 보지 않는다.

합성 회귀는 기본·확장 프로필 및 공개 표시/의미 변경 분류, 잘못된 버전·확장 키·변형 및 그룹/선물 참조·중복·형식의 거절, 공유 변형 스킬과 새 그룹 문맥의 승인 바인딩 패치 거절 및 수동 DSL 보존을 확인한다. 공개 정량 데이터와 별개 공급원인 Gear Solver derived 패키지는 이 범위에서 GV802이므로 두 공급원의 묶음을 합성하거나 Import 기준 버전을 올리지 않았다. 실제 게임 관측, 콘텐츠 변경 및 새 성장 시스템은 이 PR의 범위가 아니다.
