import {viewer, viewStyle, viewScript} from "./viewer.mjs";

const hoursAllowed = new Set(["1", "6", "24", "72", "never"]);
const maxSize = 20 * 1024 * 1024;
const tokenPattern = /^[A-Za-z0-9_-]{43}$/;
const idPattern = /^[a-f0-9]{48}$/;
const shareRoute = /^\/s\/([a-f0-9]{48})$/;
const fileRoute = /^\/api\/files\/([a-f0-9]{48})$/;
const revokeRoute = /^\/api\/shares\/([a-f0-9]{48})$/;
const shortRoute = /^\/api\/short-links\/([A-Za-z0-9_-]{12})$/;
const privateHeaders = {
  "Cache-Control": "private, no-store",
  "Referrer-Policy": "no-referrer",
  "X-Content-Type-Options": "nosniff",
  "X-Robots-Tag": "noindex, nofollow, noarchive"
};

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    try {
      if (request.method === "GET" && url.pathname === "/api/connection") {
        return await checkConnection(request, env);
      }
      if (request.method === "POST" && url.pathname === "/api/shares") {
        return await createShare(request, env, url.searchParams);
      }
      const revoke = revokeRoute.exec(url.pathname);
      if (request.method === "DELETE" && revoke) {
        return await revokeShare(request, env, revoke[1]);
      }
      const short = shortRoute.exec(url.pathname);
      if (short && !url.search) {
        if (request.method === "PUT") return await publishShortLink(request, env, short[1]);
        if (request.method === "GET") return await readShortLink(env, short[1]);
      }
      if (request.method !== "GET") return empty(405);
      if (shareRoute.test(url.pathname)) {
        return new Response(viewer, {headers: {
          ...privateHeaders,
          "Content-Type": "text/html; charset=utf-8",
          "Content-Security-Policy": "default-src 'none'; script-src 'self'; style-src 'self'; img-src blob:; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'"
        }});
      }
      if (url.pathname === "/view.js") {
        return new Response(viewScript, {headers: {...privateHeaders, "Content-Type": "text/javascript; charset=utf-8"}});
      }
      if (url.pathname === "/view.css") {
        return new Response(viewStyle, {headers: {...privateHeaders, "Content-Type": "text/css; charset=utf-8"}});
      }
      const match = fileRoute.exec(url.pathname);
      if (match) return await readShare(env, match[1]);
      return empty(404);
    } catch {
      return json({error: "storage_unavailable"}, 503);
    }
  }
};

async function checkConnection(request, env) {
  const service = "gogi-screenshot-share/1";
  if (!request.headers.has("Authorization")) return json({service, authenticated: false, shortLinks: true}, 200);
  if (!acceptedToken(request, env.UPLOAD_TOKEN)) return json({error: "unauthorized"}, 401);

  // Check both bindings without creating a share or reading any uploaded image.
  await Promise.all([
    env.SHARES.get("connection-check"),
    isRevoked(env, "connection-check")
  ]);
  return json({service, authenticated: true, shortLinks: true}, 200);
}

function hash(text) {
  return crypto.subtle.digest("SHA-256", new TextEncoder().encode(text));
}

async function codeShareId(code) {
  const digest = await hash("gogi-screenshot:code-id:v2:" + code);
  return Array.from(new Uint8Array(digest, 0, 24), byte => byte.toString(16).padStart(2, "0")).join("");
}

async function shareCode(key) {
  const digest = await hash("gogi-screenshot:code:v2:" + key);
  return btoa(String.fromCharCode(...new Uint8Array(digest, 0, 9))).replaceAll("+", "-").replaceAll("/", "_");
}

async function publishShortLink(request, env, code) {
  if (!acceptedToken(request, env.UPLOAD_TOKEN)) return json({error: "unauthorized"}, 401);
  const key = request.headers.get("X-Gogi-Share-Key") ?? "";
  if (!tokenPattern.test(key) || code !== await shareCode(key)) return json({error: "invalid_request"}, 400);
  const id = await codeShareId(code);
  const existing = await readShare(env, id);
  if (!existing.ok) return existing;
  const expiry = existing.headers.get("X-Gogi-Expires-At");
  await existing.body.cancel();

  const alias = "code:" + id;
  if (await env.SHARES.get(alias) === key) return empty(204);
  // KV requires an absolute expiration to be at least 60 seconds in the future.
  if (expiry !== "never" && Number(expiry) <= now() + 65) return json({error: "expires_soon"}, 409);
  await env.SHARES.put(alias, key, expiry === "never" ? {} : {expiration: Number(expiry)});
  if (await isRevoked(env, id)) {
    await env.SHARES.delete(alias);
    return empty(410);
  }
  return empty(204);
}

async function readShortLink(env, code) {
  const id = await codeShareId(code);
  const key = await env.SHARES.get("code:" + id);
  if (typeof key !== "string" || !tokenPattern.test(key)) return empty(404);
  const picture = await readShare(env, id);
  if (!picture.ok) return picture;
  const headers = new Headers(picture.headers);
  headers.set("X-Gogi-Share-Key", key);
  return new Response(picture.body, {headers});
}

async function isRevoked(env, id) {
  return Boolean(await env.REVOCATIONS.withSession("first-primary")
    .prepare("SELECT 1 FROM revoked_shares WHERE id = ?").bind(id).first());
}

async function readShare(env, id) {
  const {value, metadata} = await env.SHARES.getWithMetadata(id, "stream");
  if (!value) return empty(404);
  const expiry = metadata?.expiresAt;
  if ((expiry !== null && (!Number.isSafeInteger(expiry) || expiry <= now())) ||
      await isRevoked(env, id)) {
    await value.cancel().catch(() => {});
    return empty(404);
  }
  return new Response(value, {headers: {
    ...privateHeaders,
    "Content-Type": "application/octet-stream",
    "X-Gogi-Expires-At": expiry === null ? "never" : String(expiry)
  }});
}

async function revokeShare(request, env, id) {
  if (!acceptedToken(request, env.UPLOAD_TOKEN)) return json({error: "unauthorized"}, 401);
  await env.REVOCATIONS.prepare("INSERT INTO revoked_shares (id, revoked_at) VALUES (?, ?) ON CONFLICT(id) DO NOTHING")
    .bind(id, now()).run();
  await Promise.all([env.SHARES.delete("code:" + id), env.SHARES.delete(id)]);
  return empty(204);
}

function acceptedToken(request, expected) {
  const header = request.headers.get("Authorization") ?? "";
  const token = header.slice(7);
  if (!header.startsWith("Bearer ") || !tokenPattern.test(token) ||
      typeof expected !== "string" || !tokenPattern.test(expected)) return false;
  let difference = 0;
  for (let i = 0; i < expected.length; i++) difference |= token.charCodeAt(i) ^ expected.charCodeAt(i);
  return difference === 0;
}

async function createShare(request, env, parameters) {
  if (!acceptedToken(request, env.UPLOAD_TOKEN)) return json({error: "unauthorized"}, 401);
  const hours = parameters.get("hours");
  const id = parameters.get("id") ?? Array.from(crypto.getRandomValues(new Uint8Array(24)),
    byte => byte.toString(16).padStart(2, "0")).join("");
  if (!hoursAllowed.has(hours) || !idPattern.test(id) ||
      request.headers.get("Content-Type") !== "application/octet-stream" ||
      !request.body) return json({error: "invalid_request"}, 400);
  if (Number(request.headers.get("Content-Length")) > maxSize) return json({error: "too_large"}, 413);
  const reader = request.body.getReader();
  const chunks = [];
  let size = 0;
  for (;;) {
    const part = await reader.read();
    if (part.done) break;
    size += part.value.byteLength;
    if (size > maxSize) {
      await reader.cancel().catch(() => {});
      return json({error: "too_large"}, 413);
    }
    chunks.push(part.value);
  }
  if (size <= 28) return json({error: "invalid_request"}, 400);
  const body = new Uint8Array(size);
  let offset = 0;
  for (const chunk of chunks) {
    body.set(chunk, offset);
    offset += chunk.byteLength;
  }
  if (await isRevoked(env, id)) return json({error: "revoked"}, 410);
  const expiresAt = hours === "never" ? null : now() + Number(hours) * 3600;
  await env.SHARES.put(id, body.buffer, expiresAt === null
    ? {metadata: {expiresAt}}
    : {expiration: expiresAt, metadata: {expiresAt}});
  if (await isRevoked(env, id)) {
    // A deletion may have arrived while the KV write was in progress.
    await env.SHARES.delete(id);
    return json({error: "revoked"}, 410);
  }
  return json({path: "/s/" + id, expiresAt}, 201);
}

function now() {
  return Math.floor(Date.now() / 1000);
}

function empty(status) {
  return new Response(null, {status, headers: privateHeaders});
}

function json(body, status) {
  return Response.json(body, {status, headers: privateHeaders});
}
