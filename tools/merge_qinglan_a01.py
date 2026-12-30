#!/usr/bin/env python3
"""Merge staged QingLan_Effect.unity into A01.unity (YAML level, no Editor needed).

- A01 keeps VenueBootstrap / SensorHub; its ortho Camera + KeyLight are disabled (QingLan camera/light win)
- RenderSettings come from QingLan_Effect (skybox); all other A01 settings kept
- QingLan docs are fileID-offset so anchors cannot collide; external {guid:...} refs untouched
- BoatmanWaveButton component is dropped; QingLanSensorBridge component is added to QingLanRaft
Run tools/sync_qinglan.py first. Backup of the original A01.unity goes to %TEMP%/A01.unity.bak
"""
import os, re, shutil, sys, tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PROJ = os.path.join(ROOT, "unity", "GuilinEye", "Assets")
A01 = os.path.join(PROJ, "_Project", "Modules", "A01", "Scenes", "A01.unity")
SRC = os.path.join(PROJ, "_Project", "Modules", "A01", "QingLanSource", "QingLan_Effect.unity")
OFFSET = 8000000000000
BUTTON_GUID = "b163d19a3f75cb047a4b18b9991a450e"   # BoatmanWaveButton.cs
BRIDGE_GUID = "cbeba7950cc2494f85aeddb6d9e3215b"   # QingLanSensorBridge.cs (dest-only)
SKIP_CLASSES = {"29", "104", "157", "196"}          # occlusion/render/lightmap/navmesh settings
HEAD = re.compile(r"^--- !u!(\d+) &(\d+)(.*)$")
REF = re.compile(r"\{fileID: (\d+)\}")

# Destination layout (matches the业主 reference composition, 2026-12-15):
# cliff arch fills screen x[0.20..1.00], top 0.09..bottom 0.74; far range peeks at left, peak apex at x=0.067/top=0.465.
# Applied on every merge so a "同步" keeps this layout instead of the source scene's transforms.
LAYOUT_OVERRIDES = {
    "Layer_Cliff": {"pos": (-0.0402, 6.3074, 11.6796), "scale": (27.286, 27.398, 1.53)},
    # far range (A-D01-11 连续远景): texture left shore starts at screen x=0, left peak apex at x=0.135/top=0.460,
    # shore line at top=0.735, so the left peak + shore trees stay in frame left of the enlarged cliff.
    "Layer_Mountains": {"pos": (1.6086, 7.7579, 58.9536), "scale": (76.4848, 77.8208, 1.0)},
}

# Component enable overrides by script GUID. OceanPlanarReflection stays ENABLED in dest
# (matches source; the dark water was shadow distance + SWI trough weight, see qinglan-sync.md).
COMPONENT_ENABLED_OVERRIDES = {
    "da05aab3ba773644eb187d19c55bb05a": "1",  # Crest.OceanPlanarReflection
}


def apply_component_enabled_overrides(docs):
    for d in docs:
        if d["cls"] != "114":
            continue
        body = body_text(d)
        m = re.search(r"m_Script: \{fileID: 11500000, guid: ([0-9a-f]{32})", body)
        if not m or m.group(1) not in COMPONENT_ENABLED_OVERRIDES:
            continue
        val = COMPONENT_ENABLED_OVERRIDES[m.group(1)]
        d["body"] = [re.sub(r"^  m_Enabled: \d$", "  m_Enabled: " + val, ln.rstrip("\r\n")) + "\n" for ln in d["body"]]


# Component scalar field overrides by script GUID -> {field: value}.
# ShapeFFT._weight was found serialized as 0 in dest A01 (source scene is 1): with weight 0 every
# animated-wave draw is skipped (finalWeight>0 gate in WaveBatch.Draw), so player builds render
# flat water while the editor masks it via edit-mode generated textures. Pin it to 1 on every merge.
COMPONENT_FIELD_OVERRIDES = {
    "7a57126133720c243a7af00a156c9ee8": {"_weight": "1"},  # Crest.ShapeFFT
}


def apply_component_field_overrides(docs):
    for d in docs:
        if d["cls"] != "114":
            continue
        body = body_text(d)
        m = re.search(r"m_Script: \{fileID: 11500000, guid: ([0-9a-f]{32})", body)
        if not m or m.group(1) not in COMPONENT_FIELD_OVERRIDES:
            continue
        for field, val in COMPONENT_FIELD_OVERRIDES[m.group(1)].items():
            pat = re.compile(r"^(  %s: )(\S+)$" % re.escape(field))
            d["body"] = [pat.sub(lambda mm: mm.group(1) + val, ln.rstrip("\r\n")) + "\n" for ln in d["body"]]


# GameObject active flags: keep the SOURCE scene state (sky painting layer off,
# SkyMaster cloud domes/particles on, skybox = QingLan_DawnSkybox from RenderSettings).
# (Previously inverted to match a reference painting; restored to source on user request.)
ACTIVE_OVERRIDES = {
    "Layer_Sky": "0",
    "QingLanCloudDome_L1": "1",
    "QingLanCloudDome_L2": "1",
    "QingLanCloudParticles_A": "1",
    "QingLanCloudParticles_B": "1",
}


def apply_active_overrides(docs):
    for d in docs:
        if d["cls"] != "1":
            continue
        body = body_text(d)
        m = re.search(r"^  m_Name: (.+)$", body, re.M)
        if not m:
            continue
        name = m.group(1).strip()
        if name in ACTIVE_OVERRIDES:
            d["body"] = [re.sub(r"^  m_IsActive: \d$", "  m_IsActive: " + ACTIVE_OVERRIDES[name], ln.rstrip("\r\n")) + "\n"
                         for ln in d["body"]]


def apply_prefab_active_overrides(docs):
    """Prefab instances (e.g. QingLanCloudParticles_A/B) carry their active flag as a PrefabInstance
    m_IsActive modification, not as a GameObject doc. Match by the m_Name modification and set it."""
    for d in docs:
        if d["cls"] != "1001":
            continue
        lines = d["body"]
        name = None
        for i, ln in enumerate(lines):
            if ln.strip() == "propertyPath: m_Name" and i + 1 < len(lines):
                vm = re.match(r"\s*value: (.+?)\s*$", lines[i + 1])
                if vm:
                    name = vm.group(1)
                break
        if name not in ACTIVE_OVERRIDES:
            continue
        val = ACTIVE_OVERRIDES[name]
        done = False
        for i, ln in enumerate(lines):
            if ln.strip() == "propertyPath: m_IsActive" and i + 1 < len(lines):
                lines[i + 1] = "      value: %s\n" % val
                done = True
                break
        if not done:
            for i, ln in enumerate(lines):
                if ln.startswith("    - target: ") and i + 1 < len(lines) and lines[i + 1].strip() == "propertyPath: m_Name":
                    lines[i:i] = [ln, "      propertyPath: m_IsActive\n", "      value: %s\n" % val, "      objectReference: {fileID: 0}\n"]
                    break


def apply_layout_overrides(docs):
    for name, tf in LAYOUT_OVERRIDES.items():
        go_id = None
        for d in docs:
            if d["cls"] == "1" and re.search(r"^  m_Name: %s\s*$" % re.escape(name), body_text(d), re.M):
                go_id = d["id"]
                break
        if not go_id:
            continue
        for d in docs:
            if d["cls"] != "4" or ("m_GameObject: {fileID: %s}" % go_id) not in body_text(d):
                continue
            px, py, pz = tf["pos"]
            sx, sy, sz = tf["scale"]
            out = []
            for ln in d["body"]:
                if ln.startswith("  m_LocalPosition:"):
                    ln = "  m_LocalPosition: {x: %s, y: %s, z: %s}\n" % (px, py, pz)
                elif ln.startswith("  m_LocalScale:"):
                    ln = "  m_LocalScale: {x: %s, y: %s, z: %s}\n" % (sx, sy, sz)
                out.append(ln)
            d["body"] = out
            break

def split_docs(text):
    lines = text.splitlines(keepends=True)
    preamble, docs, cur = [], [], None
    for ln in lines:
        m = HEAD.match(ln.rstrip("\r\n"))
        if m:
            cur = {"cls": m.group(1), "id": m.group(2), "suffix": m.group(3), "body": []}
            docs.append(cur)
        elif cur is None:
            preamble.append(ln)
        else:
            cur["body"].append(ln)
    return preamble, docs

def body_text(d):
    return "".join(d["body"])

def main():
    dst_text = open(A01, encoding="utf-8").read()
    src_text = open(SRC, encoding="utf-8").read()
    pre, dst_docs = split_docs(dst_text)
    _, src_docs = split_docs(src_text)
    bak = os.path.join(tempfile.gettempdir(), "opencode", "A01.unity.pre-qinglan.bak")
    os.makedirs(os.path.dirname(bak), exist_ok=True)
    if not os.path.exists(bak):
        shutil.copy2(A01, bak)
    print("backup:", bak)

    src_by_cls = {}
    for d in src_docs:
        src_by_cls.setdefault(d["cls"], []).append(d)
    src_render_body = body_text(src_by_cls["104"][0])
    src_roots_doc = src_by_cls["1660057539"][0]
    src_root_ids = re.findall(r"- \{fileID: (\d+)\}", body_text(src_roots_doc))

    # identify BoatmanWaveButton doc + QingLanRaft GO
    button_id, raft_go_id = None, None
    for d in src_docs:
        b = body_text(d)
        if d["cls"] == "114" and BUTTON_GUID in b:
            button_id = d["id"]
        if d["cls"] == "1" and re.search(r"^  m_Name: QingLanRaft\s*$", b, re.M):
            raft_go_id = d["id"]
    assert button_id and raft_go_id, (button_id, raft_go_id)

    kept_src_ids = set()
    kept = []
    for d in src_docs:
        if d["cls"] in SKIP_CLASSES or d["cls"] == "1660057539":
            continue
        if d["id"] == button_id:
            continue
        kept.append(d); kept_src_ids.add(d["id"])
    # strip any remaining lines referencing the dropped button component
    for d in kept:
        d["body"] = [ln for ln in d["body"] if ("component: {fileID: %s}" % button_id) not in ln]

    # dest layout/active overrides (cliff/mountains placement, sky on, cloud domes off) applied on every merge
    apply_layout_overrides(kept)
    apply_active_overrides(kept)
    apply_prefab_active_overrides(kept)
    apply_component_enabled_overrides(kept)
    apply_component_field_overrides(kept)

    def remap_text(t):
        def rep(m):
            v = m.group(1)
            if v == "0":
                return m.group(0)
            assert v in kept_src_ids or v in src_root_ids, "unresolved guidless ref " + v
            return "{fileID: %d}" % (int(v) + OFFSET)
        return REF.sub(rep, t)

    out = []
    out.extend(pre)
    dst_root_line_ids = []
    for d in dst_docs:
        if d["cls"] == "1660057539":
            # on re-runs the roots list already contains merged QingLan roots (id >= OFFSET); keep only originals
            dst_root_line_ids = [x for x in re.findall(r"- \{fileID: (\d+)\}", body_text(d)) if int(x) < OFFSET]
            continue
        if int(d["id"]) >= OFFSET:
            continue  # previously merged QingLan doc (or bridge): drop, regenerated below
        body = body_text(d)
        if d["cls"] == "20":  # dest ortho Camera -> disable, QingLan camera renders
            body = body.replace("  m_Enabled: 1\n", "  m_Enabled: 0\n", 1)
        if d["cls"] == "108":  # dest KeyLight -> disable, QingLan Directional Light wins
            body = body.replace("  m_Enabled: 1\n", "  m_Enabled: 0\n", 1)
        if d["cls"] == "104":  # RenderSettings (skybox) from QingLan
            body = src_render_body
        out.append("--- !u!%s &%s%s\n" % (d["cls"], d["id"], d["suffix"]))
        out.append(body)

    bridge_id = str(max(int(x) for x in kept_src_ids) + OFFSET + 99991)
    raft_go_new = str(int(raft_go_id) + OFFSET)
    for d in kept:
        body = remap_text(body_text(d))
        if d["id"] == raft_go_id:
            body = body.replace("  m_Layer:", "  - component: {fileID: %s}\n  m_Layer:" % bridge_id, 1)
        out.append("--- !u!%s &%d%s\n" % (d["cls"], int(d["id"]) + OFFSET, d["suffix"]))
        out.append(body)

    out.append("--- !u!114 &%s\n" % bridge_id)
    out.append(
        "MonoBehaviour:\n"
        "  m_ObjectHideFlags: 0\n"
        "  m_CorrespondingSourceObject: {fileID: 0}\n"
        "  m_PrefabInstance: {fileID: 0}\n"
        "  m_PrefabAsset: {fileID: 0}\n"
        "  m_GameObject: {fileID: %s}\n"
        "  m_Enabled: 1\n"
        "  m_EditorHideFlags: 0\n"
        "  m_Script: {fileID: 11500000, guid: %s, type: 3}\n"
        "  m_Name: \n"
        "  m_EditorClassIdentifier: Assembly-CSharp::QingLanSensorBridge\n" % (raft_go_new, BRIDGE_GUID))

    roots = dst_root_line_ids + [str(int(x) + OFFSET) for x in src_root_ids]
    out.append("--- !u!1660057539 &9223372036854775807\nSceneRoots:\n  m_ObjectHideFlags: 0\n  m_Roots:\n")
    for r in roots:
        out.append("  - {fileID: %s}\n" % r)

    merged = "".join(out)
    # validation: unique anchors + every guidless ref resolves
    anchors = re.findall(r"^--- !u!\d+ &(\d+)", merged, re.M)
    assert len(anchors) == len(set(anchors)), "duplicate fileID anchors"
    aset = set(anchors)
    for v in REF.findall(merged):
        assert v == "0" or v in aset, "dangling ref " + v
    assert BUTTON_GUID not in merged, "BoatmanWaveButton still present"
    assert BRIDGE_GUID in merged and raft_go_new in aset
    open(A01, "w", encoding="utf-8", newline="\n").write(merged)
    print("merged: anchors=%d roots=%d bytes=%d -> %s" % (len(anchors), len(roots), len(merged), A01))
    return 0

if __name__ == "__main__":
    sys.exit(main())
