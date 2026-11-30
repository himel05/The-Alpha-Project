산과 언덕 자연화 — 2026-11-16

적용 씬: Assets/Scenes/ExplorationBlockout.unity
활성 Terrain 8개에 실제 높이맵 수정과 경사별 텍스처 재적용을 완료했다.

기존에 솟아 있던 위치를 기반으로 산과 언덕을 다듬었다.
- 큰 브러시로 생긴 단차와 둥근 테두리를 완화
- 높은 산에 불규칙한 능선과 얕은 배수 골 추가
- 낮은 언덕과 산자락은 평지로 완만하게 연결
- 중앙 평지와 기존 건물/도로 주변, 플레이어 주변의 기존 높이 보존
- 여러 타일을 하나의 월드 높이맵으로 계산하여 경계 틈 방지
- 기존 사막 외곽 / 탁한 올리브색 중앙 표면을 새 경사에 맞춰 재적용

검증: validation.txt
최고 높이: 227.08m -> 227.59m
최대 경사 표본: 84.58도 -> 70.20도
55도 초과 표본 수: 13714 -> 8057
중앙 저지대와 기존 구조물 아래 표본의 높이 변화: 0m
타일 접합부 10곳의 최대 높이 차이: 0m

수정 전 전체 데이터 백업: Backups/Landforms-20261116-220203/Assets/
원본 높이 배열: Source/*.f32 (513 x 513, little-endian float32, [z,x], 0..1)
원본 타일 위치/크기/GUID: source-audit.txt

실제 Unity 렌더 비교:
before-overview.png / after-overview.png
before-mountains.png / after-mountains.png
before-hills.png / after-hills.png

Alpha Project > Terrain 메뉴:
Naturalize Captured Mountains and Hills: 이 작업에서 보관한 원본 높이에 같은 규칙을 다시 적용한다.
Frame Mountains and Hills: Scene 뷰를 전체 지형에 맞춘다.
Export Landform Previews: 현재 지형 미리보기를 다시 저장한다.

이후 수동으로 지형을 다듬은 경우, Naturalize 메뉴를 다시 실행하면 보관된 원본을 기준으로 재계산된다.
도구는 Editor 전용이며 에디터 재시작이나 게임 실행 시 자동으로 지형을 바꾸지 않는다.
