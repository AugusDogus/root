import { box, bead, cord, disc, group, radians } from './workshop.js';

// The inlaid face is left clear for measured, live launcher text.
export function cabinet(m) {
  const base = group('Carved writing box', [0, 0, 0]);
  box(base, 'Walnut case', [0, 0, -0.885], [7.04, 1, 1.59], m.walnut, 0.1);
  box(base, 'Overhanging lid', [0, 0.028, -0.077], [7.28, 1.19, 0.154], m.oak, 0.05);
  box(base, 'Lid shadow', [0, 0, -0.175], [7.15, 1.06, 0.08], m.bark);
  box(base, 'Lower rail', [0, 0, -1.634], [7.16, 1.08, 0.132], m.oak, 0.042);
  box(base, 'Brass stringing', [0, -0.567, -0.096], [7.19, 0.011, 0.02], m.brass, 0.005);
  box(base, 'Lower stringing', [0, -0.54, -1.624], [7.06, 0.012, 0.018], m.edge, 0.004);
  box(base, 'Inset shadow', [0, -0.49, -0.882], [6.91, 0.089, 1.375], m.bark, 0.043);
  box(base, 'Paper lining', [0, -0.532, -0.883], [6.73, 0.026, 1.269], m.paper, 0.012);
  box(base, 'Sign frame', [0, 0.14, 0.501], [3.22, 0.205, 0.929], m.walnut, 0.09);
  box(base, 'Sign inlay', [0, 0.031, 0.5], [3.12, 0.058, 0.82], m.edge, 0.028);
  box(base, 'Sign face', [0, -0.013, 0.499], [3.052, 0.044, 0.765], m.spruce, 0.021);
  for (const side of [-1, 1]) {
    box(base, 'Sign bracket', [side * 1.369, 0.067, 0.129], [0.284, 0.446, 0.213], m.walnut, 0.036);
    for (const z of [0.246, 0.756]) {
      bead(base, 'Sign pin', [side * 1.413, -0.041, z], [0.043, 0.022, 0.043], m.brass);
    }
    box(base, 'Stile', [side * 3.475, -0.469, -0.88], [0.18, 0.158, 1.36], m.oak);
    const roll = disc(base, 'Rolled edge', [side * 3.307, -0.569, -0.884], 0.071, 1.288, m.ivory);
    roll.rotation_euler.y = side * radians(0.65);
    for (const z of [-1.446, -0.32]) {
      const pin = disc(base, 'Corner stud', [side * 3.47, -0.559, z], 0.044, 0.044, m.brass, 0.012);
      pin.rotation_euler.x = radians(90);
      cord(base, 'Pin slot', [[side * 3.456, -0.582, z - 0.012], [side * 3.484, -0.582, z + 0.012]], 0.005, m.walnut);
    }
    for (const sign of [-1, 1]) {
      const z = -0.883 + 0.561 * sign;
      cord(base, 'Ink rule', [[side * 3.15, -0.548, z - 0.26 * sign], [side * 3.15, -0.548, z - 0.082 * sign],
        [side * 3.066, -0.548, z], [side * 2.47, -0.548, z]], 0.008, m.oak);
      bead(base, 'Ink dot', [side * 3.148, -0.546, z], [0.026, 0.007, 0.026], m.walnut);
    }
  }
}
