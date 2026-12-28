import {expect,test} from 'vitest';
import {readSnapshot} from '../worker/build-snapshot';

test('raw equipment retains the original assignment and uses shared site patches',()=>{
  const xml=`<DDOBuilderCharacterData><Character><Life><Name>Test</Name><Build>
    <Level>34</Level><Class1>Druid</Class1><EquippedGear><Name>Standard</Name>
    <Helmet><Name>Example</Name><ItemAugment><Type>Yellow</Type></ItemAugment>
    <ItemAugment><Type>Colorless</Type></ItemAugment>
    <GameInsert><Kind>Augment</Kind><Name>Diamond of Strength +1</Name></GameInsert>
    <GameInsert><Kind>Augment</Kind><GameId>1879171762</GameId><Name>Topaz of Greater Evocation</Name></GameInsert>
    </Helmet>
    <Gloves><Name>Gloves</Name><ItemAugment><Type>Yellow</Type></ItemAugment>
    <GameInsert><Kind>Augment</Kind><GameId>1879173155</GameId><Name>Topaz of Feather Falling</Name></GameInsert></Gloves>
    <Ring1><Name>Ring</Name>
    <GameInsert><Kind>Effect</Kind><GameId>1879211647</GameId></GameInsert>
    <GameInsert><Kind>Effect</Kind><GameId>1879235943</GameId></GameInsert></Ring1>
    <Ring2><Name>Ring</Name>
    <GameInsert><Kind>Effect</Kind><GameId>1879211625</GameId></GameInsert>
    <GameInsert><Kind>Effect</Kind><GameId>1879278100</GameId></GameInsert></Ring2>
    <Cloak><Name>Cloak</Name><GameInsert><Kind>Effect</Kind><GameId>1879235944</GameId></GameInsert></Cloak>
    <MainHand><Name>Example weapon</Name><ItemAugment><Type>Red</Type></ItemAugment>
    <GameInsert><Kind>Augment</Kind><GameId>1879279131</GameId><Name>Ruby of Devotion 153</Name></GameInsert></MainHand>
    <Filigree><GameId>1879247698</GameId><Name>Frozen Wanderer: Physical Resistance Rating (Rare)</Name></Filigree>
    <Filigree><GameId>1879253696</GameId><Name>Crackshot Negotiator: Reflex (Rare)</Name><Rare/></Filigree>
    <ArtifactFiligree><GameId>1879250693</GameId><Name>Celerity/Vigilance: Wisdom</Name></ArtifactFiligree>
    </EquippedGear></Build></Life></Character></DDOBuilderCharacterData>`;
  const gear=readSnapshot(xml,34)?.gearSets?.[0];
  expect(gear?.items[0]?.augmentSlots).toEqual([
    {slotType:'Yellow',selectedAugment:'Topaz of Spell Focus: Evocation',selectedLevelIndex:1},
    {slotType:'Colorless',selectedAugment:'Diamond of Strength',selectedLevelIndex:0},
  ]);
  const bonuses=(slot:string)=>gear?.items.find(i=>i.slot===slot)?.augmentSlots;
  expect(bonuses('Ring1')).toEqual([
    {slotType:'Mythic',selectedAugment:'Mythic Power Boost',selectedValue:1},
    {slotType:'Reaper Ring',selectedAugment:'+3 Melee/Ranged and Spell Power'},
  ]);
  expect(bonuses('Ring2')).toEqual([
    {slotType:'Mythic',selectedAugment:'Mythic Power Boost',selectedValue:3},
    {slotType:'Reaper Ring',selectedAugment:'+5 Reaper Bonus to Melee / Ranged Power'},
  ]);
  expect(bonuses('Cloak')).toEqual([{slotType:'Reaper Cloak',selectedAugment:'+3 PRR'}]);
  expect(bonuses('Gloves')?.[0]?.selectedAugment).toBe('Topaz of Feather Fall');
  const glove=(source:string)=>readSnapshot(source,34)?.gearSets?.[0]?.items.find(i=>i.slot==='Gloves')?.augmentSlots?.[0];
  expect(glove(xml.replace('1879173155','1879173156'))?.selectedAugment).toBeUndefined();
  expect(glove(xml.replace('Topaz of Feather Falling','Topaz of Deathblock'))?.selectedAugment).toBe('Topaz of Deathblock');
  expect(gear?.filigrees?.[0]).toMatchObject({name:'Frozen Wanderer: +3 PRR',rare:true});
  expect(gear?.items.find(i=>i.slot==='MainHand')?.augmentSlots?.[0]).toMatchObject({selectedAugment:'Ruby of Positive Spell Power',selectedLevelIndex:8});
  expect(gear?.filigrees?.[1]).toMatchObject({name:'Crackshot Negotiator: +2 Reflex Saves',rare:true});
  expect(gear?.artifactFiligrees?.[0]?.name).toBe('Celerity/Vigilance +2 Wisdom');
});
