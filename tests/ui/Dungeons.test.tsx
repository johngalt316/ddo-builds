// @vitest-environment happy-dom
import { gzipSync } from 'node:zlib';
import { afterEach, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { Dungeons } from '@/pages/Dungeons';
import { Leaderboards } from '@/pages/Leaderboards';
import { siteLibrary, loadMap } from '@/utils/mapLibrary';
import { hasMovement, uploadedRun } from '@/utils/uploadedRun';

afterEach(()=>{cleanup();vi.unstubAllGlobals();localStorage.clear();});
const row={id:'abc',characterName:'Testhero',world:'Thrane',buildUrl:'/b/abc',quest_did:1,area_did:null,target_did:null,upload_type:'instance',meter_version:'0.19.0',
  duration_ms:60000,tier:'heroic',difficulty:'reaper',skulls:1,personal_dps:4321,self_estimate:9876,started_at:'2026-12-29T00:00:00Z',
  classes:JSON.stringify([{base:'fighter',levels:8}]),character_level:8,participation:'solo',abilities:[]};
const at={block:0x80210001,room:1,x:1,y:2,z:3};
const events=[{kind:'move',ms:0,...at,heading:null},{kind:'component',ms:5,raw:9,effective:9},{kind:'move',ms:200,...at,heading:90},{kind:'death',ms:300,...at,target:1,targetDid:7}];
const serve=(rows:unknown[],trace=events)=>vi.stubGlobal('fetch',async(url:string)=>Response.json(
  url.includes('monsters')?{7:'Kobold'}:url.includes('/data/')?{quests:{1:'The Pit'},areas:{},abilities:{}}:
  url.endsWith('/replay')?{events:trace}:url.endsWith('/summary')?row:url.includes('type=instance&offset=0')?rows:[]));

it('turns a published run into a replay without damage',async()=>{
  serve([row]);
  const run=await uploadedRun('abc');
  expect(run.path.steps).toEqual([[0,at.block,1,1,2,3,0],[200,at.block,1,1,2,3,90]]);
  expect(run.path.deaths).toMatchObject([{ms:300,name:'Kobold',block:at.block}]);
  expect(run.path.quest).toBe('The Pit');
  expect(run.hits).toEqual([]);
  serve([row],events.filter(e=>e.kind==='component'));
  await expect(uploadedRun('abc')).rejects.toThrow('no recorded movement');
  expect(['0.18.0','0.19.0','1.0.0'].map(meter_version=>hasMovement({upload_type:'instance',meter_version}))).toEqual([false,true,true]);
  expect(hasMovement({upload_type:'target',meter_version:'0.20.0'})).toBe(false);
});

it('opens the viewer from a leaderboard row, fastest first and without DPS',async()=>{
  serve([{...row,id:'slow',characterName:'Slow',duration_ms:90000,personal_dps:99999},row]);
  const v=render(<MemoryRouter initialEntries={['/leaderboards']}><Routes>
    <Route path="/leaderboards" element={<Leaderboards/>}/><Route path="/dungeons" element={<Dungeons/>}/>
  </Routes></MemoryRouter>);
  const link=await v.findByLabelText('Watch replay of Testhero');
  expect(link.getAttribute('href')).toBe('/dungeons?replay=abc');
  expect(v.getAllByRole('row').slice(1).map(r=>/Slow|Testhero/.exec(r.textContent!)![0])).toEqual(['Testhero','Slow']);
  expect(v.container.textContent).not.toMatch(/dps|damage|9,876|4,321/i);
  fireEvent.click(link.closest('tr')!);
  expect(await v.findByText('Testhero · The Pit · Heroic R1')).toBeTruthy();
  expect(await v.findByText('Connect folder')).toBeTruthy();
});

const entry=(Title:string,Block:string)=>({File:`${Title.toLowerCase().replace(/ /g,'-')}-${Block}.json.gz`,Title,Quest:1,Block,Normal:3,Hard:4,Elite:5,Format:1});
const site=(maps:unknown,asked:string[]=[])=>vi.stubGlobal('fetch',async(url:string)=>{
  asked.push(url);
  return url==='/api/maps/index.json'?maps?Response.json(maps):new Response('',{status:404}):
    url.startsWith('/api/maps/')?new Response(new Uint8Array(gzipSync(JSON.stringify({block:'80210001',textures:{},simple:true})))):
    Response.json(url.includes('monsters')?{}:url.includes('/data/')?{quests:{1:'The Pit'},areas:{},abilities:{}}:url.endsWith('/replay')?{events}:url.endsWith('/summary')?row:[]);
});
const open=(path:string)=>render(<MemoryRouter initialEntries={[path]}><Routes><Route path="/dungeons" element={<Dungeons/>}/></Routes></MemoryRouter>);
const folder=(maps:ReturnType<typeof entry>[])=>[['index.json',JSON.stringify(maps)],...maps.map(m=>[m.File,new Uint8Array(gzipSync(JSON.stringify({block:m.Block,textures:{}})))])]
  .map(([name,data])=>{const f=new File([data as string],name as string);Object.defineProperty(f,'webkitRelativePath',{value:'Unbalanced/Maps/'+name});return f;});

it('reads simplified maps from the site and copes when there are none',async()=>{
  site([entry('The Pit','80210001')]);
  const library=await siteLibrary();
  expect(await loadMap(library!,library!.maps[0]!)).toMatchObject({simple:true});
  site(null);
  expect(await siteLibrary()).toBeUndefined();
});

it('plays a leaderboard run on the site map without a folder',async()=>{
  const asked:string[]=[];site([entry('Other','80210009'),entry('The Pit','80210001')],asked);
  const v=open('/dungeons?replay=abc');
  expect(await v.findByTitle('The Pit 3D map')).toBeTruthy();
  expect(asked).toContain('/api/maps/the-pit-80210001.json.gz');
  expect((v.getByLabelText('Use my local map data') as HTMLInputElement).checked).toBe(false);
});

it('switches between local and simplified maps and remembers the choice',async()=>{
  const asked:string[]=[];site([entry('Only Here','80210002'),entry('The Pit','80210001')],asked);
  const v=open('/dungeons');
  expect(await v.findByText('Only Here')).toBeTruthy();
  fireEvent.change(v.getByLabelText('Unbalanced folder'),{target:{files:folder([entry('The Pit','80210001')])}});
  const box=()=>v.getByLabelText('Use my local map data') as HTMLInputElement;
  await waitFor(()=>expect(box().checked).toBe(true));
  fireEvent.click(v.getByText('The Pit'));
  expect(await v.findByTitle('The Pit 3D map')).toBeTruthy();
  expect(asked.filter(u=>u.endsWith('.gz'))).toEqual([]);
  fireEvent.click(box());
  await waitFor(()=>expect(asked).toContain('/api/maps/the-pit-80210001.json.gz'));
  expect(await v.findByTitle('The Pit 3D map')).toBeTruthy();
  expect(localStorage.getItem('dungeon-local-maps')).toBe('no');
  fireEvent.click(box());
  fireEvent.click(await v.findByText('All dungeons'));
  fireEvent.click(v.getByText('Only Here'));
  expect(await v.findByText(/Your folder has no map of this dungeon/)).toBeTruthy();
});

it('lists and filters by heroic, epic and legendary level',async()=>{
  site([{...entry('Vault','80210001'),Normal:10,Epic:22},{...entry('Baked','80210002'),Normal:10,Epic:31},{...entry('Pit','80210003'),Normal:7},{...entry('Chrono','80210004'),Normal:null,Epic:32},{...entry('Cove','80210005'),Normal:5,Explorer:true}]);
  const v=open('/dungeons'),shown=()=>['Vault','Baked','Pit','Chrono','Cove'].filter(t=>v.queryByText(t));
  expect(await v.findByText('Heroic 10 · Epic 22')).toBeTruthy();expect(v.getByText('Legendary 32')).toBeTruthy();
  const search=v.getByLabelText('Find a dungeon'),tier=v.getByLabelText('Show');
  fireEvent.change(search,{target:{value:'22'}});expect(shown()).toEqual(['Vault']);
  fireEvent.change(search,{target:{value:''}});fireEvent.change(tier,{target:{value:'legendary'}});expect(shown()).toEqual(['Baked','Chrono']);
  fireEvent.change(search,{target:{value:'10'}});expect(shown()).toEqual([]);
  fireEvent.change(search,{target:{value:''}});fireEvent.change(tier,{target:{value:'explorer'}});expect(shown()).toEqual(['Cove']);
  expect(v.getByText('Explorer area · Heroic 5')).toBeTruthy();
});
