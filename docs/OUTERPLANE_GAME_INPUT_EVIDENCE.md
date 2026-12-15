# OUTERPLANE 전투 입력: 공개 근거와 수동 재현

관련: [#382](https://github.com/0xc0deab1e/BattleLab/issues/382), [#417](https://github.com/0xc0deab1e/BattleLab/issues/417), [#418](https://github.com/0xc0deab1e/BattleLab/issues/418). 조사 기준: 2026-12-15, BattleLab `21466ff`, Gear Solver `abbd3d93ac816b162ebfa28b929e51757c11aa44` 및 그 정적 묶음의 GV 1.11.802. 대상은 기존 공개 자료와 새 합성 입력으로 제한했다. 게임 서버 요청, 프로세스 접근 및 개인 캡처 사용은 하지 않았다.

## PvP: 원본 응답을 직접 불러오지 않는 이유

[Gear Solver의 데이터 계약](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/wiki/Data-Schema.md)은 내 계정의 장비 및 캐릭터 기록에 관한 계약이다. [수집기의 형태 판별 주석과 코드](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/tools/capture-steam/src/Plugin.cs#L640-L656)에는 전투 시작 응답을 구분하기 위한 키가 있지만 상대 로스터 전체를 파싱하는 공개 계약이 아니다. 이 확인은 코드 근거이지 실제 응답 검증이 아니다.

| 응답 경계 | 공개 근거 | 미확인 |
| --- | --- | --- |
| `/pvp/info` 로비 | 조사한 공개 구현에 해당 경로 전용 파서·정제 Fixture를 찾지 못함 | 후보 목록, 덱/배치, 표시 전투력의 위치·단위·개인/팀 구분 |
| `/pvp/start` 전투 시작 | 수집기 주석에 `CWebRES_PVPStart`와 `GiftList`, `TicketData`, `CharList`, `ItemList`의 공존이 명시됨. 자신의 `user_gift`로 분류하지 않음 | 배치, UID 결합 키, 목록이 어느 편의 것인지 및 완전성, 레벨·초월·융합, 스킬·장비 세부값, 신뢰도·애정도·도감 범위, 전투력 |
| `/pvp/finish` 정산 | 조사한 공개 구현에 전용 파서·정제 Fixture를 찾지 못함 | 종료 결과, 점수 갱신, 스냅샷과 델타 경계 |
| `/pvp/logInfo` 이력 | 조사한 공개 구현에 전용 파서·정제 Fixture를 찾지 못함 | 이력에 상대 스탯이 남는지, 재생 상태와 요약의 차이 |

같은 키가 보인다고 상대 응답을 자기 계정의 `user_character.json`·`user_item.json`으로 저장하거나 이름만 바꿔 넣지 않는다. 엔드포인트 이름도 응답 형태의 증거가 아니다. 원본 재배포 권한은 확인하지 못했으므로 코드를 이식하거나 스냅샷을 게시하지 않았다. 허용된 정제 카드 파일이 없으면 [Builder](SCENARIO_BUILDER_GUIDE.md)에서 관측한 정의·배치·수치를 수동 입력한다. 이미 독립적으로 검증한 조립 최종 스탯은 기존 [조립 입력 경계](OUTERPLANE_IMPORT.md)의 `stat_source assembled`를 사용하며, 화면 값에 장비·계정 보정을 다시 더하지 않는다. 미확인 수치와 사용자가 선택한 실험 입력은 별도로 기록한다. 최대 스킬 강화·애정도 시나리오는 명시적 가정일 뿐 관측값이나 최악 조건으로 간주하지 않는다.

추후 상대 Import를 열기 위한 최소 자료는 **동일한 버전·모드**의 합법적이고 재사용 허가된 정제 스냅샷이다. 각 경계별로 편/자리, 캐릭터 정의 및 가명 결합 키, 수치 단위, 실제/기본/미확인 구분과 화면 대조를 남긴다. 표시 전투력은 개인/팀 범위와 관측 시점을 기록하고 조립값과 별도 관측으로 보관한다. 계정 ID·이름·인증 정보와 원본 응답은 저장소에 넣지 않는다.

## PvE: 공개 정의와 실제 전투를 분리

- [Gear Solver 정적 스키마와 생성 경계](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/README.md)의 파생 묶음은 영웅과 장비 계산용이다. 스테이지·적 배치·웨이브 순서의 정규화 계약은 찾지 못했다.
- [Gear Solver의 장비 변경 분류](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/tools/capture-steam/src/Plugin.cs#L310-L348)는 던전 완료·소탕 보상, 일부 모드에서의 편성 기록 적용을 인벤토리 변화로 처리한다. 이 사실은 스테이지 입력이나 적 성장·전투 상태를 확보했다는 증거가 아니다.
- [12/8 공식 공지](https://annoucements.outerplane.major7.kr/2026/12/03/12-8-tue-update-details/)는 오리진 시즌 1 베리 하드와 지역별 보스 공명을 확인한다. [12/11 롤링 패치](https://annoucements.outerplane.major7.kr/2026/12/11/notice-12-11-fri-rolling-patch/)는 초기 지역 보스 및 혼돈의 균열 수치가 바뀌었음을 확인한다. 스테이지 번호가 같더라도 공지 시점과 수치가 나온 버전을 섞으면 안 된다.
- [Outerpedia 12/12 구스타프 가이드](https://outerpedia.com/guides/adventure/s1vh-1-5)(페이지 표기 GV 1.11.802)는 베리 하드 1-5의 불속성 보스, 속도 325, HP 4,256,022, 공격 12,378, 방어 3,387, WG 90과 공개 기믹을 제공한다. 이 가이드의 수치가 어느 시점의 서버 상태를 반영하는지는 별도 실측하지 않았다. 웨이브·배치별 풀 스탯, 공명 배율 합성과 적용 순서, 기믹 피해 계수·반응·상태 이월, 클리어/피해/점수 정산은 아래 입력에 포함하지 않았다.

### 재현: 베리 하드 1-5의 공개 속도를 사용한 선행 비교

[간이 입력](repro/outerplane-game-inputs/gustav-opening.battle)은 공표된 보스의 일부 스탯에 가상 수속성 아군 한 명을 붙인다. 양쪽이 대기만 가능하고, 양쪽 초기 게이지 0 및 Seed 12로 고정한다. 기존 [Runtime API](RUNTIME_PROTOCOL.md)의 `prepare`→`advance`를 호출한다. 가상 아군 속도 350에서는 아군, 300에서는 보스의 선택이 처음 나온다. 이 사례는 초기 게이지·수치가 같다는 가정 하의 **모델 내부 비교**이며, 실제 전투에서 그 속도로 선행함을 보장하지 않고 클리어·딜·점수를 추정하지 않는다. 실제 계정 영웅을 비교하려면 가상 프로브 대신 기존 도감 또는 계정 카드와 조립 스탯을 사용한다. 스테이지 전체를 재현하려면 버전 고정 적 편성·웨이브, 모드 조건, 각 기믹의 실행 근거와 검증 자료가 추가로 필요하다.

재현 입력을 기존 Native JSONL에 보내기:

```sh
python3 - <<'PY'
import json, subprocess
from pathlib import Path
path = Path("docs/repro/outerplane-game-inputs/gustav-opening.battle")
source = path.read_text(encoding="utf-8")
command = ["dotnet", "src/BattleLab.Console/bin/Debug/net11.0/BattleLab.Console.dll", "--runtime-jsonl"]
with subprocess.Popen(command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, text=True) as process:
    def request(op, **fields):
        process.stdin.write(json.dumps({"op": op, **fields}) + "\n")
        process.stdin.flush()
        response = json.loads(process.stdout.readline())
        assert response["ok"], response
        return response["data"]

    for speed, expected in [(350, "probe"), (300, "gustav")]:
        documents = [{"file": str(path), "source": source.replace("(speed 350)", f"(speed {speed})")}]
        assert request("validate", documents=documents)["kind"] == "validated"
        initial = request("prepare", documents=documents, observe=True)
        first = request("advance", simulationId=initial["simulationId"], observe=True)
        assert first["kind"] == "input_required" and first["decision"]["actorId"] == expected, first
        print(speed, expected)
    process.stdin.close()
    assert process.wait() == 0
PY
```

사전에 Console 프로젝트의 Debug 빌드가 필요하다. 같은 DSL 파일을 브라우저의 기존 고급 DSL 편집기에 넣고 수동 전투에서 첫 선택을 확인할 수도 있다.

## 정제된 상대 편성을 Builder로 불러오기

새 경로는 게임 응답이 아니라 **BattleLab v1 상대 편성 파일**만 받는다. 적군이 비어 있는 편성에서 **전투 편성 → 적군 → 정제된 상대 편성 가져오기**를 펼치고 JSON을 선택한 뒤 미리 본 순서를 적군에 추가한다. 한 행이라도 정의·버전·필수 스탯을 만족하지 못하면 기존 편성을 변경하지 않는다. 적군만 수정하며 현재 아군과 행동 계획은 유지한다. 파일은 카드 저장소에 자동 등록하지 않는다. 미확인 강화는 콘텐츠 기본값으로 동작하며 참가 객체 설정에서 실험값을 지정하고 원복할 수 있다. 레벨·스탯을 모르는 상대는 기존 도감에서 수동 추가하되 표시된 도감 기본값을 관측값으로 취급하지 않는다.

최상위 객체는 `format: "battlelab-outerplane-opponent-lineup"`, `version: 1`, `participants`만 허용한다. 각 참가자를 `{"slot": 1, "card": { …기존 v1 조립 카드… }}` 형태로 넣으며, 자리는 1부터 연속된 값(최대 4)이다. 조립 카드는 [현행 Import의 비식별 조립 카드 계약](OUTERPLANE_IMPORT.md)을 그대로 사용한다. 원본 키나 자유 텍스트 개인정보 필드를 대상 형식으로 허용하지 않는다. 조립 카드의 공개 정의 ID, 스탯, 성장, 강화, 장비 효과를 기존 일괄 편성/조립 실행 경로에 넘긴다. 파일로 받은 최종 수치에 장비 스탯을 이중 적용하지 않는다.

[Gear Solver 변경 기록](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/docs/changelog.md#L6673-L6685)에는 시작 응답의 `MatchUserArchiveCompleteCount`, `Var1`~`Var5`, 공통 결과 키와 상대 데이터 형태에 대한 단서도 있다. 도감 카운터가 전투 스탯인지, Var가 어떤 옵션인지, 각각 어느 상위 객체 소속인지는 확정 근거가 아니다. **실제 게임 응답 → 조립 카드**는 확인하지 못했다. 재사용 가능한 정제본으로 네 경계의 버전/모드, 시작 응답의 양쪽 구분·슬롯·정의 ID·가명 키 조인, 스킬/장비 및 표시 스탯 단위, 종료/이력의 식별 관계가 필요하다. 옵트인한 관측자 화면 값이나 허용된 정제 자료를 사용하고, 인증 정보·캐릭터 닉네임·원본 UID는 제거한다.

## 도감 재현: 구스타프의 첫 WG 비교

[라이브러리 등록 시나리오](../content/packs/outerplane/registrations/gustav-wg-opening.json) `gustav-very-hard-wg-opening`에서는 스노우와 메네를 공표된 구스타프 스탯에 맞붙인다. 라이브러리에서 시나리오를 열고 일괄 실행하거나 편성에서 수동으로 스노우의 서릿발과 보스의 광역 행동을 선택한다. 스노우의 속도·초기 게이지·스킬 강화 조건은 고정된 실험 입력이다. 보스의 공개 광역 형태와 쿨타임을 쓰되 검증되지 않은 피해는 접촉으로만 기록한다. 구스타프의 기본 공격은 단일 접촉과 자기 게이지 증가만 포함하며 최전열 규칙은 재현하지 않는다. 스노우의 첫 행동을 바꾸거나 강화를 낮춰 첫 보스 행동 전 WG 변화를 비교한다. 공명·웨이브·대상별 피해 보정·격노·상태 이월 및 전체 클리어 예측은 이 시나리오의 범위가 아니다.

Native 고정 입력 검증에서 서릿발 Lv2는 첫 행동에 WG 90→87, Lv1은 90→88, 서리 엘프식 연사 Lv1은 90→89로 달라졌다. 회귀 파일에 기록한 HP는 현재 모델의 정량화된 공격만 반영하며 보스가 실제로 피해 0을 준다는 뜻이 아니다.
