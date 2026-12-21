# C19 자원 수급과 Break 대조

사용자가 설명한 실게임 규칙과 `e547d2f99860e117ea41072a35a9d5e418500e12`의 엔진 및 GV1.11.801 콘텐츠를 대조했다. 원본 수치와 기존 지급 조건은 [자원 감사](../content/packs/outerplane/observations/resource-audit-gv1.11.801.csv)에 연결된다.

| 항목 | 대조 결과 | 근거와 남은 확인 |
| --- | --- | --- |
| 직업별 AP와 추가 턴 | 일반·추가 턴의 기존 직업 AP 조건을 적용한다. `outerplane-striker-basic-finish-ap`를 활성화하면 기존 선택 B0 지급과 함께 공격형(`attacker`·`striker`)의 협공 기본 공격 완료 시 AP +20을 행동당 한 번 지급한다. 자체 AP 효과는 별도로 정산하고 AP 상한을 적용한다. | 협공은 [#526](https://github.com/0xc0deab1e/BattleLab/issues/526)에서 채택한 잠정 개발 규칙이다. 별도 협공 스킬, 명시적 비공격, 추가타·반격·복수·버스트는 협공 지급 범위 밖이다. 실게임 협공 수급과 다른 자동 행동의 수급은 추가 관측 대상이다. |
| 버스트와 AP 300 초과 | 입력 시 선택한 버스트 자격과 비용 차감은 기존 구현이 처리하며 301 AP에서도 실행된다. | 사용자 확인과 합성 회귀. 임의 상한이나 별도 AP 지급과의 내부 순서에 관한 새 규칙은 추가하지 않았다. |
| 동일 속성 CP | 공급된 관측 프로필은 생존 인원 조건이 갖춰진 단독 색의 일반 턴 시작에 +4를 준다. 사용자 기억의 턴 종료 및 +4/+6/+7/+8 전체 계산과 차이가 있다. 공용 규칙은 이미 턴 종료 이벤트와 같은 속성 인원 계산을 지원한다. | 사용자 기억과 시작 시점 관측이 모두 있다. 아래 예시는 D32가 관측 범위를 명시하고 선택할 수 있는 합성 입력이다. 죽은 같은 속성 유닛을 세는 기준과 추가 턴 CP는 추가 관측 대상이다. |
| WG 보정 | 기존 DSL은 실행 중인 공격자 및 그 장비를 기준으로 보정하고, 협공에 큐잉한 보정도 실제 공격에 합친다. | `queuedAndLiveWgModifiersSettleOnTheActualAction`에서 부모·협공·반격을 구분한다. 특정 70%·50% 요소의 반올림 방식은 추가 관측 대상이다. |
| WG 0, Break, 회복 | WG는 즉시 갱신한다. 종료 반응 이후 Break를 활성화하고 다음 일반·추가 턴에서 읽는다. 회복으로 대기 중인 진입도 취소할 수 있다. | 사용자 확인과 합성 테스트. 후속 공격 및 Find Weakness·도적 부적이 읽는 공통 조건은 활성 상태를 사용한다. |
| PvP | 시나리오에서 CP 공급 규칙과 체인 개시를 선택하지 않고 WG 게이지를 선언하지 않는 구성이 가능하다. 유닛에 내장된 CP 효과가 있는 경우 CP 상한 0으로 차단할 수 있다. AP·버스트는 독립적이다. | 사용자 확인. D32가 모드별 문서 공급과 UI·Import 연결을 담당한다. |

동일 속성 CP의 턴 종료 가설은 예를 들어 다음 공용 규칙으로 표현한다. `(where allies ...)`가 읽는 생존 대상 조건과 지급하는 턴 종류는 시나리오 계약에 명시한다.

```lisp
(rule affinity-example (scope team)
  (passive (trigger award turn_ended ally unlimited
    (targets (life (role owner) any)
      (cp (if (>= (target_count (where allies (same_element turn_actor target))) 4) 8
           (if (= (target_count (where allies (same_element turn_actor target))) 3) 7
            (if (= (target_count (where allies (same_element turn_actor target))) 2) 6 4))))))))
```
