// Keep the upload parser's class-skill costs in sync with browser imports.
import { readFileSync, writeFileSync } from 'node:fs';
import { SaxesParser } from 'saxes';
const rows = {};
for (const file of JSON.parse(readFileSync('public/data/classes.json','utf8').trim())) {
  const parser = new SaxesParser();
  let depth=0, text='', name='';
  const skills=[];
  parser.on('opentag',()=>{depth++;text='';});
  parser.on('text',s=>{text+=s;});
  parser.on('closetag',tag=>{
    if(depth===3 && tag.name==='Name')name=text.trim();
    if(depth===3 && tag.name==='ClassSkill')skills.push(text.trim());
    depth--;
  });
  parser.write(readFileSync('public/data/Classes/'+file,'utf8')).close();
  if(!name)throw Error('Missing class name in '+file);
  rows[name]=skills;
}
writeFileSync('worker/class-skills.json',JSON.stringify(rows,null,2)+'\n');
