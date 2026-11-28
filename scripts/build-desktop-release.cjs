const fs = require('node:fs');
const path = require('node:path');
const { createHash } = require('node:crypto');
const { gunzipSync } = require('node:zlib');

// Staff clients consume the same published data as the web catalogue.
// Hash decoded JSON bytes so HTTP content-encoding can't change the digest.
const dist = path.resolve(__dirname, '..', 'dist');
const releasePath = path.join(dist, 'desktop-release.json');
const digest = bytes => createHash('sha256').update(bytes).digest('hex');
const shared = JSON.parse(fs.readFileSync(path.join(dist, 'shared-library', 'manifest.json')));
const files = [
  'catalog.json', 'channels.json', 'resources.json', 'fab-resources.json',
  'shared-library/manifest.json',
  ...[...shared.indexFiles, ...shared.detailFiles].map(file => {
    if (!/^(index|details)-\d+\.json(?:\.gz)?$/.test(file)) {
      throw new Error('Unexpected catalogue shard name: ' + file);
    }
    return 'shared-library/' + file;
  })
];
if (new Set(files).size !== files.length) throw new Error('Duplicate catalogue path');
const entries = files.map(file => {
  const bytes = fs.readFileSync(path.join(dist, file));
  const decoded = file.endsWith('.gz') ? gunzipSync(bytes) : bytes;
  return { path: file, decodedBytes: decoded.length, decodedSha256: digest(decoded) };
});
const manifest = JSON.stringify({
  schemaVersion: 1,
  revision: digest(JSON.stringify(entries)),
  files: entries
}, null, 2) + '\n';
if (process.argv.includes('--check')) {
  if (fs.readFileSync(releasePath, 'utf8') !== manifest) throw new Error('Desktop release is stale');
} else {
  fs.writeFileSync(releasePath, manifest);
}
console.log('Desktop catalogue release verified across ' + entries.length + ' data files.');
