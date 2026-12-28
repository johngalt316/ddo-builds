// Compare several local probe recordings. Only aggregate counts leave this process on stdout.
import {createReadStream} from 'node:fs';
import {createInterface} from 'node:readline';
import {basename} from 'node:path';
const runs=new Map();
if(process.argv.length<3)throw Error('Usage: node Compare-Delivery.mjs first.jsonl [second.jsonl ...]');
for(const path of process.argv.slice(2)){
  let key,done=false,seq=0;
  for await(const line of createInterface({input:createReadStream(path),crlfDelay:Infinity})){
    if(!line.trim()) continue;
    const {kind,data:d,seq:n}=JSON.parse(line);
    if(n!==++seq)throw Error('Sequence gap in '+basename(path));
    if(kind==='start'){
      if(d.schema!=='ddobuilds.probe.v1')throw Error('Expected a local probe.');
      key=[d.host??'unknown',d.sdk,d.gameBuild,d.meterVersion,d.focused?'focused':'all'].join(' / ');
      if(!runs.has(key))runs.set(key,new Map());
    }
    if(kind==='end')done=!d.truncated && d.dropped===0;
    if(kind!=='script' || !['OnDamage','OnPhysicalDamage','OnDamageCritical','Combat_OnHit_Agent__Melee'].includes(d.fx))continue;
    const group=runs.get(key);
    const name=d.fx+' → '+(d.target==='self'?'self':d.target==='unknown'?'unknown':'other');
    if(!group.has(name))group.set(name,{events:0,source:0,selfSource:0,secondary:0,collection:0,populated:0,damageValue:0,damageFlags:0});
    const row=group.get(name);
    row.events++;
    if(d.sourcePresent??(!!d.source && d.source!=='unknown'))row.source++;
    if(d.source==='self')row.selfSource++;
    if(d.SecondaryFxId)row.secondary++;
    const probe=d.damageProbe;
    if(d.propertiesPresent??(!!probe && probe.state!=='no_collection'))row.collection++;
    if(probe?.state==='populated')row.populated++;
    for(const field of ['DamageValue','DamageFlags']){
      const reads=probe?.checks?.[field];
      if([reads?.direct,reads?.enumerated].some(x=>x?.number!=null || x?.scalar!=null))
        row[field==='DamageValue'?'damageValue':'damageFlags']++;
    }
  }
  if(!done)console.warn('Incomplete recording:',basename(path));
}
for(const [key,rows] of runs){
  console.log('Host / SDK / game / meter / scope:',key);
  console.table(Object.fromEntries(rows));
}