# 인수인계 — VRSwordMaster (Unity VR 리듬 검술 게임) (2026-11-30 작성)

> 교육기관 계정 만료에 대비해 작성한 인수인계 문서입니다.

## 한 줄 요약
노트를 검으로 베는 VR 리듬 게임입니다. Beat Sage 채보, 곡 선택 카드, 피버 타임(마젠타 배경과 별자리), 햅틱을 지원합니다.

## 환경
- Unity **6000.3.10f1**, XR Interaction Toolkit / XR Hands
- GitHub: `https://github.com/SeoSuHyeon1213/VRSwordMaster`
- 별도 지침 문서(CLAUDE.md)는 없습니다. 이 문서가 유일한 인수인계 자료입니다.

## 지금 상태 (2026-11-30 기준)
- 마지막 커밋: 피버 배경 마젠타 색조, 별자리 추가, 영상 멈춤 수정 (origin과 동기화됨)
- **커밋하지 않은 변경 7개**: `GameScene.unity`, `ProjectSettings.asset`, Orbitron 폰트 에셋, 그리고 PerformanceTest 관련 json 삭제
- **GitHub에 올리지 않은 로컬 브랜치 5개**가 있습니다. 필요하면 push하거나 정리하세요.
  - `feature/beat-sage-charts`, `feature/gameplay-updates`, `fix/chart-sync`, `fix/song-clock-sync`, `intro-video-recording`
  - main에 이미 들어갔는지는 `git branch --merged main`으로 확인할 수 있습니다.

## 소개 영상 작업 (`IntroVideo/`, git 미추적)
- `콘티_초안.md`, `편집_방향.md`: 편집 방향 문서
- `RoughCut_v1.xml`: 편집 프로그램에서 불러오는 러프컷
- `Recordings/`: 1인칭(FirstPerson)과 시네마틱(Cinematic) 녹화 4테이크. 최종 채택은 `Take_1130_182548`
- **이 폴더는 git에 올라가지 않습니다.** 영상 파일이 크니 외장 드라이브나 클라우드에 따로 백업하세요.

## 다음 할 일
- [ ] 러프컷을 바탕으로 소개 영상 편집 마무리
- [ ] 남은 로컬 변경과 브랜치 정리
- [ ] 실기기(Quest)에서 피버에서 일반 영상으로 넘어갈 때 멈춤이 재발하는지 확인
- [ ] 루트의 `._*.csproj` 파일은 Mac이 만든 찌꺼기입니다. Unity가 이상하게 동작하면 Unity를 닫고 지우세요.
