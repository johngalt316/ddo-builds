import { bracket, dictionaries, get, place, type Detail, type Score } from '@/utils/trace';
import type { Run } from '@/utils/mapLibrary';

type Place={ms:number;block:number;room:number;x:number;y:number;z:number};
type Event=Place & {kind:string;heading:number|null;targetDid:number|null};

// Unbalanced records movement in instance runs from 0.19.
export function hasMovement(run:Pick<Score,'upload_type'|'meter_version'>) {
  const [major=0,minor=0]=(run.meter_version??'').split('.').map(Number);
  return run.upload_type==='instance' && (major>0 || minor>=19);
}
// A published run in the form the 3D viewer plays. Damage is left out, so the viewer does not show it.
export async function uploadedRun(id:string,signal?:AbortSignal):Promise<Run> {
  const path='/api/leaderboard/'+encodeURIComponent(id);
  const [run,names,trace]=await Promise.all([
    get<Detail>(path+'/summary',signal),dictionaries(true,signal),get<{events:Event[]}>(path+'/replay',signal),
  ]).catch(()=>{throw new Error('This replay could not be loaded. Check the link or try again.');});
  const steps=trace.events.filter(e=>e.kind==='move').map(e=>[e.ms,e.block,e.room,e.x,e.y,e.z,e.heading??0]);
  if(!steps.length)throw new Error('This run has no recorded movement, so it cannot be shown on a map. Unbalanced 0.19 and later record it.');
  return {
    info:{Id:run.id,At:run.started_at,Type:'Instance',Place:`${run.characterName} · ${place(run,names)} · ${bracket(run)}`,Duration:run.duration_ms,CharacterName:run.characterName},
    path:{schema:'ddobuilds.path.v1',quest:names.quests[String(run.quest_did)]??null,durationMs:run.duration_ms,steps,
      deaths:trace.events.filter(e=>e.kind==='death').map(e=>({ms:e.ms,block:e.block,room:e.room,x:e.x,y:e.y,z:e.z,
        name:names.monsters[String(e.targetDid)]??'Monster',damagedByYou:true}))},
    hits:[],
  };
}
