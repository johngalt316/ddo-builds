'use strict';
// Plays a run saved by the Unbalanced plugin. Files are read in the browser and go nowhere else.
(()=>{
const D=window.DUNGEON,W=window.VIEWER,T=THREE,$=id=>document.getElementById(id),V=(x,y,z)=>new T.Vector3(x,y,z);
const clock=ms=>`${Math.floor(ms/60000)}:${String(Math.floor(ms/1000)%60).padStart(2,'0')}`;
let run=null,now=0,playing=false,view='follow',last=new T.Vector3();
const group=new T.Group();W.scene.add(group);

// Enough of the ZIP format for these archives: stored or deflated entries, no ZIP64.
async function unzip(file){
  const b=new DataView(await file.arrayBuffer()),text=new TextDecoder(),out={};
  let e=b.byteLength-22;while(e>=0&&b.getUint32(e,true)!==0x06054b50)e--;if(e<0)throw Error('This is not a saved run.');
  let p=b.getUint32(e+16,true);
  for(let n=b.getUint16(e+10,true);n--;){
    const method=b.getUint16(p+10,true),size=b.getUint32(p+20,true),name=b.getUint16(p+28,true),at=b.getUint32(p+42,true);
    const key=text.decode(new Uint8Array(b.buffer,p+46,name)),start=at+30+b.getUint16(at+26,true)+b.getUint16(at+28,true),raw=new Blob([new Uint8Array(b.buffer,start,size)]);
    out[key]=()=>new Response(method===8?raw.stream().pipeThrough(new DecompressionStream('deflate-raw')):raw).json();
    p+=46+name+b.getUint16(p+30,true)+b.getUint16(p+32,true);
  }
  return out;
}
async function open(file){
  close();
  try{
    const zip=await unzip(file);if(!zip['info.json'])throw Error('This is not a saved run.');
    if(!zip['path.json'])throw Error('This run was saved before position recording was added, so it has no path.');
    const path=await zip['path.json'](),info=await zip['info.json'](),block=parseInt(D.block,16);
    if(path.schema!=='ddobuilds.path.v1')throw Error('This run uses a newer format than the viewer.');
    const steps=path.steps.filter(s=>s[1]===block).map(s=>({ms:s[0],room:s[2],p:V(s[3],s[4],s[5]),h:s[6]}));
    if(!steps.length)throw Error(`This run is from ${path.quest||info.Place}. Choose that dungeon in the menu, or export it first.`);
    const hits=[];for(let i=0;zip[i+'.json'];i++)for(const e of await zip[i+'.json']())if(e.kind==='component')hits.push([e.ms,e.effective]);
    hits.sort((a,b)=>a[0]-b[0]);let sum=0;for(const h of hits)h[1]=sum+=h[1];
    build({steps,hits,info,length:path.durationMs,outside:path.steps.length-steps.length,deaths:path.deaths.filter(d=>d.block===block)});
  }catch(e){$('runText').textContent=e.message;}
}
function build(r){
  run=r;now=0;
  const arrow=new T.Mesh(new T.ConeGeometry(1,3,12),new T.MeshBasicMaterial({color:0xffffff}));arrow.renderOrder=9;
  run.arrow=new T.Group();run.arrow.add(arrow);arrow.position.z=1.2;group.add(run.arrow);
  // One box per stretch of movement. A jump of more than 15 m is a teleport and gets no line.
  const parts=[];let from=run.steps[0];
  for(const s of run.steps){const d=s.p.distanceTo(from.p);if(d<.4)continue;if(d<15)parts.push([from.p,s.p,s.ms]);from=s;}
  run.ends=parts.map(p=>p[2]);
  run.trail=new T.InstancedMesh(new T.BoxGeometry(.3,.3,1),new T.MeshBasicMaterial({color:0x7cc7f2}),Math.max(1,parts.length));run.trail.count=0;run.trail.frustumCulled=false;run.trail.renderOrder=7;
  // In first person the trail is a slim line on the floor, blue behind the player and amber ahead.
  // The amber pieces are stored last to first, so lowering the count removes the ones already walked.
  run.ahead=new T.InstancedMesh(run.trail.geometry,new T.MeshBasicMaterial({color:0xffb020,transparent:true,opacity:.8}),run.trail.count||Math.max(1,parts.length));run.ahead.count=parts.length;run.ahead.frustumCulled=false;run.ahead.renderOrder=6;
  run.lay=slim=>{
    const o=new T.Object3D();o.up.set(0,0,1);
    parts.forEach(([a,b],i)=>{const z=slim?.06:.4,w=slim?.35:1;o.position.copy(a).add(b).multiplyScalar(.5);o.position.z+=z;o.lookAt(b.x,b.y,b.z+z);o.scale.set(w,slim?.08:1,a.distanceTo(b)+(slim?.03:.1));o.updateMatrix();run.trail.setMatrixAt(i,o.matrix);o.position.z-=.02;o.updateMatrix();run.ahead.setMatrixAt(parts.length-1-i,o.matrix);});
    run.trail.instanceMatrix.needsUpdate=run.ahead.instanceMatrix.needsUpdate=true;
  };
  group.add(run.trail,run.ahead);
  const kills=run.deaths.map(d=>({name:d.name,p:V(d.x,d.y,d.z),detail:`Died at ${clock(d.ms)}.${d.damagedByYou?'':' You had not damaged it.'}`,ms:d.ms}));
  run.kills=W.setDeaths(kills);
  $('killList').replaceChildren(...kills.map(k=>{const li=document.createElement('li'),b=document.createElement('button');b.textContent=`${clock(k.ms)}  ${k.name}`;b.onclick=()=>{playing=false;look('free');seek(k.ms);W.goTo(k.p);W.showMarker(k);};li.append(b);return li;}));
  $('kills').hidden=!kills.length;$('killCount').textContent=kills.length;
  $('seek').max=run.length;$('player').hidden=false;
  $('runText').textContent=run.info.Place+(run.outside?'. Part of this run was in another area and is not shown.':'');
  $('controls').hidden=true;look('follow');
}
function close(){group.clear();W.setDeaths([]);run=null;playing=false;$('player').hidden=$('kills').hidden=true;$('controls').hidden=false;$('runText').textContent='';}
const before=(list,ms,get)=>{let lo=0,hi=list.length;while(lo<hi){const m=lo+hi>>1;get(list[m])<=ms?lo=m+1:hi=m;}return lo;};
function at(ms){
  const i=before(run.steps,ms,s=>s.ms),a=run.steps[Math.max(0,i-1)],b=run.steps[i]||a,k=b===a?0:Math.max(0,Math.min(1,(ms-a.ms)/(b.ms-a.ms)));
  if(a.p.distanceTo(b.p)>15)return {p:a.p.clone(),h:a.h||0};
  const turn=(((b.h||0)-(a.h||0)+540)%360)-180;return {p:a.p.clone().lerp(b.p,k),h:(a.h||0)+turn*k};
}
function seek(ms){
  now=Math.max(0,Math.min(run.length,ms));const s=steady(now),rad=s.h*Math.PI/180; // 0 is north (+Y), 90 is east (+X).
  run.arrow.position.copy(s.p);run.arrow.rotation.z=-rad;run.arrow.visible=view!=='eyes';run.ahead.visible=view==='eyes'&&$('ahead').checked;
  run.trail.count=before(run.ends,now,x=>x);run.ahead.count=run.ends.length-run.trail.count;
  const dead=W.showDeaths(now,view==='eyes'),n=before(run.hits,now,h=>h[0]);
  $('seek').value=now;$('time').textContent=`${clock(now)} / ${clock(run.length)}`;
  $('stats').textContent=`${dead} of ${run.deaths.length} deaths · ${(n?run.hits[n-1][1]:0).toLocaleString()} damage`;
  if(view==='follow'){W.camera.position.add(s.p.clone().sub(last));W.orbit.target.copy(s.p);}
  if(view==='eyes'){W.camera.position.copy(s.p);W.camera.position.z+=1.7;W.face(Math.PI/2-rad,-.08);}
  last.copy(s.p);
  $('play').textContent=playing?'Pause':'Play';
}
// Samples are 0.2 s apart. Average nearby moments for the camera, but never across a teleport.
function steady(ms){
  const c=at(ms),p=V(0,0,0);let x=0,y=0,k=0;
  for(let i=-6;i<=6;i++){const s=at(ms+i*60);if(s.p.distanceTo(c.p)>8)continue;const w=Math.exp(-i*i/14),a=s.h*Math.PI/180;p.addScaledVector(s.p,w);x+=Math.sin(a)*w;y+=Math.cos(a)*w;k+=w;}
  return {p:p.divideScalar(k),h:Math.atan2(x,y)*180/Math.PI};
}
function look(to){
  if(!run)return;view=to;for(const b of $('views').children)b.setAttribute('aria-pressed',b.dataset.view===view);
  const s=steady(now);last.copy(s.p);
  run.lay(view==='eyes');W.mode(view==='eyes');W.lighting(view==='eyes');if(view==='follow')W.goTo(s.p);
  for(const o of [run.trail,run.arrow.children[0]]){o.material.depthTest=view==='eyes';o.material.transparent=true;}
  seek(now);
}
W.hooks.push(dt=>{if(!run||!playing)return;const t=now+dt*1000*$('speed').value;if(t>=run.length)playing=false;seek(t);});
$('open').onclick=()=>$('file').click();$('file').onchange=e=>{if(e.target.files[0])open(e.target.files[0]);e.target.value='';};
$('play').onclick=()=>{if(!playing&&now>=run.length)now=0;playing=!playing;seek(now);};
$('seek').oninput=e=>seek(+e.target.value);$('ahead').onchange=()=>{if(run)seek(now);};
$('views').onclick=e=>{if(e.target.dataset.view)look(e.target.dataset.view);};
for(const id of ['overview','top','enter'])$(id).addEventListener('click',()=>{if(run&&view!=='free'){const p=W.camera.position.clone(),q=W.orbit.target.clone();look('free');W.camera.position.copy(p);W.orbit.target.copy(q);$(id).click();}});
addEventListener('keydown',e=>{if(e.code==='KeyV'&&run&&!/INPUT|SELECT/.test(e.target.tagName))look(view==='eyes'?'follow':'eyes');});
$('closeRun').onclick=()=>{close();W.mode(false);};
addEventListener('dragover',e=>e.preventDefault());addEventListener('drop',e=>{e.preventDefault();if(e.dataTransfer.files[0])open(e.dataTransfer.files[0]);});
W.replay={open,seek,get run(){return run;},get now(){return now;},get playing(){return playing;},get view(){return view;},look};
})();
