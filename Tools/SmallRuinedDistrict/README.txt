작은 폐허 도시 구역

씬: Assets/Scenes/ExplorationBlockout.unity
위치: 기존 Exploration Map 구조물 주변 (그룹 기준 X=144, Z=522)
Hierarchy: Exploration Map > 06 Small Ruined District

추가 건물 4동:
- 1층 폐허 상점
- 일부 층 바닥이 무너진 2층 주택
- 폐작업장
- 북쪽 폐창고

기존 구조물까지 포함한 구역 범위는 약 91 x 141m, 최대 높이는 약 8m다.
기존 큰길과 연결한 낡은 아스팔트, 짧은 샛길, 끊어진 경계석, 마모된 차선,
부서진 벽과 바닥, 잔해, 녹슨 가로등 및 드문 잡초를 추가했다.
기존 구조물 위치와 플레이어 위치, 지형 높이는 유지했다.

생성일 검증: validation.txt
- 건물 4동, 새 MeshRenderer 23개, Collider 15개
- 큰길 보행 경로 150개 캡슐 검사 지점 통과
- 지형 높이 해시와 기존 구조물/플레이어 위치 보존 확인

백업: Backups/SmallRuinedDistrict-20261116-222224.unity
새 리소스: Assets/Environment/SmallRuinedDistrict/
벽 텍스처: Textures/WeatheredMasonry.png
생성 도구: 내장 image_gen
원문 프롬프트: Tools/SmallRuinedDistrict/TexturePrompt.txt
도로와 잔해에는 이전에 만든 지형 텍스처도 재사용했다.

Unity 메뉴: Alpha Project > Ruined District
- Frame District: 작업 구역에 Scene 뷰 맞추기
- Export Previews: 전체/거리/중정 렌더 PNG 출력
- Build Around Existing Structures: 이미 구역이 있으면 보존하고 다시 생성하지 않음

2026-11-18 추가 미리보기 렌더 시도는 Unity Editor 라이선스 오류로 실행되지 않았다.
저장된 씬과 메시 에셋은 남아 있다. 이번 작업은 사실적인 재질의 작은 폐허 배치이며,
맵 전체를 로우 폴리곤 스타일로 바꾸는 작업은 포함하지 않는다.
