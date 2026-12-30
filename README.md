# VisionDesk

카메라 네 대의 영상을 한 시각으로 맞춰 움직임이 시작된 장면을 찾습니다.

**C# · WPF · Go · gRPC · Protobuf · Python · OpenCV**

[Windows x64 다운로드](https://github.com/bcyoo/VisionDesk/releases/latest)　·　[설계와 동작 원리](docs/design.md)　·　[테스트 코드](src/Checks.cs)

![가상 하역장 카메라 네 대의 영상, 다각형 감지 영역, 시각 탐색 막대와 카메라 제어 화면](docs/preview.png)

## 직접 확인하기

1. **다음 이벤트로 이동**을 누르면 움직임이 시작된 프레임에서 네 화면이 함께 멈춥니다.
2. 주황색 영역은 움직임을 감지한 구간입니다. 아래 막대를 움직이면 같은 시점의 다른 카메라도 비교할 수 있습니다.
3. 채널을 고르고 **확대** 후 대각선 버튼을 눌러 두 축을 함께 이동합니다. **원점**으로 선택한 채널의 확대와 위치를 초기화합니다.

## 검증 결과

카메라별 100프레임씩, 총 400장의 합성 영상에서 감지 시작점 5건을 찾았습니다. 각 이벤트를 다시 조회해 해당 프레임과 채널의 감지 상태를 확인했습니다. 한 채널을 확대했을 때 다른 채널의 크기가 유지되는지도 검사합니다.

장면과 차량은 코드로 그렸습니다. 카메라 이동은 가상 PTZ의 디지털 확대·이동입니다. 영상은 10fps의 JPEG 시퀀스입니다. 실장비 ONVIF, 실시간 CCTV, 학습 모델 추론은 여기서 평가하지 않습니다.

## 실행

Windows x64와 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)이 필요합니다. ZIP에 로컬 Go 서버와 생성한 영상이 포함됩니다. 실행할 때 Go와 Python 설치는 필요 없습니다.

[Releases](https://github.com/bcyoo/VisionDesk/releases)에서 ZIP을 받아 압축을 푼 다음 `VisionDesk.exe`를 실행합니다. 서명되지 않은 개인 프로젝트이며 실행 파일과 지원 파일은 같은 폴더에 둡니다.

## 소스에서 빌드하기

Windows x64, PowerShell 7, .NET SDK 8 이상을 사용합니다. Go 1.22 이상과 Python 3.10~3.13(x64). 최초 빌드는 전용 가상환경에 NumPy와 OpenCV를 설치합니다.

```powershell
git clone https://github.com/bcyoo/VisionDesk.git
cd VisionDesk
pwsh -File ./build.ps1 -Check -Run
```

| 옵션 | 동작 |
| --- | --- |
| `-Check` | 단일 시각 조회, 감지 지점 재탐색, 채널별 크롭, 두 축의 입력 제한과 동시 변경 검증 |
| `-Run` | 데스크톱 앱 시작 |
| `-Snapshot` | 예제 데이터로 README의 미리보기 PNG 다시 생성 |
| `-Publish` | out 폴더에 Windows x64 배포 파일 생성 |

## 코드 읽는 순서

[장면 생성과 ROI 검출](analysis/scenes.py) · [서비스 규격](api/playback.proto) · [조회 서버](server/main.go) · [화면과 탐색](src/Workspace.cs)

[화면 구성](src/Dashboard.xaml) · [상태와 명령](src/Workspace.cs) · [변경 이력](CHANGELOG.md)
