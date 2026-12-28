// Event-only analysis. Never substitute HP deltas for a missing event or max HP.
import {createReadStream} from 'node:fs';
import {createInterface} from 'node:readline';
const path=process.argv[2];
if(!path) throw Error('Usage: node Damage.mjs probe.jsonl');
const caps=new Map(),events=[];
let closed=false,last=0;
for await(const line of createInterface({input:createReadStream(path),crlfDelay:Infinity})){
  if(!line.trim())continue;
  const {seq,kind,ms,data:d}=JSON.parse(line);
  if(seq!==last+1)console.warn('Sequence gap at',seq);
  last=seq;
  if(kind==='end')closed=!d.truncated && d.dropped===0;
  if(kind==='maxHp' && d.max>0){
    if(!caps.has(d.actor))caps.set(d.actor,[]);
    caps.get(d.actor).push({seq,max:d.max});
  }
  if(kind!=='script'||!['OnDamage','OnPhysicalDamage','OnDamageCritical'].includes(d.fx))continue;
  const get=name=>d.fields?.find(f=>f.field===name);
  const flags=get('DamageFlags');
  events.push({seq,ms,fx:d.fx,actor:get('Damage_Originator')?.value??d.attacker??d.source,target:d.target,
    flags:flags?.value,types:flags?.flags?.join('+'),fraction:get('Damage_Percentage')?.value,
    flat:get('DamageValue')?.value});
}
if(!closed)console.warn('Incomplete capture');
for(const e of events){
  const timeline=caps.get(e.target)??[];
  const cap=timeline.findLast(x=>x.seq<=e.seq)??timeline[0];
  const scaled=cap && Number.isFinite(e.fraction)?e.fraction*cap.max:null;
  console.log(JSON.stringify({...e,max:cap?.max??null,lateCap:!!cap && cap.seq>e.seq,
    estimatedPoints:scaled==null?null:Math.round(scaled),
    residual:scaled==null?null:Math.abs(scaled-Math.round(scaled))}));
}