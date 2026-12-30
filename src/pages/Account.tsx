import { useEffect, useState } from 'react';
import { Participation } from '@/components/build/Participation';
import { Button } from '@/components/ui/Button';
import s from './Account.module.css';

type Profile={signedIn:false}|{signedIn:true,username:string,meterExpires:number|null,
  quota:{dailyLimit:number|null,remaining:number|null}};

async function api<T>(path:string,method='GET'):Promise<T> {
  const response=await fetch('/api/auth/'+path,{method,cache:'no-store',redirect:'error'});
  if(!response.ok) throw new Error('Request failed');
  return response.json();
}

type Run={id:string,world?:string|null,participation?:string|null,buildUrl?:string|null,characterName?:string|null,buildCapturedAt?:string|null,upload_type:'instance'|'target',started_at:string,duration_ms:number,
  quest_did:number|null,area_did:number|null,target_did:number|null,skulls:number|null,self_estimate:number};
type Names=Record<string,string>;
async function english<T>(file:string):Promise<T> {
  const response=await fetch('/data/'+file+'.en.json');
  if(!response.ok)throw new Error('Names unavailable');
  return response.json();
}
const pageSize=20;
function UploadHistory(){
  const [runs,setRuns]=useState<(Run&{label:string})[]>();
  const [total,setTotal]=useState(0);
  const [page,setPage]=useState(0);
  const [busy,setBusy]=useState(false);
  const [deleting,setDeleting]=useState('');
  const [failed,setFailed]=useState('');
  const [note,setNote]=useState('');
  // Returns false when the server could not confirm the list. Old rows are cleared rather than shown as current.
  async function load(wanted:number){
    setBusy(true);
    try {
      const get=(n:number)=>api<{runs:Run[],total:number}>('history?offset='+n*pageSize);
      let data=await get(wanted);
      // Deleting the last run on a page leaves it empty, so step back to the new last page.
      if(!data.runs.length&&data.total){wanted=Math.ceil(data.total/pageSize)-1;data=await get(wanted);}
      const rows=data.runs;
      const targets:Names=rows.some(r=>r.target_did)?await english<Names>('monsters'):{};
      const places=rows.some(r=>r.quest_did||r.area_did)?await english<{quests:Names,areas:Names}>('combat-names'):undefined;
      setRuns(rows.map(r=>({...r,label:r.upload_type==='target'
        ? targets[String(r.target_did)]??(r.target_did?'Target '+r.target_did:'Focused target')
        : places?.quests[String(r.quest_did)]??places?.areas[String(r.area_did)]??('Quest '+r.quest_did)})));
      setTotal(data.total);setPage(wanted);
      return true;
    }catch{setRuns(undefined);setTotal(0);return false;}finally{setBusy(false);}
  }
  async function open(wanted:number){
    setNote('');setFailed('');
    if(!await load(wanted))setFailed('Could not load uploads. Please try again.');
  }
  async function remove(run?:Run&{label:string}){
    const what=run?'your '+run.label+' upload from '+new Date(run.started_at).toLocaleString():total===1?'your only upload':'all '+total+' of your uploads';
    if(!window.confirm('Delete '+what+'?\n\nThis permanently removes the runs, replays and build links from the website. Recordings on your PC are not affected.'))return;
    setDeleting(run?.id??'all');setFailed('');setNote('');
    try {
      const response=await fetch('/api/auth/history'+(run?'/'+run.id:''),{method:'DELETE',cache:'no-store',redirect:'error'});
      // 404 means it is already gone, for example deleted in another tab.
      const done=response.ok||response.status===404;
      // Report the result only once the list matches what is on the website.
      const current=await load(run?page:0);
      if(!done)setFailed('Could not finish deleting. '+(current?'The list shows what is still on the website.':'Please reload the page to see what is left.'));
      else if(!current)setFailed('Deleted, but the list could not be refreshed. Please reload the page.');
      else setNote(run?run.label+' upload deleted.':'All uploads deleted.');
    }catch{
      setFailed('Could not reach the website. '+(await load(page)?'The list shows what is still there.':'Please reload the page to see what is left.'));
    }finally{setDeleting('');}
  }
  const locked=busy||!!deleting;
  const pages=Math.ceil(total/pageSize);
  return <div className={s.panel}>
    <div className={s.row}><h2>Your uploads{runs?' ('+total+')':''}</h2>
      <Button disabled={locked} onClick={()=>void open(page)}>{busy?'Loading…':runs?'Refresh':'Show my runs'}</Button>
    </div>
    {failed&&<p role="alert">{failed}</p>}
    <p role="status" className={s.note}>{note}</p>
    {runs&&!total&&<p>No recordings uploaded.</p>}
    {runs?.map(r=><div className={s.row} key={r.id}>
      {r.characterName&&<span><a href={r.buildUrl??'/api/auth/history/'+r.id+'/build'}>{r.characterName}{r.world?' ('+r.world+')':''} · Build</a>
        {r.buildUrl&&<> · <a href={'/dungeons?replay='+r.id}>Replay</a></>}<br/>
        {r.buildCapturedAt&&'Build captured '+new Date(r.buildCapturedAt).toLocaleString()}</span>}
      <span><strong>{r.label}{r.skulls?' · R'+r.skulls:''}</strong> {r.upload_type==='instance'&&<Participation value={r.participation}/>}<br/>{new Date(r.started_at).toLocaleString()}</span>
      <span>{(r.duration_ms/1000).toFixed(1)}s</span>
      <Button size="sm" disabled={locked} aria-label={'Delete '+r.label+' upload'} onClick={()=>void remove(r)}>{deleting===r.id?'Deleting…':'Delete'}</Button>
    </div>)}
    {total>0&&<div className={s.row}>
      {pages>1&&<span className={s.pager}><Button size="sm" disabled={locked||!page} onClick={()=>void open(page-1)}>Previous</Button>
        <span>{page+1} / {pages}</span>
        <Button size="sm" disabled={locked||page+1>=pages} onClick={()=>void open(page+1)}>Next</Button></span>}
      <Button size="sm" className={s.deleteAll} disabled={locked} onClick={()=>void remove()}>{deleting==='all'?'Deleting…':'Delete all'}</Button>
    </div>}
  </div>;
}

export function Account() {
  const [profile,setProfile]=useState<Profile>();
  const [busy,setBusy]=useState(false);
  const [key,setKey]=useState('');
  const [status,setStatus]=useState('');
  const [pair,setPair]=useState(()=>window.location.hash.match(/^#connect=([a-f0-9]{64})$/)?.[1]??sessionStorage.getItem('ddo-pair')??'');
  useEffect(()=>{
    if(pair) {
      sessionStorage.setItem('ddo-pair',pair);
      if(window.location.hash.startsWith('#connect=')) history.replaceState(null,'',window.location.pathname);
    }
  },[pair]);
  function closePair() {
    sessionStorage.removeItem('ddo-pair');
    setPair('');
  }
  async function approve() {
    if(!profile?.signedIn) return;
    setBusy(true);
    try {
      const response=await fetch('/api/auth/device/approve',{method:'POST',headers:{'x-meter-code':pair},redirect:'error'});
      if(response.status===410){closePair();setStatus('Request expired or already used. Start login again in Unbalanced.');return;}
      if(!response.ok) throw new Error();
      const {expires}=await response.json();
      setProfile({...profile,meterExpires:expires});
      setKey('');
      closePair();
      setStatus('Connected. Return to Unbalanced to upload your recording.');
    } catch { setStatus('Could not connect. Check your sign-in and try again.'); }
    finally {setBusy(false);}
  }
  const reason=new URLSearchParams(window.location.search).get('login');
  useEffect(()=>{
    let active=true;
    api<Profile>('session').then(data=>{if(active)setProfile(data);})
      .catch(()=>{if(active)setStatus('Account service unavailable. Reload the page to retry.');});
    const clear=()=>setKey('');
    window.addEventListener('pagehide',clear);
    return ()=>{active=false;window.removeEventListener('pagehide',clear);};
  },[]);

  async function changeKey(revoke:boolean) {
    if(!profile?.signedIn) return;
    if(profile.meterExpires && !window.confirm('The current Unbalanced token will stop working. Continue?')) return;
    setBusy(true);
    setKey('');
    setStatus('');
    try {
      if(revoke) {
        await api('meter/revoke','POST');
        setProfile({...profile,meterExpires:null});
        setStatus('Token revoked.');
      } else {
        const data=await api<{token:string,expires:number}>('meter','POST');
        setKey(data.token);
        setProfile({...profile,meterExpires:data.expires});
      }
    } catch { setStatus('Could not update the token. Reload to check your session.'); }
    finally {setBusy(false);}
  }

  return <section className={s.page}>
    <h1>DDO Builds account</h1>
    {!profile && !status && <p>Checking sign-in…</p>}
    {profile && !profile.signedIn && <form className={s.panel} method="post" action="/api/auth/discord">
      <h2>Log in to DDO Builds</h2>
      <p>Log in with Discord to upload your Unbalanced runs. Your first login creates an account.</p>
      <p>We save your Discord ID and username. Publishing makes your character name, server, build, summary and replay public. Browsing and local playback require no account.</p>
      {reason==='failed' && <p role="alert">Discord sign-in failed or expired. Please try again.</p>}
      {reason==='canceled' && <p>Sign-in canceled.</p>}
      <button className={s.discord} type="submit">Sign in with Discord</button>
    </form>}
    {profile?.signedIn && <>
      <div className={s.row}><strong>@{profile.username}</strong>
        <form method="post" action="/api/auth/logout"><Button type="submit" variant="ghost">Sign out</Button></form>
      </div>
      {pair?<div className={s.panel}>
        <h2>Connect Unbalanced</h2>
        <p>Approve only if you started this request in Unbalanced and both codes match.</p>
        <p className={s.code}>{pair.slice(0,4).toUpperCase()} {pair.slice(4,8).toUpperCase()}</p>
        <p>This computer can upload recordings for 30 days.{profile.meterExpires?' Connecting it will disconnect your existing meter.':''}</p>
        <div className={s.row}>
          <Button variant="primary" disabled={busy} onClick={()=>void approve()}>Connect this meter</Button>
          <Button disabled={busy} onClick={closePair}>Cancel</Button>
        </div>
      </div>:<div className={s.panel}>
        <h2>Unbalanced uploads</h2>
        {profile.quota.dailyLimit===null?<p><strong>Unlimited daily uploads</strong></p>:
          <p><strong>{profile.quota.remaining} of {profile.quota.dailyLimit}</strong> remaining today. Resets at midnight UTC.</p>}
        <p>In Unbalanced, select a recording in <strong>Runs</strong> and choose <strong>Upload Trace</strong>. Match the code in your browser, then choose <strong>Connect this meter</strong>.</p>
        {profile.meterExpires && <div className={s.row}><span>Access expires {new Date(profile.meterExpires*1000).toLocaleDateString()}</span>
          <Button disabled={busy} onClick={()=>void changeKey(true)}>Disconnect meter</Button></div>}
        <details><summary>Manual token for older versions</summary>
        {key && <>
          <label>Private token · shown once<input type="password" autoComplete="off" readOnly value={key} onFocus={e=>e.target.select()}/></label>
          <Button onClick={async()=>{try {await navigator.clipboard.writeText(key);setStatus('Token copied.');}
            catch {setStatus('Select the token field and copy manually.');}}}>Copy token</Button>
        </>}
        <p>Keep this token private. It allows uploads and quota management for 30 days. Signing out leaves it active.</p>
        <div className={s.row}>
          <Button disabled={busy} variant="primary" onClick={()=>void changeKey(false)}>{profile.meterExpires?'Replace token':'Create Unbalanced token'}</Button>
        </div></details>
      </div>}
      {!pair&&<UploadHistory/>}
    </>}
    <p role="status">{status}</p>
  </section>;
}