// @vitest-environment happy-dom
import {afterEach,it,expect,vi} from 'vitest';
import {render,cleanup,fireEvent} from '@testing-library/react';
import {MemoryRouter} from 'react-router-dom';
import {Playback} from '@/pages/TraceReplay';
import {Leaderboards} from '@/pages/Leaderboards';
import {prepare,ability,type Detail} from '@/utils/trace';
import {parseDDOBuildFile} from '@/utils/ddoBuildParser';
import fixture from '../trace-fixture.json';
import {readFileSync} from 'node:fs';

const names={...JSON.parse(readFileSync('public/data/combat-names.en.json','utf8')),monsters:{1879296729:'Lamordia Sea Lion'}};
const run:Detail={id:'abc',characterName:'Testhero',buildUrl:'/leaderboards/abc/build',buildSource:'first_damage',upload_type:'target',
  duration_ms:1750,quest_did:123,target_did:1879296729,area_did:null,target_max_hp:158,tier:'heroic',difficulty:'reaper',
  skulls:1,character_level:8,classes:JSON.stringify(fixture.manifest.header.character.classes),game_build:'8200.0054.7019.4009',
  meter_version:'0.16.5',schema_version:'ddobuilds.run.v1',self_estimate:79,personal_dps:79/1.75,started_at:'2026-12-28T08:00:00Z',
  capture_complete:1,abilities:fixture.manifest.summary.abilities};
afterEach(()=>{cleanup();vi.unstubAllGlobals();});
it('opens the meter snapshot, resolves unassigned IDs and scrubs effective and raw damage',()=>{
  expect(parseDDOBuildFile(fixture.manifest.build.ddobuild)?.build.levelClasses).toHaveLength(8);
  expect(ability('unassigned',1879149829,names.abilities)).toBe('Ice Flowers');
  expect(ability('melee_hate',1879289238,names.abilities)).toBe('Melee + Hate');
  const hits=prepare(fixture.events,names);
  expect(hits).toHaveLength(1);
  hits[0]!.raw=121;
  const view=render(<MemoryRouter><Playback run={run} hits={hits} names={names}/></MemoryRouter>);
  expect(view.getByText('79 damage')).toBeTruthy();
  fireEvent.click(view.getByRole('checkbox'));
  expect(view.getByText('121 damage')).toBeTruthy();
  fireEvent.click(view.getByText('Damage type'));
  expect(view.getByText('Pierce')).toBeTruthy();
  fireEvent.change(view.getByRole('slider'),{target:{value:'1'}});
  expect(view.getByText('No personal damage yet.')).toBeTruthy();
});
it('shows public scores and links the exact build and replay without loading events',async()=>{
  const request=vi.fn(async(url:string)=>Response.json(url.includes('/data/')?names:url.endsWith('/summary')?run:[run]));
  vi.stubGlobal('fetch',request);
  const v=render(<MemoryRouter initialEntries={['/leaderboards?mode=target']}><Leaderboards/></MemoryRouter>);
  expect((await v.findByRole('link',{name:'Testhero'})).getAttribute('href')).toBe(run.buildUrl);
  fireEvent.click(v.getByRole('button',{name:'Run details for Testhero'}));
  expect(v.getByText('View DPS replay').getAttribute('href')).toBe('/leaderboards/abc/replay');
  expect(await v.findByText('Melee')).toBeTruthy();
  expect(request.mock.calls.some(([path])=>path.includes('/replay'))).toBe(false);
});
