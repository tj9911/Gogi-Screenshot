const maxCiphertext = 20 * 1024 * 1024;

export async function shareScreenshot(png, hours) {
  if (png.size + 28 > maxCiphertext) throw new Error("share_too_large");
  const key = await crypto.subtle.generateKey({name: "AES-GCM", length: 256}, true, ["encrypt"]);
  const keyBytes = new Uint8Array(await crypto.subtle.exportKey("raw", key));
  const nonce = crypto.getRandomValues(new Uint8Array(12));
  const cipher = await crypto.subtle.encrypt({name: "AES-GCM", iv: nonce}, key, await png.arrayBuffer());
  const keyParam = btoa(String.fromCharCode(...keyBytes)).replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/, "");
  return requestShareService("/share-upload", {
    method: "POST",
    headers: {"X-Gogi-Share-Hours": hours, "X-Gogi-Share-Key": keyParam, "Content-Type": "application/octet-stream"},
    body: new Blob([nonce, cipher])
  });
}

export async function requestShareService(path, options) {
  const response = await fetch(path, options);
  const result = await response.json();
  if (!response.ok) throw Object.assign(new Error(result.error), {step: result.step, code: result.code});
  return result;
}
