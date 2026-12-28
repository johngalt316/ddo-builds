// @vitest-environment happy-dom
import { afterEach, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render } from '@testing-library/react';
import { LimitLinks } from '@/pages/LimitLinks';

const code='a'.repeat(64);
const token='b'.repeat(64);
afterEach(()=>{cleanup(); vi.unstubAllGlobals();window.history.replaceState(null,'','/');});
it('requires an explicit review and confirmation before spending a link',async()=>{
  window.history.replaceState(null,'','/upload-limit#'+code);
  const request=vi.fn()
    .mockResolvedValueOnce(Response.json({dailyLimit:5,quota:{dailyLimit:1},expiresAt:1800000000}))
    .mockResolvedValueOnce(Response.json({dailyLimit:5,remaining:4}));
  vi.stubGlobal('fetch',request);
  const view=render(<LimitLinks/>);
  expect(request).not.toHaveBeenCalled();
  fireEvent.change(view.getByLabelText('DDOBuilds pilot access token'),{target:{value:token}});
  fireEvent.click(view.getByText('Review invitation'));
  const apply=await view.findByText('Apply higher limit');
  expect(request.mock.calls[0]![0]).toBe('/api/runs/limit-links/preview');
  expect(request).toHaveBeenCalledTimes(1);
  fireEvent.click(apply);
  expect(await view.findByText(/Uploads remaining today/)).toBeTruthy();
  expect(request.mock.calls[1]![0]).toBe('/api/runs/limit-links/redeem');
  expect(window.location.hash).toBe('');
});
it('generates a private invitation using the admin-selected limit',async()=>{
  const request=vi.fn()
    .mockResolvedValueOnce(Response.json({links:[]}))
    .mockResolvedValueOnce(Response.json({id:'123',code}))
    .mockResolvedValueOnce(Response.json({links:[]}));
  vi.stubGlobal('fetch',request);
  const view=render(<LimitLinks admin/>);
  fireEvent.change(view.getByLabelText('DDOBuilds pilot access token'),{target:{value:token}});
  fireEvent.click(view.getByText('Manage links'));
  fireEvent.change(await view.findByLabelText('Uploads per day'),{target:{value:'12'}});
  fireEvent.click(view.getByText('Create link'));
  expect(await view.findByDisplayValue(window.location.origin+'/upload-limit#'+code)).toBeTruthy();
  expect(JSON.parse(request.mock.calls[1]![1].body)).toEqual({dailyLimit:12,days:7});
});