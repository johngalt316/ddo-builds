// File versions do not encode the patch ordinal. These two clients were built
// the day before the Nov 4 and Dec 9, 2026 releases, respectively.
const releases:Record<string,string>={
  '8200.0054.6064.4007':'82.1',
  '8200.0054.7019.4009':'82.2',
};

export function gameVersion(build:string|null|undefined) {
  if(!build) return '—';
  if(Object.hasOwn(releases,build)) return releases[build]!;
  // A semantic version can be shortened safely. Do not guess an internal build's patch.
  return build.match(/^(\d{1,3}\.\d{1,3})(?:\.\d+){0,2}$/)?.[1]??'—';
}