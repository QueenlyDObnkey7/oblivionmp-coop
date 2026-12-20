// Optional headless integration test. Requires Playwright and Chromium or PW_CHANNEL=msedge.
import {createRequire} from 'node:module';
import {spawn} from 'node:child_process';
import {once} from 'node:events';
import {mkdtempSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import assert from 'node:assert/strict';
const {chromium}=createRequire(import.meta.url)('playwright');
const temp=mkdtempSync(join(tmpdir(),'coop-ui-'));
const child=spawn(process.execPath,['preview.mjs'],{
  env:{...process.env,PORT:'0',COOP_PREVIEW_STORE:join(temp,'catalog.json')},stdio:['ignore','pipe','inherit']
});
let browser;
try {
  const [bytes]=await once(child.stdout,'data');
  const url=String(bytes).trim().split(' ').at(-1);
  browser=await chromium.launch({headless:true,channel:process.env.PW_CHANNEL});
  const page=await browser.newPage({viewport:{width:1280,height:800},reducedMotion:'reduce'});
  page.setDefaultTimeout(5000);
  const errors=[];
  page.on('pageerror',e=>errors.push(e.message));
  const click=id=>page.locator('#'+id).click();
  const shown=id=>page.locator('#'+id).waitFor({state:'visible'});
  await page.goto(url);
  await page.keyboard.press('Enter');
  await page.getByText(/No saved campaigns/).waitFor();
  await click('new');
  await page.fill('#name','The Kvatch Company');
  await page.selectOption('#privacy','private');
  await page.click('#new-room button:not([type=button])');
  await shown('mark');
  assert.match(await page.innerText('#room-invite'),/[0-9A-F]{24}/);
  await click('mark');
  await page.getByText(/Camp saved/).waitFor();
  await click('mark');
  await shown('replace');
  await page.keyboard.press('Escape');
  assert.equal(await page.isVisible('#replace'),false);
  await click('leave');
  await shown('new');
  await page.getByRole('button',{name:'Resume Campaign'}).click();
  await shown('return');
  assert.equal(await page.locator('#recent li').count(),3);
  if(process.env.COOP_SCREENSHOT) {
    // Do not retain disposable preview codes in the demonstration image.
    await page.locator('#room-invite').evaluate(n=>n.textContent='Private campaign  ·  Sample invite');
    await page.screenshot({path:process.env.COOP_SCREENSHOT,fullPage:true});
  }
  await click('return');
  await page.getByText(/You can return here the next time/).waitFor();
  await shown('mark');
  assert.equal(await page.isVisible('#return'),false);
  await page.setViewportSize({width:375,height:812});
  assert.equal(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth),true);
  await click('leave');
  await shown('new');
  console.log('PASS preview: Enter, private lobby, mark, cancel move, leave, resume, one trip, narrow view.');

  // Simulate CEF over the actual page. No test bridge is shipped in the mod.
  await page.addInitScript(()=>{
    const room={id:'x',name:'Test Company',ticket:'one',capacity:3,member:true,active:1};
    const state=window.testGame={current:null,ready:false,closing:0,leaving:false,canReturn:false};
    window.readym={
      onCampaignReply(cb){state.reply=cb;},onCampaignFocus(cb){state.focus=cb;},
      sendCampaignPageReady(){state.focus(true);},
      sendCampaignEntered(){state.closing++;},sendCampaignDismiss(){state.dismissed=true;},
      sendCampaignRequest(id,action,payload){
        let data;
        if(action==='rooms') data={rooms:[room],current:state.current};
        else if(action==='resume') data=state.current=room;
        else {
          if(JSON.parse(payload).ticket!==room.ticket) throw new Error('Missing ticket');
          if(action==='arrival') {
            state.polled=true;
            data=state.leaving ? {leaving:true,left:!state.current} :
              {ready:state.ready,present:1,recent:['Imperial Prison'],camp:'Anvil',canReturn:state.canReturn};
          } else if(action==='leave') {state.leaving=true;data={leaving:true};}
          else throw new Error(action);
        }
        setTimeout(()=>state.reply(id,true,JSON.stringify(data)),10);
      }
    };
  });
  await page.reload();
  await click('continue');
  await page.getByRole('button',{name:'Resume Campaign'}).click();
  await page.waitForFunction(()=>testGame.polled);
  assert.equal(await page.isVisible('#leave'),false);
  assert.equal(await page.evaluate(()=>testGame.closing),0);
  await page.evaluate(()=>testGame.ready=true);
  await page.waitForFunction(()=>testGame.closing===1);
  await page.evaluate(()=>{testGame.canReturn=true;testGame.focus(true);});
  await shown('return');
  await click('leave');
  await page.waitForFunction(()=>testGame.leaving);
  assert.equal(await page.isVisible('#new'),false);
  await page.keyboard.press('Escape');
  await page.waitForFunction(()=>testGame.dismissed);
  await page.evaluate(()=>{testGame.current=null;testGame.focus(true);});
  await shown('new');
  assert.deepEqual(errors,[]);
  console.log('PASS mock CEF: loading gate, confirmed close, Alt+L re-focus, delayed leave, Esc and reopen.');
} finally {
  await browser?.close();
  if(child.exitCode===null){ child.kill(); await once(child,'exit'); }
  rmSync(temp,{recursive:true,force:true});
}
