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
  // A command and its final raw clip must be distinct even when the latter
  // was previewed first. Check both real export paths and a backwards seek.
  if (index.characters.some((c) => c.code === 'SCO')) {
    if (prior.charCode !== 'SCO') await change('SCO');
    await button('调帧').click();
    await moves.fill('1,1,2');
    const choose112 = () => page.locator('.moveRow .take').first().click();
    await choose112();
    await page.locator('.partStrip button').nth(2).waitFor();
    await page.waitForSelector('.refCanvas canvas');
    const starts = await page.locator('.partStrip small').allTextContents();
    assert.deepEqual(starts, ['F0', 'F13', 'F30']);
    const axis = page.getByLabel('时间轴', { exact: true });
    const duration = Number(await axis.getAttribute('max'));
    for (const i of [2, 0, 1]) {
      await button('跳到第' + (i + 1) + '段').click();
      assert.equal(await field('当前帧').inputValue(), starts[i].slice(1));
      assert.equal(await page.locator('.partStrip [aria-current=true] small').textContent(), starts[i]);
      await page
        .locator('.tip span')
        .filter({ hasText: '第 ' + (i + 1) + ' / 3 段' })
        .waitFor();
      assert.equal(await page.locator('.refEmpty,.message').count(), 0);
    }
    await page.screenshot({ path: 'work/preview-kombo.png' });
    await button('跳到第1段').click();
    await button('播放').click();
    await page.waitForFunction(
      () =>
        Number(document.querySelector('.frameReadout input').value) > 65 &&
        document.querySelector('.tip span').textContent.includes('第 3 / 3 段'),
    );
    await button('暂停').click();
    for (const ext of ['JSON', 'GLB']) {
      await page.locator('header .primary').click();
      const download = page.waitForEvent('download');
      await page.locator('.saveMenu button').filter({ hasText: '整套连招' }).filter({ hasText: ext }).click();
      const bytes = await readFile(await (await download).path());
      if (ext === 'JSON') {
        const out = JSON.parse(bytes);
        assert(Math.abs(out.clip.duration - duration) < 0.0001);
        assert(out.clip.tracks.every((t) => t.times.length === Math.round(duration * 60) + 1));
      } else {
        const glb = JSON.parse(bytes.subarray(20, 20 + bytes.readUInt32LE(12)).toString());
        const sampler = glb.animations[0].samplers[0];
        assert(Math.abs(glb.accessors[sampler.input].max[0] - duration) < 0.0001);
      }
    }
    await page.getByRole('button', { name: /^全部动作/ }).click();
    await choose112();
    await wait();
    assert.equal(await page.locator('.partStrip').count(), 0);
    assert(Math.abs(Number(await axis.getAttribute('max')) + 30 / 60 - duration) < 0.001);
    await button('当前为单段原片 · 播放整套连招').click();
    await page.locator('.partStrip button').nth(2).waitFor();
    assert.equal(Number(await axis.getAttribute('max')), duration);
    await moves.fill('');
    const sco = await (await page.request.get(url + 'SCO/catalog.json')).json();
    const end = sco.moves.find((m) => m.moveListId === 'sco_attack1_1_2');
    const legacy = {
      ...prior,
      charCode: 'SCO',
      slots: {
        normal1: {
          ...prior.slots.normal1,
          sourceAnim: end.sourceAnim,
          clipId: end.id,
          moveListId: end.moveListId,
          trimStart: 0,
          trimEnd: end.duration,
          hitStart: 0.2,
          hitEnd: 0.4,
          cancelTime: 1,
          timeScaleRegions: [],
          edits: [],
        },
      },
    };
    const isolated = await page
      .context()
      .browser()
      .newPage({
        storageState: {
          cookies: [],
          origins: [
            {
              origin: new URL(base).origin,
              localStorage: [
                { name: 'cerim.workshop.character', value: 'SCO' },
                { name: 'cerim.workshop.blueprint.SCO', value: JSON.stringify(legacy) },
              ],
            },
          ],
        },
      });
    try {
      await isolated.goto(base + '?workshop=1');
      await isolated.locator('.partStrip button').nth(2).waitFor();
      assert.equal(Number(await isolated.locator('.frameScale input').getAttribute('max')), duration);
      assert.equal(await isolated.getByRole('spinbutton', { name: '命中起点', exact: true }).inputValue(), '42');
      if (index.characters.some((c) => c.code === 'JAX')) {
        await isolated.goto(base + '?workshop=1&move=jax_attack2_2_1_1_2_2');
        await isolated.locator('.partStrip button').nth(3).waitFor();
        await isolated.waitForSelector('.refCanvas canvas');
        assert.equal(await isolated.locator('.partRange').count(), 4);
      }
    } finally {
      await isolated.close();
    }
    if (prior.charCode !== 'SCO') await change(prior.charCode);
    console.log('PASS · three-part command / reference / seek / raw clip / full JSON and GLB');
  }
  if (index.characters.some((c) => c.code === 'JAD') && prior.charCode !== 'JAD') {
    await change('JAD');
    await page.waitForSelector('.refCanvas canvas');
    await page.locator('.editorTabs button').last().filter({ hasText: '0' }).waitFor();
    await moves.fill('←2124');
    const row = page.locator('.moveRow .take').first();
    assert.equal(await row.count(), 1);
    await row.click();
    await wait();
    assert.equal(await page.locator('.partStrip button').count(), 2);
    const commandEnd = await field('裁切终点').inputValue();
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
    if (process.env.STUDIO_SMOKE_ROSTER === '1') {
      assert.match(await page.getByLabel('主武器驱动方式').inputValue(), /^grip/);
      await button('暂停').click();
      for (const frame of [35, 18, 5, 80]) {
        await field('当前帧').fill(String(frame));
        await field('当前帧').press('Enter');
        await page.waitForSelector('.refCanvas canvas[data-gear^="JAD_GEAR_C_"]');
        await page.waitForSelector('.canvas canvas[data-gear^="JAD_GEAR_C_"]');
        const grip = frame === 18 || frame === 35 ? 'both' : 'right';
        for (const scope of ['.canvas', '.refCanvas']) {
          await page.waitForSelector(scope + ' canvas[data-grip="' + grip + '"]', { timeout: 5000 });
        }
        await page.screenshot({ path: 'work/grip-spin-' + frame + '.png' });
      }
      const selector = page.getByLabel('主武器模型');
      const nextModel = await selector.locator('option[value^="JAD_GEAR_C_"]').nth(1).getAttribute('value');
      await selector.selectOption(nextModel);
      assert.match(await page.getByLabel('主武器驱动方式').inputValue(), /^grip/);
      await page.getByLabel('主武器驱动方式').selectOption('leftHand');
      await button('按招式配装').click();
      assert.match(await page.getByLabel('主武器驱动方式').inputValue(), /^grip/);
    }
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
    assert.equal(await field('裁切终点').inputValue(), commandEnd);
    assert.equal(await page.locator('.partStrip button').count(), 2);
    await page.getByRole('button', { name: /^槽位/ }).click();
    const pending = page.waitForEvent('download');
    await button('导出蓝图 JSON').click();
    const data = JSON.parse(await readFile(await (await pending).path(), 'utf8'));
    assert.equal(data.charCode, 'JAD');
    assert.equal(data.slots.normal1.timeScaleRegions[0].scale, 0.75);
    assert.equal(data.slots.normal2.primaryWeapon.gearId.startsWith('JAD_'), true);
    page.once('dialog', (d) => d.accept());
    await page.locator('input[type=file]').setInputFiles({
      name: 'combo.json',
      mimeType: 'application/json',
      buffer: Buffer.from(JSON.stringify(data)),
    });
    await wait();
    assert.equal(await page.locator('.message').count(), 0);
    page.once('dialog', (d) => d.accept());
    await page.locator('input[type=file]').setInputFiles({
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
    const bothEquipped = async (code, count = 0) => {
      await page.waitForFunction(
        ({ code, count }) => {
          const gears = [...document.querySelectorAll('.view canvas')].map((v) => v.dataset.gear);
          return (
            gears.length === 2 &&
            gears[0]?.startsWith(code + '_') &&
            gears[0] === gears[1] &&
            (!count || gears[0].split(' ').length === count)
          );
        },
        { code, count },
      );
    };
    for (const c of index.characters.filter((c) => c.portrait)) {
      await change(c.code);
      await page.waitForSelector('.refCanvas canvas');
      await page.waitForSelector('.refEmpty', { state: 'hidden' });
      assert.equal(await page.locator('.moveRow').count(), c.moveCount);
      assert.equal(await page.locator('.view canvas').count(), 2);
      assert.equal(await page.locator('.message').count(), 0);
      const category = page.getByLabel('动作分类');
      if (await category.locator('option').filter({ hasText: '连段' }).count()) {
        await category.selectOption({ label: '连段' });
        await page.locator('.moveRow .take').first().click();
        await wait();
        await page.locator('.partStrip button').nth(1).click();
        await page.waitForSelector('.refEmpty', { state: 'hidden' });
        assert.equal(await page.locator('.message').count(), 0);
        await bothEquipped(c.code);
        await category.selectOption('');
      }
      console.log('PASS · preview', c.code, c.moveCount);
    }
    await change('RAN');
    await moves.fill('→2134');
    await page.locator('.moveRow .take').first().click();
    await wait();
    assert.deepEqual(await page.locator('.partStrip small').allTextContents(), ['F0', 'F23', 'F40', 'F116']);
    for (const i of [4, 2, 3, 1]) {
      await button('跳到第' + i + '段').click();
      await page.waitForSelector('.refEmpty', { state: 'hidden' });
      await bothEquipped('RAN');
    }
    await moves.fill('');
    for (const [code, command, start, gear] of [
      ['KAN', '→43', 26, 'KAN_GEAR_C_'],
      ['MIL', '→23', 19, 'MIL_GEAR_C_'],
      ['MIL', '→43', 31, 'MIL_GEAR_C_'],
      ['KIT', '→222', 19, 'KIT_GEAR_B_'],
    ]) {
      await change(code);
      await moves.fill(command);
      if (code === 'KIT') {
        assert.equal(await page.locator('.missingMove .take').count(), 0);
        await page.locator('.missingMove button').click();
      } else await page.locator('.moveRow .take').first().click();
      await wait();
      assert.deepEqual(await page.locator('.partStrip small').allTextContents(), ['F0', 'F' + start]);
      await button('跳到第2段').click();
      await page.waitForSelector('.refEmpty', { state: 'hidden' });
      await bothEquipped(code, code === 'KAN' ? 1 : 2);
      assert.equal(await field('当前帧').inputValue(), String(start));
      assert((await page.locator('.refCanvas canvas').getAttribute('data-gear')).startsWith(gear));
      await moves.fill('');
    }
    await button('挂载').click();
    await page.getByLabel('副武器驱动方式').selectOption('hidden');
    await bothEquipped('KIT', 1);
    await button('按招式配装').click();
    await bothEquipped('KIT', 2);
    console.log('PASS · exact linked originals / explicit input prefix / two synchronized gear slots');
  }
  console.log(
    'PASS · library routes / chooser / command search / retiming / per-character slots / import / responsive layout',
  );
}
