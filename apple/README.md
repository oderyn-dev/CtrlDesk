# CtrlDesk Apple 기기 연결

iPhone·iPad(iOS/iPadOS 17 이상)와 Mac(macOS 14 이상)에서 Windows의 업무 달력과 할 일을 확인합니다. 넓은 화면에서는 선택한 날의 일정과 할 일을 월간 달력 옆에 표시합니다. Mac과 iPad의 주간 일정 검토, iPhone에서 할 일 완료 처리, 회의 문구를 PC로 보내는 흐름을 공유합니다.

## 연결과 사용

1. Windows CtrlDesk의 **설정 → 서비스 연결 → 내 기기 연결**에서 사용할 로컬 네트워크를 켜고 일회용 등록 링크를 만듭니다.
2. 같은 네트워크에서 Apple 앱의 **PC 연결**을 열어 링크를 붙여넣습니다. 지원하는 iPhone·iPad는 **Windows QR 스캔**이나 시스템 카메라도 사용할 수 있습니다. 표시된 PC 주소를 확인하고 **이 PC에 연결**을 누릅니다.
3. 날짜를 누르면 해당 일정과 할 일이 보입니다. 일정 시간은 연결한 Windows PC의 시각입니다. **추가**로 그날의 일정과 할 일을 작성합니다. 오프라인에서는 읽은 달을 열 수 있고 작성·체크는 전송 대기로 남습니다. PC에서 동시에 바뀐 할 일은 앱에서 최신 상태를 확인할 수 있습니다.
4. **PC 연결**의 **PC로 보낼 텍스트**에 회의 메모를 작성하거나 붙여 넣고 **PC로 보내기**를 누릅니다. 회의 옆 종이비행기는 제목을 채워 주며, 내용을 고친 뒤에 전송할 수 있습니다. **PC에서 받은 글**은 직접 복사하거나 삭제할 수 있습니다. PC는 기기별 전송함에 24시간 보관합니다.
5. 서명된 앱을 설치한 iPhone·iPad는 홈 화면의 **위젯 추가**, Mac은 바탕화면의 **위젯 편집 → CtrlDesk**에서 크기를 고릅니다. 작은 위젯은 오늘 일정, 큰 위젯은 월간 달력을 보여 줍니다. 날짜를 누르면 앱에서 같은 날짜를 엽니다. iPhone·iPad 잠금 화면에는 오늘 첫 일정의 시각과 제목을 한 줄 또는 두 줄로 배치할 수 있습니다.

PC의 업무 일정과 할 일, 직접 선택한 텍스트만 연결 대상으로 삼습니다. 앱은 인증서 지문과 일치하는 HTTPS 연결을 사용합니다. 기기 토큰은 Keychain에 저장되고 업무 캐시는 백업에서 제외됩니다. 앱에서 연결을 해제하면 이 기기의 캐시·보류 중인 변경이 지워집니다. 분실한 기기는 Windows에서 접근 권한을 해제할 수 있습니다. 위젯 갱신 시간은 운영체제가 조절하며, 연결이 끊기면 최근 동기화 시각을 표시합니다.

## 같은 PC의 주소 변경

출장이나 Wi-Fi 변경 뒤에는 Windows **내 기기 연결 → 기존 기기 주소 갱신**에서 QR을 엽니다. Apple 기기의 **PC 연결 → 주소 변경**에서 링크를 붙여 넣거나 iPhone·iPad로 QR을 스캔하세요. 기존 주소와 새 주소, 일치하는 인증서 지문을 확인하고 **확인하고 적용**을 누릅니다. Windows가 기존 기기 토큰을 인증한 뒤 새 주소를 저장합니다. 후보 주소에서 인증할 수 없거나 취소하면 원래 연결을 계속 사용합니다.

저장된 달력과 전송 대기 일정·할 일을 같은 PC로 이어 보냅니다. 작성한 회의 메모는 이 기기에 임시 저장되고 **PC로 보내기**를 눌러야 전송합니다. 이미 전송을 눌렀지만 결과를 모르는 메모는 주소 변경 후 23시간 안에 같은 전송 번호로 한 번 재시도합니다. 이 시간이 지난 메모는 PC 전송함에서 수신 여부를 확인하세요. 운영 중인 PC가 기기 권한을 철회하거나 사용자가 직접 연결을 해제하면 이 등록의 캐시·전송 대기·임시 메모를 지웁니다.

로컬 연결을 막은 경우 iPhone·iPad 또는 macOS 15 이상에서 **설정 → 개인정보 보호 및 보안 → 로컬 네트워크**의 CtrlDesk 권한을 확인합니다. [Apple 로컬 네트워크 안내](https://developer.apple.com/documentation/technotes/tn3179-understanding-local-network-privacy)

## iPhone·iPad 회의 기록

달력에서 회의 날짜를 선택하고 회의 제목을 누릅니다. **직접 필기**는 입력할 때마다 저장됩니다. **녹음 시작**을 누르면 경과 시간이 표시되며 **녹음 중지** 후 같은 회의에서 원음을 다시 듣거나 삭제할 수 있습니다. 전화가 오거나 회의 화면을 닫으면 그 시점까지 보관합니다.

**기기 내 실시간 전사**에서 한국어, 베트남어, 영어를 선택합니다. Apple이 해당 기기와 언어에서 오프라인 전사를 지원하고 권한을 허용했을 때만 음성을 글로 바꿉니다. **주요 논의**는 확정한 발화에서 인사·중복을 거른 원문 최대 세 문장을 말한 순서대로 표시합니다. 결정과 후속 작업 후보, 직접 작성한 필기를 같은 회의에서 검토할 수 있습니다. 녹음과 회의 기록은 앱 전용 기기 저장소에 보관하며 자동 백업에서 제외합니다. [Apple 기기 내 전사](https://developer.apple.com/documentation/speech/sfspeechrecognitionrequest/requiresondevicerecognition)

**필기에서 PC로 보낼 글 선택**이나 정리 문장 옆의 종이비행기를 누르면 미리보기에서 내용을 다듬을 수 있습니다. **확인하고 보내기**를 누른 글만 등록한 Windows PC에 전송됩니다. 회의 원문, 녹음, PC 연결 화면에 따로 쓰던 글은 각자 보관합니다. 전송을 확인하지 못하면 같은 회의의 **전송 상태 확인·다시 보내기**에서 이어갑니다.

## iPhone·iPad 명함첩

업무 달력 상단의 **명함첩 → +**에서 촬영, 사진 선택 또는 직접 입력으로 명함을 추가합니다. 선택한 사진에서 기기의 Apple Vision이 한국어와 영어를 읽어 이름·회사·직책·전화·이메일을 채웁니다. 결과를 수정한 뒤 **저장**을 누릅니다. 인식이 어려운 사진은 연락처를 직접 입력하거나 사진만 저장할 수 있습니다. 목록에서 이름·회사·전화번호·이메일을 검색하고 명함을 눌러 수정하거나 삭제합니다.

명함과 사진은 해당 앱의 기기 저장소에 보관하고 자동 백업에서 제외합니다. 사진은 방향을 바로잡고 긴 변을 최대 2,048픽셀로 저장합니다. PC 연결 전에도 사용할 수 있고, PC 주소 변경이나 등록 해제가 명함에 영향을 주지 않습니다. 시스템 사진 선택기는 사용자가 고른 사진만 앱에 공유합니다. [Apple Photos picker](https://developer.apple.com/documentation/photosui/photospicker) · [Apple Vision 문자 인식](https://developer.apple.com/documentation/vision/recognizing-text-in-images)

## Mac에서 실행

[Mac 프리뷰 다운로드](https://github.com/oderyn-dev/CtrlDesk/releases/download/v1.8.20/CtrlDesk-macOS-preview.zip)는 CI에서 만든 Intel·Apple Silicon 공용 실행 파일입니다. 압축을 풀고 CtrlDesk를 응용 프로그램 폴더에 옮깁니다. 이 프리뷰에는 개발자 ID 공증이 적용되지 않았습니다. 개인 Mac에서 파일의 출처를 확인한 뒤 **시스템 설정 → 개인정보 보호 및 보안 → 그래도 열기**가 필요할 수 있습니다. 회사 관리 기기는 조직 정책을 따릅니다.

프리뷰를 처음 열면 Finder 바탕화면 오른쪽 위에 작은 월간 달력이 표시됩니다. 달력은 일반 앱 창 아래에 머물며 메인 앱과 같은 일정 캐시를 읽습니다. 월 제목을 드래그해 옮기고 날짜를 누르면 메인 달력에서 그날의 일정과 할 일이 열립니다. **보기 → 바탕화면 달력 숨기기/표시**로 전환할 수 있고 다음 실행에도 위치와 표시 상태를 기억합니다. 월간 패널은 CtrlDesk가 실행되는 동안 사용할 수 있습니다.

프리뷰는 macOS 로그인 키체인과 사용자별 `~/Library/Application Support/CtrlDesk Mac Preview` 폴더를 사용합니다. WidgetKit의 **위젯 편집 → CtrlDesk**는 다음 절의 서명된 **CtrlDesk-macOS** 앱에서 사용할 수 있습니다. [iPhone·iPad 시뮬레이터 앱](https://github.com/oderyn-dev/CtrlDesk/releases/download/v1.8.20/CtrlDesk-iOS-Simulator.zip)은 Mac의 Xcode Simulator에서 실행합니다. [실기기용 Xcode 아카이브](https://github.com/oderyn-dev/CtrlDesk/releases/download/v1.8.20/CtrlDesk-iOS-unsigned.xcarchive.zip)에는 arm64 앱과 위젯 확장이 들어 있습니다. iPhone·iPad 설치와 TestFlight·App Store 배포에는 Apple 개발 팀 서명과 앱 그룹 설정이 필요합니다.

## Xcode 빌드

Mac에서 Xcode와 XcodeGen 2.44.1을 설치한 뒤 `apple` 디렉터리에서 실행합니다.

```sh
swift test
xcodegen generate --spec project.yml
open CtrlDesk.xcodeproj
```

- **CtrlDesk-iOS**와 **CtrlDesk-macOS**는 각각 WidgetKit 확장을 내장합니다. Xcode의 Signing & Capabilities에서 앱과 대응하는 위젯에 같은 개발 팀을 선택하세요. 조직 소유 번들 ID를 사용할 경우 project.yml 및 Config의 그룹 ID도 함께 바꿉니다.
- iOS 앱과 위젯에는 **group.dev.oderyn.ctrldesk.shared** 앱 그룹을 함께 등록합니다. Mac의 앱 그룹은 팀 ID를 접두사로 씁니다. 두 플랫폼 모두 앱과 해당 위젯의 Keychain Sharing 권한이 일치해야 합니다.
- **CtrlDesk-Mac-Preview**는 단일 Mac 앱으로 로컬에서 ad-hoc 서명해 실행할 수 있습니다. Apple Actions에서 Swift 테스트, iPhone/iPad·Mac 네이티브 빌드, iPad 시뮬레이터 UI 테스트, Mac 프리뷰 시작을 수행합니다.
- 테스트는 가상 회의와 할 일, 루프백 TLS 서버를 생성합니다. 같은 입력 재시도, 인증서 변경, 폐기한 자격 증명, 전송 충돌, 계정 변경 중 늦게 도착한 캐시 쓰기를 확인합니다.

듀모니의 공개 설명에서 Windows 도우미와 같은 네트워크의 명시적 연결 방식을 참고했습니다. 달력·할 일 프로토콜과 WidgetKit 화면은 CtrlDesk의 업무 달력 흐름에 맞춰 구현했습니다. [듀모니 App Store](https://apps.apple.com/kr/app/id6809821165) · [Apple WidgetKit](https://developer.apple.com/documentation/widgetkit/creating-a-widget-extension) · [위젯 갱신](https://developer.apple.com/documentation/widgetkit/keeping-a-widget-up-to-date) · [앱 그룹](https://developer.apple.com/documentation/xcode/configuring-app-groups)
