# 시간축과 영상 처리 구조

[첫 화면](../README.md) · [실행](runbook.md) · [시험 결과](verification.md)

```mermaid
flowchart LR
  D[Dashboard · WPF] -->|Command / Binding| VM[Workspace]
  VM -->|gRPC| G[Go Archive]
  G --> L[JSON 또는 MySQL · sqlc]
  G --> J[합성 JPEG 인덱스]
  VM -->|UTC → 파일 오프셋| F[C++ · FFmpeg]
  F -->|BGRA| R[WPF 또는 D3DImage]
  T[MediaMTX] -->|RTSP| Q[FFmpeg 프로세스 · 최신 1장]
  Q --> VM
  VM -->|선택 채널| CV[OpenCV 작업 프로세스]
  CV -->|시작 · 종료| VM
  G -->|Watch| VM
  VM -->|UDP · SOAP| V[가상 장비]
  A[합성 교통 영상] --> O[ONNX 추론 · 추적 · OCR]
  O -->|검토 영상과 사건 시각| VM
```

## 1. 한 번의 이동이 화면에 반영되는 과정

[Dashboard](../src/Dashboard.xaml)의 버튼과 시간축은 [Workspace](../src/Workspace.cs)의 명령과 상태에 연결됩니다. 별도 Messenger 없이 `INotifyPropertyChanged`와 `ICommand`를 사용합니다. 창 종료 시 타이머 중지, 작업 취소와 대기, 영상 핸들·서버 종료 순서로 정리합니다.

- `Jump`가 재생을 멈추고 이전 조회를 취소합니다. `Update`가 채널별 결과를 기다린 뒤 요청 순번이 여전히 같을 때만 교체합니다. 공통 재생 시각은 DispatcherTimer의 호출 횟수 대신 Stopwatch로 계산합니다.
- JPEG는 10fps입니다. Go 서버가 잠금 안에서 네 카메라의 자세를 복사하고 잠금을 놓은 뒤 파일을 읽습니다. 한 장이 없으면 그 채널에만 오류 상태를 보냅니다.
- MP4는 [Library](../src/Library.cs)에서 [시작, 종료) 구간을 찾습니다. 겹친 구간은 더 늦게 시작한 파일을 고릅니다. 디코더별로 기준 UTC에서 시작 시각을 뺀 값을 사용합니다. 뒤로 이동하거나 500ms를 넘겨 건너뛰면 이전 키프레임으로 이동하고 디코더를 비운 뒤 목표 이상인 첫 PTS를 찾습니다.
- 조회 요청은 순차로 처리하고 한 조회 안에서 채널을 병렬로 디코딩합니다. 네이티브 호출은 끝까지 실행될 수 있습니다. 공통 표시 전에 이전 결과를 버리며 한 배치의 대기 시간에는 가장 느린 채널이 영향을 줍니다.
- [시간축](../src/Timeline.cs) 탐색 단위는 100ms입니다. MP4 재생 중에는 분할 수에 따라 초당 최대 30·15·10회로 더 세밀하게 조회합니다. 기본 표시 버퍼는 채널당 432×198입니다.

## 2. 디코딩과 표시 소유권

[decoder.cpp](../native/decoder.cpp)는 파일·코덱·패킷·프레임·변환기를 소유합니다. C#의 SafeHandle이 디코더를 닫습니다. 호출자가 소유한 BGRA 출력 배열은 C ABI 호출 중에만 쓰며 C++에서 저장하지 않습니다.

WPF 경로는 풀에서 빌린 배열로 비트맵을 만든 후 동결해 UI에 전달합니다. MP4의 직접 출력 경로에서는 표시 중인 버퍼와 다음 쓰기 버퍼를 분리합니다. [surface.cpp](../native/surface.cpp)가 D3D11 텍스처를 갱신하고 D3D9Ex에서 연 표면을 [D3DImage](../src/Surface.cs)에 전달합니다. UI 스레드에서 잠금, 표면 연결, 변경 영역 통보, 잠금 해제 순서를 지킵니다. 장치 오류 시 WPF로 복귀하고 버튼으로 다시 시도합니다. CPU에서 GPU로 업로드하는 복사는 남습니다.

참고한 동작은 Microsoft의 [WPF와 Direct3D 상호 운용](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/performance-considerations-for-direct3d9-and-wpf-interoperability)과 [공유 텍스처](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11device-opensharedresource) 문서에서 확인할 수 있습니다.

## 3. 실시간 입력과 장비

[LiveFeed](../src/Live.cs)는 프로세스별 BGRA 출력을 정확히 한 프레임씩 읽습니다. 채널당 대기열은 한 장으로 제한합니다. 수신이 끊기면 해당 채널만 250ms에서 최대 3초 간격으로 다시 엽니다. 녹화는 별도 프로세스가 재인코딩 없이 키프레임에 맞춰 분할합니다. 정지 후 CSV 구간을 읽어 녹화 요청 당시의 PC UTC에 더합니다. 카메라의 절대 촬영 시각과는 오차가 있을 수 있습니다.

[DevicePanel](../src/DevicePanel.cs)은 조이스틱 벡터를 정규화합니다. 입력 해제나 선택 변경 시 이전 대기 명령을 무효화하고 정지를 보냅니다. [가상 장비](../server/lab.go)는 로컬 UDP 단일 주소로 탐색하며 SOAP 요청 일부와 시험용 상태 필드를 지원합니다. 줌과 회전은 합성 영상의 크롭으로 표현합니다. 실제 렌즈·인증·멀티캐스트 탐색은 대상에서 제외했습니다.

## 4. 분석과 저장

- 기본 샘플에는 [scenes.py](../analysis/scenes.py)가 미리 그린 영역이 있습니다. 새 ROI는 해당 채널의 표시 좌표를 432×198로 환산해 저장합니다. 그레이스케일 3프레임에서 앞·뒤 차영상을 비교하고 다각형 밖과 작은 변화를 제거합니다. 감지 상태가 바뀌면 가운데 프레임 시각을 사용합니다.
- [Motion](../src/Motion.cs)은 선택 채널에서 최신 프레임만 Python에 전달합니다. 분석 중에는 중간 비트맵을 유지합니다. [이벤트 서버](../server/events.go)는 UID 중복을 걸러 냅니다. 구독자당 64개 한도를 넘으면 해당 스트림을 종료합니다. UTC 녹화 조회로 다시 확인할 수 있습니다. 로컬 JSON은 최근 5천 건, MySQL 조회는 한 번에 1천 건까지입니다.
- [train.py](../analysis/train.py)는 192×96 합성 장면을 24×12 격자로 나눠 차량·번호판·보행자마다 점수와 상자 좌표를 예측합니다. [roads.py](../analysis/roads.py)가 추론 결과의 중복 상자를 줄이고 IoU로 같은 객체를 연결합니다. 차량 중심이 관심 영역에서 2초간 머문 경우와 보행자가 횡단보도 밖에서 도로 반대편으로 이동한 경우를 검토 대상으로 기록합니다. 고정된 합성 장면용 규칙입니다.
- `visiondesk` 서버는 앱별 자식 프로세스입니다. 통신은 로컬 루프백으로 제한합니다. 독립된 여러 앱이 하나의 JSON을 동시에 수정하는 용도로 설계하지 않았습니다.
