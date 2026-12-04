# PlannerStore 구조

`PlannerStore`는 일정·할 일·회의록·삭제함·기기 수신 기록을 담은 `PlannerDocument` 하나를 소유한다.
모든 변경은 `Commit(next)` 한 곳을 지나며, 여기서 파일 저장, 되돌리기(`undo`) 보관, 화면 갱신(`Changed`)이 한 번에 일어난다.
기능별 코드는 `partial` 파일로 나눠 각 기능 폴더에 둔다.

| 파일 | 맡은 일 |
|---|---|
| `Source/Planner/PlannerDocument.cs` | 저장 형식(`PlannerDocument`, `PlannerAppointment`, `PlannerTask`)과 입력 오류 |
| `Source/Planner/PlannerStore.cs` | 일정·할 일 추가·수정·삭제, 색, 되돌리기, `Commit`·`Publish`, 기간 조회와 반복 펼치기 |
| `Source/Planner/PlannerRecovery.cs` | 디스크 입출력: 읽기, 잠금, 원자적 쓰기, 자동 사본과 복구 |
| `Source/Planner/DeletedPlannerItems.cs` | 30일 삭제함과 복원 |
| `Source/Planner/PortablePlanner.cs` | 다른 PC로 옮기기용 스냅샷 |
| `Source/Meetings/MeetingRecords.cs` | 회의 회차와 회의록 |
| `Source/Meetings/MeetingReview.cs` | 도면 검토 이력 |
| `Source/Meetings/DrawingFiles.cs` | 도면 판본 파일 |
| `Source/Cloud/CalendarFeed.cs` | 구독 달력 반영 |
| `Source/Sync/DeviceSyncData.cs` | 기기에서 온 일정의 중복 방지 기록과 할 일 판본 |
| `Source/App/LocalFile.cs` | 모든 설정·데이터 파일의 원자적 저장(공용) |

## 별도 서비스로 떼지 않은 이유

회의록·삭제함·기기 수신 기록은 같은 문서 안에 있고 한 번의 저장과 되돌리기로 묶여야 한다.
예를 들어 일정을 지우면 삭제함 기록과 일정 제거가 같은 파일 쓰기로 저장되어야 하고, 되돌리기도 둘을 함께 되돌린다.
별도 클래스로 나누면 문서와 `Commit`을 바깥에 열어야 해서 지금보다 경계가 약해진다.
새 기능도 같은 방식으로 `partial` 파일을 기능 폴더에 추가하고, 문서 변경은 반드시 `Commit`을 거친다.
