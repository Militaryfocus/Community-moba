"""Rebake the lobby portrait atlas from SkirmishApk models in Blender 4.3.2.

blender -b -t 4 --factory-startup --python-exit-code 1 --python ports/unity/Art/Presentation/bake_hero_portraits.py
"""
from math import radians, sin, cos
from pathlib import Path
from tempfile import TemporaryDirectory

import bpy
from mathutils import Vector

OUT = Path(__file__).resolve().parent
REPO = OUT.parents[3]
WIDTH, HEIGHT = 160, 128
# Fixed top-left row order. Camera target height, orthographic width, azimuth.
SHOTS = {
    'iskra': (1.544, .629, 16), 'granit': (1.526, .640, -18),
    'lada': (1.530, .663, 17), 'strizh': (1.553, .721, -17),
    'mgla': (1.548, .669, -15), 'tikhon': (1.538, .643, 15),
    'omela': (1.530, .683, -11), 'gorn': (1.552, .693, 18),
    'ratibor': (1.780, .912, 17), 'veya': (1.749, .838, -15),
    'klin': (1.746, .798, 12), 'asteria': (1.928, .582, -16),
}


def stage(width, height, output):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    s = bpy.context.scene
    s.render.resolution_x = width
    s.render.resolution_y = height
    s.render.resolution_percentage = 100
    s.render.film_transparent = True
    s.render.image_settings.file_format = 'PNG'
    s.render.image_settings.color_mode = 'RGBA'
    s.render.image_settings.compression = 100
    s.render.dither_intensity = 0
    s.render.filepath = str(output)
    return s


def portrait(hero, output):
    height, width, angle = SHOTS[hero]
    s = stage(WIDTH, HEIGHT, output)
    folder = (OUT.parent / 'Heroes' if hero in ('granit', 'ratibor', 'iskra', 'strizh')
              else REPO / 'assets' / 'hero_models')
    bpy.ops.import_scene.gltf(filepath=str(folder / hero / (hero + '.glb')), import_pack_images=False)
    for o in s.objects:
        if o.type == 'ARMATURE':
            o.animation_data.use_nla = False
            o.animation_data.action = next(a for a in bpy.data.actions if a.name.startswith('idle_'))
        if o.type == 'MESH' and o.name.startswith(('LOD1_', 'LOD2_', 'LOD3_', 'Icosphere')):
            o.hide_render = True
    s.frame_set(1)
    target = Vector((-.041 if hero == 'ratibor' else 0, 0, height))
    phi = radians(angle)
    bpy.ops.object.camera_add(location=target + Vector((sin(phi), -cos(phi), .08)) * 3)
    s.camera = cam = bpy.context.object
    cam.rotation_euler = (target - cam.location).to_track_quat('-Z', 'Y').to_euler()
    cam.data.type = 'ORTHO'
    cam.data.ortho_scale = width
    for pos, power, size, tint in (
        ((-1.6, -2.3, 1.15), 178, 1.8, (1, .80, .57)),
        ((1.5, -1.6, .3), 41, 1.6, (.36, .72, 1)),
        ((.8, 1.3, .7), 238, .95, (.17, .71, 1)),
        ((-1.4, .75, .2), 165, .7, (1, .50, .18)),
        ((.15, -1.5, .15), 8, .55, (.89, .93, 1)),
    ):
        bpy.ops.object.light_add(type='AREA', location=target + Vector(pos))
        light = bpy.context.object
        light.rotation_euler = (target - light.location).to_track_quat('-Z', 'Y').to_euler()
        light.data.energy, light.data.size, light.data.color = power, size, tint
    s.world = bpy.data.worlds.new('Sky')
    s.world.color = (.13, .18, .24)
    s.render.engine = 'CYCLES'
    s.cycles.samples = 256
    s.cycles.use_adaptive_sampling = False
    s.cycles.use_denoising = False
    s.cycles.max_bounces = 2
    s.view_settings.look = 'AgX - Punchy'
    s.view_settings.exposure = -.17
    bpy.ops.render.render(write_still=True)


with TemporaryDirectory() as work:
    for name in SHOTS:
        portrait(name, Path(work) / (name + '.png'))
    scene = stage(WIDTH * 4, HEIGHT * 3, OUT / 'HeroPortraits.png')
    scene.view_settings.view_transform = 'Standard'
    editor = scene.sequence_editor_create()
    for i, name in enumerate(SHOTS):
        strip = editor.sequences.new_image(name, str(Path(work) / (name + '.png')), i + 1, 1)
        strip.blend_type = 'ALPHA_OVER'
        strip.transform.offset_x = WIDTH * ((i % 4) - 1.5)
        strip.transform.offset_y = HEIGHT * (1 - i // 4)
    bpy.ops.render.render(write_still=True)
