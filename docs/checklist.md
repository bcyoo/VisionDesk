# 버전별 체크리스트

[명세](specification.md) · [설계](design.md) · [첫 화면](../README.md)

- [x] 0.1 합성 카메라 네 대, 감지 시작 5건과 시간 이동, 가상 PTZ, Windows CI
- [x] 0.2 공통 시계, 채널별 실패 처리, 1,000회 탐색과 종료
- [x] 0.3 MP4·PTS 탐색, 디코더 해제, 구간 경계
- [x] 0.4 녹화 카탈로그와 시간축, DB 통합 시험
- [x] 0.5 RTSP와 재접속, 녹화, 라이브 전환
- [x] 0.6 가상 장비 및 PTZ 명령 검증
- [x] 0.7 ROI와 실시간 움직임 이벤트 구독
- [x] 0.8 합성 입력 탐지, 추적, 영역 판정과 문자 인식
- [x] 0.9 GPU 출력과 성능 비교
- [x] 1.0 통합 회귀, 별도 폴더 복제·빌드, 보고서, 배포
- [ ] 실제 ONVIF 장비 호환성 확인
- [ ] 1시간·8시간·24시간 장시간 시험

- [ ] 다중 제조사 PTZ 및 실제 렌즈 동작
- [ ] 실도로 차량·보행자 및 한글 번호판 정확도
- [ ] 실제 그래픽 드라이버 재시작 시 표시 복구
- [ ] 16대 독립 RTSP 수신과 장시간 화면 출력

## v1.0 재현 자료

[시험 절차](runbook.md) · [검증 기록](verification.md) · [전체 수치](benchmark.csv) · [배포 파일](https://github.com/bcyoo/VisionDesk/releases/tag/v1.0.0) · [기본 Windows CI](https://github.com/bcyoo/VisionDesk/actions)

기본 CI는 합성 장면과 JSON 모드에서 동작합니다. 네이티브·GPU, 외부 DB, RTSP와 학습은 별도 Windows 시험입니다. 0.9의 처리량은 파일 기반 짧은 시험에 한정합니다.
