import { Participation } from '@/components/build/Participation';
import {useState,useEffect,useMemo} from 'react';
import {Link,useParams} from 'react-router-dom';
import {Button} from '@/components/ui/Button';
import {get,dictionaries,prepare,elapsed,place,bracket,split,ability,type TraceEvent,type Detail,type Dictionaries,type Hit} from '@/utils/trace';
import s from './TraceReplay.module.css';

const fmt=(n:number)=>n.toLocaleString('en-US',{maximumFractionDigits:1});
const colors=['#65d7b4','#ecbe68','#78b3fa','#dd88ac','#ae95ed','#bdcf78','#ef9078'];
const groups=['ability','target','type'] as const;
type Group=typeof groups[number];
type Loaded={run:Detail;names:Dictionaries;hits:Hit[];gaps?:{fromMs:number;toMs:number}[]};
export function TraceReplay(){
  const {runId}=useParams();
  const [data,setData]=useState<Loaded>();
  const [failed,setFailed]=useState(false);
  useEffect(()=>{
    const controller=new AbortController(),signal=controller.signal;
    const path='/api/leaderboard/'+runId;
    setFailed(false);setData(undefined);
    Promise.all([get<Detail>(path+'/summary',signal),dictionaries(true,signal),get<{events:TraceEvent[];capture?:{gaps:Loaded["gaps"]}}>(path+'/replay',signal)])
      .then(([run,names,trace])=>{if(!signal.aborted)setData({run,names,hits:prepare(trace.events,names),gaps:trace.capture?.gaps});})
      .catch(()=>{if(!signal.aborted)setFailed(true);});
    return ()=>controller.abort();
  },[runId]);
  return <section className={s.page}><Link to="/leaderboards">← Leaderboards</Link>
    {data?<Playback {...data}/>:<p role="status">{failed?'Replay unavailable. Check the link or try again.':'Loading replay…'}</p>}
  </section>;
}

export function Playback({run,names,hits,gaps=[]}:Loaded){
  const length=run.duration_ms;
  const [ms,seek]=useState(length);
  const [playing,play]=useState(false);
  const [rate,speed]=useState(1);
  const [raw,toggle]=useState(false);
  const [group,select]=useState<Group>('ability');
  useEffect(()=>{
    if(!playing)return;
    let last=performance.now();
    const timer=window.setInterval(()=>{
      const now=performance.now(),delta=(now-last)*rate;last=now;
      seek(t=>Math.min(t+delta,length));
    },100);
    return ()=>window.clearInterval(timer);
  },[playing,rate,length]);
  useEffect(()=>{if(ms>=length)play(false);},[ms,length]);
  const chart=useMemo(()=>{
    const count=Math.min(160,Math.ceil(length/1000)),step=length/count;
    const bins=Array<number>(count).fill(0);
    const labels=new Map<string,string>();
    for(const h of hits){
      const bin=Math.min(count-1,Math.floor(h.ms/step));
      bins[bin]=bins[bin]!+(raw?h.raw:h.effective)*1000/step;
      if(!labels.has(h[group]))labels.set(h[group],colors[labels.size%colors.length]!);
    }
    return {bins,step,peak:Math.max(1,...bins),labels};
  },[length,hits,raw,group]);
  const totals=new Map<string,{amount:number;casts:Set<number>;hits:number}>();
  let total=0;
  for(const h of hits){
    if(h.ms>ms)break;
    const key=h[group],amount=raw?h.raw:h.effective;
    const row=totals.get(key)??{amount:0,casts:new Set<number>(),hits:0};
    row.amount+=amount;row.hits++;if(h.cast)row.casts.add(h.cast);
    totals.set(key,row);total+=amount;
  }
  const sorted=[...totals].sort((a,b)=>b[1].amount-a[1].amount);
  return <>
    <h1>{place(run,names)} <small>{bracket(run)}</small></h1>
    {!run.capture_complete && <p>Unranked · Partial recording{gaps.map(g=><span key={g.fromMs}> · No data from {elapsed(g.fromMs)} to {elapsed(g.toMs)}</span>)}</p>}
    <p><Link to={run.buildUrl}>{run.characterName}</Link>{run.world?' · '+run.world:''} {run.upload_type==='instance'&&<Participation value={run.participation}/>} · Level {run.character_level} · {split(run).map(c=>c.name+' '+c.levels).join(' / ')}</p>
    <div className={s.panel}>
      <div className={s.line}><strong>{fmt(total*1000/Math.max(1,ms))} DPS</strong><span>{fmt(total)} damage</span>
        <label><input type="checkbox" checked={raw} onChange={e=>toggle(e.target.checked)}/> Include overkill</label></div>
      <div className={s.peak}>Peak {fmt(chart.peak)} DPS · {fmt(chart.step/1000)}s intervals</div>
      <div className={s.graph}>{chart.bins.map((n,i)=><button key={i} type="button" tabIndex={-1}
        title={elapsed(i*chart.step)+' · '+fmt(n)+' DPS'} aria-label={'Seek to '+elapsed(i*chart.step)}
        onClick={()=>seek(Math.min(length,(i+1)*chart.step))}>
        <i style={{height:100*n/chart.peak+'%',opacity:i*chart.step<=ms?1:.28}}/></button>)}</div>
      <input className={s.seek} type="range" aria-label="Replay position" min={0} max={length} value={ms}
        onChange={e=>seek(e.target.valueAsNumber)}/>
      <div className={s.line}><Button size="sm" onClick={()=>{if(ms>=length)seek(0);play(!playing);}}>{playing?'Pause':'Play'}</Button>
        <span>{elapsed(ms)} / {elapsed(length)}</span>
        <select aria-label="Playback speed" value={rate} onChange={e=>speed(+e.target.value)}>{[1,2,5,10,30].map(n=><option key={n} value={n}>{n}×</option>)}</select>
      </div>
    </div>
    <div className={s.tabs}>{groups.map((k,i)=><button key={k} aria-pressed={group===k} onClick={()=>select(k)}>{['Ability','Target','Damage type'][i]}</button>)}</div>
    <div className={s.table}><table><thead><tr><th>{group==='type'?'Damage type':group==='ability'?'Ability':'Target'}</th><th>Damage</th><th>DPS</th>{group==='ability'&&<th>DPC</th>}</tr></thead>
      <tbody>{sorted.map(([key,row])=><tr key={key}>
        <td><i style={{width:100*row.amount/total+'%',background:chart.labels.get(key)}}/><span>{key}</span></td>
        <td>{fmt(row.amount)}</td><td>{fmt(row.amount*1000/Math.max(1,ms))}</td>
        {group==='ability'&&<td title={row.casts.size+' casts'}>{row.casts.size?fmt(row.amount/row.casts.size):'—'}</td>}
      </tr>)}</tbody></table></div>
    {!total&&<p>No personal damage yet.</p>}
    <details><summary>Uploaded summary · {fmt(run.personal_dps)} DPS · {fmt(run.self_estimate)} damage</summary>
      {run.abilities.map(a=><p key={a.action}>{ability(a.action,a.did,names.abilities)} · {fmt(a.amount)} damage</p>)}
      <p>Game {run.game_build} · Unbalanced {run.meter_version} · {run.schema_version}</p>
      <p>{new Date(run.started_at).toLocaleString()}{run.buildCapturedAt&&' · Build captured '+new Date(run.buildCapturedAt).toLocaleString()}</p>
    </details>
  </>;
}
