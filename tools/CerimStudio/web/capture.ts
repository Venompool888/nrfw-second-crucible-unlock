import type { Point, Pose } from './motion.ts';

export async function capture(file: File, signal: AbortSignal, status: (text: string) => void) {
  const video = document.createElement('video');
  const url = URL.createObjectURL(file);
  video.muted = true;
  video.playsInline = true;
  video.preload = 'auto';
  const wait = (event: string) => new Promise<void>((resolve, reject) => {
    signal.throwIfAborted();
    const controller = new AbortController();
    const done = (error?: Error) => {
      clearTimeout(timer);
      controller.abort();
      error ? reject(error) : resolve();
    };
    const timer = window.setTimeout(() => done(new Error('视频解码超时，请尝试 MP4 或 WebM')), 15000);
    const once = { once: true, signal: controller.signal };
    video.addEventListener(event, () => done(), once);
    video.addEventListener('error', () => done(new Error('无法解码这个视频，请使用 H.264 MP4 或 WebM')), once);
    signal.addEventListener('abort', () => done(signal.reason), once);
  });
  try {
    const loaded = wait('loadeddata');
    video.src = url;
    await loaded;
    if (!Number.isFinite(video.duration) || video.duration < .1) throw new Error('视频时长无效');
    status('正在加载本机识别模型…');
    const check = await fetch('/pose_landmarker_full.task',{method:'HEAD'});
    if (!check.ok || check.headers.get('content-type')?.includes('text/html'))
      throw new Error('首次导入视频前请运行 npm run studio:prepare，准备本机姿态模型。');
    const { FilesetResolver, PoseLandmarker } = await import('@mediapipe/tasks-vision');
    const wasm = await FilesetResolver.forVisionTasks('/wasm');
    signal.throwIfAborted();
    const landmarker = await PoseLandmarker.createFromOptions(wasm, {
      baseOptions: { modelAssetPath: '/pose_landmarker_full.task', delegate: 'CPU' },
      runningMode: 'VIDEO', numPoses: 1, minPoseDetectionConfidence: .45,
      minTrackingConfidence: .45, minPosePresenceConfidence: .45,
    });
    const frames: Pose[] = [];
    const count = Math.ceil(video.duration * 24);
    try {
      const canvas = document.createElement('canvas');
      const scale = Math.min(1, 960 / Math.max(video.videoWidth, video.videoHeight));
      canvas.width = Math.round(video.videoWidth * scale);
      canvas.height = Math.round(video.videoHeight * scale);
      const context = canvas.getContext('2d')!;
      const sizes: number[] = [];
      const soles: number[] = [];
      const heels: [number, number][][] = [];
      for (let i = 0; i < count; i++) {
        signal.throwIfAborted();
        const time = i / 24;
        if (i) {
          const seek = wait('seeked');
          video.currentTime = time;
          await seek;
        }
        context.drawImage(video, 0, 0, canvas.width, canvas.height);
        const res = landmarker.detectForVideo(canvas, Math.round(time * 1000));
        const pose = res.worldLandmarks[0], flat = res.landmarks[0];
        if (pose?.length === 33 && [11, 12, 23, 24].every(j => flat[j].visibility > .38)) {
          const points: Point[] = pose.map(({ x, y, z, visibility }) => [x, -y, -z, visibility]);
          const x = (flat[23].x + flat[24].x) * .5, y = (flat[23].y + flat[24].y) * .5;
          const w = canvas.width, h = canvas.height;
          sizes.push(Math.hypot((x - .5 * (flat[11].x + flat[12].x)) * w, (y - .5 * (flat[11].y + flat[12].y)) * h));
          soles.push([29, 30, 31, 32].every(j => flat[j].visibility > .55)
            ? Math.max(...[29, 30, 31, 32].map(j => flat[j].y * h)) : NaN);
          heels.push([29, 30].map(j => [flat[j].x * w, flat[j].y * h]));
          frames.push({ time, points, travel: x * w });
        }
        res.close();
        if (i % 3 === 0) status('正在识别动作  ' + Math.round(100 * (i + 1) / count) + '%');
      }
      if (frames.length < Math.max(3, count * .3)) throw new Error('没有持续识别到人体，请选清晰的全身单人视频');
      const torso = sizes.sort((a, b) => a - b)[Math.floor(sizes.length / 2)];
      if (torso < 10) throw new Error('人物太小，无法估算身体比例');
      // Estimate brief airborne intervals from the lowest visible foot in a
      // local window. Reject small changes due to noise or rolling off a toe.
      frames.forEach((frame, i) => {
        frame.travel /= torso;
        const nearby = soles.slice(Math.max(0, i - 16), i + 17).filter(Number.isFinite).sort((a,b) => a - b);
        const gap = (nearby[Math.floor(nearby.length * .8)] - soles[i]) / torso;
        if (gap > .09) frame.lift = Math.min(1.5, gap - .09);
        frame.contact = heels[i].map(([x,y], side) => {
          if (frame.points[29 + side][3] < .5 || frame.lift) return 0;
          const window = heels.slice(Math.max(0, i - 5), i + 6).map(f => f[side]);
          const drift = Math.max(...window.map(([u,v]) => Math.hypot(u - x, v - y))) / torso;
          return Math.max(0, Math.min(1, (0.12 - drift) / .07));
        });
      });
      const hits = frames.length;
      if (frames[0].time > 0) frames.unshift({ ...frames[0], time: 0 });
      frames.push({ ...frames[frames.length - 1], time: video.duration });
      return { frames, hits, count };
    } finally {
      landmarker.close();
    }
  } finally {
    video.removeAttribute('src');
    video.load();
    URL.revokeObjectURL(url);
  }
}
