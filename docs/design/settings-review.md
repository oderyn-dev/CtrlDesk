# CtrlDesk 1.8 · Windows 실제 화면

아래는 가상 검사기 프로젝트와 가족 약속을 입력해 Windows 프로그램에서 캡처한 화면이다. 예시의 날씨와 환율은 화면 검증용 수치다.

![고객 회의, 담당자 2명의 현장 작업, 다음 주 회의와 도시별 날씨가 보이는 바탕화면 달력](native-1.8/calendar.png)

## 창별로 바꾼 점

| 창 | 달라진 동작 | 확인한 조건 |
| --- | --- | --- |
| 달력 보기·화면 배치 | 왼쪽에서 항목을 바꿔도 창 크기와 완료 버튼의 위치가 유지된다. 배치 복원은 화면 배치에서 선택한다. | 기본 크기와 너비 455 설정 창 |
| 서비스 연결·Google 일정 | 연결에 필요한 파일 선택부터 시작한다. 구독을 등록하면 갱신·해제가 나타난다. | Google 계정과 ICS 구독이 없는 첫 실행 |
| AI 연결 | 네 서비스의 설정을 오가며 모델과 키를 입력하고 한 번에 저장한다. 키 입력란은 가리고 저장 버튼은 창 하단에 고정한다. | 너비 400, 높이 350 및 서비스별 키·모델 재열기 |
| AI 질문 | 질문마다 수신 서비스를 고른다. 서비스별 이전 대화와 첨부할 내용을 전송 전에 읽을 수 있다. | 전송 전 서비스 바꾸기, 이전 대화 복귀, 응답 길이 제한과 요청 한도 오류 |
| 생활·출장 | 기본 도시, 출장지와 마지막 날, Windows 현재 위치 중 골라 적용한다. 날짜와 예보 발표 시각은 선택한 지역을 따른다. | 박닌에서 서울로 출장, 귀국 다음 날, 도시별 캐시, 강수 자료 누락 |
| 일정·할 일 편집 | 창 크기를 조절할 수 있고 날짜를 직접 입력하거나 달력 아이콘을 누를 수 있다. | 날짜 글자 대비, 달력 열기, 생활 보기에서 가족으로 입력 |
| 회의·회신·업무 진척 | 같은 도면 수정 과제가 회의와 내 할 일 양쪽에서 갱신된다. 고객 회신 상태와 조치 완료 건수를 별도로 읽는다. | 고객 승인 후 수정 미완료, 중복 입력, 다른 창에서 완료·재실행 |
| 현장·자료·검색 | 같은 담당자의 중복 시간대를 표시한다. 업무 보기에서 가족·모임 제목은 가리고, 생활 보기에서는 업무 자료를 검색하지 않는다. | 같은 사람 11–12시 중복, 12시 교대, 가족 약속과 본사 회의 겹침 |
| 계산기·설치·알림 | 계산기 8개 탭, 설치·업데이트 화면, 알림 시간 선택을 각각 열었다. | 기존 전장 계산 회귀 검사, 알림 리드타임 선택과 설치·업데이트·제거 검사 |

![작은 창에서도 전송 설정의 저장 버튼이 보이는 AI 연결 화면](native-1.8/ai-settings.png)

![가상 고객사의 회신 대기 건수와 도면 수정 조치 상태를 따로 보여주는 프로젝트 화면](native-1.8/project.png)

![박닌을 기본 지역으로 두고 서울 출장의 마지막 날을 설정한 화면](native-1.8/travel.png)

## 참고한 실제 인터페이스

- Microsoft의 Windows 설정 지침과 VS Code의 설정 탐색 방식을 보고, 화면 배치·서비스 연결 같은 작업을 같은 위치에서 다시 찾을 수 있게 했다. [Windows 앱 설정](https://learn.microsoft.com/en-us/windows/apps/design/app-settings/guidelines-for-app-settings) · [VS Code 설정](https://code.visualstudio.com/docs/configure/settings)
- IBM Carbon의 폼 지침을 참고해 필드의 이름, 오류가 발생한 입력, 저장 동작을 한 화면에 모았다. AI 창에서는 회전 장식과 초 단위 시계를 덜어내고 모델명과 실제 전송 상태를 표시한다. [IBM Carbon Forms](https://carbondesignsystem.com/patterns/forms-pattern/) · [unslop](https://github.com/heydamir/unslop)
- 회신을 기다리는 상태와 실제 작업이 끝난 상태를 따로 기록하는 데 Linear의 프로젝트 업데이트 방식을 참고했다. 업무·생활 전환과 바쁨 표시는 Fantastical의 캘린더 세트와 Google Calendar의 공개 범위 설정을 참고했다. [Linear 프로젝트 업데이트](https://linear.app/docs/initiative-and-project-updates) · [Fantastical 캘린더 세트](https://flexibits.com/fantastical/help/calendar-sets) · [Google Calendar 공유 범위](https://support.google.com/calendar/answer/37082?hl=ko)

## 같은 화면을 다시 확인하기

Windows에서 `Tests/Run.ps1`을 실행하면 독립된 폴더에 가상 데이터를 만들고, 화면을 열어 입력·저장·다시 열기를 검사한다. 각 실행의 `obj/checks/<실행 ID>/settings-screens`와 `field-life`에 원본 PNG가 저장된다. 클라우드 AI 요청은 테스트 서버 응답으로 검증한다. 실제 계정의 키, Windows 위치 권한, 고객사 데이터가 필요하지 않다.
