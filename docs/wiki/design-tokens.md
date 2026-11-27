# 디자인 토큰

색은 `src/WtExplorer/Theme`의 역할 토큰으로만 지정한다. XAML과 코드에 색 값을 직접 쓰지 않는다. 투명 배경은 예외다. Mica가 비쳐야 하는 상단 띠와 창 배경은 `Transparent`를 그대로 쓴다.

## 역할

- `Surface.Body`: 주소 줄부터 상태 표시줄까지 본문 영역의 배경.
- `Text.Primary`, `Text.Secondary`: Fluent 컨트롤 밖에서 직접 그리는 영역의 기본 글자와 보조 글자.
- `Border.Subtle`: 영역을 나누는 가는 선.
- `Fill.Hover`: 그룹·탭 줄에서 포인터가 올라간 항목과 버튼의 배경.
- `Fill.Selected`: 선택된 그룹 항목과 눌린 버튼의 배경. 선택된 탭은 본문과 이어지도록 `Surface.Body`를 쓴다.
- `Fill.Checked`: 본문 영역에서 켜진 전환 버튼의 배경. `Fill.Selected`는 라이트 모드의 본문 배경 위에서 보이지 않는다.
- `Group.*`: 그룹을 구분하는 색 팔레트.

## 치수

창 틀에서 반복되는 치수는 `Theme/Metrics.xaml`의 리소스로만 지정한다.

- `Chrome.GroupRowHeight`: 제목 표시줄 자리에 놓이는 그룹 줄의 높이.
- `Chrome.TabRowHeight`: 그 아래 탭 줄의 높이.

## 규칙

- 라이트·다크 사전은 같은 키를 모두 정의한다. 한쪽에만 있는 키는 다른 모드에서 조회에 실패한다.
- `Surface.Body`는 내장 탐색기 뷰가 그리는 배경색과 같게 유지한다. 다르면 뷰와 틀 사이에 이음매가 보인다.
- 그룹 색의 종류는 로직 라이브러리의 `GroupColor`가 정하고, 값마다 같은 이름의 `Group.*` 토큰을 둔다. 모드마다 값이 달라야 하므로 임의 색은 허용하지 않는다.
- 강조색은 토큰을 만들지 않고 시스템 강조색을 쓴다.
- Fluent 테마 컨트롤이 스스로 정하는 색은 덮어쓰지 않는다.
