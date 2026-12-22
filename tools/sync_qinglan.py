#!/usr/bin/env python3
"""同步 QingLan_Effect 到 GuilinEye 的 A01 场景。

来源工程: D:\\Unity\\场景测试 (SRC_PROJECT 可覆盖)
- 按 tools/qinglan-deps.txt (源场景 AssetDatabase.GetDependencies 清单) 复制实际依赖，保留 .meta/GUID
- Crest 例外: 复制 Assets/Crest/Crest 核心整夹 (Examples 不搬, 1.8GB)
- 场景: Assets/Scenes/QingLan_Effect.unity -> _Project/Modules/A01/QingLanSource/
- 目标端补丁: QingLanRaftWaveSequencer 去掉 Space/E 键盘轮询 (改由 SensorHub S3 presence -> A01 greet 触发)
只复制文件，不改场景；场景合并由 GuilinEye.Editor.QingLanA01Merger 完成。
"""
import os, re, shutil, sys

SRC = os.environ.get("SRC_PROJECT", r"D:\Unity\场景测试")
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DEST = os.path.join(ROOT, "unity", "GuilinEye")
DEPS_FILE = os.path.join(ROOT, "tools", "qinglan-deps.txt")
STAGE_SCENE_REL = r"Assets\_Project\Modules\A01\QingLanSource\QingLan_Effect.unity"

copied = skipped = 0

# Dest-owned overrides: once these exist in dest they are NOT copied from source again.
# QingLan_Cliff.png was replaced with the 4K arch-mountain image (A-D01-35-Mountain-4K-v2.png),
# its meta raised to maxTextureSize 4096 and wrap Clamp. Delete the dest file to fall back to source.
DEST_OWNED = {
    "Assets/QingLan/Textures/QingLan_Cliff.png",      # 4K arch mountain (A-D01-35-Mountain-4K-v2)
    "Assets/QingLan/Textures/QingLan_Mountains.png",  # 晴岚连续远景 A-D01-11 (no reflection smear) + clean meta
    "Assets/QingLan/Textures/QingLan_Sky.png",        # 晴岚完整天空 A-D01-10, meta nPOTScale 0 (keep 1254)
}

def copy_one(src_rel):
    global copied, skipped
    src_rel_n = src_rel.replace("\\", "/")
    src = os.path.join(SRC, src_rel.replace("/", os.sep))
    dst = os.path.join(DEST, src_rel.replace("/", os.sep))
    if src_rel_n in DEST_OWNED and os.path.isfile(dst):
        skipped += 1
        return
    for p, q in ((src, dst), (src + ".meta", dst + ".meta")):
        if not os.path.isfile(p):
            skipped += 1
            continue
        os.makedirs(os.path.dirname(q), exist_ok=True)
        shutil.copy2(p, q)
        copied += 1

def main():
    if not os.path.isdir(SRC):
        print("SRC not found:", SRC); return 1
    deps = [l.strip() for l in open(DEPS_FILE, encoding="utf-8") if l.strip()]
    for rel in deps:
        if rel.startswith("Packages/"):
            continue
        if rel == "Assets/Scenes/QingLan_Effect.unity":
            continue
        if rel.startswith("Assets/Crest/"):
            continue  # core whole-folder below
        copy_one(rel)
    # Crest core whole folder (code interdeps are not captured by GetDependencies)
    crest_core = os.path.join(SRC, "Assets", "Crest", "Crest")
    for r, _, files in os.walk(crest_core):
        for f in files:
            rel = os.path.relpath(os.path.join(r, f), SRC)
            copy_one(rel)
    # two Crest-Examples settings assets referenced by the ocean (not the whole Examples folder)
    copy_one("Assets/Crest/Crest-Examples/Main/Data/SettingsFoam.asset")
    copy_one("Assets/Crest/Crest-Examples/Main/Data/SettingsAnimWaves.asset")
    # SkyMaster's manager/volume-cloud scripts reference each other (and the ARTnGAME
    # GI-proxy LightCollisionsPDM). Copy SkyMaster Scripts minus the demo-only folders
    # (Airplane/Water/WebGL demo/Editor) plus the ARTnGAME GI PROXY scripts. Assets above
    # them still come from the dependency subset. Requires Wind module in the manifest.
    def copy_cs_tree(src_rel, exclude):
        base = os.path.join(SRC, src_rel.replace("/", os.sep))
        for r, _, files in os.walk(base):
            rel_r = os.path.relpath(r, base)
            if any(p in exclude for p in rel_r.split(os.sep)):
                continue
            for f in files:
                if f.startswith("SKYMASTER_Demo") or f in ("SkyMaster.cs", "WeatherRandomizerSKYMASTER.cs"):
                    continue  # demo controllers pull in the excluded Water demo types
                if f.endswith(".cs"):
                    copy_one((src_rel + "/" + os.path.relpath(os.path.join(r, f), SRC).replace(os.sep, "/")[len(src_rel) + 1:]).replace("//", "/"))
    copy_cs_tree("Assets/SkyMaster/Scripts", {"Airplane", "Water", "WebGL demo", "Editor"})
    copy_cs_tree("Assets/ARTnGAME GI PROXY/Scripts", {"Editor"})
    # URP settings assets from src
    for name in os.listdir(os.path.join(SRC, "Assets", "Settings")):
        if name.endswith(".asset"):
            copy_one("Assets/Settings/" + name)
    # staged source scene
    src_scene = os.path.join(SRC, "Assets", "Scenes", "QingLan_Effect.unity")
    dst_scene = os.path.join(DEST, STAGE_SCENE_REL)
    os.makedirs(os.path.dirname(dst_scene), exist_ok=True)
    shutil.copy2(src_scene, dst_scene)
    if os.path.isfile(src_scene + ".meta"):
        shutil.copy2(src_scene + ".meta", dst_scene + ".meta")
    print(f"copied files={copied} skippedMissingMetaOrFile={skipped} stageScene={dst_scene}")
    # GUID completeness sweep: the source scene is edited live, so dependency snapshots go stale
    # (e.g. wave frames moved Raft_wave_0de25a06_keyed -> Raft_wave_flow_keyed and dest waveFrames
    # silently became null). Copy any asset the staged scene references that dest does not own yet.
    def guid_set(root):
        s = set()
        for r, _, files in os.walk(root):
            for f in files:
                if f.endswith(".meta"):
                    try:
                        txt = open(os.path.join(r, f), encoding="utf-8", errors="ignore").read()
                    except OSError:
                        continue
                    m = re.search(r"guid: ([0-9a-f]{32})", txt)
                    if m:
                        s.add(m.group(1))
        return s
    dest_guids = guid_set(os.path.join(DEST, "Assets"))
    scene_text = open(dst_scene, encoding="utf-8", errors="ignore").read()
    missing = set(re.findall(r"guid: ([0-9a-f]{32})", scene_text)) - dest_guids
    # builtin/package guids (all-zero variants, URP package scripts) legitimately have no Assets owner
    missing = {g for g in missing if not g.startswith("0000000000000000")}
    if missing:
        found = 0
        for r, _, files in os.walk(os.path.join(SRC, "Assets")):
            for f in files:
                if not f.endswith(".meta"):
                    continue
                try:
                    txt = open(os.path.join(r, f), encoding="utf-8", errors="ignore").read()
                except OSError:
                    continue
                m = re.search(r"guid: ([0-9a-f]{32})", txt)
                if m and m.group(1) in missing:
                    copy_one(os.path.relpath(os.path.join(r, f)[:-5], SRC).replace(os.sep, "/"))
                    found += 1
        print(f"guid sweep: missing={len(missing)} copiedOwners={found}")
    # dest patch: remove keyboard wave trigger from the copied sequencer
    seq = os.path.join(DEST, "Assets", "QingLan", "Scripts", "QingLanRaftWaveSequencer.cs")
    if os.path.isfile(seq):
        t = open(seq, encoding="utf-8").read()
        t = t.replace(
            "        return kb != null && (kb.spaceKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame);",
            "        return false; // GuilinEye: keyboard trigger removed; S3 presence via A01 greet sets triggerWaveNow")
        t = t.replace(
            "        return Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.E);",
            "        return false; // GuilinEye: keyboard trigger removed; S3 presence via A01 greet sets triggerWaveNow")
        t = t.replace(
            "        return kb != null && (kb.spaceKey.isPressed || kb.eKey.isPressed);",
            "        return false; // GuilinEye: keyboard trigger removed")
        t = t.replace(
            "        return Input.GetKey(KeyCode.Space) || Input.GetKey(KeyCode.E);",
            "        return false; // GuilinEye: keyboard trigger removed")
        open(seq, "w", encoding="utf-8").write(t)
        print("patched keyboard trigger in", seq)
    # dest patch: SkyMasterManager's screen-raindrops branch references the non-transplanted Water demo type
    mgr = os.path.join(DEST, "Assets", "SkyMaster", "Scripts", "V1.0 Scripts", "SkyMasterManager.cs")
    if os.path.isfile(mgr):
        t = open(mgr, encoding="utf-8", errors="ignore").read()
        old = "(water != null && water.GetComponent<WaterHandlerSM>() != null && water.GetComponent<WaterHandlerSM>().BelowWater)"
        if old in t:
            t = t.replace(old, "false /* GuilinEye: Water demo not transplanted */")
            open(mgr, "w", encoding="utf-8").write(t)
            print("patched SkyMasterManager WaterHandlerSM ref in", mgr)
    # dest patch (Unity 6000.6/6.7 compat): UnityEngine.Rendering.ProfilingSample was removed;
    # replace the using-block with explicit BeginSample/EndSample on the CommandBuffer.
    shadow = os.path.join(DEST, "Assets", "Crest", "Crest", "Scripts", "LodData", "Shadows", "LodDataMgrShadow.cs")
    if os.path.isfile(shadow):
        t = open(shadow, encoding="utf-8").read()
        old = ("#if CREST_SRP\n"
               "#pragma warning disable 618\n"
               "            using (new ProfilingSample(buffer, \"CrestSampleShadows\"))\n"
               "#pragma warning restore 618\n"
               "#endif\n"
               "            {")
        new = ("#if CREST_SRP\n"
               "            buffer.BeginSample(\"CrestSampleShadows\");\n"
               "#endif\n"
               "            {")
        if old in t:
            t = t.replace(old, new, 1)
            old2 = ("                Shader.SetGlobalTexture(GetParamIdSampler(), _targets.Current);\n"
                    "            }\n"
                    "        }\n"
                    "\n"
                    "        public void ValidateSourceData()")
            new2 = ("                Shader.SetGlobalTexture(GetParamIdSampler(), _targets.Current);\n"
                    "            }\n"
                    "#if CREST_SRP\n"
                    "            buffer.EndSample(\"CrestSampleShadows\");\n"
                    "#endif\n"
                    "        }\n"
                    "\n"
                    "        public void ValidateSourceData()")
            assert old2 in t, "LodDataMgrShadow end anchor not found"
            t = t.replace(old2, new2, 1)
            open(shadow, "w", encoding="utf-8").write(t)
            print("patched Crest ProfilingSample -> BeginSample/EndSample in", shadow)
    # dest patch (Unity 6000.7 compat): Crest OceanRenderer no longer has runInEditMode;
    # QingLanCameraRig.EnsureOceanEditMode must be a no-op or the player build fails to compile.
    rig = os.path.join(DEST, "Assets", "QingLan", "Scripts", "QingLanCameraRig.cs")
    if os.path.isfile(rig):
        t = open(rig, encoding="utf-8").read()
        if "runInEditMode" in t:
            t = t.replace("if (ocean != null && !ocean.runInEditMode)", "if (false && ocean != null)")
            t = t.replace("ocean.runInEditMode = true;", "// removed for 6000.7: OceanRenderer.runInEditMode no longer exists")
            open(rig, "w", encoding="utf-8").write(t)
            print("patched QingLanCameraRig runInEditMode for 6000.7 in", rig)
    # dest patch: QingLan_Cliff.png is Repeat (0) in source; its right edge is opaque, so Repeat + bilinear
    # at the quad's left edge draws a thin vertical line. Clamp (1) removes it.
    cliff_meta = os.path.join(DEST, "Assets", "QingLan", "Textures", "QingLan_Cliff.png.meta")
    if os.path.isfile(cliff_meta):
        t = open(cliff_meta, encoding="utf-8", errors="ignore").read()
        t2 = t.replace("    wrapU: 0", "    wrapU: 1").replace("    wrapV: 0", "    wrapV: 1").replace("    wrapW: 0", "    wrapW: 1")
        if t2 != t:
            open(cliff_meta, "w", encoding="utf-8").write(t2)
            print("patched QingLan_Cliff.png.meta wrap -> Clamp")
    return 0

if __name__ == "__main__":
    sys.exit(main())
