import {test,expect} from 'vitest';
import {build} from 'esbuild';
import {readFileSync} from 'node:fs';
import {createHash} from 'node:crypto';
import {Miniflare,Response} from 'miniflare';

test('Discord PKCE, identity continuity, scoped meter tokens and logout',async()=>{
  const origin='https://staging.example.test';
  const output=await build({entryPoints:['worker/index.ts'],bundle:true,format:'esm',write:false});
  let verifier='',calls=0;
  const mf=new Miniflare({modules:true,script:output.outputFiles[0].text,compatibilityDate:'2024-12-01',
    bindings:{AUTH_ORIGIN:origin,DISCORD_CLIENT_ID:'123456789'},
    d1Databases:['RUN_DB'],r2Buckets:['RUN_FILES'],ratelimits:{RUN_LIMITER:{simple:{limit:100,period:60}}},
    outboundService:async req=>{
      calls++;
      if(req.url==='https://discord.com/api/oauth2/token') {
        const params=new URLSearchParams(await req.text());
        verifier=params.get('code_verifier')??'';
        if(params.get('code')!=='good' || params.has('client_secret'))return new Response(null,{status:400});
        return Response.json({access_token:'fake',token_type:'Bearer',scope:'identify'});
      }
      if(req.url==='https://discord.com/api/v10/users/@me' && req.headers.get('authorization')==='Bearer fake')
        return Response.json({id:'1234567890',username:'test-user'});
      return new Response(null,{status:403});
    }});
  try {
    const db=await mf.getD1Database('RUN_DB');
    for(const name of ['0001_runs','0002_upload_limits','0003_limit_links','0006_discord','0009_account_limits']) {
      const sql=readFileSync('worker/migrations/'+name+'.sql','utf8').replace(/^--.*$/gm,'');
      for(const s of sql.trim().split(name==='0001_runs'?/;/:/\r?\n\s*\r?\n/))
        if(s.trim())await db.prepare(s.trim()).run();
    }
    for(const sql of readFileSync('worker/migrations/0007_meter_pairing.sql','utf8').trim().split(/\r?\n\r?\n/))
      await db.prepare(sql).run();
    for(const name of ['0004_chunk_uploads','0005_client_summary','0008_run_builds','0010_trace_share'])
      for(const sql of readFileSync('worker/migrations/'+name+'.sql','utf8').trim().split(/\r?\n\r?\n/))await db.prepare(sql).run();
    const call=(path:string,cookie='',method='GET',site=origin)=>mf.dispatchFetch(origin+'/api/auth/'+path,
      {method,headers:{cookie,origin:site},redirect:'manual'});
    const post=(path:string,cookie='')=>call(path,cookie,'POST');
    const json=async(res:Awaited<ReturnType<typeof call>>)=>JSON.parse(await res.text());
    expect((await call('discord','','POST','https://other.test')).status).toBe(403);
    const login=async()=>{
      const start=await post('discord');
      const flow=start.headers.get('set-cookie')!.split(';')[0]!;
      const auth=new URL(start.headers.get('location')!);
      expect(auth.origin).toBe('https://discord.com');
      expect(auth.searchParams.get('scope')).toBe('identify');
      expect(auth.searchParams.get('redirect_uri')).toBe(origin+'/api/auth/discord/callback');
      const before=calls;
      const invalid=await call('discord/callback?state=wrong&code=good',flow);
      expect(invalid.headers.get('location')).toContain('failed');
      expect(calls).toBe(before);
      const res=await call('discord/callback?code=good&state='+auth.searchParams.get('state'),flow);
      expect(res.headers.get('location')).toBe('/account');
      expect(createHash('sha256').update(verifier).digest('base64url')).toBe(auth.searchParams.get('code_challenge'));
      const cookies=res.headers.get('set-cookie')!;
      expect(cookies).toContain('Secure; HttpOnly; SameSite=Lax');
      return cookies.match(/__Host-ddo-session=[a-f0-9]{64}/)![0];
    };
    const first=await login();
    expect(await json(await call('session',first))).toMatchObject({signedIn:true,username:'test-user',quota:{remaining:3}});
    const token=(await json(await post('meter',first))).token;
    const meter=(path:string)=>mf.dispatchFetch(origin+'/api/runs'+path,{headers:{authorization:'Bearer '+token}});
    expect((await meter('/quota')).status).toBe(200);
    expect((await meter('')).status).toBe(401);
    expect((await post('logout',first)).status).toBe(303);
    expect((await post('meter',first)).status).toBe(401);
    const again=await login();
    expect(await db.prepare('SELECT COUNT(*) AS n FROM trace_accounts').first('n')).toBe(1);
    // Uploads: only the signed-in owner can delete, and the replay goes with the run.
    const files=await mf.getR2Bucket('RUN_FILES');
    const owner=await db.prepare('SELECT owner_id FROM trace_accounts').first<string>('owner_id');
    const add=async(who:string,n:number,deleting=0)=>{
      const id=crypto.randomUUID(),session=crypto.randomUUID();
      await db.prepare(`INSERT INTO trace_runs(id,owner_id,client_run_id,object_key,content_sha256,schema_version,meter_version,upload_type,stored_bytes,
        started_at,duration_ms,quest_did,character_level,capture_complete,measurement,attribution,replay_parts,build_url,build_encoded,deleting)
        VALUES (?,?,?,?,'x','v','v','instance',1,?,1000,1,8,1,'m','a',2,?,'gtest',?)`)
        .bind(id,who,id,id,'2026-12-'+String(n).padStart(2,'0')+'T00:00:00Z','/b/'+id,deleting).run();
      await db.prepare("UPDATE trace_runs SET upload_session=?,client_manifest='{\"header\":{}}' WHERE id=?").bind(session,id).run();
      await db.prepare("INSERT INTO trace_scores(run_id,revision,observed_loss,self_estimate,other_estimate,unattributed,self_hp_gained,reason) VALUES (?,'hp-v1',0,0,0,0,0,'t')").bind(id).run();
      for(const part of [0,1])await files.put('replays/'+session+'/'+part,'x');
      return id;
    };
    await db.prepare('UPDATE trace_accounts SET daily_upload_limit=0').run();
    const mine:string[]=[];
    for(let n=1;n<=22;n++)mine.push(await add(owner!,n));
    const other=await add('someone-else',1);
    const stored=async()=>(await files.list({prefix:'replays/'})).objects.length;
    const remove=(id:string,cookie=again,site=origin)=>call('history/'+id,cookie,'DELETE',site);
    expect((await remove(mine[0]!,'')).status).toBe(401);
    expect((await remove(mine[0]!,again,'https://other.test')).status).toBe(403);
    expect((await remove(other)).status).toBe(404);
    expect(await stored()).toBe(46);
    const first20=await json(await call('history',again));
    expect([first20.runs.length,first20.total]).toEqual([20,22]);
    expect((await json(await call('history?offset=20',again))).runs.map((r:{id:string})=>r.id)).toEqual([mine[1],mine[0]]);
    expect((await call('history?offset=-1',again)).status).toBe(400);
    const board=async()=>(await mf.dispatchFetch(origin+'/api/leaderboard')).text();
    expect(await board()).toContain(mine[0]);
    expect((await remove(mine[0]!)).status).toBe(200);
    expect(await board()).not.toContain(mine[0]);
    expect((await mf.dispatchFetch(origin+'/api/leaderboard/'+mine[0]+'/replay')).status).toBe(404);
    expect(await db.prepare('SELECT COUNT(*) AS n FROM trace_scores WHERE run_id=?').bind(mine[0]).first('n')).toBe(0);
    expect(await stored()).toBe(44);
    expect((await remove(mine[0]!)).status).toBe(404);
    // A deletion interrupted after hiding the run is finished by the hourly cleanup.
    await add(owner!,1,1);
    expect(await stored()).toBe(46);
    await (await mf.getWorker()).scheduled({cron:'37 * * * *'});
    expect(await stored()).toBe(44);
    expect(await db.prepare('SELECT COUNT(*) AS n FROM trace_runs').first('n')).toBe(22);
    // Delete all spans several batches and leaves other accounts alone.
    for(let n=1;n<=45;n++)await add(owner!,n%28+1);
    expect((await call('history','','DELETE')).status).toBe(401);
    expect((await call('history',again,'DELETE','https://other.test')).status).toBe(403);
    expect(await json(await call('history',again,'DELETE'))).toEqual({deleted:66});
    expect(await json(await call('history',again))).toEqual({runs:[],total:0});
    expect(await db.prepare('SELECT id FROM trace_runs').first('id')).toBe(other);
    expect(await stored()).toBe(2);
    expect(await json(await call('history',again,'DELETE'))).toEqual({deleted:0});
    const pair=async()=>{
      const {device,code}=await json(await mf.dispatchFetch(origin+'/api/auth/device/start',{method:'POST'}));
      const approve=(cookie:string)=>mf.dispatchFetch(origin+'/api/auth/device/approve',{method:'POST',headers:{origin,cookie,'x-meter-code':code}});
      const status=()=>mf.dispatchFetch(origin+'/api/auth/device',{headers:{authorization:'Bearer '+device}});
      expect((await status()).status).toBe(202);
      expect((await approve('')).status).toBe(401);
      expect((await approve(again)).status).toBe(200);
      expect((await approve(again)).status).toBe(410);
      expect(await json(await status())).toMatchObject({username:'test-user'});
      return status;
    };
    const older=await pair();
    const active=await pair();
    expect((await older()).status).toBe(401);
    expect((await post('meter/revoke',again)).status).toBe(200);
    expect((await active()).status).toBe(401);
    expect((await meter('/quota')).status).toBe(401);
  } finally { await mf.dispose(); }
},30000);