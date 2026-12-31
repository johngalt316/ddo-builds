import { expect, it } from 'vitest';
import { handleMaps } from '../worker/maps';

const asked:string[]=[];
const files={get:async(key:string)=>{asked.push(key);return key.includes('missing')?null:{body:'data',httpEtag:'"1"'};}} as unknown as R2Bucket;
const ask=(path:string,method='GET',bucket:R2Bucket|null=files)=>{
  const url=new URL('https://site.test/api/maps/'+path);return handleMaps(new Request(url,{method}),bucket??undefined,url);
};
it('serves maps and nothing else from storage',async()=>{
  const map=await ask('the-pit-80215802.json.gz');
  expect([map.status,map.headers.get('content-type'),map.headers.get('content-encoding')]).toEqual([200,'application/gzip',null]);
  expect((await ask('index.json')).status).toBe(200);
  expect(asked).toEqual(['maps/the-pit-80215802.json.gz','maps/index.json']);
  for(const path of ['..%2Freplays%2Fa%2F0','replays/x','other.json','missing-80215802.json'])expect((await ask(path)).status).toBe(404);
  expect(asked.length).toBe(2);
  expect((await ask('missing-80215802.json.gz')).status).toBe(404);
  expect((await ask('index.json','DELETE')).status).toBe(404);
  expect((await ask('index.json','GET',null)).status).toBe(404);
});
