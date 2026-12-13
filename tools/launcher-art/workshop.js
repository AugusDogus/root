// Geometry and materials for the small wooden models. One scene unit is 100
// pixels in the launcher at its default size. Negative Y faces the camera.
import bpy from 'bpy';

export const turn = Math.PI * 2;
export const radians = degrees => degrees * turn / 360;

export function rgb(hex) {
  const linear = channel => channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
  const byte = i => parseInt(hex.slice(i, i + 2), 16) / 255;
  return [linear(byte(0)), linear(byte(2)), linear(byte(4)), 1];
}

function finish(name, low, high, grain, metal = 0, roughness = 0.46) {
  const material = bpy.data.materials.new(name);
  if (!material.node_tree) material.use_nodes = true;
  material.diffuse_color = rgb(high);
  const { nodes, links } = material.node_tree;
  const surface = nodes.get('Principled BSDF');
  surface.inputs.get('Roughness').default_value = roughness;
  surface.inputs.get('Metallic').default_value = metal;
  const coords = nodes.new('ShaderNodeTexCoord');
  const stretch = nodes.new('ShaderNodeMapping');
  const noise = nodes.new('ShaderNodeTexNoise');
  const tint = nodes.new('ShaderNodeValToRGB');
  coords.location = [-1120, 90];
  stretch.location = [-920, 90];
  noise.location = [-680, 90];
  tint.location = [-420, 140];
  stretch.inputs.get('Scale').default_value = grain;
  noise.inputs.get('Scale').default_value = 3.2;
  noise.inputs.get('Detail').default_value = 3;
  noise.inputs.get('Roughness').default_value = 0.65;
  noise.inputs.get('Distortion').default_value = 0.35;
  tint.color_ramp.elements[0].position = 0.29;
  tint.color_ramp.elements[0].color = rgb(low);
  tint.color_ramp.elements[1].position = 0.71;
  tint.color_ramp.elements[1].color = rgb(high);
  links.new(coords.outputs.get('Generated'), stretch.inputs.get('Vector'));
  links.new(stretch.outputs.get('Vector'), noise.inputs.get('Vector'));
  links.new(noise.outputs.get('Fac'), tint.inputs.get('Fac'));
  links.new(tint.outputs.get('Color'), surface.inputs.get('Base Color'));
  const bump = nodes.new('ShaderNodeBump');
  bump.location = [-380, -130];
  bump.inputs.get('Strength').default_value = 0.19;
  bump.inputs.get('Distance').default_value = 0.008;
  links.new(noise.outputs.get('Fac'), bump.inputs.get('Height'));
  links.new(bump.outputs.get('Normal'), surface.inputs.get('Normal'));
  return material;
}

export function palette() {
  const enamel = (name, a, b) => finish(name, a, b, [5, 4, 1.2]);
  return {
    oak: finish('Quarter sawn oak', '8e4624', 'c98446', [2, 8, 20]),
    walnut: finish('Smoked walnut', '381912', '773b22', [2.6, 6, 18]),
    bark: finish('Bark', '271712', '54291c', [4, 7, 13]),
    edge: finish('Honey maple', 'ad5c29', 'e4a250', [2, 9, 12]),
    paper: finish('Unbleached paper', 'e5c68b', 'ffe5ad', [17, 3, 7], 0, 0.82),
    ivory: finish('Birch', 'e7bd78', 'ffdfa1', [4, 6, 1]),
    brass: finish('Worn brass', 'ae681b', 'ffce55', [3, 4, 3], 0.62, 0.27),
    gold: enamel('Golden yellow', 'cd730c', 'ffbd2c'),
    red: enamel('Vermilion', 'ac2423', 'f45228'),
    blue: enamel('Kingfisher blue', '144764', '267da3'),
    sky: enamel('Duck egg', '639eb1', 'aed4d4'),
    plum: enamel('Mulberry', '432239', '954761'),
    ink: enamel('Iron gall', '201719', '39232a'),
    spruce: enamel('Dark pine', '0d4038', '19614d'),
    fern: enamel('Fern green', '317141', '82a94a'),
    chartreuse: enamel('New leaf', '749938', 'd2c754'),
  };
}

export function dress(object, name, material, bevel = 0, parent = null) {
  object.name = name;
  object.data.materials.append(material);
  if (parent) object.parent = parent;
  if (bevel > 0) {
    const edge = object.modifiers.new('Rounded edge', 'BEVEL');
    edge.width = bevel;
    edge.segments = 3;
    edge.limit_method = 'ANGLE';
    const normals = object.modifiers.new('Face normals', 'WEIGHTED_NORMAL');
    normals.keep_sharp = true;
  }
  return object;
}

export function group(name, position, yaw = 0) {
  const root = bpy.data.objects.new(name, null);
  bpy.context.scene.collection.objects.link(root);
  root.location = position;
  root.rotation_euler.z = radians(yaw);
  return root;
}

export function box(parent, name, position, size, material, edge = 0.02) {
  bpy.ops.mesh.primitive_cube_add({ size: 1, location: position });
  const object = bpy.context.object;
  object.scale = size;
  bpy.ops.object.transform_apply({ location: false, rotation: false, scale: true });
  return dress(object, name, material, edge, parent);
}

export function bead(parent, name, position, radii, material) {
  bpy.ops.mesh.primitive_uv_sphere_add({ segments: 20, ring_count: 12, radius: 1, location: position });
  const object = bpy.context.object;
  object.scale = radii;
  object.data.shade_smooth();
  return dress(object, name, material, 0, parent);
}

export function disc(parent, name, position, radius, height, material, edge = 0.012, top = radius) {
  bpy.ops.mesh.primitive_cone_add({
    vertices: 48, radius1: radius, radius2: top, depth: height, location: position,
  });
  return dress(bpy.context.object, name, material, edge, parent);
}

export function cord(parent, name, points, radius, material) {
  const curve = bpy.data.curves.new(name, 'CURVE');
  curve.dimensions = '3D';
  curve.bevel_depth = radius;
  curve.bevel_resolution = 3;
  curve.use_fill_caps = true;
  const line = curve.splines.new('POLY');
  line.points.add(points.length - 1);
  points.forEach((point, index) => { line.points[index].co = [...point, 1]; });
  const object = bpy.data.objects.new(name, curve);
  bpy.context.scene.collection.objects.link(object);
  return dress(object, name, material, 0, parent);
}
