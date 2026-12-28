import { replay,type RunBindings } from './runs';

// Only a server-generated build URL marks an explicitly published run.
// The original archive, upload session and account identifiers stay private.
const headers={'cache-control':'no-store','x-robots-tag':'noindex, nofollow','x-content-type-options':'nosniff'};
const json=(data:unknown,status=200)=>Response.json(data,{status,headers});
const missing=()=>json({error:'Run unavailable'},404);
const select=`SELECT r.id,r.character_name AS characterName,r.build_url AS buildUrl,r.build_source AS buildSource,json_extract(r.client_manifest,'$.build.capturedAt') AS buildCapturedAt,
  r.upload_type,r.world,r.participation,r.quest_did,r.area_did,r.target_did,r.duration_ms,r.tier,r.skulls,r.difficulty,
  r.started_at,r.character_level,r.game_build,r.meter_version,r.schema_version,r.target_max_hp,r.capture_complete,s.self_estimate,
  1000.0*s.self_estimate/r.duration_ms AS personal_dps,
  (SELECT json_group_array(json_object('base',base_class,'archetype',archetype,'levels',levels))
   FROM trace_classes WHERE run_id=r.id) AS classes
  FROM trace_runs r JOIN trace_scores s ON s.run_id=r.id
  WHERE r.build_url IS NOT NULL AND r.deleting=0 AND s.revision='hp-v1'`;

export async function publicRuns(req:Request,env:RunBindings,url:URL) {
  if(req.method!=='GET')return missing();
  const db=env.RUN_DB;
  if(!db)return json({error:'Archive unavailable'},503);
  const route=url.pathname.slice('/api/leaderboard'.length);
  if(!route){
    const type=url.searchParams.get('type')??'instance';
    const complete=url.searchParams.get('view')==='partial'?0:1;
    const offset=Number(url.searchParams.get('offset')??0);
    if(!['instance','target'].includes(type)||!Number.isSafeInteger(offset)||offset<0)return missing();
    const rows=await db.prepare(select+` AND r.upload_type=? AND r.capture_complete=?
      ORDER BY personal_dps DESC,r.id LIMIT 100 OFFSET ?`).bind(type,complete,offset).all();
    return json(rows.results);
  }
  const match=route.match(/^\/([a-f0-9-]{36})\/(summary|build|replay)$/);
  if(!match)return missing();
  const id=match[1]!;
  if(match[2]==='summary'){
    const run=await db.prepare(select+' AND r.id=?').bind(id).first();
    if(!run)return missing();
    const rows=await db.prepare(`SELECT action_key AS action,ability_did AS did,effective_loss AS amount,drops,matched_casts AS casts
      FROM trace_abilities WHERE run_id=? AND revision='hp-v1' AND actor=1 ORDER BY effective_loss DESC`).bind(id).all();
    return json({...run,abilities:rows.results});
  }
  const visible=' FROM trace_runs WHERE id=? AND build_url IS NOT NULL AND deleting=0';
  if(match[2]==='build'){
    const xml=await db.prepare("SELECT json_extract(client_manifest,'$.build.ddobuild') AS xml"+visible).bind(id).first<string>('xml');
    if(!xml)return missing();
    return new Response(xml,{headers:{...headers,'content-type':'application/octet-stream',
      'content-disposition':'attachment; filename="Unbalanced-'+id+'.DDOBuild"'}});
  }
  const row=await db.prepare("SELECT replay_parts,upload_session,json_extract(client_manifest,'$.header') AS header"+visible)
    .bind(id).first<{replay_parts:number,upload_session:string,header:string}>();
  if(!row?.replay_parts || !env.RUN_FILES)return missing();
  return new Response(replay(env.RUN_FILES,row.upload_session,row.replay_parts,JSON.parse(row.header)),
    {headers:{...headers,'content-type':'application/json'}});
}
