// @vitest-environment happy-dom
import { afterEach, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { Account } from '@/pages/Account';
afterEach(()=>{cleanup();vi.unstubAllGlobals();});

it('pages through uploads and confirms every delete',async()=>{
  let answer=false,status=503,offline=false,partial=false;
  const deleted:string[]=[],asked:string[]=[];
  let all=Array.from({length:21},(_,i)=>({id:'run'+i,upload_type:'instance',started_at:'2026-12-29T00:00:00Z',duration_ms:1000,
    quest_did:i+1,area_did:null,target_did:null,skulls:1,self_estimate:0}));
  const names=Object.fromEntries(all.map(r=>[r.quest_did,'Quest '+r.id+'.']));
  vi.stubGlobal('confirm',(text:string)=>{asked.push(text);return answer;});
  vi.stubGlobal('fetch',async(url:string,init?:RequestInit)=>{
    if(init?.method==='DELETE'){
      deleted.push(url);
      if(status===200||partial)all=url.endsWith('/history')?[]:all.filter(r=>!url.endsWith('/'+r.id));
      return Response.json({},{status});
    }
    if(url.includes('/session'))return Response.json({signedIn:true,username:'tester',meterExpires:null,quota:{dailyLimit:3,remaining:3}});
    if(url.includes('/history')&&offline)return Response.json({},{status:503});
    if(url.includes('/history')){const from=Number(url.split('offset=')[1]);return Response.json({runs:all.slice(from,from+20),total:all.length});}
    return Response.json({quests:names,areas:{}});
  });
  const view=render(<MemoryRouter><Account/></MemoryRouter>);
  const press=(id:string)=>fireEvent.click(view.getByLabelText('Delete Quest '+id+'. upload'));
  fireEvent.click(await view.findByText('Show my runs'));
  await view.findByText('1 / 2');
  press('run3');
  expect(asked[0]).toContain('Quest run3.');
  fireEvent.click(view.getByText('Delete all'));
  expect(asked[1]).toContain('all 21 of your uploads');
  expect(deleted).toEqual([]);

  answer=true;press('run3');
  await view.findByText('Could not finish deleting. The list shows what is still on the website.');
  expect(view.getByLabelText('Delete Quest run3. upload')).toBeTruthy();

  fireEvent.click(view.getByText('Next'));
  await view.findByText('2 / 2');
  status=200;press('run20');
  // The second page is now empty, so the first one is shown.
  await view.findByText('Your uploads (20)');
  await view.findByText('Quest run20. upload deleted.');
  expect(view.queryByText('Next')).toBeNull();

  // The server failed after removing the run: the refreshed list no longer shows it.
  status=503;partial=true;press('run4');
  await view.findByText('Your uploads (19)');
  await view.findByText(/Could not finish deleting/);
  expect(view.queryByLabelText('Delete Quest run4. upload')).toBeNull();

  // Deleted, but the list cannot be refreshed: no old rows stay on screen.
  status=200;partial=false;offline=true;press('run5');
  await view.findByText(/Deleted, but the list could not be refreshed/);
  expect(view.queryByLabelText('Delete Quest run6. upload')).toBeNull();
  offline=false;fireEvent.click(view.getByText('Show my runs'));
  await view.findByText('Your uploads (18)');

  fireEvent.click(view.getByText('Delete all'));
  await view.findByText('No recordings uploaded.');
  await view.findByText('All uploads deleted.');
  expect(view.queryByText('Delete all')).toBeNull();
  expect(asked).toHaveLength(7);
  expect(deleted).toEqual(['/api/auth/history/run3','/api/auth/history/run20',
    '/api/auth/history/run4','/api/auth/history/run5','/api/auth/history']);
});
