import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

export async function librarySmoke(page, base, prior) {
  const url = base + '__studio/';
  const response = await page.request.get(url + 'index.json');
  const index = await response.json();
  if (!index.characters.some((c) => c.portrait)) return;
  for (const path of [
    'studio.local.json',
    'assets/bindings.json',
    'assets/SCO/meshes/unknown.glb',
    '%2e%2e%2fbindings.json',
  ]) {
    assert.equal((await page.request.get(url + path)).status(), 404);
  }
  assert.equal((await page.request.post(url + 'index.json')).status(), 405);
  assert.equal(
    (await page.request.get(url + 'index.json', { headers: { Origin: 'https://example.org' } })).status(),
    403,
  );
  const button = (name) => page.getByRole('button', { name, exact: true });
  const picker = button('选择角色包');
  const moves = page.getByLabel('搜索招式');
  const field = (name) => page.getByRole('spinbutton', { name, exact: true });
  const assign = page.getByRole('button', { name: /指派当前动作到/ });
  const wait = async () => {
    await page.waitForSelector('.waiting', { state: 'hidden' });
    await page.waitForSelector('.moveRow.selected');
  };
  const change = async (code) => {
    await picker.click();
    await page.getByLabel('搜索角色').fill(code);
    await page
      .locator('.rosterGrid button')
      .filter({ hasText: code + ' ·' })
      .first()
      .click();
    await page.locator('.fighter small').filter({ hasText: code }).waitFor();
    await wait();
  };
  await page.setViewportSize({ width: 1580, height: 960 });
  await picker.click();
  assert.equal(await page.locator('.rosterGrid button').count(), index.characters.length);
  await page.waitForFunction(() => [...document.querySelectorAll('dialog img')].every((n) => n.complete));
  await page.screenshot({ path: 'work/preview-roster.png' });
  await button('关闭选角').click();
  if (index.characters.some((c) => c.code === 'JAD') && prior.charCode !== 'JAD') {
    await change('JAD');
    await page.waitForSelector('.refCanvas canvas');
    await page.locator('.editorTabs button').last().filter({ hasText: '0' }).waitFor();
    await moves.fill('←2124');
    const row = page.locator('.moveRow .take').first();
    assert.equal(await row.count(), 1);
    await row.click();
    await wait();
    await button('暂停').click();
    await field('当前帧').fill('18');
    await field('当前帧').press('Enter');
    await button('裁切起点设为当前帧').click();
    assert.equal(await field('裁切起点').inputValue(), '18');
    await button('撤销').click();
    assert.equal(await field('裁切起点').inputValue(), '0');
    await button('重做').click();
    assert.equal(await field('裁切起点').inputValue(), '18');
    const handle = await page.locator('.pin.trimStart').boundingBox();
    await page.mouse.move(handle.x + 6, handle.y + 8);
    await page.mouse.down();
    await page.mouse.move(handle.x + 102, handle.y + 8, { steps: 4 });
    await page.mouse.up();
    assert(Number(await field('裁切起点').inputValue()) > 18);
    await button('撤销').click();
    assert.equal(await field('裁切起点').inputValue(), '18');
    await button('在当前帧加变速段').click();
    await page.getByLabel('变速倍率').fill('0.75');
    await page.getByLabel('变速倍率').press('Enter');
    await page.locator('.moveRow .star').first().click();
    await button('清除搜索').click();
    await button('只看收藏').click();
    assert.equal(await page.locator('.moveRow').count(), 1);
    await button('只看收藏').click();
    await assign.click();
    await page.screenshot({ path: 'work/preview-timing.png' });
    await page.getByLabel('目标槽位').selectOption('normal2');
    await moves.fill('Staff Spin');
    await row.click();
    await wait();
    await button('挂载').click();
    assert.match(await page.getByLabel('主武器模型').inputValue(), /^JAD_GEAR_C_/);
    await assign.click();
    await page.getByRole('button', { name: /^槽位/ }).click();
    await button('播普攻连段').click();
    await page.waitForSelector('.chainBanner');
    assert.equal(await page.locator('.cutLane>div').count(), 2);
    const total = await page.getByLabel('时间轴', { exact: true }).getAttribute('max');
    await page.locator('header .primary').click();
    const render = page.waitForEvent('download');
    await page.locator('.saveMenu button').filter({ hasText: '调速连段' }).filter({ hasText: 'JSON' }).click();
    const combo = JSON.parse(await readFile(await (await render).path(), 'utf8'));
    assert.equal(combo.format, 'cerim.motion/1');
    assert.equal(combo.clip.tracks.length, 22);
    assert(Math.abs(combo.clip.duration - Number(total)) < 0.001);
    await button('停止串播').click();
    await button('调帧').click();
    await moves.fill('');
    await page.waitForSelector('.moveRow.selected');
    await button('俯视角').click();
    await page.screenshot({ path: 'work/preview-library.png' });
    await change(prior.charCode);
    await page.locator('.editorTabs button').last().filter({ hasText: '1' }).waitFor();
    await change('JAD');
    await page.locator('.editorTabs button').last().filter({ hasText: '2' }).waitFor();
    assert.equal(await field('裁切起点').inputValue(), '18');
    await page.getByRole('button', { name: /^槽位/ }).click();
    const pending = page.waitForEvent('download');
    await button('导出蓝图 JSON').click();
    const data = JSON.parse(await readFile(await (await pending).path(), 'utf8'));
    assert.equal(data.charCode, 'JAD');
    assert.equal(data.slots.normal1.timeScaleRegions[0].scale, 0.75);
    assert.equal(data.slots.normal2.primaryWeapon.gearId.startsWith('JAD_'), true);
    page.once('dialog', (d) => d.accept());
    await page
      .locator('input[type=file]')
      .setInputFiles({
        name: 'roundtrip.json',
        mimeType: 'application/json',
        buffer: Buffer.from(JSON.stringify(prior)),
      });
    await page.locator('.fighter small').filter({ hasText: prior.charCode }).waitFor();
    await wait();
    await button('调帧').click();
  }
  for (const [width, height] of [
    [1440, 900],
    [1024, 768],
    [390, 844],
  ]) {
    await page.setViewportSize({ width, height });
    await page.waitForSelector('.canvas canvas');
    assert.equal(await page.evaluate(() => document.documentElement.scrollWidth), width);
    assert(
      await page.evaluate(() => {
        const rail = document.querySelector('.rail').getBoundingClientRect();
        const footer = document.querySelector('footer').getBoundingClientRect();
        const list = document.querySelector('.collection').getBoundingClientRect();
        return rail.bottom <= footer.bottom && (list.bottom <= footer.top + 1 || list.top >= footer.bottom - 1);
      }),
      'timeline overlaps the library at ' + width,
    );
    if (width === 390) await page.screenshot({ path: 'work/preview-compact.png' });
  }
  await page.setViewportSize({ width: 1180, height: 820 });
  // The standalone launcher deep-links to the editor and restores the last
  // assigned slot. A missing archive must still leave the original studio usable.
  await page.goto(base + '?workshop=1');
  await page.waitForSelector('.moveRow.selected');
  await page.waitForSelector('.refCanvas canvas');
  await page.locator('.editorTabs button').last().filter({ hasText: '1' }).waitFor();
  assert.equal(await button('武器工坊').getAttribute('aria-pressed'), 'true');
  await page.screenshot({ path: 'work/preview-direct.png' });
  const empty = await page.context().newPage();
  await empty.route(/\/(?:__studio|mk11)\/index\.json$/, (route) => route.fulfill({ status: 404 }));
  await empty.goto(base + '?workshop=1');
  await empty.waitForSelector('.collection.emptyLibrary');
  await empty.getByRole('button', { name: '动作', exact: true }).click();
  await empty.waitForSelector('.library .take');
  await empty.close();
  if (process.env.STUDIO_SMOKE_ROSTER === '1') {
    // Exercise a real selection and two live WebGL canvases for every local
    // archive entry, including the late-loading references and disposal path.
    for (const c of index.characters.filter((c) => c.portrait)) {
      await change(c.code);
      await page.waitForSelector('.refCanvas canvas');
      await page.waitForSelector('.refEmpty', { state: 'hidden' });
      assert.equal(await page.locator('.moveRow').count(), c.moveCount);
      assert.equal(await page.locator('.view canvas').count(), 2);
      assert.equal(await page.locator('.message').count(), 0);
      console.log('PASS · preview', c.code, c.moveCount);
    }
  }
  console.log(
    'PASS · library routes / chooser / command search / retiming / per-character slots / import / responsive layout',
  );
}
