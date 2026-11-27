"""Export MainMenuCopy's evaluated geometry and three shared material families.

Run with Blender --background MainMenuCopy.blend --python this_file -- /path/to/Arterra.
The authoring file is not overwritten. The FBXs retain scene placement and custom normals.
"""
import bpy
import bmesh
import numpy as np
import json
import math
import re
import sys
from pathlib import Path

PROJECT = Path(sys.argv[sys.argv.index('--') + 1])
DEST = PROJECT / 'Assets/Prefabs/MainMenu'
FBX = DEST / 'FBX'
TEXTURES = DEST / 'Textures'
for directory in [FBX, TEXTURES]:
    directory.mkdir(parents=True, exist_ok=True)
source_scene = bpy.context.scene
source_file = bpy.data.filepath
source_frame = source_scene.frame_current
ignored_collections = [c for c in bpy.data.collections if c.name in {'DistantTree', 'DistantTrees'}]
ignored_objects = {o for c in ignored_collections for o in c.all_objects}
manifest = {'source': Path(source_file).name, 'frame': source_frame, 'models': [],
            'textured': [], 'pbr': [], 'normalChecks': [], 'notes': [],
            'ignoredCollections': [c.name for c in ignored_collections]}
shared_names = ['MenuVertexColor', 'MenuTextured', 'MenuPBR']

def log(*args):
    print('MENU_EXPORT:', *args, flush=True)

def safe(name):
    return re.sub(r'[^A-Za-z0-9_-]+', '_', name).strip('_')

def array(collection, property, width, dtype=np.float32):
    result = np.empty(len(collection) * width, dtype=dtype)
    collection.foreach_get(property, result)
    return result.reshape(-1, width) if width > 1 else result

def image_pixels(image):
    values = np.empty(image.size[0] * image.size[1] * 4, dtype=np.float32)
    image.pixels.foreach_get(values)
    return values.reshape(image.size[1], image.size[0], 4)

def write_image(name, pixels, color=True):
    height, width = pixels.shape[:2]
    image = bpy.data.images.new(name, width=width, height=height, alpha=True, float_buffer=True)
    image.colorspace_settings.name = 'sRGB' if color else 'Non-Color'
    image.pixels.foreach_set(np.ascontiguousarray(pixels, dtype=np.float32).ravel())
    image.file_format = 'PNG'
    image.filepath_raw = str(TEXTURES / (name + '.png'))
    image.save()
    bpy.data.images.remove(image)
    return name + '.png'

def resized(image, size):
    copy = image.copy()
    if tuple(copy.size) != (size, size):
        copy.scale(size, size)
    pixels = image_pixels(copy)
    bpy.data.images.remove(copy)
    return pixels

# Capture the canopy sample on placement points, where Position is the leaf pivot.
# Generic vectors are not normals: store actual mesh normals after realizing leaves.
group = bpy.data.node_groups.get('LeafPlace')
if group:
    nodes, links = group.nodes, group.links
    store = nodes['Store Named Attribute']
    store.domain = 'POINT'
    links.new(nodes['Distribute Points in Volume'].outputs['Points'], store.inputs['Geometry'])
    links.new(store.outputs['Geometry'], nodes['Instance on Points'].inputs['Points'])
    realize = nodes.new('GeometryNodeRealizeInstances')
    realize.name = 'Export Realize Leaves'
    realize.inputs['Realize All'].default_value = True
    if 'Preserve Normals' in realize.inputs:
        realize.inputs['Preserve Normals'].default_value = True
    links.new(nodes['Instance on Points'].outputs['Instances'], realize.inputs['Geometry'])
    attribute = nodes.new('GeometryNodeInputNamedAttribute')
    attribute.data_type = 'FLOAT_VECTOR'
    attribute.inputs['Name'].default_value = 'normals'
    normal = nodes.new('GeometryNodeSetMeshNormal')
    normal.name = 'Export Canopy Normals'
    normal.mode = 'FREE'
    normal.domain = 'POINT'
    links.new(realize.outputs['Geometry'], normal.inputs['Mesh'])
    links.new(attribute.outputs['Attribute'], normal.inputs['Custom Normal'])
    links.new(normal.outputs['Mesh'], nodes['Set Material'].inputs['Geometry'])

# This also resolves nested collection instances. Preserve already-authored normals.
for group in list(bpy.data.node_groups):
    if group.bl_idname != 'GeometryNodeTree':
        continue
    for output in list(group.nodes):
        if output.type != 'GROUP_OUTPUT':
            continue
        for socket in output.inputs:
            if socket.type != 'GEOMETRY' or not socket.is_linked:
                continue
            previous = socket.links[0].from_socket
            realize = group.nodes.new('GeometryNodeRealizeInstances')
            realize.name = 'Export Realize Output'
            realize.inputs['Realize All'].default_value = True
            if 'Preserve Normals' in realize.inputs:
                realize.inputs['Preserve Normals'].default_value = True
            group.links.new(previous, realize.inputs['Geometry'])
            group.links.new(realize.outputs['Geometry'], socket)

bpy.context.view_layer.update()
depsgraph = bpy.context.evaluated_depsgraph_get()
export_scene = bpy.data.scenes.new('MainMenuCopy Unity Export')
objects = []
wind_meshes = {}
wind_rigs = {}
for source in list(source_scene.objects):
    if source.type not in {'MESH', 'CURVE'} or source.hide_render or not source.visible_get():
        continue
    # Leaf is a Geometry Nodes prototype, not an independently placed scene object.
    if source.name == 'Leaf' or source in ignored_objects:
        continue
    # Linking export meshes invalidates Geometry Nodes' collection dependencies.
    armature = next((m for m in source.modifiers if m.type == 'ARMATURE' and m.object), None)
    if armature:
        armature.show_viewport = False
        armature.show_render = False
    bpy.context.view_layer.update()
    depsgraph = bpy.context.evaluated_depsgraph_get()
    evaluated = source.evaluated_get(depsgraph)
    evaluated_mesh = evaluated.to_mesh(preserve_all_data_layers=True, depsgraph=depsgraph)
    mesh = evaluated_mesh.copy() if evaluated_mesh else None
    evaluated.to_mesh_clear()
    if not mesh or not mesh.polygons:
        if mesh:
            bpy.data.meshes.remove(mesh)
        continue
    mesh.name = source.name + ' Applied'
    obj = bpy.data.objects.new('Export_' + source.name, mesh)
    export_scene.collection.objects.link(obj)
    obj.matrix_world = evaluated.matrix_world.copy()
    obj['SourceObject'] = source.name
    if armature:
        for vertex_group in source.vertex_groups:
            obj.vertex_groups.new(name=vertex_group.name)
        wind_meshes.setdefault(armature.object.name, []).append(obj)
        wind_rigs[armature.object.name] = armature.object
        armature.show_viewport = True
        armature.show_render = True
    objects.append(obj)
    if source.name.startswith('Icosphere'):
        attr = mesh.attributes.get('normals')
        assert attr and attr.domain == 'POINT'
        values = array(attr.data, 'vector', 3)
        normals = array(mesh.corner_normals, 'vector', 3)
        indices = array(mesh.loops, 'vertex_index', 1, np.int32)
        expected = values[indices]
        expected /= np.maximum(np.linalg.norm(expected, axis=1, keepdims=True), 1e-8)
        minimum_dot = float(np.min(np.sum(normals * expected, axis=1)))
        assert minimum_dot > .999, (source.name, minimum_dot)
        # Explicit split normals are understood by FBX, including older importers.
        mesh.normals_split_custom_set(normals)
        manifest['normalChecks'].append({'object': source.name, 'minimumDot': minimum_dot})
    log('Applied', source.name, len(mesh.vertices), 'vertices', len(mesh.polygons), 'faces')

bake_scene = bpy.data.scenes.new('Menu Material Baking')
bake_scene.render.engine = 'CYCLES'
bake_scene.cycles.device = 'CPU'
bake_scene.cycles.samples = 1
bake_scene.render.bake.margin = 8
bake_scene.render.bake.use_clear = True
bake_scene.render.bake.use_selected_to_active = False
bake_scene.render.image_settings.file_format = 'PNG'
bake_scene.render.image_settings.color_mode = 'RGBA'
bake_scene.render.image_settings.color_depth = '8'
bake_scene.view_settings.view_transform = 'Standard'
bake_scene.view_settings.look = 'None'


def emission_copy(material, alpha=False):
    copy = material.copy()
    tree = copy.node_tree
    for node in list(tree.nodes):
        if node.type != 'BSDF_PRINCIPLED':
            continue
        socket = node.inputs['Alpha' if alpha else 'Base Color']
        emit = tree.nodes.new('ShaderNodeEmission')
        if socket.is_linked:
            tree.links.new(socket.links[0].from_socket, emit.inputs['Color'])
        else:
            value = socket.default_value
            emit.inputs['Color'].default_value = (value, value, value, 1) if alpha else value
        for link in list(node.outputs['BSDF'].links):
            tree.links.new(emit.outputs[0], link.to_socket)
    # Generated coordinates must refer to the original evaluated object's bounds.
    if any(a.name == 'ExportGenerated' for o in bake_scene.objects if o.type == 'MESH' for a in o.data.attributes):
        generated = tree.nodes.new('ShaderNodeAttribute')
        generated.attribute_name = 'ExportGenerated'
        for node in list(tree.nodes):
            if node.type == 'TEX_NOISE' and not node.inputs['Vector'].is_linked:
                tree.links.new(generated.outputs['Vector'], node.inputs['Vector'])
    # The active Material Output is the one used in the author's render.
    return copy


def bake_piece(mesh, matrix, material, name, size=1024, alpha=False):
    bpy.context.window.scene = bake_scene
    obj = bpy.data.objects.new('Bake_' + name, mesh)
    bake_scene.collection.objects.link(obj)
    obj.matrix_world = matrix
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    color_material = emission_copy(material)
    mesh.materials.clear()
    mesh.materials.append(color_material)
    for polygon in mesh.polygons:
        polygon.material_index = 0
    target = bpy.data.images.new('BakeTarget', width=size, height=size, alpha=True, float_buffer=True)
    target.colorspace_settings.name = 'sRGB'
    image_node = color_material.node_tree.nodes.new('ShaderNodeTexImage')
    image_node.image = target
    color_material.node_tree.nodes.active = image_node
    bpy.ops.object.bake(type='EMIT')
    pixels = image_pixels(target)
    pixels[:, :, 3] = 1
    if alpha:
        alpha_material = emission_copy(material, alpha=True)
        mesh.materials[0] = alpha_material
        alpha_image = bpy.data.images.new('AlphaTarget', width=size, height=size, alpha=False, float_buffer=True)
        alpha_image.colorspace_settings.name = 'Non-Color'
        node = alpha_material.node_tree.nodes.new('ShaderNodeTexImage')
        node.image = alpha_image
        alpha_material.node_tree.nodes.active = node
        bpy.ops.object.bake(type='EMIT')
        pixels[:, :, 3] = image_pixels(alpha_image)[:, :, 0]
        bpy.data.images.remove(alpha_image)
        mesh.materials[0] = color_material
        bpy.data.materials.remove(alpha_material)
    filename = write_image(name, pixels)
    bpy.data.images.remove(target)
    bpy.data.objects.remove(obj, do_unlink=True)
    bpy.data.materials.remove(color_material)
    bpy.data.meshes.remove(mesh)
    bpy.context.window.scene = export_scene
    return filename


def quad():
    mesh = bpy.data.meshes.new('Texture Bake Quad')
    mesh.from_pydata([(0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0)], [], [(0, 1, 2, 3)])
    uv = mesh.uv_layers.new(name='UVMap')
    uv.data.foreach_set('uv', [0, 0, 1, 0, 1, 1, 0, 1])
    uv.active_render = True
    return mesh


def surface_parameters(material):
    if not material or not material.node_tree:
        return .5, 0, 0
    node = next((n for n in material.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None)
    if not node:
        return 1, 0, 0
    emission = node.inputs['Emission Strength'].default_value if node.inputs['Emission Color'].is_linked else 0
    return node.inputs['Roughness'].default_value, node.inputs['Metallic'].default_value, emission


def add_textured(name, file, roughness=1, emission=0):
    index = len(manifest['textured'])
    manifest['textured'].append({'name': name, 'baseColor': file, 'roughness': roughness, 'emission': emission})
    return index

textured_layers = {}
pbr_layers = {}
used_materials = {m for obj in objects for m in obj.data.materials if m}
# Bake ramp evaluations rather than approximating the shader's RGB-to-factor conversion.
for name in ['grass_samples', 'plant_samples', 'Wood', 'flower_1', 'flower_2', 'flower_3', 'flower_4']:
    material = bpy.data.materials.get(name)
    if material not in used_materials:
        continue
    log('Baking ramp', name)
    file = bake_piece(quad(), bpy.context.scene.cursor.matrix, material, safe(name) + '_BaseColor', alpha=True)
    roughness, metallic, emission = surface_parameters(material)
    textured_layers[name] = add_textured(name, file, roughness, emission)

for material in sorted(used_materials, key=lambda m: m.name):
    tree = material.node_tree
    if not tree:
        continue
    principled = next((n for n in tree.nodes if n.type == 'BSDF_PRINCIPLED'), None)
    if not principled or not principled.inputs['Base Color'].is_linked:
        continue
    normal_node = next((n for n in tree.nodes if n.type == 'NORMAL_MAP'), None)
    base_link = principled.inputs['Base Color'].links[0].from_node
    if normal_node and base_link.type == 'TEX_IMAGE':
        size = 1024
        base_file = write_image(safe(material.name) + '_BaseColor', resized(base_link.image, size))
        normal_link = normal_node.inputs['Color'].links[0].from_node
        image_node = normal_link if normal_link.type == 'TEX_IMAGE' else next(n for n in tree.nodes if n.type == 'TEX_IMAGE' and 'normal' in n.image.name.lower())
        normals = resized(image_node.image, size)
        if material.name == 'Sisal Rope':
            normals[:, :, 1] = 1 - normals[:, :, 1]
        strength = normal_node.inputs['Strength'].default_value
        normal_vectors = normals[:, :, :3] * 2 - 1
        normal_vectors[:, :, :2] *= strength
        normal_vectors /= np.maximum(np.linalg.norm(normal_vectors, axis=2, keepdims=True), 1e-8)
        normals[:, :, :3] = normal_vectors * .5 + .5
        normals[:, :, 3] = 1
        normal_file = write_image(safe(material.name) + '_Normal', normals, False)
        packed = np.ones((size, size, 4), dtype=np.float32)
        packed[:, :, 2] = 0
        for channel, key in [(0, 'Metallic'), (1, 'Roughness')]:
            socket = principled.inputs[key]
            if socket.is_linked:
                input_node = socket.links[0].from_node
                assert input_node.type == 'TEX_IMAGE', (material.name, key)
                packed[:, :, channel] = resized(input_node.image, size)[:, :, 0]
            else:
                packed[:, :, channel] = socket.default_value
        surface_file = write_image(safe(material.name) + '_Surface', packed, False)
        pbr_layers[material.name] = len(manifest['pbr'])
        manifest['pbr'].append({'name': material.name, 'baseColor': base_file, 'normal': normal_file, 'surface': surface_file})
        log('Packed PBR maps', material.name)
    elif base_link.type == 'TEX_IMAGE' and material.name not in textured_layers:
        textured_layers[material.name] = add_textured(material.name, write_image(safe(material.name) + '_BaseColor', resized(base_link.image, 2048)), *surface_parameters(material)[::2])

shared = []
for name in shared_names:
    material = bpy.data.materials.new(name)
    material.diffuse_color = (1, 1, 1, 1)
    shared.append(material)

for obj in objects:
    bpy.context.window.scene = export_scene
    mesh = obj.data
    materials = list(mesh.materials)
    positions = array(mesh.vertices, 'co', 3)
    loop_vertices = array(mesh.loops, 'vertex_index', 1, np.int32)
    face_materials = array(mesh.polygons, 'material_index', 1, np.int32)
    loop_faces = np.repeat(np.arange(len(mesh.polygons)), array(mesh.polygons, 'loop_total', 1, np.int32))
    old_uv = mesh.uv_layers.active
    if mesh.uv_layers:
        old_uv = next((u for u in mesh.uv_layers if u.active_render), old_uv)
    source_uv = array(old_uv.data, 'uv', 2) if old_uv else np.zeros((len(mesh.loops), 2), dtype=np.float32)
    export_uv = source_uv.copy()
    colors = np.ones((len(mesh.loops), 4), dtype=np.float32)
    metadata = np.zeros((len(mesh.loops), 2), dtype=np.float32)
    groups = np.zeros(len(mesh.polygons), dtype=np.int32)
    normals = array(mesh.corner_normals, 'vector', 3)
    for slot in np.unique(face_materials):
        material = materials[slot] if slot < len(materials) else None
        name = material.name if material else 'Unassigned'
        faces = face_materials == slot
        loops = faces[loop_faces]
        roughness, metallic, emission = surface_parameters(material)
        colors[loops, 3] = roughness
        metadata[loops, 1] = emission
        if name in ['Ground', 'DirtOnly', 'Grass']:
            # Bake material-space attributes and procedural coordinates on a separate UV.
            log('Baking procedural surface', obj['SourceObject'], name)
            piece = mesh.copy()
            bm = bmesh.new()
            bm.from_mesh(piece)
            bmesh.ops.delete(bm, geom=[f for f in bm.faces if f.material_index != slot], context='FACES')
            bmesh.ops.delete(bm, geom=[v for v in bm.verts if not v.link_faces], context='VERTS')
            bm.to_mesh(piece)
            bm.free()
            bake_uv = piece.uv_layers.new(name='ExportBakeUV')
            piece.uv_layers.active_index = len(piece.uv_layers) - 1
            bake_uv.active_render = True
            source_copy = material.copy()
            for node in source_copy.node_tree.nodes:
                if node.type == 'UVMAP' and not node.uv_map:
                    node.uv_map = old_uv.name if old_uv else 'UVMap'
                if node.type == 'TEX_IMAGE' and not node.inputs['Vector'].is_linked:
                    uv_node = source_copy.node_tree.nodes.new('ShaderNodeUVMap')
                    uv_node.uv_map = old_uv.name if old_uv else 'UVMap'
                    source_copy.node_tree.links.new(uv_node.outputs['UV'], node.inputs['Vector'])
            if name == 'Ground':
                minimum, maximum = positions.min(axis=0), positions.max(axis=0)
                generated = piece.attributes.new('ExportGenerated', 'FLOAT_VECTOR', 'POINT')
                piece_positions = array(piece.vertices, 'co', 3)
                generated.data.foreach_set('vector', ((piece_positions - minimum) / np.maximum(maximum - minimum, 1e-6)).ravel())
                minimum_xy, span = minimum[:2], np.maximum(maximum[:2] - minimum[:2], 1e-6)
                pv = array(piece.loops, 'vertex_index', 1, np.int32)
                bake_uv.data.foreach_set('uv', ((piece_positions[pv, :2] - minimum_xy) / span * .98 + .01).ravel())
                export_uv[loops] = (positions[loop_vertices[loops], :2] - minimum_xy) / span * .98 + .01
            elif name == 'Grass':
                height = array(piece.attributes['Height'].data, 'value', 1)
                count = int(round(float(np.max(height)))) + 1
                columns = math.ceil(math.sqrt(count))
                rows = math.ceil(count / columns)
                pv = array(piece.loops, 'vertex_index', 1, np.int32)
                uv = array(piece.uv_layers[old_uv.name].data, 'uv', 2)
                minimum, span = uv.min(axis=0), np.maximum(np.ptp(uv, axis=0), 1e-6)
                uv = (uv - minimum) / span * .94 + .03
                cell = np.round(height[pv]).astype(np.int32)
                baked_uv = (uv + np.stack([cell % columns, cell // columns], axis=1)) / [columns, rows]
                bake_uv.data.foreach_set('uv', baked_uv.ravel())
                # The piece is the whole object; topology is unchanged by face filtering.
                assert len(piece.loops) == len(mesh.loops)
                export_uv[:] = baked_uv
            else:
                # The dirt emblem has sides as well as a front; unwrap without overlap.
                bpy.context.window.scene = bake_scene
                temporary = bpy.data.objects.new('Unwrap Dirt', piece)
                bake_scene.collection.objects.link(temporary)
                bpy.context.view_layer.objects.active = temporary
                temporary.select_set(True)
                bpy.ops.object.mode_set(mode='EDIT')
                bpy.ops.mesh.select_all(action='SELECT')
                bpy.ops.uv.smart_project(island_margin=.02)
                bpy.ops.object.mode_set(mode='OBJECT')
                export_uv[loops] = array(piece.uv_layers['ExportBakeUV'].data, 'uv', 2)
                bpy.data.objects.remove(temporary, do_unlink=True)
                bpy.context.window.scene = export_scene
            file = bake_piece(piece, obj.matrix_world, source_copy, safe(obj['SourceObject']) + '_' + name, 2048 if name == 'Ground' else 1024, name == 'Grass')
            bpy.data.materials.remove(source_copy)
            index = add_textured(obj['SourceObject'] + '_' + name, file, roughness, emission)
            metadata[loops, 0] = index
            groups[faces] = 1
        elif name in textured_layers:
            metadata[loops, 0] = textured_layers[name]
            groups[faces] = 1
        elif name in pbr_layers:
            metadata[loops, 0] = pbr_layers[name]
            groups[faces] = 2
        else:
            # Constant colors become actual FBX vertex colors.
            node = next((n for n in material.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None) if material and material.node_tree else None
            if node and node.inputs['Base Color'].is_linked:
                raise RuntimeError('Unconverted material: ' + name)
            colors[loops, :3] = node.inputs['Base Color'].default_value[:3] if node else (.8, .8, .8)
    for uv in list(mesh.uv_layers):
        mesh.uv_layers.remove(uv)
    uv = mesh.uv_layers.new(name='MaterialUV')
    uv.data.foreach_set('uv', export_uv.ravel())
    uv.active_render = True
    # Keep Unity's lightmap UV channel separate from material metadata (TEXCOORD2).
    mesh.uv_layers.new(name='LightmapUV')
    layer = mesh.uv_layers.new(name='SurfaceData')
    layer.data.foreach_set('uv', metadata.ravel())
    mesh.uv_layers.active_index = 0
    for attr in list(mesh.color_attributes):
        mesh.color_attributes.remove(attr)
    color = mesh.color_attributes.new(name='Color', type='FLOAT_COLOR', domain='CORNER')
    color.data.foreach_set('color', colors.ravel())
    mesh.color_attributes.active_color = color
    mesh.color_attributes.render_color_index = list(mesh.color_attributes).index(color)
    material_groups = sorted(np.unique(groups))
    mesh.materials.clear()
    for group_index in material_groups:
        mesh.materials.append(shared[group_index])
    remap = {group_index: i for i, group_index in enumerate(material_groups)}
    mesh.polygons.foreach_set('material_index', np.array([remap[g] for g in groups], dtype=np.int32))
    mesh.normals_split_custom_set(normals)
    mesh.update()
    bpy.ops.object.select_all(action='DESELECT')
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    file = safe(obj['SourceObject']) + '.fbx'
    bpy.ops.export_scene.fbx(filepath=str(FBX / file), use_selection=True, object_types={'MESH'},
        use_mesh_modifiers=True, use_triangles=True, use_tspace=False, mesh_smooth_type='OFF',
        colors_type='LINEAR', bake_anim=False, axis_forward='-Z', axis_up='Y',
        add_leaf_bones=False, apply_unit_scale=True, path_mode='STRIP')
    mesh.calc_loop_triangles()
    manifest['models'].append({'file': file, 'name': obj['SourceObject'], 'vertices': len(mesh.vertices),
        'triangles': len(mesh.loop_triangles), 'materials': [shared_names[g] for g in material_groups],
        'boundsMin': positions.min(axis=0).tolist(), 'boundsMax': positions.max(axis=0).tolist()})
    if material_groups == [0] and np.allclose(colors, colors[0]):
        manifest['models'][-1]['hasVertexColorReference'] = True
        manifest['models'][-1]['vertexColorReference'] = dict(zip('rgba', [float(v) for v in colors[0]]))
    log('Exported', file)

# Bake procedural rig curves into explicit keys; keep non-armature geometry evaluated.
from mathutils import Vector, Quaternion
for rig_name, meshes in wind_meshes.items():
    source_rig = wind_rigs[rig_name]
    rig = source_rig.copy()
    rig.data = source_rig.data.copy()
    rig.animation_data_clear()
    rig.name = 'Wind_' + rig_name
    rig.parent = None
    rig.matrix_world = source_rig.matrix_world.copy()
    rig.hide_viewport = False
    rig.hide_render = False
    export_scene.collection.objects.link(rig)
    rig.hide_set(False)
    for bone in rig.pose.bones:
        for constraint in list(bone.constraints):
            bone.constraints.remove(constraint)
        bone.rotation_mode = 'QUATERNION'
    # Retain a small set of spatially useful branch joints. Removed weights go to
    # the closest retained ancestor, preserving the total weight per vertex.
    influence = {bone.name: 0.0 for bone in source_rig.data.bones}
    for obj in meshes:
        names = [g.name for g in obj.vertex_groups]
        for vertex in obj.data.vertices:
            for weight in vertex.groups:
                if names[weight.group] in influence:
                    influence[names[weight.group]] += weight.weight
    bones = list(source_rig.data.bones)
    for bone in reversed(bones):
        if bone.parent: influence[bone.parent.name] += influence[bone.name]
    retained = {bone.name for bone in bones if not bone.parent}
    while len(retained) < min(20, len(bones)):
        def score(bone):
            ancestor = bone.parent
            while ancestor and ancestor.name not in retained: ancestor = ancestor.parent
            distance = (bone.head_local - ancestor.head_local).length_squared if ancestor else 0
            return influence[bone.name] * distance
        candidates = [bone for bone in bones if bone.name not in retained]
        retained.add(max(candidates, key=score).name)
    remap = {}
    for bone in bones:
        ancestor = bone
        while ancestor.name not in retained: ancestor = ancestor.parent
        remap[bone.name] = ancestor.name
    bpy.context.window.scene = export_scene
    bpy.ops.object.select_all(action='DESELECT')
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.object.mode_set(mode='EDIT')
    for bone in list(rig.data.edit_bones):
        if bone.name not in retained:
            rig.data.edit_bones.remove(bone)
    # Rebuild reduced hierarchy explicitly, keeping original armature-space rest poses.
    for bone in rig.data.edit_bones:
        original = source_rig.data.bones[bone.name]
        parent = original.parent
        while parent and parent.name not in retained: parent = parent.parent
        bone.parent = rig.data.edit_bones.get(parent.name) if parent else None
        bone.use_connect = False
        bone.matrix = original.matrix_local
    bpy.ops.object.mode_set(mode='OBJECT')
    for obj in meshes:
        names = [g.name for g in obj.vertex_groups]
        batches = {}
        for vertex in obj.data.vertices:
            weights = {}
            for weight in vertex.groups:
                target = remap.get(names[weight.group])
                if target: weights[target] = weights.get(target, 0) + weight.weight
            total = sum(weights.values())
            assert total > 0, (obj.name, vertex.index)
            for name, weight in weights.items():
                batches.setdefault((name, round(weight / total, 6)), []).append(vertex.index)
        obj.vertex_groups.clear()
        groups = {name: obj.vertex_groups.new(name=name) for name in sorted(retained)}
        for (name, weight), indices in batches.items(): groups[name].add(indices, weight, 'REPLACE')
    first = source_scene.frame_start
    fps = source_scene.render.fps / source_scene.render.fps_base
    last = first + round(fps * 3)
    export_scene.frame_start, export_scene.frame_end = first, last
    export_scene.render.fps = source_scene.render.fps
    export_scene.render.fps_base = source_scene.render.fps_base
    def reduced_pose(name):
        bone = rig.data.bones[name]
        matrix = source_rig.pose.bones[name].matrix
        if bone.parent:
            return bone.convert_local_to_pose(matrix, bone.matrix_local,
                parent_matrix=source_rig.pose.bones[bone.parent.name].matrix,
                parent_matrix_local=bone.parent.matrix_local, invert=True).decompose()
        return bone.convert_local_to_pose(matrix, bone.matrix_local, invert=True).decompose()
    bpy.context.window.scene = source_scene
    source_scene.frame_set(first)
    bpy.context.view_layer.update()
    initial = {name: reduced_pose(name) for name in retained}
    maximum_motion = 0.0
    for frame in range(first, last + 1, 2):
        bpy.context.window.scene = source_scene
        source_scene.frame_set(frame)
        bpy.context.view_layer.update()
        blend = max(0, (frame - (last - fps * .75)) / (fps * .75))
        blend = min(1, blend * blend * (3 - 2 * blend))
        for bone in rig.pose.bones:
            loc, rot, scale = reduced_pose(bone.name)
            start_loc, start_rot, start_scale = initial[bone.name]
            maximum_motion = max(maximum_motion, rot.rotation_difference(start_rot).angle)
            bone.location = loc.lerp(start_loc, blend)
            bone.rotation_quaternion = rot.slerp(start_rot, blend)
            bone.scale = scale.lerp(start_scale, blend)
            bone.keyframe_insert('location', frame=frame, group=bone.name)
            bone.keyframe_insert('rotation_quaternion', frame=frame, group=bone.name)
            bone.keyframe_insert('scale', frame=frame, group=bone.name)
    assert maximum_motion > .0001, ('No wind motion', rig_name)
    rig.animation_data.action.name = safe(rig_name) + '_Wind'
    for obj in meshes:
        modifier = obj.modifiers.new('Wind Skinning', 'ARMATURE')
        modifier.object = rig
        assert any(v.groups for v in obj.data.vertices), ('Missing weights', obj.name)
    bpy.context.window.scene = export_scene
    export_scene.frame_set(first)
    bpy.ops.object.select_all(action='DESELECT')
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    for obj in meshes:
        obj.select_set(True)
    filename = safe(rig_name) + '_Wind.fbx'
    # Geometry is stored once; the separate rig/clip asset makes the wind budget explicit.
    bpy.ops.export_scene.fbx(filepath=str(FBX / filename), use_selection=True,
        object_types={'MESH', 'ARMATURE'}, use_mesh_modifiers=True, use_triangles=True,
        use_tspace=False, mesh_smooth_type='OFF', colors_type='LINEAR', bake_anim=False,
        add_leaf_bones=False, axis_forward='-Z', axis_up='Y', apply_unit_scale=True, path_mode='STRIP')
    for obj in meshes: obj.select_set(False)
    wind_file = safe(rig_name) + '_WindClip.fbx'
    bpy.ops.export_scene.fbx(filepath=str(FBX / wind_file), use_selection=True,
        object_types={'ARMATURE'}, bake_anim=True, bake_anim_use_all_actions=False,
        bake_anim_use_nla_strips=False, bake_anim_use_all_bones=True,
        bake_anim_force_startend_keying=True, bake_anim_step=2, bake_anim_simplify_factor=1,
        add_leaf_bones=False, axis_forward='-Z', axis_up='Y', apply_unit_scale=True)
    source_names = {obj['SourceObject'] for obj in meshes}
    records = [m for m in manifest['models'] if m['name'] in source_names]
    manifest['models'] = [m for m in manifest['models'] if m['name'] not in source_names]
    manifest['models'].append({'file': filename, 'name': safe(rig_name) + '_Wind',
        'animated': True, 'windFile': wind_file,
        'staticGeometryBytes': sum((FBX / m['file']).stat().st_size for m in records),
        'skinnedGeometryBytes': (FBX / filename).stat().st_size, 'vertices': sum(m['vertices'] for m in records),
        'triangles': sum(m['triangles'] for m in records),
        'materials': sorted({mat for m in records for mat in m['materials']}),
        'bones': len(rig.data.bones), 'firstFrame': first, 'lastFrame': last,
        'maximumMotionRadians': maximum_motion})
    log('Exported wind rig', filename, maximum_motion, 'radians')
source_scene.frame_set(source_frame)
bpy.context.window.scene = export_scene

# Camera and lights use FBX's coordinate conversion too, avoiding ad-hoc Euler conversions.
bpy.ops.object.select_all(action='DESELECT')
for source in source_scene.objects:
    if source.type not in {'LIGHT', 'CAMERA'} or source.hide_render:
        continue
    obj = source.copy()
    obj.data = source.data.copy()
    obj.parent = None
    obj.matrix_world = source.matrix_world.copy()
    export_scene.collection.objects.link(obj)
    obj.select_set(True)
    if source == source_scene.camera:
        export_scene.camera = obj
bpy.ops.export_scene.fbx(filepath=str(FBX / 'SceneRig.fbx'), use_selection=True,
    object_types={'CAMERA', 'LIGHT'}, bake_anim=False, axis_forward='-Z', axis_up='Y', apply_unit_scale=True)
world = source_scene.world
if world and world.node_tree:
    environment = next((n for n in world.node_tree.nodes if n.type == 'TEX_ENVIRONMENT' and n.image), None)
    if environment:
        import shutil
        panorama_path = bpy.path.abspath(environment.image.filepath)
        if Path(panorama_path).is_file() and not environment.image.packed_file:
            shutil.copy2(panorama_path, TEXTURES / 'Panorama.png')
        else:
            environment.image.pixels[0]
            copy = environment.image.copy()
            copy.file_format = 'PNG'
            copy.filepath_raw = str(TEXTURES / 'Panorama.png')
            copy.save()
        manifest['panorama'] = 'Panorama.png'
        mapping = next((n for n in world.node_tree.nodes if n.type == 'MAPPING'), None)
        manifest['panoramaRotation'] = math.degrees(mapping.inputs['Rotation'].default_value.z) if mapping else 0
        if mapping:
            from mathutils import Matrix
            transform = mapping.inputs['Rotation'].default_value.to_matrix() @ Matrix.Diagonal(mapping.inputs['Scale'].default_value)
            manifest['panoramaMapRows'] = [list(transform[i]) + [mapping.inputs['Location'].default_value[i]] for i in range(3)]
            for name, row in zip(['panoramaMapX', 'panoramaMapY', 'panoramaMapZ'], manifest['panoramaMapRows']):
                manifest[name] = dict(zip('xyzw', row))
        background = next((n for n in world.node_tree.nodes if n.type == 'BACKGROUND'), None)
        manifest['environmentStrength'] = background.inputs['Strength'].default_value if background else 1
manifest['windBytes'] = sum((FBX / m['windFile']).stat().st_size for m in manifest['models'] if m.get('animated'))
manifest['windGeometryOverheadBytes'] = max(0, sum(m['skinnedGeometryBytes'] - m['staticGeometryBytes'] for m in manifest['models'] if m.get('animated')))
assert manifest['windBytes'] + manifest['windGeometryOverheadBytes'] < 10_000_000, manifest['windBytes']
manifest['notes'] = ['Geometry modifiers and leaf flutter are frozen; foreground armatures retain baked looping wind clips.',
    'SurfaceData UV channel 2 stores texture-array layer and emission. Do not regenerate this channel.',
    'Vertex RGB is linear albedo; vertex alpha is roughness. Opacity comes from the texture alpha.',
    'PBR Surface texture channels: R metallic, G roughness. Normal textures contain OpenGL tangent normals.']
manifest['totalVertices'] = sum(m['vertices'] for m in manifest['models'])
manifest['totalTriangles'] = sum(m['triangles'] for m in manifest['models'])
(DEST / 'Export.json').write_text(json.dumps(manifest, indent=2))
log('COMPLETE', manifest['totalVertices'], 'vertices', manifest['totalTriangles'], 'triangles')
