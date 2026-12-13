// Baku 0.5.1, Blender 5.3. Run through scripts/render-launcher-art.py.
import { Vector } from 'mathutils';
import { cabinet } from './cabinet.js';
import { pieces } from './pieces.js';
import { palette, rgb } from './workshop.js';

await ba.session.reset({ width: 1600, height: 640, fps: 24 });
const scene = C.scene;
scene.render.engine = 'CYCLES';
scene.render.threads_mode = 'FIXED';
scene.render.threads = 2;
scene.render.film_transparent = true;
scene.render.image_settings.file_format = 'PNG';
scene.render.image_settings.color_mode = 'RGBA';
scene.render.image_settings.color_depth = '8';
scene.cycles.device = 'CPU';
scene.cycles.samples = params.draft ? 6 : 40;
scene.cycles.use_denoising = true;
scene.cycles.max_bounces = 5;
scene.cycles.diffuse_bounces = 3;
scene.cycles.glossy_bounces = 2;
scene.view_settings.view_transform = 'AgX';
scene.view_settings.look = 'AgX - Medium High Contrast';
scene.world = D.worlds.new('Early evening');
scene.world.color = rgb('b6bedf').slice(0, 3);

function aim(item, position, target) {
  item.location = position;
  item.rotation_euler = Vector(target).sub(item.location).to_track_quat('-Z', 'Y').to_euler();
  scene.collection.objects.link(item);
}

const camera = D.cameras.new('Tabletop lens');
camera.type = 'ORTHO';
camera.ortho_scale = 8;
scene.camera = D.objects.new('Shelf camera', camera);
aim(scene.camera, [0, -16, 4.39], [0, 0, -0.28]);

function softbox(name, position, target, hex, power, size) {
  const light = D.lights.new(name, 'AREA');
  light.color = rgb(hex).slice(0, 3);
  light.energy = power;
  light.shape = 'DISK';
  light.size = size;
  aim(D.objects.new(name, light), position, target);
}
softbox('Sun through the branches', [-3.4, -3.3, 5.8], [0, 0, 0], 'ffe0a7', 650, 3.5);
softbox('Cool skylight', [4, -4, 3.1], [0, 0, 0], 'bedbff', 380, 4);
softbox('Gold rim', [2.3, 2.8, 4.4], [0, 0, 0.5], 'ffbf6c', 740, 2.7);
softbox('Bounced light on paper', [0, -5.2, -0.6], [0, -0.5, -0.8], 'fff1d5', 240, 5);

const materials = palette();
await cabinet(materials);
await pieces(materials);
C.view_layer.update();
const health = await ba.scene.validate({});
await ba.session.save({ path: params.output + '/shelf.blend' });
const still = await ba.render.frame({
  path: params.output + '/woodland.png', percentage: params.draft ? 50 : 100, device: 'CPU',
});
return {
  objects: D.objects.length, materials: D.materials.length,
  health, stats: still.stats, device: still.device, resolution: [still.width, still.height],
};
