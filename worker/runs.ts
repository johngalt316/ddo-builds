import { InvalidRun, parseRun, revision, uuid, clientScore, validatePart } from './run-contract';

import { readSnapshot } from './build-snapshot';
import { encodeBuild } from '../src/utils/compression';

export interface RunBindings {
  RUN_DB?: D1Database;
  RUN_FILES?: R2Bucket;
  RUN_LIMITER?: RateLimit;
}
const maxBytes = 4 * 1024 * 1024;
const tooLarge=()=>error(413,'compressed recording exceeds 4 MiB');
const headers = {'cache-control':'private, no-store'};
const reply = (status:number, body:unknown) => Response.json(body,{status,headers});
const error = (status:number, message:string) => reply(status,{error:message});
const unavailable = () => error(503,'archive unavailable');
const missing = () => error(404,'not found');

export async function digest(text:string) {
  const bytes = await crypto.subtle.digest('SHA-256',new TextEncoder().encode(text));
  return Array.from(new Uint8Array(bytes),n=>n.toString(16).padStart(2,'0')).join('');
}

async function readJson(req:Request,limit:number):Promise<Response|{payload:unknown,text:string}> {
  if (req.headers.get('content-type')?.split(';')[0].trim().toLowerCase() !== 'application/json' ||
      req.headers.has('content-encoding')) return error(415,'expected uncompressed JSON');
  if (Number(req.headers.get('content-length')) > limit) return error(413,'request too large');
  const reader=req.body?.getReader();
  if (!reader) return error(400,'empty request');
  const decoder=new TextDecoder('utf-8',{fatal:true,ignoreBOM:false});
  let size=0, text='';
  try {
    while (true) {
      const {done,value}=await reader.read();
      if (done) break;
      size+=value.byteLength;
      if (size>limit) {
        await reader.cancel();
        return error(413,'request too large');
      }
      text+=decoder.decode(value,{stream:true});
    }
    text+=decoder.decode();
    return {payload:JSON.parse(text),text};
  } catch {
    return error(400,'invalid JSON');
  }
}

async function parseBody(req:Request) {
  const input=await readJson(req,maxBytes);
  if (input instanceof Response) return input;
  const {payload}=input;
  try {
    const run=parseRun(payload);
    // Re-serialize the validated value so duplicate keys cannot carry hidden text.
    return {run,json:JSON.stringify(payload)};
  } catch (e) {
    if (e instanceof InvalidRun) return error(422,'invalid run');
    return error(400,'invalid JSON');
  }
}

export async function dailyQuota(db:D1Database,owner:string) {
  const row=await db.prepare(`SELECT
    COALESCE((SELECT daily_limit FROM trace_daily_limits WHERE owner_id=?),3) AS dailyLimit,
    COALESCE((SELECT uploads FROM trace_daily_usage WHERE owner_id=? AND day_utc=date('now')),0) AS used,
    strftime('%Y-%m-%dT00:00:00Z','now','+1 day') AS resetsAt`)
    .bind(owner,owner).first<{dailyLimit:number,used:number,resetsAt:string}>();
  if (!row) throw new Error('quota unavailable');
  if(row.dailyLimit===0)return {...row,dailyLimit:null,remaining:null};
  return {...row,remaining:Math.max(0,row.dailyLimit-row.used)};
}

function exhausted(quota:Awaited<ReturnType<typeof dailyQuota>>) {
  const wait=Math.max(1,Math.ceil((Date.parse(quota.resetsAt)-Date.now())/1000));
  return Response.json({error:'daily upload limit reached',...quota},
    {status:429,headers:{...headers,'retry-after':String(wait)}});
}

async function upload(req:Request,db:D1Database,files:R2Bucket,owner:string) {
  const result=await parseBody(req);
  if (result instanceof Response) return result;
  const {run:r,json}=result;
  return saveRun(db,files,owner,r,await digest(json),async()=>
    new Response(new Response(json).body!.pipeThrough(new CompressionStream('gzip'))).arrayBuffer());
}

async function saveRun(db:D1Database,files:R2Bucket,owner:string,r:ReturnType<typeof parseRun | typeof clientScore>,
  hash:string,compress:(()=>Promise<ArrayBuffer>)|null,session?:string,manifest?:string,partBytes=0,parts=0) {
  async function existing() {
    const row=await db.prepare('SELECT id,build_url AS buildUrl,content_sha256,deleting FROM trace_runs WHERE owner_id=? AND client_run_id=?')
      .bind(owner,r.runId).first<{id:string,buildUrl:string|null,content_sha256:string,deleting:number}>();
    if (!row) return null;
    return !row.deleting && row.content_sha256===hash ? reply(200,{id:row.id,buildUrl:row.buildUrl}) : error(409,'run ID already used');
  }
  const previous=await existing();
  if (previous) return previous;
  // Avoid object writes at the limit. The database trigger handles concurrent requests.
  const quota=await dailyQuota(db,owner);
  if (quota.remaining===0) return (await existing()) ?? exhausted(quota);
  const id=crypto.randomUUID();
  const record=manifest?JSON.parse(manifest) as Manifest:undefined;
  const build=record?.build;
  // Use the normal /b/ share decoder, with the snapshot owned by this run.
  const buildUrl=record?.publication==='public'?'/b/r'+id.replaceAll('-',''):null;
  const snapshot=buildUrl && build ? readSnapshot(build.ddobuild,r.level,build.gearDetails):null;
  if(buildUrl && !snapshot)return error(422,'invalid build');
  const encoded=snapshot?await encodeBuild(snapshot):null;
  const key=manifest?'summary/'+id:'v1/'+id+'.json.gz';
  const compressed=compress?await compress():null;
  const bytes=compressed?.byteLength??(partBytes+new TextEncoder().encode(manifest).byteLength);
  if(compressed && compressed.byteLength>maxBytes)return tooLarge();
  const usage=await db.prepare('SELECT COUNT(*) AS n, COALESCE(SUM(stored_bytes),0) AS bytes FROM trace_runs WHERE owner_id=?')
    .bind(owner).first<{n:number,bytes:number}>();
  if (!usage || usage.n>=500 || usage.bytes+bytes+(encoded?.length??0)>256*1024*1024)
    return error(409,'archive quota reached');
  if (compressed && !await files.put(key,compressed,{onlyIf:{etagDoesNotMatch:'*'}})) return unavailable();
  try {
    await db.batch([
      db.prepare(`INSERT INTO trace_runs
        (id,owner_id,client_run_id,object_key,content_sha256,schema_version,meter_version,game_build,
         upload_type,target_did,stored_bytes,started_at,duration_ms,quest_did,area_did,tier,difficulty,skulls,
         character_level,capture_complete,measurement,attribution,upload_session,client_manifest,hits,target_max_hp,replay_parts,
         build_snapshot_id,build_url,character_name,build_source,world,participation,build_encoded)
        VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)`)
        .bind(id,owner,r.runId,key,hash,r.schema,r.meterVersion,r.gameBuild,r.type,r.targetDid,bytes+(encoded?.length??0),
          r.startedAt,r.durationMs,r.did,r.areaDid,r.tier,r.difficulty,r.skulls,r.level,Number(r.complete),r.measurement,r.attribution,session??null,
          manifest??null,"hits" in r?r.hits:null,"targetMaxHp" in r?r.targetMaxHp:null,parts,
          build?id:null,buildUrl,build?.characterName??null,build?.source??null,r.world,r.participation,encoded),
      ...r.split.map(c=>db.prepare('INSERT INTO trace_classes (run_id,base_class,archetype,levels) VALUES (?,?,?,?)')
        .bind(id,c.base,c.archetype,c.levels)),
      db.prepare(`INSERT INTO trace_scores
        (run_id,revision,observed_loss,self_estimate,other_estimate,unattributed,self_hp_gained,reason)
        VALUES (?,?,?,?,?,?,?,?)`).bind(id,revision,r.total,r.self,r.other,r.unknown,r.gains,manifest?'client reported':'estimated attribution'),
      ...r.abilities.map(a=>db.prepare(`INSERT INTO trace_abilities
        (run_id,revision,actor,action_key,ability_did,effective_loss,drops,matched_casts) VALUES (?,?,?,?,?,?,?,?)`)
        .bind(id,revision,a.actor,a.action,a.did,a.amount,a.drops,a.casts instanceof Set?a.casts.size:a.casts))
    ]);
  } catch {
    // A competing retry can win the unique constraint. Check whether our own
    // transaction committed before removing the object from this attempt.
    const committed=await db.prepare('SELECT id FROM trace_runs WHERE id=?').bind(id).first();
    if (!committed && compressed) await files.delete(key);
    const duplicate=await existing();
    if (duplicate) return duplicate;
    const current=await dailyQuota(db,owner);
    return current.remaining===0 ? exhausted(current) : unavailable();
  }
  return reply(201,{id,buildUrl});
}

const chunkPath='/api/runs/uploads';
const partLimit=2*1024*1024;
type GearDetail=NonNullable<Parameters<typeof readSnapshot>[2]>[number];
function validGearDetail(d:GearDetail){
  const uint=(n:number)=>Number.isInteger(n) && n>=0 && n<=0xffffffff;
  return d && typeof d==='object' && Object.keys(d).length===6 &&
    typeof d.slot==='string' && /^(Helmet|Necklace|Trinket|Cloak|Belt|Goggles|Gloves|Boots|Bracers|Armor|MainHand|OffHand|Quiver|Arrow|Ring[12])$/.test(d.slot) &&
    uint(d.item) && uint(d.did) && Number.isInteger(d.position) && d.position>=-2 && d.position<=10 &&
    (d.socket===null || (Number.isInteger(d.socket) && Math.abs(d.socket)<=2147483648)) &&
    typeof d.label==='string' && d.label.length<=256 && !/[\x00-\x1f]/.test(d.label);
}
type RunBuild={gearDetails?:GearDetail[],characterName:string,source:'first_damage'|'attached_later',capturedAt:string,ddobuild:string};
type Manifest={header:Record<string,unknown>,summary:unknown,sha256:string[],build?:RunBuild,publication?:'public'};
function validBuild(b:RunBuild) {
  return b && typeof b==='object' && Object.keys(b).length===(b.gearDetails===undefined?4:5) &&
    (b.gearDetails===undefined || (Array.isArray(b.gearDetails) && b.gearDetails.length<=256 && b.gearDetails.every(validGearDetail))) &&
    typeof b.characterName==='string' && /^[\p{L}\p{M}\p{N}'’ -]{1,80}$/u.test(b.characterName) && b.characterName.trim().length>0 &&
    (b.source==='first_damage'||b.source==='attached_later') &&
    typeof b.capturedAt==='string' && /^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d{1,7})?Z$/.test(b.capturedAt) && Number.isFinite(Date.parse(b.capturedAt)) &&
    typeof b.ddobuild==='string' && new TextEncoder().encode(b.ddobuild).length<=262144 &&
    b.ddobuild.startsWith('<DDOBuilderCharacterData><Character ') && b.ddobuild.endsWith('</Character></DDOBuilderCharacterData>') &&
    !/[\u0000]|<!|<\?/.test(b.ddobuild);
}
type Session={id:string,manifest:string,expires:number};
const partKey=(id:string,index:number)=>'replays/'+id+'/'+index;

// Expired sessions can never finalize. Remove their objects before reusing an owner slot.
export async function cleanExpired(env:RunBindings,owner?:string) {
  const {RUN_DB:db,RUN_FILES:files}=env;
  if (!db || !files) return;
  const rows=await db.prepare('SELECT id FROM trace_staging WHERE expires<=unixepoch() AND (? IS NULL OR owner_id=?) LIMIT 10')
    .bind(owner??null,owner??null).all<{id:string}>();
  for (const {id} of rows.results) {
    await files.delete(Array.from({length:32},(_,i)=>partKey(id,i)));
    await db.prepare('DELETE FROM trace_staging WHERE id=? AND expires<=unixepoch()').bind(id).run();
  }
  if (owner) return;
  // Finish deletions that were interrupted after the runs were hidden.
  await purge(db,files);
}

// Removes hidden runs with their replay files. Small batches stay within the R2 limit of 1000 keys per call.
// Anything left after the last batch is picked up by the hourly cleanup.
async function purge(db:D1Database,files:R2Bucket,owner?:string,id?:string) {
  for (let batch=0;batch<10;batch++) {
    const {results}=await db.prepare(`SELECT id,object_key,upload_session,client_manifest IS NOT NULL AS client,replay_parts FROM trace_runs
      WHERE deleting=1 AND (?1 IS NULL OR owner_id=?1) AND (?2 IS NULL OR id=?2) LIMIT 30`)
      .bind(owner??null,id??null).all<{id:string,object_key:string,upload_session:string,client:number,replay_parts:number}>();
    if (!results.length) return;
    const keys=results.flatMap(r=>r.client?Array.from({length:r.replay_parts},(_,i)=>partKey(r.upload_session,i)):[r.object_key]);
    if (keys.length) await files.delete(keys);
    // Scores, classes and abilities go with the run.
    await db.prepare('DELETE FROM trace_runs WHERE deleting=1 AND id IN (SELECT value FROM json_each(?))')
      .bind(JSON.stringify(results.map(r=>r.id))).run();
    if (results.length<30) return;
  }
}

// Deletes one run, or all of the owner's runs. They are hidden first, so a failure part way
// never leaves a public run without its replay.
export async function deleteRuns(db:D1Database,files:R2Bucket,owner:string,id?:string) {
  const hidden=await db.prepare('UPDATE trace_runs SET deleting=1 WHERE owner_id=?1 AND (?2 IS NULL OR id=?2) RETURNING id')
    .bind(owner,id??null).all();
  if (hidden.results.length) await purge(db,files,owner,id);
  return hidden.results.length;
}

async function chunks(req:Request,db:D1Database,files:R2Bucket,path:string,owner:string) {
  const [id,op,...extra]=path.slice(chunkPath.length+1).split('/');
  if (extra.length || (id && !uuid(id))) return missing();
  if (!id && req.method==='POST') {
    const input=await readJson(req,640*1024);
    if (input instanceof Response) return input;
    const data=input.payload as Manifest;
    if (!data || Object.keys(data).some(k=>!['header','summary','sha256','build','publication'].includes(k)) ||
        (data.publication!==undefined && (data.publication!=='public'||!data.build)) ||
        (data.build!==undefined && !validBuild(data.build)) || !Array.isArray(data.sha256) ||
        !data.sha256.length || data.sha256.length>32 ||
        !data.sha256.every(h=>typeof h==='string' && /^[0-9a-f]{64}$/.test(h)))
      return error(422,'invalid manifest');
    const score=clientScore(data.header,data.summary);
    if(data.build && !readSnapshot(data.build.ddobuild,score.level,data.build.gearDetails))return error(422,'invalid build or level mismatch');
    if(data.publication && (score.other!==0 || score.unknown!==0))return error(422,'only personal runs can be published');
    const manifest=JSON.stringify(data);
    const saved=await db.prepare('SELECT id,build_url AS buildUrl,client_manifest,deleting FROM trace_runs WHERE owner_id=? AND client_run_id=?')
      .bind(owner,data.header.runId).first<{id:string,buildUrl:string|null,client_manifest:string,deleting:number}>();
    if (saved) return !saved.deleting && saved.client_manifest===manifest?reply(200,{id:saved.id,buildUrl:saved.buildUrl}):error(409,'run ID already used');
    const quota=await dailyQuota(db,owner);
    if (quota.remaining===0) return exhausted(quota);
    await cleanExpired({RUN_DB:db,RUN_FILES:files},owner);
    const row=await db.prepare(`INSERT INTO trace_staging(owner_id,id,manifest,expires) VALUES (?,?,?,unixepoch()+86400)
      ON CONFLICT(owner_id) DO NOTHING RETURNING id,manifest,expires`)
      .bind(owner,crypto.randomUUID(),manifest).first<Session>();
    const active=row??await db.prepare('SELECT * FROM trace_staging WHERE owner_id=?').bind(owner).first<Session>();
    if (!active || active.manifest!==manifest) return reply(409,{error:'another upload in progress',uploadId:active?.id});
    return reply(row?201:200,{uploadId:active.id,expiresAt:active.expires});
  }
  if (!id) return error(405,'method not allowed');
  if (op==='complete' && req.method==='POST') {
    const saved=await db.prepare('SELECT id,build_url AS buildUrl FROM trace_runs WHERE owner_id=? AND upload_session=? AND deleting=0')
      .bind(owner,id).first();
    if (saved) return reply(200,saved);
  }
  const session=await db.prepare('SELECT * FROM trace_staging WHERE owner_id=? AND id=? AND expires>unixepoch()')
    .bind(owner,id).first<Session>();
  if (!session) return missing();
  const {header,summary,sha256,publication}=JSON.parse(session.manifest) as Manifest;
  const keys=sha256.map((_,i)=>partKey(id,i));
  async function discard() {
    const deleted=await db.prepare('DELETE FROM trace_staging WHERE owner_id=? AND id=?').bind(owner,id).run();
    if (deleted.meta.changes) await files.delete(keys);
  }
  if (op===undefined && req.method==='DELETE') {
    await discard();
    return new Response(null,{status:204,headers});
  }
  if (op===undefined && req.method==='GET') {
    const list=await files.list({prefix:'replays/'+id+'/'});
    const stored=new Set(list.objects.map(o=>o.key));
    return reply(200,{expiresAt:session.expires,missing:keys.flatMap((key,i)=>stored.has(key)?[]:[i])});
  }
  if (req.method==='PUT' && /^(0|[1-9]\d?)$/.test(op) && Number(op)<keys.length) {
    const input=await readJson(req,partLimit);
    if (input instanceof Response){await discard();return input;}
    const i=Number(op);
    if (await digest(input.text)!==sha256[i]) {await discard();return error(422,'chunk checksum mismatch');}
    try{validatePart(input.payload);}catch(e){await discard();throw e;}
    if (publication && (input.payload as {actor?:number}[]).some(e=>e.actor!=null && e.actor!==1))
      {await discard();return error(422,'only personal events can be published');}
    const events=input.payload as {seq:number,ms:number,target?:number,kind:string}[];
    const first=events[0], last=events[events.length-1];
    const modern=(header.capture as {measurement:string}).measurement==='damage_fraction_v1';
    if (events.some(e=>modern?['hp_loss','observed_loss'].includes(e.kind):e.kind==='component')){
      await discard();return error(422,'replay format does not match measurement');
    }
    if (last.ms>Number(header.durationMs) || events.some((e,j)=>e.seq!==first.seq+j ||
      (j>0 && e.ms<events[j-1].ms) || (header.type==='target' && e.target!==undefined && e.target!==1)))
      {await discard();return error(422,'invalid part order or target');}
    const compressed=await new Response(new Response(JSON.stringify(events)).body!.pipeThrough(new CompressionStream('gzip'))).arrayBuffer();
    const uploaded=await files.list({prefix:'replays/'+id+'/'});
    if(uploaded.objects.reduce((sum,p)=>sum+(p.key===keys[i]?0:p.size),compressed.byteLength)>maxBytes){
      await discard();return tooLarge();
    }
    const saved=await files.put(keys[i],compressed,{onlyIf:{etagDoesNotMatch:'*'},
      customMetadata:{first:String(first.seq),last:String(last.seq),start:String(first.ms),end:String(last.ms)}});
    return reply(saved?201:200,{index:i});
  }
  if (op!=='complete' || req.method!=='POST') return missing();
  const quota=await dailyQuota(db,owner);
  if (quota.remaining===0) return exhausted(quota);
  // Inspect only object metadata. Replay bodies stay compressed in R2.
  const options={prefix:'replays/'+id+'/',include:['customMetadata']};
  const list=await files.list(options);
  const parts=new Map(list.objects.map(p=>[p.key,p]));
  let seq=1,ms=0,bytes=0;
  for (const [i,key] of keys.entries()) {
    const part=parts.get(key);
    if (!part) return reply(409,{error:'missing chunk',index:i});
    const meta=part.customMetadata;
    if (!meta || Number(meta.first)!==seq || Number(meta.start)<ms){await discard();return error(422,'invalid part sequence');}
    seq=Number(meta.last)+1;
    ms=Number(meta.end);
    bytes+=part.size;
  }
  const zipped=await new Response(new Response(session.manifest).body!.pipeThrough(new CompressionStream('gzip'))).arrayBuffer();
  if(bytes+zipped.byteLength>maxBytes){await discard();return tooLarge();}
  return saveRun(db,files,owner,clientScore(header,summary),await digest(session.manifest),null,id,session.manifest,bytes,keys.length);
}

export function replay(files:R2Bucket,id:string,count:number,header:unknown) {
  let i=-1;
  const encoder=new TextEncoder();
  return new ReadableStream<Uint8Array>({
    async pull(controller) {
      if (i<0) controller.enqueue(encoder.encode(JSON.stringify(header).slice(0,-1)+',"events":['));
      else if (i<count) {
        const part=await files.get(partKey(id,i));
        if (!part) throw new Error('missing replay chunk');
        const bytes=new Uint8Array(await new Response(part.body.pipeThrough(new DecompressionStream('gzip'))).arrayBuffer());
        if (i) controller.enqueue(encoder.encode(','));
        controller.enqueue(bytes.subarray(1,-1));
      } else {
        controller.enqueue(encoder.encode(']}'));
        controller.close();
      }
      i++;
    }
  });
}

const linkPath='/api/runs/limit-links';
async function limitLinks(req:Request,db:D1Database,path:string,owner:string,credential:string) {
  const action=path.slice(linkPath.length);
  const recipient=action==='/preview' || action==='/redeem';
  if (!recipient) {
    const admin=await db.prepare('SELECT 1 FROM trace_link_admins WHERE token_sha256=?').bind(credential).first();
    if (!admin) return error(403,'administrator access required');
    if (action==='' && req.method==='GET') {
      const rows=await db.prepare(`SELECT id,daily_limit AS dailyLimit,expires_unix AS expiresAt,
        CASE WHEN redeemed_by IS NOT NULL THEN 'used' WHEN revoked_unix IS NOT NULL THEN 'revoked'
        WHEN expires_unix<=unixepoch() THEN 'expired' ELSE 'active' END AS status
        FROM trace_limit_links WHERE issuer=? ORDER BY created_unix DESC,rowid DESC LIMIT 50`).bind(owner).all();
      return reply(200,{links:rows.results});
    }
    if (req.method==='DELETE' && uuid(action.slice(1))) {
      const result=await db.prepare(`UPDATE trace_limit_links SET revoked_unix=unixepoch()
        WHERE id=? AND issuer=? AND redeemed_by IS NULL AND revoked_unix IS NULL AND expires_unix>unixepoch()`)
        .bind(action.slice(1),owner).run();
      return result.meta.changes ? reply(200,{revoked:true}) : error(409,'link no longer active');
    }
    if (action!=='') return missing();
  }
  if (req.method!=='POST') return error(405,'method not allowed');
  const input=await readJson(req,1024);
  if (input instanceof Response) return input;
  const body=input.payload as Record<string,unknown>;
  if (!body || typeof body!=='object') return error(400,'invalid request');
  if (!recipient) {
    const {dailyLimit,days}=body;
    if (typeof dailyLimit!=='number' || !Number.isSafeInteger(dailyLimit) || dailyLimit<=3 ||
        typeof days!=='number' || ![1,7,30].includes(days)) return error(422,'invalid limit or expiry');
    const code=Array.from(crypto.getRandomValues(new Uint8Array(32)),b=>b.toString(16).padStart(2,'0')).join('');
    const id=crypto.randomUUID();
    await db.prepare(`INSERT INTO trace_limit_links(id,code_sha256,issuer,daily_limit,expires_unix)
      VALUES (?,?,?,?,unixepoch()+?)`).bind(id,await digest(code),owner,dailyLimit,days*86400).run();
    return reply(201,{id,code});
  }
  if (typeof body.code!=='string' || !/^[0-9a-f]{64}$/.test(body.code)) return missing();
  const hash=await digest(body.code);
  const available='code_sha256=? AND redeemed_by IS NULL AND revoked_unix IS NULL AND expires_unix>unixepoch()';
  if (action==='/preview') {
    const link=await db.prepare(`SELECT daily_limit AS dailyLimit,expires_unix AS expiresAt
      FROM trace_limit_links WHERE ${available}`).bind(hash).first();
    if (!link) return error(410,'link unavailable');
    return reply(200,{...link,quota:await dailyQuota(db,owner)});
  }
  const used=await db.prepare(`UPDATE trace_limit_links SET redeemed_by=?,redeemed_unix=unixepoch()
    WHERE ${available} AND daily_limit>NULLIF(COALESCE(
      (SELECT daily_limit FROM trace_daily_limits WHERE owner_id=?),3),0)`)
    .bind(owner,hash,owner).run();
  if (!used.meta.changes) return error(409,'link unavailable or limit already high enough');
  return reply(200,await dailyQuota(db,owner));
}

export async function handleRuns(req:Request,env:RunBindings,url:URL):Promise<Response> {
  const {RUN_DB:db,RUN_FILES:files,RUN_LIMITER:limit}=env;
  if (!db || !files || !limit) return missing();
  try {
    if (!(await limit.limit({key:req.headers.get('cf-connecting-ip') ?? 'local'})).success)
      return error(429,'rate limited');
    const token=req.headers.get('authorization')?.match(/^Bearer ([a-f0-9]{64})$/)?.[1];
    if (!token) return error(401,'authentication required');
    const credential=await digest(token);
    let owner=await db.prepare('SELECT owner_id FROM trace_tokens WHERE token_sha256=? AND expires_unix>unixepoch()')
      .bind(credential).first<string>('owner_id');
    if (!owner && (url.pathname===chunkPath || url.pathname.startsWith(chunkPath+'/') ||
        url.pathname==='/api/runs/quota' || url.pathname===linkPath+'/preview' || url.pathname===linkPath+'/redeem')) {
      owner=await db.prepare('SELECT owner_id FROM trace_meter_keys WHERE digest=? AND expires>unixepoch()')
        .bind(credential).first<string>('owner_id');
    }
    if (!owner) return error(401,'authentication required');
    if (url.pathname===chunkPath || url.pathname.startsWith(chunkPath+'/')) {
      try { return await chunks(req,db,files,url.pathname,owner); }
      catch (err) { if (err instanceof InvalidRun) return error(422,'invalid run'); throw err; }
    }
    if (url.pathname===linkPath || url.pathname.startsWith(linkPath+'/'))
      return await limitLinks(req,db,url.pathname,owner,credential);
    if (url.pathname==='/api/runs/quota') {
      if (req.method!=='GET') return error(405,'method not allowed');
      return reply(200,await dailyQuota(db,owner));
    }
    if (url.pathname==='/api/runs') {
      if (req.method==='POST') return await upload(req,db,files,owner);
      if (req.method!=='GET') return error(405,'method not allowed');
      const type=url.searchParams.get('type');
      if (type!==null && type!=='instance' && type!=='target') return error(400,'invalid type');
      const filters=['owner_id=?','deleting=0','revision=?'];
      const args:(string|number)[]=[owner,revision];
      if (type) { filters.push('upload_type=?'); args.push(type); }
      for (const [name,column] of [['quest','quest_did'],['target','target_did'],['skulls','skulls'],['level','character_level']]) {
        if (!url.searchParams.has(name)) continue;
        const value=Number(url.searchParams.get(name));
        if (!Number.isSafeInteger(value) || value<1 || value>0xffffffff) return error(400,'invalid filter');
        filters.push(column+'=?');
        args.push(value);
      }
      const cls=url.searchParams.get('class');
      if (cls) {
        filters.push('EXISTS (SELECT 1 FROM trace_classes WHERE run_id=r.id AND (base_class=? OR archetype=?))');
        args.push(cls,cls);
      }
      const difficulty=url.searchParams.get('difficulty');
      if (difficulty) { filters.push('difficulty=?'); args.push(difficulty); }
      const tier=url.searchParams.get('tier');
      if (tier) { filters.push('tier=?'); args.push(tier); }
      const offset=Number(url.searchParams.get('offset'));
      if (!Number.isSafeInteger(offset) || offset<0) return error(400,'invalid offset');
      const rows=await db.prepare(`SELECT r.id,upload_type,started_at,duration_ms,game_build,meter_version,schema_version,world,participation,quest_did,area_did,
        tier,difficulty,skulls,target_did,character_level,capture_complete,observed_loss,self_estimate,
        hits,target_max_hp,1000.0*self_estimate/duration_ms AS personal_dps,
        (client_manifest IS NOT NULL) AS client_reported,(client_manifest IS NULL OR replay_parts>0) AS has_replay,
        other_estimate,unattributed,self_hp_gained,eligibility,revision,
        (SELECT json_group_array(json_object('base',base_class,'archetype',archetype,'levels',levels))
          FROM trace_classes WHERE run_id=r.id) AS classes
        FROM trace_runs r JOIN trace_scores s ON s.run_id=r.id
        WHERE ${filters.join(' AND ')}
        ORDER BY started_at DESC,r.id DESC LIMIT 50 OFFSET ?`).bind(...args,offset).all();
      return reply(200,{runs:rows.results.map(row=>({...row,classes:JSON.parse(String(row.classes))}))});
    }
    const [id,view,...extra]=url.pathname.slice('/api/runs/'.length).split('/');
    if (!uuid(id) || extra.length || (view!==undefined && view!=='summary')) return missing();
    if (view==='summary' && req.method!=='GET') return error(405,'method not allowed');
    const row=await db.prepare('SELECT object_key,deleting,upload_session,client_manifest,replay_parts FROM trace_runs WHERE id=? AND owner_id=?')
      .bind(id,owner).first<{object_key:string,deleting:number,upload_session:string,client_manifest:string|null,replay_parts:number}>();
    if (!row) return missing();
    if (req.method==='DELETE') {
      await deleteRuns(db,files,owner,id);
      return new Response(null,{status:204,headers});
    }
    if (req.method!=='GET') return error(405,'method not allowed');
    if (row.deleting) return missing();
    if (row.client_manifest) {
      const {header,summary}=JSON.parse(row.client_manifest);
      if (view==='summary') return reply(200,{header,summary,hasReplay:row.replay_parts>0});
      if (!row.replay_parts) return error(404,'no replay attached');
      return new Response(replay(files,row.upload_session,row.replay_parts,header),
        {headers:{...headers,'content-type':'application/json','x-content-type-options':'nosniff'}});
    }
    if (view==='summary') return missing();
    const object=await files.get(row.object_key);
    if (!object) return unavailable();
    return new Response(object.body.pipeThrough(new DecompressionStream('gzip')),
      {headers:{...headers,'content-type':'application/json','x-content-type-options':'nosniff'}});
  } catch {
    return unavailable();
  }
}