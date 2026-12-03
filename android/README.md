# CtrlDesk Android

Android 휴대폰에 직접 설치할 때는 [CtrlDesk APK](https://github.com/oderyn-dev/CtrlDesk/releases/download/v1.8.20/CtrlDesk-Android.apk)를 받으세요. [서명된 App Bundle](https://github.com/oderyn-dev/CtrlDesk/releases/download/v1.8.20/CtrlDesk-Android.aab)은 스토어 배포 작업용입니다.

Windows의 업무 일정과 할 일을 Android 달력과 홈 화면 위젯에서 확인하고, 선택한 글을 두 기기 사이에 보낼 수 있습니다. Android 8.0 이상을 지원합니다.

1. Windows CtrlDesk의 기기 연결에서 새 연결 링크 또는 QR을 발급합니다. 두 기기를 같은 네트워크에 연결합니다.
2. Android 카메라로 QR을 열거나 앱의 **PC 연결**에 링크를 붙여넣습니다. PC 이름과 인증서 표시를 확인하고 **연결**을 누릅니다.
3. 날짜를 눌러 일정과 할 일을 확인합니다. **＋ 추가**에서 `09:30 고객사 회의`처럼 입력하거나 할 일을 선택합니다. PC가 꺼져 있어도 입력이 이 기기에 저장되고 연결을 회복하면 전송됩니다. 시간이 있는 일정은 PC에서 입력한 현지 시각으로 표시됩니다.
4. **받은 메모**에서 직접 복사하거나 삭제합니다. PC로 보낼 때는 여기에 입력하거나 다른 Android 앱의 **공유 → CtrlDesk**를 선택합니다. 회의를 눌러 제목과 일시를 메모의 시작으로 쓸 수도 있습니다. 받은 메모와 보내기를 기다리는 글의 전송 기한은 24시간입니다.
5. **⋯ → 홈 화면 위젯 추가**를 누르거나 런처의 위젯 목록에서 *CtrlDesk 업무 달력*을 추가합니다. 날짜를 누르면 해당 날짜가 열립니다. 위젯 높이를 줄이면 한 주가 표시됩니다.

PC에서 이미 수정한 항목은 **전송 확인 필요**에 표시됩니다. 달력은 최근 열어 본 18개월 분량을 기기에 보관합니다. 연결 토큰과 기기 간 메모는 Android Keystore 키로 암호화합니다. 연결 해제 시 이 기기의 캐시와 전송 대기열을 지웁니다.

## 회의 중 녹음과 회의록

달력에서 회의를 열고 **녹음 시작**을 누릅니다. 참여자에게 녹음을 알린 뒤 마이크 사용을 허용하세요. 지원 기기에서는 받아쓰기가 진행되는 동안 주요 논의 최대 세 문장과 결정 사항, 후속 할 일이 채워집니다. 원문을 확인해 고치거나 선택한 내용만 Windows로 보낼 수 있습니다. 녹음과 회의록은 휴대폰에 저장합니다.

Android 13 이상에서 설치된 한국어 기기 내 인식기가 녹음 입력을 지원해야 실시간 전사가 켜집니다. 인식기가 없는 Android 기기에서도 녹음, 재생, 직접 필기를 사용할 수 있습니다. 회의 화면을 벗어나면 해당 구간을 저장합니다. 다시 시작하면 새 구간으로 이어집니다.

## 명함을 촬영하고 찾기

**더 보기 → 명함첩 → 명함 추가**에서 카메라, 사진 선택, 직접 입력을 사용할 수 있습니다. 이름·회사·직책·전화·이메일 인식 결과를 확인하고 **저장**하세요. 이름, 회사, 메모나 전화번호 뒷자리로 검색한 뒤 바로 전화 앱이나 이메일 앱을 열 수 있습니다. 한국어 인식 모델을 앱에 포함해 첫 실행부터 오프라인에서 사진을 읽으며, 명함은 PC 연결과 독립적으로 기기에 보관됩니다.

## 사무실에서 집으로 이동할 때

같은 PC의 IP나 포트가 바뀌면 새 네트워크에서 Windows의 기기 연결 화면을 열고 **주소 변경 링크**를 받으세요. Android에서 링크를 열거나 **더 보기 → PC 주소 변경**에 붙여넣습니다. 현재 주소와 새 주소를 확인한 뒤 **주소 확인**을 누르면, 등록할 때 저장한 인증서 지문과 기기 권한을 검증하고 대기 중인 일정·할 일·메모 전송을 이어갑니다. 취소하거나 새 주소에 닿지 않으면 기존 주소에서 다시 시도할 수 있습니다. 메모 초안은 **받은 메모 → 초안 이어 쓰기**에서 엽니다.

## 회의 녹음과 회의록

달력에서 **회의 → 녹음·회의록 → 녹음 시작**을 누르면 마이크 권한을 요청합니다. 화면을 벗어나면 녹음이 끝나고, 같은 회의를 다시 열면 파일을 듣거나 삭제하고 메모를 이어 쓸 수 있습니다.

Android 13 이상에서 한국어 모델이 설치되어 있고 기기 내 음성 인식기가 앱에서 보내는 오디오를 처리하면 녹음과 함께 자막이 나타납니다. 확정된 원문에서 **주요 논의**를 최대 세 문장 골라 발화 순서대로 표시하고, 결정이나 후속 작업을 명시한 문장은 따로 표시합니다. 직접 수정한 주요 논의는 보존되며 **원문에서 다시 발췌**로 갱신할 수 있습니다. 다른 기기에서도 녹음·재생과 직접 메모를 사용할 수 있습니다. [Android 오디오 입력과 분할 전사](https://developer.android.com/reference/android/speech/RecognizerIntent#EXTRA_AUDIO_SOURCE)

녹음 파일과 회의록은 이 기기의 앱 전용 공간에 저장됩니다. 연결한 Windows PC로 문장을 보내려면 글을 선택하고 **선택한 글 PC로 → 보내기**를 누르세요. 미리보기에서 보낼 내용을 고칠 수 있습니다.

## 에뮬레이터에서 확인한 화면

가상 일정으로 연 달력과 Android 기본 런처에 추가한 실제 위젯입니다.

[달력 화면](screenshots/calendar.png) · [홈 화면 위젯](screenshots/home-widget.png) · [PC에서 받은 메모](screenshots/handoff.png) · [PC 주소 변경](screenshots/change-address.png)

## 빌드와 검증

JDK 17, Android SDK Platform 35, Build Tools 35.0.0을 설치한 뒤 이 폴더에서 실행합니다.

```powershell
.\gradlew.bat :app:testDebugUnitTest :app:assembleDebug :app:assembleDebugAndroidTest
```

설치 가능한 디버그 APK는 `app/build/outputs/apk/debug/app-debug.apk`입니다. 동일한 기기에 업데이트하려면 이전 APK와 동일한 서명 키가 필요합니다.

계측 테스트는 가상 데이터를 사용하는 전용 에뮬레이터에서 실행합니다. Windows의 `DeviceSyncChecks.exe serve` 또는 Linux CI의 `qa/fixture.py`가 만든 루프백 테스트 링크 파일을 지정합니다.

```sh
python qa/run_checks.py --serial emulator-5554 --link-file /path/to/test-pair.txt --control-dir /path/to/synthetic-profile
```

날짜 이동, 월·주 위젯 렌더링, 인증서 불일치, 양방향 메모, 대기열 복구와 중복 방지를 검증합니다. 링크와 인증 토큰은 테스트 출력에서 제외합니다.

Android 위젯 크기와 홈 화면 동작은 [Android App widgets overview](https://developer.android.com/develop/ui/views/appwidgets/overview)와 [TimeTree의 Android 홈 화면 위젯 안내](https://support.timetreeapp.com/hc/en-us/articles/205260849-How-to-display-a-calendar-on-the-Android-home-screen-widget)를 참고했습니다.
