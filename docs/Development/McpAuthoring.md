# Effekseer MCP authoring

Launch the desktop editor with `--mcp` or start the MCP server from its dock.
The default Streamable HTTP endpoint is `http://127.0.0.1:37260/mcp`.
Use `--mcp-port 37287` to choose a different port. The server edits the active
document and shares its undo history with the GUI.

Start with `get_capabilities` and `list_nodes`. Replace the example IDs below
with live IDs. Refresh them after creating, opening or importing a document.
Each example shows the arguments for one MCP tool call.

## Validate a project and inspect its curves

`open_effect` returns `curveWarnings` after Core parses the document.
Call `validate_effect` with `{}` after edits and again after reopening the
saved file. The report includes node and active channel counts, key totals,
asset reference counts, `passed` and a list of issues. Each node issue
identifies the node by ID, name and tree path. Use `checkAssets: false`
to skip the asset scan. Checks also cover missing renderers on leaf nodes,
zero scale, invalid lifetime ranges, GPU parameters and LOD masks.

An `emptyCurve` warning means that every channel controlled by an active
F-curve selector has zero keys. A scale animation using only Y is valid.
In particular, a legacy XML file with keys under `ScalingValues/FCurve/Keys`
can load successfully and still lose all three axes. The expected path
is `ScalingValues/FCurve/FCurve/Keys`. Inspect the loaded values before
saving over the source. Validation reports possible problems and never
repairs or overwrites a file.

Call `inspect_curves_batch` with `{}` for active channels across the tree,
or request a subset with samples.

```json
{
  "channels": ["scale.x", "scale.y", "scale.z"],
  "sampleFrames": [0, 27, 58],
  "includeKeys": true
}
```

Each row includes the node, channel, timeline, key count and first and
last key frames when present. Samples follow input order. Use up to 32
sample positions in the channel's units, frames for `Time` and lifetime
percentages for `Percent`. Set `activeOnly: false` to include dormant
channels. Filter nodes with `ids`. Follow `nextOffset` using `offset`
with the same filters. The default limit is 1024 channels, maximum 4096.
Detailed output supports up to 32768 keys per page.

For advanced texture UVs, prefix `uvStart.x`, `uvStart.y`, `uvSize.x` or
`uvSize.y` with `alpha.`, `uvDistortion.`, `blend.`, `blendAlpha.` or
`blendUvDistortion.`. Enable the slot with `set_texture` to activate its
curves. The main color texture uses the unprefixed names.

## Build a complete tree with create_effect_from_json

Pass a JSON object with ordered node specs. The editor constructs the nodes
and keys through Core. The operation replaces the current hierarchy in one
undo step and retains the file path, timeline and unspecified global settings.
Use `new_effect` first for a blank document. Save pending edits first.
Replacing an unsaved hierarchy requires explicit `discardChanges: true`.
No file is written until you call `save_effect`.

```json
{
  "effectProperties": {"Global.RandomSeed": 72},
  "nodes": [
    {"name": "Pivot", "key": "root", "renderer": "None"},
    {
      "name": "Wind trails", "parentKey": "root", "renderer": "Sprite",
      "curves": [{
        "channel": "scale.y", "timeline": "Time", "sampling": 1,
        "keys": [{"frame": 0, "value": 1.1}, {"frame": 27, "value": 3.54}, {"frame": 58, "value": 3.23}]
      }]
    }
  ]
}
```

Use the same fields as `configure_nodes_batch` for 1–256 nodes. Omit
`id` and `parentId`. Omit `parentKey` at the top level. Child nodes refer
to an earlier unique `key`. On failure the original tree, effect properties
and redo history survive. The result identifies new nodes in input order.

## Generate static or animated geometry

`generate_mesh` produces an editable project's external `.efkmodel` asset.
Use an existing local directory and give an absolute path for unsaved
projects. In a saved project, paths can be relative to its directory.
The following Python calls use the smoke test's `editor.call` helper.

```python
call = editor.call
blade = call("generate_mesh", kind="slash", path="arc.efkmodel",
             radius=2.5, width=0.6, arcDegrees=170, segments=80)
call("configure_nodes_batch", nodes=[dict(
    parentId=call("get_capabilities")["rootId"], name="Arc", renderer="Model",
    rendererSettings=dict(modelPath=blade["path"], culling="Double"))])
call("generate_mesh", kind="vortex", path="wind.efkmodel",
     radius=1.5, width=0.25, height=4, turns=2.5, segments=96)
call("generate_mesh", kind="crystal", path="ice.efkmodel", radius=0.4, height=2, segments=6)
call("generate_mesh", kind="custom", path="moving.efkmodel",
     vertices=[[-1, 0, 0], [1, 0, 0], [0, 1, 0]], triangles=[[0, 1, 2]],
     uvs=[[0, 1], [1, 1], [0.5, 0]], colors=[[255, 255, 255, 255]] * 3,
     additionalFrames=[[[-1, 0, 0], [1, 0, 0], [0, 2, 0]]])
```

The slash lies in XY. The vortex and crystal rise along +Y. Use 3–1024
segments and a band width smaller than the radius. For custom geometry,
provide 3–65535 XYZ vertices and 1–131072 zero-based triangles. Winding
determines the normals. Duplicate vertices at hard edges and UV seams.
Optional UV pairs and RGBA bytes are per vertex. Each extra frame supplies
new positions with the same topology. The limit is 256 frames and one million
vertices plus triangles summed over all frames. Degenerate triangles and
unused vertices are rejected. File replacement requires `overwrite: true`
and takes place only after every frame succeeds.

## Compare versions without switching documents

Call `compare_effects` on two saved projects, or omit `candidatePath` to
compare with the current in-memory effect including unsaved edits.

```json
{
  "baselinePath": "before.efkproj", "candidatePath": "after.efkefc",
  "frames": [12, 27, 60], "width": 480, "height": 270,
  "seed": 1, "tolerance": 0.005, "outputPath": "comparison.png"
}
```

Both saved formats are loaded into isolated copies of Core and exported
from their editable data. Each pair uses the same camera, environment, seed
and default preview behavior. Set equal project seeds for reproducibility.
The active document, history and playback stay in place. The optional PNG
has one row per requested frame and three columns showing the baseline,
candidate and absolute RGB difference. Use `overwrite: true` to replace it.

Each row reports changed pixel count, mean absolute RGB error normalized
to 0–1, instance count, draw calls, vertices and sampled CPU time in
microseconds. GPU time is included when available. Deltas are candidate
minus baseline. `withinTolerance` checks only the maximum frame error.
Use repeated runs on target hardware to assess timing.

Use local project files up to 64 MiB, 1–16 frame indices from 0 to 10000
with a sum up to 32000, and 16–2048 pixels per axis. The optional PNG
sheet fits within 4096 × 4096 pixels. Omit `outputPath` for metrics alone.

## Create a hierarchy with configure_nodes_batch

```json
{
  "nodes": [
    {"parentId": "<rootId>", "name": "Burst", "renderer": "None", "key": "burst"},
    {
      "parentKey": "burst",
      "name": "Embers",
      "renderer": "None",
      "common": {"life": {"min": 90}},
      "properties": {"CommonValues.LodParameter.MatchingLODs": 3}
    }
  ]
}
```

Each item accepts the settings of `configure_node`. Use `id` to edit an existing
node. Use `parentId` or an earlier item's unique `key` via `parentKey` to create
a child. Keys are local to this request. The optional `properties` map applies
after the named settings. Each node can also include `curves` in the
`set_advanced_curve` format. These apply after properties, so curve activation
selects the final mode. Optional top-level `effectProperties` applies to the
root before the first node. The entire operation shares one undo step.
The response follows input order, so `nodes[1].node.id` is the live ID
of Embers. A batch takes 1–256 items and creates one undo step when changed.
A failed edit rolls back the group and keeps prior redo history.

## Discover and set Core values

Call `get_property_schema` with the child ID.

```json
{"id": "<embersId>", "prefix": "GpuParticles.", "offset": 0, "limit": 100}
```

Use `search` for a substring such as `CustomData`. Follow `nextOffset` until
absent or null. The maximum page size is 256. Omit `id` or use the root ID
to inspect effect-wide `Global`, `Culling`, `LodValues` and `EffectBehavior`.

Pass dotted paths from the response to `set_properties`.

```json
{
  "id": "<embersId>",
  "properties": {
    "CommonValues.Life": {"min": 65, "max": 85},
    "LocationValues.Type": "Fixed",
    "LocationValues.Fixed.Location": [0, 0.25, 0],
    "RendererCommonValues.CustomData1.CustomData": "Fixed4D",
    "RendererCommonValues.CustomData1.Fixed4": [1, 0.6, 0.1, 1]
  }
}
```

- Submit 1–256 values per call. Paths and enum names are case-insensitive.
- Use the schema's `value` shape. A range also accepts a constant. Color arrays
  use the reported color space. Image, sound, model and curve paths accept
  absolute local files, paths relative to a saved project, or an empty string to clear.
- The schema includes inactive settings. Set the selector explicitly to use them.
  For example, custom data affects rendering when the material consumes it.
- Dynamic-equation targets and the base LOD are read-only. Use dedicated tools
  for F-curve keys, procedural model references, material files and uniforms.
  Arbitrary CLR member access and script execution are outside this interface.

## Set up a GPU emitter with set_gpu_particles

```json
{
  "id": "<embersId>",
  "enabled": true,
  "emitCount": 180,
  "emitPerFrame": 12,
  "lifeTime": {"min": 25, "max": 40},
  "emitShape": "Sphere",
  "direction": [0, 1, 0],
  "spread": 95,
  "initialSpeed": {"min": 0.03, "max": 0.08},
  "shapeSize": 0.12,
  "blend": "Add",
  "rgba": [255, 180, 65, 255],
  "properties": {
    "EmitShape.SphereRadius": 0.25,
    "Force.Turbulence.Octave": 3,
    "RenderColor.FadeOut": 10
  }
}
```

The GPU emitter runs alongside the regular renderer. Choose `None` for the
regular renderer to preview GPU particles alone. The optional map accepts GPU
paths with or without the `GpuParticles.` prefix. Specify each field once.
Use `set_curve` with `gpuColor.r`, `gpuColor.g`, `gpuColor.b` or `gpuColor.a` for
animated colors. Use `inspect_assets` to verify GPU texture and model references.

## Control visibility with set_lod

```json
{
  "distances": [10, 25, 50],
  "id": "<embersId>",
  "matchingLods": 3,
  "behaviour": "DontSpawnAndHide"
}
```

The effect uses up to three positive, increasing thresholds. Level 0 starts
at zero. Use `[]` to disable the optional levels. The node mask combines
bits 1, 2, 4 and 8 for levels 0 through 3. Mask 3 matches levels 0 and 1.
Outside those levels, choose `Hide`, `DontSpawn` or `DontSpawnAndHide`.
Omit the node fields for a global-only change. Omit `distances` to edit only
a node's policy.

## Create a texture and material

Use a matching build of Viewer and the editor. Save the effect first to use
relative paths, or pass absolute local paths in an existing directory. File
outputs require `overwrite: true` to replace an existing file. The document
undo stack covers node edits. It does not restore files or shader drafts.

The following Python example uses the `Editor.call` helper in
`Script/smoke_test_mcp.py`. Set `node` to a live sprite ID.

```python
call = editor.call
call("generate_texture", path="ring.png", kind="ring", radius=0.65, thickness=0.17)
call("generate_noise", path="cloud.png", kind="ridged", cells=4, seed=17)
call("compose_textures", path="orb.png", layers=[
    {"path": "ring.png"}, {"path": "cloud.png", "mode": "mask", "opacity": 0.7}])
call("generate_flipbook", path="sheet.png", kind="ring", frames=16, columns=4)

g = call("create_material_graph")["graph"]["graphId"]
for key, kind, params in [
    ("tex", "SampleTexture", {"Texture": "orb.png"}),
    ("tint", "Parameter3", {"Name": "Tint", "Value": [1, 1, 1]}),
    ("mul", "Multiply", {}),
]:
    call("add_shader_node", graphId=g, nodeId=key, type=kind, parameters=params)
call("set_shader_parameter", graphId=g, nodeId="tint", parameter="Value", value=[0.15, 0.65, 1])
for src, output, dst, pin in [
    ("tex", "RGB", "mul", "Value1"), ("tint", "Output", "mul", "Value2"),
    ("mul", "Output", "output", "Emissive"), ("tex", "A", "output", "Opacity"),
]:
    call("connect_shader_nodes", graphId=g, **{"from": src, "output": output, "to": dst, "input": pin})
call("compile_material", graphId=g, path="orb.efkmat")
call("set_material", id=node, type="File", path="orb.efkmat")
```

- `generate_texture` supports solid, glow, disc, ring, slash, spark, star and
  gradient. Use RGBA bytes and dimensions of 1–4096 pixels per axis.
- `generate_noise` produces repeating value, ridged or cellular noise.
  Set `alpha` to true for a white mask.
- `compose_textures` blends equal-sized PNGs from bottom to top. Choose
  over, add, multiply, screen or mask. Mask uses red times alpha.
- `generate_flipbook` also accepts up to 256 equal-sized PNG paths in
  `sources`. It fills a sheet row by row and returns its dimensions and grid.
- `preview_texture` accepts a PNG path and channel rgba, r, g, b or a.
  `preview_material` takes a saved material path and optional width, height
  and frame (0–99). It renders a temporary sprite at the origin through the
  current camera. Both return an MCP image block in `content`, accessible via
  `editor.rpc("tools/call", name="preview_material", arguments={"path": "orb.efkmat"})`.

Inspect pin names and parameter types with `get_core_schema(shaderType="SampleTexture")`.
Pass `graphId` to read a draft. Each server session holds up to 64 drafts,
each with up to 128 nodes including the built-in `output`. Reuse a draft
with `create_material_graph(resetGraphId=g)`. Set `replace` to true when
rewiring an occupied input. Compile before closing the server. The compiler
checks that the graph reopens, loads the runtime material and invokes the
platform material compiler (Direct3D 11 on Windows, OpenGL elsewhere).
It saves an editable `.efkmat`. Continue editing that file in the Material
Editor. Draft operations require an in-memory graph ID.

## Bind equations, edit curves and measure the preview

`get_core_schema(id=node)` reports dynamic bindings, curve channels and
property counts by group, including inactive modes. Use
`get_property_schema` for the individual fields and their limits.

```python
eq = call("set_dynamic", action="add", name="Shift", code="@O.x = @In0")
call("set_dynamic_binding", id=node, path="LocationValues.Fixed.Location",
     equationIndex=eq["equations"][-1]["index"])
call("set_advanced_curve", id=node, sample=10, curves=[
    {"channel": "scale.uniform", "timeline": "Time",
     "keys": [{"frame": 0, "value": 2}, {"frame": 20, "value": 5}]},
    {"channel": "rotation.z", "timeline": "Time", "sampling": 1,
     "keys": [{"frame": 0, "value": 0}, {"frame": 20, "value": 90}]}
])
call("animation_timeline", action="seek", frame=10)
print(call("get_performance_stats"))
```

For ranges, `equationIndex` applies to both ends unless you supply
`maxEquationIndex`. To detach, pass `clear: true` without indices. Select
the corresponding property mode separately. Curve batches validate all
channels before one undoable edit. Sibling channels share their timeline.
Additional channels include `alphaCutoff` and `customData1` or `customData2`
with suffixes x/y or r/g/b/a. Each custom data slot uses one mode at a time.

Performance counters describe the live viewer. Allow the viewport to draw
after seeking. Draw calls and vertices come from the last viewport draw.
CPU time covers update and drawing. GPU time is omitted when unavailable.
Both timings are in microseconds. The LOD mask uses the bits described above.

## Edit an existing material

Use `open_material_graph` to read the editable DATA chunk from a local
`.efkmat` (up to 16 MiB, through format 1800). It resolves relative texture
paths against the material. It also preserves node locations, preview flags,
comment sizes, descriptions, custom values and value-texture flags. Node
IDs are scoped to the returned draft. Use the IDs in the response after
every open. A failed open leaves a supplied `resetGraphId` intact.

```python
original = call("open_material_graph", path="orb.efkmat")
variant = call("edit_material_graph", graphId=original["graphId"], action="clone")
g = variant["graphId"]
tint = next(n for n in variant["nodes"] if n["parameters"].get("Name") == "Tint")
call("edit_material_graph", graphId=g, action="move", nodeId=tint["id"], x=-300, y=-200)
call("set_shader_parameter", graphId=g, nodeId=tint["id"], parameter="Value", value=[1, 0.2, 0])
call("compile_material", graphId=g, path="ember.efkmat", copyTextures=True)
call("edit_material_graph", graphId=g, action="close")
```

Use `disconnect` with a destination `nodeId` and `input`. Use `remove`
with a non-output ID to delete the node and its links. Both operations
only change the draft. Fix missing textures with `set_shader_parameter`
before compiling. Native compilation checks the graph and reports the
offending node for incompatible pins. Old material formats are upgraded
when saved. Save a separate copy to retain the original.

The default export references textures relative to the new material.
For a portable copy, set `copyTextures=true`. The result's `sidecar` is a
sibling `.textures` folder when the graph references textures. Keep that
folder with the material. Content-based names allow repeat builds to
reuse identical images without replacing modified copies. Files that
older materials might still reference are retained. This option is
required when the output and texture are on separate Windows drives.

## Build and combine texture maps

```python
call("generate_noise", path="height.png", cells=5, octaves=4, seed=19)
call("process_texture", source="height.png", operation="normal", path="normal.png", strength=5)
call("process_texture", source="height.png", operation="flow", path="flow.png", strength=3)
call("process_texture", source="height.png", operation="warp", path="clouds.png",
     displacement="flow.png", strength=12)
call("process_texture", source="clouds.png", operation="ramp", path="fire.png",
     gradient=dict(colorMarkers=[dict(position=0, r=0.4, g=0.02, b=0), dict(position=1, r=1, g=0.9, b=0.2)],
                   alphaMarkers=[dict(position=0, alpha=0), dict(position=1, alpha=1)]))
call("pack_texture_channels", path="packed.png", red=dict(path="clouds.png"),
     green=dict(path="height.png", channel="r", invert=True), alpha=dict(path="fire.png", channel="a"))
```

Inputs must have equal dimensions. Choose `r`, `g`, `b`, `a` or `luma`.
Normal and flow compute centered differences. By default samples wrap at
the boundary. Set `wrap=false` to clamp them. The warp uses bilinear
sampling with premultiplied alpha and treats RG (128,128) as neutral.
The ramp replaces alpha with the gradient's alpha. Unspecified packed
RGB channels are zero and unspecified alpha is 255.

## Check frames and performance

```python
report = call("analyze_frames", frames=[5, 15, 30], width=256, height=256,
              minCoverage=0.005, maxWhiteFraction=0.75)
for sample in report["frames"]:
    print(sample["frame"], sample["bounds"], sample["warnings"])
budget = call("profile_effect", frames=[5, 15, 30], maxDrawCalls=40, maxVertices=24000)
print(budget["passed"], budget["exceeded"])
```

Both tools take 1–16 frames inside the playback range. Choose frames
where the effect should be visible. Analysis renders a detached empty
scene with the same environment. A pixel counts as visible if any RGB
channel differs from the background by at least `threshold` (default 8
out of 255). Bounds use pixel coordinates with the origin at the top
left. Coverage is a fraction of the full image. White fraction counts
visible pixels with all three channels at least 250. Mean luma uses the
visible pixels. Edge contact, little coverage, white highlights and empty
frames are heuristic warnings. They may be intentional.

Supply a `references` list of same-size PNGs, one per frame, for regression
tests. Dimensions are 16–2048 per axis. `referenceError` and `motion` are
mean absolute RGB differences over the entire image, normalized to 0–1.
Motion compares consecutive samples in request order. A reference
difference above `tolerance` (default 0) fails the check. Use a fixed
seed, camera, environment and backend for reproducible comparisons.

Profiling temporarily seeks the live viewer and restores playback.
It compares sampled peaks with optional budgets for instances, draw
calls, vertices and CPU/GPU time in microseconds. A requested GPU
budget fails with `gpuUnavailable` when any sample lacks a timer.
Measure timings repeatedly on target hardware. A single sample depends
on the current machine, preview size and other work.

## Media exports

`export_media` stages all files beside the destination and verifies
every expected file is nonempty before publication. If replacing a frame
fails, earlier files are restored. If restoration itself fails, the
error identifies the recovery directory. Sheets support at most 16384
pixels per axis and 64 MiPixels total. Use a PNG sequence for larger
sets. H.264 requires Windows, even scaled dimensions and frequency 1–60.

## Live smoke test

Run `python Script/smoke_test_mcp.py Dev/release/Effekseer.exe` from the
repository root with a built editor and a GPU-capable desktop. The test starts
a temporary editor copy, verifies schema readback, undo and rollback, compares
near and far renders, and reopens both a project and an exported package.
It also checks that every tool returned by discovery succeeded at least
once. This counts successful calls, not exhaustive argument combinations.
Add `--materials` to import, compile and reopen the repository materials,
checking connections, parameter values and bundled texture paths. One
legacy sample, `RadiarNoise.efkmat`, refers to an absent `Particle_3.png`.
The test verifies the failure and explicitly substitutes the fixture
`Particle03.png` in the temporary draft only. Original samples stay untouched.
