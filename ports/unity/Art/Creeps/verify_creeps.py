"""Verify game assets after importing exported GLBs into Blender."""
from pathlib import Path
import math
import bpy
from mathutils import Vector

for path in sorted(Path(__file__).resolve().parent.glob("creep_*.glb")):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(path))
    scene=bpy.context.scene
    rigs=[ob for ob in scene.objects if ob.type=='ARMATURE']
    meshes=[ob for ob in scene.objects if ob.type=='MESH' and any(m.type=='ARMATURE' for m in ob.modifiers)]
    assert len(rigs)==len(meshes)==1,(rigs,meshes)
    arm,mesh=rigs[0],meshes[0]
    assert len(arm.data.bones)==9
    actions={t.name:t.strips[0].action for t in arm.animation_data.nla_tracks}
    assert set(actions)=={'idle','run','attack','death'}
    assert next(m.object for m in mesh.modifiers if m.type=='ARMATURE')==arm
    assert all(v.groups and any(group.weight > 0.99 for group in v.groups) for v in mesh.data.vertices)
    animation=arm.animation_data
    for track in animation.nla_tracks: track.mute=True
    animation.action=None
    scene.frame_set(0)
    def world_bounds():
        ev=mesh.evaluated_get(bpy.context.evaluated_depsgraph_get())
        bb=[ev.matrix_world @ Vector(v) for v in ev.bound_box]
        return min(p.z for p in bb),max(p.z for p in bb)
    zmin,zmax=world_bounds()
    assert abs(zmin)<.025 and 1.45<zmax<1.65,(zmin,zmax)
    for name in ('run','attack','death'):
        animation.action=actions[name]
        # Verify a posed bone changes between authored keys after reimport.
        a,b=map(int,animation.action.frame_range)
        positions=[]
        for frame in (a, a+(b-a)//2, b):
            scene.frame_set(frame)
            positions.append(arm.pose.bones['Arm.R'].matrix.to_quaternion().copy())
        assert any(abs(positions[0].dot(q))<.995 for q in positions[1:]),name
    print(f"PASS {path.name}: skinned geometry, 9 bones, four playable clips, bounds Z={zmin:.3f}..{zmax:.3f}m")
