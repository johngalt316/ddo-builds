'use strict';
(()=>{
const D=window.DUNGEON,$=id=>document.getElementById(id),T=THREE,V=(a=[0,0,0])=>new T.Vector3(...a);
// The game mixes upper and lower case between a quest and its arrival point.
D.entrance=D.objects.find(o=>o.n?.toLowerCase()===D.entrance.toLowerCase())?.n??D.entrance;
const canvas=$('view'),renderer=new T.WebGLRenderer({canvas,antialias:true});
renderer.outputEncoding=T.sRGBEncoding;renderer.setPixelRatio(Math.min(devicePixelRatio,2));
const s3tc=renderer.extensions.get('WEBGL_compressed_texture_s3tc');
const scene=new T.Scene();scene.background=new T.Color(0x0a0f14);
const camera=new T.PerspectiveCamera(60,1,.2,6000);camera.up.set(0,0,1); // DDO is Z-up.
const sky=new T.HemisphereLight(0xffffff,0x9aa4ad,.95);scene.add(sky);
const sun=new T.DirectionalLight(0xffffff,.35);sun.position.set(.4,-.7,1);scene.add(sun);
const lamp=new T.PointLight(0xfff0d8,.45,45,1.3);scene.add(lamp);
const cut=new T.Plane(V([0,0,-1]),0),floor=new T.Plane(V([0,0,1]),0);renderer.clippingPlanes=[cut,floor];
const bytes=s=>Uint8Array.from(atob(s),c=>c.charCodeAt(0)),floats=s=>new Float32Array(bytes(s).buffer);

// Simplified maps keep shapes and routes as packed numbers after the map's text. tools/dungeon-viewer/simplify.mjs writes them.
let at=0;
const planes=(n,size)=>{const o=new Uint32Array(n),d=D.data;for(let k=0;k<size;k++,at+=n)for(let i=0;i<n;i++)o[i]|=d[at+i]<<8*k;return o;};
const sign=v=>v&1?-(v>>>1)-1:v>>>1;
const columns=(o,width,size)=>{for(let k=0;k<width;k++){const d=planes(o.length/width,size);for(let i=0,v=0;i<d.length;i++)o[i*width+k]=v+=sign(d[i]);}return o;};
// Work out which way each surface faces. Corners sharper than about 45 degrees stay sharp.
function facing(P,I){
  const n=I.length,first=new Int32Array(P.length/3).fill(-1),next=[],pos=[],nor=[],face=[],idx=new Uint32Array(n);
  for(let i=0;i<n;i+=3){
    const a=I[i]*3,b=I[i+1]*3,c=I[i+2]*3,ux=P[b]-P[a],uy=P[b+1]-P[a+1],uz=P[b+2]-P[a+2],vx=P[c]-P[a],vy=P[c+1]-P[a+1],vz=P[c+2]-P[a+2];
    const x=uy*vz-uz*vy,y=uz*vx-ux*vz,z=ux*vy-uy*vx,l=Math.hypot(x,y,z)||1;
    for(let k=0;k<3;k++){
      const v=I[i+k];let j=first[v];while(j>=0&&(face[j*3]*x+face[j*3+1]*y+face[j*3+2]*z)/l<.7)j=next[j];
      if(j<0){j=next.length;next.push(first[v]);first[v]=j;pos.push(P[v*3],P[v*3+1],P[v*3+2]);nor.push(0,0,0);face.push(x/l,y/l,z/l);}
      nor[j*3]+=x;nor[j*3+1]+=y;nor[j*3+2]+=z;idx[i+k]=j;
    }
  }
  for(let i=0;i<nor.length;i+=3){const l=Math.hypot(nor[i],nor[i+1],nor[i+2])||1;nor[i]/=l;nor[i+1]/=l;nor[i+2]/=l;}
  const g=new T.BufferGeometry();g.setAttribute('position',new T.BufferAttribute(new Float32Array(pos),3));g.setAttribute('normal',new T.BufferAttribute(new Float32Array(nor),3));g.setIndex(new T.BufferAttribute(idx,1));return g;
}

// Materials. The shader ids are the game's own: cut-out, moving water, and light rays.
const textures={};
for(const [id,t] of Object.entries(D.textures)){
  const l=t.levels[0];let x;
  if(t.format==='RGBA')x=new T.DataTexture(bytes(l.data),l.w,l.h),x.generateMipmaps=true;
  else{
    const format=s3tc&&{DXT1:T.RGBA_S3TC_DXT1_Format,DXT3:T.RGBA_S3TC_DXT3_Format,DXT5:T.RGBA_S3TC_DXT5_Format}[t.format];if(!format)continue;
    x=new T.CompressedTexture(t.levels.map(l=>({width:l.w,height:l.h,data:bytes(l.data)})),l.w,l.h,format);
  }
  // Chains stop at 4x4. WebGL 2 allocates only the supplied levels; WebGL 1 needs a full chain.
  const mips=renderer.capabilities.isWebGL2&&(t.levels.length>1||t.format==='RGBA');
  x.magFilter=T.LinearFilter;x.minFilter=mips?T.LinearMipmapLinearFilter:T.LinearFilter;if(!mips&&x.mipmaps.length)x.mipmaps=[x.mipmaps[0]];
  x.wrapS=x.wrapT=T.RepeatWrapping;x.encoding=T.sRGBEncoding;x.anisotropy=8;x.needsUpdate=true;textures[id]=x;
}
const materials={},glow={blue:0x8fd0ff,orange:0xffb469,purple:0xcfa6ff,red:0xff8a78,green:0x8df0a4,yellow:0xffe27a};
function material(id,name,vertex){
  const shine=/everbright|plaque_door/.test(name)?(/blue|orange|purple|red|green|yellow/.exec(name)||['orange'])[0]:'',water=/water_volume/.test(name);
  const key=[id,shine,water,vertex].join();if(materials[key])return materials[key];
  const m=D.materials[id]||{};
  // Simplified maps have one plain colour per surface and no textures.
  if(m.tint!==undefined){
    const look={color:new T.Color(m.tint).convertSRGBToLinear(),side:m.twoSided?T.DoubleSide:T.FrontSide,transparent:m.opacity<1,opacity:m.opacity,depthWrite:m.opacity===1};
    return materials[key]=m.bright?new T.MeshBasicMaterial(look):new T.MeshLambertMaterial({...look,vertexColors:!!vertex});
  }
  const map=textures[m.texture]||null,side=m.twoSided?T.DoubleSide:T.FrontSide;
  if(water)return materials[key]=new T.MeshLambertMaterial({color:0x2f7fa6,transparent:true,opacity:.5,side:T.DoubleSide,depthWrite:false});
  if(shine)return materials[key]=new T.MeshBasicMaterial({map,color:glow[shine]});
  if(/2B000305|2B000332|2B00031C/.test(m.shader))return materials[key]=new T.MeshLambertMaterial({map,color:map?0xffffff:0x9cc8dc,transparent:true,opacity:map?.75:.3,side:T.DoubleSide,depthWrite:false});
  if(m.shader==='2B000322'&&map)return materials[key]=new T.MeshLambertMaterial({map,transparent:true,alphaTest:.03,side:T.DoubleSide,depthWrite:false}); // Cobwebs and rugs.
  if(/2B0002E6|2B000357/.test(m.shader))return materials[key]=new T.MeshBasicMaterial({map,color:map?0xffffff:0xbfd4dc,transparent:true,opacity:map?.35:.08,side:T.DoubleSide,depthWrite:false,blending:T.AdditiveBlending});
  return materials[key]=new T.MeshLambertMaterial({map,color:map?0xffffff:m.shader==='ground'?new T.Color(...m.color).convertSRGBToLinear():0x8795a1,side,alphaTest:m.shader==='2B0002D7'?.35:0,vertexColors:!!vertex});
}
const geometry={};
const parts=model=>geometry[model]??=(D.models[model]||[]).map(p=>{
  const g=new T.BufferGeometry(),set=(n,a,s)=>g.setAttribute(n,new T.BufferAttribute(a,s));
  set('position',p.step?Float32Array.from(new Int16Array(bytes(p.position).buffer),v=>v*p.step):floats(p.position),3);if(p.uv)set('uv',floats(p.uv),2);
  g.setIndex(new T.BufferAttribute(new Uint16Array(bytes(p.index).buffer),1));
  if(p.normal)set('normal',p.step?Float32Array.from(new Int8Array(bytes(p.normal).buffer),v=>v/127):floats(p.normal),3);else g.computeVertexNormals();
  return {g,material:p.material};
});
if(D.shapes){
  geometry.all=D.shapes.map(({material,points,corners})=>{
    const I=planes(corners,3);let newest=0;for(let i=0;i<corners;i++){I[i]=newest-I[i];if(I[i]===newest)newest++;}
    return {material,g:facing(columns(new Int32Array(points*3),3,3).reduce((o,v,i)=>(o[i]=v/100,o),new Float32Array(points*3)),I)};
  });
  D.rooms=[{id:0,m:'all',p:[0,0,0],q:[0,0,0,1]}];
}

// The dungeon's own lights, worked out once per surface point so that hundreds of them cost nothing to draw.
const cell=20,lightGrid=new Map(),lights=D.lights.map(l=>{const c=new T.Color(l.c[0]/255,l.c[1]/255,l.c[2]/255).convertSRGBToLinear();return {p:l.p,r:l.r,c:[c.r,c.g,c.b],i:Math.min(Math.max(l.i,.3),3)};});
for(const l of lights){const lo=l.p.map(v=>Math.floor((v-l.r)/cell)),hi=l.p.map(v=>Math.floor((v+l.r)/cell));
  for(let x=lo[0];x<=hi[0];x++)for(let y=lo[1];y<=hi[1];y++)for(let z=lo[2];z<=hi[2];z++){const k=x+','+y+','+z;if(!lightGrid.has(k))lightGrid.set(k,[]);lightGrid.get(k).push(l);}}
function shade(x,y,z,nx,ny,nz,out,o){
  let r=.2,g=.21,b=.24;
  for(const l of lightGrid.get(Math.floor(x/cell)+','+Math.floor(y/cell)+','+Math.floor(z/cell))||[]){
    const dx=l.p[0]-x,dy=l.p[1]-y,dz=l.p[2]-z,d=Math.hypot(dx,dy,dz);if(d>l.r)continue;
    const face=nx===null?.7:.35+.65*Math.max(0,(dx*nx+dy*ny+dz*nz)/(d||1)),k=(1-d/l.r)**1.5*face*l.i*1.7;
    r+=l.c[0]*k;g+=l.c[1]*k;b+=l.c[2]*k;
  }
  // Plain colours need more light, and a different shade for each direction, to tell floors from walls.
  if(D.simple&&nx!==null){const side=.62+.38*Math.max(0,nz)+.16*nx+.09*ny;r=(r+.38)*side;g=(g+.38)*side;b=(b+.38)*side;}
  const m=Math.max(1,r/1.5,g/1.5,b/1.5);out[o]=r/m;out[o+1]=g/m;out[o+2]=b/m;
}
const lit=[],layers={rooms:new T.Group(),objects:new T.Group(),markers:new T.Group()},picks=[];
Object.values(layers).forEach(g=>scene.add(g));
// Rooms are merged per material so each surface can carry its own light.
{
  const byMaterial=new Map();
  // An open space with nothing in it holds a single placeholder triangle.
  const empty=ps=>!D.simple&&ps.reduce((n,p)=>n+p.g.index.count,0)<=3;
  for(const room of D.rooms)for(const p of empty(parts(room.m))?[]:parts(room.m)){if(!byMaterial.has(p.material))byMaterial.set(p.material,[]);byMaterial.get(p.material).push({room,g:p.g});}
  for(const [id,list] of byMaterial){
    const nv=list.reduce((n,x)=>n+x.g.attributes.position.count,0),ni=list.reduce((n,x)=>n+x.g.index.count,0);
    const pos=new Float32Array(nv*3),nor=new Float32Array(nv*3),uv=new Float32Array(nv*2),col=new Float32Array(nv*3),idx=new Uint32Array(ni),ranges=[];let v=0,i=0;
    for(const {room,g} of list){
      const q=new T.Quaternion(...room.q),o=V(room.p),P=g.attributes.position,N=g.attributes.normal,U=g.attributes.uv,a=new T.Vector3(),n=new T.Vector3();
      for(let k=0;k<P.count;k++){
        a.fromBufferAttribute(P,k).applyQuaternion(q).add(o);n.fromBufferAttribute(N,k).applyQuaternion(q);const w=(v+k)*3;
        pos[w]=a.x;pos[w+1]=a.y;pos[w+2]=a.z;nor[w]=n.x;nor[w+1]=n.y;nor[w+2]=n.z;if(U){uv[(v+k)*2]=U.getX(k);uv[(v+k)*2+1]=U.getY(k);}
        shade(a.x,a.y,a.z,n.x,n.y,n.z,col,w);
      }
      for(let k=0;k<g.index.count;k++)idx[i+k]=g.index.getX(k)+v;
      v+=P.count;i+=g.index.count;ranges.push([i/3,room]);
    }
    const g=new T.BufferGeometry();g.setAttribute('position',new T.BufferAttribute(pos,3));g.setAttribute('normal',new T.BufferAttribute(nor,3));g.setAttribute('uv',new T.BufferAttribute(uv,2));
    const c=new T.BufferAttribute(new Float32Array(nv*3).fill(1),3);g.setAttribute('color',c);g.setIndex(new T.BufferAttribute(idx,1));
    const mesh=new T.Mesh(g,material(id,'',true));mesh.userData.room=f=>ranges.find(r=>f<r[0])?.[1];layers.rooms.add(mesh);picks.push(mesh);lit.push([c,col]);
  }
}
// Helper models the game never draws, plus effects that need its particle system.
const helper=/invisible|cullobject|depth_mask|shared_logic|shared_null|frill_killer|sc_occlude|scale_ref|deptmask|depth_plane|lightray|^fx_|^ls_generic/;
const solid=D.objects.filter(o=>o.t==='Physics'&&o.m&&!helper.test(o.n||''));
const kinds={structure:'Walls, bridges and stairs',rock:'Rock, ice and rubble',pipes:'Pipes',water:'Water',light:'Lamps',props:'Furnishings'};
const kind=o=>{const n=o.n||'';return /water/.test(n)?'water':/pipe/.test(n)?'pipes':/everbright|torch|lantern|brazier/.test(n)?'light':/_ice|_icc|snow|_ca_|rubble|dirt|moss|debris/.test(n)?'rock':/arch|pillar|beam|platform|bridge|stair|door|wall_[0-9m]|_m_|ladder/.test(n)?'structure':'props';};
const kindGroup={};
for(const k of Object.keys(kinds)){
  const parent=kindGroup[k]=new T.Group(),groups=new Map();layers.objects.add(parent);
  for(const o of solid.filter(o=>kind(o)===k)){const key=o.m+'|'+(o.n||'');if(!groups.has(key))groups.set(key,[]);groups.get(key).push(o);}
  for(const list of groups.values())for(const p of parts(list[0].m)){
    const mesh=new T.InstancedMesh(p.g,material(p.material,list[0].n||''),list.length),col=new Float32Array(list.length*3);
    p.g.boundingBox||p.g.computeBoundingBox();const mid=p.g.boundingBox.getCenter(new T.Vector3());
    list.forEach((o,i)=>{const m=new T.Matrix4().compose(V(o.p),new T.Quaternion(...o.q),V(o.s)),c=mid.clone().applyMatrix4(m);mesh.setMatrixAt(i,m);shade(c.x,c.y,c.z,null,0,0,col,i*3);});
    if(!mesh.material.isMeshBasicMaterial){mesh.instanceColor=new T.InstancedBufferAttribute(new Float32Array(col.length).fill(1),3);lit.push([mesh.instanceColor,col]);}
    mesh.frustumCulled=false;mesh.userData.items=list;parent.add(mesh);picks.push(mesh);
  }
}
let gameLight=null;
function lighting(on){
  if(on===gameLight)return;gameLight=on;$('lighting').checked=on;
  for(const [a,col] of lit){on?a.array.set(col):a.array.fill(1);a.needsUpdate=true;}
  sky.intensity=on?1.05:.95;sun.intensity=on?0:.35;lamp.intensity=on?.18:.45;
}
const bounds=new T.Box3();if(!D.simple)D.rooms.forEach(r=>bounds.expandByPoint(V(r.p)));if(D.area||D.simple)for(const m of layers.rooms.children)bounds.expandByObject(m);bounds.expandByScalar(25);

// Markers. Creature positions come from the patrol points their script links to.
const pretty=s=>{if(s!==D.entrance&&s.startsWith(D.entrance+'_'))s=s.slice(D.entrance.length+1);s=s.replace(/\(.*?\)/g,'').replace(/\.(wc|entity)\b/,'').replace(/^(mn|st|int|it|ls|sc)_/,'').replace(/^(sqst|shd|swr|fd|ca|icc|shared|stat)_/,'').replace(/the_pit_|npe_|dragon_dungeon_|_npe\b|crystal_shroud_/g,'').replace(/_/g,' ').replace(/juibless/g,'juiblex').trim();return (s[0]||'').toUpperCase()+s.slice(1);};
const color={entrance:'#6ee7a0',place:'#ffd166',door:'#ff9a5c',ladder:'#7cc7f2',patrol:'#ff7b72',waypoint:'#d3a6ff',death:'#ff4d5e'};
const title={entrance:'Entrance',place:'Puzzles and landmarks',door:'Hidden doors',ladder:'Ladders',patrol:'Creature patrols',waypoint:'Scripted scene points',death:'Monster deaths'};
const places={thepit_floorpuzzle:['Floor puzzle','A named arrival point in the game data. It is most likely the backup generator puzzle: that objective ends "As the final rune lights…".'],
  thepit_leverpuzzle:['Lever puzzle','A named arrival point in the game data. It is most likely the power breaker room, which has nine breaker levers.'],
  'thepit-wheel':['Wheel puzzle','A named arrival point in the game data, beside the six coloured wheel plaques.']};
const byId=new Map(D.objects.map(o=>[o.id,o])),next=new Map(),markers=[];
for(const l of D.links){const a=byId.get(l.a),b=byId.get(l.b);if(a?.t==='PatrolPoint'&&b?.t==='PatrolPoint'&&a!==b){if(!next.has(a.id))next.set(a.id,[]);next.get(a.id).push(b.id);}}
const mark=(type,name,p,detail,path)=>markers.push({type,name,p:V(p),detail,path});
const seen=new Set(),totals={};
for(const o of D.objects){
  const n=o.n||'',plaque=/puzzlewheel_plaque_door_._(\w+)\./.exec(n);
  if(n===D.entrance)mark('entrance','Entrance',o.p,'Where you arrive in the quest.');
  else if(o.t==='TeleportDestination')mark('place',...(places[n]?[places[n][0],o.p,places[n][1]]:[pretty(n),o.p,'A named arrival point in the game data.']));
  else if(plaque)mark('place',`${plaque[1][0].toUpperCase()+plaque[1].slice(1)} wheel plaque`,o.p,'Part of the wheel puzzle.');
  else if(/controller_panel/.test(n))mark('place','Broken control panel',o.p,'Scenery: the model is the blasted version.');
  else if(/orbholder/.test(n))mark('place','Orb holder',o.p,n);
  else if(/kobold_totempole/.test(n))mark('place','Kobold totem',o.p,n);
  else if(/doorway_(secret|15m_hidden)/.test(n))mark('door',/secret/.test(n)?'Secret doorway':'Hidden doorway',o.p,n);
  else if(/clim_ladder/.test(n))mark('ladder',`Ladder, ${+/_(\d+)m/.exec(n)[1]} m`,o.p,n);
  else if(o.t==='PatrolPoint'&&!/^PatrolPoint/i.test(n))mark('waypoint',n,o.p,'Used by a scripted scene.');
}
for(const l of D.links)for(const [creature,point] of [[l.a,l.b],[l.b,l.a]]){
  const at=byId.get(point),name=D.names[creature];if(at?.t!=='PatrolPoint'||!name?.startsWith('mn_')||seen.has(creature))continue;
  seen.add(creature);const route=[],visited=new Set(),queue=[point];
  while(queue.length){const id=queue.shift();if(visited.has(id))continue;visited.add(id);for(const n of next.get(id)||[]){route.push([byId.get(id).p,byId.get(n).p]);queue.push(n);}}
  mark('patrol',pretty(name),at.p,`Linked to ${visited.size} patrol point${visited.size===1?'':'s'}. The exact spawn point is not stored in the client.\nGame name: ${name}`,route);
}
for(const m of markers)totals[m.name]=(totals[m.name]||0)+1;
{const n={};for(const m of markers)m.label=totals[m.name]>1?`${m.name} (${n[m.name]=(n[m.name]||0)+1})`:m.name;}
const markerGroup={};
for(const type of Object.keys(title)){
  const list=markers.filter(m=>m.type===type),group=markerGroup[type]=new T.Group();layers.markers.add(group);
  if(list.length){
    const mesh=new T.InstancedMesh(new T.OctahedronGeometry(.9),new T.MeshBasicMaterial({color:color[type],depthTest:false,transparent:true,opacity:.9}),list.length);
    list.forEach((m,i)=>mesh.setMatrixAt(i,new T.Matrix4().makeTranslation(m.p.x,m.p.y,m.p.z+1.5)));
    mesh.renderOrder=5;mesh.frustumCulled=false;mesh.userData.markers=list;group.add(mesh);picks.push(mesh);
  }
  const pts=list.flatMap(m=>m.path||[]).flat().map(p=>V(p).add(V([0,0,.6])));
  if(pts.length){const l=new T.LineSegments(new T.BufferGeometry().setFromPoints(pts),new T.LineBasicMaterial({color:color[type],depthTest:false,transparent:true}));l.renderOrder=4;l.frustumCulled=false;group.add(l);}
}

// Routes. Kinds: 0 drop, 1 ladder, 2 an opening whose ladder or door the client does not place.
function packedRoutes(n,extras){
  const N=columns(new Int16Array(n*3),3,3),L=new Int32Array(n*4);
  for(let k=0;k<4;k++){const d=planes(n,4);for(let i=0;i<n;i++)L[i*4+k]=d[i]?i+sign(d[i]):-1;}
  return {N,L,X:columns(new Int32Array(extras*3),3,4)};
}
const nav=(()=>{
  const {N,L,X}=D.shapes?packedRoutes(D.nav.places,D.nav.extras):{N:new Int16Array(bytes(D.nav.nodes).buffer),L:new Int32Array(bytes(D.nav.links).buffer),X:new Int32Array(bytes(D.nav.extra).buffer)},o=D.nav.origin,s=D.nav.Step,n=N.length/3,extra=new Map(),walkable=new Uint8Array(n);
  const at=i=>new T.Vector3(N[i*3]*s+o[0],N[i*3+1]*s+o[1],N[i*3+2]/20+o[2]);
  for(let i=0;i<L.length;i++)if(L[i]>=0)walkable[i>>2]=1;
  for(let i=0;i<X.length;i+=3){if(!extra.has(X[i]))extra.set(X[i],[]);extra.get(X[i]).push([X[i+1],X[i+2]]);}
  const dist=(a,b)=>Math.hypot((N[a*3]-N[b*3])*s,(N[a*3+1]-N[b*3+1])*s,(N[a*3+2]-N[b*3+2])/20);
  function near(p){let best=-1,score=Infinity;for(let i=0;i<n;i++){if(!walkable[i])continue;const d=Math.hypot(N[i*3]*s+o[0]-p.x,N[i*3+1]*s+o[1]-p.y)+2*Math.abs(N[i*3+2]/20+o[2]-p.z);if(d<score){score=d;best=i;}}return {i:best,off:score};}
  function route(a,b){
    const cost=new Float32Array(n).fill(Infinity),from=new Int32Array(n).fill(-1),how=new Int8Array(n).fill(-1),heap=[];
    const push=(f,i)=>{let k=heap.length;heap.push([f,i]);while(k){const p=k-1>>1;if(heap[p][0]<=heap[k][0])break;[heap[p],heap[k]]=[heap[k],heap[p]];k=p;}};
    const pop=()=>{const t=heap[0],e=heap.pop();if(heap.length){heap[0]=e;let k=0;for(;;){let c=2*k+1;if(c>=heap.length)break;if(c+1<heap.length&&heap[c+1][0]<heap[c][0])c++;if(heap[k][0]<=heap[c][0])break;[heap[k],heap[c]]=[heap[c],heap[k]];k=c;}}return t;};
    cost[a]=0;push(dist(a,b),a);const done=new Uint8Array(n);
    while(heap.length){
      const i=pop()[1];if(done[i])continue;done[i]=1;if(i===b)break;
      const go=(j,c,k)=>{if(done[j])return;const g=cost[i]+c;if(g<cost[j]){cost[j]=g;from[j]=i;how[j]=k;push(g+dist(j,b),j);}};
      for(let k=0;k<4;k++){const j=L[i*4+k];if(j>=0)go(j,dist(i,j),-1);}
      // Prefer walking: drops hurt, and unplaced openings are less certain.
      for(const [j,k] of extra.get(i)||[])go(j,dist(i,j)*(k===2?5:1)+(k===0?12:k===2?15:3),k);
    }
    if(a!==b&&from[b]<0)return null;
    const path=[];for(let i=b;i>=0;i=from[i])path.unshift({p:at(i),how:how[i]});return path;
  }
  return {near,route,count:n};
})();
// From outside, routes and markers show through walls. From inside, walls hide them.
function inside(){for(const g of [routeGroup,layers.markers])g.traverse(o=>{if(o.material)o.material.depthTest=flying;});}
let flying=false,route=null,routeGroup=new T.Group(),walking=0;scene.add(routeGroup);
const spots=new Map();
function option(select,key,name){if(![...select.options].some(o=>o.value===key))select.add(new Option(name,key));}
markers.forEach((m,i)=>spots.set('m'+i,m));
for(const id of ['from','to'])for(const type of Object.keys(title)){
  const list=markers.map((m,i)=>[m,i]).filter(([m])=>m.type===type);if(!list.length)continue;
  const g=document.createElement('optgroup');g.label=title[type];list.forEach(([m,i])=>g.append(new Option(m.label,'m'+i)));$(id).append(g);
}
const startSpot='m'+markers.findIndex(m=>m.type==='entrance'),firstPlace=markers.findIndex(m=>m.type==='place');
$('from').value=startSpot;$('to').value='m'+(firstPlace>=0?firstPlace:markers.findIndex(m=>m.type!=='entrance'));
function clearRoute(){routeGroup.clear();route=null;walking=0;$('walk').textContent='Walk it';$('walk').disabled=$('clear').disabled=true;$('routeText').textContent='';}
function ribbon(points,c){
  const curve=new T.CurvePath();for(let i=1;i<points.length;i++)if(points[i].distanceTo(points[i-1])>.01)curve.add(new T.LineCurve3(points[i-1],points[i]));
  if(!curve.curves.length)return;
  const m=new T.Mesh(new T.TubeGeometry(curve,Math.min(4000,points.length*2),.28,5),new T.MeshBasicMaterial({color:c,depthTest:false,transparent:true,opacity:.9}));m.renderOrder=6;m.frustumCulled=false;routeGroup.add(m);inside();
}
function showRoute(){
  clearRoute();const A=spots.get($('from').value),B=spots.get($('to').value);if(!A||!B){$('routeText').textContent='Choose where to go.';return;}
  const a=nav.near(A.p),b=nav.near(B.p),raw=nav.route(a.i,b.i);
  if(!raw||a.off>15||b.off>15){$('routeText').textContent='No route found between these places.';return;}
  // Round the grid corners on walked stretches only.
  const lift=V([0,0,.5]),pts=raw.map((n,i)=>{const p=n.p.clone();if(i>1&&i<raw.length-2&&[i-1,i,i+1,i+2].every(k=>raw[k].how<0)){p.set(0,0,0);for(let k=i-2;k<=i+2;k++)p.addScaledVector(raw[k].p,.2);}return p.add(lift);});
  let length=0,drops=0,ladders=0,gaps=0,seg=[pts[0]],last=false;
  for(let i=1;i<pts.length;i++){
    const h=raw[i].how,special=h>=0;length+=pts[i].distanceTo(pts[i-1]);if(h===0)drops++;if(h===1)ladders++;if(h===2&&raw[i-1].how!==2)gaps++;
    if(special!==last){ribbon(seg,last?0xffb347:0x6ee7a0);seg=[pts[i-1]];last=special;}seg.push(pts[i]);
  }
  ribbon(seg,last?0xffb347:0x6ee7a0);
  const list=[drops&&`${drops} drop${drops>1?'s':''}`,ladders&&`${ladders} ladder${ladders>1?'s':''}`,gaps&&`${gaps} opening${gaps>1?'s':''} where the map can't tell if it's a ladder, door or jump`].filter(Boolean);
  route={pts,length};$('walk').disabled=$('clear').disabled=false;
  $('routeText').textContent=`${Math.round(length)} m.${list.length?' Orange parts: '+list.join(', ')+'.':''} Locked doors are not known.`;
  mode(false);const box=new T.Box3().setFromPoints(pts),c=box.getCenter(new T.Vector3()),d=Math.max(40,box.getSize(new T.Vector3()).length()*.95);orbit.target.copy(c);camera.position.copy(c).add(V([d*.55,-d*.35,d*.75]));orbit.update();
}
function startWalk(){
  if(walking){walking=0;$('walk').textContent='Walk it';return;}
  mode(true);lighting(true);walking=.001;$('walk').textContent='Stop';
}
function pointAt(d){let i=1;const p=route.pts;while(i<p.length-1){const l=p[i].distanceTo(p[i-1]);if(d<=l)break;d-=l;i++;}const l=p[i].distanceTo(p[i-1])||1;return p[i-1].clone().lerp(p[i],Math.min(1,d/l));}
$('find').onclick=showRoute;$('clear').onclick=clearRoute;$('walk').onclick=startWalk;

// Panel
document.title=D.title+' – Dungeon viewer';$('title').textContent=D.title;const Q=D.quest;
// Very large areas come without routes.
if(!nav.count)$('routes').hidden=$('routeFrom').parentElement.hidden=true;
$('summary').textContent=`${Q.Normal?`Level ${Q.Normal} normal, ${Q.Hard} hard, ${Q.Elite} elite. `:''}${Q.Epic?`${Q.Epic<30?'Epic':'Legendary'} ${Q.Epic} normal, ${Q.EpicHard} hard, ${Q.EpicElite} elite. `:''}${D.simple?'Simplified map.':`${D.rooms.length} rooms, ${solid.length.toLocaleString()} objects.`}`;
if(D.simple)$('unplaced').closest('details').hidden=true;
const guess={'Power up the backup generators':'Floor puzzle','Reset the power breakers':'Lever puzzle'};
for(const o of Q.Objectives){
  const li=document.createElement('li'),spot=D.title==='The Pit'&&markers.findIndex(m=>m.name===guess[o.Text]);
  if(spot>=0&&spot!==false){const b=document.createElement('button');b.textContent=o.Text;b.title='Show the likely route';b.onclick=()=>{$('from').value=startSpot;$('to').value='m'+spot;showRoute();};li.append(b);}else li.textContent=o.Text;
  const small=document.createElement('small');small.textContent=[o.Optional?'Optional.':'',spot>=0&&spot!==false?`Likely at the ${guess[o.Text].toLowerCase()}.`:'',(o.Story||'').replace(/<[^>]*>/g,'').replace(/\\q/g,'"')].filter(Boolean).join(' ');if(small.textContent)li.append(small);$('objectives').append(li);
}
function toggle(label,count,set,on=true,dot,id){
  const row=document.createElement('label'),box=document.createElement('input'),n=document.createElement('span');box.type='checkbox';box.checked=on;if(id)box.id=id;box.onchange=()=>set(box.checked);n.textContent=count===null?'':count.toLocaleString();
  row.append(box);if(dot){const i=document.createElement('i');i.style.background=dot;row.append(i);}row.append(label,n);$('layers').append(row);if(!id)set(on);
}
toggle("Dungeon's own lighting",null,on=>lighting(on),false,null,'lighting');
toggle(D.simple?'Dungeon':'Rooms and tunnels',D.simple?null:D.rooms.length,on=>layers.rooms.visible=on);
for(const k of Object.keys(kinds)){const n=solid.filter(o=>kind(o)===k).length;if(n)toggle(kinds[k],n,on=>kindGroup[k].visible=on);}
for(const t of Object.keys(title)){const n=markers.filter(m=>m.type===t).length;if(n)toggle(title[t],n,on=>markerGroup[t].visible=on,t!=='waypoint',color[t]);}
const counts={};for(const [id,n] of Object.entries(D.names))if(!seen.has(id)&&!/Generator|^Invisible|VolumeTrigger|^PatrolPoint/.test(n)){const p=pretty(n)+(/\((.*breaker.*)\)/.exec(n)?`: ${/\((.*)\)/.exec(n)[1]}`:'');counts[p]=(counts[p]||0)+1;}
for(const [n,c] of Object.entries(counts).sort((a,b)=>a[0].localeCompare(b[0]))){const li=document.createElement('li');li.textContent=c>1?`${n} × ${c}`:n;$('unplaced').append(li);}
const lowest=Math.floor(bounds.min.z),highest=Math.ceil(bounds.max.z)+30;
for(const [id,value] of [['cut',highest],['floor',lowest]]){$(id).min=lowest;$(id).max=highest;$(id).value=value;}
const setCut=()=>{cut.constant=+$('cut').value;floor.constant=-$('floor').value;$('cutText').textContent=+$('cut').value===highest?'(off)':$('cut').value;$('floorText').textContent=+$('floor').value===lowest?'(off)':$('floor').value;};
$('cut').oninput=$('floor').oninput=setCut;setCut();

// Camera
const orbit=new T.OrbitControls(camera,canvas);orbit.enableDamping=true;orbit.screenSpacePanning=false;orbit.maxDistance=3000;
let yaw=0,pitch=0;const keys=new Set();
const look=()=>camera.lookAt(camera.position.clone().add(new T.Vector3(Math.cos(yaw)*Math.cos(pitch),Math.sin(yaw)*Math.cos(pitch),Math.sin(pitch))));
function mode(fly){
  if(fly&&!flying){const d=camera.getWorldDirection(new T.Vector3());yaw=Math.atan2(d.y,d.x);pitch=Math.asin(T.MathUtils.clamp(d.z,-1,1));}
  if(!fly){if(flying)orbit.target.copy(camera.position).add(camera.getWorldDirection(new T.Vector3()).multiplyScalar(20));if(walking){walking=0;$('walk').textContent='Walk it';}}
  flying=fly;inside();orbit.enabled=!fly;$('orbit').setAttribute('aria-pressed',!fly);$('fly').setAttribute('aria-pressed',fly);
  $('hint').textContent=fly?'Drag to look. W A S D to move, E and Q for up and down, Shift to go faster.':'Drag to rotate, right-drag to move, scroll to zoom. Click anything to identify it.';
}
const centre=bounds.getCenter(new T.Vector3()),size=bounds.getSize(new T.Vector3()),long=size.y>size.x;
function frame(dir){mode(false);lighting(false);const across=Math.max(size.x,size.y),deep=Math.min(size.x,size.y),d=Math.max(across/camera.aspect,deep,size.z)*(across/deep>2?1.15:1.05);orbit.target.copy(centre);camera.position.copy(centre).add(dir.normalize().multiplyScalar(d));orbit.update();}
// Lay the dungeon's longer side across the screen.
const overview=()=>frame(long?V([1,0,.95]):V([0,-1,.95])),topDown=()=>frame(long?V([.001,0,1]):V([0,-.001,1]));
function goTo(p){mode(false);orbit.target.copy(p);camera.position.copy(p).add(V([18,-10,22]));orbit.update();}
function enter(){const e=D.objects.find(o=>o.n===D.entrance),f=V([0,1,0]).applyQuaternion(new T.Quaternion(...e.q));mode(false);mode(true);lighting(true);camera.position.set(e.p[0],e.p[1],e.p[2]+2);yaw=Math.atan2(f.y,f.x);pitch=0;look();canvas.focus();}
$('overview').onclick=overview;$('top').onclick=topDown;$('orbit').onclick=()=>mode(false);$('fly').onclick=()=>{mode(true);canvas.focus();};$('enter').onclick=enter;$('enter').hidden=!D.objects.some(o=>o.n===D.entrance);
addEventListener('keydown',e=>{if(!/INPUT|SELECT/.test(e.target.tagName))keys.add(e.code);});
addEventListener('keyup',e=>keys.delete(e.code));addEventListener('blur',()=>keys.clear());

let shown=null;
function show(name,p,detail,key){shown={name,p:p.clone(),key};$('info').hidden=false;$('infoText').textContent=`${name}\nPosition ${p.x.toFixed(1)}, ${p.y.toFixed(1)}, ${p.z.toFixed(1)}\n${detail||''}`.trim();}
for(const [button,select] of [['routeFrom','from'],['routeTo','to']])$(button).onclick=()=>{
  let key=shown.key;if(!key){key='c'+spots.size;spots.set(key,{p:shown.p});option($('from'),key,`${shown.name} (clicked)`);option($('to'),key,`${shown.name} (clicked)`);}
  $(select).value=key;if($('from').value!==$('to').value)showRoute();};
let down=null;const ray=new T.Raycaster();
canvas.addEventListener('pointerdown',e=>{down={x:e.clientX,y:e.clientY,lx:e.clientX,ly:e.clientY};if(flying)canvas.setPointerCapture(e.pointerId);});
canvas.addEventListener('pointermove',e=>{if(!flying||!down||walking)return;yaw-=(e.clientX-down.lx)*.004;pitch=T.MathUtils.clamp(pitch-(e.clientY-down.ly)*.004,-1.5,1.5);down.lx=e.clientX;down.ly=e.clientY;look();});
canvas.addEventListener('pointerup',e=>{
  const click=down&&Math.hypot(e.clientX-down.x,e.clientY-down.y)<4;down=null;if(!click||e.button)return;
  const r=canvas.getBoundingClientRect();ray.setFromCamera({x:(e.clientX-r.left)/r.width*2-1,y:1-(e.clientY-r.top)/r.height*2},camera);
  const visible=o=>{for(;o;o=o.parent)if(!o.visible)return false;return true;};
  const hits=ray.intersectObjects(picks.filter(visible),false).filter(h=>h.point.z<=cut.constant&&h.point.z>=-floor.constant),h=hits.find(x=>x.object.userData.markers)||hits[0];
  if(!h){$('info').hidden=true;return;}
  const u=h.object.userData,m=u.markers?.[h.instanceId],o=u.items?.[h.instanceId];
  if(m)show(m.label,m.p,m.detail,m.key||'m'+markers.indexOf(m));else if(o)show(pretty(o.n||'Unnamed object'),h.point,o.n?'Game name: '+o.n:'');else show(D.simple?'Dungeon':`Room ${u.room(h.faceIndex)?.id??''}`,h.point,'');
});
function results(){
  const q=$('search').value.trim().toLowerCase(),list=markers.filter(m=>q?(m.label+' '+title[m.type]).toLowerCase().includes(q):m.type==='entrance'||m.type==='place'||/dragon/i.test(m.name));
  $('results').replaceChildren(...list.slice(0,40).map(m=>{const li=document.createElement('li'),b=document.createElement('button');b.textContent=m.label;b.onclick=()=>{goTo(m.p);show(m.label,m.p,m.detail,m.key||'m'+markers.indexOf(m));};li.append(b);return li;}));
  if(!list.length){const li=document.createElement('li');li.textContent='Nothing placed on the map matches.';$('results').append(li);}
}
$('search').oninput=results;results();

// Labels for the nearest visible markers.
const tags=Array.from({length:16},()=>{const d=document.createElement('div');d.hidden=true;$('labels').append(d);return d;}),always={entrance:1,place:1};
function label(){
  const w=canvas.clientWidth,h=canvas.clientHeight,near=[];
  for(const m of markers){if(!markerGroup[m.type].visible||m.hidden||m.p.z>cut.constant||m.p.z<-floor.constant)continue;const d=m.p.distanceTo(camera.position);if(d>(flying?60:always[m.type]&&!/plaque/.test(m.name)?1e4:90))continue;const s=m.p.clone().add(V([0,0,3])).project(camera);if(s.z<1&&Math.abs(s.x)<1&&Math.abs(s.y)<1)near.push({m,d,x:(s.x+1)/2*w,y:(1-s.y)/2*h});}
  near.sort((a,b)=>a.d-b.d);const used=[];
  for(const n of near){if(used.length===tags.length)break;if(!used.some(u=>Math.abs(u.x-n.x)<130&&Math.abs(u.y-n.y)<20))used.push(n);}
  tags.forEach((t,i)=>{const n=used[i];t.hidden=!n;if(n){t.textContent=n.m.name;t.style.setProperty('--c',color[n.m.type]);t.style.transform=`translate(${n.x|0}px,${n.y|0}px) translate(-50%,-100%)`;}});
}
function resize(){const w=canvas.clientWidth,h=canvas.clientHeight;renderer.setSize(w,h,false);camera.aspect=w/h;camera.updateProjectionMatrix();}
addEventListener('resize',resize);resize();
const clock=new T.Clock();
function tick(){
  const dt=Math.min(clock.getDelta(),.1);
  if(walking){
    walking+=dt*9;const p=pointAt(walking),q=pointAt(Math.min(route.length,walking+6)),d=q.clone().sub(p);
    camera.position.copy(p).add(V([0,0,1.5]));
    if(d.length()>.5){const y=Math.atan2(d.y,d.x),turn=Math.atan2(Math.sin(y-yaw),Math.cos(y-yaw));yaw+=turn*Math.min(1,dt*3);pitch+=(T.MathUtils.clamp(Math.asin(d.z/d.length()),-.7,.7)*.6-pitch)*Math.min(1,dt*3);}
    look();if(walking>=route.length){walking=0;$('walk').textContent='Walk it';}
  }else if(flying){
    const speed=(keys.has('ShiftLeft')||keys.has('ShiftRight')?45:14)*dt,f=camera.getWorldDirection(new T.Vector3()),r=new T.Vector3().crossVectors(f,camera.up).normalize();
    const go=(a,b,v)=>camera.position.addScaledVector(v,((keys.has(a)?1:0)-(keys.has(b)?1:0))*speed);
    go('KeyW','KeyS',f);go('KeyD','KeyA',r);go('KeyE','KeyQ',camera.up);
  }else orbit.update();
  for(const f of hooks)f(dt);
  lamp.position.copy(camera.position);renderer.render(scene,camera);label();
  $('status').textContent=`${camera.position.x.toFixed(0)}, ${camera.position.y.toFixed(0)}, ${camera.position.z.toFixed(0)}`;
  requestAnimationFrame(tick);
}
const hooks=[];
// Monster deaths from a loaded run. Later deaths stay faint until playback reaches them.
let deaths=[],deathMesh=null;
const cross=(()=>{const a=new T.BoxGeometry(2.4,.5,.5).rotateY(Math.PI/4),b=new T.BoxGeometry(2.4,.5,.5).rotateY(-Math.PI/4),g=new T.BufferGeometry(),n=a.attributes.position.count;
  g.setAttribute('position',new T.BufferAttribute(new Float32Array([...a.attributes.position.array,...b.attributes.position.array]),3));g.setIndex([...a.index.array,...[...b.index.array].map(i=>i+n)]);return g;})();
markerGroup.death=new T.Group();layers.markers.add(markerGroup.death);
let deathRow=null;
function setDeaths(list){
  if(deathMesh){picks.splice(picks.indexOf(deathMesh),1);markerGroup.death.clear();deathMesh.dispose();deathMesh=null;}
  for(const m of deaths){spots.delete(m.key);markers.splice(markers.indexOf(m),1);}
  deaths=list.map((m,i)=>Object.assign(m,{type:'death',label:m.name,key:'d'+i}));for(const m of deaths){markers.push(m);spots.set(m.key,m);option($('from'),m.key,m.name+' (death)');option($('to'),m.key,m.name+' (death)');}
  if(!list.length)for(const id of ['from','to'])[...$(id).options].filter(o=>/^d\d/.test(o.value)).forEach(o=>o.remove());
  deathRow?.remove();deathRow=null;if(!deaths.length)return;
  deathMesh=new T.InstancedMesh(cross,new T.MeshBasicMaterial({depthTest:!flying?false:true,transparent:true}),deaths.length);deathMesh.frustumCulled=false;deathMesh.renderOrder=8;deathMesh.userData.markers=deaths;
  deaths.forEach((m,i)=>{deathMesh.setMatrixAt(i,new T.Matrix4().makeTranslation(m.p.x,m.p.y,m.p.z+1.2));deathMesh.setColorAt(i,new T.Color(0x552228));});
  markerGroup.death.add(deathMesh);picks.push(deathMesh);markerGroup.death.visible=true;
  toggle('Monster deaths',deaths.length,on=>markerGroup.death.visible=on,true,color.death);deathRow=$('layers').lastElementChild;
}
let deathsClose=false;
function showDeaths(ms,close){
  deathsClose=close;let n=0;deaths.forEach((m,i)=>{const done=m.ms<=ms;m.hidden=!done;if(done)n++;deathMesh.setColorAt(i,new T.Color(done?0xff4d5e:0x552228));});if(deathMesh)deathMesh.instanceColor.needsUpdate=true;return n;
}
// Shrink a location marker as the camera reaches it, so walking through one never fills the screen.
const spotAt=new T.Matrix4();
hooks.push(()=>{for(const g of Object.values(markerGroup))for(const mesh of g.children){const list=mesh.userData.markers;if(!list||mesh===deathMesh||!g.visible)continue;list.forEach((m,i)=>{const k=flying?T.MathUtils.clamp((camera.position.distanceTo(m.p)-3)/9,.001,1):1;mesh.getMatrixAt(i,spotAt);spotAt.elements[0]=spotAt.elements[5]=spotAt.elements[10]=k;mesh.setMatrixAt(i,spotAt);});mesh.instanceMatrix.needsUpdate=true;}});
// Keep markers a similar size on screen. From inside, show them small and only once the monster has died.
const deathAt=new T.Matrix4();
hooks.push(()=>{if(!deathMesh)return;deaths.forEach((m,i)=>{const far=T.MathUtils.clamp(camera.position.distanceTo(m.p)/70,.35,5),k=deathsClose?(m.hidden?0:.35):far;deathAt.makeScale(k,k,k).setPosition(m.p.x,m.p.y,m.p.z+(deathsClose?.5:1.2));deathMesh.setMatrixAt(i,deathAt);});deathMesh.instanceMatrix.needsUpdate=true;});
const face=(y,p)=>{yaw=y;pitch=p;look();},showMarker=m=>show(m.label,m.p,m.detail,m.key);
overview();
window.VIEWER={scene,hooks,mode,lighting,face,setDeaths,showDeaths,showMarker,camera,orbit,markers,renderer,goTo,showRoute,enter,setCut,spots,get route(){return route;},get walking(){return walking;},ready:performance.now()};
tick();
})();
