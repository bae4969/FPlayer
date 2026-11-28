# FPlayer

광고·자동 업데이트 체크·상주 서비스·텔레메트리 없는 클린 Windows 11 포터블 미디어 플레이어입니다.  
단일 `FPlayer.exe` 실행 파일 하나로 거의 모든 영상·음원 코덱(4K/HEVC/AV1 GPU 가속)과 한국식 SMI/SRT/ASS 자막, 오디오 전용 모드를 지원합니다.

## 주요 기능
- **클린 포터블 단일 EXE**: `.NET 10` WPF `Self-Contained SingleFile` (`win-x64`), 포터블 JSON 설정(`FPlayer.json` exe 옆 우선 → `%AppData%\FPlayer\` 폴백)
- **LGPL `libmpv` 동적 로드**: `libmpv-2.dll`(LGPL 빌드)을 정적 링크하지 않고 `%LocalAppData%\FPlayer\engine\libmpv-2.dll`에 추출·동적 로드(사용자 임의 LGPL 빌드 교체 보호, 회사 내부 사용 가능)
- **자막 & 가사**: SRT / ASS(SSA) + **한국식 SMI(SAMI) 전용 변환 파서**(CP949/UTF-8 자동 감지, 다국어 트랙 분리, HTML 스타일·`&nbsp;` 종료 싱크 변환), 자막 싱크/폰트/크기/위치 조절, `.lrc` 싱크 가사
- **탐색 & 조작**: 팟플레이어 호환 단축키 기본 + **설정 창 개별 단축키 커스터마이징**, 탐색 바 호버 썸네일 미리보기, 배속(오디오 피치 보정), 구간 반복(`[`/`]`/`\`), 프레임 이동(`D`/`F`)
- **화면 & 창 모드**: 화면 비율(`원본`/`16:9`/`4:3`/`21:9`/`1:1`), 90° 회전, 좌우 반전, 밝기/대비, 스크린샷(원본/자막 포함 저장 + 클립보드 복사), 항상 위(`Ctrl+T`), 프레임리스 미니 모드(`Ctrl+B`), 창 크기 프리셋(`1`/`2`/`3`), 오디오 전용 모드(앨범 아트·`.lrc` 가사·미니 모드)
- **Windows 11 통합 & 수동 업데이터**: `HKCU` 확장자별 개별 `ProgID` + 컬러 `.ico` 아이콘 + Win11 기본 앱 설정 직행, Win11 Fluent Dark/Light + 한국어/English, 설정 창 수동 업데이트 확인(`SHA256SUMS.txt` 검증 후 자체 교체)

## 빌드 방법
```powershell
# 1. LGPL libmpv-2.dll 및 아이콘 에셋 준비
./scripts/fetch_libmpv.ps1
./scripts/generate_icons.ps1

# 2. 테스트 실행
dotnet test tests/FPlayer.Tests/FPlayer.Tests.csproj -c Release

# 3. 단일 포터블 EXE 빌드 (temp/scratch 또는 dist)
dotnet publish src/FPlayer.App/FPlayer.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none -p:DebugSymbols=false `
  -o dist
```

## 라이선스
- FPlayer 본체: **MIT License** (`LICENSE`)
- 서드파티 엔진(`libmpv-2.dll` LGPL 빌드 등): `THIRD-PARTY-LICENSES.md` 참고
