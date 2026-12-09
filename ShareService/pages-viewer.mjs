const privateHeaders = {
  "Cache-Control": "private, no-store",
  "Referrer-Policy": "no-referrer",
  "X-Content-Type-Options": "nosniff",
  "X-Robots-Tag": "noindex, nofollow, noarchive"
};

export default {
  async fetch(request) {
    if (request.method !== "GET") return response(null, 405);
    const url = new URL(request.url);
    if (url.search) return response(null, 404);
    switch (url.pathname) {
      case "/api/viewer":
        return Response.json({service: "gogi-screenshot-viewer/2", originHash}, {headers: privateHeaders});
      case "/view.js":
        return response(viewScript, 200, "text/javascript; charset=utf-8");
      case "/view.css":
        return response(viewStyle, 200, "text/css; charset=utf-8");
    }
    if (url.pathname === "/" || url.pathname === "/s" || /^\/[A-Za-z0-9_-]{12}$/.test(url.pathname)) {
      return new Response(viewer, {headers: {
        ...privateHeaders,
        "Content-Type": "text/html; charset=utf-8",
        "Content-Security-Policy": "default-src 'none'; script-src 'self'; style-src 'self'; img-src blob:; connect-src 'self'; base-uri 'none'; frame-ancestors 'none'"
      }});
    }
    const code = /^\/api\/short-links\/[A-Za-z0-9_-]{12}$/.test(url.pathname);
    if (!code && !/^\/api\/files\/[a-f0-9]{48}$/.test(url.pathname)) return response(null, 404);
    try {
      // Forward only a viewer request. Browser headers and upload credentials are never forwarded.
      const file = await fetch(upstream + url.pathname, {
        cache: "no-store", redirect: "manual", headers: {"Accept": "application/octet-stream"}
      });
      const expiry = file.headers.get("X-Gogi-Expires-At");
      const key = code ? file.headers.get("X-Gogi-Share-Key") : null;
      if (file.status === 200 && file.headers.get("Content-Type") === "application/octet-stream" &&
          (!code || /^[A-Za-z0-9_-]{43}$/.test(key ?? "")) &&
          (expiry === "never" || /^\d+$/.test(expiry ?? ""))) {
        const headers = new Headers({
          ...privateHeaders, "Content-Type": "application/octet-stream", "X-Gogi-Expires-At": expiry
        });
        if (code) headers.set("X-Gogi-Share-Key", key);
        return new Response(file.body, {headers});
      }
      await file.body?.cancel();
      return response(null, file.status === 404 ? 404 : 503);
    } catch {
      return response(null, 503);
    }
  }
};

function response(body, status, type) {
  const headers = new Headers(privateHeaders);
  if (type) headers.set("Content-Type", type);
  return new Response(body, {status, headers});
}
