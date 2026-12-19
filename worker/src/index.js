// Widgal's iPhone feed, deployed by Widgal into the user's own free Cloudflare account. Widgal on the PC PUTs a small
// JSON with a secret token; the iPhone widget reads it with a plain GET at /f/<id>.json. No other route exists.
const PATH = /^\/f\/([A-Za-z0-9_-]{32,64})\.json$/;
const MAX_BYTES = 65536;

const CORS = {
  "Access-Control-Allow-Origin": "*",
  "Access-Control-Allow-Methods": "GET, HEAD, OPTIONS",
  "Access-Control-Allow-Headers": "*",
};

function reply(status, body, extra) {
  return new Response(body, { status, headers: { ...CORS, "Content-Type": "application/json; charset=utf-8", ...extra } });
}

async function sameToken(given, wanted) {
  if (!given || !wanted) return false;
  const enc = new TextEncoder();
  const a = await crypto.subtle.digest("SHA-256", enc.encode(given));
  const b = await crypto.subtle.digest("SHA-256", enc.encode(wanted));
  return crypto.subtle.timingSafeEqual(a, b);
}

export default {
  async fetch(request, env) {
    const url = new URL(request.url);
    if (request.method === "OPTIONS") return new Response(null, { status: 204, headers: { ...CORS, "Access-Control-Max-Age": "86400" } });
    const m = PATH.exec(url.pathname);
    if (!m) return reply(404, '{"error":"not found"}', { "Cache-Control": "no-store" });
    const id = m[1];

    if (request.method === "GET" || request.method === "HEAD") {
      const body = await env.FEED.get(id);
      if (body === null) return reply(404, '{"error":"not found"}', { "Cache-Control": "no-store" });
      return reply(200, request.method === "HEAD" ? null : body, { "Cache-Control": "public, max-age=60" });
    }

    if (request.method === "PUT") {
      const auth = request.headers.get("Authorization") || "";
      const token = auth.startsWith("Bearer ") ? auth.slice(7) : "";
      if (!(await sameToken(token, env.UPLOAD_TOKEN))) return reply(401, '{"error":"unauthorized"}', { "Cache-Control": "no-store" });
      const text = await request.text();
      if (new TextEncoder().encode(text).length > MAX_BYTES) return reply(413, '{"error":"too large"}', { "Cache-Control": "no-store" });
      try { JSON.parse(text); } catch { return reply(400, '{"error":"not json"}', { "Cache-Control": "no-store" }); }
      await env.FEED.put(id, text);
      return reply(200, '{"ok":true}', { "Cache-Control": "no-store" });
    }

    return reply(405, '{"error":"method not allowed"}', { "Cache-Control": "no-store", Allow: "GET, HEAD, PUT, OPTIONS" });
  },
};
