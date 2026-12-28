import { Window } from 'happy-dom'
import assert from 'node:assert/strict'
import { readFileSync, writeFileSync } from 'node:fs'
import { runInNewContext } from 'node:vm'

const html = readFileSync(new URL('../Review.html', import.meta.url), 'utf8')
function launch(page) {
  const window = new Window({ settings: { disableJavaScriptEvaluation: true } })
  const { document } = window
  document.write(page.split('<script>')[0])
  const source = page.split('<script>')[1].split('</script>')[0]
  return runInNewContext(source + '\n;({add,readReport,parseLog,summary,byId,display,compare})', {document})
}
const ui = launch(html)
const report = {schema:'ddobuilds.target.v1', fights:[{seconds:1,hpLoss:278}]}
ui.add(ui.readReport(report,'Test'))
const input = text => { ui.byId('log').value=text; ui.compare(); return ui.summary() }
const lines = '(Combat): You hit Test Dummy for 251 points of slash damage.\n(Combat): You hit Test Dummy for 27 points of fire damage.'
const result = input(lines)
assert.equal(result.damageFromSuppliedLines.fire,27)
assert.equal(result.damageFromSuppliedLines.slash,251)
assert(!JSON.stringify(result).includes('Dummy'))
assert.equal(input(lines.replace('251','151')).damageFromSuppliedLines,undefined)
assert.equal(input(lines.replace('Test Dummy','Other')).damageFromSuppliedLines,undefined)
assert.equal(input(lines+'\nA monster hits you for 10').damageFromSuppliedLines,undefined)
assert.equal(input('139 slash\n139 slash').damageFromSuppliedLines.slash,278)
assert.equal(ui.parseLog('You hit Beast for 1,900 points of fire damage.').total,1900)
assert.equal(ui.parseLog('You hit Beast for 1,90 points of fire damage.').total,0)
assert.throws(()=>ui.readReport({},'bad'))
console.log('PASS component parsing, repeated lines, mismatches, target filtering and minimal export')

// Optional local replay. Only derived timeline rows and the supplied breakdown enter the review.
if(process.argv.length===4){
  const items = process.argv.slice(2).map((file,index)=>{
    const raw=JSON.parse(readFileSync(file,'utf8'))
    const trace=ui.readReport(raw,'Dummy '+(index+1))[0]
    assert.equal(trace.loss,index===0?945:278)
    assert.equal(trace.signals,index===0?7:1)
    assert(trace.rows.every(r=>r[1]==='Self · Two-handed melee'))
    return trace
  })
  items[1].lines='251 slash\n27 fire'
  items[1].label='Single swing / Player-supplied damage types'
  items[0].label='Seven swings / Training dummy'
  const json=JSON.stringify(items.reverse()).replaceAll('<','\\u003c')
  const page=html.replace('// LOCAL_EXAMPLE',()=> 'add('+json+')')
  const example=launch(page)
  assert.equal(example.summary().damageFromSuppliedLines.slash,251)
  assert.equal(example.byId('hits').children.length,1)
  assert.equal(example.byId('hits').textContent.includes('282 ms'),true)
  example.byId('pick').selectedIndex=1
  example.display()
  assert.equal(example.byId('hits').children.length,7)
  assert.equal(example.summary().hpLoss,945)
  assert.equal(example.summary().damageFromSuppliedLines,undefined)
  writeFileSync(new URL('../dist/Dummy-review.html',import.meta.url),page)
  console.log('PASS both training dummy recordings and report selection')
}
