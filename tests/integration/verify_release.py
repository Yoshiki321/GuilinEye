#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""桂林之眼发布前全链路验收脚本（配置 / 18模块边界与粒子预算 / 全量C#词法 / AI视觉桥 / 后端API / H5离线安全）。"""
import json
import pathlib
import re
import shutil
import subprocess
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
CS_LEX = re.compile(r'"(?:\\.|[^"\\])*"|\'(?:\\.|[^\'\\])*\'|//[^\n]*|/\*.*?\*/', re.S)
CDN_RE = re.compile(r'https?://[^\s"\'<>]*(cdn|unpkg|jsdelivr|googleapis|cdnjs|bootcdn)', re.I)


def run_step(name, cmd):
    print(f"==> [{name}] {' '.join(cmd)}")
    proc = subprocess.run(cmd, cwd=str(ROOT), capture_output=True, text=True)
    if proc.returncode != 0:
        print(proc.stdout)
        print(proc.stderr, file=sys.stderr)
        raise SystemExit(f"FAIL: {name} exited with {proc.returncode}")
    lines = [l for l in (proc.stdout + "\n" + proc.stderr).splitlines() if l.strip()]
    tail = lines[-1] if lines else "OK"
    print(f"    OK: {tail}")


def check_csharp_and_modules():
    print("==> [C# 词法 & 18 模块边界/粒子预算审计]")
    inst_cfg = json.loads((ROOT / "config" / "installations.json").read_text(encoding="utf-8"))
    modules = {m["id"]: m for m in inst_cfg["modules"]}
    assert len(modules) == 18, f"Expected 18 modules, got {len(modules)}"

    project_dir = ROOT / "unity" / "GuilinEye" / "Assets" / "_Project"
    cs_files = sorted(project_dir.rglob("*.cs"))
    assert len(cs_files) >= 50, f"Unexpectedly few C# files: {len(cs_files)}"

    for cs in cs_files:
        text = cs.read_text(encoding="utf-8")
        cleaned = CS_LEX.sub("", text)
        for op, cl in [("{", "}"), ("(", ")"), ("[", "]")]:
            c1, c2 = cleaned.count(op), cleaned.count(cl)
            if c1 != c2:
                raise SystemExit(f"FAIL: Unbalanced {op}{cl} ({c1} vs {c2}) in {cs.relative_to(ROOT)}")

    budget_checked = 0
    for mid, mcfg in sorted(modules.items()):
        script = project_dir / "Modules" / mid / "Scripts" / f"{mid}Installation.cs"
        scene = project_dir / "Modules" / mid / "Scenes" / f"{mid}.unity"
        assert script.is_file(), f"Missing module script: {script}"
        assert scene.is_file(), f"Missing module scene: {scene}"
        text = script.read_text(encoding="utf-8")
        # 1. Zero cross-module using
        for used in re.findall(r"using\s+GuilinEye\.Modules\.(\w+)", text):
            if used != mid:
                raise SystemExit(f"FAIL: Cross-module using GuilinEye.Modules.{used} in {script.relative_to(ROOT)}")
        # 2. Particle emitter sum <= config particlesMax
        limit = int(mcfg.get("particlesMax", 0) or 0)
        mod_sum = 0
        for m in re.finditer(r'CreateParticleEmitter\s*\(\s*"[^"]*"\s*,\s*(\d+)', text):
            mod_sum += int(m.group(1))
            budget_checked += 1
        if limit > 0 and mod_sum > limit:
            raise SystemExit(
                f"FAIL: {mid} total particle cap {mod_sum} exceeds config particlesMax={limit}"
            )

    print(f"    OK: {len(cs_files)} 个 C# 文件词法配对通过，18 模块零跨模块引用，{budget_checked} 处粒子发射器均在预算内")


def check_h5_offline_and_js():
    print("==> [H5 离线局域网安全 & JS 语法检查]")
    h5_dir = ROOT / "web" / "h5"
    web_files = sorted(list(h5_dir.rglob("*.html")) + list(h5_dir.rglob("*.js")) + list(h5_dir.rglob("*.css")))
    for f in web_files:
        text = f.read_text(encoding="utf-8")
        hit = CDN_RE.search(text)
        if hit:
            raise SystemExit(f"FAIL: External CDN reference '{hit.group(0)}' in {f.relative_to(ROOT)}")

    js_files = sorted(h5_dir.rglob("*.js"))
    node = shutil.which("node")
    if node:
        for js in js_files:
            proc = subprocess.run([node, "--check", str(js)], capture_output=True, text=True)
            if proc.returncode != 0:
                raise SystemExit(f"FAIL: JS syntax error in {js.relative_to(ROOT)}:\n{proc.stderr}")
        print(f"    OK: {len(web_files)} 个 H5 文件零外链 CDN，{len(js_files)} 个 JS 文件语法通过")
    else:
        print(f"    OK: {len(web_files)} 个 H5 文件零外链 CDN（未安装 node，跳过 JS 语法校验）")


def main():
    run_step("单一参数源校验", [sys.executable, "tools/validate_config.py"])
    check_csharp_and_modules()
    run_step("普通摄像头 AI 视觉桥自测", [sys.executable, "tools/ai_webcam_bridge.py", "--self-test"])
    run_step("venue-api 集成测试", [sys.executable, "services/venue-api/tests/test_api.py"])
    check_h5_offline_and_js()
    print("\nALL RELEASE CHECKS PASSED")


if __name__ == "__main__":
    main()
