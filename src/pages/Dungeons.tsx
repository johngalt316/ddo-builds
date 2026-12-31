import { useCallback, useEffect, useMemo, useRef, useState, type DragEvent } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { Button } from '@/components/ui/Button';
import {
  canRemember, forgetFolder, fromFiles, fromHandle, listRuns, loadMap, mapFor, openLibrary, pickFolder, readRun, levels, type Tier, rememberFolder, rememberedFolder, siteLibrary,
  type DungeonMap, type Folder, type Library, type MapEntry, type Run, type SavedRun, type StoredFolder,
} from '@/utils/mapLibrary';
import { uploadedRun } from '@/utils/uploadedRun';
import s from './Dungeons.module.css';

// The 3D view is a separate page in a frame, so closing a dungeon frees all of its graphics memory.
type ViewerWindow=Window & {
  startViewer(map:DungeonMap):Promise<void>;
  onRunFile?:(file:File)=>void;
  VIEWER?:{replay:{open(run:Run):void;look(view:string):void;seek(ms:number):void;run:unknown;now:number;view:string}};
};
const message=(e:unknown)=>e instanceof DOMException
  ?e.name==='NotFoundError'?'A file is missing from the folder. Choose Refresh, or generate the map again.':'The browser could not read the folder. Connect it again.'
  :e instanceof Error?e.message:'Something went wrong.';
const preference='dungeon-local-maps';
const tierName:Record<Tier,string>={heroic:'Heroic',epic:'Epic',legendary:'Legendary'};
const wantsLocal=()=>{try{return localStorage.getItem(preference)!=='no';}catch{return true;}};
const key=(m:MapEntry)=>m.File.replace(/\.json\.gz$/,'');
const length=(ms:number)=>`${Math.floor(ms/60000)}:${String(Math.floor(ms/1000)%60).padStart(2,'0')}`;
const day=(at:string)=>new Date(at).toLocaleString(undefined,{month:'short',day:'numeric',hour:'numeric',minute:'2-digit'});

export function Dungeons() {
  const [params,setParams]=useSearchParams();
  const [library,setLibrary]=useState<Library>();
  const [site,setSite]=useState<Library|null>(); // Null when the site's maps are not available.
  const [local,setLocal]=useState(wantsLocal);
  const [runs,setRuns]=useState<SavedRun[]>([]);
  const [saved,setSaved]=useState<StoredFolder>();
  const [checking,setChecking]=useState(true);
  const [busy,setBusy]=useState('');
  const [error,setError]=useState('');
  const [search,setSearch]=useState('');
  const [run,setRun]=useState<Run>();
  const [map,setMap]=useState<{entry:MapEntry;from:Library;data:DungeonMap}>();
  const [ready,setReady]=useState(false);
  const frame=useRef<HTMLIFrameElement>(null),folderInput=useRef<HTMLInputElement>(null),runInput=useRef<HTMLInputElement>(null);
  const [tier,setTier]=useState<Tier|'explorer'|''>('');
  const [published,setPublished]=useState<{id:string;run:Run}>();
  const wanted=params.get('map'),replay=params.get('replay');
  const useLocal=local && !!library;
  // The chosen source first. The other fills in dungeons it does not have.
  const {maps,from}=useMemo(()=>{
    const from=new Map<string,{entry:MapEntry;from:Library}>();
    for(const source of useLocal?[library,site]:[site,library])for(const entry of source?.maps??[])if(!from.has(key(entry)))from.set(key(entry),{entry,from:source!});
    // Maps made by older plugin versions do not list every level.
    for(const known of site?.maps??[]){const x=from.get(key(known));if(x && x.from!==site){const {Normal,Hard,Elite,Epic,EpicHard,EpicElite,Explorer}=known;x.entry={...x.entry,Normal,Hard,Elite,Epic,EpicHard,EpicElite,Explorer};}}
    return {from,maps:[...from.values()].map(x=>x.entry).sort((a,b)=>a.Title.localeCompare(b.Title))};
  },[useLocal,library,site]);
  const chosen=wanted?from.get(wanted):undefined,entry=chosen?.entry,source=chosen?.from;
  const resume=useRef<{run:Run;now:number;view:string}>(undefined);
  useEffect(()=>{
    const stop=new AbortController();
    void siteLibrary(stop.signal).then(found=>{if(!stop.signal.aborted)setSite(found??null);});
    return ()=>stop.abort();
  },[]);

  const connect=useCallback(async(folder:Folder)=>{
    setBusy('Reading folder…');setError('');
    try{const found=await openLibrary(folder);setRuns(await listRuns(found));setLibrary(found);return true;}
    catch(e){setError(message(e));return false;}
    finally{setBusy('');}
  },[]);
  useEffect(()=>{
    let gone=false;
    void (async()=>{
      try{
        const folder=canRemember()?await rememberedFolder():undefined;
        if(!folder || gone)return;
        if(await folder.queryPermission({mode:'read'})==='granted')await connect(fromHandle(folder));
        else setSaved(folder);
      }catch{ /* Private windows can block storage. The folder can still be chosen. */ }
      finally{if(!gone)setChecking(false);}
    })();
    return ()=>{gone=true;};
  },[connect]);

  async function choose() {
    if(!canRemember()){folderInput.current?.click();return;}
    try{
      const folder=await pickFolder();
      if(await connect(fromHandle(folder))){setSaved(undefined);await rememberFolder(folder).catch(()=>{});}
    }catch(e){if(!(e instanceof DOMException && e.name==='AbortError'))setError(message(e));}
  }
  async function reconnect() {
    if(!saved)return;
    try{
      if(await saved.requestPermission({mode:'read'})!=='granted'){setError('The browser did not allow access to the folder.');return;}
      if(await connect(fromHandle(saved)))setSaved(undefined);
    }catch(e){setError(message(e));}
  }
  async function disconnect() {
    await forgetFolder().catch(()=>{});
    setLibrary(undefined);setRuns([]);setSaved(undefined);setRun(undefined);setParams({});
  }
  async function chooseSource(on:boolean) {
    const replay=(frame.current?.contentWindow as ViewerWindow|null|undefined)?.VIEWER?.replay;
    resume.current=run && replay?.run?{run,now:replay.now,view:replay.view}:undefined;
    setError('');setLocal(on);
    try{localStorage.setItem(preference,on?'yes':'no');}catch{ /* Private windows can block storage. */ }
    if(on && !library)await (saved?reconnect():choose());
  }
  const show=useCallback((m:MapEntry|undefined)=>{
    setError('');
    if(m)setParams({map:key(m)});else{setRun(undefined);setParams({});}
  },[setParams]);
  const openRun=useCallback(async(file:File|undefined)=>{
    if(!file)return;
    setError('');
    if(!maps.length){setError('Connect your Unbalanced folder first. The run needs its dungeon map.');return;}
    try{const next=await readRun(file);const target=mapFor(next,maps);setRun(next);show(target);}
    catch(e){setError(message(e));}
  },[maps,show]);

  // A leaderboard run: load it from the site, then open it on the visitor's own map.
  useEffect(()=>{
    setPublished(undefined);
    if(!replay)return;
    const stop=new AbortController();
    uploadedRun(replay,stop.signal).then(next=>setPublished({id:replay,run:next}),e=>{if(!stop.signal.aborted)setError(message(e));});
    return ()=>stop.abort();
  },[replay]);
  useEffect(()=>{
    if(!published || published.id!==replay || checking || site===undefined || (!library && !maps.length))return;
    try{
      const target=mapFor(published.run,maps);
      setRun(published.run);setParams({replay:published.id,map:key(target)},{replace:true});
    }catch(e){setError(message(e));}
  },[library,site,maps,checking,published,replay,setParams]);

  useEffect(()=>{
    setMap(undefined);setReady(false);
    if(!source || !entry)return;
    let gone=false;setBusy(`Loading ${entry.Title}…`);
    loadMap(source,entry).then(data=>{if(!gone)setMap({entry,from:source,data});},e=>{if(!gone){setBusy('');setError(message(e));}});
    return ()=>{gone=true;setBusy('');};
  },[source,entry]);
  async function start() {
    const view=frame.current?.contentWindow as ViewerWindow|null|undefined;
    if(!view || !map)return;
    try{await view.startViewer(map.data);if(frame.current?.contentWindow===view)setReady(true);}
    catch(e){setError(message(e));}
    finally{setBusy('');}
  }
  useEffect(()=>{
    const view=frame.current?.contentWindow as ViewerWindow|null|undefined;
    if(!ready || !view)return;
    view.onRunFile=file=>void openRun(file);
    if(run)try{
      const replay=view.VIEWER?.replay,back=resume.current;replay?.open(run);
      if(back?.run===run){replay?.look(back.view);replay?.seek(back.now);} // Same moment on the other map.
      resume.current=undefined;
    }catch(e){setError(message(e));}
  },[ready,run,openRun]);

  const drop={
    onDragOver:(e:DragEvent)=>e.preventDefault(),
    onDrop:(e:DragEvent)=>{e.preventDefault();void openRun(e.dataTransfer.files[0]);},
  };
  const inputs=<>
    <input ref={runInput} type="file" accept=".zip" hidden aria-label="Saved run file"
      onChange={e=>{void openRun(e.target.files?.[0]);e.target.value='';}} />
    <input ref={node=>{folderInput.current=node;node?.setAttribute('webkitdirectory','');}} type="file" hidden aria-label="Unbalanced folder"
      onChange={e=>{if(e.target.files?.length)void connect(fromFiles(e.target.files));}} />
  </>;
  const alert=error && <p className={s.error} role="alert">{error}</p>;

  const localBox=<label className={s.local}>
    <input type="checkbox" checked={useLocal} disabled={checking} onChange={e=>void chooseSource(e.target.checked)} />
    Use my local map data
  </label>;
  const missingHere=entry && (useLocal?source===site && 'Your folder has no map of this dungeon, so this is the simplified one.':source===library && 'There is no simplified map of this dungeon, so this is your local one.');

  if(entry)return <div className={s.view} {...drop}>
    {inputs}
    <div className={s.bar}>
      <Button size="sm" onClick={()=>show(undefined)}>All dungeons</Button>
      <h1>{entry.Title}</h1>
      <span role="status">{[busy,missingHere].filter(Boolean).join(' ')}</span>
      {!!site && localBox}
      {!!runs.length && <label>Saved run <select value="" disabled={!ready} onChange={e=>void openRun(runs[Number(e.target.value)]?.file)}>
        <option value="" disabled>Choose a run…</option>
        {runs.map((r,i)=>r.hasPath && <option key={r.info.Id} value={i}>{r.info.Place} · {day(r.info.At)}</option>)}
      </select></label>}
      <Button size="sm" disabled={!ready} onClick={()=>runInput.current?.click()}>Open run file</Button>
    </div>
    {alert}
    {map?.entry===entry && map.from===source?<iframe key={entry.File+(source===site?'-site':'')} ref={frame} className={s.frame} src="/viewer/index.html" title={`${entry.Title} 3D map`} onLoad={()=>void start()} />:<div className={s.frame} />}
  </div>;

  const words=search.trim().toLowerCase();
  const found=maps.filter(m=>{
    const any=!tier || tier==='explorer',offered=levels(m).filter(l=>any || l.tier===tier);
    return (tier==='explorer'?!!m.Explorer:!tier || offered.length>0) && (!words || m.Title.toLowerCase().includes(words) || offered.some(l=>String(l.level)===words));
  });
  const dungeons=<section>
    <h2>Dungeons <span>{found.length}</span></h2>
    <input type="search" aria-label="Find a dungeon" placeholder="Name or level" value={search} onChange={e=>setSearch(e.target.value)} />
    <label className={s.tier}>Show <select value={tier} onChange={e=>setTier(e.target.value as typeof tier)}>
      <option value="">Everything</option><option value="heroic">Heroic</option><option value="epic">Epic</option><option value="legendary">Legendary</option><option value="explorer">Explorer areas</option>
    </select></label>
    <ul className={s.list}>{found.map(m=><li key={m.File}><button onClick={()=>{setRun(undefined);show(m);}}>
      <span>{m.Title}</span>{(m.Explorer || levels(m).length>0) && <small>{[...m.Explorer?['Explorer area']:[],...levels(m).map(l=>`${tierName[l.tier]} ${l.level}`)].join(' · ')}</small>}
    </button></li>)}</ul>
    {!found.length && <p>{maps.length?'No dungeon matches.':'No maps yet. Generate them in Unbalanced, then choose Refresh.'}</p>}
  </section>;
  return <div className={s.page} {...drop}>
    {inputs}
    <h1>Dungeon maps</h1>
    <p className={s.intro}>Explore dungeons in 3D and replay runs. {site?'The maps here are simplified. For full detail, use the maps Unbalanced makes from your own game. ':''}Your maps and saved runs are read from your PC in this browser and are not uploaded.</p>
    {alert}
    {(library || site) && !checking && site!==undefined && wanted && !entry && <p className={s.error} role="alert">There is no map of that dungeon.</p>}
    {published && !library && site===null && <p className={s.ready} role="status"><strong>{published.run.info.Place}</strong> is ready. Connect your folder to watch it on the dungeon map.</p>}
    {!library?<div className={site?s.columns:undefined}>{!!site && dungeons}<section className={s.connect}>
      {checking || busy?<p role="status">{busy||'Checking for your folder…'}</p>:saved?<>
        <h2>Reconnect your folder</h2>
        <p>Choose <strong>Allow on every visit</strong> in the browser prompt to skip this step next time.</p>
        <div className={s.actions}><Button variant="primary" onClick={()=>void reconnect()}>Reconnect “{saved.name}”</Button><Button onClick={()=>void choose()}>Choose another folder</Button></div>
      </>:<>
        <h2>{site?'Use your own maps and runs':'Connect your Unbalanced folder'}</h2>
        <ol>
          <li>In the Unbalanced plugin, open <strong>Utilities</strong> and choose <strong>Generate all dungeon maps</strong>.</li>
          <li>Connect the <strong>Unbalanced</strong> folder in your Documents. The site can only read it.</li>
        </ol>
        <Button variant="primary" onClick={()=>void choose()}>Connect folder</Button>
        <p className={s.note}>{canRemember()?'Your browser can remember the folder for later visits.':'This browser cannot remember the folder, so choose it again on each visit. Chrome can remember it.'} Need the plugin? <Link to="/">Download Unbalanced</Link>.</p>
      </>}
      {!!site && <div className={s.actions}><Button onClick={()=>runInput.current?.click()}>Open run file</Button></div>}
    </section></div>:<>
      <div className={s.actions}>
        <span role="status">{busy||`Connected to “${library.folder.name}”`}</span>
        {canRemember() && <Button size="sm" disabled={!!busy} onClick={()=>void connect(library.folder)}>Refresh</Button>}
        <Button size="sm" onClick={()=>void disconnect()}>Disconnect</Button>
        {!!site && localBox}
      </div>
      <div className={s.columns}>
        {dungeons}
        <section>
          <h2>Saved runs <span>{runs.length}</span></h2>
          <Button size="sm" onClick={()=>runInput.current?.click()}>Open run file</Button>
          <ul className={s.list}>{runs.map(r=><li key={r.info.Id}><button disabled={!r.hasPath} onClick={()=>void openRun(r.file)}>
            <span>{r.info.Place}<small>{[r.info.CharacterName,day(r.info.At),length(r.info.Duration)].filter(Boolean).join(' · ')}{!r.hasPath && ' · No movement recorded'}</small></span>
          </button></li>)}</ul>
          {!runs.length && <p>No saved runs found. In Unbalanced, turn on <strong>Auto Save completions</strong> and finish a quest, or open a run file.</p>}
        </section>
      </div>
    </>}
  </div>;
}
