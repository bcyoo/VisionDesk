# 설치와 재현 시험

[첫 화면](../README.md) · [검증 결과](verification.md)

## 기본 및 미디어 빌드

Windows x64에서 PowerShell 7로 저장소 루트에서 실행합니다. 기본 빌드는 Go 1.23, .NET 8 SDK, Python 3.10~3.12와 패키지 다운로드가 필요합니다. 기본 빌드에는 외부 DB가 필요 없습니다.

```powershell
pwsh -File ./build.ps1 -Check -Snapshot -Publish
dotnet out/VisionDesk.dll --check
dotnet out/VisionDesk.dll --snapshot build/first.png
```

MP4·D3D11은 Visual Studio 2022의 C++ 데스크톱 빌드 도구, CMake 3.21 이상, libx264 인코더가 포함된 ffmpeg와 ffprobe가 필요합니다. 기본 스크립트가 지정 버전의 FFmpeg 8.1 공유 SDK를 내려받고 해시를 검사합니다. 다운로드가 만료됐거나 같은 SDK가 있으면 `VISION_FFMPEG`에 bin, lib, include가 있는 SDK 루트를 지정하세요.

```powershell
pwsh -File ./build.ps1 -Media -Check -Snapshot -Run
```

화면 상단에서 JPEG를 눌러 MP4로 바꿉니다. 처음 2초에는 녹화 시작 시각이 다른 채널들이 순서대로 보입니다. 3초 지점은 모두 보여야 합니다. 10초에는 첫 채널이 비어야 합니다. WPF를 누르면 Direct3D를 사용합니다. 다시 누르면 WPF로 돌아옵니다. 표시 장치를 사용할 수 없으면 WPF를 유지합니다.

## 녹화 구간과 서버

가져올 MP4를 카메라 번호 1~16, UTC 시작 시각과 함께 등록합니다. 도구가 재생 길이를 조회하고 파일을 out/media 아래로 복사합니다. 서버는 파일명만 보관합니다. 같은 카메라·시작 시각을 다시 등록하면 해당 구간의 메타데이터가 교체됩니다. 파일을 등록한 다음 앱을 여세요.

```powershell
./scripts/index.ps1 -Camera 1 -File out/media/0.mp4 -Start '2026-01-01T00:00:00Z'
./scripts/index.ps1 -Camera 2 -File out/media/1.mp4 -Start '2026-01-01T00:00:00.500Z'
dotnet out/VisionDesk.dll
```

UTC 2026-01-01을 선택하고 **녹화 조회**를 누릅니다. 시간축을 휠로 확대합니다. 직접 입력한 날짜는 UTC로 해석합니다. 확장 모드 검증은 `VISION_INDEX_CHECK=1`을 설정하고 1번 카메라에 위 영상만 등록한 별도 테스트 DB로 `--check`를 실행합니다.

- 기본 JSON은 `%APPDATA%/VisionDesk/catalog.json`에 저장합니다. `VISION_DATA`로 별도 폴더를 지정할 수 있습니다. 파일별로 한 인스턴스만 사용하세요.
- MySQL 8.4의 전용 빈 스키마와 테이블 생성·읽기·쓰기 권한이 있는 계정을 준비하고 `VISION_DSN`에 [Go MySQL DSN](https://github.com/go-sql-driver/mysql#dsn-data-source-name) 형식을 지정합니다. 서버가 [schema.sql](../server/schema.sql)을 실행합니다. 비밀번호는 환경변수로만 전달합니다.
- DB 자동 시험에는 **별도 시험 스키마**를 가리키는 `VISION_TEST_DSN`을 사용합니다. 테스트가 장비·구간·이벤트를 씁니다. 두 변수를 모두 해제하면 JSON 모드로 돌아옵니다.

```powershell
Push-Location server
go test -count=1 -v ./...
go vet ./...
Pop-Location
```

## RTSP와 카메라

[MediaMTX v1.23.0](https://github.com/bluenviron/mediamtx/releases/tag/v1.23.0)의 mediamtx.exe와 ffmpeg.exe를 PATH에 둡니다. `-Media`로 빌드한 뒤 아래 명령을 각각 실행합니다. 자동 시험이 끝난 뒤 두 번째 명령으로 대화형 시험을 시작합니다.

```powershell
pwsh -File ./scripts/rtsp.ps1 -Check
pwsh -File ./scripts/rtsp.ps1
```

수신은 RTSP를 누르면 시작합니다. TCP가 기본이며 `VISION_RTSP=udp`로 UDP를 선택할 수 있습니다. 로컬 경로는 `rtsp://127.0.0.1:18554/cam0`부터 cam3까지입니다. RTP 포트 18000, RTCP 18001도 사용합니다. 가상 장비 탐색은 별도 루프백 동적 포트에서 동작합니다.

녹화는 선택 채널 1개를 키프레임 기준 약 5초씩 나눕니다. 종료 후 MP4와 구간 CSV가 out/media에 남고 조회 목록에 등록됩니다. 자동 삭제나 디스크 용량 제한은 없으므로 시험 후 생성한 녹화만 정리하세요. 녹화 도중 연결이 끊기면 수신이 복구된 뒤 다시 녹화를 시작합니다.

## ROI와 교통 분석

1. 기본 합성 장면에서 01을 선택하고 원점을 누릅니다. ROI에서 사각형을 끌거나 다각형의 꼭짓점을 클릭합니다. **저장 후 분석**으로 세 프레임 비교를 시작합니다. 시간축에 이미 표시된 다섯 개 마커와 예제 이미지의 윤곽선은 초기 샘플입니다.
2. 앱에서 실시간 ROI를 사용하려면 Python 실행 파일이 필요합니다. 저장소의 .venv를 사용하거나 `VISION_PYTHON`에 requirements.txt를 설치한 python.exe의 절대 경로를 지정합니다.
3. 교통 분석 예제는 아래 별도 학습 과정으로 재생성합니다. 학습용 Python은 3.10 x64, CPU 환경을 사용했습니다. 출력 모델은 build/roads.onnx, 재생 데이터는 out/demo입니다.

```powershell
python -m venv build/ai
$env:VISION_PYTHON=(Resolve-Path build/ai/Scripts/python.exe).Path
& $env:VISION_PYTHON -m pip install --only-binary=:all: -r analysis/model-requirements.txt
pwsh -File ./build.ps1 -Media -AI -Check -Snapshot -Publish
dotnet out/VisionDesk.dll --traffic build/traffic.png
```

## 부하와 배포

```powershell
$env:VISION_GPU_CHECK='1'
dotnet out/VisionDesk.dll --check
dotnet out/VisionDesk.dll --play-check
pwsh -File ./scripts/bench.ps1 -Seconds 5
pwsh -File ./scripts/package.ps1
```

`--play-check`는 WPF Dispatcher와 레이아웃을 통해 MP4 화면 데이터가 갱신되는 횟수를 측정합니다. `bench.ps1`은 동일 입력을 여러 디코더로 열어 각 조건을 별도 프로세스에서 시험합니다. 결과는 build/bench.csv입니다. 스크립트의 `-Seconds`는 **조건당 시간**입니다. 장시간 시험을 계획할 때는 조건을 하나로 좁히세요. 1·8·24시간 예시는 각각 3600, 28800, 86400초입니다.

```powershell
./scripts/bench.ps1 -Channels 4 -Only720 -Mode direct -Seconds 3600
```

벤치마크의 p95는 최근 최대 8,192개 묶음을 사용합니다. 장시간 메모리 누수 판정에는 별도의 지속 표본 수집도 필요합니다. 배포는 새 복제본의 전체 빌드 후 실행합니다. ZIP과 SHA-256은 artifacts에 생성됩니다. 기존 배포 파일을 덮어쓰지 않습니다. 기본 패키지에서는 FFmpeg 바이너리를 제외하며 [선택 설치 스크립트](../scripts/enable-media.ps1)로 추가할 수 있습니다.

## 인터페이스 변경

[프로토콜](../api/playback.proto) 변경 후 protoc가 있는 환경에서 실행합니다. C#은 빌드 때 생성되며 Go와 sqlc 출력은 저장소에 포함합니다.

```powershell
go install google.golang.org/protobuf/cmd/protoc-gen-go@v1.35.2
go install google.golang.org/grpc/cmd/protoc-gen-go-grpc@v1.5.1
protoc -Iapi --go_out=server --go_opt=module=visiondesk --go-grpc_out=server --go-grpc_opt=module=visiondesk api/playback.proto
Push-Location server
sqlc generate
Pop-Location
```

검증에 사용한 sqlc는 1.32.0입니다.
