import { test, expect } from 'vitest';
import { readFileSync } from 'node:fs';
import { randomBytes,createHash } from 'node:crypto';
import { build } from 'esbuild';
import { Miniflare } from 'miniflare';
import { decodeBuild } from '../src/utils/compression';
import { parseRun, validatePart } from '../worker/run-contract';

const read=(name:string)=>readFileSync(name,'utf8');
const instance=JSON.parse(read('docs/traces/run.example.json'));
const target=JSON.parse(read('docs/traces/target.example.json'));
// Synthetic records with a live-shaped envelope stay in the local emulator.
const sample={...instance,origin:'live'};
const focused={...target,origin:'live'};

test('dynamic spell keys require the matching numeric definition',()=>{
  const hit={kind:'component',seq:1,ms:100,target:1,targetDid:null,raw:50,effective:45,flags:4,actor:1,cast:null,
    action:'ability_1879164176',abilityDid:1879164176};
  validatePart([hit]);
  validatePart([{...hit,action:'unarmed',abilityDid:1879070391}]);
  expect(()=>validatePart([{...hit,abilityDid:1}])).toThrow();
  expect(()=>validatePart([{...hit,action:'arbitrary'}])).toThrow();
});

test('movement and monster deaths accept only bounded positions and numeric IDs',()=>{
  const move={seq:1,ms:0,kind:'move',block:0x80215802,room:470,x:44.6,y:42.2,z:-234.1,heading:90};
  const death={seq:2,ms:900,kind:'death',target:3,targetDid:1879305023,block:0x80215802,room:470,x:40,y:41.5,z:-234.1};
  validatePart([move,{...move,heading:null},death,{...death,target:null,targetDid:null}]);
  for(const bad of [{...move,heading:360},{...move,block:1},{...move,room:70000},{...move,x:'44'},{...move,z:1e9},{...move,name:'Player'},
    {...death,name:'Kobold'},{...death,target:0},{...death,targetDid:'kobold'},{...death,y:null}])
    expect(()=>validatePart([bad])).toThrow();
});

test('recompute attribution and reject unsupported inputs',()=>{
  expect(parseRun(sample)).toMatchObject({total:400,self:350,unknown:50,gains:80});
  expect(parseRun(focused).self).toBe(350);
  expect(parseRun({...sample,world:'Thrane',participation:'party'})).toMatchObject({world:'Thrane',participation:'party'});
  expect(parseRun(sample).participation).toBe('unknown');
  expect(()=>parseRun({...focused,participation:'solo'})).toThrow();
  expect(()=>parseRun({...sample,world:'invalid/server'})).toThrow();
  const mixed=structuredClone(sample);
  mixed.events[2].target=1;
  mixed.events[2].cast=null;
  const stale=structuredClone(focused);
  stale.events[2].ms=1700;
  for(const bad of [instance,target,mixed,stale,{...sample,type:'diagnostic'}, {...sample,fieldScan:{}},
    {...focused,events:sample.events},{...sample,quest:target.quest},{...sample,character:{...sample.character,name:'test'}},
    {...sample,events:[{...sample.events[0],text:'private'},...sample.events.slice(1)]},
    {...sample,capture:{...sample.capture,complete:true,truncated:true}}])
    expect(()=>parseRun(bad)).toThrow();
});

test('local Worker, D1 and R2 provide a private, deduplicated archive',async()=>{
  const output=await build({entryPoints:['worker/index.ts'],bundle:true,format:'esm',write:false});
  const mf=new Miniflare({modules:true,script:output.outputFiles[0].text,compatibilityDate:'2024-12-01',
    bindings:{AUTH_ORIGIN:'https://example.test',DISCORD_CLIENT_ID:'test'},
    d1Databases:['RUN_DB'],r2Buckets:['RUN_FILES'],ratelimits:{RUN_LIMITER:{simple:{limit:100,period:60}}}});
  try {
    const db=await mf.getD1Database('RUN_DB');
    const files=await mf.getR2Bucket('RUN_FILES');
    const sql=read('worker/migrations/0001_runs.sql').replace(/^--.*$/gm,'').split(';').map(s=>s.trim()).filter(Boolean);
    for (const statement of sql) await db.prepare(statement).run();
    // Keep the trigger body intact, including its internal semicolons.
    for (const statement of read('worker/migrations/0002_upload_limits.sql').trim().split(/\r?\n\r?\n/))
      await db.prepare(statement).run();
    for (const statement of read('worker/migrations/0003_limit_links.sql').trim().split(/\r?\n\r?\n/))
      await db.prepare(statement).run();
    for (const statement of read('worker/migrations/0004_chunk_uploads.sql').trim().split(/\r?\n\r?\n/))
      await db.prepare(statement).run();
    for (const statement of read('worker/migrations/0005_client_summary.sql').trim().split(/\r?\n\r?\n/))
      await db.prepare(statement).run();
    for (const statement of read('worker/migrations/0006_discord.sql').trim().split(/\r?\n\r?\n/))
      await db.prepare(statement).run();
    for (const statement of read('worker/migrations/0008_run_builds.sql').trim().split(/\r?\n\r?\n/))
      await db.prepare(statement).run();
    await db.prepare("INSERT INTO trace_accounts(owner_id,discord_id,username) VALUES ('owner0','001','test')").run();
    for (const statement of read('worker/migrations/0009_account_limits.sql').trim().split(/\r?\n\r?\n/))
      await db.prepare(statement).run();
    for (const statement of read('worker/migrations/0010_trace_share.sql').trim().split(/\r?\n\r?\n/))
      await db.prepare(statement).run();
    const keys=[0,1,2].map(()=>randomBytes(32).toString('hex'));
    for (const [i,key] of keys.entries()) {
      await db.prepare('INSERT INTO trace_tokens VALUES (?,?,?)')
        .bind(createHash('sha256').update(key).digest('hex'),'owner'+i,Math.floor(Date.now()/1000)+(i===2?-60:600)).run();
    }
    async function call(method:string,path='',payload?:unknown,user=0) {
      const response=await mf.dispatchFetch('https://example.test/api/runs'+path,{method,headers:{
        'cf-connecting-ip':'192.0.2.'+(user+1),authorization:'Bearer '+keys[user],'content-type':'application/json'},
        body:payload===undefined?undefined:JSON.stringify(payload)});
      return {status:response.status,retry:response.headers.get('retry-after'),body:response.status===204?null:JSON.parse(await response.text())};
    }
    expect((await call('GET','',undefined,2)).status).toBe(401);
    expect((await call('POST','',instance)).status).toBe(422);
    expect((await call('POST','',{...sample,debug:{}})).status).toBe(422);
    expect((await call('POST','',{...focused,events:sample.events})).status).toBe(422);
    expect((await call('GET','?type=all')).status).toBe(400);
    expect((await call('GET','/quota')).body).toMatchObject({dailyLimit:3,used:0,remaining:3});
    const first=await call('POST','',sample);
    expect(first.status).toBe(201);
    const id=first.body.id;
    expect((await call('POST','',sample)).body.id).toBe(id);
    expect((await call('POST','',{...sample,durationMs:11000})).status).toBe(409);
    expect((await call('GET','/quota')).body.remaining).toBe(2);
    await db.prepare("UPDATE trace_daily_usage SET uploads=3 WHERE owner_id='owner0'").run();
    const blocked=await call('POST','',focused);
    expect(blocked.status).toBe(429);
    expect(blocked.body).toMatchObject({dailyLimit:3,used:3,remaining:0});
    expect(blocked.body.resetsAt).toMatch(/T00:00:00Z$/);
    expect(Number(blocked.retry)).toBeGreaterThan(0);
    await db.prepare("UPDATE trace_accounts SET daily_upload_limit=0 WHERE owner_id='owner0'").run();
    expect((await call('GET','/quota')).body).toMatchObject({dailyLimit:null,used:3,remaining:null});
    expect((await call('POST','',focused)).status).toBe(201);
    expect((await files.list()).objects).toHaveLength(2);
    const list=(await call('GET','?type=instance')).body.runs;
    expect(list).toHaveLength(1);
    expect((await call('GET','?class=dragon_lord&quest=1879305547')).body.runs).toHaveLength(1);
    expect((await call('GET','?class=fighter&level=8')).body.runs).toHaveLength(2);
    expect((await call('GET','?difficulty=reaper&skulls=1')).body.runs).toHaveLength(0);
    expect(list[0]).toMatchObject({observed_loss:400,self_estimate:350,unattributed:50,eligibility:'unranked',classes:sample.character.classes});
    expect((await call('GET','/'+id)).body).toEqual(sample);
    expect((await call('GET','',undefined,1)).body.runs).toEqual([]);
    for (const method of ['GET','DELETE'])expect((await call(method,'/'+id,undefined,1)).status).toBe(404);
    expect((await db.prepare('SELECT matched_casts FROM trace_abilities WHERE run_id=?').bind(id).first('matched_casts'))).toBe(1);
    expect((await call('DELETE','/'+id)).status).toBe(204);
    expect((await call('GET','/'+id)).status).toBe(404);
    expect((await files.list()).objects).toHaveLength(1);
    expect(await db.prepare('SELECT * FROM trace_abilities WHERE run_id=?').bind(id).first()).toBeNull();
    await db.prepare("UPDATE trace_accounts SET daily_upload_limit=3 WHERE owner_id='owner0'").run();
    expect((await call('POST','',sample)).status).toBe(429);
    expect((await call('GET','/quota')).body).toMatchObject({dailyLimit:3,used:4,remaining:0});
    await db.prepare("INSERT INTO trace_daily_usage VALUES ('owner1',date('now'),2)").run();
    const race=await Promise.all([sample,focused].map(run=>call('POST','',run,1)));
    expect(race.map(r=>r.status).sort()).toEqual([201,429]);
    expect((await files.list()).objects).toHaveLength(2);
    await db.prepare("UPDATE trace_daily_usage SET day_utc=date('now','-1 day') WHERE owner_id='owner0'").run();
    expect((await call('GET','/quota')).body.remaining).toBe(3);
    expect((await call('POST','',sample)).status).toBe(201);
    await db.prepare("UPDATE trace_daily_usage SET uploads=1 WHERE owner_id='owner1'").run();
    const route='/limit-links';
    const offer={dailyLimit:5,days:7};
    expect((await call('POST',route,offer,1)).status).toBe(403);
    await db.prepare("INSERT INTO trace_link_admins SELECT token_sha256 FROM trace_tokens WHERE owner_id='owner0'").run();
    const invitation=(await call('POST',route,offer)).body;
    const redeem={code:invitation.code};
    expect((await call('GET',route)).body.links[0].code).toBeUndefined();
    expect((await call('POST',route+'/preview',redeem,1)).body.dailyLimit).toBe(5);
    const attempts=await Promise.all([0,1].map(user=>call('POST',route+'/redeem',redeem,user)));
    expect(attempts.map(a=>a.status).sort()).toEqual([200,409]);
    expect(attempts.find(a=>a.status===200)?.body.remaining).toBe(4);
    expect((await call('POST',route+'/preview',redeem)).status).toBe(410);
    const revoked=(await call('POST',route,offer)).body;
    expect((await call('DELETE',route+'/'+revoked.id)).status).toBe(200);
    expect((await call('POST',route+'/redeem',{code:revoked.code},1)).status).toBe(409);
    await db.prepare('DELETE FROM trace_daily_usage').run();
    await db.prepare('DELETE FROM trace_runs').run();
    const sha=(payload:unknown)=>createHash('sha256').update(JSON.stringify(payload)).digest('hex');
    const {events,...header}=focused;
    header.gameBuild='8200.0054.7019.4009';
    const parts=[events.slice(0,2),events.slice(2)];
    const summary={revision:'hp-v1',total:375,self:375,other:0,unknown:0,gains:0,hits:1,targetMaxHp:5000,
      abilities:[{actor:1,action:'melee_hate',did:1879289238,amount:375,drops:1,casts:1}]};
    const build={characterName:'Testhero',source:'first_damage',capturedAt:new Date().toISOString(),
      ddobuild:'<DDOBuilderCharacterData><Character version="1"><Life><Name>Dragon Lord</Name><Build><Level>8</Level><Class1>Dragon Lord</Class1></Build></Life></Character></DDOBuilderCharacterData>'};
    const manifest={header,summary,sha256:parts.map(sha),build,publication:'public'};
    expect((await call('POST','/uploads',{...manifest,build:{...build,ddobuild:'invalid'}})).status).toBe(422);
    expect((await call('POST','/uploads',{...manifest,summary:{...summary,self:111}})).status).toBe(422);
    expect((await call('POST','/uploads',{...manifest,sha256:[]})).status).toBe(422);
    for(const xml of [build.ddobuild.replace('</Life>',''),build.ddobuild.replace('<Level>8','<Level>9'),build.ddobuild.replace('<Build>','<Build><broken>')])
      expect((await call('POST','/uploads',{...manifest,build:{...build,ddobuild:xml}})).status).toBe(422);
    const begin=await call('POST','/uploads',manifest);
    expect(begin.status).toBe(201);
    const path='/uploads/'+begin.body.uploadId;
    expect((await call('POST','/uploads',manifest)).body.uploadId).toBe(begin.body.uploadId);
    expect((await call('GET',path,undefined,1)).status).toBe(404);
    expect((await call('GET',path)).body.missing).toEqual([0,1]);
    expect((await call('PUT',path+'/1',parts[1])).status).toBe(201);
    expect((await call('PUT',path+'/1',parts[1])).status).toBe(200);
    expect((await call('GET',path)).body.missing).toEqual([0]);
    expect((await call('POST',path+'/complete')).status).toBe(409);
    expect((await call('GET','/quota')).body.used).toBe(0);
    expect((await call('PUT',path+'/0',parts[0])).status).toBe(201);
    const done=await call('POST',path+'/complete');
    expect(done.status).toBe(201);
    expect((await call('POST',path+'/complete')).body.id).toBe(done.body.id);
    expect((await call('GET','/'+done.body.id)).body).toEqual({...header,events});
    expect((await call('POST','/uploads',manifest)).body.id).toBe(done.body.id);
    expect((await call('POST','/uploads',{...manifest,build:{...build,characterName:'Changed'}})).status).toBe(409);
    expect(JSON.stringify((await call('GET')).body)).not.toContain('Testhero');
    for(const i of [0,1]){
      const session=randomBytes(32).toString('hex');
      if(i===1)await db.prepare('INSERT INTO trace_accounts(owner_id,discord_id,username) VALUES(?,?,?)').bind('owner'+i,String(i),'user'+i).run();
      await db.prepare('INSERT INTO trace_sessions VALUES(?,?,unixepoch()+300)').bind(createHash('sha256').update(session).digest('hex'),'owner'+i).run();
      const history=(suffix:string)=>mf.dispatchFetch('https://example.test/api/auth/history'+suffix,{headers:{cookie:'__Host-ddo-session='+session}});
      const list=await history('');
      expect(list.status).toBe(200);
      expect((await list.text()).includes('Testhero')).toBe(i===0);
      expect(done.body.buildUrl).toBe('/b/r'+done.body.id.replaceAll('-',''));
      const share=await mf.dispatchFetch('https://example.test/api/share/'+done.body.buildUrl.slice(3));
      expect(share.status).toBe(200);
      expect(await decodeBuild(await share.text())).toMatchObject({name:'Dragon Lord',classes:[{classId:'dragon_lord',levels:8}]});
      if(i===0){
        const pub=(suffix:string)=>mf.dispatchFetch('https://example.test/api/leaderboard/'+done.body.id+'/'+suffix);
        expect(await (await pub('summary')).json()).toMatchObject({personal_dps:37.5,game_build:header.gameBuild,meter_version:header.meterVersion,schema_version:header.schema,buildUrl:done.body.buildUrl,characterName:'Testhero',abilities:summary.abilities.map(({actor,...a})=>a)});
        expect(await (await pub('replay')).json()).toEqual({...header,events});
        expect(await (await pub('build')).text()).toBe(build.ddobuild);
        const board=await (await mf.dispatchFetch('https://example.test/api/leaderboard?type=target')).text();
        expect(board).toContain('Testhero');
        expect(board).not.toMatch(/owner_id|upload_session|client_manifest|DDOBuilderCharacterData/);
      }
      const download=await history('/'+done.body.id+'/build');
      expect(download.status).toBe(i===0?200:404);
      if(i===0)expect(await download.text()).toBe(build.ddobuild);
    }
    expect((await call('GET')).body.runs[0]).toMatchObject({game_build:header.gameBuild,personal_dps:37.5,self_estimate:375,has_replay:1,hits:1,target_max_hp:5000});
    expect((await call('GET','/'+done.body.id+'/summary',undefined,1)).status).toBe(404);
    expect((await call('GET','/'+done.body.id+'/summary')).body).toEqual({header,summary,hasReplay:true});
    expect((await call('GET','/quota')).body.used).toBe(1);
    expect((await files.list({prefix:'replays/'})).objects).toHaveLength(2);
    await call('DELETE','/'+done.body.id);
    expect((await files.list({prefix:'replays/'})).objects).toHaveLength(0);
    expect((await mf.dispatchFetch('https://example.test/api/leaderboard/'+done.body.id+'/build')).status).toBe(404);
    expect((await mf.dispatchFetch('https://example.test/api/share/'+done.body.buildUrl.slice(3))).status).toBe(404);
    const fixture=JSON.parse(read('tests/trace-fixture.json'));
    await db.prepare('DELETE FROM trace_daily_usage').run();
    const invalid=[{...fixture.events[0],kind:'not_an_event'}];
    const broken=await call('POST','/uploads',{...fixture.manifest,sha256:[sha(invalid)]});
    const brokenPath='/uploads/'+broken.body.uploadId;
    expect((await call('PUT',brokenPath+'/0',invalid)).status).toBe(422);
    expect((await call('GET',brokenPath)).status).toBe(404);
    const trial=await call('POST','/uploads',fixture.manifest);
    expect(trial.status).toBe(201);
    const testPath='/uploads/'+trial.body.uploadId;
    expect((await call('PUT',testPath+'/0',fixture.events)).status).toBe(201);
    const published=await call('POST',testPath+'/complete');
    expect(published.status).toBe(201);
    const url='https://example.test/api/leaderboard/'+published.body.id;
    expect(await (await mf.dispatchFetch(url+'/build')).text()).toBe(fixture.manifest.build.ddobuild);
    expect(await (await mf.dispatchFetch(url+'/replay')).json()).toMatchObject({events:fixture.events});
    expect(await (await mf.dispatchFetch(url+'/summary')).json()).toMatchObject({self_estimate:79,characterName:'Testhero'});
    await call('DELETE','/'+published.body.id);
    await db.prepare('DELETE FROM trace_daily_usage').run();
    const partial=structuredClone(fixture);
    partial.manifest.header.capture.complete=false;
    partial.manifest.header.runId=crypto.randomUUID();
    const startPartial=await call('POST','/uploads',partial.manifest);
    const partialPath='/uploads/'+startPartial.body.uploadId;
    expect((await call('PUT',partialPath+'/0',partial.events)).status).toBe(201);
    const savedPartial=await call('POST',partialPath+'/complete');
    expect(savedPartial.status).toBe(201);
    const partialUrl='https://example.test/api/leaderboard?type='+partial.manifest.header.type;
    expect(await (await mf.dispatchFetch(partialUrl)).text()).not.toContain(savedPartial.body.id);
    expect(await (await mf.dispatchFetch(partialUrl+'&view=partial')).text()).toContain(savedPartial.body.id);
    await call('DELETE','/'+savedPartial.body.id);
    const badParts=[parts[0],[{...events[2],seq:4}]];
    const bad=await call('POST','/uploads',{header,summary,sha256:badParts.map(sha)},1);
    const badPath='/uploads/'+bad.body.uploadId;
    for (const [i,p] of badParts.entries()) expect((await call('PUT',badPath+'/'+i,p,1)).status).toBe(201);
    expect((await call('POST',badPath+'/complete',undefined,1)).status).toBe(422);
    expect((await call('GET',badPath,undefined,1)).status).toBe(404);
    expect((await files.list({prefix:'replays/'})).objects).toHaveLength(0);
    expect((await call('GET','/quota',undefined,1)).body.used).toBe(0);

    const sizeTest=await call('POST','/uploads',{header,summary,sha256:parts.map(sha)},1);
    const sizePath='/uploads/'+sizeTest.body.uploadId;
    expect((await call('PUT',sizePath+'/0',parts[0],1)).status).toBe(201);
    const staged=await files.list({prefix:'replays/'+sizeTest.body.uploadId+'/'});
    await files.put(staged.objects[0]!.key,new Uint8Array(4*1024*1024));
    expect((await call('PUT',sizePath+'/1',parts[1],1)).status).toBe(413);
    expect((await call('GET',sizePath,undefined,1)).status).toBe(404);
    expect((await call('GET','/quota',undefined,1)).body.used).toBe(0);

    // Generate one part at a time, with >40 MiB of actual compact event JSON.
    const part=(n:number)=>Array.from({length:18000},(_,i)=>({
      seq:n*18000+i+1,ms:1000,kind:'hp_loss',target:1,before:123456,after:123455,cast:null,match:'unmatched'
    }));
    const hashes=Array.from({length:24},(_,i)=>sha(part(i)));
    const large=await call('POST','/uploads',{header,summary:{...summary,total:432000,unknown:432000,hits:432000,self:0,abilities:[]},sha256:hashes},1);
    expect(large.status).toBe(201);
    const upload='/uploads/'+large.body.uploadId;
    let bytes=0;
    for (const i of hashes.keys()) {
      const data=part(i);
      bytes+=JSON.stringify(data).length;
      expect((await call('PUT',upload+'/'+i,data,1)).status).toBe(201);
    }
    expect(bytes).toBeGreaterThan(40*1024*1024);
    const result=await call('POST',upload+'/complete',undefined,1);
    expect(result.status).toBe(201);
    const row=await db.prepare('SELECT observed_loss,stored_bytes FROM trace_runs JOIN trace_scores ON id=run_id WHERE id=?')
      .bind(result.body.id).first();
    expect(row?.observed_loss).toBe(432000);
    expect((await call('GET','/quota',undefined,1)).body.used).toBe(1);
    console.log('Large trace test',bytes,'bytes in 24 parts, stored',row?.stored_bytes);
  } finally {await mf.dispose();}
},90000);