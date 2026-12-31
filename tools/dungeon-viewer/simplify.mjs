// Turns a detailed local map into a simplified one: fewer triangles, no textures, one plain colour per surface,
// and no game object names or story text.
// node simplify.mjs <maps folder> <output folder> <map file>...   converts the named maps
// node simplify.mjs <maps folder> <output folder> --part 0/3       converts a share of all maps, skipping current ones
// node simplify.mjs <maps folder> <output folder> --index [levels] lists the converted maps in index.json. Levels: exporter --levels
import {existsSync,readFileSync,renameSync,statSync,writeFileSync,mkdirSync} from 'node:fs';
import {join} from 'node:path';
import {gunzipSync,gzipSync} from 'node:zlib';
import {MeshoptSimplifier as Simplifier} from 'meshoptimizer';

await Simplifier.ready;
const [folder,out,...files]=process.argv.slice(2);
const tile=40,smallest=.5,roomError=.06,objectError=.12;
const read=f=>JSON.parse(gunzipSync(readFileSync(f)));
const bytes=s=>new Uint8Array(Buffer.from(s,'base64')),floats=s=>new Float32Array(bytes(s).buffer);
const base64=a=>Buffer.from(a.buffer,a.byteOffset,a.byteLength).toString('base64');
const hidden=/invisible|cullobject|depth_mask|shared_logic|shared_null|frill_killer|sc_occlude|scale_ref|deptmask|^fx_|^ls_generic/,water=/water_volume/;
const glow={blue:[143,208,255],orange:[255,180,105],purple:[207,166,255],red:[255,138,120],green:[141,240,164],yellow:[255,226,122]};

// Average colour of a texture, in linear light so that dark and bright parts mix as they would to the eye.
const linear=v=>(v/255)**2.2,srgb=v=>Math.round(255*v**(1/2.2));
function average(t){
  const level=t.levels.at(-1),d=bytes(level.data),sum=[0,0,0];let n=0,all=0,alpha=0;
  const add=(c,w)=>{for(let k=0;k<3;k++)sum[k]+=linear(c[k])*w;n+=w;};
  if(t.format==='RGBA'){for(let i=0;i<d.length;i+=4){all++;alpha+=d[i+3]/255;if(d[i+3]>96)add([d[i],d[i+1],d[i+2]],1);}}
  else{
    const size=t.format==='DXT1'?8:16,rgb=v=>[(v>>11)*255/31,(v>>5&63)*255/63,(v&31)*255/31];
    for(let o=0;o+size<=d.length;o+=size){
      const c=o+size-8,a=d[c]|d[c+1]<<8,b=d[c+2]|d[c+3]<<8,A=rgb(a),B=rgb(b),three=t.format==='DXT1'&&a<=b,mix=(x,y)=>A.map((v,k)=>v*x+B[k]*y);
      const set=[A,B,three?mix(.5,.5):mix(2/3,1/3),three?null:mix(1/3,2/3)];
      // DXT3 and DXT5 keep transparency in the first half of each block.
      const [x,y]=[d[o],d[o+1]],steps=x>y?[x,y,...[1,2,3,4,5,6].map(k=>((7-k)*x+k*y)/7)]:[x,y,...[1,2,3,4].map(k=>((5-k)*x+k*y)/5),0,255];
      const bits=size===16?Buffer.from(d.buffer,d.byteOffset+o+2,6).readUIntLE(0,6):0;
      for(let i=0;i<16;i++)alpha+=t.format==='DXT3'?(d[o+(i>>1)]>>(i&1)*4&15)/15:t.format==='DXT5'?steps[Math.floor(bits/8**i)%8]/255:1;
      for(let i=0;i<16;i++){all++;const p=set[d[c+4+(i>>2)]>>(i&3)*2&3];if(p)add(p,1);}
    }
  }
  return n?{rgb:sum.map(v=>srgb(v/n)),cover:n/all,alpha:alpha/all}:null;
}

function simplify(file){
  const m=read(join(folder,file)),colours=new Map(),materials={},ids=new Map();
  const colour=id=>{
    if(!colours.has(id)){
      const x=m.materials[id]||{};let c=null;
      if(x.texture)try{c=average(m.textures[x.texture]??read(join(folder,'textures',x.texture+'.json.gz')));}catch{ /* Missing texture: use plain grey. */ }
      colours.set(id,c??{rgb:x.color?x.color.slice(0,3).map(v=>Math.round(Math.min(1,v)*255)):[135,149,161],cover:1,alpha:1});
    }
    return colours.get(id);
  };
  // Similar colours share one material, which keeps the number of draw calls low.
  const material=(rgb,twoSided=true,opacity=1,bright=false)=>{
    const c=rgb.map(v=>Math.min(255,Math.round(v/6)*6)),key=[c,twoSided,opacity,bright].join();
    if(!ids.has(key)){const id='c'+ids.size;ids.set(key,id);materials[id]={tint:c[0]<<16|c[1]<<8|c[2],twoSided,opacity,bright};}
    return ids.get(key);
  };
  const surface=(id,name)=>{
    const x=m.materials[id]||{},shader=x.shader||'';
    if(/2B0002E6|2B000357/.test(shader))return null; // Light rays.
    if(water.test(name))return material([47,127,166],true,.5);
    if(/everbright|plaque_door/.test(name))return material(glow[/blue|orange|purple|red|green|yellow/.exec(name)?.[0]??'orange'],true,1,true);
    const c=colour(id);
    if(/2B000305|2B000332|2B00031C/.test(shader))return material(c.rgb,true,.6);
    // Cobwebs share a shader with rugs, so go by how see-through the texture is.
    if(shader==='2B000322'&&c.alpha<.5)return material(c.rgb,true,Math.max(.1,Math.round(c.alpha*10)/10));
    // Leaves and vines are mostly holes. Without a texture they would be solid slabs.
    return shader==='2B0002D7'||c.cover<.55?null:material(c.rgb,!!x.twoSided); // Grates and leaves become a tint you can see through.
  };
  const cache=new Map(),stats={before:0,after:0};
  // Simplify each shape once. Room pieces keep their outer edges so that neighbours still meet.
  const shape=(id,room)=>{
    const key=id+room;if(cache.has(key))return cache.get(key);
    const parts=(m.models[id]||[]).map(p=>{
      const P=floats(p.position),N=p.normal?floats(p.normal):null,I=new Uint16Array(bytes(p.index).buffer),same=new Map(),pos=[],nor=[],idx=new Uint32Array(I.length);
      I.forEach((v,i)=>{ // Join points that differed only in texture position.
        const q=[P[v*3],P[v*3+1],P[v*3+2]],n=N?[N[v*3],N[v*3+1],N[v*3+2]]:[0,0,1],k=[...q.map(x=>x.toFixed(3)),...n.map(x=>x.toFixed(1))].join();
        let j=same.get(k);if(j===undefined){j=pos.length/3;same.set(k,j);pos.push(...q);nor.push(...n);}idx[i]=j;
      });
      const position=new Float32Array(pos),normal=new Float32Array(nor);
      const [index]=Simplifier.simplifyWithAttributes(idx,position,3,normal,3,[.25,.25,.25],null,Math.min(idx.length,3),room?roomError:objectError,['ErrorAbsolute',...room?['LockBorder']:[]]);
      return {material:p.material,position,normal,index,before:I.length/3};
    });
    const lo=[1/0,1/0,1/0],hi=[-1/0,-1/0,-1/0];for(const p of parts)p.position.forEach((v,i)=>{lo[i%3]=Math.min(lo[i%3],v);hi[i%3]=Math.max(hi[i%3],v);});
    const s={parts,size:hi.map((v,k)=>v-lo[k])};cache.set(key,s);return s;
  };
  // Everything is baked into tiles of the finished map, so no separate object remains.
  const tiles=new Map();
  const bake=(id,p,[x,y,z,w],s,name,room)=>{
    const {parts,size}=shape(id,room);if(!room&&Math.max(...size.map((v,k)=>v*Math.abs(s[k])))<smallest)return;
    const turn=(a,b,c)=>{const u=2*(y*c-z*b),v=2*(z*a-x*c),t=2*(x*b-y*a);return [a+w*u+y*t-z*v,b+w*v+z*u-x*t,c+w*t+x*v-y*u];},flip=s[0]*s[1]*s[2]<0;
    for(const part of parts){
      stats.before+=part.before;const mat=surface(part.material,name);if(!mat)continue;
      const {position:P,normal:N,index:I}=part,at=new Map();stats.after+=I.length/3;
      for(let i=0;i<I.length;i+=3){
        const tri=[I[i],I[i+1],I[i+2]].map(v=>{let r=at.get(v);if(!r){const a=turn(P[v*3]*s[0],P[v*3+1]*s[1],P[v*3+2]*s[2]),n=turn(N[v*3]/s[0],N[v*3+1]/s[1],N[v*3+2]/s[2]),l=Math.hypot(...n)||1;r={p:a.map((q,k)=>q+p[k]),n:n.map(q=>q/l)};at.set(v,r);}return r;});
        if(flip)tri.reverse();
        const key=[0,1,2].map(k=>Math.floor((tri[0].p[k]+tri[1].p[k]+tri[2].p[k])/3/tile)).join();
        let t=tiles.get(key);if(!t)tiles.set(key,t=new Map());let list=t.get(mat);if(!list)t.set(mat,list=[]);list.push(tri);
      }
    }
  };
  // An open space with nothing in it holds a single placeholder triangle.
  const empty=id=>(m.models[id]||[]).reduce((n,p)=>n+bytes(p.index).length,0)<=6;
  for(const r of m.rooms)if(!empty(r.m))bake(r.m,r.p,r.q,[1,1,1],'',true);
  for(const o of m.objects)if(o.t==='Physics'&&o.m&&!hidden.test(o.n||''))bake(o.m,o.p,o.q,o.s,o.n||'',false);

  const rooms=[],models={};
  for(const [key,groups] of tiles){
    const middle=key.split(',').map(v=>(+v+.5)*tile),id='t'+rooms.length,parts=[];
    for(const [mat,list] of groups){
      let seen=new Map(),pos=[],nor=[],idx=[];
      const flush=()=>{if(idx.length)parts.push({material:mat,step:.01,position:base64(new Int16Array(pos)),normal:base64(new Int8Array(nor)),index:base64(new Uint16Array(idx))});seen=new Map();pos=[];nor=[];idx=[];};
      for(const tri of list){
        if(pos.length/3>65000)flush();
        const v=tri.map(({p,n})=>[p.map((q,k)=>Math.max(-32767,Math.min(32767,Math.round((q-middle[k])*100)))),n.map(q=>Math.round(q*127))]);
        const corner=v.map(([p])=>p.join());if(new Set(corner).size<3)continue;
        v.forEach(([p,n],k)=>{const s=corner[k]+'|'+n.map(q=>q>>4);let j=seen.get(s);if(j===undefined){j=pos.length/3;seen.set(s,j);pos.push(...p);nor.push(...n);}idx.push(j);});
      }
      flush();
    }
    models[id]=parts;rooms.push({id:rooms.length,m:id,p:middle,q:[0,0,0,1]});
  }
  const start=m.objects.find(o=>o.n?.toLowerCase()===m.entrance.toLowerCase()); // The game mixes upper and lower case.
  const plain=m.objects.filter(o=>/clim_ladder/.test(o.n||'')).map((o,i)=>({id:'l'+i,t:'Ladder',n:`clim_ladder_${/_(\d+)m/.exec(o.n)?.[1]??0}m`,p:o.p,q:o.q}));
  const {Normal,Hard,Elite,Epic,EpicHard,EpicElite}=m.quest,simple={title:m.title,block:m.block,area:m.area??undefined,sections:m.sections??undefined,simple:true,quest:{Normal,Hard,Elite,Epic,EpicHard,EpicElite,Objectives:m.quest.Objectives.map(({Text,Optional})=>({Text,Optional}))},lights:m.lights,links:[],names:{},entrance:'start',
    objects:[...start?[{id:'start',t:'Start',n:'start',p:start.p,q:start.q}]:[],...plain],rooms,models,materials,textures:{},nav:m.nav};
  mkdirSync(out,{recursive:true});const data=gzipSync(JSON.stringify(simple),{level:9});writeFileSync(join(out,file+'.tmp'),data);renameSync(join(out,file+'.tmp'),join(out,file));
  const nav=gzipSync(JSON.stringify(m.nav),{level:9}).length;
  console.log(`${m.title}: ${stats.before.toLocaleString()} -> ${stats.after.toLocaleString()} triangles, ${ids.size} colours, ${tiles.size} tiles, ${(data.length/1e6).toFixed(2)} MB (routes ${(nav/1e6).toFixed(2)} MB)`);
}
// The game also holds developer entries, and some may be unreleased. Leave them out.
const internal=/^D ?N ?T\b|^qa test$|^Dungeon Test\b/i;
const list=()=>JSON.parse(readFileSync(join(folder,'index.json'),'utf8')).filter(m=>!internal.test(m.Title));
// Explorer areas have no required objectives. Neither do arenas, and one quest does not list any.
const explorer=m=>!m.quest.Objectives.some(o=>!o.Optional)&&!/^(CTF|Death Match):|^Blood Crypt Junction$|^The Faithful Departed$/.test(m.title);
if(files[0]==='--index'){
  const levels=new Map(files[1]?JSON.parse(readFileSync(files[1],'utf8')).map(({Quest,...rest})=>[Quest,rest]):[]);
  const all=list(),ready=all.filter(m=>existsSync(join(out,m.File)));
  writeFileSync(join(out,'index.json'),JSON.stringify(ready.map(({File,Title,Quest,Block,Normal,Hard,Elite,Epic,EpicHard,EpicElite,Format})=>({File,Title,Quest,Block,Normal,Hard,Elite,Epic,EpicHard,EpicElite,...levels.get(Quest),Format,...(m=>({Area:m.area,Explorer:explorer(m)||undefined}))(read(join(out,File))),Bytes:statSync(join(out,File)).size}))));
  console.log(`${ready.length} of ${all.length} maps, ${(ready.reduce((n,m)=>n+statSync(join(out,m.File)).size,0)/1e9).toFixed(2)} GB`);
}else if(files[0]==='--part'){
  const [part,of]=files[1].split('/').map(Number);let failed=0;
  list().forEach(({File},i)=>{
    if(i%of!==part||existsSync(join(out,File))&&statSync(join(out,File)).mtimeMs>statSync(join(folder,File)).mtimeMs)return;
    try{simplify(File);}catch(e){failed++;console.error(`FAILED ${File}: ${e.stack}`);}
  });
  console.log('part finished, failed: '+failed);process.exitCode=failed?1:0;
}else for(const f of files)simplify(f);
