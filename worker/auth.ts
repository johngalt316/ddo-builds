import { dailyQuota, deleteRuns, digest, type RunBindings } from './runs';

export interface AuthBindings extends RunBindings {
  DISCORD_CLIENT_ID?: string;
  AUTH_ORIGIN?: string;
}

const sessionName='__Host-ddo-session';
const flowName='__Host-ddo-flow';
const sessionTtl=30*86400;
const headers={'cache-control':'private, no-store','referrer-policy':'no-referrer','x-frame-options':'DENY'};
const json=(data:unknown,status=200)=>Response.json(data,{headers,status});
const random=()=>Array.from(crypto.getRandomValues(new Uint8Array(32)),v=>v.toString(16).padStart(2,'0')).join('');
function cookie(name:string,value:string,age:number) {
  return name+'='+value+'; Max-Age='+age+'; Path=/; Secure; HttpOnly; SameSite=Lax';
}
function getCookie(req:Request,name:string) {
  return req.headers.get('cookie')?.split(';').map(v=>v.trim()).find(v=>v.startsWith(name+'='))?.slice(name.length+1);
}
function redirect(location:string,...cookies:string[]) {
  const out=new Headers({...headers,location});
  for(const value of cookies) out.append('Set-Cookie',value);
  return new Response(null,{status:303,headers:out});
}

async function discordIdentity(code:string,verifier:string,clientId:string,callback:string) {
  const exchange=await fetch('https://discord.com/api/oauth2/token',{
    method:'POST',redirect:'manual',
    body:new URLSearchParams({client_id:clientId,code,code_verifier:verifier,grant_type:'authorization_code',redirect_uri:callback})
  });
  if (!exchange.ok) throw new Error('exchange failed');
  const token=await exchange.json<{access_token:string,scope:string,token_type:string}>();
  if (!token.access_token || token.token_type!=='Bearer' || !token.scope.split(' ').includes('identify'))
    throw new Error('missing Discord identity scope');
  const response=await fetch('https://discord.com/api/v10/users/@me',{
    redirect:'manual',headers:{authorization:'Bearer '+token.access_token}
  });
  if (!response.ok) throw new Error('identity failed');
  const user=await response.json<{id:string,username:string}>();
  if(typeof user.id!=='string'||!/^\d{1,20}$/.test(user.id)||typeof user.username!=='string'||!user.username||user.username.length>100)
    throw new Error('invalid profile');
  return user;
}

export async function handleAuth(req:Request,env:AuthBindings,url:URL) {
  const {RUN_DB:db,RUN_LIMITER:limit,DISCORD_CLIENT_ID:clientId,AUTH_ORIGIN:origin}=env;
  if(!db||!clientId||!limit||origin!==url.origin) return json({error:'not configured'},404);
  const path=url.pathname.slice('/api/auth/'.length);
  const callback=origin+'/api/auth/discord/callback';
  const clearFlow=cookie(flowName,'',0);
  const failed=()=>redirect('/account?login=failed',clearFlow);
  try {
    if(!(await limit.limit({key:'auth:'+ (req.headers.get('cf-connecting-ip')??'local')})).success)
      return json({error:'rate limited'},429);
    // Native apps have no browser session. The device secret never enters the browser.
    if(path==='device/start' && req.method==='POST' && !req.headers.has('origin')) {
      if(!(await limit.limit({key:'pair:'+ (req.headers.get('cf-connecting-ip')??'local')})).success)
        return json({error:'rate limited'},429);
      const device=random(), code=random();
      await db.prepare('INSERT INTO trace_pairings VALUES (?,?,unixepoch()+300)')
        .bind(await digest(code),await digest(device)).run();
      return json({device,code},201);
    }
    if(path==='device' && req.method==='GET') {
      const token=req.headers.get('authorization')?.match(/^Bearer ([a-f0-9]{64})$/)?.[1];
      if(!token) return json({error:'invalid device'},401);
      const key=await digest(token);
      const account=await db.prepare(`SELECT username,expires FROM trace_meter_keys k JOIN trace_accounts a ON a.owner_id=k.owner_id
        WHERE k.digest=? AND expires>unixepoch()`).bind(key).first();
      if(account) return json(account);
      const pending=await db.prepare('SELECT 1 FROM trace_pairings WHERE device_hash=? AND expires>unixepoch()').bind(key).first();
      return pending?json({pending:true},202):json({error:'expired or disconnected'},401);
    }
    if((req.method==='POST'||req.method==='DELETE') && req.headers.get('origin')!==origin) return json({error:'invalid origin'},403);
    if(path==='discord' && req.method==='POST') {
      const verifier=random(), state=random();
      const hash=await crypto.subtle.digest('SHA-256',new TextEncoder().encode(verifier));
      const challenge=btoa(String.fromCharCode(...new Uint8Array(hash))).replaceAll('+','-').replaceAll('/','_').replace(/=+$/,'');
      const query=new URLSearchParams({client_id:clientId,redirect_uri:callback,response_type:'code',
        scope:'identify',state,code_challenge:challenge,code_challenge_method:'S256'});
      return redirect('https://discord.com/oauth2/authorize?'+query,cookie(flowName,state+'.'+verifier,600));
    }
    if(path==='discord/callback' && req.method==='GET') {
      const flow=getCookie(req,flowName);
      const code=url.searchParams.get('code');
      if(!flow || !/^[a-f0-9]{64}\.[a-f0-9]{64}$/.test(flow) || flow.slice(0,64)!==url.searchParams.get('state')) return failed();
      if(url.searchParams.get('error')==='access_denied') return redirect('/account?login=canceled',clearFlow);
      if(!code||code.length>2048) return failed();
      const user=await discordIdentity(code,flow.slice(65),clientId,callback);
      const owner=await db.prepare(`INSERT INTO trace_accounts(owner_id,discord_id,username) VALUES (?,?,?)
        ON CONFLICT(discord_id) DO UPDATE SET username=excluded.username RETURNING owner_id`)
        .bind(crypto.randomUUID(),user.id,user.username).first<string>('owner_id');
      if (!owner) return failed();
      const session=random();
      const old=getCookie(req,sessionName);
      await db.batch([
        db.prepare('DELETE FROM trace_sessions WHERE digest=?').bind(await digest(old??'')),
        db.prepare('INSERT INTO trace_sessions VALUES (?,?,unixepoch()+?)').bind(await digest(session),owner,sessionTtl)
      ]);
      return redirect('/account',clearFlow,cookie(sessionName,session,sessionTtl));
    }
    const session=getCookie(req,sessionName);
    const hash=session && /^[a-f0-9]{64}$/.test(session)?await digest(session):null;
    if(path==='logout' && req.method==='POST') {
      if(hash) await db.prepare('DELETE FROM trace_sessions WHERE digest=?').bind(hash).run();
      return redirect('/account',cookie(sessionName,'',0));
    }
    const user=hash && await db.prepare(`SELECT a.owner_id,a.username,k.expires FROM trace_sessions s
      JOIN trace_accounts a ON a.owner_id=s.owner_id LEFT JOIN trace_meter_keys k ON k.owner_id=a.owner_id AND k.expires>unixepoch()
      WHERE s.digest=? AND s.expires>unixepoch()`).bind(hash).first<{owner_id:string,username:string,expires:number|null}>();
    if(path==='session' && req.method==='GET') {
      if(!user) return json({signedIn:false});
      return json({signedIn:true,username:user.username,meterExpires:user.expires,quota:await dailyQuota(db,user.owner_id)});
    }
    if(!user) return json({error:'login required'},401);
    if(/^history\/[0-9a-f-]{36}\/build$/.test(path) && req.method==='GET'){
      const item=await db.prepare("SELECT json_extract(client_manifest,'$.build.ddobuild') AS xml FROM trace_runs WHERE id=? AND owner_id=? AND deleting=0")
        .bind(path.split('/')[1],user.owner_id).first<{xml:string|null}>();
      if(!item?.xml)return json({error:'no build'},404);
      return new Response(item.xml,{headers:{...headers,'content-type':'application/octet-stream',
        'content-disposition':'attachment; filename="Unbalanced-'+path.split('/')[1]+'.DDOBuild"','x-content-type-options':'nosniff'}});
    }
    const removing=path.match(/^history(?:\/([0-9a-f-]{36}))?$/);
    if(removing && req.method==='DELETE') {
      if(!env.RUN_FILES) return json({error:'archive unavailable'},503);
      const deleted=await deleteRuns(db,env.RUN_FILES,user.owner_id,removing[1]);
      return deleted||!removing[1]?json({deleted}):json({error:'not found'},404);
    }
    if(path==='history' && req.method==='GET') {
      const offset=Number(url.searchParams.get('offset')??0);
      if(!Number.isSafeInteger(offset)||offset<0) return json({error:'invalid offset'},400);
      const rows=await db.prepare(`SELECT r.id, upload_type, started_at, duration_ms, quest_did, area_did, world, participation, game_build, meter_version, schema_version,
        target_did, skulls, tier, difficulty, self_estimate, character_name AS characterName, build_url AS buildUrl,
        build_source AS buildSource,json_extract(client_manifest,'$.build.capturedAt') AS buildCapturedAt FROM trace_runs r JOIN trace_scores s ON s.run_id=r.id
        WHERE r.owner_id=? AND r.deleting=0 AND s.revision='hp-v1' ORDER BY started_at DESC,r.id DESC LIMIT 20 OFFSET ?`)
        .bind(user.owner_id,offset).all();
      const total=await db.prepare(`SELECT COUNT(*) AS n FROM trace_runs r JOIN trace_scores s ON s.run_id=r.id
        WHERE r.owner_id=? AND r.deleting=0 AND s.revision='hp-v1'`).bind(user.owner_id).first<number>('n');
      return json({runs:rows.results,total});
    }
    if(path==='device/approve' && req.method==='POST') {
      const code=req.headers.get('x-meter-code');
      if(!code || !/^[a-f0-9]{64}$/.test(code)) return json({error:'invalid code'},400);
      // Select and consume the pending code atomically via the meter key triggers.
      const expires=await db.prepare(`INSERT INTO trace_meter_keys(digest,owner_id,expires)
        SELECT device_hash,?,unixepoch()+? FROM trace_pairings WHERE code_hash=? AND expires>unixepoch()
        ON CONFLICT(owner_id) DO UPDATE SET digest=excluded.digest,expires=excluded.expires RETURNING expires`)
        .bind(user.owner_id,sessionTtl,await digest(code)).first<number>('expires');
      return expires?json({expires}):json({error:'expired or used'},410);
    }
    if(path==='meter' && req.method==='POST') {
      const token=random();
      const expires=await db.prepare(`INSERT INTO trace_meter_keys VALUES (?,?,unixepoch()+?)
        ON CONFLICT(owner_id) DO UPDATE SET digest=excluded.digest,expires=excluded.expires RETURNING expires`)
        .bind(await digest(token),user.owner_id,sessionTtl).first<number>('expires');
      return json({token,expires},201);
    }
    if(path==='meter/revoke' && req.method==='POST') {
      await db.prepare('DELETE FROM trace_meter_keys WHERE owner_id=?').bind(user.owner_id).run();
      return json({revoked:true});
    }
    return json({error:'unknown action'},404);
  } catch {
    return path==='discord/callback'?failed():json({error:'account service unavailable'},503);
  }
}