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