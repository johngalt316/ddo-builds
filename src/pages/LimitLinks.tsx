import { useState, type FormEvent } from 'react';
import { Button } from '@/components/ui/Button';
import css from './LimitLinks.module.css';

type Link = { id:string; dailyLimit:number; expiresAt:number; status:string };
type Preview = Pick<Link,'dailyLimit'|'expiresAt'> & {quota:{dailyLimit:number|null}};
const endpoint='/api/runs/limit-links';
const date=(time:number)=>new Date(time*1000).toLocaleString();

export function LimitLinks({admin=false}:{admin?:boolean}) {
  const [key,setKey]=useState('');
  const [links,setLinks]=useState<Link[]>();
  const [preview,setPreview]=useState<Preview>();
  const [url,setUrl]=useState('');
  const [busy,setBusy]=useState(false);
  const [message,setMessage]=useState('');
  const [done,setDone]=useState(false);
  const code=window.location.hash.slice(1);
  async function api<T>(path:string,method:string,body?:object):Promise<T> {
    const res=await fetch(endpoint+path,{method,headers:{Authorization:'Bearer '+key,'Content-Type':'application/json'},
      body:body && JSON.stringify(body),cache:'no-store',redirect:'error'});
    if(!res.ok) throw new Error(({401:'Check your pilot access token.',403:'An administrator token is required.',
      404:'Link service unavailable.',409:'The link is unavailable or your limit is already high enough.',
      410:'This link has expired, was revoked or was already used.',429:'Please wait before trying again.'} as Record<number,string>)[res.status] ?? 'Request failed. Please retry.');
    return res.json();
  }
  async function perform(fn:()=>Promise<void>) {
    setBusy(true); setMessage('');
    try { await fn(); } catch(e) {setMessage(e instanceof Error?e.message:'Request failed.');}
    finally {setBusy(false);}
  }
  async function refresh(){setLinks((await api<{links:Link[]}>('','GET')).links);}
  function create(e:FormEvent<HTMLFormElement>) {
    e.preventDefault();
    const form=new FormData(e.currentTarget);
    void perform(async()=>{
      const result=await api<{code:string}>('','POST',{dailyLimit:Number(form.get('limit')),days:Number(form.get('days'))});
      setUrl(window.location.origin+'/upload-limit#'+result.code);
      await refresh();
    });
  }
  const invalid=!admin && !done && !/^[a-f0-9]{64}$/.test(code);
  return <section className={css.page}>
    <h1>{admin?'Upload invitations':'Daily upload limit'}</h1>
    {invalid ? <p>Open the complete invitation link from your administrator.</p> :
      !links && !preview && !done && <form onSubmit={e=>{e.preventDefault();void perform(async()=>{
        if(admin) await refresh(); else setPreview(await api<Preview>('/preview','POST',{code}));
      });}}>
        <p>{admin?'Manage single-use invitations for Unbalanced.':'Check the offer before applying it to your account.'}</p>
        <label>DDOBuilds pilot access token<input type="password" autoComplete="off" value={key} required pattern="[a-f0-9]{64}" disabled={busy} onChange={e=>setKey(e.target.value.trim())}/></label>
        <Button disabled={busy} variant="primary">{admin?'Manage links':'Review invitation'}</Button>
      </form>}
    {links && <>
      <form onSubmit={create}>
        <div className={css.row}>
          <label>Uploads per day<input name="limit" type="number" min={4} defaultValue={5} required/></label>
          <label>Link expires in<select name="days" defaultValue="7"><option value="1">1 day</option><option value="7">7 days</option><option value="30">30 days</option></select></label>
          <Button disabled={busy} variant="primary">Create link</Button>
        </div>
        <p>Send privately. The first eligible account to redeem the link keeps the higher limit until an administrator changes it.</p>
        {url && <><label>Copy now. The link cannot be retrieved later.<input readOnly value={url} onFocus={e=>e.target.select()}/></label>
          <Button disabled={busy} onClick={()=>void perform(async()=>{await navigator.clipboard.writeText(url);setMessage('Link copied.');})} type="button">Copy link</Button></>}
      </form>
      <h2>Recent invitations</h2>
      {!links.length && <p>No links issued yet.</p>}
      {links.map(l=><div key={l.id} className={css.row}>
        <strong>{l.dailyLimit} / day</strong><span>{l.status} · {l.id.slice(0,8)}</span><span>Expires {date(l.expiresAt)}</span>
        {l.status==='active' && <Button size="sm" disabled={busy} onClick={()=>void perform(async()=>{
          await api('/'+l.id,'DELETE'); setUrl(''); await refresh();
        })}>Revoke</Button>}
      </div>)}
    </>}
    {preview && !done && <div>
      <p>Current limit <b>{preview.quota.dailyLimit??'Unlimited'}</b> per day · Offered limit <b>{preview.dailyLimit}</b> per day</p>
      <p>Redeem by {date(preview.expiresAt)}. This change applies to all characters on this account. Today's uploads still count.</p>
      {preview.quota.dailyLimit===null || preview.dailyLimit<=preview.quota.dailyLimit?<p>Your limit is already high enough. The invitation is unused.</p>:
        <Button variant="primary" disabled={busy} onClick={()=>void perform(async()=>{
          const result=await api<{dailyLimit:number;remaining:number}>('/redeem','POST',{code});
          setKey('');setDone(true);window.history.replaceState(window.history.state,'',window.location.pathname);
          setMessage('Your daily limit is now '+result.dailyLimit+'. Uploads remaining today — '+result.remaining+'.');
        })}>Apply higher limit</Button>}
    </div>}
    <p role="status">{busy?'Working…':message}</p>
  </section>;
}