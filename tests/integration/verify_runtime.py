#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""播放器运行时日志门禁：解析 Unity Player.log，拦住"能编译、能出包，但一跑就进安全模式"的问题。

用法：
    python tests/integration/verify_runtime.py <Player.log 路径> [--expect-modules 3]

退出码 0 = 通过；非 0 = 有硬性失败项。
"""
import argparse
import sys

HARD_FAIL_PATTERNS = [
    ("参数源加载失败", "参数源加载失败，进入安全模式"),
    ("画质档无效", "[Config] 画质档无效"),
    ("粒子上限超档位", "[Config] 粒子上限超档位"),
    ("Exception", "运行时异常"),
    ("NullReferenceException", "空引用异常"),
    ("[Audio] 缺少音频", "音频缺失告警"),
    ("[Audio] 加载失败", "音频加载失败"),
    ("2 audio listeners", "重复 AudioListener"),
]

REQUIRED_TOKENS = [
    ("[Audio] 监听器就绪", "没有 AudioListener 时 Unity 全场景静默且不报错，必须看到监听器就绪日志"),
]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("log")
    ap.add_argument("--expect-modules", type=int, default=0, help="期望启动模块数；0 仅要求非 0")
    args = ap.parse_args()

    text = open(args.log, "r", encoding="utf-8", errors="replace").read()
    fails = []

    for token, label in HARD_FAIL_PATTERNS:
        if token in text:
            fails.append(f"{label}（命中 \"{token}\"）")

    for token, label in REQUIRED_TOKENS:
        if token not in text:
            fails.append(f"缺少必需日志：{label}（应出现 \"{token}\"）")

    boots = [l for l in text.splitlines() if "[Boot] 场景就绪" in l]
    if not boots:
        fails.append("日志里没有 [Boot] 场景就绪 记录，播放器可能未进入主场景")
    else:
        counts = []
        for line in boots:
            try:
                seg = line.split("场景就绪：", 1)[1]
                counts.append(int(seg.split("模块")[0].strip()))
            except Exception:
                pass
        if not counts:
            fails.append("无法解析模块数：" + boots[-1])
        else:
            best = max(counts)
            want = args.expect_modules if args.expect_modules > 0 else 1
            if best < want:
                fails.append(f"启动模块数不足：最大 {best}，期望 >= {want}")
            print(f"启动模块数：{counts}（最大 {best}）")

    if fails:
        print("RUNTIME CHECK FAILED")
        for f in fails:
            print("  FAIL: " + f)
        return 1
    print("RUNTIME CHECK OK（无安全模式、无配置校验错误、无异常）")
    return 0


if __name__ == "__main__":
    sys.exit(main())
