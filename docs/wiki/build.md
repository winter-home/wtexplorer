# 빌드와 게시

## 빌드·실행

- .NET 10 SDK가 필요하다. `dotnet build WtExplorer.slnx`로 빌드하고 `dotnet test WtExplorer.slnx`로 시험한다.
- `dotnet run --project src/WtExplorer -- [인자]`로 실행한다. 게시한 실행 파일도 같은 인자를 받는다.
  - 경로 인자는 새 탭으로 연다. 상대 경로와 환경 변수(`%USERPROFILE%` 등)는 실행한 곳을 기준으로 푼다.
  - `--light`·`--dark`는 모드를 강제한다. 주지 않으면 시스템의 앱 모드를 따른다.
  - `--session-dir <폴더>`는 세션 폴더를 바꾼다. 값을 알 수 없으면(빠짐, 두 번 줌) 그 실행은 세션을 저장하지 않는다. 시험할 때 실제 세션을 건드리지 않으려면 이 인자를 쓴다.

## 게시

- `dotnet publish src/WtExplorer -p:PublishProfile=win-x64`로 게시한다. 결과는 `src/WtExplorer/bin/Release/net10.0-windows/win-x64/publish/WtExplorer.exe` 하나다.
- 런타임을 함께 묶은 단일 실행 파일이라 설치나 .NET 런타임 없이 뜬다. 64비트(x64) Windows 11용이다.
- 버전은 `src/WtExplorer/WtExplorer.csproj`의 `Version`으로 정한다. 세션 형식의 버전과는 관계없다([세션 파일](session.md)).
