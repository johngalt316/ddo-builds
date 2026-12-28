// @vitest-environment happy-dom
import {it,expect} from 'vitest';
import {readFileSync} from 'node:fs';
import {parseClassXml} from '@/utils/ddoXmlParser';
import {postHeroicChoices} from '@/utils/featSlots';
import {LIVE_LEVEL_CAP} from '@/utils/validation';
import {render,fireEvent,cleanup} from '@testing-library/react';
import {useBuildStore} from '@/store/buildStore';
import {useGameDataStore} from '@/store/gameDataStore';
import {ClassSelector} from '@/components/build/ClassSelector';
import {FeatsTab} from '@/components/build/FeatsTab';
it('grants exactly one Epic Feat from 34 to 36 and stops the live selector at 36',()=>{
  const classes=['Epic','Legendary'].map(n=>parseClassXml(readFileSync('public/data/Classes/'+n+'.class.xml','utf8'))!);
  const a=postHeroicChoices(34,classes),b=postHeroicChoices(35,classes),c=postHeroicChoices(LIVE_LEVEL_CAP,classes);
  expect(a).toEqual(b);
  expect(c.get('Epic Feat')).toEqual([21,24,27,30,33,36]);
  expect(c.get('Epic Destiny Feat')).toEqual(a.get('Epic Destiny Feat'));
  useGameDataStore.setState({classes});
  useBuildStore.getState().setTotalLevels(35);
  const v=render(<><ClassSelector/><FeatsTab/></>);
  const plus=v.getByLabelText('Increase epic levels') as HTMLButtonElement;
  fireEvent.click(plus);
  expect(plus.disabled).toBe(true);
  expect(v.getByText(/Live level cap 36/)).toBeTruthy();
  expect(v.getByText(/Epic Feat · Lv .*36/)).toBeTruthy();
  cleanup();
});
