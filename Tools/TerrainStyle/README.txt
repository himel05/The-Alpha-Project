포스트 아포칼립스 터레인 표면 — 2026-11-16

적용 씬: Assets/Scenes/ExplorationBlockout.unity
범위: 기존 활성 Terrain 8개, 전체 3000 x 3000m 범위의 XZ 중심 (500, 700).

외곽은 모래와 건조한 자갈·갈라진 흙, 중앙은 낮은 채도의 올리브색 이끼와
부서진 콘크리트 질감으로 구성했다. 중앙에는 희미하게 끊어진 도로 흔적이 있다.
경사면은 마른 흙 비중을 높이고, 전환 경계는 월드 좌표 노이즈로 부드럽게 섞었다.
지형 높이, 기존 오브젝트 배치, 조명은 유지했다.

리소스: Assets/Environment/PostApocalypticTerrain/
  Textures/ : 내장 ImageGen으로 생성한 원본 색상 텍스처 PNG 4개
  Normals/  : 동일 원본의 복사본. Unity Normal Map importer가 미세 노멀을 계산한다.
  Layers/   : TerrainLayer 4개, 8m 또는 10m 반복, 무광 smoothness 0.045
  WastelandTerrain.mat : URP Terrain/Lit 재질

제작 프롬프트 전문: Tools/TerrainTexturePrompts.json
실제 Unity 렌더: overview.png, city.png, surface.png
검증 기록: validation.txt
  높이 SHA-256 적용 전후 일치, 모든 레이어 가중치 유효,
  공유 타일 경계의 레이어별 가중치 차이 0.

원본 백업: Backups/TerrainStyle-Before-20261116/Assets/
추가 적용 시점의 백업: Backups/TerrainStyle-날짜-시각/
백업은 Unity가 중복 에셋으로 인식하지 않도록 Assets 밖에 보관한다.

Unity 메뉴: Alpha Project > Terrain
  Apply Wasteland and Muted City: 현재 씬을 백업하고 이 스타일로 다시 칠한다.
  Frame Styled Map: 전체 터레인이 보이도록 Scene 뷰를 맞춘다.
  Export Surface Previews: 현재 상태의 미리보기 PNG를 이 폴더에 저장한다.

일반 편집은 Terrain > Paint Texture에서 각 레이어를 골라 진행할 수 있다.
Apply 메뉴를 다시 실행하면 수동으로 칠한 표면도 스타일 규칙으로 다시 계산된다.
스크립트는 Editor 전용이며 실행 중 자동으로 지형을 다시 칠하지 않는다.
