# VisionDesk

**여러 카메라에서 같은 시각의 영상을 찾는 Windows 관제 프로그램입니다.** 시간축을 옮기면 각 파일의 녹화 시작 시각과 영상 타임스탬프를 대조합니다. 해당 시각에 녹화되지 않은 채널에는 ‘녹화 없음’이 표시됩니다.

[Windows x64 다운로드](https://github.com/bcyoo/VisionDesk/releases/latest) · [시험 보고서](docs/verification.md) · [PDF](docs/VisionDesk-v1.0.pdf) · [설계](docs/design.md) · [체크리스트](docs/checklist.md)

![WPF에서 합성 입력 네 개를 3초 지점에 맞춘 화면](docs/preview.png)

## 실행해 보기

1. [Windows용 .NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/8.0)를 설치합니다. ZIP을 새 폴더에 풀고 `VisionDesk.exe`를 실행합니다. 개인 프로젝트로 Windows 코드 서명은 하지 않았습니다.
2. **다음 이벤트로 이동**을 누르면 카메라가 바뀌어도 네 화면이 같은 기준 시각에 멈춥니다. 주황색은 감지 시작점입니다. 시간축을 드래그하고 휠로 확대해 보세요.
3. **장비**에서 가상 카메라를 고릅니다. 휠로 확대한 뒤 십자 표시를 끌어 회전합니다. 두 위치를 저장하고 순찰을 시작한 뒤 정지합니다.
4. **분석 예제**에서 합성 번호판, 주정차, 횡단 검토 후보를 찾아봅니다. 모델로 미리 생성한 결과여서 실행 시 Python은 필요 없습니다.

![6.5초에 횡단 검토 후보로 이동한 실제 WPF 화면](docs/traffic.png)

## 구성별 지원 범위

| 기능 | 실행 조건과 범위 |
| --- | --- |
| 동기 재생 | 기본 합성 JPEG 4채널, 1·4·9·16분할, 0.25~4배속. 미등록 칸에는 가짜 영상을 채우지 않습니다. |
| 녹화 조회 | 선택 설치 후 C++ FFmpeg 디코딩. 최대 16개의 등록 카메라, UTC 일자와 파일별 시간 구간 조회 |
| 실시간 수신 | 별도의 로컬 MediaMTX 송출기 4채널. TCP·UDP 수신, 재접속, 선택 채널 분할 녹화 후 구간 등록 |
| 카메라 제어 | Go 가상 장비 4대에서 UDP 탐색, SOAP·PTZ 명령 일부, 프리셋, 초점, 지원 여부 확인. 실물 카메라 호환은 미검증 |
| 관심 영역 | OpenCV 환경에서 선택 채널 사각형·다각형 편집, 차영상 분석, gRPC 시작·종료 알림 |
| 탐지·추적 | 직접 학습한 소형 YOLO 방식 모델을 ONNX Runtime으로 실행. 합성 영상을 대상으로 한 오프라인 분석과 숫자 4자리 OCR |
| 출력 | 기본 WPF, 선택 설치 시 D3D11 공유 텍스처 출력. FFmpeg 디코딩은 CPU에서 수행 |

**ZIP에서 MP4와 Direct3D 켜기** — 앱을 닫고 압축을 푼 폴더에서 PowerShell 7.4 이상으로 `pwsh -File ./enable-media.ps1`을 실행합니다. 다운로드한 FFmpeg 공유 빌드의 SHA-256을 대조한 뒤 필요한 라이브러리와 도구를 설치합니다. VC++ x64 런타임이 필요합니다. 다시 열어 상단 **JPEG**와 **WPF** 버튼을 차례로 누릅니다. 이미 받은 동일한 SDK ZIP은 `-Archive`로 지정할 수 있습니다.

## 측정 결과

| 시험 | 결과 |
| --- | --- |
| 서로 다른 4개 MP4 파일의 앞뒤 탐색 | 시각 5개씩 총 20회. 요청 시각과 선택한 PTS 차이 모두 100ms 미만 |
| 720p 16채널 · 5초씩 | 복사 경로 → 버퍼 재사용 경로의 묶음 처리 시간 p95 42.08 → 27.85ms, 최대 작업 집합 677 → 463MiB |
| 합성 번호판 181개 | 기본 181개 일치. 밝기를 낮추고 흐림을 적용한 동일 장면에서 145개 일치, 36개 탐지 누락 |

부하 시험은 한 파일을 여러 디코더로 읽어 출력에 전달하는 시간을 잽니다. 실제 도로 인식률이나 모니터 표시 FPS는 측정하지 않았습니다. [시험 조건과 전체 수치](docs/verification.md)

## 소스에서 실행

Windows x64, PowerShell 7, .NET SDK 8 이상, Go 1.23, Python 3.10~3.12 x64에서 시작합니다. 기본 빌드는 전용 가상환경에 NumPy와 OpenCV를 설치합니다.

```powershell
git clone https://github.com/bcyoo/VisionDesk.git
Set-Location VisionDesk
pwsh -File ./build.ps1 -Check -Snapshot -Run
```

고급 기능을 켜려면 [설치·시험 절차](docs/runbook.md)를 참고하세요. [개발 명세](docs/specification.md) · [변경 이력](CHANGELOG.md) · [의존성](third-party/NOTICE.md)

모든 영상과 장비는 이 프로젝트에서 만든 시험용 자료입니다. 실제 촬영본과 회사 소스코드를 포함하지 않습니다.
