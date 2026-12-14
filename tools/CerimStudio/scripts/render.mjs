// Deterministic offline render. No wall-clock frame dropping and no UI or reference video in the output.
import { chromium } from 'playwright-core';
import { createServer } from 'vite';
import { mkdir, copyFile, writeFile } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import { resolve } from 'node:path';
import { spawn } from 'node:child_process';
import { once } from 'node:events';

const args = process.argv.slice(2);
const deliver = args.includes('--deliver');
const motionOnly = args.includes('--motion-only');
const speed = Number(args.find(a=>a.startsWith('--speed='))?.slice(8) ?? 1);
if (!Number.isFinite(speed) || speed < .1 || speed > 4) throw new Error('需要 --speed=0.1 至 --speed=4');
if (args.some(a=>a.startsWith('--') && a!=='--deliver' && a!=='--motion-only' && !a.startsWith('--speed='))) throw new Error('未知导出参数');
const files = args.filter(a=>!a.startsWith('--'));
if (files.length > 2 || (files.length===2 && !files.every(f=>/\.json$/i.test(f))))
  throw new Error('请指定一个视频、一个动作 JSON 或两个配对的轨迹 JSON。');
for (const path of files) if (!existsSync(path)) throw new Error('未找到输入文件 ' + path);
const dest = resolve('work/renders', new Date().toISOString().replace(/[:.]/g, '-'));
await mkdir(dest, { recursive: true });
const file = ext => dest + '/cerim.' + ext;
const server = await createServer({
  root: resolve('web'), configFile: resolve('vite.config.mjs'),
  cacheDir: resolve('work/render-cache'),
  server: { host: '127.0.0.1', port: 5219, strictPort: false, hmr: false },
});
let browser, encoder;
try {
  await server.listen();
  const base = server.resolvedUrls.local[0];
  browser = await chromium.launch({ channel: 'chrome', headless: true, args: ['--enable-unsafe-swiftshader'] });
  const page = await browser.newPage({ viewport: { width: 1920, height: 1080 } });
  page.on('pageerror', err => console.error(err));
  page.on('console', message => { if (message.text().startsWith('采样')) console.log(message.text()); });
  await page.route(base + 'render', route => route.fulfill({
    contentType: 'text/html', body: '<body style="margin:0"><div style="height:100vh"></div><input type="file" multiple hidden></body>',
  }));
  await page.goto(base + 'render');
  if (files.length) await page.locator('input').setInputFiles(files.map(path => resolve(path)));
  const manifest = await page.evaluate(async speed => {
    const { loadStage } = await import('/stage.ts');
    const { defaults, retarget } = await import('/motion.ts');
    const { rehearsal } = await import('/sample.ts');
    const { capture } = await import('/capture.ts');
    const { readClip, saveClip, download, retime } = await import('/clips.ts');
    const { score, defaults: levels } = await import('/score.ts');
    const { offlineMix, stereoWav } = await import('/sound.ts');
    const view = await loadStage(document.querySelector('div'));
    const { timingOf } = await import('/paths.ts');
    const [file, companion] = document.querySelector('input').files;
    let clip;
    if (file && /\.json$/i.test(file.name)) clip = readClip(await file.text(), view.rest, file.name.slice(0,-5), await companion?.text());
    else {
      const data = file ? await capture(file, new AbortController().signal, () => {}) : { frames: rehearsal() };
      if (file) console.log('采样 ' + data.hits + ' / ' + data.count);
      clip = retarget(view.rest, data.frames, defaults, file?.name.replace(/\.[^.]+$/, '') || '挥手致意');
    }
    clip = retime(clip, speed);
    view.setClip(clip);
    view.home(file ? 0 : .29);
    const cues = score(clip);
    window.save = async format => {
      if (format === 'json' || format === 'glb') return saveClip(clip, format);
      const mix = await offlineMix(format === 'wav' ? cues : cues.filter(c=>c.channel===format), clip.duration);
      download(stereoWav(mix),'cerim.wav');
    };
    window.frame = t => {
      view.draw(t);
      return view.canvas.toDataURL('image/jpeg', .97).split(',')[1];
    };
    return { format: 'cerim.cues/1', duration: clip.duration, fps: timingOf(clip)?.fps ?? 30,
      bakedSpeed: speed, playbackRate: 1, levels, cues };
  }, speed);
  const { duration, fps, cues } = manifest;
  const hasAudio = cues.length > 0 && !motionOnly;
  const formats = ['json','glb'];
  if (hasAudio) formats.push('wav');
  if (deliver) {
    await writeFile(dest+'/cues.json',JSON.stringify({...manifest, hasAudio},null,2)+'\n');
  }
  if (deliver && hasAudio) {
    formats.push(...new Set(cues.map(c=>c.channel)));
    await mkdir(dest+'/samples');
    for (const key of new Set(cues.map(c=>c.sample))) {
      if (!/^[a-zA-Z0-9_]+$/.test(key)) throw new Error('未知音效名');
      await copyFile('work/runtime/sound/'+key+'.wav',dest+'/samples/'+key+'.wav');
    }
  }
  for (const ext of formats) {
    const [download] = await Promise.all([
      page.waitForEvent('download'), page.evaluate(ext => window.save(ext), ext),
    ]);
    await download.saveAs(['voice','ball'].includes(ext) ? dest+'/'+ext+'.wav' : file(ext));
  }
  if (deliver) {
    console.log(duration + ' s · ' + cues.length + ' cues · ' + dest);
  } else {
    encoder = spawn('ffmpeg', ['-v', 'error', '-n', '-f', 'image2pipe', '-framerate', String(fps), '-vcodec', 'mjpeg',
      '-i', '-', ...(hasAudio ? ['-i',file('wav'),'-c:a','aac','-b:a','192k'] : ['-an']),
      '-c:v', 'libx264', '-pix_fmt', 'yuv420p', '-crf', '16', '-movflags', '+faststart', file('mp4')],
      { stdio: ['pipe', 'ignore', 'inherit'], windowsHide: true });
    const closed = once(encoder, 'close');
    await once(encoder, 'spawn');
    const count = Math.ceil(duration * fps);
    for (let i = 0; i < count; i++) {
      if (encoder.exitCode != null) throw new Error('FFmpeg 已退出');
      const jpeg = await page.evaluate(t => window.frame(t), i / fps);
      if (!encoder.stdin.write(Buffer.from(jpeg, 'base64'))) await once(encoder.stdin, 'drain');
    }
    encoder.stdin.end();
    if ((await closed)[0] !== 0) throw new Error('FFmpeg 编码失败');
    console.log(count + ' frames · ' + dest);
  }
} finally {
  if (encoder && encoder.exitCode == null) encoder.kill();
  await browser?.close();
  await server.close();
}
