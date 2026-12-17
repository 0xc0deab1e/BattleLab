# D37 — OUTERPLANE 계정·전투 데이터 수집 가능성

관련: [#365](https://github.com/0xc0deab1e/BattleLab/issues/365) · [#382](https://github.com/0xc0deab1e/BattleLab/issues/382) · [#373](https://github.com/0xc0deab1e/BattleLab/issues/373) · [#417](https://github.com/0xc0deab1e/BattleLab/issues/417) · [#423](https://github.com/0xc0deab1e/BattleLab/issues/423). 검토일 2026-12-16.

**판정:** 계정에는 기존 오프라인 Import와 화면 스탯 대조를 우선한다. 이 경로를 위해 자체 수집기를 만들 근거가 없다. 공개 PvP 정보는 정제된 상대 편성 또는 가설로만 사용한다. **실제 전투 타임라인을 제공하는 공개 정제 내보내기는 조사한 범위에서 확인하지 못했다.** 전투의 빈칸을 Gear Solver 장비 기록이나 BattleLab 재생 결과로 채우지 않는다. 이번 변경은 문서만 추가하며 게임, 클라이언트 플러그인, 계정 자료는 사용하지 않았다.

## 기준과 증거 수준

- [Gear Solver 코드와 문서](https://github.com/Sevih/gear-solver/tree/abbd3d93ac816b162ebfa28b929e51757c11aa44), [공개 출력 목록](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/tools/capture-steam/README.md#output), [정적 버전 표지](https://github.com/Sevih/gear-solver/blob/abbd3d93ac816b162ebfa28b929e51757c11aa44/data/derived/version.json): 스키마 2, GV 1.11.802, `9e04e03d6be5`. 출력 모양은 코드·문서 근거다. 특정 사용자·모드·현재 Steam 빌드에서 내보내기가 정상 동작한다는 관측은 아니다.
- [Outerpedia 고정본](https://github.com/Sevih/outerpedia/tree/6f068d59fb86fe927c775729b191a604fb076a79), [datagen 안내](https://github.com/Sevih/outerpedia/blob/6f068d59fb86fe927c775729b191a604fb076a79/datagen/README.md), [스테이지](https://github.com/Sevih/outerpedia/blob/6f068d59fb86fe927c775729b191a604fb076a79/data/generated/encounters.json), [몬스터](https://github.com/Sevih/outerpedia/blob/6f068d59fb86fe927c775729b191a604fb076a79/data/generated/monsters.json): 공개 파생 정의이지 계정이나 전투 로그가 아니다. 커밋과 리소스 버전은 별도로 기록한다.
- BattleLab 검토 기준 `d6b27c4a`: [D25 입력 표](OUTERPLANE_D25_LOCAL_SNAPSHOT.md), [D07 합성 검산](OUTERPLANE_D07_OFFLINE_INTAKE.md#재현), [Import](OUTERPLANE_IMPORT.md), [공개 전투 입력](OUTERPLANE_GAME_INPUT_EVIDENCE.md), [Runtime](RUNTIME_PROTOCOL.md). D07의 고정 GV802 및 합성 산타 루나 입력은 공격력 120, 속도 122를 재현한 기존 검증이다. 본 조사에서 같은 테스트를 다시 실행하거나 실제 최종 스탯을 확인하지 않았다.

| 필요한 자료 | 공개 근거와 한계 | 기존 사용 경로 / 부족한 연결 |
| --- | --- | --- |
| 보유 캐릭터·성장 | 계정 캐릭터 목록으로 정의, 경험치·초월·한계 돌파·스킬·융합을 연결할 수 있다. 도감·기아스는 별도 목록이다. 유효 싱크로는 공개 출력 목록에서 확인하지 못했다. 로스터 플래너 내보내기는 제한된 성장값이지 전체 계정이 아니다. | **기존 Import**. 알 수 없는 성장값은 빠진 상태로 남기고, 확인된 유효 레벨만 별도 입력한다. |
| 장착·인벤토리·본인 편성 | 계정 장비 목록의 착용자 키로 장착과 미장착을 구분하고 정적 표에서 슬롯·세트의 의미를 얻는다. 장착 프리셋이나 장비 기록이 전투 시작의 확정 활성 편성을 뜻하지 않는다. | **기존 Import → 조립 → Builder**. 같은 시점의 전체 파일만 사용한다. 장비 원본 식별자는 로컬 조인에만 사용한다. 장착 변경 이력을 읽는 새 어댑터는 만들지 않는다. |
| 본인·상대 최종 스탯 | Gear Solver 계산과 공개 정적 표는 화면 관측값이 아니다. 해당 PvP 화면·모드에서 공개되는 상세 장비 및 최종 스탯 범위는 확인하지 못했다. PvP 시작 데이터의 일부 목록을 식별한 공개 코드가 있어도 정제된 양측 로스터, 목록 결합, 상대 데이터 사용 허가는 확인되지 않았다. | 본인은 [D34 화면 대조](OUTERPLANE_D34_STAT_COMPARISON.md), 상대는 [공개 상대 스펙](PUBLIC_OPPONENT_SPEC.md)과 기존 정제 Builder 입력. 모르는 장비나 계정 보정은 미확인 또는 가설로 둔다. |
| 전투 시작 상태 | 공개 보스 정의와 사용자가 본 배치·수치는 시작 입력의 일부다. 실제 전투 진입 시 장비·패시브가 정산되기 전인지 후인지, HP·AP·CP·WG·행동 게이지의 시작값을 제공하는 정제 출력은 확인하지 못했다. | **기존 시나리오에 수동으로 입력 가능**. 캡처에서 자동 변환하려면 버전·모드·팀/슬롯·측정 시점·수치 단위가 먼저 필요하다. 미관측과 모드상 비적용, 값 0을 분리한다. |
| 현재 HP·자원·CT·상태 | 화면에 표시된 체크포인트만 제한적으로 수동 기록할 수 있다. 상태 인스턴스의 출처·중첩·남은 기간, 숨겨진 게이지 및 반응 전후 세부 상태를 제공하는 공개 출력은 확인하지 못했다. | [관측 템플릿](CONTENT_OBSERVATION_TEMPLATE.md)은 수동 비교에 사용한다. 자동 대조에는 사건 순번, 완전 스냅샷/델타 구분 및 알 수 없는 필드를 보존하는 관측 계약이 필요하다. |
| 선택·자동 행동 / 피해·회복·상태·사망 | 관측한 화면 순서로만 확인할 수 있다. 조사한 계정·장비 내보내기는 선택 주체·스킬·대상·피해·회복·상태 변경·사망의 완전한 순서와 귀속을 제공하지 않는다. | Builder 행동 계획은 **가정 또는 관측을 전사한 입력**이고 Runtime 기보는 **모델의 출력**이다. 검산 시 각 기록의 출처를 분리한다. |
| 보스·스테이지·웨이브 | 정적 스테이지·몬스터 조인으로 배치와 정의를 확인할 수 있다. 웨이브 전환에서 자원·상태가 어떻게 이월되는지, 실제 타깃·스킬 선택 또는 피해 계수가 확인된 것은 아니다. | [PvE 오프닝](OUTERPLANE_PVE_OPENINGS.md) 계약과 공개 정의를 재사용한다. 상태 이월·특수 기믹은 관측이 있거나 명세가 명확할 때만 비교한다. |
| 종료·보상·이력 | Gear Solver가 일부 완료 보상의 장비를 인벤토리에 반영하는 기록은 확인된다. 그 기록은 승패·생존·점수 또는 턴별 정산의 완전한 내보내기가 아니다. 장비 이력은 화면/조회에서 초기화되는 구간도 있어 전투 기록으로 사용할 수 없다. | 관측한 결과만 기록한다. 종료 사유와 마지막 사건이 없는 자료에서 클리어·점수나 기보를 추정하지 않는다. |

## 정책과 보존

[MAJOR9 약관 제12조](https://outerplane.helpshift.com/hc/en/4-outerplane/faq/59-major9-terms-of-service/?p=web)는 미승인 프로그램, 게임 삽입, 타인 개인정보 무단 처리와 서비스 정보 무단 재사용을 제한한다. [운영정책 3절·7.1.4](https://outerplane.helpshift.com/hc/en/4-outerplane/faq/21-operation-policy/?p=web)도 비공식 프로그램·정보 사용과 제재를 별도로 다룬다. [Steam 배포 페이지](https://store.steampowered.com/app/4247320/)에서 제3자 EULA 요구를 확인했으나 별도 EULA 본문은 확인하지 못했다. [UGC 정책](https://outerplane.helpshift.com/hc/en/4-outerplane/faq/60-outerplane-ugc-policy/)은 수집기 승인이나 정적 게임 데이터의 포괄적 재배포 허가가 아니다.

Gear Solver는 검토 기준에서 재배포 허가를 확인하지 못했다. [Outerpedia MIT](https://github.com/Sevih/outerpedia/blob/6f068d59fb86fe927c775729b191a604fb076a79/LICENSE)는 코드의 라이선스이며, [README의 범위](https://github.com/Sevih/outerpedia/blob/6f068d59fb86fe927c775729b191a604fb076a79/README.md)에 따라 별도 게임 자료의 권리까지 부여하지 않는다. 공개 소스나 읽기 전용이라는 이유만으로 사용을 승인된 것으로 취급하지 않는다. 외부 코드·게임 자료·계정 스냅샷 원문을 복사하지 않는다. 인증 정보·세션·UID·계정명·상대 식별자나 원본 화면을 저장소에 올리지 않는다.

## 후속 작업의 최소 입력

1. **계정 정합성:** 사용이 허용된 동일 시점 로컬 입력과 호환 정적 리소스만 선택한다. Import 진단을 먼저 확인한다. 같은 캐릭터의 레벨, 초월, 장착, 계정 공통 보정 조건에서 D34 화면 관측 한 줄을 비교한다. 리소스 버전·입력 시점·정의 ID·수치 단위만 공유하고 계정 및 장비 인스턴스는 제외한다. 허용된 계정 파일이 없다면 화면 입력과 합성 Fixture만 사용한다.
2. **공개 상대·전투 역추론:** 허용된 모드 화면에서 본 것만 쓴다. 최소 사례는 모드/버전, 양측 슬롯·공개 정의, 시작 상태 한 지점, 행동 하나의 전후에 화면에 보이는 수치·행동 순서·알려진 선택 주체다. 선수 식별자는 가명 슬롯으로 바꾸고 보이지 않는 필드는 비운다. 이 최소 사례로 현재 수동 DSL과 관측 템플릿을 대조한다. 1회가 전체 타임라인을 입증하지 않는다.
3. **새 계약 착수 조건:** (a) 기존 수동 또는 허용된 내보내기로 재현할 수 없는 중요한 분석 질문, (b) 제공자·모드·재사용 허가가 확인된 정제 샘플, (c) 버전별 단위·순서·스냅샷/델타 의미가 확보될 때만 전투 관측 어댑터를 검토한다. 자체 클라이언트 수집기는 그때도 별도 정책 검토와 승인이 필요하다. 이번 조사에서는 설치·실행·비공개 응답 접근을 하지 않았다.
