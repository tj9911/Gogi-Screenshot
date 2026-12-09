<p align="center"><img src="Editor/icons/bacon-128.png" width="88" height="88" alt="노란색 배경의 Gogi Screenshot 베이컨 로고"></p>
<h1 align="center">Gogi Screenshot</h1>
<p align="center"><a href="README.md">ไทย</a> · <a href="README.en.md">English</a> · <a href="README.ko.md">한국어</a></p>

<p align="center"><strong><a href="https://github.com/tj9911/Gogi-Screenshot/releases/download/v1.10.0/Gogi-Screenshot-v1.10.0-win-x64.zip">⬇ Windows용 ZIP 다운로드 · v1.10.0</a></strong></p>

Windows에서 모니터 하나, 모든 모니터 또는 특정 창을 캡처할 수 있습니다. 이미지를 자르고 텍스트나 강조 표시를 추가한 뒤 PNG 또는 PDF로 저장하세요. 앱은 한국어, 영어, 태국어를 지원합니다.

**브러시**로 불투명한 선을 그리거나 **흐리게**, **모자이크**를 선택해 필요한 부분을 드래그하세요. 세 도구 모두 크기를 조절할 수 있고 **실행 취소**를 지원합니다.

## 편집 화면 미리 보기 · v1.10.0

![한국어 메뉴에서 불투명 브러시, 흐리게, 모자이크 사용 예시를 보여 주는 Gogi Screenshot v1.10.0 편집 화면](docs/images/editor-v1.10.0-ko.png)

## 시작하기

1. 위 링크에서 **Gogi-Screenshot-v1.10.0-win-x64.zip**을 다운로드하고 Windows에서 **모두 압축 풀기**를 선택합니다.
2. 압축을 푼 폴더에서 **Gogi Screenshot.exe**를 실행합니다. `Editor` 폴더는 실행 파일 옆에 둡니다.
3. **화면 바로 캡처**, **화면 또는 창 선택**, **모든 화면 캡처** 중에서 고릅니다. 편집기에서 바로 저장하거나 원하는 부분을 편집할 수 있습니다.
4. **설정 → 앱 언어**에서 언어를 바꿀 수 있습니다. **단축키**에서 전역 단축키를 설정합니다.

Windows 11 또는 Windows 10 버전 2004 이상(x64)이 필요합니다. 앱에서 WebView2를 요청하면 [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/#download)을 설치하세요.

## 짧은 링크로 이미지 공유하기

캡처, 편집, 저장은 PC에서 바로 할 수 있습니다. 다른 사람에게 링크를 보내고 싶을 때 Cloudflare를 설정하세요. 앱은 내 Cloudflare 계정에 공유 서비스를 만들고 이미지를 저장합니다. 받는 사람은 브라우저에서 링크를 열면 됩니다.

### Cloudflare 처음 설정하기

1. 앱에서 **설정 → Cloudflare 연결 → Cloudflare 자동 설정**을 선택한 뒤 **API 토큰 페이지 열기**를 누릅니다.
2. Cloudflare에 로그인하거나 계정을 만듭니다. **Create Token → Create Custom Token**을 선택합니다. 토큰은 앱이 공유 서비스를 만들 수 있도록 권한을 부여하는 코드입니다. 아래의 **Account** 권한을 추가하고 **Account Resources**에서 사용할 계정만 선택합니다. [Cloudflare API 토큰 만들기 안내](https://developers.cloudflare.com/fundamentals/api/get-started/create-token/)
3. 토큰을 복사해 앱에 붙여넣고 **계정 찾기**를 누릅니다. 계정과 이미지 보기 페이지 이름을 선택한 뒤 **서비스 만들고 연결**을 누릅니다. 앱이 Worker, 이미지 저장소(KV), 공유 취소용 데이터베이스(D1), Pages 뷰어를 만듭니다. 설정이 끝나면 Cloudflare에서 설정용 API 토큰을 취소해도 됩니다. 이후 업로드에는 앱이 관리하는 별도 인증 정보가 사용됩니다.
4. 설정이 도중에 중단되면 같은 계정과 프로젝트 이름으로 다시 시도합니다.

| Account permission | Access |
| --- | --- |
| Account Settings | Read |
| Workers Scripts | Edit |
| Workers KV Storage | Edit |
| D1 | Edit |
| Cloudflare Pages | Edit |

### 링크 보내기

1. 편집기에서 **링크 복사**를 누릅니다. 유효 기간을 1시간, 6시간, 24시간, 72시간 또는 **만료 없음**으로 설정합니다.
2. **공유하고 링크 복사**를 누르면 편집한 이미지가 업로드되고 전체 링크가 복사됩니다. **링크 줄이기**를 누르면 `https://your-viewer.pages.dev/code` 형식의 짧은 링크가 복사됩니다.
3. 공유를 중단하려면 **설정 → 공유한 링크 → 공유 취소**로 이동합니다. 같은 이미지의 전체 링크와 짧은 링크가 함께 닫힙니다.

공유를 선택할 때 이미지를 업로드하며 파일당 최대 20 MB까지 지원합니다. 링크를 줄이면 내 Worker가 링크 유효 기간 동안 이미지 키를 보관합니다. 링크를 받은 사람은 유효 기간 동안 이미지를 열 수 있습니다.

## 소스에서 빌드하기

.NET 8 SDK를 설치한 Windows에서 프로젝트 폴더를 PowerShell로 열고 실행합니다.

```powershell
dotnet publish .\GogiScreenCapture.csproj -c Release -r win-x64 --self-contained true -o .\publish
```

`publish` 폴더에서 `Gogi Screenshot.exe`를 실행합니다. Cloudflare를 직접 설정하려면 [ShareService 안내(태국어)](ShareService/README.md)를 참고하세요.
