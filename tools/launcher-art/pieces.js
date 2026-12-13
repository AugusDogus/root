import { bead, box, cord, disc, group, radians, turn } from './workshop.js';

function stand(name, x, y, yaw, size, paint, m) {
  const piece = group(name, [x, y, 0], yaw);
  disc(piece, 'Wooden foot', [0, 0, 0.044], size, 0.087, m.bark, 0.017);
  disc(piece, 'Painted edge', [0, 0, 0.085], size - 0.01, 0.049, paint);
  disc(piece, 'Face of the base', [0, 0, 0.111], size - 0.05, 0.026, m.edge, 0.009);
  return piece;
}

function fir(m) {
  const tree = stand('01. Fir', -3, 0.085, -12, 0.37, m.spruce, m);
  disc(tree, 'Trunk', [0, 0, 0.272], 0.101, 0.36, m.walnut);
  for (const [i, z] of [0.288, 0.521, 0.762].entries()) {
    const radius = 0.388 - i * 0.067;
    const tier = disc(tree, 'Boughs', [0, 0, z + 0.224], radius, 0.45, [m.spruce, m.fern, m.chartreuse][i], 0.024, 0.015);
    tier.rotation_euler.y = radians(-4 + 2 * i);
    for (let j = 0; j < 9; j++) {
      const a = (j / 9 + i * 0.03) * turn;
      const sprig = bead(tree, 'Carved needles', [radius * 0.812 * Math.sin(a), radius * 0.812 * Math.cos(a), z + 0.065],
        [0.035, 0.022, 0.057], [m.fern, m.chartreuse, m.ivory][i]);
      sprig.rotation_euler = [radians(28), 0, -a];
    }
  }
}

function toadstool(m) {
  const cap = stand('02. Fly agaric', -2.455, -0.229, 11, 0.267, m.red, m);
  const stem = disc(cap, 'Mushroom stalk', [0, 0, 0.316], 0.16, 0.397, m.paper, 0.037, 0.105);
  stem.rotation_euler.y = radians(-7);
  disc(cap, 'Stem ring', [0, 0, 0.365], 0.151, 0.048, m.ivory);
  bead(cap, 'Gills', [-0.024, 0, 0.529], [0.299, 0.302, 0.076], m.ivory);
  bead(cap, 'Painted cap', [-0.024, 0, 0.579], [0.333, 0.326, 0.223], m.red);
  for (const [x, y, radius] of [[-0.114, -0.246, 0.05], [0.108, -0.233, 0.043],
    [-0.218, -0.111, 0.032], [-0.054, -0.067, 0.063], [0.179, 0.006, 0.052], [0.068, 0.166, 0.039]]) {
    const z = 0.578 + 0.22 * Math.sqrt(1 - (x * x + y * y) / 0.107);
    bead(cap, 'Ivory speckle', [x - 0.024, y, z], [radius, radius, radius * 0.62], m.paper);
  }
}

function acorn(m) {
  const nut = stand('03. Acorn', -1.902, 0.034, 12, 0.244, m.plum, m);
  bead(nut, 'Oiled walnut', [0, 0, 0.354], [0.202, 0.204, 0.261], m.edge);
  bead(nut, 'Acorn cup', [0, 0, 0.514], [0.235, 0.235, 0.146], m.walnut);
  disc(nut, 'Cap rim', [0, 0, 0.48], 0.234, 0.052, m.bark);
  for (let i = 0; i < 13; i++) {
    const a = i * turn / 13;
    const scale = bead(nut, 'Cup scale', [0.203 * Math.cos(a), 0.203 * Math.sin(a), 0.559],
      [0.033, 0.045, 0.058], m.oak);
    scale.rotation_euler = [0, radians(-28), a];
  }
  cord(nut, 'Stem', [[0, 0, 0.62], [-0.018, -0.018, 0.739], [-0.086, -0.024, 0.785]], 0.029, m.bark);
  const leaf = bead(nut, 'Leaf', [0.098, 0, 0.763], [0.154, 0.047, 0.073], m.fern);
  leaf.rotation_euler.y = radians(-27);
  cord(nut, 'Leaf midrib', [[-0.013, -0.042, 0.697], [0.196, -0.033, 0.802]], 0.009, m.chartreuse);
}

function journal(m) {
  const stack = stand('04. Field journal', 1.99, 0.018, -12, 0.329, m.blue, m);
  for (const [index, cover] of [m.plum, m.fern].entries()) {
    const z = 0.134 + index * 0.174;
    const book = group('Pocket book', [index * 0.022, 0, z], index === 1 ? 26 : -5);
    book.parent = stack;
    box(book, 'Pages', [0.015, 0, 0.08], [0.494, 0.414, 0.126], m.ivory, 0.012);
    for (const depth of [0.055, 0.102]) {
      box(book, 'Page edges', [0, -0.209, depth], [0.504, 0.01, 0.007], m.edge, 0.002);
    }
    for (const height of [0, 0.154]) box(book, 'Cloth cover', [0, 0, height], [0.604, 0.46, 0.037], cover, 0.013);
    box(book, 'Leather spine', [-0.265, 0, 0.078], [0.108, 0.458, 0.187], cover, 0.038);
    for (const band of [-0.127, 0.127]) {
      box(book, 'Spine gilding', [-0.266, band, 0.078], [0.117, 0.024, 0.196], m.brass, 0.011);
    }
    box(book, 'Ribbon', [0.113, -0.209, 0.08], [0.08, 0.122, 0.018], m.red, 0.006);
  }
  const letter = group('Sealed message', [0.025, -0.01, 0.635], 7);
  letter.parent = stack;
  letter.rotation_euler.x = radians(-16);
  box(letter, 'Envelope', [0, 0, 0], [0.425, 0.075, 0.286], m.paper, 0.013);
  cord(letter, 'Fold', [[-0.19, -0.043, 0.109], [0, -0.043, -0.036], [0.19, -0.043, 0.109]], 0.009, m.oak);
  bead(letter, 'Wax seal', [0, -0.043, -0.02], [0.065, 0.023, 0.065], m.red);
  bead(letter, 'Stamp', [0, -0.066, -0.02], [0.024, 0.007, 0.024], m.gold);
}

function lamp(m) {
  const lantern = stand('05. Lantern', 2.614, -0.232, 20, 0.239, m.gold, m);
  disc(lantern, 'Copper base', [0, 0, 0.165], 0.175, 0.096, m.brass, 0.017, 0.15);
  disc(lantern, 'Painted glass', [0, 0, 0.377], 0.131, 0.367, m.gold);
  bead(lantern, 'Flame', [0, -0.114, 0.363], [0.063, 0.034, 0.129], m.paper);
  for (const x of [-0.12, 0.12]) {
    for (const y of [-0.091, 0.091]) disc(lantern, 'Guard', [x, y, 0.385], 0.019, 0.39, m.bark, 0.005);
  }
  disc(lantern, 'Wick cover', [0, 0, 0.568], 0.174, 0.071, m.walnut);
  disc(lantern, 'Crown', [0, 0, 0.635], 0.175, 0.117, m.brass, 0.012, 0.07);
  cord(lantern, 'Handle', Array.from({ length: 17 }, (_, i) => [
    0.126 * Math.cos(i * turn / 32), 0, 0.631 + 0.223 * Math.sin(i * turn / 32),
  ]), 0.016, m.ink);
}

function birdhouse(m) {
  const house = stand('06. Birdhouse', 3.045, 0.177, -22, 0.363, m.blue, m);
  box(house, 'Cottage', [0, 0, 0.53], [0.532, 0.462, 0.803], m.blue, 0.038);
  const gable = box(house, 'Gable', [0, 0, 0.862], [0.376, 0.453, 0.376], m.sky, 0.014);
  gable.rotation_euler.y = radians(45);
  for (const side of [-1, 1]) {
    const roof = box(house, 'Shingled roof', [side * 0.178, 0, 0.999], [0.54, 0.604, 0.103], m.red, 0.02);
    roof.rotation_euler.y = side * radians(40);
    for (let i = 0; i < 2; i++) {
      const ridge = box(house, 'Roof pinstripe', [side * (0.113 + i * 0.121), 0, 1.119 - i * 0.1],
        [0.036, 0.606, 0.021], m.gold, 0.007);
      ridge.rotation_euler.y = side * radians(40);
    }
  }
  for (const [radius, material] of [[0.149, m.ivory], [0.112, m.bark]]) {
    disc(house, 'Peephole', [0, -0.26 + radius * 0.1, 0.651], radius, 0.041, material).rotation_euler.x = radians(90);
  }
  disc(house, 'Perch', [0, -0.303, 0.427], 0.037, 0.216, m.edge).rotation_euler.x = radians(90);
  box(house, 'Sill', [0, -0.022, 0.176], [0.598, 0.57, 0.106], m.sky, 0.021);
}

export function pieces(m) {
  fir(m);
  toadstool(m);
  acorn(m);
  journal(m);
  lamp(m);
  birdhouse(m);
}
