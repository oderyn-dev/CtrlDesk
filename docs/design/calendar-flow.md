# CtrlDesk에서 다음 주 회의와 도면을 한눈에 찾기

**CtrlDesk의 첫 화면은 달력을 넓게 두고, 오른쪽 맨 위에서 다음 주 회의 두 건을 바로 읽게 하는 구성이 가장 잘 맞는다.** 1.6.1에는 이미 주차, 이번 주 강조, 날짜 칸 더블클릭 입력과 자료 보관이 있다. 그런데 미완료 할 일과 회신 대기가 늘수록 다음 주 일정은 아래로 밀린다. 자료를 바로가기로 보관하도록 설정해도 파일을 날짜 위에 잠시 올려 두면 ‘놓으면 복사’라는 안내가 뜬다. 다음 버전의 첫 변경은 **회의의 위치를 고정하고 자료를 놓을 날짜에 실제 보관 동작을 정확히 쓰는 것**이다. 그다음으로 오른쪽 할 일을 날짜에 끌어 작업일을 정하는 동작을 붙이길 권한다. ([1.6.1 우측 목록 순서](../../Source/DashboardView.cs) · [자료 보관 안내](../../Source/CalendarView.cs))

## Win+D 첫 화면에서 이번 주와 다음 회의를 읽는다

12월 3일 목요일에 달력을 열면 **앞뒤 2주**는 11월 16일부터 12월 20일까지다. 지난 2주, 이번 주, 다음 2주를 합쳐 다섯 줄이다. 현재 버전에도 이 보기와 월초 경계가 있다. 시안은 헤더의 ‘오늘’ 바로 옆에 보기 이름을 붙이고, 왼쪽에 좁은 `49W`, 주 전체에 옅은 바탕, 오늘 숫자에 채운 표식, 선택한 날에 테두리를 둔다. 11월 30일 월요일 다음 칸에 **‘12월 1일’과 세로선**이 와야 월이 바뀌어도 화요일 열을 계속 눈으로 따라갈 수 있다. 월간을 선택하면 그 선택을 기억한다. Fantastical Windows는 표시할 주 수와 시작할 주를 각각 조정하며, Google Calendar는 사용자가 고른 보기를 다음번에도 사용한다. ([CtrlDesk 보기 범위](../../Source/CalendarView.cs) · [기존 월 경계](../../Source/CalendarView.cs) · [Fantastical 설정](https://flexibits.com/fantastical-windows/help/settings) · [Google Calendar 보기](https://support.google.com/calendar/answer/6110849?co=GENIE.Platform%3DDesktop&hl=ko))

오른쪽은 **다음 주 회의 두 건 → 내 할 일 입력 → 미완료 목록** 순서다. `12.8 화 09:30 고객 도면 회의`를 평소에 그대로 읽고, 자세히 볼 때만 눌러 그 날짜로 간다. 세 번째 회의부터는 ‘더 보기’에 둔다. 날짜를 선택했을 때 같은 자리에서 그날 일정과 도면 파일명을 읽고 ‘내 할 일과 회의’로 돌아온다. 날짜 칸에서는 `현장 작업 3명` 한 줄을 누를 때만 그날의 인원 배정을 열도록 제안한다. 기존의 인원 충돌 확인은 배정 화면에서 이어 쓸 수 있다. 한국·베트남 시계와 500,000 VND 환산은 우측 하단, Google 검색과 전장 계산기는 기존 진입 위치를 사용한다. ([CtrlDesk 인원 배정](../../Source/ProjectDesk.cs) · [네이버웍스의 구성원별 일간·주간 일정](https://help.worksmobile.com/ko/use-guides/calendar/check-event/view-other-peoples-calendars/))

## 회의는 한 줄로 적고 할 일에는 작업일을 붙인다

화요일 칸을 더블클릭해 `09:30 고객 도면 회의`를 적고 Enter를 누르면 시간과 제목이 그 칸에 남는다. 날짜 칸에서 바로 적는 동작은 CtrlDesk에도 있으며, Fantastical Windows 역시 날짜 더블클릭과 문장 입력, Enter 저장을 지원한다. 오른쪽에는 체크할 일인 `제어반 단자대 번호 대조`를 적는다. Outlook ‘나의 하루’처럼 Enter 후 입력란에 커서가 남으면 같은 자리에서 두 번째, 세 번째 할 일도 연달아 쓸 수 있다. `회의 자료 검토`처럼 ‘회의’라는 단어가 들어가도 체크할 일로 적은 항목의 성격은 유지한다. ([CtrlDesk 입력](../../README.md) · [Fantastical 일정 입력](https://flexibits.com/fantastical-windows/help/adding-events-and-tasks) · [Outlook 나의 하루](https://support.microsoft.com/en-us/accessibility/outlook/use-a-screen-reader-with-my-day-in-new-outlook))

**새로 추가할 동작은 오른쪽 할 일을 날짜로 끌어 ‘작업일’만 지정하는 것이다.** 금요일인 12월 11일 제출할 도면을 화요일인 12월 8일에 검토한다면, 화요일에는 작업이 보이고 금요일 제출일도 남아야 한다. 1.6.1은 이미 한 할 일의 작업일과 마감일을 달력에 표시한다. 이 구조를 쓰면 목록과 달력에서 완료 상태를 공유하고 검색에서도 원본 한 건을 찾게 할 수 있다. 마우스로 끌기 어려울 때는 ‘날짜 지정’을 누른 뒤 화요일을 고른다. Todoist의 주간 계획에는 미배정 작업을 날짜로 끄는 방법과 날짜 선택기를 여는 방법이 모두 있다. ([CtrlDesk 할 일의 작업일과 마감](../../Source/CloudModels.cs) · [현재 드래그 대상](../../Source/CalendarView.cs) · [Todoist 주간 계획](https://www.todoist.com/help/todoist/get-started/plan-your-week-with-the-upcoming-view-OKOg1mR8))

## 도면을 놓을 때 실제 보관 위치와 방식을 보여준다

탐색기에서 `예제_결선도_RevC` 폴더를 화요일 칸 위로 가져간다. 일별 사본 설정이면 **‘12월 8일 · 사본 보관’**, 주별 바로가기 설정이면 **‘50W · 원본 바로가기’**가 포인터 아래 뜬다. 바로 놓으면 보관을 시작하고 잠시 머무르면 전체 경로를 확인한다. 완료되면 놓은 자리에서 보관 이름과 ‘폴더 열기’를 보여준다. 같은 이름이 두 번 들어왔으면 실제 저장한 `(2)` 이름을, 일부만 성공했으면 성공·실패 건수를 표시한다. 우클릭의 이력 폴더 열기와 파일 추가도 그대로 접근할 수 있게 한다. Windows의 드롭 대상 피드백과 Carbon의 작업 위치 알림을 적용한 제안이다. ([Windows 드래그 앤 드롭](https://learn.microsoft.com/en-us/windows/apps/develop/data/drag-and-drop) · [Carbon 알림 지침](https://www.carbondesignsystem.com/building-blocks/core/components/notification/guidelines) · [CtrlDesk 동명 자료 처리](../../Source/FolderArchive.cs))

신규 설치에는 사용자가 원했던 **날짜별 사본 보관**을 제안한다. 1.6.1의 신규 기본값은 주별 사본이며, 기존 사용자는 명시적으로 바꿀 때까지 선택한 주별·일별, 사본·바로가기 설정을 이어 쓴다. 지난 주별 자료는 주차에서 계속 열고, 특정 회의에서 참조한 도면은 기존 ‘판본 고정’으로 해당 리비전과 쪽을 기록한다. 이후 회의가 다른 날로 옮겨져도 그때 검토한 도면을 다시 여는 경로가 생긴다. Evernote가 회의에서 연결된 노트를 바로 여는 방식과 같은 쓰임이다. ([CtrlDesk 보관 기본값](../../Source/DesktopPreferences.cs) · [회의 판본 고정](../../Source/ProjectDesk.cs) · [Evernote 일정과 자료 연결](https://help.evernote.com/hc/en-us/articles/4401880620051-Link-notes-to-calendar-events))

## 공개 화면에서 가져온 판단과 검증 범위

**SaaS Interface**의 Evernote·Cal.com 미리보기와 **Mobbin**의 Amie·ClickUp 공개 분류에서는 날짜 그리드와 작업 패널을 비교할 제품을 찾았다. Mobbin의 개별 화면은 가입 경계가 있었다. **Refero**에서는 Cron의 공개 스타일 사례를 확인했다. **Muzli**에는 제품과 작가 콘셉트가 섞여 있고, **Kombai**는 템플릿과 디자인 예시를 함께 싣는다. 이 자료에서는 화면의 비율과 시선이 가는 위치를 비교했다. Enter·드래그·저장의 실제 순서는 앞서 인용한 제품 공식 도움말에서 확인했다. ([SaaS Interface](https://saasinterface.com/pages/calendar/) · [Mobbin](https://mobbin.com/explore/web/screens/calendar) · [Refero의 Cron](https://styles.refero.design/style/476184db-a4e6-440b-aa53-27294668361c) · [Muzli](https://muz.li/inspiration/calendar/) · [Kombai](https://kombai.com/gallery/web/calendar/))

**Ant Design**의 주 번호·날짜 셀 예제, **GDWEB**의 한글 정보 전달·가독성 심사 기준, **Cosmos**의 타이포그래피 컬렉션 정보, **Dribbble**의 주간 캘린더 Figma 시안을 대조했다. CtrlDesk에 가져올 판단은 단순하다. 좁은 칸에서는 회의 시각과 제목을 우선하고, 매일 반복되는 장식은 줄이며, 여러 건이 넘칠 때는 ‘외 2건’처럼 숨은 수를 적는다. 달력 높이에 따라 보이는 행사 수를 정하고 나머지 개수를 표시하는 동작은 FullCalendar가 문서화하고 있다. ([Ant Calendar](https://ant.design/components/calendar/) · [GDWEB 심사 기준](https://www.gdweb.co.kr/sub/process.asp) · [Cosmos Typographic Calendar](https://www.cosmos.so/laneywise/typographic-calendar) · [Dribbble 주간 시안](https://dribbble.com/shots/25477842-Calendar-week-view-Untitled-UI) · [FullCalendar 표시 한도](https://fullcalendar.io/docs/dayMaxEvents))

## 실제 PC에서 통과시킬 세 가지

아래 세 항목은 **다음 버전의 합격 기준**이다. 사용자 PC에서 측정한 결과는 아직 없다.

| 상황 | 통과 기준 |
|---|---|
| **첫눈에 확인** | 12월 3일을 기준으로 미완료 할 일 20개를 준비한다. Win+D 직후 클릭·스크롤 없이 49W, 오늘 날짜, 다음 주 화요일 회의의 날짜·시각·제목이 보인다. 125% Windows 배율에서도 11월 30일과 12월 1일의 월 경계를 읽을 수 있다. |
| **한 번만 입력** | 한국어로 입력한 회의는 Enter 한 번에 한 건만 저장된다. 12월 11일 마감인 할 일을 8일로 끌면 작업일만 바뀌고, ‘날짜 지정’으로도 같은 결과가 나온다. 완료 상태가 두 위치에 반영되고 로컬 검색 결과는 한 건이다. |
| **다시 열 수 있는 자료** | 다른 날짜를 선택한 상태에서 8일 칸에 같은 이름의 폴더를 두 번 놓는다. 놓기 전 표시와 실제 저장 범위·방식이 일치하고 완료 결과는 8일 칸에서 보인다. 원본과 첫 보관본이 보존되고, 보관한 두 번째 이름을 그 자리에서 확인해 탐색기로 열 수 있다. 주별 바로가기 설정에서도 같은 절차로 확인한다. |
