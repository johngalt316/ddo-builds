import { deflateRawSync, gzipSync } from 'node:zlib';
import { expect, it } from 'vitest';
import { fromFiles, listRuns, loadMap, mapFor, openLibrary, readRun, type MapEntry, type Run } from '@/utils/mapLibrary';

function zip(entries:Record<string,unknown>,deflate=true) {
  const local:Buffer[]=[],central:Buffer[]=[];let at=0;
  for(const [name,value] of Object.entries(entries)){
    const raw=Buffer.from(JSON.stringify(value)),data=deflate?deflateRawSync(raw):raw,n=Buffer.from(name);
    const l=Buffer.alloc(30),c=Buffer.alloc(46);
    l.writeUInt32LE(0x04034b50,0);l.writeUInt16LE(n.length,26);l.writeUInt16LE(4,28);
    c.writeUInt32LE(0x02014b50,0);c.writeUInt16LE(deflate?8:0,10);c.writeUInt32LE(data.length,20);c.writeUInt16LE(n.length,28);c.writeUInt32LE(at,42);
    local.push(l,n,Buffer.alloc(4),data);central.push(c,n);at+=34+n.length+data.length;
  }
  const dir=Buffer.concat(central),end=Buffer.alloc(22);
  end.writeUInt32LE(0x06054b50,0);end.writeUInt16LE(Object.keys(entries).length,10);end.writeUInt32LE(dir.length,12);end.writeUInt32LE(at,16);
  return Buffer.concat([...local,dir,end]);
}
const file=(path:string,data:Buffer|string)=>{
  const f=new File([typeof data==='string'?data:new Uint8Array(data)],path.split('/').pop()!);
  Object.defineProperty(f,'webkitRelativePath',{value:path});return f;
};
const pack=(v:unknown)=>gzipSync(JSON.stringify(v));
const entry=(Title:string,Block:string,Format=1):MapEntry=>({File:`${Title}.json.gz`,Title,Quest:1,Block,Normal:3,Hard:4,Elite:5,Format});
const info={Id:'1',At:'2026-12-29T21:43:57Z',Type:'Instance',Place:'Pit · Heroic R1',Duration:1000};
const path={schema:'ddobuilds.path.v1',quest:'Pit',durationMs:1000,steps:[[0,0x80210001,1,0,0,0,90],[200,0x80210001,1,1,0,0,90]],deaths:[]};
const hits=[{kind:'component',ms:400,effective:7},{kind:'action',ms:1},{kind:'component',ms:100,effective:3}];

it('opens the folder, fills in shared textures and tolerates a missing one', async()=>{
  const index=JSON.stringify([entry('Pit','80210001')]);
  const maps=(root:string)=>[file(root+'index.json',index),file(root+'Pit.json.gz',pack({block:'80210001',textures:{A:null,B:null,C:{own:1}}})),file(root+'textures/A.json.gz',pack({format:'DXT1'}))];
  for(const root of ['Unbalanced/Maps/','Maps/']){
    const library=await openLibrary(fromFiles(maps(root)));
    expect((await loadMap(library,library.maps[0]!)).textures).toEqual({A:{format:'DXT1'},C:{own:1}});
    await expect(loadMap(library,entry('Pit','80210001',2))).rejects.toThrow('newer version');
  }
  await expect(openLibrary(fromFiles([file('Music/a.mp3','')]))).rejects.toThrow('No maps or runs in "Music"');
});

it('splits a simplified map into its text and its packed shapes', async()=>{
  const text=Buffer.from(JSON.stringify({block:'80210001',title:'Pït',textures:{},shapes:[]})),length=Buffer.alloc(4);length.writeUInt32LE(text.length);
  const map=gzipSync(Buffer.concat([Buffer.from('DMAP'),length,text,Buffer.from([1,2,250])]));
  const library=await openLibrary(fromFiles([file('Maps/index.json',JSON.stringify([entry('Pit','80210001')])),file('Maps/Pit.json.gz',map)]));
  const loaded=await loadMap(library,library.maps[0]!);
  expect(loaded).toMatchObject({title:'Pït',shapes:[]});
  expect([...loaded.data!]).toEqual([1,2,250]);
});

it('lists runs newest first, marks runs without movement and skips other files', async()=>{
  const library=await openLibrary(fromFiles([
    file('U/Runs/a.zip',zip({'info.json':info,'path.json':path})),
    file('U/Runs/b.zip',zip({'info.json':{...info,Id:'2',At:'2026-12-30T00:00:00Z'}},false)),
    file('U/Runs/target.zip',zip({'info.json':{...info,Id:'3',Type:'Target'}})),
    file('U/Runs/broken.zip','not a zip'),file('U/Runs/auto-save.txt','enabled'),
  ]));
  expect((await listRuns(library)).map(r=>[r.info.Id,r.hasPath])).toEqual([['2',false],['1',true]]);
  expect(library.maps).toEqual([]);
});

it('reads a run and explains the ones it cannot show', async()=>{
  const run=await readRun(file('a.zip',zip({'info.json':info,'path.json':path,'0.json':hits})));
  expect(run.hits).toEqual([[100,3],[400,7]]);
  await expect(readRun(file('a.zip',zip({'info.json':info})))).rejects.toThrow('no recorded movement');
  await expect(readRun(file('a.zip',zip({'info.json':info,'path.json':{...path,schema:'v2'}})))).rejects.toThrow('newer version');
  await expect(readRun(file('a.zip','x'))).rejects.toThrow('not a saved run');
  await expect(readRun(file('a.zip',zip({'other.json':1})))).rejects.toThrow('not a saved run');
});

it('finds the map for a run by area, then by quest name', async()=>{
  const run={info,path,hits:[]} as unknown as Run;
  expect(mapFor(run,[entry('Other','80210001'),entry('Pit','80210001'),entry('Far','80210002')]).Title).toBe('Pit');
  expect(()=>mapFor(run,[entry('Far','80210002')])).toThrow('No map for Pit');
});

it('finds an outdoor map when the run was in one of its neighbouring blocks',()=>{
  const run={path:{quest:null,steps:[[0,0x80210002,1,0,0,0,0]]},info:{}} as unknown as Parameters<typeof mapFor>[0];
  expect(mapFor(run,[entry('Pit','80210001'),{...entry('Spine','80210101'),Area:['80210101','80210002']}]).Title).toBe('Spine');
});
