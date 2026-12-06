#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
虚拟雷达 / 红外：往现场同一套 TUIO 1.1 文本协议里灌光标。
不需要真雷达，就能测 B01 三卡同时、B03 双人对战、D 区三人踩点。

Unity 端接收：TuioUdpReceiver（R1/R2 = UDP 3333，IR = UDP 3334），
默认播放器就在同一台机器上，所以 127.0.0.1 即可；跨机时用 --host 指到播放器 IP。

用法：
  python virtual_radar.py --scenario b01
  python virtual_radar.py --scenario b03 --host 192.168.89.220
  python virtual_radar.py --scenario all --duration 60
"""
import argparse
import math
import socket
import time

R1 = [  # T1 / T2 / T3：x 3400-4100 / 4100-4900 / 4900-5800mm，R1 画布 3400-8000
    (41, 0.076, 0.50),
    (42, 0.239, 0.50),
    (43, 0.424, 0.50),
]
R2 = [  # T5 / T6：x 1800-3000 / 3200-4400mm，R2 画布 1200-4800
    (51, 0.333, 0.50),
    (52, 0.722, 0.50),
]
FLOOR = [  # F1 / F5 / F9：3×3 网格
    (61, 0.17, 0.17),
    (62, 0.50, 0.50),
    (63, 0.83, 0.83),
]


def cursors(scenario, t):
    """返回 [(port, source, [(id, nx, ny), ...]), ...]"""
    out = []
    if scenario in ("b01", "all"):
        wob = math.sin(t * 1.6) * 0.026      # ±120mm
        bob = math.sin(t * 0.9) * 0.03
        pts = [
            (41, R1[0][1] + wob, 0.50 + bob),
            (42, R1[1][1] - wob, 0.50 - bob),
            (43, R1[2][1] + wob, 0.50 + bob),
        ]
        out.append((3333, "R1", pts))
    if scenario in ("b03", "all"):
        swing = math.sin(t * 1.1) * 0.14     # ±500mm
        pts = [
            (51, R2[0][1] - swing, 0.50),
            (52, R2[1][1] + swing, 0.50),
        ]
        out.append((3333, "R2", pts))
    if scenario in ("floor", "all"):
        wob = math.sin(t * 1.3) * 0.05
        pts = [
            (61, FLOOR[0][1] + wob, FLOOR[0][2] + wob),
            (62, FLOOR[1][1], FLOOR[1][2]),
            (63, FLOOR[2][1] - wob, FLOOR[2][2] - wob),
        ]
        out.append((3334, "IR", pts))
    return out


def packet(source, pts):
    lines = ["/tuio/2Dcur source %s" % source,
             "/tuio/2Dcur alive " + " ".join(str(p[0]) for p in pts)]
    for pid, nx, ny in pts:
        lines.append("/tuio/2Dcur set %d %.4f %.4f 0.0 0.0" % (pid, nx, ny))
    return ("\n".join(lines) + "\n").encode("utf-8")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--host", default="127.0.0.1")
    ap.add_argument("--scenario", default="b01", choices=["b01", "b03", "floor", "all"])
    ap.add_argument("--hz", type=float, default=30.0)
    ap.add_argument("--duration", type=float, default=0.0, help="0 = 一直发，Ctrl+C 停")
    args = ap.parse_args()

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    period = 1.0 / max(1.0, args.hz)
    t0 = time.time()
    sent = 0
    print("发送 %s → %s:3333/3334（%.0f Hz）" % (args.scenario, args.host, args.hz))
    try:
        while True:
            t = time.time() - t0
            if args.duration > 0 and t >= args.duration:
                break
            for port, source, pts in cursors(args.scenario, t):
                sock.sendto(packet(source, pts), (args.host, port))
                sent += 1
            time.sleep(period)
    except KeyboardInterrupt:
        pass
    finally:
        sock.close()
        print("已停止，共发 %d 包" % sent)


if __name__ == "__main__":
    main()
