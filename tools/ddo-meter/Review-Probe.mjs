// Node 24. No network requests and no writes to the source recording.
import {readFileSync,readdirSync} from 'node:fs';
import {join,basename} from 'node:path';
import {parseArgs} from 'node:util';

const {positionals,values}=parseArgs({allowPositionals:true,options:{
  trial:{type:'string'},json:{type:'boolean'},timeline:{type:'boolean'},help:{type:'boolean'}
}});
if(values.help){
  console.log('node Review-Probe.mjs [probe.jsonl | trace.json] [--trial 1] [--timeline] [--json]');
  process.exit(0);
}
const folder=join(process.env.LOCALAPPDATA??'', 'DdoMeter','Probes');
const name=positionals[0]??join(folder,readdirSync(folder).filter(f=>/^probe-.*\.jsonl$/.test(f)).sort().at(-1)??'');
const raw=readFileSync(name,'utf8').replace(/^\uFEFF/,'');
const legacy=!name.endsWith('.jsonl');
const warnings=[];
let head,events;
if(legacy){
  const file=JSON.parse(raw);
  if(file.schema!=='ddobuilds.target.v1'||!Array.isArray(file.events))throw Error('Expected a local Unbalanced diagnostic trace.');
  head=file;
  events=file.events.map((e,i)=>({...e,seq:i+1,us:e.ms*1000}));
  if(file.truncated||file.errors) warnings.push('Legacy trace reported errors or truncation.');
} else {
  const rows=raw.split(/\r?\n/);
  if(rows.at(-1)!==''){rows.pop();warnings.push('Incomplete final line skipped.');}else rows.pop();
  events=rows.map(line=>JSON.parse(line));
  head=events[0]?.data;
  if(head?.schema!=='ddobuilds.probe.v1')throw Error('Missing probe header.');
  if(events.at(-1).kind!=='end') warnings.push('Recording still open or interrupted.');
  else if(events.at(-1).data.truncated) warnings.push('Incomplete recording: '+events.at(-1).data.reason);
  if(events.some((e,i)=>e.seq!==i+1 || (i>0 && e.us<events[i-1].us)))warnings.push('Sequence gap or time reversal.');
}
let trial=0,focus='target',lastTrial=0;
const counts={},states={},timeline=[],changes=[],signals=[],losses=[],explicit=[],trials=new Set();
const entry=(e,fields)=>({seq:e.seq,ms:e.us/1000,trial,...fields});
for(const e of events){
  const d=e.data??{};
  if(e.kind==='mark'){trial=d.trial;lastTrial=e.us;}
  if(e.kind==='focus') focus=d.actor??'target';
  trials.add(trial);
  if(values.trial!==undefined && Number(values.trial)!==trial)continue;
  counts[e.kind]=(counts[e.kind]??0)+1;
  if(e.kind==='delivery' && d.errors)warnings.push(d.errors+' SDK read errors.');
  if(['zone','focus','mark','mapChange','hotbar','effect','express','absorption','hpGain','aboveCap','attackSample'].includes(e.kind)){
    const details=e.kind==='attackSample'?{reason:d.reason,target:d.target,fields:d.fields?.filter(f=>f.value!=null)}:d;
    timeline.push(entry(e,{kind:e.kind,...details}));
  }
  if(e.kind==='properties'){
    for(const change of d.changes){
      const row=entry(e,{kind:e.kind,actor:d.actor,scope:d.scope,baseline:d.baseline,...change});
      timeline.push(row);
      if(!d.baseline)changes.push(row);
    }
  }
  if(e.kind==='script'||e.kind==='scriptEnd'){
    const probe=d.damageProbe;
    if(probe)states[probe.state]=(states[probe.state]??0)+1;
    const signal=entry(e,{kind:e.kind,source:d.source,target:d.target,fx:d.fx,fxId:d.FxId,secondary:d.SecondaryFxId,state:probe?.state});
    if(e.kind==='script' && /^Combat_OnHit_Agent__/.test(d.fx) && !/Heal/.test(d.fx))signals.push(signal);
    if(probe || /hate|attack|damage|heal|spell|whirlwind/i.test(d.fx+' '+d.secondaryFx))timeline.push(signal);
    for(const [field,read] of Object.entries(probe?.checks??{})){
      for(const channel of ['direct','enumerated']){
        const value=read[channel]?.number??read[channel]?.scalar;
        if(value!=null)explicit.push({...signal,field,channel,value});
      }
    }
    if(probe?.errors?.length)counts.getterErrors=(counts.getterErrors??0)+probe.errors.length;
  }
  let actor,loss=0;
  if(e.kind==='vitals'){
    actor=d.actor;
    timeline.push(entry(e,{kind:e.kind,actor,before:d.previous,after:d.hp,max:d.max}));
    if(actor!=='self' && d.previous>0 && d.hp!=null && d.max>0 && d.previousMax===d.max &&
        d.previous<=d.max && d.hp<d.previous)loss=d.previous-Math.max(0,d.hp);
  } else if(legacy && e.kind==='hp'){actor=focus;loss=d.effectiveLoss;}
  else if(legacy && e.kind==='otherHp'){actor=d.target;loss=d.decrease;}
  if(loss>0){
    const ms=e.us/1000;
    const near=[];
    for(let i=signals.length-1;i>=0;i--){
      const s=signals[i];
      if(s.ms<ms-450 || s.ms<lastTrial/1000)break;
      if(s.target===actor)near.push(s.seq);
    }
    losses.push(entry(e,{actor,loss,nearbySignals:near.reverse()}));
  }
}
if(values.trial!==undefined && !trials.has(Number(values.trial)))throw Error('Unknown trial. Available: '+[...trials].join(', '));
const report={file:basename(name),gameBuild:head.gameBuild??null,meter:head.meterVersion,
  trials:[...trials],warnings,counts,states,explicit,losses,changedFields:[...new Set(changes.map(c=>c.field))],
  observedLoss:losses.reduce((sum,d)=>sum+d.loss,0),...(values.timeline?{timeline}:{})};
if(values.json)console.log(JSON.stringify(report,null,2));
else {
  console.log(report.file,'| DDO',report.gameBuild??'unknown','| meter',report.meter??'unknown');
  for(const warning of warnings)console.log('WARNING',warning);
  console.log('Trials',report.trials.join(', '),'| Hit signals',signals.length,'| HP decreases',losses.length,'| Observed loss',report.observedLoss);
  console.log('Damage probe collections',JSON.stringify(states),'| Explicit field reads',explicit.length);
  console.log('Changed fields',report.changedFields.join(', ')||'none');
  console.log('Nearby signals are timing candidates only. Field reads are not added to damage.');
  for(const d of losses)console.log('trial',d.trial,d.ms+'ms',d.actor,'lost',d.loss,'| preceding signal seq',d.nearbySignals.join(', ')||'none');
  for(const item of explicit)console.log('field',JSON.stringify(item));
  if(values.timeline)for(const row of timeline)console.log(JSON.stringify(row));
}
