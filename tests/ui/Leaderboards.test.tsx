// @vitest-environment happy-dom
import { afterEach, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { Leaderboards } from '@/pages/Leaderboards';
import { gameVersion } from '@/utils/gameVersion';
afterEach(()=>{cleanup();vi.unstubAllGlobals();});
it('maps full client builds to DDO update labels without guessing patch numbers',()=>{
  expect(gameVersion('8200.0054.7019.4009')).toBe('82.2');
  expect(gameVersion('8200.0054.6064.4007')).toBe('82.1');
  expect(gameVersion('75.0.123.456')).toBe('75.0');
  expect(gameVersion('8200.0054.1234.5678')).toBe('—');
  expect(gameVersion(null)).toBe('—');
});

it('keeps partial recordings separate from the ranked board and links the recorded build',async()=>{
  const rows=Array.from({length:12},(_,i)=>({characterName:'Test'+i,id:String(i),world:'Thrane',level:36,
    buildUrl:'/leaderboards/'+i+'/build',quest_did:1,upload_type:'instance',duration_ms:10000,
    tier:'legendary',difficulty:'reaper',skulls:1,personal_dps:123,self_estimate:1230,started_at:'2026-12-29T00:00:00Z',
    classes:JSON.stringify([{base:'druid',levels:20}]),character_level:36,participation:'solo'}));
  vi.stubGlobal('fetch',async (url:string)=>Response.json(url.includes('/data/')?
    {quests:{1:'The Pit'},areas:{},abilities:{}}:url.includes('view=partial')?rows:[]));
  const view=render(<MemoryRouter><Leaderboards/></MemoryRouter>);
  await view.findByText('No completed runs published yet.');
  fireEvent.click(view.getByText('Unranked replays'));
  await view.findByText('Test0');
  expect(view.getAllByLabelText('Group: Solo').length).toBe(10);
  fireEvent.click(view.getByText('Next'));
  expect(view.getByText('2 / 2')).toBeTruthy();
  fireEvent.change(view.getByRole('searchbox'),{target:{value:'Test11 Thrane'}});
  expect(view.getByText('1 of 12 runs')).toBeTruthy();
  expect(view.getByText('Test11').getAttribute('href')).toBe('/leaderboards/11/build');
  fireEvent.change(view.getByLabelText('Group'),{target:{value:'Party'}});
  expect(view.getByText('No matching runs')).toBeTruthy();
  fireEvent.click(view.getByText('Clear search and filters'));
  expect(view.getByText('Test0')).toBeTruthy();
});
