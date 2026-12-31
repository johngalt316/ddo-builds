// Reads dungeon maps and saved runs from the visitor's own "Unbalanced" folder, which is never uploaded,
// and simplified maps from this site.
export interface MapEntry { File:string; Title:string; Quest:number; Block:string; Normal:number|null; Hard:number|null; Elite:number|null; Format:number; Area?:string[]|null; Epic?:number|null; EpicHard?:number|null; EpicElite?:number|null; Explorer?:boolean }
export type Tier='heroic'|'epic'|'legendary';
// The game stores epic and legendary quests the same way. Legendary starts at level 30.
export const levels=(m:MapEntry):{tier:Tier;level:number}[]=>[
  ...m.Normal!=null?[{tier:'heroic' as const,level:m.Normal}]:[],
  ...m.Epic!=null?[{tier:m.Epic<30?'epic' as const:'legendary' as const,level:m.Epic}]:[],
];
export interface RunInfo { Id:string; At:string; Type:string; Place:string; Duration:number; CharacterName?:string|null }
export interface RunPath { schema:string; quest:string|null; durationMs:number; steps:number[][]; deaths:{ms:number;block:number;room:number;x:number;y:number;z:number;name:string;damagedByYou:boolean}[] }
export interface Run { info:RunInfo; path:RunPath; hits:[number,number][] }
export interface SavedRun { info:RunInfo; hasPath:boolean; file:File }
export interface DungeonMap { block:string; quest?:object; textures:Record<string,unknown>; data?:Uint8Array }
export interface Folder { name:string; open(path:string):Promise<File>; list(dir:string):Promise<string[]> }
export interface Library { folder:Folder; maps:MapEntry[]; root:string }

// These parts of the File System Access API are only in Chromium and are not in TypeScript's own types.
type Permission={mode:'read'};
export type StoredFolder=FileSystemDirectoryHandle & {
  queryPermission(p:Permission):Promise<PermissionState>;
  requestPermission(p:Permission):Promise<PermissionState>;
  values():AsyncIterable<FileSystemHandle>;
};
type Picker=(options:{id:string;mode:'read';startIn:string})=>Promise<StoredFolder>;
const picker=()=>(window as unknown as {showDirectoryPicker?:Picker}).showDirectoryPicker;
export const canRemember=()=>!!picker();
export const pickFolder=()=>picker()!.call(window,{id:'unbalanced',mode:'read',startIn:'documents'});

export function fromHandle(root:StoredFolder):Folder {
  const dirs=new Map<string,Promise<FileSystemDirectoryHandle>>([['',Promise.resolve(root)]]);
  const dir=(path:string):Promise<FileSystemDirectoryHandle>=>{
    let found=dirs.get(path);
    if(!found){
      const cut=path.lastIndexOf('/');
      found=dir(path.slice(0,Math.max(0,cut))).then(d=>d.getDirectoryHandle(path.slice(cut+1)));
      dirs.set(path,found);
      found.catch(()=>dirs.delete(path)); // It may be created later.
    }
    return found;
  };
  return {
    name:root.name,
    async open(path){const cut=path.lastIndexOf('/');return (await (await dir(path.slice(0,Math.max(0,cut)))).getFileHandle(path.slice(cut+1))).getFile();},
    async list(path){const names:string[]=[];for await(const x of (await dir(path) as StoredFolder).values())if(x.kind==='file')names.push(x.name);return names;},
  };
}
// Browsers without the API can still read a folder chosen through a file input, but only for this visit.
export function fromFiles(files:Iterable<File>):Folder {
  const all=new Map<string,File>();let name='';
  for(const f of files){const [top,...rest]=f.webkitRelativePath.split('/');name=top??'';all.set(rest.join('/'),f);}
  return {
    name,
    async open(path){const f=all.get(path);if(!f)throw new DOMException(path,'NotFoundError');return f;},
    async list(dir){return [...all.keys()].filter(k=>k.startsWith(dir+'/')).map(k=>k.slice(dir.length+1)).filter(k=>!k.includes('/'));},
  };
}

const missing=(e:unknown)=>e instanceof DOMException && e.name==='NotFoundError';
export async function openLibrary(folder:Folder):Promise<Library> {
  // Accept the Unbalanced folder or the Maps folder inside it.
  for(const root of ['Maps/','']){
    let file:File;
    try{file=await folder.open(root+'index.json');}catch(e){if(missing(e))continue;throw e;}
    return {folder,root,maps:JSON.parse(await file.text()) as MapEntry[]};
  }
  // Runs can be saved before any map is built.
  if((await folder.list('Runs').catch(()=>[])).length)return {folder,root:'Maps/',maps:[]};
  throw new Error(`No maps or runs in "${folder.name}". Choose the Unbalanced folder, which is usually in Documents.`);
}

// The site's simplified maps, in the same form as a folder. Undefined when they are not available.
export async function siteLibrary(signal?:AbortSignal):Promise<Library|undefined> {
  const get=async(path:string)=>{
    const r=await fetch('/api/maps/'+path,{signal}).catch(()=>undefined);
    if(!r?.ok)throw new Error('The simplified map could not be loaded. Check your connection and try again.');
    return r;
  };
  try{
    const maps:unknown=await (await get('index.json')).json();
    if(!Array.isArray(maps) || !maps.length)return undefined;
    signal=undefined; // Only the list is canceled with the page. Maps load later.
    return {root:'',maps:maps as MapEntry[],folder:{name:'site',list:async()=>[],open:async path=>new File([await (await get(path)).blob()],path)}};
  }catch{return undefined;}
}

const unpack=(blob:Blob,format:CompressionFormat)=>new Response(blob.stream().pipeThrough(new DecompressionStream(format)));
export async function loadMap({folder,root}:Library,entry:MapEntry):Promise<DungeonMap> {
  if(entry.Format!==1)throw new Error('This map needs a newer version of the website. Reload the page and try again.');
  const read=async(name:string)=>unpack(await folder.open(root+name),'gzip').json();
  const file=await unpack(await folder.open(root+entry.File),'gzip').arrayBuffer(),text=(from:number,to?:number)=>new TextDecoder().decode(new Uint8Array(file).subarray(from,to));
  // Simplified maps are a short text header, then packed shapes and routes for the viewer to read.
  const packed=text(0,4)==='DMAP',end=packed?8+new DataView(file).getUint32(4,true):undefined;
  const map=JSON.parse(text(packed?8:0,end)) as DungeonMap;
  if(packed)map.data=new Uint8Array(file,end);
  if(map.quest){const {Normal,Hard,Elite,Epic,EpicHard,EpicElite}=entry;Object.assign(map.quest,{Normal,Hard,Elite,Epic,EpicHard,EpicElite});}
  // Maps share textures. A missing one leaves a plain surface.
  await Promise.all(Object.keys(map.textures).filter(k=>map.textures[k]===null).map(async key=>{
    try{map.textures[key]=await read(`textures/${key}.json.gz`);}catch{delete map.textures[key];}
  }));
  return map;
}

// Enough of the ZIP format for saved runs: stored or deflated entries, no ZIP64.
async function unzip(file:File) {
  const view=async(from:number,to:number)=>new DataView(await file.slice(from,to).arrayBuffer());
  const bad=()=>new Error(`${file.name} is not a saved run.`);
  const tail=await view(Math.max(0,file.size-65557),file.size);
  let e=tail.byteLength-22;
  while(e>=0 && tail.getUint32(e,true)!==0x06054b50)e--;
  if(e<0)throw bad();
  const at=tail.getUint32(e+16,true),list=await view(at,at+tail.getUint32(e+12,true)),out=new Map<string,()=>Promise<unknown>>();
  try{
    for(let p=0,n=tail.getUint16(e+10,true);n--;){
      const method=list.getUint16(p+10,true),size=list.getUint32(p+20,true),name=list.getUint16(p+28,true),local=list.getUint32(p+42,true);
      out.set(new TextDecoder().decode(new Uint8Array(list.buffer,p+46,name)),async()=>{
        const head=await view(local,local+30),start=local+30+head.getUint16(26,true)+head.getUint16(28,true),raw=file.slice(start,start+size);
        return method===8?unpack(raw,'deflate-raw').json():JSON.parse(await raw.text());
      });
      p+=46+name+list.getUint16(p+30,true)+list.getUint16(p+32,true);
    }
  }catch{throw bad();}
  if(!out.has('info.json'))throw bad();
  return out;
}
export async function listRuns({folder}:Library):Promise<SavedRun[]> {
  const names=(await folder.list('Runs').catch(()=>[])).filter(n=>n.endsWith('.zip'));
  const runs=await Promise.all(names.map(async name=>{
    try{
      const file=await folder.open('Runs/'+name),zip=await unzip(file);
      return {file,info:await zip.get('info.json')!() as RunInfo,hasPath:zip.has('path.json')};
    }catch{return null;} // Still being written, or not a run.
  }));
  return runs.filter(r=>r!==null).filter(r=>r.info.Type==='Instance').sort((a,b)=>b.info.At.localeCompare(a.info.At));
}
export async function readRun(file:File):Promise<Run> {
  const zip=await unzip(file);
  if(!zip.has('path.json'))throw new Error('This run has no recorded movement. Unbalanced 0.19 and later record it.');
  const path=await zip.get('path.json')!() as RunPath;
  if(path.schema!=='ddobuilds.path.v1')throw new Error('This run needs a newer version of the website. Reload the page and try again.');
  const hits:[number,number][]=[];
  for(let i=0;zip.has(i+'.json');i++)
    for(const e of await zip.get(i+'.json')!() as {kind:string;ms:number;effective:number}[])if(e.kind==='component')hits.push([e.ms,e.effective]);
  return {path,info:await zip.get('info.json')!() as RunInfo,hits:hits.sort((a,b)=>a[0]-b[0])};
}
// The map where the player spent the most time. Quests can share an area, so the quest's own map wins a tie.
export function mapFor(run:Run,maps:MapEntry[]):MapEntry {
  const time=new Map<number,number>();
  for(const [,block] of run.path.steps)time.set(block!,(time.get(block!)??0)+1);
  // Outdoor maps cover several blocks.
  const spent=(m:MapEntry)=>(m.Area??[m.Block]).reduce((n,b)=>n+(time.get(parseInt(b,16))??0),0);
  const score=(m:MapEntry)=>spent(m)+(m.Title===run.path.quest?.5:0);
  const best=maps.filter(m=>spent(m)>0).sort((a,b)=>score(b)-score(a))[0];
  if(!best)throw new Error(`No map for ${run.path.quest??run.info.Place}. In Unbalanced, open Utilities and choose Generate this dungeon while you are inside. Explorer zones are not supported yet.`);
  return best;
}

// The browser keeps the folder handle. It holds no file contents.
function store<T>(mode:IDBTransactionMode,ask:(s:IDBObjectStore)=>IDBRequest<T>):Promise<T> {
  return new Promise((done,fail)=>{
    const open=indexedDB.open('dungeon-maps',1);
    open.onupgradeneeded=()=>open.result.createObjectStore('folders');
    open.onerror=()=>fail(open.error);
    open.onsuccess=()=>{
      const db=open.result,request=ask(db.transaction('folders',mode).objectStore('folders'));
      request.onsuccess=()=>{done(request.result);db.close();};
      request.onerror=()=>{fail(request.error);db.close();};
    };
  });
}
export const rememberFolder=(folder:StoredFolder)=>store('readwrite',s=>s.put(folder,'library'));
export const rememberedFolder=()=>store<StoredFolder|undefined>('readonly',s=>s.get('library'));
export const forgetFolder=()=>store('readwrite',s=>s.delete('library'));
