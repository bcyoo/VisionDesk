# VisionDesk 동작 원리

합성 장면 4개 → OpenCV 움직임 검출 → JPEG와 감지 인덱스 → Go gRPC → WPF 타임라인

## 조회와 표시의 일관성

WPF에서 슬라이더가 이동하면 새 순번을 발급합니다. Go 서버는 한 요청에 포함된 프레임 번호 하나로 카메라 네 대를 조회합니다. 대기 중 더 최근의 이동이 들어오면 이전 응답을 폐기합니다. 네 채널이 준비된 뒤에만 화면을 교체합니다.

- 10초 분량을 100개 시점으로 표현합니다. 인덱스 0~99는 0.0~9.9초에 해당합니다.
- 서버는 카메라별 방향과 확대율을 잠금 아래 복사하고 파일 읽기 전에 잠금을 해제합니다.
- 방향은 두 축을 각각 −1~1로 제한합니다. 한 번에 최대 0.25씩 이동하며 확대율은 1~4배입니다. 원본 전체를 보는 1배에서는 이동해도 잘리는 영역이 없습니다.

## 움직임 감지

[합성 영상 생성기](../analysis/scenes.py)는 차량과 도로를 코드로 그리고 카메라마다 다른 다각형을 지정합니다. 세 프레임에서 나온 두 차영상을 이진화합니다. 두 차영상의 공통 변화와 이동하는 물체의 앞뒤 가장자리가 가까운 경우를 함께 검사합니다. 관심 영역 밖과 작은 잡음을 제외하고 감지 상태가 꺼짐에서 켜짐으로 바뀐 프레임을 마커로 표시합니다.

이 시험은 영상 처리와 탐색의 연결을 점검합니다. 실제 도로에서의 객체 인식 정확도를 측정하지 않습니다.

## 실행 경계

Go 서버는 127.0.0.1의 임시 포트를 사용합니다. WPF 앱이 표준 입력을 닫으면 서버도 종료합니다. 실행 폴더에는 archive.exe와 scenes 하위 폴더가 필요합니다. 동영상 디코더 대신 생성된 JPEG 시퀀스를 읽습니다.

## 통신 코드 재생성

프로토콜을 변경한 경우 저장소 루트에서 아래 명령으로 Go 바인딩을 갱신합니다. C# 코드는 빌드할 때 자동으로 생성합니다.

```powershell
go install google.golang.org/protobuf/cmd/protoc-gen-go@v1.35.2
go install google.golang.org/grpc/cmd/protoc-gen-go-grpc@v1.5.1
protoc -Iapi --go_out=server --go_opt=module=visiondesk --go-grpc_out=server --go-grpc_opt=module=visiondesk api/playback.proto
```

기존 Python 환경에 requirements.txt의 두 패키지가 설치돼 있다면 VISION_PYTHON 환경변수에 python.exe의 절대 경로를 지정하면 됩니다.

## 다시 확인하기

`pwsh -File ./build.ps1 -Check`를 실행합니다. [검증 코드](../src/Checks.cs)는 실패하면 0이 아닌 종료 코드를 반환합니다.

[첫 화면으로 돌아가기](../README.md)
