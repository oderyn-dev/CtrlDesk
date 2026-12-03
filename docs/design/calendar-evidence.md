# CtrlDesk 달력과 도면 업무 검증 기록

2026년 12월 3일 Windows에서 가상 일정, 고객 회신, 샘플 도면으로 확인한 기록입니다. 최신 설치판은 1.8.5입니다. [Windows 설치 파일](https://github.com/oderyn-dev/CtrlDesk/releases/tag/v1.8.5)

## 달력이 바탕화면에 붙는 과정

CalendarTask 3.33.321.9656의 서명된 설치 파일에서 달력 모듈과 창 배치 모듈을 조사했습니다. 창을 찾는 코드는 먼저 Windows의 `Progman` 아래에 바탕화면 아이콘을 그리는 `SHELLDLL_DefView`가 있는지 확인합니다. 거기서 찾지 못하면 `WorkerW` 창을 차례로 검사합니다. 달력 모듈 안에는 오늘, 월 이름, 주차와 날짜 칸 편집기를 구분하는 인터페이스가 있습니다. 원본의 탐색 순서는 설치 파일에서 확인했고 원본의 실행 중 창 배치는 측정하지 않았습니다. [CalendarTask 공식 사용 안내](https://www.xdiarys.com/) · [Microsoft 창 검색 API](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-findwindowexw)

CtrlDesk는 설치 후 실제 창의 표시 상태와 부모 창을 조사했습니다. 이 PC에서 1.8.5 달력은 `Progman → SHELLDLL_DefView → CtrlDesk`에 있고 화면 크기는 1500 × 1016픽셀이었습니다. 모니터·배율·Windows 셸 구성이 바뀌는 경우에는 배치된 창과 화면상 크기를 함께 확인합니다. [CtrlDesk의 바탕화면 창 배치](https://github.com/oderyn-dev/CtrlDesk/blob/11c2dc029cb9958060f4b4fd38178f383374eab0/Source/DesktopSurface.cs#L51-L99)

## 가상 자료로 재현하고 수정한 동작

| 사용자가 하는 일 | 수정 후 확인한 결과 |
| --- | --- |
| 4월 10일에 ‘매월 말일 본사 보고’ 입력 | 첫 회차는 4월 30일입니다. ‘매월 31일’은 31일이 있는 달에만 나타납니다. 기존에 저장한 월간 반복 일정의 규칙은 유지합니다. |
| 프로젝트 코드와 회신 확인 날짜로 고객 회의 검색 | 회의 제목을 몰라도 결과를 찾을 수 있고, 일치한 회의에 프로젝트와 확인일이 보입니다. |
| 일요일 23시부터 월요일 01시까지 인계한 주를 AI로 정리 | 월요일에 이어진 시간이 자료에 포함됩니다. 미완료 61건 중 60건을 보내면 두 숫자를 표시합니다. |
| Ollama에서 이번 주 일정과 함께 질문 | 서버가 원격 실행을 표시한 모델은 미리보기에 표시됩니다. 확인 전 취소하면 채팅 요청은 0건입니다. 모델 정보를 확인할 수 없는 경우에는 처리 위치를 미확인으로 표시합니다. |
| 도면 본문과 질문을 붙여 넣고 연결 오류 후 재시도 | 모의 HTTP 503이나 사용자 중단 후에도 두 입력이 남습니다. 응답을 기다리는 동안 작성한 다음 초안도 보존합니다. 이어 묻기에서는 포함할 이전 대화 건수를 표시합니다. |

Ollama는 한 서버가 원격 모델 정보를 제공할 수 있습니다. 여기서는 가상 모델과 메모리 수신기로 수신자 표시·미리보기·취소·재시도를 확인했습니다. [Ollama의 모델 정보 구조](https://github.com/ollama/ollama/blob/8ae8acb81afba9c3c67adf08190964eb7d1207ef/api/types.go#L1053-L1062) · [CtrlDesk 문서 검토 회귀검사](https://github.com/oderyn-dev/CtrlDesk/blob/11c2dc029cb9958060f4b4fd38178f383374eab0/Tests/FieldLifeChecks.cs#L525-L569)

![이번 주 범위와 가상 원격 모델, 전송할 일정이 표시된 Windows 창](native-1.8/ai-scope-1.8.4.png)

![서버 오류 후에도 가상 도면 본문과 질문이 남은 문서 검토 창](native-1.8/ai-retry-1.8.4.png)

## 집 PC에서 같은 도면 쪽 열기

1.8.4 설치 파일에서는 가상 회의록을 내보내도 집 PC에 도면 파일이 0개였습니다. 1.8.5에서는 **설정 → 백업·복원**에서 도면을 포함해 ZIP으로 옮길 수 있습니다. 새 PC의 회의에서 R02를 눌러 CtrlDesk 도면 창에 표시된 PDF 12쪽과 시트 표기 E-07을 대조했습니다. 이전 JSON만 갖고 있어도 이력 폴더를 직접 복사해 두면 같은 해시의 도면을 다시 연결합니다.

가상 백업에는 회의와 가족 약속, 후속 할 일, 주별 이력 폴더, 도면 사본, 원본 바로가기를 넣었습니다. 기존 PC의 원본 경로를 사용할 수 없는 상태에서 새 PC에 있는 다른 판본을 보존했고, 두 번 가져와도 사본이 늘지 않았습니다. 손상된 파일은 일정 반영 전에 검출하며, 기록 저장 실패 시 이번 복원에서 만든 사본을 되돌립니다. 바로가기는 바로가기 파일만 옮깁니다. [Joplin 첨부 복원](https://github.com/laurent22/joplin/blob/20301fdae662c52eae22ba6b2f008e83a00fd5bf/packages/lib/services/interop/InteropService_Importer_Raw.ts#L110-L128) · [Thunderbird 가져오기 절차](https://support.mozilla.org/en-US/kb/thunderbird-import)

![복원 전에 표시되는 일정과 파일 개수](native-1.8/portable-preview-1.8.5.png)

![복원한 회의에서 연 R02 가상 도면의 12쪽](native-1.8/portable-page-1.8.5.png)

## 다음 개발에서 통과시킬 작업

| 다음 작업 | 현재 확인한 문제 | 합격 기준 |
| --- | --- | --- |
| 고객 답장과 도면 승인 구분 | ‘아직 검토 중’과 ‘승인합니다’가 모두 회신 대기 목록에서 빠집니다. 출도가 가능한지는 별도로 추적해야 합니다. | 접수 답장은 ‘판정 대기’로 남고, 담당자가 승인·수정 요청·재개를 결정할 때마다 날짜와 이력을 남깁니다. |
| 오래된 회의와 다음 해 반복 일정 조회 | 2025~2028년에 걸친 월요일 회의가 조회 시점 앞 120일·뒤 400일 범위를 벗어나면 사라졌습니다. | 2026년 4월과 2028년 2월로 직접 이동해도 해당 월요일이 각각 한 번씩 보입니다. |
| 업무용 AI의 구독 달력 선택 | 가족 달력에서 가져온 일정의 제목만으로는 업무·생활 구분이 모호할 수 있습니다. | 구독 달력별 허용 범위가 업무 검색, 일정 첨부, 바쁜 시간 표시에서 일관되게 적용됩니다. |

첨부까지 복원하는 절차는 Joplin에서 실제 파일을 다시 연결하는 코드와 중복 가져오기 사례를 살폈습니다. 고객 회신 흐름은 Bluebeam의 마크업 목록·답글·상태를, PDF 쪽 열기는 SumatraPDF의 페이지 검사를 참고했습니다. 달력 드래그를 취소하거나 반복 회차 하나를 옮기는 조건은 Nextcloud의 저장·복구 코드와 사용자 제보에서 가져왔습니다. [Joplin 첨부 복원](https://github.com/laurent22/joplin/blob/20301fdae662c52eae22ba6b2f008e83a00fd5bf/packages/lib/services/interop/InteropService_Importer_Raw.ts#L110-L128) · [Joplin 중복 가져오기 이슈](https://github.com/laurent22/joplin/issues/14791) · [Bluebeam 마크업 목록](https://support.bluebeam.com/user-manual/menus/window/markups-list.html) · [SumatraPDF 페이지 이동](https://github.com/sumatrapdfreader/sumatrapdf/blob/425100b9d040426f2c71ef4cccdf3907707fc021/src/SumatraPDF.cpp#L15189-L15203) · [Nextcloud 일정 이동 처리](https://github.com/nextcloud/calendar/blob/a4f762088b6658c9e9874fd294e29f33cfa6c8ce/src/fullcalendar/interaction/eventDrop.js#L84-L110) · [반복 일정 이동 이슈](https://github.com/nextcloud/calendar/issues/8360)
