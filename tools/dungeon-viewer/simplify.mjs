// Turns a detailed local map into a simplified one: fewer triangles, no textures, one plain colour per surface,
// and no game object names or story text.
// node simplify.mjs <maps folder> <output folder> <map file>...   converts the named maps
// node simplify.mjs <maps folder> <output folder> --part 0/3       converts a share of all maps, skipping current ones
// node simplify.mjs <maps folder> <output folder> --index [levels] lists the converted maps in index.json. Levels: exporter --levels
import {existsSync,readFileSync,renameSync,statSync,writeFileSync,mkdirSync} from 'node:fs';
import {join} from 'node:path';
import {gunzipSync,gzipSync} from 'node:zlib';
import {MeshoptEncoder as Encoder,MeshoptSimplifier as Simplifier} from 'meshoptimizer';

await Promise.all([Simplifier.ready,Encoder.ready]);
const [folder,out,...files]=process.argv.slice(2);
const read=f=>JSON.parse(gunzipSync(readFileSync(f)));
const header=f=>{const b=gunzipSync(readFileSync(f));return JSON.parse(b.subarray(8,8+b.readUInt32LE(4)));};
const bytes=s=>new Uint8Array(Buffer.from(s,'base64')),floats=s=>new Float32Array(bytes(s).buffer);
// A finished map is 'DMAP', the length of a JSON header, the header, then the shapes and routes as numbers. The viewer has the
// matching reader. Numbers are stored as small differences, lowest bytes first and high bytes together, which gzip packs well.
const sign=v=>v<0?-2*v-1:2*v,planes=(a,size)=>{const o=new Uint8Array(a.length*size);for(let k=0;k<size;k++)for(let i=0;i<a.length;i++)o[k*a.length+i]=Math.floor(a[i]/256**k);return o;};
const differences=(a,offset,width)=>{const o=[];for(let i=offset,last=0;i<a.length;i+=width){o.push(sign(a[i]-last));last=a[i];}return o;};
function packRoutes({nodes,links,extra,...rest}){
  const N=new Int16Array(bytes(nodes).buffer),L=new Int32Array(bytes(links).buffer),X=new Int32Array(bytes(extra).buffer),out=[];
  for(let k=0;k<3;k++)out.push(planes(differences(N,k,3),3));
  for(let k=0;k<4;k++)out.push(planes(Array.from({length:N.length/3},(_,i)=>L[i*4+k]<0?0:sign(L[i*4+k]-i)),4)); // A place never links to itself.
  for(let k=0;k<3;k++)out.push(planes(differences(X,k,3),4));
  return {header:{...rest,places:N.length/3,extras:X.length/3},data:out};
}
const hidden=/invisible|cullobject|depth_mask|shared_logic|shared_null|frill_killer|sc_occlude|scale_ref|deptmask|depth_plane|lightray|^fx_|^ls_generic/,water=/water_volume/;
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
  const m=read(join(folder,file)),vast=(m.area?.length??0)>100,[smallest,roomError,objectError]=vast?[1.5,.25,.4]:[.5,.06,.12],colours=new Map(),materials={},ids=new Map();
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
    const lo=[1/0,1/0,1/0],hi=[-1/0,-1/0,-1/0],raw=(m.models[id]||[]).map(p=>({material:p.material,P:floats(p.position),I:new Uint16Array(bytes(p.index).buffer)}));
    for(const {P} of raw)P.forEach((v,i)=>{lo[i%3]=Math.min(lo[i%3],v);hi[i%3]=Math.max(hi[i%3],v);});
    const size=hi.map((v,k)=>v-lo[k]),error=room?roomError:Math.min(objectError,Math.max(.01,.01*Math.max(...size)));
    const parts=raw.map(({material,P,I})=>{
      const same=new Map(),pos=[],idx=[];
      const join=Array.from({length:P.length/3},(_,v)=>{ // Join points that differed only in texture position or lighting.
        const q=[P[v*3],P[v*3+1],P[v*3+2]],k=q.map(x=>x.toFixed(3)).join();let j=same.get(k);if(j===undefined){j=pos.length/3;same.set(k,j);pos.push(...q);}return j;});
      for(let i=0;i<I.length;i+=3){const [a,b,c]=[join[I[i]],join[I[i+1]],join[I[i+2]]];if(a!==b&&b!==c&&a!==c)idx.push(a,b,c);}
      const position=new Float32Array(pos);let index=new Uint32Array(idx);
      if(index.length){
        [index]=Simplifier.simplify(index,position,3,3,error,['ErrorAbsolute',...room?['LockBorder']:[]]);
        if(index.length){ // Neighbouring triangles together. This also renumbers the points, so look up the old numbers.
          const [renumbered]=Encoder.reorderMesh(index,true,true),old=[];renumbered.forEach((n,i)=>{if(n!==0xffffffff)old[n]=i;});index=index.map(n=>old[n]);
        }
      }
      return {material,position,index,before:I.length/3};
    });
    const s={parts,size};cache.set(key,s);return s;
  };
  // Everything is baked into one shape per colour, so no separate object remains.
  const colourParts=new Map(),cm=v=>Math.round(v*100);
  const bake=({id,p,q:[x,y,z,w],s,name,room})=>{
    const {parts,size}=shape(id,room);if(!room&&Math.max(...size.map((v,k)=>v*Math.abs(s[k])))<smallest)return;
    const turn=(a,b,c)=>{const u=2*(y*c-z*b),v=2*(z*a-x*c),t=2*(x*b-y*a);return [a+w*u+y*t-z*v,b+w*v+z*u-x*t,c+w*t+x*v-y*u];},flip=s[0]*s[1]*s[2]<0,at=p.map(cm);
    for(const {material:own,position:P,index:I,before} of parts){
      stats.before+=before;const mat=surface(own,name);if(!mat)continue;
      let t=colourParts.get(mat);if(!t)colourParts.set(mat,t={pos:[],idx:[]});const number=new Map();
      // Rounding before moving keeps copies of a shape identical, so they take almost no space.
      const place=v=>turn(P[v*3]*s[0],P[v*3+1]*s[1],P[v*3+2]*s[2]).map(cm),spots=new Map();
      for(let i=0;i<I.length;i+=3){
        const tri=[I[i],I[i+1],I[i+2]];if(flip)tri.reverse();
        const where=tri.map(v=>{let r=spots.get(v);if(!r)spots.set(v,r=place(v));return r;});if(new Set(where.map(String)).size<3)continue;
        tri.forEach((v,k)=>{let j=number.get(v);if(j===undefined){j=t.pos.length/3;number.set(v,j);t.pos.push(...where[k].map((c,n)=>c+at[n]));}t.idx.push(j);});stats.after++;
      }
    }
  };
  // An open space with nothing in it holds a single placeholder triangle.
  const empty=id=>(m.models[id]||[]).reduce((n,p)=>n+bytes(p.index).length,0)<=6;
  const uses=[...m.rooms.filter(r=>!empty(r.m)).map(r=>({id:r.m,p:r.p,q:r.q,s:[1,1,1],name:'',room:true})),
    ...m.objects.filter(o=>o.t==='Physics'&&o.m&&!hidden.test(o.n||'')).map(o=>({id:o.m,p:o.p,q:o.q,s:o.s,name:o.n||'',room:false}))];
  // Copies that face the same way go next to each other.
  for(const u of uses)u.key=[u.room?0:1,u.id,u.q.map(v=>v.toFixed(4)),u.s].join();
  uses.sort((a,b)=>a.key<b.key?-1:a.key>b.key?1:a.p[0]-b.p[0]||a.p[1]-b.p[1]||a.p[2]-b.p[2]).forEach(bake);

  const shapes=[],data=[];
  for(const [material,{pos,idx}] of colourParts){
    if(!idx.length)continue;
    // Points are numbered in the order they are first used, so most corners are a short step back from the newest one.
    let newest=0;data.push(planes(idx.map(j=>{const back=newest-j;if(!back)newest++;return back;}),3));
    for(let k=0;k<3;k++)data.push(planes(differences(pos,k,3),3));
    shapes.push({material,points:pos.length/3,corners:idx.length});
  }
  const routes=packRoutes(m.nav);data.push(...routes.data);
  const start=m.objects.find(o=>o.n?.toLowerCase()===m.entrance.toLowerCase()); // The game mixes upper and lower case.
  const plain=m.objects.filter(o=>/clim_ladder/.test(o.n||'')).map((o,i)=>({id:'l'+i,t:'Ladder',n:`clim_ladder_${/_(\d+)m/.exec(o.n)?.[1]??0}m`,p:o.p,q:o.q}));
  const {Normal,Hard,Elite,Epic,EpicHard,EpicElite}=m.quest,simple={title:m.title,block:m.block,area:m.area??undefined,sections:m.sections??undefined,simple:true,quest:{Normal,Hard,Elite,Epic,EpicHard,EpicElite,Objectives:m.quest.Objectives.map(({Text,Optional})=>({Text,Optional}))},lights:m.lights,links:[],names:{},entrance:'start',
    objects:[...start?[{id:'start',t:'Start',n:'start',p:start.p,q:start.q}]:[],...plain],rooms:[],models:{},materials,textures:{},shapes,nav:routes.header};
  mkdirSync(out,{recursive:true});
  const head=Buffer.from(JSON.stringify(simple)),length=Buffer.alloc(4),pack=b=>gzipSync(Buffer.concat(b),{level:9});length.writeUInt32LE(head.length);
  const packed=pack([Buffer.from('DMAP'),length,head,...data]);writeFileSync(join(out,file+'.tmp'),packed);renameSync(join(out,file+'.tmp'),join(out,file));
  console.log(`${m.title}: ${stats.before.toLocaleString()} -> ${stats.after.toLocaleString()} triangles, ${ids.size} colours, ${(packed.length/1e6).toFixed(2)} MB (routes ${(pack(routes.data).length/1e6).toFixed(2)} MB)`);
}
// The game also holds developer entries, and some may be unreleased. Leave them out.
const internal=/^D ?N ?T\b|^qa test$|^Dungeon Test\b/i;
const list=()=>JSON.parse(readFileSync(join(folder,'index.json'),'utf8')).filter(m=>!internal.test(m.Title));
// Explorer areas have no required objectives. Neither do arenas, and one quest does not list any.
const explorer=m=>!m.quest.Objectives.some(o=>!o.Optional)&&!/^(CTF|Death Match):|^Blood Crypt Junction$|^The Faithful Departed$/.test(m.title);
if(files[0]==='--index'){
  const levels=new Map(files[1]?JSON.parse(readFileSync(files[1],'utf8')).map(({Quest,...rest})=>[Quest,rest]):[]);
  const all=list(),ready=all.filter(m=>existsSync(join(out,m.File)));
  writeFileSync(join(out,'index.json'),JSON.stringify(ready.map(({File,Title,Quest,Block,Normal,Hard,Elite,Epic,EpicHard,EpicElite,Format})=>({File,Title,Quest,Block,Normal,Hard,Elite,Epic,EpicHard,EpicElite,...levels.get(Quest),Format,...(m=>({Area:m.area,Explorer:explorer(m)||undefined}))(header(join(out,File))),Bytes:statSync(join(out,File)).size}))));
  console.log(`${ready.length} of ${all.length} maps, ${(ready.reduce((n,m)=>n+statSync(join(out,m.File)).size,0)/1e9).toFixed(2)} GB`);
}else if(files[0]==='--part'){
  const [part,of]=files[1].split('/').map(Number);let failed=0;
  list().forEach(({File},i)=>{
    if(i%of!==part||existsSync(join(out,File))&&statSync(join(out,File)).mtimeMs>statSync(join(folder,File)).mtimeMs)return;
    try{simplify(File);}catch(e){failed++;console.error(`FAILED ${File}: ${e.stack}`);}
  });
  console.log('part finished, failed: '+failed);process.exitCode=failed?1:0;
}else for(const f of files)simplify(f);
