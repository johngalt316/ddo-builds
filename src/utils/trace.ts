export type Names=Record<string,string>;
export interface Dictionaries {quests:Names;areas:Names;abilities:Names;monsters:Names}
export type Score={id:string;world?:string|null;participation?:'party'|'solo'|'unknown'|null;characterName:string;buildUrl:string;buildSource:string;buildCapturedAt?:string;upload_type:'instance'|'target';
  duration_ms:number;quest_did:number|null;target_did:number|null;area_did:number|null;target_max_hp:number|null;
  tier:string|null;difficulty:string|null;skulls:number|null;character_level:number;classes:string;game_build:string;
  meter_version:string;schema_version:string;self_estimate:number;personal_dps:number;started_at:string;capture_complete:number};
export type Ability={action:string;did:number|null;amount:number;casts:number|null;drops:number};
export type Detail=Score&{abilities:Ability[]};
export async function get<T>(url:string,signal?:AbortSignal):Promise<T>{
  const response=await fetch(url,{signal});
  if(!response.ok)throw Error('Recording unavailable');
  return response.json();
}
export async function dictionaries(targets:boolean,signal?:AbortSignal):Promise<Dictionaries>{
  const [names,monsters]=await Promise.all([get<Omit<Dictionaries,'monsters'>>('/data/combat-names.en.json',signal),
    targets?get<Names>('/data/monsters.en.json',signal):{}]);
  return {...names,monsters};
}
export function place(r:Score,n:Dictionaries){
  return r.upload_type==='target'?n.monsters[String(r.target_did)]??('Target '+(r.target_did??'unknown')):
    n.quests[String(r.quest_did)]??n.areas[String(r.area_did)]??('Quest '+r.quest_did);
}
export const title=(s:string)=>s.replace(/_/g,' ').replace(/\b[a-z]/g,x=>x.toUpperCase());
export const bracket=(r:Score)=>r.upload_type==='target'&&!r.difficulty?'No difficulty':
  [r.tier&&title(r.tier),r.skulls?'R'+r.skulls:title(r.difficulty??'')].filter(Boolean).join(' ')||'Unknown';
export function split(r:Score){
  const classes=JSON.parse(r.classes) as {base:string,archetype:string|null,levels:number}[];
  return classes.sort((a,b)=>b.levels-a.levels).map(c=>({name:title(c.archetype||c.base),levels:c.levels}));
}
export function ability(action:string|null,did:number|null,n:Names){
  if(action==='melee_hate')return 'Melee + Hate';
  if(action==='two_handed_melee')return 'Two-handed melee';
  if(action && action!=='unassigned' && action!=='ability_'+did)return title(action);
  return did?n[did]??'Ability '+did:'Unassigned';
}
export const elapsed=(ms:number)=>Math.floor(ms/60000)+':'+String(Math.floor(ms/1000)%60).padStart(2,'0')+'.'+String(Math.floor(ms%1000)).padStart(3,'0');
export type TraceEvent={kind:string;ms:number;actor?:number;target?:number;targetDid?:number;cast?:number;
  action?:string;abilityDid?:number;raw?:number;effective?:number;before?:number;after?:number;flags?:number};
const types='Slash Pierce Bludgeon Acid Sonic Fire Electric Cold Good Evil Lawful Chaotic Silver Adamantine Mithril Cold-Iron Poison Epic Magic Force Suffocation Light Positive Negative Repair Bane Strength Constitution Dexterity Intelligence Wisdom Charisma'.split(' ');
export function prepare(events:TraceEvent[],names:Dictionaries){
  const casts=new Map<number,TraceEvent>();
  return events.flatMap(e=>{
    if(e.kind==='cast' && e.cast)casts.set(e.cast,e);
    if(!['component','hp_loss','observed_loss'].includes(e.kind))return [];
    const cast=e.cast?casts.get(e.cast):undefined;
    if((e.actor??cast?.actor)!==1)return [];
    const raw=e.raw??e.before!-e.after!;
    return [{ms:e.ms,cast:e.cast,raw,effective:e.effective??e.before!-Math.max(0,e.after!),
      ability:ability(e.action??cast?.action??null,e.abilityDid??cast?.abilityDid??null,names.abilities),
      target:names.monsters[String(e.targetDid)]??'Target '+e.target,
      type:types.filter((_,i)=>(e.flags??0)&(1<<i)).join(' + ')||'Unknown'}];
  });
}
export type Hit=ReturnType<typeof prepare>[number];
