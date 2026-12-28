// @vitest-environment happy-dom
import { afterEach, expect, it } from 'vitest';
import { cleanup, fireEvent, render, waitFor } from '@testing-library/react';
import { ImportBuildButton } from '@/components/build/ImportBuildButton';
import { useBuildStore } from '@/store/buildStore';

const original = useBuildStore.getState().build;
afterEach(() => {
  cleanup();
  useBuildStore.setState({ build: original });
});

it('keeps the current editor intact until a meter draft is accepted', async () => {
  const view = render(<ImportBuildButton />);
  const input = view.getByLabelText('Import .DDOBuild file');
  const xml = '<DDOBuilderCharacterData><Character><Life><Name>Test draft</Name><Build><Notes>DDOMeter draft. Check gear.</Notes></Build></Life></Character></DDOBuilderCharacterData>';
  const select = () => fireEvent.change(input, { target: { files: [new File([xml], 'test.DDOBuild')] } });
  select();
  fireEvent.click(await view.findByText('Cancel'));
  await waitFor(() => expect(view.queryByText('Import draft')).toBeNull());
  expect(useBuildStore.getState().build).toBe(original);
  select();
  fireEvent.click(await view.findByText('Import draft'));
  expect(useBuildStore.getState().build.name).toBe('Test draft');
});
