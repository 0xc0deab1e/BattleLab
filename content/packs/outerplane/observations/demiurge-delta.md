# 데미우르고스 델타 콘텐츠 관측 및 근거

## 기준과 출처

- 기준일: 2026-12-03
- 기준: 사용자가 제공한 최신 한국어 스킬·성장·전용 장비 명세
- [Smilegate 출시 공지](https://newsroom.smilegate.com/bbs/board.php?bo_table=news&wr_id=1908)
- [Outerpedia 한국어 캐릭터 문서](https://kr.outerpedia.com/characters/demiurge-delta)
- [Outerpedia 영문 캐릭터 문서](https://outerpedia.com/characters/demiurge-delta)
- [Outerpedia 한정 캐릭터 가이드](https://kr.outerpedia.com/guides/general-guides/premium-limited)
- [게임 데이터 참고 페이지](https://games.mtlv.tech/outerplane/)
- [GameWith 캐릭터 문서](https://gamewith.jp/outerplane-jp/530784)

공식 공지는 출시 시점과 캐릭터 개요를 확인하는 자료로 사용했다. 상세 전투 수치의 기준은 사용자가 제공한 명세다. 공개된 Outerpedia 페이지의 일부 S1/S2 수치는 이번 명세와 다르므로 일치한다고 처리하지 않았다. 캐릭터 전투 수치와 효과 발동 순서를 실제 게임에서 독립 실측하지 않았다.

## 등록한 모델

- 기본 참조 스탯: HP 10059, ATK 1572, DEF 1981, SPD 109, CR 15%, CD 180%, 피해 감소 7.5%, 효과 적중 120, 효과 저항 246. SPD 109를 기준으로 성장 속도 +10을 상태로 적용하여 표시 기준값과 중복 계상하지 않는다.
- S1은 최초 선택된 최저 HP 비율 아군에게 회복 및 게이지 증가를 적용한다. 버스트 효과는 `previous` 대상 집합을 사용해 회복 후 순위가 바뀌어도 동일한 대상에 유지한다.
- S2는 약화 효과 해제, 회복, 게이지 증가 순서로 처리한다. 해제 순서는 엔진의 기존 결정론적 정책을 따른다.
- S3는 아군 회복과 1턴 부활 상태를 부여하고, 가장 공격력이 높은 생존 비힐러에게 Ether Boost를 적용한다. Growth 5 S3의 추가 턴 주체가 델타라는 점은 사용자 직접 확인이다.
- 전용 장비 S3 효과는 회복보다 먼저 약화 효과를 해제한다. +10 효과 저항은 임시 상태로 처리한다.
- 성장 4의 아군 효과 저항 성공 후 델타 게이지 +40은 `effect_resisted` 사건을 사용하고 턴당 1회 제한을 둔다.
- 성장 5 입장 효과는 AP +25와 아군 SPD +10, 성장 6 입장 효과는 아군 효과 저항 증가다.
- Ether Boost는 고유 상태로 두어 일반 버프 지속시간 연장에 포함되지 않게 했다. 버스트 해금과 행동 가능 조건은 유지하고 AP 비용만 100% 감소시킨다.

## 가설 및 제한

- 최저 HP 대상은 HP 비율 기준, S2의 해제는 가장 오래된 해제 가능 약화부터, 성장/버스트 세부 수치는 사용자 명세를 적용한 구현 가설이다.
- 부활 HP는 확인되지 않았다. 테스트 가능한 최소 정책으로 1 HP 부활을 사용하며 실제 규칙으로 주장하지 않는다.
- Effect Resistance +100과 지속시간, Ether Boost 비용 절감 처리는 제공 명세에 근거한 모델이다. AP 0이어도 버스트 해금 요구는 남긴다.
- 이 콘텐츠는 공격 피해, 전체 피해·치명 공식 통합, AP 외 CP, WG, 체인, 브레이크, 성장별 전체 스탯 조립을 제공하지 않는다.
- 테스트 성공 여부는 구현 회귀만 확인하며 실제 게임 규칙 검증을 뜻하지 않는다.

## 확인 필요

- S1/S2 값과 사용자 제공 명세 사이의 공개 자료 차이
- 부활 후 HP와 발동 시점
- S1 최저 HP의 비율/절대량 기준
- S2 해제 대상 순서
- S3 Ether Boost 대상 동률 처리 및 적용 대상 범위
- 효과 저항 성공 사건의 실제 발동 조건과 성장 4 제한
- 속도, 효과 저항, AP 버스트 감소의 정확한 지속시간 및 중첩
- 전용 장비 효과의 정확한 순서와 해제 상호작용

관련 구현은 `units/demiurge-delta.battle`, `statuses/demiurge-delta-*.battle`, `statuses/outerplane-ether-boost.battle`에 있다. 테스트는 `tests/BattleLab.Dsl.Tests/DeltaTests.fs`에서 찾는다.
