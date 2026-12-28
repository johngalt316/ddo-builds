import { SaxesParser } from 'saxes';
import { parseCharacter, type BuildElement, type GearDetail } from '../src/utils/ddoBuildModel';
import { nameToId, skillNameToId } from '../src/utils/classAdapter';
import skills from './class-skills.json';

const classSkillsByClassId=Object.fromEntries(Object.entries(skills)
  .map(([name,list])=>[nameToId(name),list.map(skillNameToId)]));
interface Node extends BuildElement {childNodes:Node[];textContent:string}

// Accept only the meter's single-life, single-build XML. Reject external
// entities and limit depth and node count before running the shared importer.
export function readSnapshot(xml:string,level:number,gearDetails?:GearDetail[]){
  const root:Node={nodeType:1,tagName:'',childNodes:[],textContent:''};
  const stack=[root];
  let elements=0;
  try {
    const parser=new SaxesParser();
    parser.on('doctype',()=>{throw Error()});
    parser.on('opentag',tag=>{
      if(++elements>16000 || stack.length>32)throw Error();
      const node:Node={nodeType:1,tagName:tag.name,textContent:'',childNodes:[]};
      stack.at(-1)!.childNodes.push(node);
      stack.push(node);
    });
    const text=(s:string)=>{stack.at(-1)!.textContent+=s};
    parser.on('text',text);
    parser.on('cdata',text);
    parser.on('closetag',()=>{stack.pop()});
    parser.write(xml).close();
    function one(parent:Node,tag:string){
      const nodes=parent.childNodes.filter(node=>node.tagName===tag);
      if(nodes.length!==1)throw Error();
      return nodes[0]!;
    }
    const character=one(one(root,'DDOBuilderCharacterData'),'Character');
    const life=one(character,'Life'), build=one(life,'Build');
    if(!one(life,'Name').textContent.trim() || !one(build,'Class1').textContent.trim() ||
       one(build,'Level').textContent!==String(level))return null;
    return parseCharacter(character,{classSkillsByClassId,gearDetails})?.build??null;
  }catch{return null;}
}
