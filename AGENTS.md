# VisionDesk

- 독립 빌드 가능한 Windows x64 프로젝트입니다. 다른 저장소, 로컬 사용자 경로, 자격 증명에 의존하지 않습니다.
- 합성 장면 4개 → OpenCV 움직임 검출 → JPEG와 감지 인덱스 → Go gRPC → WPF 타임라인
- 화면 상태와 동작은 src/Workspace.cs, 바인딩은 src/Dashboard.xaml에 둡니다. UI 갱신과 장시간 작업을 분리하고 종료 시 진행 중인 작업을 정리합니다.
- 검증은 `pwsh -File ./build.ps1 -Check`로 실행합니다. 단일 시각 조회, 감지 지점 재탐색, 채널별 크롭, 두 축의 입력 제한과 동시 변경 사례를 유지합니다.
- 화면이 바뀌면 `pwsh -File ./build.ps1 -Snapshot`으로 합성 예제만 다시 렌더링하고 화면 잘림을 확인합니다. 실화면, 실명, 음성 파일, 로그, 빌드 산출물과 키는 커밋에서 제외합니다.
- 기능 경계와 시험 조건은 docs/design.md에 기록합니다.
