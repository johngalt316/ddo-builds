import { Participation } from '@/components/build/Participation';
import { Fragment, useState, useEffect } from 'react';
import { useSearchParams } from 'react-router-dom';
import { Button } from '@/components/ui/Button';
import {get,dictionaries,split,place as locationName,bracket as difficulty,ability,elapsed,type Dictionaries,type Score,type Detail} from '@/utils/trace';
type Mode=Score['upload_type'];
const classBase=(name:string)=>name==='Dragon Lord'?'Fighter':name;
const icon=(name:string)=>'/assets/images/ClassImages/'+classBase(name).replaceAll(' ','')+'.png';
import s from './Leaderboards.module.css';
import { gameVersion } from '@/utils/gameVersion';

const fmt=new Intl.NumberFormat('en-US',{maximumFractionDigits:0});

const pageSize=10;
const boards:Mode[]=['instance','target'];
const valid=(value:string|null,options:string[],fallback:string)=>value && options.includes(value)?value:fallback;

function Trophy() {
  return <svg aria-hidden="true" width="42" height="42" viewBox="0 0 40 40" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinejoin="round">
    <path d="M10 5h20c0 11-2 18-10 20C12 23 10 16 10 5ZM10 9H4c0 7 3 10 9 10m17-10h6c0 7-3 10-9 10M20 25v6m-8 4h16l-3-4H15Z"/>
    <path fill="currentColor" stroke="none" d="m20 9 1.7 3.6 4 .5-3 2.7.9 4-3.6-2-3.6 2 .9-4-3-2.7 4-.5Z"/>
  </svg>;
}


function Summary({id,names}:{id:string;names:Dictionaries}){
  const [summary,show]=useState<Detail>();
  const [failed,fail]=useState(false);
  useEffect(()=>{
    const ctrl=new AbortController();
    get<Detail>('/api/leaderboard/'+id+'/summary',ctrl.signal).then(show).catch(()=>{if(!ctrl.signal.aborted)fail(true);});
    return ()=>ctrl.abort();
  },[id]);
  if(!summary)return <p>{failed?'Run unavailable':'Loading breakdown…'}</p>;
  return <>{summary.abilities.map(a=>{
    const share=Math.round(100*a.amount/summary.self_estimate);
    return <div key={a.action} className={s.ability}><span/><span>{ability(a.action,a.did,names.abilities)}</span>
      <div className={s.track}><i style={{width:share+'%'}}/></div><b>{share}%</b><span>{fmt.format(a.amount)}</span></div>;
  })}</>;
}

export function Leaderboards() {
  const [params,setParams]=useSearchParams();
  const [expanded,setExpanded]=useState('');
  const mode:Mode=params.get('mode')==='target'?'target':'instance';
  const partial=params.get('view')==='partial';
  const instance=mode==='instance';
  const [data,setData]=useState<{mode:Mode;partial:boolean;rows:Score[];names:Dictionaries}>();
  const [failed,fail]=useState(false);
  useEffect(()=>{

    const ctrl=new AbortController(),signal=ctrl.signal;
    fail(false);setData(undefined);
    async function load(){
      const rows:Score[]=[];
      for(;;){
        const batch=await get<Score[]>('/api/leaderboard?type='+mode+(partial?'&view=partial':'')+'&offset='+rows.length,signal);
        rows.push(...batch);
        if(batch.length<100)break;
      }
      const names=await dictionaries(mode==='target',signal);
      if(!signal.aborted)setData({partial,rows,mode,names});
    }
    load().catch(()=>{if(!signal.aborted)fail(true);});
    return ()=>ctrl.abort();
  },[mode,partial]);
  const rows=data?.mode===mode && data.partial===partial?data.rows:[];
  const location=(row:Score)=>locationName(row,data!.names);
  const places=[...new Set(rows.map(location))].sort();
  const place=valid(params.get('place'),places,places[0]??'');
  const here=rows.filter(row=>location(row)===place);
  const brackets=[...new Set(here.map(difficulty))].sort();
  const bracket=valid(params.get('bracket'),brackets,brackets[0]??'');
  const participation=valid(params.get('group'),['Solo','Party','Unknown'],'');
  const runs=here.filter(row=>difficulty(row)===bracket &&
    (!instance || !participation || (row.participation??'unknown')===participation.toLowerCase())).map((row,i)=>{
    const list=split(row),build=list.map(c=>c.name);
    return {id:row.id,url:row.buildUrl,captured:row.buildCapturedAt,name:row.characterName,world:row.world??'Server unknown',participation:row.participation,
      primary:build[0]!,gameBuild:row.game_build??'',rank:i+1,level:row.character_level,build,levels:list.map(c=>c.levels),
      split:list.map(c=>c.name+' '+c.levels).join(' / '),seconds:row.duration_ms/1000,
      targetHp:row.target_max_hp??undefined,damage:row.self_estimate,dps:row.personal_dps};
  });
  const classes=[...new Set(runs.flatMap(r=>r.build.flatMap(c=>[c,classBase(c)])))].sort();
  const query=params.get('q')??'';
  const selectedClass=valid(params.get('class'),classes,'');
  const levels=[...new Set(runs.map(r=>String(r.level)))].sort((a,b)=>Number(a)-Number(b));
  const level=valid(params.get('level'),levels,'');
  const matches=runs.filter(r=>
    (!selectedClass || r.build.some(c=>c===selectedClass || classBase(c)===selectedClass)) &&
    (!level || String(r.level)===level) &&
    query.toLowerCase().trim().split(/\s+/).every(word=>
      [r.name,r.world,r.participation,r.split,r.gameBuild,gameVersion(r.gameBuild),place,bracket].join(' ').toLowerCase().includes(word)));
  const pages=Math.max(1,Math.ceil(matches.length/pageSize));
  const page=Math.max(1,Math.min(pages,Number.parseInt(params.get('page')??'1',10)||1));
  const start=(page-1)*pageSize;
  function change(key:string,value:string) {
    const next=new URLSearchParams(params);
    next.delete('page');
    if(key==='place'||key==='mode')next.delete('level');
    if(key==='mode'){next.delete('place'); next.delete('bracket');}
    if(value)next.set(key,value);else next.delete(key);
    setExpanded('');
    setParams(next,{replace:key==='q'});
  }
  function select(label:string,key:string,options:string[],value:string,empty?:string) {
    return <label>{label}
      <select value={value} onChange={e=>change(key,e.target.value)}>
        {empty && <option value="">{empty}</option>}
        {options.map(o=><option key={o} value={o}>{key==='level'?'Level '+o:o}</option>)}
      </select>
    </label>;
  }
  return <section className={s.page}>
    <div className={s.title}><Trophy/><h1>Leaderboards</h1></div>
    <p className={s.intro}>DPS uses the full recording duration. Select a character for the recorded build or expand a run for its replay. Scores are player-reported.</p>
    <div className={s.tabs} role="group" aria-label="Recording type">
      {boards.map(b=><button key={b} aria-pressed={mode===b} onClick={()=>{if(mode!==b)change('mode',b);}}>{b==='instance'?'Instance':'Target'}</button>)}
    </div>
    <div className={s.tabs} role="group" aria-label="Capture status">
      <button aria-pressed={!partial} onClick={()=>change('view','')}>Ranked</button>
      <button aria-pressed={partial} onClick={()=>change('view','partial')}>Unranked replays</button>
    </div>
    {partial && <p>Partial recordings include time without data and do not receive a rank.</p>}
    {(failed || data?.partial!==partial || data?.mode!==mode || rows.length===0)?<p role="status">{failed?'Could not load runs. Refresh to retry.':data?.mode!==mode||data.partial!==partial?'Loading runs…':partial?'No partial recordings published yet.':'No completed runs published yet.'}</p>:<>
    <div className={s.filters}>
      {select(instance?'Dungeon':'Target','place',places,place)}
      {select('Difficulty','bracket',brackets,bracket)}
      {instance&&select('Group','group',['Solo','Party','Unknown'],participation,'All groups')}
      {select('Class','class',classes,selectedClass,'All classes')}
      {select('Level','level',levels,level,'All levels')}
      <label className={s.search}>Search
        <input type="search" placeholder="Character, server, class or version" value={query} onChange={e=>change('q',e.target.value)}/>
      </label>
    </div>
    <div className={s.summary}>
      <h2>{place} <span>{bracket}</span></h2>
      <span aria-live="polite">{matches.length} of {runs.length} runs</span>
      <Button size="sm" variant="ghost" onClick={()=>{setExpanded('');setParams({mode,...(partial?{view:'partial'}:{})});}}>Reset</Button>
    </div>
    <div className={s.board}>
      <table aria-label={place+' '+bracket+' rankings'}>
        <thead><tr><th>Rank</th><th>Character</th><th className={s.build}>Class split</th><th className={s.lvl}>Level</th><th className={s.version}>Game version</th>
          <th className={s.damage}>{!instance && runs.every(r=>r.targetHp!=null)?'Max HP':'Damage'}</th><th className={s.time}>Time</th><th aria-sort="descending">DPS ↓</th><th aria-label="Details"/></tr></thead>
        <tbody>{matches.slice(start,start+pageSize).map(r=>{
          const key=r.id;
          const open=expanded===key;
          const character=<a className={s.character} href={r.url} target="_blank" rel="noopener noreferrer"
            title={'Open '+r.name+'’s recorded build in a new tab'} onClick={e=>e.stopPropagation()}>{r.name}</a>;
          return <Fragment key={key}>
            <tr className={open?s.active:s.run} onClick={()=>setExpanded(open?'':key)}>
              <td><span className={s.rank} data-rank={partial?undefined:r.rank}>{partial?'—':r.rank}</span></td>
              <td><div className={s.person}><img alt="" src={icon(r.primary)}/><div>
                {character} {instance&&<Participation value={r.participation}/>}
                <small>{r.world}</small>
                <small className={s.mini}>{r.primary} · L{r.level}</small>
              </div></div></td>
              <td className={s.build}>{r.split}</td><td className={s.lvl}>{r.level}</td><td className={s.version}>{gameVersion(r.gameBuild)}</td>
              <td className={s.damage}>{fmt.format((runs.every(row=>row.targetHp!=null))?r.targetHp??r.damage:r.damage)}</td><td className={s.time}>{elapsed(Math.round(r.seconds*1000))}</td>
              <td><strong>{fmt.format(r.dps)}</strong><div className={s.track}><i style={{width:(100*r.dps/runs[0]!.dps)+'%'}}/></div></td>
              <td className={s.arrow}><button type="button" aria-expanded={open} aria-label={'Run details for '+r.name}>{open?'−':'+'}</button></td>
            </tr>
            {open && <tr><td colSpan={9} className={s.detail}><div>
              <div><h3>{character} · {r.world}</h3><p>Level {r.level} · {r.split}</p>
                {r.id&&<p><a className={s.character} href={'/leaderboards/'+r.id+'/replay'}>View DPS replay</a>{r.captured&&' · Build captured '+new Date(r.captured).toLocaleString()}</p>}
                <p>Game version {gameVersion(r.gameBuild)}</p>
                {r.targetHp && <p>Max HP {fmt.format(r.targetHp)}</p>}
                <p>{fmt.format(r.damage)} damage in {elapsed(Math.round(r.seconds*1000))}</p>
                <small>{instance?'Includes time between fights.':'One focused target.'}</small>
              </div>
              <div><h3>Damage by ability</h3>
              {data && <Summary id={r.id} names={data.names}/>}</div>
            </div></td></tr>}
          </Fragment>;
        })}</tbody>
      </table>
      {matches.length===0 && <div className={s.empty}><h3>No matching runs</h3><p>Try another character or remove a filter.</p>
        <Button onClick={()=>setParams({mode,place,bracket,...(partial?{view:'partial'}:{})})}>Clear search and filters</Button></div>}
    </div>
    {matches.length>0 && <div className={s.pager}><span>{partial?'Unranked recordings':'Ranks stay relative to the full board.'}</span>
      <Button size="sm" disabled={page===1} onClick={()=>change('page',String(page-1))}>Previous</Button>
      <span>{page} / {pages}</span>
      <Button size="sm" disabled={page===pages} onClick={()=>change('page',String(page+1))}>Next</Button>
    </div>}
    </>}
  </section>;
}
