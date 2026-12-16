// Exercise the actual Vite UI in a separate Chromium process. No game launch.
import { chromium } from 'playwright-core';
import { createServer } from 'vite';
import { resolve } from 'node:path';
import { readFile } from 'node:fs/promises';
import assert from 'node:assert/strict';
import { librarySmoke } from './librarySmoke.mjs';

const server=await createServer({ root:resolve('web'), configFile:resolve('vite.config.mjs'),
  server:{host:'127.0.0.1',port:5220,strictPort:false,hmr:false} });
let browser;
try {
  await server.listen();
  const base=server.resolvedUrls.local[0];
  browser=await chromium.launch({channel:'chrome',headless:true,args:['--enable-unsafe-swiftshader']});
  const context=await browser.newContext({viewport:{width:1180,height:820},acceptDownloads:true});
  const page=await context.newPage();
  const errors=[];
  page.on('pageerror',e=>{errors.push(e.message);console.error(e.stack);});
  page.setDefaultTimeout(18000);
  await page.goto(base);
  await page.waitForSelector('.take');
  await page.locator('.play').click();
  for(const file of ['studio.local.json','work/wardrobe.json','work/bindings.json']){
    const res=await page.request.get(base+'@fs/'+resolve(file).replaceAll('\\','/'));
    assert(!res.ok() || res.headers()['content-type']?.includes('text/html'),'Unexpected file access: '+file);
  }
  await page.screenshot({path:'work/preview.png'});
  await page.getByRole('button',{name:'校正',exact:true}).click();
  await page.getByLabel('X 轴').fill('12');
  assert.equal(await page.locator('.key').count(),1);
  for(const ext of ['JSON','GLB']){
    await page.locator('header .primary').click();
    const pending=page.waitForEvent('download');
    await page.locator('.saveMenu button').filter({hasText:ext}).click();
    const file=await pending;
    const bytes=await readFile(await file.path());
    if (ext==='JSON') assert.equal(JSON.parse(bytes).format,'cerim.motion/1');
    else assert.equal(bytes.subarray(0,4).toString(),'glTF');
  }
  await page.getByRole('button',{name:'动作',exact:true}).click();
  await page.getByRole('button',{name:'俯视角',exact:true}).click();
  await page.getByRole('button',{name:'网格',exact:true}).click();
  await page.getByRole('button',{name:'武器工坊',exact:true}).click();
  const hasMk11Pack = await page.getByRole('button',{name:'选择角色包'}).count();
  if (hasMk11Pack > 0) {
    await page.waitForSelector('.moveRow.selected');
    await page.locator('.library .take').first().click();
    await page.waitForSelector('.refTitle');
    await page.waitForSelector('.refCanvas canvas');
    await page.getByRole('button',{name:'暂停',exact:true}).click();
    await page.screenshot({ path: 'work/preview-workshop.png' });
    await page.getByRole('button',{name:/指派当前动作到/}).click();
    await page.getByRole('button',{name:/^槽位/}).click();
    const bpPending = page.waitForEvent('download');
    await page.getByRole('button',{name:'导出蓝图 JSON',exact:true}).click();
    const bpFile = await bpPending;
    const bpJson = JSON.parse(await readFile(await bpFile.path(),'utf8'));
    assert.equal(bpJson.format,'cerim.weapon-blueprint/1');
    assert(Object.keys(bpJson.slots).length >= 1);
    await page.screenshot({path:'work/preview-slots.png'});
    await librarySmoke(page,base,bpJson);
    console.log('PASS · weapon workshop E2E (movelist / 2D ref / camera / grid / slot assign / blueprint export)');
  }
  await page.getByRole('button',{name:'动作',exact:true}).click();
  if(process.argv[2]){
    const count=await page.locator('.take').count();
    await page.locator('input[type=file]').setInputFiles(process.argv.slice(2));
    await page.waitForFunction(prev=>document.querySelectorAll('.take').length>prev ||
      document.querySelector('.message'),count,{timeout:90000});
    assert.deepEqual(await page.locator('.message').allTextContents(),[]);
    assert.equal(await page.locator('.take').count(),count+1);
    console.log('PASS · imported clip');
  }
  assert.deepEqual(errors,[]);
  console.log('PASS · local UI / file boundaries / correction / JSON and GLB downloads');
}finally{
  await browser?.close();
  await server.close();
}
