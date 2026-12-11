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

보고서는 스키마·GV·입력 파일별 SHA-256·선택한 커밋 표기를 남긴다. 커밋 표기는 호출자의 출처 기록이며 SHA-256은 받은 바이트를 식별한다. CLI는 오프라인 실행, stdout 출력만 지원한다. 고정 JSON 구조, GV 일치, 필수 필드, ID 중복·형식, 스킬 슬롯, 알려진 스킬/버프/특수 장비 참조를 검사한다. 오류는 stdout 없이 종료 코드 2다. 변경 보고와 기존 전체 감사 결과는 각각 원본 간 변경과 DSL 상태를 설명하므로 같은 지표가 아니다.

공개 자료에 포함되지 않은 일반 장비 주·부 옵션 그룹은 양쪽 보고서의 `unresolvedOptionGroups`에 표시한다. 일부 장비 티어의 추출 범위를 알고 있다고 가정하거나 0으로 대체하지 않는다. 미확인 링크가 다음 버전에 새로 생기면 종료 코드 2로 멈추고 원본을 검토한다. 이 도구는 [Gear Solver용 version.json·장비/옵션 묶음](OUTERPLANE_D25_LOCAL_SNAPSHOT.md)과 섞어 쓰거나 해당 묶음의 Import 호환성을 인증하지 않는다. 스키마가 바뀌면 추측으로 읽지 않고 명시적인 어댑터 검토를 선행한다.

## 보고서 검토

1. **changes**: 원본 행 추가·삭제, 표시 문구, 수치 및 성장, 초월·장비·버스트·효과, 참조 변경을 구분한다. 알려진 가용성 플래그 변경만 별도로 분류한다. 스냅샷에 행이 없다는 것이 게임에서 삭제됐다는 증거는 아니다. 스킬 타격·발동 순서처럼 의미가 있는 배열은 정렬하거나 유사도에 따라 끼워 맞추지 않는다. 분류하지 못한 경로는 수동 검토 대상이다. 공개/정량 자료의 같은 ID가 양쪽에 존재하므로 전체 변경 수를 새 플레이어블 캐릭터 수로 쓰지 않는다.
2. **sourceIdReplacements**: 같은 캐릭터의 같은 원본 슬롯에서 ID가 바뀐 경우만 후보로 표시한다. 같은 이름, 설명, 숫자가 우연히 일치한다고 동일 항목이라고 판단하지 않는다. ID 바뀜과 추가/삭제 행을 명시적으로 확인한 뒤 기존 BattleLab ID 및 Import 매핑을 보존한다.
3. **updateCandidates**: Manifest와 기존 D1 원본 ID로 연결되는 기본 스탯 범위, 또는 소유자가 하나이며 타깃·히트·레벨·효과 링크 변경 없이 양수 계수만 바뀐 스킬 수치를 검토 가능한 원본 값으로 출력한다. 연결된 버프 데이터 행이 따로 바뀐 경우 표시한다. 변형·버스트·장비 효과·성장 적용 순서나 실게임 동작 전체를 자동 변환하지 않는다. 기존 값과 수동 보정 및 관측을 대조해 필요한 변경만 반영한다.
4. **registrationCandidates**: 새로 관측된 원본 캐릭터·스킬·장비 행을 기존 항목 수정 후보와 분리한다. 새 버전에서 생긴 행이지만 이미 BattleLab에 등록됐거나 연결된 소유자가 있으면 기존 정의를 먼저 검토한다. 새 DSL·Manifest·회귀 입력을 만들거나 패치하지 않는다.
5. 사람이 확인한 부분만 별도 변경으로 반영하고 기존 콘텐츠 검증, 관련 Native 전투 회귀와 Web/Native-WASM 비교를 실행한다. 자동 갱신·자동 적용·원본 자료 커밋은 하지 않는다.

## 실제 버전 비교

위 고정 GV 1.11.702 → 1.11.801에서 정량 캐릭터 1행, 스킬 12행, 장비 1행이 추가됐고 기존 정량 스킬 계수 11개가 바뀌었다. 산타 걸프렌드 루나(원본 `2000125`)는 BattleLab에 이미 등록됐고 기존 연결을 보고한다. 코어 융합 노티아의 예로 `5651` Lv2 `1270 → 1170`과 `5671` Lv5 `1985 → 1879`를 감지하지만, [이미 반영한 DSL 정의와 관측](../content/packs/outerplane/observations/core-fusion-notia.md)을 다시 변경하지 않는다. 버프와 전용장비 규칙은 별도 근거가 필요하다. 이 비교는 실제 공개 파일의 데이터 대조이며 인게임 실행 결과의 관측은 아니다.

중간 공개 커밋 [c2802c2](https://github.com/Sevih/outerpedia/tree/c2802c2d5f362a7d79fcaff0219af4ca449edab4/data/generated)는 damage/solver 쪽이 GV 1.11.801이지만 최상위 `game-version.json`은 GV 1.11.702여서 검사에서 거절됐다. 일관된 고정 커밋을 받아야 한다.
