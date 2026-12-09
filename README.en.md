<p align="center"><img src="Editor/icons/bacon-128.png" width="88" height="88" alt="Gogi Screenshot bacon logo on a yellow background"></p>
<h1 align="center">Gogi Screenshot</h1>
<p align="center"><a href="README.md">ไทย</a> · <a href="README.en.md">English</a> · <a href="README.ko.md">한국어</a></p>

<p align="center"><strong><a href="https://github.com/tj9911/Gogi-Screenshot/releases/download/v1.10.0/Gogi-Screenshot-v1.10.0-win-x64.zip">⬇ Download the Windows ZIP · v1.10.0</a></strong></p>

Capture one monitor, all monitors, or a specific window on Windows. Crop the image, add text or highlights, and save as PNG or PDF. The app is available in English, Thai, and Korean.

Use **Brush** to draw opaque strokes, or drag **Blur** or **Mosaic** over the area you want to change. All three tools support adjustable stroke width and **Undo**.

## Editor preview · v1.10.0

![Gogi Screenshot v1.10.0 editor with English menus and examples of the opaque brush, blur, and mosaic](docs/images/editor-v1.10.0-en.png)

## Get started

1. Download **Gogi-Screenshot-v1.10.0-win-x64.zip** from the link above and choose **Extract All** in Windows.
2. Open **Gogi Screenshot.exe** from the extracted folder. Keep the `Editor` folder next to the EXE.
3. Choose **Capture screen now**, **Choose screen or window**, or **Capture all screens**. The editor lets you save the image as-is or make changes first.
4. Open **Settings → App language** to switch languages. Set global shortcuts under **Keyboard shortcuts**.

Requires Windows 11 or Windows 10 version 2004 or later (x64). If the app asks for WebView2, install [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/#download).

## Share an image with a short link

Taking screenshots, editing, and saving work locally. Set up Cloudflare when you want other people to open a shared image. The app sets up sharing and stores images in your Cloudflare account. Recipients open the link in their browser.

### Set up Cloudflare once

1. In the app, open **Settings → Connect Cloudflare → Set up Cloudflare automatically**, then choose **Open the API Tokens page**.
2. Sign in to Cloudflare or create an account. Choose **Create Token → Create Custom Token**. A token gives the app the permissions it needs to set up sharing. Add the **Account** permissions below and select only the account you intend to use under **Account Resources**. [Cloudflare's guide to creating a token](https://developers.cloudflare.com/fundamentals/api/get-started/create-token/)
3. Paste the token into the app and choose **Find accounts**. Select your account, pick a name for your viewer, and choose **Create services and connect**. The app creates a Worker, image storage (KV), a database for revoking links (D1), and a Pages viewer. You can revoke the setup API token in Cloudflare after setup. The app manages a separate credential for future uploads.
4. If setup stops midway, retry with the same account and viewer project name.

| Account permission | Access |
| --- | --- |
| Account Settings | Read |
| Workers Scripts | Edit |
| Workers KV Storage | Edit |
| D1 | Edit |
| Cloudflare Pages | Edit |

### Send a link

1. With the image open in the editor, select **Copy link**. Choose 1, 6, 24, or 72 hours, or **Never expires**.
2. Select **Share and copy link** to upload the edited image and copy the full URL. Then select **Shorten link** for a URL such as `https://your-viewer.pages.dev/code`.
3. To disable a link, open **Settings → Shared links → Revoke sharing**. This closes both versions of the URL for the same image.

Images upload when you choose to share, with a 20 MB limit per image. When you shorten a link, your Worker stores that image’s key for the lifetime of the link. Anyone with the link can open the image while the link is active.

## Build from source

Run this from the project folder in PowerShell on Windows with the .NET 8 SDK installed.

```powershell
dotnet publish .\GogiScreenCapture.csproj -c Release -r win-x64 --self-contained true -o .\publish
```

Open `Gogi Screenshot.exe` in the `publish` folder. For manual Cloudflare setup, see the [ShareService guide (Thai)](ShareService/README.md).
