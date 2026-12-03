# CtrlDesk 달력과 도면 업무 검증 기록

2026년 12월 3일 Windows에서 가상 일정, 고객 회신, 샘플 도면으로 확인한 기록입니다. 최신 설치판은 1.8.20입니다. [설치 파일](https://github.com/oderyn-dev/CtrlDesk/releases/tag/v1.8.20)

## 휴대폰에서 회의를 기록하고 명함을 찾기

Android 가상 기기의 시스템 사진 선택기로 한국어 명함 사진을 열었다. 이름, 회사, 직책, 전화번호, 이메일을 저장하고 목록에서 다시 찾았다. 실제 글자 인식 결과가 `card @example.test`로 나뉘는 경우를 재현해 이메일 입력칸에 `card@example.test`가 들어가게 수정했다. iPad 시뮬레이터에서 시스템 사진 선택기와 Apple Vision으로 별도 가상 명함의 다섯 항목을 대조했다. 촬영·확인 순서는 리멤버의 등록 흐름을 참고했다. [Android 저장 화면](../../android/screenshots/business-card.png) · [iPad 인식 결과](native-1.8/ipad-card-review.png) · [리멤버 명함 등록](https://support.rememberapp.co.kr/hc/ko/articles/360015105894-명함-촬영하여-등록하기)

회의 화면에서는 진행 중인 발화와 저장한 원문을 구분하고, 주요 논의와 후속 항목을 분리해 읽을 수 있다. Android 에뮬레이터에서 녹음·재생·수정·권한 거절을 확인했다. 한국어 합성 음성과 모의 인식기를 이용한 전사 경로 검사는 실제 현장 음성의 정확도 측정과 구분해 기록했다. [Android 회의 기록 화면](../../android/screenshots/meeting-record.png) · [iPad 주요 논의·결정·후속 작업 화면](native-1.8/ipad-meeting-summary.png) · [Google Meet의 회의 정리](https://support.google.com/meet/answer/14754931) · [Android 오디오 입력](https://developer.android.com/reference/android/speech/RecognizerIntent#EXTRA_AUDIO_SOURCE) · [Apple 실시간 음성 인식](https://developer.apple.com/documentation/speech/recognizing-speech-in-live-audio)

동일 PC의 두 테스트 주소 사이에서 1.8.19에 등록한 두 기기를 1.8.20으로 이어 연결했다. 주소를 바꿔도 원래 인증서와 전송 대기 중인 메모가 유지됐다. 한 기기의 등록을 취소한 후에도 다른 기기는 자기 메모를 열었다. 실제 설치 PC에서도 1.8.20 달력이 바탕화면 계층에 표시됐고, 설치 전후 사용자 일정과 AI 설정 파일이 바이트 단위로 같았다. [Windows 기기 연결 검증](device-sync.md)

## 달력이 바탕화면에 붙는 과정

CalendarTask 3.33.321.9656의 서명된 설치 파일에서 달력 모듈과 창 배치 모듈을 조사했습니다. 창을 찾는 코드는 먼저 Windows의 `Progman` 아래에 바탕화면 아이콘을 그리는 `SHELLDLL_DefView`가 있는지 확인합니다. 거기서 찾지 못하면 `WorkerW` 창을 차례로 검사합니다. 달력 모듈 안에는 오늘, 월 이름, 주차와 날짜 칸 편집기를 구분하는 인터페이스가 있습니다. 원본의 탐색 순서는 설치 파일에서 확인했고 원본의 실행 중 창 배치는 측정하지 않았습니다. [CalendarTask 공식 사용 안내](https://www.xdiarys.com/) · [Microsoft 창 검색 API](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-findwindowexw)

CtrlDesk는 설치 후 실제 창의 표시 상태와 부모 창을 조사했습니다. 이 PC에서 1.8.5 달력은 `Progman → SHELLDLL_DefView → CtrlDesk`에 있고 화면 크기는 1500 × 1016픽셀이었습니다. 모니터·배율·Windows 셸 구성이 바뀌는 경우에는 배치된 창과 화면상 크기를 함께 확인합니다. [CtrlDesk의 바탕화면 창 배치](https://github.com/oderyn-dev/CtrlDesk/blob/11c2dc029cb9958060f4b4fd38178f383374eab0/Source/DesktopSurface.cs#L51-L99)

## 가상 자료로 재현하고 수정한 동작

| 사용자가 하는 일 | 수정 후 확인한 결과 |
| --- | --- |
| 4월 10일에 ‘매월 말일 본사 보고’ 입력 | 첫 회차는 4월 30일입니다. ‘매월 31일’은 31일이 있는 달에만 나타납니다. 기존에 저장한 월간 반복 일정의 규칙은 유지합니다. |
| 프로젝트 코드와 회신 확인 날짜로 고객 회의 검색 | 회의 제목을 몰라도 결과를 찾을 수 있고, 일치한 회의에 프로젝트와 확인일이 보입니다. |
| 일요일 23시부터 월요일 01시까지 인계한 주를 AI로 정리 | 월요일에 이어진 시간이 자료에 포함됩니다. 미완료 61건 중 60건을 보내면 두 숫자를 표시합니다. |
| 이전 버전에서 로컬 AI를 쓰던 설정으로 시작 | 검색창에 ‘내 업무’가 표시됩니다. 도면 번호를 쓰고 Enter를 누르면 이 PC의 자료를 검색합니다. 사용자가 GPT를 고르면 검색창이 ‘GPT 질문’으로 바뀌고 다음 실행에도 선택이 유지됩니다. |
| 도면 본문과 질문을 붙여 넣고 연결 오류 후 재시도 | 모의 HTTP 503이나 사용자 중단 후에도 두 입력이 남습니다. 응답을 기다리는 동안 작성한 다음 초안도 보존합니다. 이어 묻기에서는 포함할 이전 대화 건수를 표시합니다. |

연결 설정과 대화창에는 Claude·GPT·Gemini가 표시됩니다. 각 서비스를 가상 응답기에 연결해 실제 Windows 창에서 질문, 취소, 전송 오류, 재시도를 확인했습니다. 이번 주 일정을 GPT에 붙이면 받을 서비스와 모델, 보낼 일정이 미리보기에 표시됩니다. 가족 약속은 업무용 미리보기에서 제외됩니다. [AI 연결과 업그레이드 검증 코드](https://github.com/oderyn-dev/CtrlDesk/blob/v1.8.6/Tests/FieldLifeChecks.cs)

![이번 주 일정을 GPT로 보내기 전에 확인하는 화면](native-1.8/ai-scope-1.8.6.png)

![서비스 오류 후 가상 도면과 질문이 남은 문서 검토 화면](native-1.8/ai-retry-1.8.6.png)

## 집 PC에서 같은 도면 쪽 열기

1.8.4 설치 파일에서는 가상 회의록을 내보내도 집 PC에 도면 파일이 0개였습니다. 1.8.5에서는 **설정 → 백업·복원**에서 도면을 포함해 ZIP으로 옮길 수 있습니다. 새 PC의 회의에서 R02를 눌러 CtrlDesk 도면 창에 표시된 PDF 12쪽과 시트 표기 E-07을 대조했습니다. 이전 JSON만 갖고 있어도 이력 폴더를 직접 복사해 두면 같은 해시의 도면을 다시 연결합니다.

가상 백업에는 회의와 가족 약속, 후속 할 일, 주별 이력 폴더, 도면 사본, 원본 바로가기를 넣었습니다. 기존 PC의 원본 경로를 사용할 수 없는 상태에서 새 PC에 있는 다른 판본을 보존했고, 두 번 가져와도 사본이 늘지 않았습니다. 손상된 파일은 일정 반영 전에 검출하며, 기록 저장 실패 시 이번 복원에서 만든 사본을 되돌립니다. 바로가기는 바로가기 파일만 옮깁니다. [Joplin 첨부 복원](https://github.com/laurent22/joplin/blob/20301fdae662c52eae22ba6b2f008e83a00fd5bf/packages/lib/services/interop/InteropService_Importer_Raw.ts#L110-L128) · [Thunderbird 가져오기 절차](https://support.mozilla.org/en-US/kb/thunderbird-import)

![복원 전에 표시되는 일정과 파일 개수](native-1.8/portable-preview-1.8.5.png)

![복원한 회의에서 연 R02 가상 도면의 12쪽](native-1.8/portable-page-1.8.5.png)

## 선택한 회의 문장을 다른 기기에 보내기

가상 회의록의 결정 사항에서 `R03 승인`만 선택해 **선택한 글 보내기**를 눌렀습니다. 둘째 기기를 골라 보낸 뒤 해당 기기에서 여섯 글자만 받았고, 안건과 후속 할 일의 초안은 그대로 남았습니다. 같은 PC의 Windows TLS 수신기와 Android 11 에뮬레이터를 연결해 PC에서 보낸 회의 메모를 복사하고 Android 공유 메뉴로 돌려보낸 메모가 Windows에 한 번 들어오는 것도 확인했습니다. 등록할 때 틀린 인증서, 연결 해제, 오프라인 중 추가한 작업의 재전송도 가상 데이터로 검사했습니다. Android 8.0과 11 에뮬레이터에서 계측했고, 최소 지원 버전인 Android 8.0에서 최종 서명 APK를 새로 설치해 실행했습니다. [Linux 호스팅 Android 에뮬레이터 검증](https://github.com/oderyn-dev/CtrlDesk/actions/runs/47114719382) [Windows 연결 절차와 프로토콜](device-sync.md) · [Android 실제 화면](../../android/README.md)

여러 줄을 편집하는 입력칸에 계산기용 256자 제한이 걸려 있었습니다. 입력칸을 넓혀 4,000자까지 편집·전송할 수 있게 했고, 초과해도 입력한 문장이 남도록 검증했습니다.

![받을 기기와 선택한 문장만 표시한 Windows 전송창](native-1.8/selected-meeting-text.png)

iPad 시뮬레이터에서 가상 PC 등록 링크를 입력하고 실제 TLS로 달력을 받았습니다. 앱을 종료하고 다시 열어 오전 9시 30분 설계 검토와 오후 2시 도면 회신, 당일 할 일을 확인했습니다. 가상 PC의 회의 문장을 iPad에서 받았고, iPad에서 보낸 본문도 가상 PC의 수신 기록과 일치했습니다. 앱을 종료한 상태에서 시스템 등록 링크를 열자 받을 PC를 확인하는 화면이 나타났습니다. macOS 15에서는 일반 앱 아래의 월간 패널, 날짜 열기와 위치 복원을 확인했습니다.

![가상 설계 검토와 오늘 할 일이 표시된 iPad](native-1.8/ipad-calendar-1.8.19.png)

TimeTree의 월간 위젯에서 날짜를 골라 들어가는 방식과 Notion Calendar의 모바일 위젯을 참고해 홈에서는 제목과 날짜를 읽고 한 번 눌러 날짜별 업무를 여는 구성을 택했습니다. 같은 업무 일정이 PC, 휴대폰과 태블릿에 이어지고 전체 회의록 중 보낼 문장은 사용자가 선택합니다. [TimeTree 홈 위젯 안내](https://support.timetreeapp.com/hc/en-us/articles/205260849-How-to-display-a-calendar-on-the-Android-home-screen-widget) · [Notion Calendar 앱 안내](https://www.notion.com/help/notion-calendar-apps) · [듀모니 공식 iPad 화면](https://apps.apple.com/kr/app/id6809821165?platform=ipad)

## 반복 회의를 수정하기 전에 확인하는 날짜

12월 11일 금요일 회의를 10일 목요일로 따로 옮긴 뒤, 18일 회의의 날짜 칸을 오른쪽 클릭해 **일정 수정**을 열었습니다. 1.8.18에서는 날짜 메뉴의 수정으로 회의록이 열렸고, 350 × 365 창에서는 적용 범위를 스크롤해야 했습니다. 1.8.19에서는 저장·삭제 앞에서 범위와 실제 날짜를 확인할 수 있습니다. 25일 회차를 제외한 예시에서 ‘이번 회차와 이후’는 12월 18일, 1월 1일, 1월 8일을 표시했습니다. 삭제 확인에도 같은 날짜가 나옵니다.

![12월 25일이 제외되고 다음 해 1월 회차가 표시되는 좁은 편집창](native-1.8/repeat-scope-1.8.19.png)

옛 회차 바로가기로 제외한 회의가 다시 생기는 경우를 막았습니다. 세 범위를 각각 수정·삭제·복구한 뒤, 따로 옮긴 회의의 회의록, 도면, 후속 할 일이 같은 회의에 남는지 확인했습니다. Microsoft의 반복 편집 선택과 Google의 원래 회차 날짜, Nextcloud의 반복 수정·예외 처리에서 범위와 예외를 대조했습니다. [Outlook 반복 일정 편집](https://support.microsoft.com/en-us/outlook/calendar/change-an-appointment-meeting-or-event-in-outlook) · [Google Calendar 반복과 예외](https://developers.google.com/workspace/calendar/api/guides/recurringevents) · [Nextcloud 반복 변경 처리](https://github.com/nextcloud/calendar/blob/a4f762088b6658c9e9874fd294e29f33cfa6c8ce/src/store/calendarObjectInstance.js#L1553-L1582)

## 박닌에서 서울 본사와 30분 회의 잡기

1.8.17 설치판의 날짜 메뉴에서 가상 고객 회의와 가족 약속을 열어 보았습니다. 빈 시간 찾기는 할 일의 1시간·2시간 작업 배치에만 있었고, 다른 사람에게 제안할 시간을 쓰려면 두 도시의 시각을 직접 맞춰야 했습니다. 1.8.18에서 날짜 칸을 오른쪽 클릭하고 **30분 회의 후보…**를 선택하면 그 날짜부터 7일 동안 박닌과 서울 모두 근무 중인 시간을 보여 줍니다. 날짜별로 이른 시간, 중간 시간, 늦은 시간부터 표시합니다. **모든 시간 보기**를 누르면 나머지도 고를 수 있습니다.

베트남과 한국 각각의 근무일·점심·종료 시각, 내장된 2026·2027년 공휴일, 사용자가 지정한 휴무·근무 예외를 적용합니다. 해당 국가에 설정한 근무지가 없으면 현지 월~금 08:30–17:30, 점심 12:00–13:00을 사용합니다. 업무 보기에 숨긴 가족 약속과 전날 밤부터 이어진 일정도 겹침을 검사합니다. CtrlDesk가 읽은 일정으로 후보를 만들며, 상대방의 참석 가능 여부는 별도로 확인합니다.

가상 달력에 일요일 밤부터 월요일 09:15까지 이어지는 약속을 넣었습니다. 첫 후보는 박닌 월요일 09:30–10:00, 서울 월요일 11:30–12:00이었습니다. 서로 다른 날짜의 후보를 선택한 뒤 새 회의를 추가하자 겹친 선택이 목록에서 사라졌습니다. 복사 직전에도 다시 계산해 변경 사실을 보여 주며, 먼저 복사한 문구는 사용자가 남은 선택을 확인할 때까지 유지됩니다. 서울 기준 회의와 절대 시각이 있는 ICS 일정을 베트남·한국·UTC 시계에서 확인했습니다. 320픽셀 너비, 후보가 없는 주, Space 선택, 복사 명령, Esc 취소, 클립보드 사용 중 오류도 검사했습니다. 복사 내용은 개인 클립보드와 분리한 테스트 수신기로 대조했습니다. [회의 후보 검사](../../Tests/MeetingOptionsChecks.cs)

Gmail에서 날짜를 여럿 골라 가능한 시간을 제안하는 흐름과 Outlook의 일정 투표에서 근무시간을 반영하는 동작을 참고했습니다. Cal.com 공개 구현에서는 필수 참석자의 가능한 구간을 교집합으로 계산합니다. CtrlDesk는 여기에 두 근무지의 시간표와 로컬 일정의 점유 시간을 적용했습니다. [Gmail의 시간 제안](https://support.google.com/mail/answer/16864784?hl=en) · [Outlook 일정 투표](https://support.microsoft.com/en-au/outlook/create-a-scheduling-poll-in-outlook-for-windows) · [Cal.com 가용 구간 계산](https://github.com/calcom/cal.com/blob/ae027bb70e694e2d2c44569f398d6cbcee0389b1/packages/features/availability/lib/getAggregatedAvailability/getAggregatedAvailability.ts#L42-L73)

개인판 900개·공개판 878개 기능 검사, 배포본별 설치 검사 11개와 Explorer 바탕화면 조작 검사 41개가 통과했습니다. 양쪽 설치 파일에 포함된 실행 파일과 이 PC에 설치한 파일에서 날짜 메뉴, 복수 선택, 일정 변경 뒤 재확인까지 같은 가상 자료로 검사했습니다. 바탕화면 바로가기의 대상은 1.8.18.0이며 달력은 Explorer 아래에서 1500 × 1016픽셀로 다시 열렸습니다.

![가상 일정으로 두 도시의 날짜와 시간을 선택한 Windows 회의 후보 창](native-1.8/meeting-options-1.8.18.png)

## 회의에 고정한 도면을 옮겼을 때

가상 회의에서 R02 도면의 시트 E-07, PDF 12쪽을 고정했습니다. 그 파일을 탐색기에서 옮기고 원래 위치에 이름이 같은 R03을 두었습니다. 1.8.16 설치판의 회의 자료 버튼을 눌렀더니 파일이 없거나 판본이 다르다는 문구에서 작업이 끝났습니다.

1.8.17에서는 정상 도면을 한 번 누르면 지정한 쪽이 열립니다. 기록된 파일이 사라졌거나 내용이 바뀌면 보관 이력에서 같은 이름의 후보를 찾고, 회의 때 저장한 SHA-256과 내용이 같은 파일을 보여 줍니다. 같은 사본이 두 곳에 있으면 연결할 위치를 고릅니다. 다른 폴더로 옮겼으면 **폴더 선택…**, 이름까지 바꿨으면 **파일 선택…**으로 지정합니다. 외부에서 선택한 파일은 회의의 이력 폴더에 복사해 다음 백업에 포함합니다.

| 실제로 해 본 작업 | 확인한 결과 |
| --- | --- |
| R02 두 개, 동명 R03 한 개, 읽기 권한이 없는 폴더와 잠긴 파일을 둠 | 동일한 두 사본의 경로가 나왔습니다. 다른 판본과 읽기 실패 개수를 따로 표시했습니다. |
| 연결 창에서 회신을 저장하지 않고 Esc로 나감 | 기존 도면 위치와 회의 창의 입력 내용이 유지됐습니다. |
| 미리 본 파일을 R03으로 바꾼 뒤 연결 | 다시 검사해 변경된 파일을 거절했습니다. R02를 선택하고 Enter를 누르면 PDF 12쪽의 E-07 표기가 열렸습니다. |
| 외부에서 이름을 바꾼 도면을 선택한 뒤 회사·집 사이 ZIP 복원 | 선택한 도면이 이력에 보관됐고, 다른 PC를 나타내는 폴더에서도 이전 검토 기록에서 같은 판본과 쪽을 열었습니다. 외부 원본 옆의 다른 파일은 ZIP에 들어가지 않았습니다. |

Zotero는 끊어진 첨부에서 새 위치를 지정할 수 있고, 구현에서는 가장 가까운 기존 디렉터리에서 선택기를 엽니다. InDesign은 누락된 링크와 바뀐 파일을 구분합니다. CtrlDesk에서는 두 경우 모두 사용자가 보려던 **회의 당시 내용**과 일치해야 연결됩니다. [Zotero 첨부 복원 안내](https://www.zotero.org/support/kb/missing_linked_file) · [Zotero 파일 선택 구현](https://github.com/zotero/zotero/blob/14c988cdff07efa7a2d09eb0b5ca4a0317d0c381/chrome/content/zotero/zoteroPane.js#L6725-L6775) · [InDesign 링크 복원](https://helpx.adobe.com/indesign/desktop/add-graphics-and-media/manage-links/update-restore-replace-links.html) · [CtrlDesk 재연결 검사](../../Tests/DrawingRelinkChecks.cs)

두 배포본과 이 PC에 설치한 1.8.17 실행 파일에서 각각 가상 회의의 자료 버튼을 눌러 확인했습니다. 재연결 전용 검사 34개를 포함해 개인판 870개·공개판 848개를 통과했고 설치 검사와 Explorer 입력 검사도 두 배포본에서 각각 11개·41개를 통과했습니다. 업데이트 전후 실제 일정과 AI 연결 파일의 해시가 일치했습니다.

![동명인 R03을 제외하고 R02가 있는 두 폴더를 표시한 370픽셀 너비의 재연결 창](native-1.8/drawing-relink-1.8.17.png)

![연결한 R02 도면의 실제 12쪽과 인쇄된 시트 E-07](native-1.8/relinked-drawing-1.8.17.png)

## 저장된 일정 파일이 손상됐을 때

1.8.15 설치판에서 가상 고객 회의와 가족 약속, 할 일, 회의록을 저장하고 일정 파일의 끝을 잘라 냈습니다. 다시 시작하면 읽기 오류가 났고 복구할 사본이 없었습니다.

1.8.16은 일정을 저장할 때 현재 Windows 계정으로 암호화한 사본을 남깁니다. 최근에 저장한 7일에서 하루 최대 두 시점을 보관합니다. 파일이 손상되거나 사라지면 달력 오른쪽의 **정상 사본 보기…**에서 PC 현지 저장 시각과 항목 수를 보고 고릅니다. 업무·생활 보기에서는 해당 범위의 개수만 나오며, 복구를 실행하면 선택한 시점의 전체 달력이 열립니다. 회사·집 사이에서 옮길 때는 설정의 ZIP 백업을 사용합니다.

| 가상 사용자에게 일어난 일 | 확인한 결과 |
| --- | --- |
| 사본을 열어 보고 Esc로 나옴 | 손상 파일과 다른 날에 저장한 사본의 바이트가 유지됐습니다. |
| 회의록을 쓰기 전과 쓴 후의 사본이 있음 | 저장 시각과 회의록 수로 골랐습니다. 마지막 사본으로 복구한 뒤 다시 실행해 회의 결정, 가족 약속, 할 일을 확인했습니다. |
| 시점 선택 후 원본을 잠그거나 다른 창에서 먼저 고침 | 잠금 해제 후 재시도할 수 있었습니다. 다른 창에서 먼저 정상 파일을 저장하면 해당 버전을 다시 읽었습니다. |
| 임시 파일만 남은 중단, 읽을 수 없는 사본, 복구 공간 쓰기 실패 | 중단된 파일은 후보에서 빠졌고 다른 정상 사본을 선택할 수 있었습니다. 사본을 저장할 수 없는 경우에도 저장에 성공한 일정은 다시 열렸습니다. |

Office의 문서 복구 창은 시각으로 사본을 구별합니다. Firefox의 북마크 복원 목록과 소스에서는 날짜·개수 표시와 최근 사본 보관 방식을 확인했습니다. CtrlDesk는 이 정보를 일정 파일에 문제가 생긴 경우에 표시합니다. [Microsoft 문서 복구](https://support.microsoft.com/en-us/office/collab-files/recover-your-microsoft-365-files) · [Firefox 복원 안내](https://support.mozilla.org/en-US/kb/restore-bookmarks-from-backup-or-move-them) · [Firefox 사본 관리 코드](https://github.com/mozilla-firefox/firefox/blob/6c29f9325952064d1f8beba831860f68c3108f29/toolkit/components/places/PlacesBackups.sys.mjs#L413-L491) · [CtrlDesk 복구 검사](../../Tests/PlannerRecoveryChecks.cs)

가상 사용자 폴더는 1.8.15 실행 파일로 만들었습니다. 1.8.16 개인판·공개판 실행 파일로 각각 읽어 정상 내용과 원본을 대조했고, 이 PC에 설치한 실행 파일로도 같은 절차를 통과했습니다. 복구 검사 39개를 포함해 개인판 836개, 공개판 814개를 통과했습니다. 각 배포본의 설치·업데이트·제거 검사 11개와 Explorer 키 입력 검사 41개도 통과했습니다.

![업무 보기에서 정상 사본 두 개의 시각과 일정·할 일·회의록 수를 확인하는 복구 창](native-1.8/recovery-1.8.16.png)

## 서울 자정 회의를 박닌에서 입력하기

서울의 12월 8일 00:30 고객 회의는 박닌에서 **12월 7일 22:30**이다. 1.8.14 설치판에 가상 회의를 입력했을 때 8일 00:30에 저장됐고 7일 달력은 비어 있었다. 1.8.15에서는 8일 날짜 칸에 `[서울] 00:30 고객 회의`를 입력하면 달력 아래에 두 도시의 날짜와 요일이 나온다. 박닌 PC에서 Enter를 누르면 7일 칸으로 이동해 저장된 회의를 보여 준다.

![12월 8일 칸에서 입력하는 동안 아래에 서울 8일과 박닌 7일이 표시된 달력](native-1.8/zone-inline-1.8.15.png)

일정 수정 창에서 시각을 입력하면 **PC 현지 시각·서울·박닌**을 선택할 수 있다. 서울 일정은 서울 날짜로 다시 열리고, 회의록 Excel의 날짜와 파일 이름도 그 날짜를 따른다. 한국과 베트남 시각은 회의록의 시간 칸에서 함께 확인할 수 있다. 종일 일정과 시간대를 지정하기 전에 만든 일정은 기존 날짜 규칙을 사용한다.

![일정 수정 창에서 서울 8일 00:30과 박닌 7일 22:30을 비교하는 모습](native-1.8/zone-editor-1.8.15.png)

| 가상 자료로 해 본 일 | 확인한 결과 |
| --- | --- |
| 박닌에서 22:20에 알림을 10분 미룬 뒤 서울 시계로 재시작 | 같은 회의가 서울 00:30에 한 번 다시 울렸다. |
| 서울 매주 화요일 09:00 도면 회의를 뉴욕에서 열기 | 뉴욕의 서머타임 전후에 월요일 19:00에서 20:00으로 바뀌고 서울 09:00과 회차 ID가 유지됐다. |
| 화면에 월요일로 보이는 화요일 회차를 이틀 옮긴 뒤 되돌리기 | 해당 회차의 회의록이 함께 이동하고 복구됐다. 이전 회차는 같은 날짜에 남았다. |
| 쓰기를 잠근 일정 파일, 345픽셀 수정 창, 회사·집 간 백업 | 실패한 편집은 창에 남았고, 백업을 다시 불러오자 동일한 순간의 회의가 한 번만 나타났다. |

시간대 변경은 실제 Windows 달력 창과 알림 코드에 검사용 현지 시계와 시간대를 공급해 재현했다. Explorer 바탕화면에 붙인 가상 달력에는 F2와 Enter 키 메시지를 보내 양국 날짜 미리보기와 저장 후 날짜 포커스까지 확인했다. 두 배포본 모두 Explorer 검사 41개를 통과했다. [시간대 회귀 검사](../../Tests/AppointmentZoneChecks.cs) · [바탕화면 키 입력 검사](../../Tests/CalendarKeysChecks.cs)

이 배포본에서 전체 프로그램 검사 775개와 설치·업데이트·제거 검사 11개가 통과했다.

Google Calendar는 일정을 작성할 때 그 일정의 시간대를 정할 수 있다. iCal.NET은 날짜와 현지 시각에 시간대 ID를 붙이고 해당 지역의 규칙으로 순간을 구한다. CtrlDesk는 반복 기준일과 회의록을 원래 지역 날짜에 연결하고, 달력 칸은 PC에서 보이는 날짜로 정한다. [Google Calendar 시간대 안내](https://support.google.com/calendar/answer/37064?hl=en) · [iCal.NET 시간대 변환 코드](https://github.com/ical-org/ical.net/blob/b227bb5decfd7ae3f497971c2c2369dcf1a8a022/Ical.Net/DataTypes/CalDateTime.cs#L350-L365) · [iCalendar 날짜와 시간](https://www.rfc-editor.org/rfc/rfc5545#section-3.3.5)

## 회의를 끌어 옮기기 전에 확인하는 시간

12월 31일의 09:30~10:30 고객 회의를 1월 4일로 끌었습니다. 그날 10:00~11:00 가족 약속이 있는 상태에서 1.8.13 설치판은 `1월 4일 · 일정 이동`만 표시했습니다. 1.8.14는 날짜 칸과 달력 아래에 **겹침 10:00–10:30**을 표시합니다. 그대로 놓으면 옮겨지고 Esc를 누르면 원래 자리에 남습니다. 업무·생활 보기에서 감춘 일정의 제목과 장소는 미리 보기에 들어가지 않습니다.

![1월 4일 날짜 칸과 달력 하단에 10:00~10:30 겹침이 표시된 가상 Windows 달력](native-1.8/drag-preview-1.8.14.png)

- 반복 회의를 끌면 **이번 회차**가 표시됩니다. 옮긴 회차에서 회의록과 후속 할 일을 다시 열었고, 앞뒤 회의는 원래 날짜에 남았습니다. 되돌리기를 누르면 회의록도 원래 회차로 돌아옵니다.
- 회의 끝과 다음 일정의 시작이 같으면 겹침 표시가 사라집니다. 자정을 넘기는 회의는 다음 날짜까지 비교합니다. 화면의 마지막 칸을 넘는 시간도 포함합니다.
- Windows 창에 드래그 진입·이동·놓기와 Esc 이벤트를 전달했습니다. 쓰기를 잠근 파일, 취소 직후의 놓기, 보기 변경, 840픽셀 창, 폴더 사본·바로가기와 할 일의 작업일 지정도 확인했습니다. 검사는 격리된 일정 파일을 사용했습니다. [검사 코드](../../Tests/CalendarDragChecks.cs)

이 배포본에서 전체 프로그램 검사 739개와 설치·업데이트·제거 검사 11개가 통과했습니다.

FullCalendar는 옮기는 일정과 기존 일정의 교차 여부를 판단합니다. Nextcloud Calendar는 저장 중 오류가 나면 놓기 직전 상태로 되돌립니다. CtrlDesk에서는 놓기 전 두 시간대의 교집합을 보여 주고, 저장에 성공한 뒤 선택 날짜를 바꾸도록 했습니다. [FullCalendar의 겹침 판정](https://fullcalendar.io/docs/eventOverlap) · [Nextcloud의 일정 이동 처리](https://github.com/nextcloud/calendar/blob/a4f762088b6658c9e9874fd294e29f33cfa6c8ce/src/fullcalendar/interaction/eventDrop.js#L84-L110)

## 키보드로 새해 첫 회의 적기

1.8.12 설치본에서 2026년 12월 31일을 선택하고 →를 눌렀을 때 선택 날짜가 움직이지 않았습니다. 12월 월간 보기의 날짜 칸 35개가 모두 Tab 정지점이었고, F2 입력을 Esc로 닫으면 날짜 칸에서 포커스가 빠졌습니다.

1.8.13에서는 **Tab으로 선택 날짜에 진입 → 방향키로 이동 → F2로 한 줄 입력 → Enter로 저장**합니다. ←·→는 하루, ↑·↓는 일주일씩 이동합니다. Home·End는 같은 주 월요일·일요일, Page Up·Page Down은 전월·다음 달로 갑니다. 날짜에서 Enter를 누르면 그날 상세가 열립니다. 달력 아래에는 선택한 날의 첫 일정 시각과 제목이 보여 좁은 칸의 글자도 읽을 수 있습니다.

![키보드로 저장한 2027년 1월 1일 고객 회의, 선택 칸 테두리와 하단의 시각·제목](native-1.8/calendar-keyboard-1.8.13.png)

| 검증한 흐름 | 결과 |
| --- | --- |
| 연말·윤년 이동 | 월간 보기에서 →로 2027년 1월을 열었습니다. 앞뒤 2주 보기에서는 이미 보이는 주가 제자리에 있었고, 마지막 칸을 넘을 때 범위가 바뀌었습니다. 2028년 1월 31일에서 Page Down으로 2월 29일에 도착했습니다. |
| 한글 입력과 취소 | WPF에 한글 조합 시작·갱신·확정·취소 이벤트를 전달했습니다. 글자를 조합하는 동안 Enter·Esc는 회의를 저장하거나 초안을 닫지 않았습니다. 입력란에서 ←는 글자 사이로 이동했고, 확정 후 Enter를 누르면 09:30 고객 회의 한 건이 저장됐습니다. |
| 좁은 창과 저장 실패 | 640픽셀 창에서 저장 파일을 잠그자 달력 아래에 오류가 표시됐습니다. 초안과 입력 위치가 남아 잠금을 푼 뒤 같은 칸에서 저장할 수 있었습니다. |
| Windows 바탕화면 | Explorer의 바탕화면 아이콘 뷰 아래에 격리한 달력을 붙였습니다. 입력을 닫은 뒤 Windows 포커스가 달력 창으로 돌아왔고, 해당 창에 전달한 ←·F2·Esc·→ 키 메시지가 차례로 작동했습니다. 화면과 입력 파일은 가상 자료를 사용했습니다. |

W3C 날짜 선택 예제는 날짜 격자에서 한 날짜만 Tab으로 진입하게 합니다. Microsoft WPF 달력은 방향키별 처리와 새 날짜 포커스를 분리합니다. CtrlDesk는 날짜 칸과 한글 입력창의 키 처리를 분리하고, Explorer에 붙은 달력으로 Windows 입력 포커스까지 돌려주는 동작을 추가했습니다. [W3C 키보드 조작 예제](https://www.w3.org/WAI/ARIA/apg/patterns/dialog-modal/examples/datepicker-dialog/#kbd_label) · [Microsoft WPF 달력 키 처리](https://github.com/dotnet/wpf/blob/1154c804c9e875020f28c5dd965022b935f55544/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Controls/Calendar.cs#L1253) · [Windows 키보드 포커스](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setfocus) · [가상 달력 검사](../../Tests/CalendarKeysChecks.cs)

## 예전 현장 배정 기록 정리

1.8.11 설치본에 가상의 작업자와 09:15 현장 방문 일정을 넣고 백업했습니다. 일정 화면에는 배정 항목이 없었지만 백업 JSON에는 작업자 이름이 있었습니다. 1.8.12로 같은 자료를 열면 제목·시각·메모는 일반 일정으로 읽히고, 새로 저장하거나 백업할 때 작업자 필드는 빠집니다. 숫자와 이름으로 저장된 예전 분류를 모두 검사했습니다. 이미 보관한 백업 원본은 직접 수정하지 않습니다. [호환성 검사](../../Tests/WorkspaceChecks.cs)

## 근무지 시간으로 비는 한 시간 찾기

**설정 → 생활·출장 → 근무시간**에서 기본 근무지와 출장지의 요일·출퇴근·점심을 정합니다. **날짜별 근무·휴무**에서 특정 토요일만 근무하거나 평일 하루를 쉴 수 있습니다. 해당 지역의 시각으로 입력하며 달력과 아침 요약은 PC 시각으로 결과를 표시합니다. 출장지는 같은 설정의 도시와 출장 마지막 날을 사용합니다. 별도 위치 권한을 요청하지 않습니다.

| 가상 일정 | Windows에서 확인한 결과 |
| --- | --- |
| 박닌 점심 11:00~12:00, 서울 고객 회의 14:00~14:45 | 박닌에서 12:45에 회의가 끝납니다. 30분 단위로 오른쪽 할 일과 아침 요약이 모두 13:00을 제안했습니다. 1시간을 잡은 뒤 다음 2시간은 14:00에 시작했습니다. |
| 휴무 월요일, 서울 출장 마지막 날인 토요일만 09:00 근무 | 월요일 아침 요약에서 빈 시간 안내가 사라졌습니다. 토요일은 박닌 PC의 07:00부터 가능했고, 출장 종료 뒤 기본 지역의 월요일 07:30으로 돌아갔습니다. |
| 생활 보기에서 고객사 일정 숨김 | 요약에서 회의 제목을 숨기면서 해당 시간은 빈 시간 후보에서 제외했습니다. |
| 저장 실패와 재시작 | 쓰기가 막힌 동안 기존 설정과 입력한 초안을 보존했습니다. 다시 저장한 후 두 지역의 시각과 날짜 예외가 복구됐습니다. |

![출장지 근무 요일, 출퇴근·점심, 특정 토요일을 설정한 Windows 화면](native-1.8/work-hours-1.8.12.png)

Google Calendar의 요일별 근무 구간, Outlook의 날짜별 예외를 참고했습니다. Cal.com 공개 코드에서 출장 기간에 적용할 시간대와 특정 날짜의 예외를 각각 처리하는 흐름을 확인했습니다. 일광절약시간 변경일의 오전·오후 혼동에 대한 이슈를 바탕으로 뉴욕 전환일 오후도 모의 시계로 검사했습니다. [Google Calendar 근무시간](https://support.google.com/calendar/answer/7638168?hl=en) · [Outlook 근무시간·장소](https://support.microsoft.com/en-us/outlook/notifications-and-settings/set-your-work-hours-and-location-in-outlook) · [Cal.com 시간대 선택](https://github.com/calcom/cal.diy/blob/e91bf53d8029fcda622d79bf04a4092c2287c257/packages/features/schedules/lib/date-ranges.ts#L16) · [전환일 이슈](https://github.com/calcom/cal.diy/issues/30021) · [Windows 회귀 검사](../../Tests/WorkHoursChecks.cs)

## 회의 알림 하나만 10분 미루기

1.8.10 설치 파일에서 가상 09:30 고객 회의를 09:20에 알림 대상으로 선택한 뒤 09:21에 재시작하자 같은 회의가 다시 선택됐습니다. 이전 확인 시각과 이미 알린 회차를 기록해 두지 않아 09:35에 복귀한 경우에는 해당 회의를 건너뛰었습니다.

1.8.11에서는 Windows 일정 알림을 누르면 **받은 알림**이 열립니다. 목록에서 한 건을 고르고 **10분 미루기** 또는 **알림 해제**를 누릅니다. 방향키로 선택하고 Enter로 미루며 Esc로 목록을 닫을 수 있습니다. 트레이 아이콘의 **일정 알림 → 받은 알림 열기**에서도 같은 목록을 엽니다.

![기존 Windows 트레이에서 연 받은 알림 목록과 회의의 다시 알릴 시각](native-1.8/reminder-inbox-1.8.11.png)

모의 시계에서 09:20에 미룬 회의는 09:21에 다시 시작한 뒤 09:30에 한 번 돌아왔습니다. 다른 회의와 제출 마감은 각각 09:22와 09:26에 알림이 왔습니다. 같은 회차를 취소하거나 새 시각으로 옮기면 옛 알림은 멈췄습니다. 자정과 시차 변경을 거친 10분, 320픽셀 창의 키보드 조작, 파일 쓰기 실패 후 재시도, 업무 보기로 바꾼 뒤 비공개 제목 숨김도 확인했습니다. 운영체제 알림 발생 시각은 모의 전송기로 측정했고, 클릭 동작은 Windows Forms 알림 콜백과 실제 WPF 창으로 확인했습니다. 공개판 프로그램 검사 563개와 설치 검사 11개가 통과했습니다. [Windows 알림 회귀 검사](../../Tests/ReminderFlowChecks.cs)

앱이 알림을 추적하기 시작한 뒤 절전을 거치면 최근 24시간 범위에서 놓친 회의와 마감을 한 번에 보여줍니다. 연결한 Google 달력이 뒤늦게 들어오는 경우도 따로 검사했습니다. 알림 처리 파일에는 회차 식별자의 해시와 시각을 저장하고, 제목과 장소는 사용 중인 달력에서 다시 읽습니다.

Outlook에서는 열린 알림에서 항목 하나를 골라 미루거나 해제합니다. Thunderbird의 공개 코드에서는 반복 일정의 회차 식별자에 미룬 시각을 연결합니다. Thunderbird에 접수된 재시작 사례에서 착안해 CtrlDesk는 창을 닫은 경우와 사용자가 직접 미룬 경우를 각각 시험했습니다. Windows의 알림 설계 지침에 따라 알림을 눌렀을 때 해당 작업을 할 수 있는 목록을 엽니다. [Outlook 알림 미루기](https://support.microsoft.com/en-us/outlook/turn-off-or-postpone-a-reminder) · [Thunderbird의 회차별 미루기](https://github.com/mozilla/releases-comm-central/blob/573ff7f427d7f350d09a26c15c97a2fbf0a605e6/calendar/base/src/CalAlarmService.sys.mjs#L314-L349) · [Thunderbird 재시작 제보](https://bugzilla.mozilla.org/show_bug.cgi?id=2092184) · [Windows 알림 설계](https://learn.microsoft.com/en-us/windows/apps/develop/notifications/app-notifications/app-notifications-ux-guidance)

## 지운 회의와 할 일 복구

1.8.9 설치판에서는 가상 고객 회의 한 회차와 후속 할 일을 삭제하고 별도 도면 일정을 고친 뒤 다시 실행하자, 삭제한 두 항목을 고를 수 없었습니다. 1.8.10에서는 달력 상단의 **↶ 되돌리기**에서 최근 30일 동안 이 PC에서 삭제한 항목을 고릅니다. 직전 수정도 취소할 수 있는 상태에서는 **최근 삭제한 항목**을 선택합니다.

Windows에서 2027년 1월 11일 회의를 복구해 09:30~10:20의 시간, 회의록 세 칸, R03 자료 연결, 후속 할 일의 마감을 확인했습니다. 나중에 수정한 다른 날의 도면 일정에는 R04가 남았습니다. 너비 320픽셀에서 키보드 Enter로 복구하고 Esc로 닫았습니다. 파일을 잠가 저장 실패를 만든 뒤 잠금을 풀고 같은 항목으로 재시도했습니다. 공개판 프로그램 검사 523개와 설치 검사 11개가 통과했습니다. [실제 Windows 회귀 검사](../../Tests/DeletedItemsChecks.cs)

![최근 삭제 목록에서 회의 한 회차와 후속 할 일을 고르는 화면](native-1.8/deleted-items-1.8.10.png)

반복 회의의 첫 회차만 지우거나 이후 회차를 한 번에 지울 수 있습니다. 복구할 때 현재 반복 시간이 바뀌었으면 변경 내용을 보존하고 충돌을 표시합니다. 삭제 목록은 현재 업무·생활 보기를 따릅니다. 복구 기간은 삭제 시점부터 계산하며, 1.8.10을 설치한 뒤 삭제한 항목부터 기록합니다.

Google Calendar는 삭제 시각을 기준으로 30일 동안 일정을 보관합니다. Nextcloud는 복구할 대상을 한 건씩 선택하고 저장 오류를 화면에 표시합니다. 첫 회차에서 한 건만 지우려던 사용자의 사례를 참고해 CtrlDesk에서도 이 범위를 별도로 검증했습니다. [Google Calendar 일정 삭제·복원](https://support.google.com/calendar/answer/37113?hl=ko) · [Nextcloud 복구 처리](https://github.com/nextcloud/calendar/blob/a4f762088b6658c9e9874fd294e29f33cfa6c8ce/src/components/AppNavigation/CalendarList/Trashbin.vue#L249-L264) · [첫 회차 삭제 사례](https://github.com/nextcloud/calendar/issues/8991)

## 구독 일정이 업무용 AI에 보이는 범위

1.8.8에 가상 가족 달력을 연결해 비공개로 표시한 16시 면담을 열었습니다. 원래 제목과 장소가 업무 화면과 주간 AI 요청문에 들어갔습니다. 1.8.9는 새 구독과 기존 구독 모두 **AI 첨부 제외**로 시작합니다. 달력 설정을 바꾸면 그 자리에서 저장합니다. [실제 Windows 화면과 모의 요청 검사](../../Tests/SubscriptionChecks.cs)

| 설정에서 선택한 범위 | 이번 주 일정을 첨부한 결과 |
| --- | --- |
| 전체에서만 · AI 제외 | 본인의 전체 달력에서 원래 제목을 읽을 수 있습니다. 업무 보기에는 점유한 시간만 남고 AI에는 일정이 들어가지 않습니다. |
| 생활 · 바쁜 시간만 | 16시 면담은 `16:00~17:00 바쁨`으로 전달됩니다. 제목, 장소, 설명, ID, 구독 주소와 달력 이름은 전송 본문에서 빠집니다. 출석할 필요가 없는 자유 시간은 건너뜁니다. |
| 업무 · 제목·장소 | 업무 회의의 제목·시간·장소를 보냅니다. Google이나 ICS 원본이 비공개로 표시한 일정, 우클릭으로 첨부에서 제외한 회차는 빠집니다. |

![서비스 연결에서 가상 달력별로 표시와 AI 첨부를 선택한 화면](native-1.8/subscriptions-1.8.9.png)

톱니바퀴의 **서비스 연결 → 구독 달력 공유 범위**에서 조절합니다. 455픽셀 설정 창에서 선택기를 키보드로 사용할 수 있었습니다. 저장할 수 없는 폴더에서는 직전 선택이 유지됐습니다. 구버전에서 파일로 한 번 가져온 일정은 원본 ICS를 다시 선택하면 기록을 늘리지 않고 비공개 표시를 보완합니다.

GPT·Claude·Gemini용 모의 서버 각각에서 미리보기와 실제 HTTP 요청 본문을 대조했습니다. 미리보기를 연 뒤 공유를 철회하면 기존 미리보기가 닫히고, 다시 묻더라도 이전 대화에 담긴 철회된 제목·장소가 전송되지 않았습니다. 회의 화면의 회신 초안에서도 같은 선택이 적용되며, 구독 회의의 도면명이나 메모가 자동으로 들어가지 않았습니다. [AI 요청 검증](../../Tests/SubscriptionChecks.cs)

![AI 미리보기의 업무 회의와 두 개의 익명 시간대](native-1.8/subscription-preview-1.8.9.png)

Google은 공유 대상이 바쁜 시간만 볼지 일정 세부 내용까지 볼지 선택하게 합니다. Microsoft Graph도 점유 시간 권한과 제목·장소를 읽을 수 있는 권한을 구분합니다. sabre/vobject 구현에서는 투명 일정을 건너뛰고, VFREEBUSY를 원래 이벤트의 사본 대신 시작·종료 시각과 점유 유형으로 구성합니다. CtrlDesk는 이 구분을 PC의 달력 표시와 외부 AI 요청에 각각 적용했습니다. [Google Calendar 공유 권한](https://support.google.com/calendar/answer/15716974?hl=ko) · [Microsoft Graph 권한](https://learn.microsoft.com/en-us/graph/api/resources/calendarpermission?view=graph-rest-1.0) · [sabre/vobject의 투명 일정 처리](https://github.com/sabre-io/vobject/blob/ff22611a53782e90c97be0d0bc4a5f98a5c0a12c/lib/FreeBusyGenerator.php#L363-L375) · [점유 구간 출력](https://github.com/sabre-io/vobject/blob/ff22611a53782e90c97be0d0bc4a5f98a5c0a12c/lib/FreeBusyGenerator.php#L523-L545)

## 회의 제목에서 회의록 작성

달력과 오른쪽 일정 목록에서 회의 제목을 한 번 누르면 **안건·결정 사항·할 일**을 적을 수 있습니다. **Ctrl+Enter**로 저장하고 **Excel로 저장**을 누르면 날짜·시간·장소를 채운 편집 가능한 통합 문서가 만들어집니다. 반복 회의는 회차마다 새 회의록으로 시작합니다. 고객 답장이나 도면 검토 이력은 필요한 회의에서 **도면·회신**으로 엽니다. 회의에서 바로 안건과 후속 조치를 적는 흐름은 Teams의 회의 메모를 참고했습니다. [Microsoft Teams의 회의 메모](https://support.microsoft.com/en-us/teams/meetings/take-meeting-notes-in-microsoft-teams)

![회의를 한 번 눌러 작성한 실제 Windows 회의록](native-1.8/minutes-1.8.8.png)

가상 회의에서 한글·베트남어와 여러 줄을 입력한 뒤 Microsoft Excel에서 내보낸 파일을 다시 열었습니다. 날짜는 정렬할 수 있는 날짜 셀로 남았고, 등호로 시작하는 회의 내용도 입력한 문자 그대로 열렸습니다. 날짜·시간·장소와 세 항목이 A4 한 장에 인쇄됐습니다. 현장 인원 메뉴와 배정 기능은 제거했고, 예전에 저장한 일정의 제목과 시간은 일반 일정으로 열립니다. [회의록과 일정 회귀 검사](../../Tests/CalendarMinutesChecks.cs)

## 먼 달의 반복 회의와 월말 보고

2025년에 시작한 월요일 회의와 말일 보고로 2026년 4월과 윤년인 2028년 2월을 열었습니다. 1.8.7은 검사한 네 날짜에서 모두 비었고, 1.8.8은 4월 6일·30일과 2월 7일·29일에 각 일정을 한 번씩 표시했습니다. 달력은 화면에 보이는 기간에 필요한 회차를 펼칩니다. 앞날에 시작해 자정을 넘긴 일정도 포함됩니다. 회차 하나를 옮기거나 취소한 뒤 달력과 날짜 검색에 같은 결과가 나오는지 확인했습니다. [FullCalendar의 범위별 반복 전개](https://github.com/fullcalendar/fullcalendar/blob/ca76fbf6c3e27f8e5671432dbbadec19ce768d3f/packages/core/src/structs/recurring-event.ts#L60-L113) · [Google Calendar의 반복 일정 편집](https://support.google.com/calendar/answer/37115?hl=en)

![먼 달로 이동해 확인한 윤년 달력](native-1.8/recurrence-1.8.8.png)

## 고객이 “검토 중”이라고 답한 뒤

1.8.6 설치본에 가상 단자대 회의, 담당자, 12월 9일 확인일을 등록했습니다. 고객 답장에 “검토 중”을 저장하자 **업무 진척**에 회신 대기 0건이 표시됐고 그 행에서 다음 확인일이 사라졌습니다. 1.8.7에서 같은 답장을 저장하면 **답장 수신 · 판정 대기**가 보이고 확인일에 달력 표시가 남습니다. 그 표시로 회의를 열었다가 돌아오면 확인하던 날짜로 복귀합니다.

| 가상 회의에서 한 일 | Windows에서 확인한 결과 |
| --- | --- |
| R02에 대한 답장 입력 | Ctrl+Enter로 저장한 뒤 고객이 알려 준 수신 일시와 시차, CtrlDesk에 입력한 시각을 각각 확인했습니다. 예전 자료에서 알 수 없는 수신 시각은 비워 둡니다. |
| 수정 요청 후 R03 재제출 | 수정 요청 당시의 R02·시트 E-07·PDF 12쪽과 당시 담당자가 이력에 남습니다. R03은 판본명만 등록할 수도 있습니다. 이름이 같은 도면의 내용이 다르면 목록에서 구분해 고릅니다. |
| 보류·재개·승인 | 승인하면 해당 확인 표시가 달력에서 사라집니다. 별도로 등록한 출도 할 일은 계속 열려 있습니다. 재개하면서 다음 담당자·확인일을 정하면 새 날짜에 표시됩니다. |
| 집 PC에서 지난 판정 확인 | ZIP 복원 후에도 지난 판정에서 해당 도면을 찾을 수 있습니다. 집에서 보류한 뒤 회사 답장이 추가된 백업을 두 번 가져왔을 때 두 PC의 이력이 한 번씩 남고 집 PC의 보류 상태가 유지됐습니다. |

Bluebeam은 검토 목록에 답글과 상태를 각각 기록합니다. GitLab의 검토 화면은 일반 의견, 수정 요청, 승인을 구분합니다. Gitea의 공개 구현에서 일반 의견과 승인·수정 요청이 판본 변경 검사에서 갈라지는 지점을 확인했습니다. CtrlDesk에서는 이를 도면 판본과 후속 확인 날짜에 적용했습니다. [Bluebeam 마크업 목록](https://support.bluebeam.com/user-manual/menus/window/markups-list.html) · [GitLab 검토 절차](https://docs.gitlab.com/user/project/merge_requests/reviews/) · [Gitea SubmitReview 판본 판정](https://github.com/go-gitea/gitea/blob/70adb2462638c72960cd7c81c07f0f068a0ce4c9/services/pull/review.go#L304-L339)

기본 화면은 현재 상태와 최근 답장을 보여 줍니다. 날짜별 이력은 펼쳐 보며, 바탕화면 오른쪽에는 확인일이 가까운 세 건을 먼저 표시합니다. 420픽셀 너비, 키보드 저장, 잘못 입력한 날짜, 동명 판본 선택, 저장 실패를 가상 자료로 검증했습니다. [Microsoft의 펼침 컨트롤 가이드](https://learn.microsoft.com/en-us/windows/apps/develop/ui/controls/expander) · [CtrlDesk 회의 검증 코드](https://github.com/oderyn-dev/CtrlDesk/blob/v1.8.7/Tests/MeetingReviewChecks.cs)

![답장 수신 후 판정 대기인 가상 회의](native-1.8/review-reply-1.8.7.png)

![다음 확인 날짜와 담당자가 함께 표시된 바탕화면](native-1.8/review-calendar-1.8.7.png)

![수정 요청, 재제출, 승인과 재개가 남은 회의 이력](native-1.8/review-history-1.8.7.png)

## 다음 개발에서 통과시킬 작업

| 다음 작업 | 현재 확인한 문제 | 합격 기준 |
| --- | --- | --- |
| 출장 후 기기 재연결 | PC 주소나 무선망이 바뀌면 다시 연결할 주소를 찾아야 합니다. | 저장한 업무와 전송 대기 건수를 보면서 새 연결을 확인하고 기기별 메모가 섞이지 않는지 검증합니다. |

첨부까지 복원하는 절차는 Joplin에서 실제 파일을 다시 연결하는 코드와 중복 가져오기 사례를 살폈습니다. 고객 회신 흐름은 Bluebeam의 마크업 목록·답글·상태를, PDF 쪽 열기는 SumatraPDF의 페이지 검사를 참고했습니다. 달력 드래그를 취소하거나 반복 회차 하나를 옮기는 조건은 Nextcloud의 저장·복구 코드와 사용자 제보에서 가져왔습니다. [Joplin 첨부 복원](https://github.com/laurent22/joplin/blob/20301fdae662c52eae22ba6b2f008e83a00fd5bf/packages/lib/services/interop/InteropService_Importer_Raw.ts#L110-L128) · [Joplin 중복 가져오기 이슈](https://github.com/laurent22/joplin/issues/14791) · [Bluebeam 마크업 목록](https://support.bluebeam.com/user-manual/menus/window/markups-list.html) · [SumatraPDF 페이지 이동](https://github.com/sumatrapdfreader/sumatrapdf/blob/425100b9d040426f2c71ef4cccdf3907707fc021/src/SumatraPDF.cpp#L15189-L15203) · [Nextcloud 일정 이동 처리](https://github.com/nextcloud/calendar/blob/a4f762088b6658c9e9874fd294e29f33cfa6c8ce/src/fullcalendar/interaction/eventDrop.js#L84-L110) · [반복 일정 이동 이슈](https://github.com/nextcloud/calendar/issues/8360)
