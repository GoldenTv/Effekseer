#!/usr/bin/env python3
"""Exercise the editor's authoring tools over HTTP in a disposable editor copy.

Requires a built desktop editor, a GPU-particle-capable backend and Python 3.9+.
The test never connects to an existing editor's configured port.
"""

import argparse
import base64
import json
import os
from pathlib import Path
import shutil
import socket
import struct
import subprocess
import tempfile
import time
import urllib.error
import urllib.request


def check(ok, label):
    if not ok:
        raise AssertionError(label)
    print("PASS", label)


class Editor:
    def __init__(self, port):
        self.endpoint = f"http://127.0.0.1:{port}/mcp"
        self.http = urllib.request.build_opener(urllib.request.ProxyHandler({}))
        self.request_id = 0
        self.succeeded = set()

    def rpc(self, method, **params):
        self.request_id += 1
        body = json.dumps(dict(jsonrpc="2.0", id=self.request_id, method=method, params=params))
        request = urllib.request.Request(self.endpoint, body.encode(), {
            "Content-Type": "application/json", "Accept": "application/json, text/event-stream"})
        with self.http.open(request, timeout=40) as response:
            text = response.read().decode()
        reply = json.loads(next((line[5:] for line in text.splitlines() if line.startswith("data:")), text))
        if "error" in reply:
            raise RuntimeError(reply["error"])
        result = reply["result"]
        if method == "tools/call" and not result.get("isError"):
            self.succeeded.add(params["name"])
        return result

    def call(self, tool, **args):
        result = self.rpc("tools/call", name=tool, arguments=args)
        if result.get("isError"):
            raise RuntimeError(tool, result["content"][0]["text"])
        return result["structuredContent"]

    def reject(self, tool, **args):
        before = self.call("list_nodes"), self.call("get_undo_stack")
        result = self.rpc("tools/call", name=tool, arguments=args)
        after = self.call("list_nodes"), self.call("get_undo_stack")
        if not result.get("isError") or after != before:
            raise AssertionError((tool, args, result, before, after))

    def fields(self, **args):
        fields = {}
        offset = 0
        while True:
            page = self.call("get_property_schema", **args, offset=offset, limit=200)
            fields.update({p["path"]: p for p in page["properties"]})
            offset = page.get("nextOffset")
            if offset is None:
                if len(fields) != page["total"]:
                    raise AssertionError("Inconsistent property pagination")
                return fields


def exercise(editor, directory):
    call = editor.call
    reject = editor.reject
    caps = call("get_capabilities")
    tools = {t["name"] for t in editor.rpc("tools/list")["tools"]}
    expected = {"configure_nodes_batch", "set_gpu_particles", "set_lod", "set_properties", "get_property_schema"}
    check(expected <= tools == set(caps["tools"]), f"{len(tools)} live tools")
    root, node = call("list_nodes")["nodes"]
    node_id = node["id"]
    fields = editor.fields(id=node_id)
    gpu_fields = editor.fields(id=node_id, prefix="GpuParticles.")
    effect = editor.fields()
    check(fields["GpuParticles.Velocity.Spread"]["max"] == 180
          and "Circle" in gpu_fields["GpuParticles.EmitShape.Shape"]["options"]
          and not effect["LodValues.Distance0"]["writable"]
          and not any(p.startswith("Parent.") for p in fields),
          f"{len(fields)} node properties including {len(gpu_fields)} GPU, {len(effect)} effect properties")

    # Every writable default must be accepted in the shape returned by discovery.
    for target, schema in ((node_id, fields), (root["id"], effect)):
        values = [(p, f["value"]) for p, f in schema.items() if f["writable"]]
        for start in range(0, len(values), 200):
            patch = dict(values[start:start + 200])
            reply = call("set_properties", id=target, properties=patch)
            if {f["path"]: f["value"] for f in reply["properties"]} != patch:
                raise AssertionError("Property read/write mismatch")
    check(call("get_undo_stack")["undoCount"] == 0, "schema defaults round trip without new edits")

    reject("configure_node", parentId=root["id"], name="Bad", colors=[dict(rgba=[8])])
    reject("configure_nodes_batch", nodes=[dict(id=node_id, name="Undo me"),
                                          dict(parentId=node_id, name="Bad", colors=[dict(rgba=[8])])])
    reject("configure_nodes_batch", nodes=[dict(parentKey="missing", name="Unknown")])
    reject("set_properties", id=node_id, properties={"Name": "Oops", "Parent.Name": "Forbidden"})
    reject("set_properties", id=node_id, properties={"LocationValues.Fixed.Location": [1, 2]})
    reject("set_properties", id=node_id, properties={"CommonValues.Life": {"min": 100, "max": 5}})
    reject("set_properties", properties={"LodValues.Distance0": 5})
    reject("set_properties", properties={"LodValues.Lod2Enabled": True})
    reject("set_gpu_particles", id=node_id, enabled=True, spread=181)
    reject("set_gpu_particles", id=node_id, enabled=True, emitShape="Circle", properties={"EmitShape.CircleInner": 5})
    reject("set_lod", distances=[12, 6])
    reject("set_lod", id=node_id, matchingLods=16)
    check(not call("get_capabilities")["isChanged"]
          and not editor.fields(id=node_id, prefix="GpuParticles.Enabled")["GpuParticles.Enabled"]["value"],
          "invalid edits preserve values, clean state and history")

    batch = [dict(parentId=root["id"], name=f"Layer {i}", renderer="None",
                  properties={"CommonValues.Life": 30}) for i in range(256)]
    start = time.monotonic()
    result = call("configure_nodes_batch", nodes=batch)
    elapsed = time.monotonic() - start
    check(len(result["nodes"]) == 256 and result["history"]["undoCount"] == 1,
          f"256 nodes in one undo step ({elapsed:.3f}s)")
    call("undo")
    reject("configure_nodes_batch", nodes=[dict(id=node_id, name="Changed"), dict(id="missing")])
    call("redo")
    check(len(call("list_nodes")["nodes"]) == 258, "redo survives a failed batch")
    call("undo")

    result = call("configure_nodes_batch", nodes=[
        dict(id=node_id, name="Container", renderer="None", key="group"),
        dict(parentKey="group", name="Emitter", renderer="None", key="child",
             common={"life": {"min": 80}}, properties={"CommonValues.LodParameter.MatchingLODs": 3}),
        dict(parentKey="child", name="Nested", renderer="None")])
    ids = [row["node"]["id"] for row in result["nodes"]]
    child = ids[1]
    call("undo")
    check(call("list_nodes")["nodes"] == [root, node], "nested batch undo")
    call("redo")
    check([n["id"] for n in call("list_nodes")["nodes"][1:]] == ids
          and result["nodes"][2]["node"]["parentId"] == child, "nested batch redo and stable IDs")
    custom = "RendererCommonValues.CustomData1."
    patch = {custom + "CustomData": "Fixed4D", custom + "Fixed4": [1, 2, 3, 4],
             "LocationValues.Fixed.Location": [0.25, 0, 0], "CommonValues.Life": {"min": 60, "max": 70}}
    call("set_properties", id=child, properties=patch)
    call("set_properties", properties={"Global.RandomSeed": 21})
    reject("set_properties", id=child, properties={custom + "Fixed4": [9]*4, "DrawingValues.Type": "Invalid"})
    check(editor.fields(id=child, search="CustomData1.Fixed4")[custom + "Fixed4"]["value"] == [1, 2, 3, 4],
          "custom data rollback")
    call("set_environment", gridShown=False, backgroundColor=[0, 0, 0, 255])
    call("set_camera", angleX=0, angleY=0, distance=10)

    def render(name):
        path = directory / (name + ".png")
        call("export_media", path=str(path), width=192, height=192, startFrame=12, endFrame=12, horizontalCount=1)
        return path.read_bytes()

    empty = render("empty")
    gpu = call("set_gpu_particles", id=child, enabled=True, emitCount=180, emitPerFrame=12, spread=95,
               lifeTime={"min": 30}, initialSpeed={"min": 0.03}, shapeSize=0.2, rgba=[50, 190, 255, 255],
               properties={"Force.Turbulence.Octave": 3, "RenderColor.FadeOut": 10})
    check(gpu["enabled"] and gpu["lifeTime"]["max"] == 30 and render("visible") != empty, "GPU-only render")
    call("set_lod", distances=[2, 20, 30], id=child, matchingLods=1, behaviour="DontSpawnAndHide")
    check(render("far") == empty, "far LOD suppresses GPU emitter on first recorded frame")
    call("set_lod", distances=[16, 20, 30])
    check(render("near") != empty, "near LOD renders GPU emitter")
    keys = [dict(frame=0, value=255), dict(frame=25, value=0)]
    call("set_curve", id=child, channel="gpuColor.a", timeline="Time", keys=keys)
    check(call("get_curve", id=child, channel="gpuColor.a", sample=10)["sample"] == 153, "GPU color curve")
    texture = Path(__file__).resolve().parents[1] / "Release/Sample/01_AndrewFM01/Texture/starpart_.png"
    shutil.copyfile(texture, directory / "star.png")
    call("set_gpu_particles", id=child, colorTexture=str(directory / "star.png"))
    project = directory / "test.efkefc"
    package = directory / "test.efkpkg"
    call("save_effect", path=str(project))
    call("export_effect", path=str(package))
    for source in ("project", "package"):
        if source == "project":
            call("open_effect", path=str(project))
        else:
            call("import_package", path=str(package), extractDirectory=str(directory / "imported"), openEffect="0")
        child = call("list_nodes")["nodes"][2]["id"]
        current = editor.fields(id=child)
        global_fields = editor.fields()
        refs = call("inspect_assets")["references"]
        check(all(current[p]["value"] == v for p, v in patch.items())
              and current["GpuParticles.Enabled"]["value"]
              and current["GpuParticles.Force.Turbulence.Octave"]["value"] == 3
              and current["CommonValues.LodParameter.LodBehaviour"]["value"] == "DontSpawnAndHide"
              and global_fields["LodValues.Distance1"]["value"] == 16
              and global_fields["Global.RandomSeed"]["value"] == 21
              and call("get_curve", id=child, channel="gpuColor.a")["active"]
              and any(r["slot"] == "gpu.color" and r["exists"] for r in refs),
              f"{source} round trip with GPU texture, curve, LOD and custom properties")


def exercise_authoring(editor, directory):
    call, reject = editor.call, editor.reject

    def image(tool, **args):
        result = editor.rpc("tools/call", name=tool, arguments=args)
        if result.get("isError"):
            raise RuntimeError(tool, result["content"])
        block = next(b for b in result["content"] if b["type"] == "image")
        png = base64.b64decode(block["data"], validate=True)
        if block["mimeType"] != "image/png" or not png.startswith(b"\x89PNG\r\n\x1a\n"):
            raise AssertionError(tool)
        return png

    call("new_effect")
    initial = call("list_nodes"), call("get_undo_stack")
    node = initial[0]["nodes"][1]["id"]
    schema = call("get_core_schema", id=node, shaderType="SampleTexture")
    location = "LocationValues.Fixed.Location"
    check("Multiply" in schema["shaderTypes"] and "RGB" in schema["shader"]["outputs"]
          and "alphaCutoff" in schema["curveChannels"]
          and any(b["path"] == location for b in schema["dynamicBindings"]), "native pins, channels and binding targets")

    ring, noise, orb, sheet = [str(directory / f"{s}.png") for s in ("ring", "noise", "orb", "sheet")]
    call("generate_texture", path=ring, kind="ring", width=96, height=96)
    reject("generate_texture", path=ring)
    reject("generate_texture", path=orb, width=4097)
    opts = dict(path=noise, seed=17, kind="ridged", width=96, height=96)
    call("generate_noise", **opts)
    first = Path(noise).read_bytes()
    call("generate_noise", **opts, overwrite=True)
    check(first == Path(noise).read_bytes(), "seeded noise is reproducible")
    call("compose_textures", path=orb, layers=[dict(path=ring), dict(path=noise, mode="mask")])
    check(image("preview_texture", path=ring, channel="a") != image("preview_texture", path=orb, channel="a"),
          "texture mask changes the alpha channel")
    packed = call("generate_flipbook", path=sheet, sources=[ring, orb])
    animated = call("generate_flipbook", path=sheet, frames=5, columns=3, frameSize=32, overwrite=True)
    check((packed["width"], packed["height"]) == (192, 96) and (animated["width"], animated["height"]) == (96, 64),
          "packed and generated flipbooks")
    reject("compose_textures", path=ring, overwrite=True, layers=[dict(path=sheet), dict(path=orb)])

    mat = str(directory / "orb.efkmat")
    graph = call("create_material_graph")["graph"]["graphId"]
    reject("compile_material", graphId=graph, path=mat)
    for key, kind, params in [("tex", "SampleTexture", {"Texture": orb}),
                              ("tint", "Parameter3", {"Name": "Tint", "Value": [1, 0, 0]}),
                              ("mul", "Multiply", {})]:
        call("add_shader_node", graphId=graph, nodeId=key, type=kind, parameters=params)
    for src, pin, dst, inp in [("tex", "RGB", "mul", "Value1"), ("tint", "Output", "mul", "Value2"),
                               ("mul", "Output", "output", "Emissive"), ("tex", "A", "output", "Opacity")]:
        call("connect_shader_nodes", graphId=graph, **{"from": src, "output": pin, "to": dst, "input": inp})
    reject("set_shader_parameter", graphId=graph, nodeId="tint", parameter="Value", value=[1, 2])
    reject("connect_shader_nodes", graphId=graph, **{"from": "mul", "to": "mul", "input": "Value1", "replace": True})
    check(len(call("get_core_schema", graphId=graph)["graph"]["links"]) == 4, "invalid edge leaves draft intact")
    call("compile_material", graphId=graph, path=mat)
    red = image("preview_material", path=mat, width=192, height=192)
    call("set_shader_parameter", graphId=graph, nodeId="tint", parameter="Value", value=[0, 0.5, 1])
    reject("compile_material", graphId=graph, path=mat)
    call("compile_material", graphId=graph, path=mat, overwrite=True)
    blue = image("preview_material", path=mat, width=192, height=192)
    check(red != blue and initial == (call("list_nodes"), call("get_undo_stack")),
          "recompiled material changes the rendered image without editing the document")

    draft = call("open_material_graph", path=mat)
    reopened = draft["graphId"]
    ids = {n["type"]: n["id"] for n in draft["nodes"]}
    copy = str(directory / "roundtrip.efkmat")
    call("compile_material", graphId=reopened, path=copy)
    check(len(draft["links"]) == 4 and image("preview_material", path=copy, width=192, height=192) == blue,
          "native DATA import preserves textured shader output")
    bad = directory / "broken.efkmat"
    bad.write_bytes(Path(mat).read_bytes()[:-3])
    reject("open_material_graph", path=str(bad), resetGraphId=reopened)
    reject("edit_material_graph", graphId=reopened, action="remove", nodeId="output")
    clone = call("edit_material_graph", graphId=reopened, action="clone")["graphId"]
    moved = call("edit_material_graph", graphId=clone, action="move", nodeId="output", x=321, y=-5)
    call("edit_material_graph", graphId=clone, action="disconnect", nodeId="output", input="Opacity")
    removed = call("edit_material_graph", graphId=clone, action="remove", nodeId=ids["Parameter3"])
    call("edit_material_graph", graphId=clone, action="close")
    reject("get_core_schema", graphId=clone)
    check(any(n["id"] == "output" and n["x"] == 321 for n in moved["nodes"]) and len(removed["links"]) == 2
          and call("get_core_schema", graphId=reopened)["graph"] == draft, "draft isolation and failed import rollback")
    call("set_shader_parameter", graphId=reopened, nodeId=ids["Parameter3"], parameter="Value", value=[1, 0, 0])
    call("compile_material", graphId=reopened, path=copy, overwrite=True)
    check(image("preview_material", path=copy, width=192, height=192) == red, "reopened shader accepts edits")

    # Exercise DATA metadata that the Material Editor can set independently of shader parameters.
    raw = Path(mat).read_bytes()
    start = raw.index(b"DATA")
    meta = json.loads(raw[start + 8:-1])
    meta["CustomData"][0]["Value2"] = 0.25
    meta["CustomDataDescs"][0][0]["Detail"] = "Wind speed"
    meta["Textures"][0]["Type"] = 1
    output = next(n for n in meta["Nodes"] if n["Type"] == "Output")
    output["Descs"][0]["Summary"] = "Emission"
    output["IsPreviewOpened"] = False
    payload = json.dumps(meta).encode() + b"\0"
    custom = directory / "metadata.efkmat"
    custom.write_bytes(raw[:start + 4] + struct.pack("<I", len(payload)) + payload)
    opened = call("open_material_graph", path=str(custom))
    call("compile_material", graphId=opened["graphId"], path=copy, overwrite=True)
    again = call("open_material_graph", path=copy)
    output = next(n for n in again["nodes"] if n["type"] == "Output")
    check(output["summary"] == "Emission" and not output["preview"]
          and again["customData"][0]["values"][1] == 0.25 and again["customData"][0]["detail"] == "Wind speed"
          and len(again["valueTextures"]) == 1, "editor descriptions, custom data, preview and texture type preserved")

    material = call("set_material", id=node, type="File", path=mat)
    check(material["uniforms"][0]["values"] == [0, 0.5, 1], "material exposes the edited uniform")
    key = material["uniforms"][0]["key"]
    changed = call("set_material_parameter", id=node, key=key, values=[0.4, 0, 1])
    check(changed["uniforms"][0]["values"] == [0.4, 0, 1], "effect uniform override")
    call("set_dynamic", action="add", name="Offset", inputs=[0], code="@O.x = @In0")
    reject("set_dynamic_binding", id=node, path=location, equationIndex=99)
    life = call("set_dynamic_binding", id=node, path="CommonValues.Life", equationIndex=0)
    cleared = call("set_dynamic_binding", id=node, path="CommonValues.Life", clear=True)
    check(life["maxEquationIndex"] == 0 and not cleared["enabled"], "range binding and removal")
    call("set_dynamic_binding", id=node, path=location, equationIndex=0)
    reject("set_properties", id=node, properties={location: [1, 2, 3]})
    keys = [dict(frame=0, value=0), dict(frame=20, value=1)]
    curves = [dict(channel="customData1.x", keys=keys, timeline="Time", sampling=2),
              dict(channel="alphaCutoff", keys=keys, timeline="Time"),
              dict(channel="scale.uniform", keys=[dict(frame=0, value=4), dict(frame=20, value=6)], timeline="Time")]
    reject("set_advanced_curve", id=node, curves=curves + [dict(channel="scale.x", keys=keys)])
    reject("set_advanced_curve", id=node, curves=curves + [dict(channel="customData1.y", keys=keys, timeline="Percent")])
    result = call("set_advanced_curve", id=node, curves=curves, sample=10)
    check([c["sample"] for c in result["curves"]] == [0.5, 0.5, 5], "multi-channel curve sampling")
    call("undo")
    check(all(not call("get_curve", id=node, channel=c["channel"])["active"] for c in curves), "one-step curve undo")
    call("redo")
    project = str(directory / "orb.efkefc")
    package = str(directory / "orb.efkpkg")
    call("save_effect", path=project)
    call("export_effect", path=package)
    call("open_effect", path=project)
    node = call("list_nodes")["nodes"][1]["id"]
    bindings = call("get_core_schema", id=node)["dynamicBindings"]
    check(any(b["path"] == location and b["enabled"] and b["equationIndex"] == 0 for b in bindings)
          and all(call("get_curve", id=node, channel=c["channel"])["active"] for c in curves),
          "binding and curves survive save and reopen")
    call("animation_timeline", action="seek", frame=6)
    deadline = time.monotonic() + 4
    while True:
        stats = call("get_performance_stats")
        if stats["drawCalls"] or time.monotonic() > deadline:
            break
        time.sleep(0.05)
    check(stats["paused"] and not stats["playing"] and stats["frame"] == 6 and stats["instances"] > 0
          and stats["drawCalls"] > 0 and stats["vertices"] >= 4, "live viewport counters and paused timeline")
    frame = image("capture_frames", frames=[6], width=192, height=192)
    imported = call("import_package", path=package, extractDirectory=str(directory / "reopen"), openEffect="0")
    check({Path(p).name for p in imported["resources"]} == {"orb.png", "orb.efkmat"}
          and frame == image("capture_frames", frames=[6], width=192, height=192),
          "material and texture survive package import with identical rendered frame")


def exercise_editor(editor, directory):
    call, reject = editor.call, editor.reject
    call("new_effect", discardChanges=True)
    root, first = call("list_nodes")["nodes"]
    node = first["id"]
    call("reset_camera")
    call("set_camera", distance=10, angleX=0, angleY=0)
    call("set_environment", gridShown=False, groundShown=False, backgroundColor=[17, 34, 51, 255])
    check(call("get_camera")["distance"] == 10 and call("get_environment")["backgroundColor"][:3] == [17, 34, 51],
          "camera and environment readback")
    call("set_timeline_range", startFrame=0, endFrame=64, isLoop=False)
    call("animation_timeline", action="seek", frame=6)
    initial = call("animation_timeline")
    check(initial["end"] == 64 and not initial["isLoop"], "custom timeline range")
    call("configure_node", id=node, name="Probe", renderer="None")
    empty = call("analyze_frames", frames=[3], width=128, height=128)
    check(not empty["passed"] and empty["frames"][0]["warnings"] == ["empty"],
          "empty frame detection on nonblack background")
    call("set_renderer", id=node, renderer="Sprite")
    call("set_color", id=node, mode="Fixed", rgba=[64, 140, 220, 255])
    call("set_common", id=node, life={"min": 60})
    call("set_motion", id=node, property="scale", mode="Fixed", fixedValue=[3, 3, 3])
    opts = dict(width=128, height=128)
    shot = editor.rpc("tools/call", name="capture_screenshot", arguments=opts)
    image = next(b for b in shot["content"] if b["type"] == "image")
    ref = directory / "ref.png"
    ref.write_bytes(base64.b64decode(image["data"], validate=True))
    report = call("analyze_frames", frames=[6, 6], references=[str(ref)] * 2, **opts)
    check(report["passed"] and report["frames"][0]["bounds"]["width"] > 0
          and report["frames"][0]["referenceError"] == 0 and report["frames"][1]["motion"] == 0,
          "visible bounds, exact screenshot reference, repeated frame and zero motion")
    call("set_motion", id=node, property="scale", mode="Fixed", fixedValue=[70, 70, 70])
    report = call("analyze_frames", frames=[6], references=[str(ref)], **opts)
    check({"referenceMismatch", "touchesEdge"} <= set(report["frames"][0]["warnings"]),
          "framing and reference regression warnings")
    call("set_color", id=node, mode="Fixed", rgba=[255] * 4)
    report = call("analyze_frames", frames=[6], **opts)
    check("whiteHighlights" in report["frames"][0]["warnings"], "white highlight detection")
    call("set_color", id=node, mode="Fixed", rgba=[64, 140, 220, 255])
    reject("analyze_frames", frames=[65])
    reject("analyze_frames", frames=[1, 2], references=[str(ref)])
    call("set_motion", id=node, property="scale", mode="Fixed", fixedValue=[2, 2, 2])
    profile = call("profile_effect", frames=[2, 8, 14], maxDrawCalls=0)
    check([s["frame"] for s in profile["samples"]] == [2, 8, 14] and profile["peakVertices"] >= 4
          and profile["exceeded"] == ["drawCalls"] and not profile["passed"]
          and call("animation_timeline") == initial, "performance budgets and paused timeline restoration")
    reject("profile_effect", frames=[1, 65])
    check(call("animation_timeline") == initial, "invalid profile leaves timeline unchanged")
    call("animation_timeline", action="stop")
    before = call("animation_timeline")
    check(call("profile_effect", frames=[0, 4, 64])["passed"] and call("animation_timeline") == before,
          "profiling start and end restores a stopped timeline")
    live = editor.rpc("tools/call", name="capture_frames", arguments=dict(frames=[2, 5]))
    check(sum(b["type"] == "image" for b in live["content"]) == 2 and call("animation_timeline") == before,
          "live viewport capture restores stopped timeline")

    keys = [dict(frame=0, value=255), dict(frame=10, value=0)]
    spec = dict(id=node, properties={"GpuParticles.Enabled": True},
                curves=[dict(channel="gpuColor.a", timeline="Time", keys=keys)])
    seed = "Global.RandomSeed"
    original = editor.fields(search=seed)[seed]["value"]
    reject("configure_nodes_batch", nodes=[spec, dict(id=node, curves=[dict(channel="invalid", keys=keys)])],
           effectProperties={seed: 101})
    check(editor.fields(search=seed)[seed]["value"] == original
          and not call("get_curve", id=node, channel="gpuColor.a")["active"], "failed global and GPU curve batch rolls back")
    call("configure_nodes_batch", effectProperties={seed: 101}, nodes=[spec])
    check(call("get_curve", id=node, channel="gpuColor.a", sample=4)["sample"] == 153
          and editor.fields(search=seed)[seed]["value"] == 101, "effect and GPU curve batch")
    call("undo")
    check(editor.fields(search=seed)[seed]["value"] == original
          and not editor.fields(id=node, search="GpuParticles.Enabled")["GpuParticles.Enabled"]["value"],
          "one-step effect and GPU batch undo")

    child = call("add_node", parentId=node, name="Emitter", renderer="Ring")["node"]["id"]
    call("update_node", id=child, name="Arc", lifeFrames=48)
    call("select_node", id=child)
    selected = call("get_node", id=child)
    clone = call("duplicate_node", id=child, name="Second")["node"]["id"]
    call("move_node", id=clone, parentId=root["id"], index=0)
    check(selected["node"]["isSelected"] and selected["lifeMin"] == 48
          and call("list_nodes")["nodes"][1]["id"] == clone, "add, select, update, duplicate and reorder")
    call("remove_node", id=clone)
    check(call("get_node", id=node)["children"] == [child], "remove only the duplicate")
    for kind, kwargs in [("Ring", {"vertexCount": 24}), ("Ribbon", {"splineDivision": 2}),
                         ("Track", {"trackSizeMiddle": 2}), ("Sprite", {"billboard": "Billboard"})]:
        call("set_renderer", id=child, renderer=kind, **kwargs)
        check(call("get_appearance", id=child)["renderer"] == kind, kind + " renderer")
    call("set_procedural_model", action="add", type="Mesh", primitiveType="Sphere", radius=1)
    models = call("get_procedural_models")["models"]
    call("set_renderer", id=child, renderer="Model", modelReference="ProceduralModel", proceduralModelIndex=models[0]["index"])
    check(call("get_appearance", id=child)["renderer"] == "Model", "procedural sphere binding")
    call("set_spawn", id=node, type="Circle", division=8, radius={"min": 1})
    call("set_force_field", id=node, slot=1, type="Gravity", gravity=[0, -0.02, 0])
    call("set_collision", id=node, groundEnabled=True, bounce={"min": 0.6})
    call("set_kill_rule", id=node, type="Sphere", sphereRadius=10)
    call("set_depth", id=node, depthOffset=1)
    call("set_sound", id=node, enabled=False)
    call("set_texture", id=node, path=str(ref), slot="color", wrap="Clamp")
    call("set_uv", id=node, mode="Fixed", start=[0, 0], size=[128, 128])
    call("set_advanced_renderer", id=node, alphaCutoffEnabled=True, alphaCutoffType="Fixed", alphaCutoffThreshold=0.2)
    props = call("get_node_properties", id=node)
    check(props["advanced"]["alphaCutoffEnabled"] and props["collision"]["groundEnabled"]
          and props["depth"]["depthOffset"] == 1 and props["spawn"]["division"] == 8
          and props["killRule"]["sphereRadius"] == 10 and not call("get_dynamic")["equations"],
          "particle motion, collision, rendering and dynamic state")
    for extension in ["efk", "glb", "gltf"]:
        dest = directory / ("release." + extension)
        call("export_effect", path=str(dest))
        check(dest.stat().st_size > 0 and (extension != "gltf" or dest.with_suffix(".bin").stat().st_size > 0),
              extension + " runtime export")
    reject("export_effect", path=str(dest))
    media = dict(width=128, height=128, startFrame=1, endFrame=3)
    for fmt, magic in [("gif", b"GIF"), ("avi", b"RIFF")] + ([("mp4", b"ftyp")] if os.name == "nt" else []):
        dest = directory / ("preview." + fmt)
        result = call("export_media", path=str(dest), format=fmt, **media)
        check(result["frameCount"] == 3 and magic in dest.read_bytes()[:12] and result["totalBytes"] == dest.stat().st_size,
              fmt + " media export")
    seq = dict(path=str(directory / "frames.png"), format="sequence", transparent="Generate2", **media)
    existing = directory / "frames.2.png"
    existing.write_bytes(b"previous")
    reject("export_media", **seq)
    check(existing.read_bytes() == b"previous" and not (directory / "frames.0.png").exists(),
          "sequence preflight preserves destination")
    if os.name == "nt":
        first = directory / "frames.0.png"
        first.write_bytes(b"first")
        with existing.open("rb"):
            reject("export_media", overwrite=True, **seq)
        check(first.read_bytes() == b"first" and existing.read_bytes() == b"previous"
              and not (directory / "frames.1.png").exists() and not (directory / "frames_add.0.png").exists(),
              "locked later file restores prior outputs and removes partial frames")
    result = call("export_media", overwrite=True, **seq)
    check(len(result["outputs"]) == 6 and all(Path(p).read_bytes().startswith(b"\x89PNG") for p in result["outputs"])
          and not list(directory.glob(".effekseer-media-*")), "all six blend and additive frames published")
    reject("export_media", path=str(directory / "large.png"), horizontalCount=2147483647, **media)
    if os.name == "nt":
        reject("export_media", path=str(directory / "odd.mp4"), format="mp4", frequency=61, **media)
    reject("new_effect")


def exercise_textures(editor, directory):
    call, reject = editor.call, editor.reject

    def solid(name, color):
        path = str(directory / (name + ".png"))
        call("generate_texture", path=path, kind="solid", width=8, height=6, rgba=color)
        return path

    def same(a, b):
        return Path(a).read_bytes() == Path(b).read_bytes()

    flat = solid("flat", [31, 63, 127, 191])
    normal = str(directory / "normal.png")
    flow = str(directory / "flow.png")
    result = str(directory / "result.png")
    call("process_texture", source=flat, path=normal, operation="normal")
    call("process_texture", source=flat, path=flow, operation="flow", channel="a")
    check(same(normal, solid("up", [128, 128, 255, 255])) and same(flow, solid("neutral", [128, 128, 128, 255])),
          "constant height produces exact normal and neutral flow pixels")
    call("pack_texture_channels", path=result, red=dict(path=flat, channel="a"), blue=dict(path=normal, channel="b"),
         green=dict(path=flat, channel="r", invert=True))
    check(same(result, solid("packed", [191, 224, 255, 255])), "channel packing with inversion and default alpha")
    gradient = dict(colorMarkers=[dict(position=0, r=0, g=0, b=1), dict(position=1, r=1, g=0, b=0)],
                    alphaMarkers=[dict(position=0, alpha=0), dict(position=1, alpha=1)])
    call("process_texture", source=flat, path=result, operation="ramp", channel="g", gradient=gradient, overwrite=True)
    check(same(result, solid("mapped", [63, 0, 192, 63])), "gradient mapping interpolates RGB and alpha")
    noise = str(directory / "height.png")
    call("generate_noise", path=noise, width=8, height=6, cells=3, seed=9)
    call("process_texture", source=noise, path=result, operation="warp", displacement=flow, overwrite=True)
    check(same(result, noise), "zero flow preserves every source pixel")
    call("process_texture", source=noise, path=flow, operation="flow", overwrite=True)
    call("process_texture", source=noise, path=result, operation="warp", displacement=flow, overwrite=True)
    check(not same(result, noise), "curl displacement changes a patterned source")
    before = Path(result).read_bytes()
    reject("process_texture", source=noise, path=result, operation="normal")
    reject("process_texture", source=noise, path=result, operation="warp", displacement=str(directory / "ring.png"), overwrite=True)
    reject("pack_texture_channels", path=result, red=dict(path=noise), alpha=dict(path=str(directory / "orb.png")), overwrite=True)
    check(before == Path(result).read_bytes(), "failed texture operations leave existing file intact")


def exercise_workflow(editor, directory):
    call, reject = editor.call, editor.reject
    call("new_effect", discardChanges=True)
    call("set_camera", angleX=0, angleY=0, distance=8, focus=[0, 0, 0])
    call("set_environment", gridShown=False, groundShown=False, backgroundColor=[8, 12, 16, 255])
    broken = directory / "lost-keys.efkproj"
    broken.write_text("""<?xml version="1.0" encoding="utf-8"?>
<EffekseerProject><Root><Name>Root</Name><Children><Node><Name>Wind trails</Name>
<ScalingValues><Type>5</Type><FCurve><Keys><Y><Key0><Frame>27</Frame><Value>3.54</Value>
</Key0></Y></Keys></FCurve></ScalingValues><Children/></Node></Children></Root>
<ToolVersion>1.80.8</ToolVersion><Version>3</Version><StartFrame>0</StartFrame>
<EndFrame>120</EndFrame><IsLoop>False</IsLoop></EffekseerProject>""", encoding="utf-8")
    opened = call("open_effect", path=str(broken), discardChanges=True)
    issue = opened["curveWarnings"][0]
    report = call("validate_effect")
    check(not report["passed"] and issue in report["issues"] and issue["code"] == "emptyCurve"
          and issue["channels"] == ["scale.x", "scale.y", "scale.z"]
          and issue["id"] == opened["nodes"][1]["id"], "lost XYZ keys flagged on open and validation")
    before = call("list_nodes")
    keys = [dict(frame=0, value=1), dict(frame=27, value=3.54)]
    nodes = [dict(name="Pivot", renderer="None", key="group"),
             dict(name="Wind", parentKey="group", curves=[dict(channel="scale.y", timeline="Time", keys=keys)])]
    reject("create_effect_from_json", nodes=nodes + [dict(parentKey="missing", name="Bad")])
    reject("create_effect_from_json", nodes=[dict(id=issue["id"], name="Bad")])
    result = call("create_effect_from_json", nodes=nodes, effectProperties={"Global.RandomSeed": 72})
    node = result["nodes"][1]["node"]
    check(result["history"]["undoCount"] == 1 and node["parentId"] == result["nodes"][0]["node"]["id"]
          and call("validate_effect")["passed"], "JSON hierarchy, partial XYZ animation and single undo")
    reject("create_effect_from_json", nodes=nodes)
    call("undo")
    check(call("list_nodes")["nodes"] == before["nodes"], "undo restores original hierarchy")
    reject("create_effect_from_json", discardChanges=True, nodes=nodes + [dict(name="Bad", key="group")])
    call("redo")
    curve = call("inspect_curves_batch", ids=[node["id"]], channels=["scale.y"],
                 sampleFrames=[0, 27], includeKeys=True)["curves"][0]
    page = call("inspect_curves_batch", limit=1)
    check(page["total"] == 3 and page["nextOffset"] == 1 and curve["keyCount"] == 2
          and len(curve["keys"]) == 2 and abs(curve["samples"][1] - 3.54) < 1e-5
          and call("inspect_curves_batch", offset=1, limit=1)["curves"][0]["channel"] == "scale.y",
          "project curve filtering, sampling, handles and pagination")
    reject("inspect_curves_batch", ids=["stale"])
    reject("inspect_curves_batch", channels=["scale.bad"])
    reject("inspect_curves_batch", limit=0)
    baseline = directory / "before.efkefc"
    call("save_effect", path=str(baseline))
    call("open_effect", path=str(baseline))
    check(call("inspect_curves_batch", channels=["scale.y"])["curves"][0]["keyCount"] == 2,
          "JSON scale keys persist across reload")
    mask = directory / "mask-uv.png"
    call("generate_texture", path=str(mask), kind="solid", width=8, height=8)
    node = call("list_nodes")["nodes"][-1]["id"]
    call("set_texture", id=node, slot="alpha", path=str(mask))
    call("set_curve", id=node, channel="alpha.uvStart.x", keys=keys)
    check(call("inspect_curves_batch", channels=["alpha.uvStart.x"])["curves"][0]["keyCount"] == 2
          and call("validate_effect")["passed"], "advanced UV curve on a single axis")
    call("set_curve", id=node, channel="alpha.uvStart.x", keys=[])
    check(any("alpha.uvStart.x" in issue.get("channels", []) for issue in call("validate_effect")["issues"]),
          "empty advanced UV group detected")
    call("set_texture", id=node, slot="alpha", path="")
    check(call("validate_effect")["passed"], "disabled UV layer excluded from curve diagnostics")
    call("create_effect_from_json", discardChanges=True, nodes=[dict(name="Unbound", renderer="Model"),
         dict(name="Empty", renderer="None"), dict(name="Flat", properties={"ScalingValues.Fixed.Scale": [0, 0, 0]})])
    issues = {i["code"]: i for i in call("validate_effect")["issues"]}
    check(issues["missingModel"]["path"] == "/0" and issues["emptyLeaf"]["path"] == "/1"
          and issues["zeroScale"]["path"] == "/2", "node paths for model, renderer and scale warnings")
    call("open_effect", path=str(baseline), discardChanges=True)

    for kind in ("slash", "vortex", "crystal"):
        mesh = call("generate_mesh", kind=kind, path=str(directory / (kind + ".efkmodel")))
        check(mesh["frames"] == 1 and mesh["trianglesPerFrame"] > 0 and Path(mesh["path"]).stat().st_size
              == 24 + mesh["verticesPerFrame"] * 60 + mesh["trianglesPerFrame"] * 12, kind + " model layout")
    custom = directory / "animated.efkmodel"
    xyz = [[-1, -1, 0], [1, -1, 0], [0, 1, 0]]
    args = dict(path=str(custom), kind="custom", vertices=xyz, triangles=[[0, 1, 2]], uvs=[[0, 1], [1, 1], [.5, 0]])
    model = call("generate_mesh", **args, additionalFrames=[xyz[:2] + [[0, 2, 0]]])
    data = custom.read_bytes()
    check(model["frames"] == 2 and struct.unpack_from("<ifiii", data) == (5, 1, 1, 2, 3)
          and struct.unpack_from("<3f", data, 32) == (0, 0, 1), "animated indexed mesh and normal")
    reject("generate_mesh", **args)
    reject("generate_mesh", **args, additionalFrames=[[[0, 0, 0]] * 3], overwrite=True)
    reject("generate_mesh", **dict(args, triangles=[[0, 1, 3]]), overwrite=True)
    check(custom.read_bytes() == data, "failed mesh writes preserve output")
    for kind in ("slash", "vortex", "animated", "crystal"):
        call("create_effect_from_json", discardChanges=True, nodes=[dict(name="Blade", renderer="Model",
             rendererSettings=dict(modelPath=str(directory / (kind + ".efkmodel")), culling="Double"))])
        check(call("validate_effect")["passed"] and call("analyze_frames", frames=[4])["frames"][0]["visiblePixels"] > 0,
              kind + " bound and visible in the viewer")
    candidate = directory / "after.efkefc"
    call("save_effect", path=str(candidate))
    call("animation_timeline", action="seek", frame=4)
    call("add_node", name="Pending", parentId=call("get_capabilities")["rootId"])
    state = call("list_nodes"), call("get_undo_stack"), call("animation_timeline"), call("get_camera")
    opts = dict(baselinePath=str(baseline), frames=[4, 27], width=96, height=80)
    same = call("compare_effects", **opts, candidatePath=str(baseline))
    sheet = directory / "comparison.png"
    diff = call("compare_effects", **opts, candidatePath=str(candidate), outputPath=str(sheet))
    live = call("compare_effects", **opts)
    check(same["withinTolerance"] and same["maxMeanRgbError"] == 0
          and not diff["withinTolerance"] and live["maxMeanRgbError"] > 0
          and struct.unpack_from(">II", sheet.read_bytes(), 16) == (288, 160)
          and all(row["candidate"]["drawCalls"] > 0 and row["candidate"]["vertices"] > 0
                  and row["delta"]["vertices"] == row["candidate"]["vertices"] - row["baseline"]["vertices"]
                  for row in diff["frames"]), "detached file/live comparison, RGB difference sheet and render counters")
    reject("compare_effects", **opts, outputPath=str(sheet))
    reject("compare_effects", **dict(opts, frames=[-1]))
    invalid = directory / "invalid.efkproj"
    invalid.write_text("not an effect" * 10)
    reject("compare_effects", **opts, candidatePath=str(invalid))
    check(state == (call("list_nodes"), call("get_undo_stack"), call("animation_timeline"), call("get_camera")),
          "comparison preserves unsaved edits, live IDs, history, camera and playback")


def exercise_materials(editor, directory):
    repo = Path(__file__).resolve().parents[1]
    sources = sorted(p for root in ["TestData", "ResourceData"] for p in (repo / root).rglob("*.efkmat"))
    failures = []
    for i, source in enumerate(sources):
        try:
            draft = editor.call("open_material_graph", path=str(source))
            dest = directory / f"fixture-{i}.efkmat"
            # This sample references an absent Particle_3.png. Verify the error first,
            # then exercise an explicit replacement only in the temporary draft.
            if source.name == "RadiarNoise.efkmat":
                for node in draft["nodes"]:
                    texture = node["parameters"].get("Texture")
                    if texture and Path(texture).name == "Particle_3.png" and not Path(texture).exists():
                        editor.reject("compile_material", graphId=draft["graphId"], path=str(dest), copyTextures=True)
                        if dest.exists() or dest.with_suffix(".textures").exists():
                            raise AssertionError("failed material left files behind")
                        replacement = repo / "TestData/Effects/Textures/Particle03.png"
                        editor.call("set_shader_parameter", graphId=draft["graphId"], nodeId=node["id"],
                                    parameter="Texture", value=str(replacement))
                        print("RELINK", source.name, node["id"], "Particle_3.png -> test fixture Particle03.png")
            result = editor.call("compile_material", graphId=draft["graphId"], path=str(dest), copyTextures=True)
            reopened = editor.call("open_material_graph", path=str(dest), resetGraphId=draft["graphId"])
            def topology(g):
                ids = {n["id"]: i for i, n in enumerate(g["nodes"])}
                return ([n["type"] for n in g["nodes"]],
                        sorted((ids[e["from"]], e["output"], ids[e["to"]], e["input"]) for e in g["links"]))
            if topology(draft) != topology(reopened):
                raise AssertionError("graph connections changed")
            if draft.get("customData") != reopened.get("customData"):
                raise AssertionError("custom data changed")
            for old, new in zip(draft["nodes"], reopened["nodes"]):
                for key, value in old["parameters"].items():
                    if key != "Texture" and new["parameters"].get(key) != value:
                        raise AssertionError(f"{old['type']}.{key} parameter changed")
            for node in reopened["nodes"]:
                texture = node["parameters"].get("Texture")
                if texture and (not Path(texture).is_file() or Path(texture).parent != Path(result["sidecar"])):
                    raise AssertionError("broken texture in portable material")
            editor.call("edit_material_graph", graphId=draft["graphId"], action="close")
        except (RuntimeError, AssertionError) as error:
            print("FAIL", source.relative_to(repo), error)
            failures.append(source.name)
    check(sources and not failures, f"{len(sources) - len(failures)}/{len(sources)} repository materials opened, compiled and reopened")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("launcher", type=Path)
    parser.add_argument("--materials", action="store_true", help="Also rebuild the repository material fixtures")
    args = parser.parse_args()
    launcher = args.launcher.resolve(strict=True)
    with tempfile.TemporaryDirectory(prefix="effekseer-mcp-") as temp:
        work = Path(temp)
        app = work / "Editor"
        shutil.copytree(launcher.parent, app, ignore=shutil.ignore_patterns(
            "scripts", "config.*", "*.ini", "*.pdb", "error_*.txt"))
        with socket.socket() as sock:
            sock.bind(("127.0.0.1", 0))
            port = sock.getsockname()[1]
        startup = None
        if os.name == "nt":
            startup = subprocess.STARTUPINFO()
            startup.dwFlags |= subprocess.STARTF_USESHOWWINDOW
            startup.wShowWindow = subprocess.SW_HIDE
        editor = Editor(port)
        process = subprocess.Popen([str(app / launcher.name), "--mcp-port", str(port)], cwd=app, startupinfo=startup)
        try:
            deadline = time.monotonic() + 40
            while True:
                if process.poll() is not None:
                    raise RuntimeError(f"Editor exited with {process.returncode}")
                try:
                    editor.rpc("initialize", protocolVersion="2025-06-18", capabilities={},
                               clientInfo={"name": "authoring-test", "version": "1"})
                    break
                except urllib.error.URLError:
                    if time.monotonic() > deadline:
                        raise
                    time.sleep(0.25)
            if args.materials:
                exercise_materials(editor, work)
            exercise(editor, work)
            exercise_authoring(editor, work)
            exercise_editor(editor, work)
            exercise_textures(editor, work)
            exercise_workflow(editor, work)
            remaining = set(editor.call("get_capabilities")["tools"]) - editor.succeeded
            check(not remaining, f"{len(editor.succeeded)} tools called successfully, missing {sorted(remaining)}")
        finally:
            if process.poll() is None:
                process.terminate()
            process.wait(timeout=15)


if __name__ == "__main__":
    main()
