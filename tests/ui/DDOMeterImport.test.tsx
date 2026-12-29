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

it.each(['DDOMeter', 'Unbalanced'])('keeps the editor intact until a %s draft is accepted', async (name) => {
  const view = render(<ImportBuildButton />);
  const input = view.getByLabelText('Import .DDOBuild file');
  const xml = `<DDOBuilderCharacterData><Character><Life><Name>Test draft</Name><Build><Notes>${name} draft. Check gear.</Notes></Build></Life></Character></DDOBuilderCharacterData>`;
  const select = () => fireEvent.change(input, { target: { files: [new File([xml], 'test.DDOBuild')] } });
  select();
  fireEvent.click(await view.findByText('Cancel'));
  await waitFor(() => expect(view.queryByText('Import draft')).toBeNull());
  expect(useBuildStore.getState().build).toBe(original);
  select();
  fireEvent.click(await view.findByText('Import draft'));
  expect(useBuildStore.getState().build.name).toBe('Test draft');
});

const life = (name: string, body = '<Build><LevelTraining><Class>Fighter</Class></LevelTraining><LevelTraining><Class>Epic</Class></LevelTraining></Build>') =>
  `<Life><Name>${name}</Name><Alignment>True Neutral</Alignment>${body}</Life>`;
const file = (body: string) => `<DDOBuilderCharacterData><Character>${body}</Character></DDOBuilderCharacterData>`;
function importText(text: string) {
  const view = render(<ImportBuildButton />);
  fireEvent.change(view.getByLabelText('Import .DDOBuild file'), { target: { files: [new File([text], 'mine.DDOBuild')] } });
  return view;
}

it('says which life was loaded and does not warn about epic levels', async () => {
  const view = importText(file(`<ActiveLifeIndex>1</ActiveLifeIndex><ActiveBuildIndex>0</ActiveBuildIndex>${life('Old')}${life('Current')}`));
  await view.findByText('Imported "Current".');
  fireEvent.click(view.getByText('Details'));
  view.getByText('Loaded life 2 of 2 ("Current"), build 1 of 1.');
  view.getByText('Includes 1 epic and legendary levels.');
  fireEvent.click(view.getByLabelText('Dismiss import message'));
  expect(view.queryByText('Details')).toBeNull();
});

it.each(['7', '-1'])('warns when the selected life %s is gone', async index => {
  const view = importText(file(`<ActiveLifeIndex>${index}</ActiveLifeIndex><ActiveBuildIndex>0</ActiveBuildIndex>${life('Old')}`));
  await view.findByText('Imported with 1 warning.');
  fireEvent.click(view.getByText('Details'));
  view.getByText(/The life selected in this file no longer exists/);
});

it.each([
  ['', /file is empty/],
  ['<Other/>', /has no character/],
  [file(''), /has no lives/],
  [file(life('Empty', '')), /has no builds/],
])('explains why a file cannot be imported', async (text, reason) => {
  const view = importText(text);
  await view.findByText(reason);
  expect(useBuildStore.getState().build).toBe(original);
});
