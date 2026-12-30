import { useCallback, useEffect, useMemo, useRef, useState, type DragEvent } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { Button } from '@/components/ui/Button';
import {
  canRemember, forgetFolder, fromFiles, fromHandle, listRuns, loadMap, mapFor, openLibrary, pickFolder, readRun, rememberFolder, rememberedFolder,
  type DungeonMap, type Folder, type Library, type MapEntry, type Run, type SavedRun, type StoredFolder,
} from '@/utils/mapLibrary';
import { uploadedRun } from '@/utils/uploadedRun';
import s from './Dungeons.module.css';

// The 3D view is a separate page in a frame, so closing a dungeon frees all of its graphics memory.
type ViewerWindow=Window & {
  startViewer(map:DungeonMap):Promise<void>;
  onRunFile?:(file:File)=>void;
  VIEWER?:{replay:{open(run:Run):void}};
};
const message=(e:unknown)=>e instanceof DOMException
  ?e.name==='NotFoundError'?'A file is missing from the folder. Choose Refresh, or generate the map again.':'The browser could not read the folder. Connect it again.'
  :e instanceof Error?e.message:'Something went wrong.';
const key=(m:MapEntry)=>m.File.replace(/\.json\.gz$/,'');
const length=(ms:number)=>`${Math.floor(ms/60000)}:${String(Math.floor(ms/1000)%60).padStart(2,'0')}`;
const day=(at:string)=>new Date(at).toLocaleString(undefined,{month:'short',day:'numeric',hour:'numeric',minute:'2-digit'});

export function Dungeons() {
  const [params,setParams]=useSearchParams();
  const [library,setLibrary]=useState<Library>();
  const [runs,setRuns]=useState<SavedRun[]>([]);
  const [saved,setSaved]=useState<StoredFolder>();
  const [checking,setChecking]=useState(true);
  const [busy,setBusy]=useState('');
  const [error,setError]=useState('');
  const [search,setSearch]=useState('');
  const [run,setRun]=useState<Run>();
  const [map,setMap]=useState<{entry:MapEntry;data:DungeonMap}>();
  const [ready,setReady]=useState(false);
  const frame=useRef<HTMLIFrameElement>(null),folderInput=useRef<HTMLInputElement>(null),runInput=useRef<HTMLInputElement>(null);
  const [published,setPublished]=useState<{id:string;run:Run}>();
  const wanted=params.get('map'),replay=params.get('replay');
  const entry=useMemo(()=>library?.maps.find(m=>key(m)===wanted),[library,wanted]);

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
  const show=useCallback((m:MapEntry|undefined)=>{
    setError('');
    if(m)setParams({map:key(m)});else{setRun(undefined);setParams({});}
  },[setParams]);
  const openRun=useCallback(async(file:File|undefined)=>{
    if(!file)return;
    setError('');
    if(!library){setError('Connect your Unbalanced folder first. The run needs its dungeon map.');return;}
    try{const next=await readRun(file);const target=mapFor(next,library.maps);setRun(next);show(target);}
    catch(e){setError(message(e));}
  },[library,show]);

  // A leaderboard run: load it from the site, then open it on the visitor's own map.
  useEffect(()=>{
    setPublished(undefined);
    if(!replay)return;
    const stop=new AbortController();
    uploadedRun(replay,stop.signal).then(next=>setPublished({id:replay,run:next}),e=>{if(!stop.signal.aborted)setError(message(e));});
    return ()=>stop.abort();
  },[replay]);
  useEffect(()=>{
    if(!library || !published || published.id!==replay)return;
    try{
      const target=mapFor(published.run,library.maps);
      setRun(published.run);setParams({replay:published.id,map:key(target)},{replace:true});
    }catch(e){setError(message(e));}
  },[library,published,replay,setParams]);

  useEffect(()=>{
    setMap(undefined);setReady(false);
    if(!library || !entry)return;
    let gone=false;setBusy(`Loading ${entry.Title}…`);
    loadMap(library,entry).then(data=>{if(!gone)setMap({entry,data});},e=>{if(!gone){setBusy('');setError(message(e));}});
    return ()=>{gone=true;setBusy('');};
  },[library,entry]);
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
    if(run)try{view.VIEWER?.replay.open(run);}catch(e){setError(message(e));}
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

  if(library && entry)return <div className={s.view} {...drop}>
    {inputs}
    <div className={s.bar}>
      <Button size="sm" onClick={()=>show(undefined)}>All dungeons</Button>
      <h1>{entry.Title}</h1>
      <span role="status">{busy}</span>
      <label>Saved run <select value="" disabled={!ready} onChange={e=>void openRun(runs[Number(e.target.value)]?.file)}>
        <option value="" disabled>Choose a run…</option>
        {runs.map((r,i)=>r.hasPath && <option key={r.info.Id} value={i}>{r.info.Place} · {day(r.info.At)}</option>)}
      </select></label>
      <Button size="sm" disabled={!ready} onClick={()=>runInput.current?.click()}>Open run file</Button>
    </div>
    {alert}
    {map?.entry===entry?<iframe key={entry.File} ref={frame} className={s.frame} src="/viewer/index.html" title={`${entry.Title} 3D map`} onLoad={()=>void start()} />:<div className={s.frame} />}
  </div>;

  const words=search.trim().toLowerCase();
  const found=library?.maps.filter(m=>!words || m.Title.toLowerCase().includes(words) || String(m.Normal)===words)??[];
  return <div className={s.page} {...drop}>
    {inputs}
    <h1>Dungeon maps</h1>
    <p className={s.intro}>Explore dungeons in 3D and replay runs. Your maps and saved runs are read from your PC in this browser and are not uploaded.</p>
    {alert}
    {library && wanted && !entry && <p className={s.error} role="alert">That dungeon is not in your folder.</p>}
    {published && !library && <p className={s.ready} role="status"><strong>{published.run.info.Place}</strong> is ready. Connect your folder to watch it on the dungeon map.</p>}
    {!library?<section className={s.connect}>
      {checking || busy?<p role="status">{busy||'Checking for your folder…'}</p>:saved?<>
        <h2>Reconnect your folder</h2>
        <p>Choose <strong>Allow on every visit</strong> in the browser prompt to skip this step next time.</p>
        <div className={s.actions}><Button variant="primary" onClick={()=>void reconnect()}>Reconnect “{saved.name}”</Button><Button onClick={()=>void choose()}>Choose another folder</Button></div>
      </>:<>
        <h2>Connect your Unbalanced folder</h2>
        <ol>
          <li>In the Unbalanced plugin, open <strong>Utilities</strong> and choose <strong>Generate all dungeon maps</strong>.</li>
          <li>Connect the <strong>Unbalanced</strong> folder in your Documents. The site can only read it.</li>
        </ol>
        <Button variant="primary" onClick={()=>void choose()}>Connect folder</Button>
        <p className={s.note}>{canRemember()?'Your browser can remember the folder for later visits.':'This browser cannot remember the folder, so choose it again on each visit. Chrome can remember it.'} Need the plugin? <Link to="/">Download Unbalanced</Link>.</p>
      </>}
    </section>:<>
      <div className={s.actions}>
        <span role="status">{busy||`Connected to “${library.folder.name}”`}</span>
        {canRemember() && <Button size="sm" disabled={!!busy} onClick={()=>void connect(library.folder)}>Refresh</Button>}
        <Button size="sm" onClick={()=>void disconnect()}>Disconnect</Button>
      </div>
      <div className={s.columns}>
        <section>
          <h2>Dungeons <span>{found.length}</span></h2>
          <input type="search" aria-label="Find a dungeon" placeholder="Name or level" value={search} onChange={e=>setSearch(e.target.value)} />
          <ul className={s.list}>{found.map(m=><li key={m.File}><button onClick={()=>{setRun(undefined);show(m);}}>
            <span>{m.Title}</span>{m.Normal!=null && <small>Level {m.Normal}</small>}
          </button></li>)}</ul>
          {!found.length && <p>{library.maps.length?'No dungeon matches.':'No maps yet. Generate them in Unbalanced, then choose Refresh.'}</p>}
        </section>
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
