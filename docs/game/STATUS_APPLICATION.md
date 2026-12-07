# 효과 적중·저항·면역

자료 확인일은 2026-12-01이다. 아래 공식과 판정 순서는 BattleLab의 구현 가설이다.

## 출처와 보고된 수치

| 효과 저항 − 효과 적중 | 저항 판정 통과율 |
| ---: | ---: |
| 0 이하 | 100% |
| 100 | 50% |
| 300 | 25% |
| 900 | 10% |

Outerpedia는 위 수치와 일반 면역에서 강화 효과 해제·강탈을 별도로 취급하는 동작을 설명한다. 변이된 와이브르 가이드는 보스의 특정 상태 제한과 별도로 보스가 면역 효과를 획득하는 사례를 기술한다. [Outerpedia 스탯](https://outerpedia.com/guides/general-guides/stats) · [Outerpedia 용어](https://outerpedia.com/guides/general-guides/terminology) · [변이된 와이브르](https://kr.outerpedia.com/guides/irregular-extermination/pursuit-mutated-wyvre)

공식 아우터레터에서 확인한 범위는 효과 적중·저항이 명중·회피와 구분된 판정으로 언급된다는 점이다. 정확한 저항 수식과 적용 순서는 추가 검증이 필요하다. Reddit 참고 글은 본문에 접근할 수 없어 수치 근거에서 제외했다. [1월 22일 아우터레터](https://annoucements.outerplane.vagames.co.kr/2026/01/22/outerletter_260122_kr/) · [Reddit 참고 글](https://www.reddit.com/r/outerplane/comments/1h0s1pv)

## 공식 가설과 엔진 판정 순서

```text
ResistancePassRate = 100 / (100 + max(0, Resilience − Effectiveness))
```

`EffectResistance.passRate`는 정확한 유리수를 계산한다. 두 입력은 백분율 대신 게임 스탯 수치를 사용한다. 스킬의 일시적 효과 적중 보정은 해당 판정에만 더한다. 엔진은 이 두 유효 스탯에 별도 하한을 적용하지 않는다.

1. 현재 대상의 생존 정책, 고유 적용 제한, 스킬의 추가 요구 조건을 평가한다.
2. 고유 및 활성 상태 면역을 검사한다. 면역 무시는 이 단계만 건너뛴다.
3. 기본 발동률이 있다면 판정한다.
4. 저항 판정 정책이 있다면 저항 통과율로 판정한다.
5. 통과한 대상의 후속 효과를 최신 상태에서 실행한다.

실패하면 다음 단계로 진행하지 않는다. 면역과 적용 제한은 난수 워드를 소비하지 않는다. 실행한 0%와 100% 판정은 표본 없이 기록한다. 대상 선택 자체에 무작위 정책을 선언한 경우에는 그 선택이 적용 판정 전에 실행된다. `EffectApplicationChecked`는 판정 결과와 도달한 단계의 수치를 기록한다. `PassedApplication`은 사전 판정의 통과를 뜻하며, 상태 변경 결과는 기존 상태 사건에 기록된다.

## 면역과 직접 적용

상태에 `(block_buffs new refresh stack extend)`로 차단할 변경을 선택한다. `new`는 신규 인스턴스 및 교체, `refresh`는 재적용에 따른 갱신, `stack`은 내부 스택 증가, `extend`는 별도 기간 연장에 해당한다. 갱신과 스택 증가가 한 번에 발생하는 재적용은 둘 중 하나가 차단되면 전부 실패한다. 기존 인스턴스는 유지되며 Buff 범주에만 적용한다. 일반 상태 적용, 직접 적용, 기간 연장은 동일한 차단 사유를 `effect_application_checked`에 남긴다. 판정형 적용의 차단은 활성화 및 저항 난수 판정 전에 평가한다.

`DebuffImmunity`는 기본적으로 등록된 `Debuff` 상태 부여에 적용한다. 약화로 취급해야 하는 고유 효과는 `DebuffImmunityApplies`로 명시할 수 있다. `ImmuneToEffect`는 구체적인 상태 ID나 효과 종류를 지정한다. `ApplicationProfile.Restrictions`에 넣은 보스 등의 적용 제한은 면역을 무시하는 경우에도 검사한다. 현재 보유한 상태에 면역이 새로 추가되어도 기존 약화는 유지된다.

강화 효과 부여는 기본 정책에서 저항을 검사하지 않는다. 강화 효과 해제와 강탈은 개별 적용 종류로 선언할 수 있고 일반 약화 면역의 기본 범위에서 제외된다. 명시적으로 해당 효과 종류를 차단하는 정책을 선언할 수 있다. 일반 상태 해제의 허용 여부는 `Dispellable`로 결정한다. `ApplyDefined`와 내부 부여 연산은 호출자가 직접 적용하는 경로다. `Attempt`는 한 대상에 바인딩된 `TargetEffect`에서만 사용한다. 차단되면 그 대상의 후속 효과를 실행하지 않으므로 상태 생성·갱신·중첩·인스턴스 ID 할당이 일어나지 않는다.

## 실제 게임 검증 항목

정확한 스탯 하한, 장비 합산 방식, 저항 수식과 숨은 확률, 면역·기본 발동률·저항의 선후관계, 개별 보스 및 효과의 예외를 실측으로 확인해야 한다. 범용 강화 효과 강탈 연산과 부여 실패에 반응하는 전투 사건은 후속 기능으로 남겨 두었다.
