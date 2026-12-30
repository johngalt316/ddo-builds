// @vitest-environment happy-dom
import { afterEach, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { Dungeons } from '@/pages/Dungeons';
import { Leaderboards } from '@/pages/Leaderboards';
import { hasMovement, uploadedRun } from '@/utils/uploadedRun';

afterEach(()=>{cleanup();vi.unstubAllGlobals();});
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
