// Simplified dungeon maps, made by tools/dungeon-viewer/simplify.mjs and stored in R2 under maps/.
//   GET /api/maps/index.json          the list of maps
//   GET /api/maps/<name>-<block>.json.gz   one map, still compressed
export async function handleMaps(req: Request, files: R2Bucket | undefined, url: URL): Promise<Response> {
  const name = url.pathname.slice('/api/maps/'.length);
  if (req.method !== 'GET' || !/^(index\.json|[a-z0-9-]+-[0-9A-F]{8}\.json\.gz)$/.test(name)) {
    return new Response('Not found', { status: 404 });
  }
  const map = await files?.get('maps/' + name, { onlyIf: req.headers });
  if (!map) return new Response('Not found', { status: 404 });
  const headers = {
    // Not Content-Encoding: the page unpacks it, the same way as a map from the visitor's own folder.
    'Content-Type': name.endsWith('.gz') ? 'application/gzip' : 'application/json',
    'Cache-Control': name.endsWith('.gz') ? 'public, max-age=86400' : 'public, max-age=300',
    'ETag': map.httpEtag,
    'X-Content-Type-Options': 'nosniff',
  };
  return 'body' in map ? new Response(map.body, { headers }) : new Response(null, { status: 304, headers });
}
