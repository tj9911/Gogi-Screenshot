export const viewer = `<!doctype html>
<html lang="en">
<head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Gogi Screenshot</title><link rel="stylesheet" href="/view.css"><script type="module" src="/view.js"></script></head>
<body><main><header><h1>Gogi Screenshot</h1><p id="status" role="status"></p></header><img id="screenshot" hidden></main></body>
</html>`;

export const viewStyle = `:root{color-scheme:dark;font:16px/1.5 system-ui,sans-serif;color:#f3f5f5;background:#11151a}
body{margin:0} main{margin:auto;max-width:1600px;padding:clamp(14px,2.6vw,36px)}
header{margin-bottom:20px} h1{font-size:clamp(22px,3vw,31px);margin:0;color:#a7efce}
p{margin:6px 0 0;color:#d0dad7} img{max-width:100%;height:auto;display:block;margin:auto;border-radius:8px} [hidden]{display:none}`;

export const viewScript = String.raw`const ui = {
  en: {
    opening: "Opening screenshot…", unavailable: "This link has expired, was revoked, or is unavailable.",
    missing: "The full link is needed to open the screenshot.", expires: "Expires ",
    permanent: "This link has no expiry date.", alt: "Shared screenshot", failed: "The screenshot could not be opened."
  },
  th: {
    opening: "กำลังเปิดภาพ…", unavailable: "ลิงก์นี้หมดอายุ ถูกยกเลิก หรือเปิดไม่ได้",
    missing: "ต้องใช้ลิงก์เต็มเพื่อเปิดภาพ", expires: "หมดอายุ ",
    permanent: "ลิงก์นี้ไม่หมดอายุ", alt: "ภาพที่แชร์", failed: "เปิดภาพที่แชร์ไม่ได้"
  },
  ko: {
    opening: "이미지를 여는 중…", unavailable: "링크가 만료되었거나 취소되었거나 사용할 수 없습니다.",
    missing: "이미지를 열려면 전체 링크가 필요합니다.", expires: "만료 ",
    permanent: "이 링크에는 만료일이 없습니다.", alt: "공유된 스크린샷", failed: "공유 이미지를 열 수 없습니다."
  }
};
const language = navigator.language.split("-")[0];
const labels = ui[language] ?? ui.en;
document.documentElement.lang = labels === ui.en ? "en" : language;
const status = document.getElementById("status");
const image = document.getElementById("screenshot");
image.alt = labels.alt;
status.textContent = labels.opening;

const short = location.pathname === "/s";
const code = /^\/([A-Za-z0-9_-]{12})$/.exec(location.pathname)?.[1];
const tokenPattern = /^[A-Za-z0-9_-]{43}$/;
let token = short ? location.hash.slice(1) : new URLSearchParams(location.hash.slice(1)).get("key") ?? "";
if (!code && !tokenPattern.test(token)) {
  status.textContent = labels.missing;
} else {
  try {
    const digest = short ? await crypto.subtle.digest("SHA-256", new TextEncoder().encode("gogi-screenshot:v1:" + token)) : null;
    const id = digest
      ? Array.from(new Uint8Array(digest, 0, 24), byte => byte.toString(16).padStart(2, "0")).join("")
      : location.pathname.split("/").at(-1);
    let response;
    for (let attempt = 0; attempt < 3; attempt++) {
      response = await fetch(code ? "/api/short-links/" + code : "/api/files/" + id, {cache: "no-store"});
      if (response.ok || response.status !== 404 || attempt === 2) break;
      await new Promise(resolve => setTimeout(resolve, 750));
    }
    if (response.status === 404) status.textContent = labels.unavailable;
    else {
      if (!response.ok) throw new Error("Unavailable");
      if (code) {
        token = response.headers.get("X-Gogi-Share-Key") ?? "";
        if (!tokenPattern.test(token)) throw new Error("Invalid key");
      }
      const expiration = response.headers.get("X-Gogi-Expires-At");
      const expiresAt = expiration === "never" ? null : Number(expiration) * 1000;
      if (expiresAt !== null && (!Number.isFinite(expiresAt) || expiresAt <= Date.now())) {
        status.textContent = labels.unavailable;
      } else {
        const packed = new Uint8Array(await response.arrayBuffer());
        const keyBytes = Uint8Array.from(atob(token.replaceAll("-", "+").replaceAll("_", "/") + "="), char => char.charCodeAt(0));
        const key = await crypto.subtle.importKey("raw", keyBytes, "AES-GCM", false, ["decrypt"]);
        const bytes = await crypto.subtle.decrypt({name: "AES-GCM", iv: packed.subarray(0, 12)}, key, packed.subarray(12));
        const objectUrl = URL.createObjectURL(new Blob([bytes], {type: "image/png"}));
        try {
          image.src = objectUrl;
          await image.decode();
          image.hidden = false;
          status.textContent = expiresAt === null ? labels.permanent : labels.expires +
            new Intl.DateTimeFormat(undefined, {dateStyle: "medium", timeStyle: "short"}).format(expiresAt);
        } finally {
          URL.revokeObjectURL(objectUrl);
        }
      }
    }
  } catch {
    status.textContent = labels.failed;
  }
}`;
