import type { Pose, Point } from './motion.ts';

// A small authored reference performance in human proportions. It uses the exact
// same landmark solver as a video and does not depend on a prerecorded clip.
export function rehearsal(arm = .29, leg = .43): Pose[] {
  const ramp = (t: number) => .5 - .5 * Math.cos(Math.PI * Math.max(0, Math.min(t, 1)));
  return Array.from({ length: 121 }, (_, k) => {
    const time = k / 24;
    const lift = ramp((time - .22) / .85) - ramp((time - 2.68) / .86);
    const wave = Math.sin((time - 1) * Math.PI * 2.44) * lift;
    const bow = ramp((time - 3.4) / .66) - ramp((time - 4.12) / .78);
    const lean = .045 * lift;
    const turn = .13 * Math.sin(time * Math.PI * 2 / 5);
    const points: Point[] = Array.from({ length: 33 }, () => [0, 0, 0, 1]);
    const put = (j: number, x: number, y: number, z: number) => {
      points[j] = [x * Math.cos(turn) + z * Math.sin(turn), y, z * Math.cos(turn) - x * Math.sin(turn), 1];
    };
    const h = .5 - .06 * bow + .009 * Math.sin(time * Math.PI * 2 / 5);
    const depth = .22 * bow;
    put(0, lean, h + .155 - .06 * bow, depth + .15 + .11 * bow);
    for (let i = 0; i <= 1; i++) {
      const s = i ? -1 : 1;
      put(7 + i, lean + .08 * s, h + .17, depth + .02 + .12 * bow);
      const x = lean + s * .19;
      put(11 + i, x, h, depth);
      const f = i * lift;
      const angle = .18 + .94 * f;
      const ex = x + s * arm * Math.sin(angle), ey = h - arm * Math.cos(angle);
      put(13 + i, ex, ey, depth - .05 + .08 * f);
      const alpha = .12 + f * (Math.PI - .19 + .42 * wave);
      const wx = ex + s * arm * Math.sin(alpha), wy = ey - arm * Math.cos(alpha);
      const wz = depth + .07 + .16 * f;
      put(15 + i, wx, wy, wz);
      for (let j = 17; j <= 21; j += 2) {
        const side = j === 17 ? .028 : -.028;
        put(j + i, wx + s * (.095 * Math.sin(alpha) + side * f), wy - .11 * Math.cos(alpha), wz + .025 - side * (1 - f));
      }
      put(23 + i, s * .095, 0, 0);
      put(25 + i, s * .13, -leg, .045 + .095 * bow);
      put(27 + i, s * .16, -leg * 2 + .06 * bow, .02);
      put(29 + i, s * .16, -leg * 2 - .07 + .06 * bow, -.045);
      put(31 + i, s * .19, -leg * 2 - .07 + .06 * bow, .16);
    }
    return { time, points, travel: 0 };
  });
}
