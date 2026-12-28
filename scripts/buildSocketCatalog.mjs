// Shared by manual imports and Worker uploads. Keep the lookup small.
import { readFileSync, writeFileSync } from 'node:fs';
import { SaxesParser } from 'saxes';
const filigrees=[],augments=[];
for(const [index,folder,kind] of [['filigreeSets','FiligreeSets','Filigree'],['augments','Augments','Augment']]){
  for(const file of JSON.parse(readFileSync('public/data/'+index+'.json','utf8').trim())){
    const parser=new SaxesParser();
    let depth=0,row,text='';
    parser.on('opentag',tag=>{
      depth++;text='';
      if(depth===2 && tag.name===kind) row={name:'',types:[],tiers:[]};
    });
    parser.on('text',s=>{text+=s;});
    parser.on('closetag',tag=>{
      const value=text.trim();
      if(row && depth===3){
        if(tag.name==='Name')row.name=value;
        if(tag.name==='Type')row.types.push(value);
        if(tag.name==='LevelValue')row.tiers=value.split(/[,\s]+/);
      }
      if(row && depth===2){
        if(row.name && kind==='Filigree')filigrees.push(row.name);
        if(row.name && kind==='Augment' && row.types.length)augments.push(row);
        row=null;
      }
      depth--;
    });
    parser.write(readFileSync('public/data/'+folder+'/'+file,'utf8')).close();
  }
}
writeFileSync('src/utils/socketCatalog.json',JSON.stringify({filigrees:[...new Set(filigrees)],augments})+'\n');
