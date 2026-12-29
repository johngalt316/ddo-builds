// Never persist diagnostic exports. All accepted fields and strings are allowlisted.
export const revision = 'hp-v1';
export class InvalidRun extends Error {}
function check(ok: unknown): asserts ok {
  if (!ok) throw new InvalidRun();
}
function fields(value: unknown, keys: string): asserts value is Record<string, unknown> {
  check(value && typeof value === 'object' && !Array.isArray(value));
  const required = keys.split(' ');
  check(Object.keys(value).length === required.length && required.every(k => Object.hasOwn(value, k)));
}
function int(n: unknown, min = 1, max = 0xffffffff): n is number {
  return typeof n === 'number' && Number.isSafeInteger(n) && n >= min && n <= max;
}
function one(value: unknown, list: string): value is string {
  return typeof value === 'string' && list.split(' ').includes(value);
}
export function uuid(id: unknown): id is string {
  return typeof id === 'string' && /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/.test(id);
}
const archetypes: Record<string,string> = {
  dragon_lord:'fighter', dark_apostate:'cleric', dark_hunter:'ranger', blightcaster:'druid',
  sacred_fist:'paladin', stormsinger:'bard', acolyte_of_the_skin:'warlock', dragon_disciple:'monk',
  arcane_trickster:'rogue', wild_mage:'sorcerer'
};
const actions = 'unassigned melee unarmed ranged two_handed_melee whirlwind_attack melee_hate trip sunder moonlance ice_flowers';
function validAction(key:unknown,did:unknown):key is string {
  return one(key,actions) || (int(did) && key==='ability_'+did);
}
type Cast = {actor:number, action:string, did:number|null};
type Ability = Cast & {amount:number, drops:number, casts:Set<number>};

export function parseRun(run: unknown) {
  fieldsWithEvents(run);
  const {events,...header}=run;
  check(Array.isArray(events) && int(events.length,1,50000));
  const scorer=startRun(header);
  scorer.add(events);
  return scorer.finish();
}

function fieldsWithEvents(run:unknown): asserts run is Record<string,unknown> {
  check(run && typeof run==='object' && Object.hasOwn(run,'events'));
}

// The same allowlist applies before temporary storage and at final scoring.
export function validatePart(events:unknown): asserts events is unknown[] {
  check(Array.isArray(events) && int(events.length,1,32000));
  for (const event of events) {
    if ((event as {kind?:unknown}|null)?.kind==='component') {
      fields(event,'seq ms kind target targetDid raw effective flags cast actor action abilityDid');
      const {seq,ms,target,targetDid,raw,effective,flags,cast,actor,action,abilityDid}=event;
      check(int(seq,1,1000000) && int(ms,0,86400000) && int(target,1,50000) && int(raw) && int(effective,1,raw));
      check((targetDid===null||int(targetDid)) && int(flags,0) && actor===1 && (cast===null||int(cast,1,50000))
        && validAction(action,abilityDid) && (abilityDid===null||int(abilityDid)));
      continue;
    }
    const kind=(event as {kind?:unknown}|null)?.kind;
    if (kind==='move') {
      fields(event,'seq ms kind block room x y z heading');
      validatePlace(event);
      check(event.heading===null || int(event.heading,0,359));
      continue;
    }
    if (kind==='death') {
      fields(event,'seq ms kind target targetDid block room x y z');
      validatePlace(event);
      check((event.target===null || int(event.target,1,50000)) && (event.targetDid===null || int(event.targetDid)));
      continue;
    }
    if (kind!=='observed_loss') { validateEvent(event); continue; }
    fields(event,'seq ms kind target before after cast actor action abilityDid');
    const {seq,ms,target,before,after,cast,actor,action,abilityDid}=event;
    check(int(seq,1,1000000) && int(ms,0,86400000) && int(target,1,50000) && int(before) && int(after,-2147483648,before-1));
    check((cast===null || int(cast,1,50000)) && (actor===null || int(actor,1,1024)) &&
      (action===null || validAction(action,abilityDid)) && (abilityDid===null || int(abilityDid)));
  }
}

// Positions use the game's dungeon block and room numbers. Only definition IDs describe monsters.
function validatePlace(e:Record<string,unknown>) {
  const near=(n:unknown)=>typeof n==='number' && Number.isFinite(n) && Math.abs(n)<=100000;
  check(int(e.seq,1,1000000) && int(e.ms,0,86400000) && int(e.block,0x80200000,0x802fffff) && int(e.room,0,65535)
    && near(e.x) && near(e.y) && near(e.z));
}

function validateEvent(e:unknown) {
  const kind=(e as Record<string,unknown>|null)?.kind;
  check(one(kind,'cast hit_signal hp_loss hp_gain'));
  fields(e,'seq ms kind ' + (kind === 'cast' ? 'cast actor action abilityDid' :
    kind === 'hit_signal' ? 'cast actor target fx secondaryFx' :
    kind === 'hp_loss' ? 'target before after cast match' : 'recipient before after'));
  const {ms,cast,actor,target,before,after}=e;
  check(int(e.seq,1,1000000) && int(ms,0,86400000));
  if (kind==='cast') {
    check(int(cast,1,50000) && int(actor,1,1024) && validAction(e.action,e.abilityDid));
    check(e.abilityDid===null || int(e.abilityDid));
  } else if (kind==='hp_gain') {
    check(e.recipient==='self' && int(before,0) && int(after,before+1));
  } else {
    check(int(target,1,50000) && (cast===null || int(cast,1,50000)));
    if (kind==='hit_signal') check((actor===null || int(actor,1,1024)) && int(e.fx) && int(e.secondaryFx,0));
    else check(int(before) && int(after,-2147483648,before-1) && one(e.match,cast===null?'unmatched ambiguous':'estimated'));
  }
  return e;
}

export function startRun(run: unknown) {
  const type = (run as Record<string,unknown> | null)?.type;
  check(type === 'instance' || type === 'target');
  const extra=run as Record<string,unknown>;
  const hasWorld=Object.hasOwn(extra,'world'), hasGroup=type==='instance' && Object.hasOwn(extra,'participation');
  if(hasWorld)check(typeof extra.world==='string' && /^\p{L}[\p{L}\p{M}0-9 '’-]{0,47}$/u.test(extra.world));
  if(hasGroup)check(one(extra.participation,'solo party unknown'));
  const world=hasWorld?extra.world as string:null;
  const participation=hasGroup?extra.participation as string:type==='instance'?'unknown':null;
  fields(run, 'schema type runId origin meterVersion gameBuild startedAt durationMs endReason quest character capture' +
    (type === 'target' ? ' target' : '')+(hasWorld?' world':'')+(hasGroup?' participation':''));
  const {schema,runId,origin,meterVersion,gameBuild,startedAt,durationMs,endReason,quest:q,character,capture} = run;
  check(schema === 'ddobuilds.run.v1' && origin === 'live' && uuid(runId));
  check(typeof meterVersion === 'string' && /^\d{1,4}\.\d{1,4}\.\d{1,4}$/.test(meterVersion));
  check(gameBuild === null || (typeof gameBuild === 'string' && /^\d{1,6}(\.\d{1,6}){2,3}$/.test(gameBuild)));
  check(typeof startedAt === 'string' && /^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d{3})?Z$/.test(startedAt)
    && Number.isFinite(Date.parse(startedAt)) && new Date(startedAt).toISOString().slice(0,19) === startedAt.slice(0,19));
  check(int(durationMs,1,86400000));
  check(one(endReason, type === 'target' ? 'manual target_lost focus_off zone_exit' : 'manual completed zone_exit focus_on'));
  fields(q,'did areaDid tier difficulty skulls');
  const {did,areaDid,tier,difficulty,skulls} = q;
  check(int(did) || (type === 'target' && did === null));
  check(areaDid === null || int(areaDid));
  check(tier === null || one(tier,'heroic epic legendary'));
  check(difficulty === null || one(difficulty,'solo casual normal hard elite reaper explorer'));
  check(skulls === null || (difficulty === 'reaper' && int(skulls,1,10)));
  let targetDid:number|null = null;
  if (type === 'target') {
    fields(run.target,'id did');
    check(run.target.id === 1 && (run.target.did === null || int(run.target.did)));
    targetDid = run.target.did;
  }
  fields(character,'level classes buildSnapshotId');
  const {level,classes} = character;
  check(character.buildSnapshotId === null && int(level,1,40) && Array.isArray(classes) && int(classes.length,1,3));
  const seen = new Set<string>();
  const split = classes.map((c:unknown) => {
    fields(c,'base archetype levels');
    const {base,archetype,levels} = c;
    check(one(base,'fighter barbarian paladin ranger rogue cleric bard wizard sorcerer monk favored_soul artificer druid warlock alchemist')
      && !seen.has(base) && int(levels,1,20));
    check(archetype === null || (typeof archetype === 'string' && Object.hasOwn(archetypes,archetype) && archetypes[archetype] === base));
    seen.add(base);
    return {base,archetype,levels};
  });
  check(split.reduce((n,c)=>n+c.levels,0) === Math.min(level,20));
  fields(capture,'complete gaps truncated errors measurement attribution');
  const {complete,gaps,truncated,errors,measurement,attribution} = capture;
  check(typeof complete === 'boolean' && typeof truncated === 'boolean' && int(errors,0));
  check((measurement === 'target_hp_delta' && attribution === 'single_cast_450ms_v1') ||
    (measurement === 'damage_fraction_v1' && attribution === 'originator_v1'));
  check(Array.isArray(gaps) && gaps.length <= 1000);
  let gapEnd = 0;
  for (const gap of gaps as unknown[]) {
    fields(gap,'fromMs toMs reason');
    check(int(gap.fromMs,gapEnd,durationMs) && int(gap.toMs,gap.fromMs+1,durationMs) && one(gap.reason,'pause disconnect loading'));
    gapEnd = gap.toMs;
  }
  check(!complete || (!truncated && !errors && !gaps.length && (type === 'target' || endReason === 'completed')));
  let count=0;
  const casts = new Map<number,Cast>();
  const pending = new Map<number,{ms:number,cast:number|null,different:number}>();
  const abilities = new Map<string,Ability>();
  let last = 0, gapIndex = 0, total = 0, self = 0, other = 0, gains = 0;
  const add=(events:unknown[])=>{
    for (const event of events) {
      const e=validateEvent(event);
      const kind=e.kind;
      const {ms,cast,actor,target,before,after} = e;
      check(++count === e.seq && int(ms,last,durationMs));
      last = ms;
      while (gapIndex < gaps.length && ms >= gaps[gapIndex].toMs) {
        pending.clear();
        gapIndex++;
      }
      check(gapIndex === gaps.length || ms < gaps[gapIndex].fromMs);
      if (kind === 'cast') {
        check(int(cast,1,50000) && !casts.has(cast) && int(actor,1,1024) && validAction(e.action,e.abilityDid));
        check(e.abilityDid === null || int(e.abilityDid));
        casts.set(cast,{actor,action:e.action,did:e.abilityDid});
        continue;
      }
      if (kind === 'hp_gain') {
        check(e.recipient === 'self' && int(before,0) && int(after,before+1));
        gains += after-before;
        continue;
      }
      check(int(target,1,type === 'target' ? 1 : 50000));
      if (kind === 'hit_signal') {
        check((actor === null || int(actor,1,1024)) && int(e.fx) && int(e.secondaryFx,0));
        check(cast === null || (int(cast) && casts.get(cast)?.actor === actor));
        // Only the latest signal and latest differing cast can affect the 450 ms test.
        const prev=pending.get(target);
        const different=prev ? (prev.cast===cast ? prev.different : prev.ms) : -Infinity;
        pending.set(target,{ms,cast,different});
        continue;
      }
      check(int(before) && int(after,-2147483648,before-1));
      const amount = before-Math.max(0,after);
      total += amount;
      const hit = pending.get(target);
      pending.delete(target);
      if (cast === null) {
        check(one(e.match,'unmatched ambiguous'));
        continue;
      }
      check(int(cast) && e.match === 'estimated' && hit && hit.cast===cast && ms-hit.ms<=450 && ms-hit.different>450);
      const use = casts.get(cast);
      check(use);
      if (use.actor === 1) self += amount;
      else other += amount;
      const key = use.actor + '/' + use.action;
      const a = abilities.get(key) ?? {...use,amount:0,drops:0,casts:new Set<number>()};
      check(a.did === use.did);
      a.amount += amount;
      a.drops++;
      a.casts.add(cast);
      abilities.set(key,a);
      check(abilities.size <= 64);
    }
  };
  const metadata={type,runId,schema,meterVersion,gameBuild,startedAt,durationMs,targetDid,did,areaDid,tier,difficulty,skulls,
    level,split,complete,measurement,attribution,world,participation};
  const finish=()=>{
    check(total > 0);
    return {...metadata,total,self,other,unknown:total-self-other,gains,abilities:[...abilities.values()]};
  };
  return {add,finish,metadata};
}

// A client claim is checked for internal consistency, never treated as a verified replay.
export function clientScore(header:unknown,summary:unknown) {
  const {metadata}=startRun(header);
  fields(summary,'revision total self other unknown gains hits targetMaxHp abilities');
  const {total,self,other,unknown,gains,hits,targetMaxHp,abilities}=summary;
  const max=0xffffffff*1000000;
  check(summary.revision===revision && int(total,1,max) && int(self,0,max) && int(other,0,max)
    && int(unknown,0,max) && int(gains,0,max) && self+other+unknown===total);
  if (metadata.measurement==='damage_fraction_v1') check(self===total && other===0 && unknown===0);
  check(int(hits,1,1000000) && hits<=total && total<=hits*0xffffffff);
  check(targetMaxHp===null || (metadata.type==='target' && int(targetMaxHp)));
  check(Array.isArray(abilities) && abilities.length<=64);
  let personal=0,others=0,matched=0;
  const seen=new Set<string>();
  const rows=abilities.map((row:unknown)=>{
    fields(row,'actor action did amount drops casts');
    const {actor,action,did,amount,drops,casts}=row;
    check(int(actor,1,1024) && validAction(action,did) && (did===null || int(did)));
    check(int(drops,1,hits) && int(amount,drops,drops*0xffffffff) && (casts===null || int(casts,1,drops)));
    const key=actor+'/'+action;
    check(!seen.has(key));
    seen.add(key);
    if (actor===1) personal+=amount; else others+=amount;
    matched+=drops;
    return {actor,action,did,amount,drops,casts};
  });
  check(personal===self && others===other && (unknown===0?matched===hits:matched<hits && hits-matched<=unknown));
  return {...metadata,total,self,other,unknown,gains,hits,targetMaxHp,abilities:rows};

}
