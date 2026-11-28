// Local preview server for dist/. Serves the site under a repository subpath
// (default /narrative.models/) to reproduce GitHub Pages project-site routing.
// Usage: node scripts/serve.cjs [port] [subpath]
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');

const port = Number(process.argv[2] || 8765);
const base = '/' + String(process.argv[3] ?? 'narrative.models').replace(/^\/+|\/+$/g, '') + '/';
const root = path.resolve(__dirname, '..', 'dist');
const types = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.mjs': 'text/javascript; charset=utf-8', '.wasm': 'application/wasm', '.pdf': 'application/pdf', '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8', '.svg': 'image/svg+xml', '.webp': 'image/webp', '.jpg': 'image/jpeg',
  '.jpeg': 'image/jpeg', '.png': 'image/png', '.ttf': 'font/ttf', '.txt': 'text/plain; charset=utf-8', '.gz': 'application/gzip'
};

http.createServer((req, res) => {
  const url = new URL(req.url, 'http://localhost');
  if (base !== '//' && url.pathname === base.slice(0, -1)) { res.writeHead(301, { Location: base }); return res.end(); }
  if (base !== '//' && !url.pathname.startsWith(base)) { res.writeHead(404); return res.end('Not found (site is served under ' + base + ')'); }
  let rel = decodeURIComponent(url.pathname.slice(base === '//' ? 1 : base.length));
  if (!rel || rel.endsWith('/')) rel += 'index.html';
  const file = path.resolve(root, rel);
  if (!file.startsWith(root + path.sep)) { res.writeHead(403); return res.end(); }
  fs.stat(file, (err, st) => {
    if (err || !st.isFile()) { res.writeHead(404); return res.end('Not found'); }
    res.writeHead(200, { 'Content-Type': types[path.extname(file).toLowerCase()] || 'application/octet-stream', 'Content-Length': st.size, 'Cache-Control': 'no-cache' });
    fs.createReadStream(file).pipe(res);
  });
}).listen(port, () => console.log(`narrative.models preview: http://localhost:${port}${base === '//' ? '/' : base}`));
