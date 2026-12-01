# -*- coding: utf-8 -*-
"""普通 RGB 摄像头 AI 体感桥接器 -> Unity AiVisionUdpProvider (UDP 3335)。

用法：
    python3 tools/ai_webcam_bridge.py --camera 0 --sensor S1 --zone C01 --port 3335
    python3 tools/ai_webcam_bridge.py --self-test   # 无需真实摄像头，跑一遍手势识别自测

说明：
- 若本机安装 mediapipe + opencv-python，自动启用 MediaPipe Pose 33 关键点识别：
  presence / leave / point / wave（左右挥手） / swipe_left / swipe_right / raise_hands（双手上举） / jump（跳跃）。
- 若未安装 mediapipe，自动降级为 OpenCV 运动分区手势识别。
"""
import argparse
import json
import socket
import time
from collections import deque


class GestureDetector:
    """无依赖纯数值手势状态机，供 MediaPipe 关键点或 OpenCV 质心复用。"""

    def __init__(self, cooldown_sec=1.0):
        self.cooldown_sec = cooldown_sec
        self.history = deque()  # (t, x, y)
        self.last_gesture_t = -999.0
        self.raise_start_t = None

    def reset(self):
        self.history.clear()
        self.raise_start_t = None

    def update(self, now, nx, ny, hands_raised=False):
        """返回触发的手势名或 None。"""
        self.history.append((now, nx, ny))
        while self.history and now - self.history[0][0] > 1.2:
            self.history.popleft()

        # 1. 双手上举（持续 >= 0.35s）
        if hands_raised:
            if self.raise_start_t is None:
                self.raise_start_t = now
            if now - self.raise_start_t >= 0.35 and now - self.last_gesture_t > self.cooldown_sec:
                self.raise_start_t = None
                self.last_gesture_t = now
                self.history.clear()
                return "raise_hands"
        else:
            self.raise_start_t = None

        if len(self.history) < 5 or now - self.last_gesture_t <= self.cooldown_sec:
            return None

        # 2. 跳跃（0.35s 内垂直上移 >= 0.12）
        for t0, x0, y0 in reversed(self.history):
            if now - t0 > 0.35:
                break
            if y0 - ny >= 0.12:
                self.last_gesture_t = now
                self.history.clear()
                return "jump"

        # 3. 左右挥手（1.2s 内往复 >= 2 次且跨度 >= 0.08）
        xs = [p[1] for p in self.history]
        reversals = 0
        last_dir = 0
        for i in range(1, len(xs)):
            dx = xs[i] - xs[i - 1]
            if abs(dx) < 0.015:
                continue
            d = 1 if dx > 0 else -1
            if last_dir != 0 and d != last_dir:
                reversals += 1
            last_dir = d
        if (max(xs) - min(xs)) >= 0.08 and reversals >= 2:
            self.last_gesture_t = now
            self.history.clear()
            return "wave"

        # 4. 横向划动（0.45s 内单向位移 >= 0.22）
        for t0, x0, y0 in reversed(self.history):
            dt = now - t0
            if dt > 0.45:
                break
            net_dx = nx - x0
            if dt >= 0.12 and abs(net_dx) >= 0.22 and reversals <= 1:
                self.last_gesture_t = now
                self.history.clear()
                return "swipe_right" if net_dx > 0 else "swipe_left"

        return None


def send_event(sock, host, port, payload):
    raw = (json.dumps(payload, ensure_ascii=False) + "\n").encode("utf-8")
    sock.sendto(raw, (host, port))


def run_self_test():
    det = GestureDetector(cooldown_sec=0.5)
    # 1. wave
    got = None
    for i, x in enumerate([0.40, 0.52, 0.38, 0.54, 0.39, 0.55]):
        got = det.update(1.0 + i * 0.1, x, 0.5, False) or got
    assert got == "wave", f"expected wave, got {got}"

    # 2. swipe_right
    det.reset()
    got = None
    for i, x in enumerate([0.20, 0.28, 0.36, 0.44, 0.52]):
        got = det.update(3.0 + i * 0.06, x, 0.5, False) or got
    assert got == "swipe_right", f"expected swipe_right, got {got}"

    # 3. raise_hands
    det.reset()
    got = None
    for i in range(6):
        got = det.update(5.0 + i * 0.1, 0.5, 0.4, True) or got
    assert got == "raise_hands", f"expected raise_hands, got {got}"

    # 4. jump
    det.reset()
    got = None
    for i, y in enumerate([0.60, 0.59, 0.58, 0.52, 0.42]):
        got = det.update(7.0 + i * 0.05, 0.5, y, False) or got
    assert got == "jump", f"expected jump, got {got}"
    print("AI_WEBCAM_BRIDGE SELF-TEST OK (wave / swipe_right / raise_hands / jump)")


def run_camera(args):
    import cv2
    import numpy as np

    try:
        import mediapipe as mp
        use_mp = True
    except ImportError:
        mp = None
        use_mp = False

    cap = cv2.VideoCapture(args.camera)
    if not cap.isOpened():
        raise RuntimeError(f"无法打开摄像头 index={args.camera}")
    cap.set(cv2.CAP_PROP_FRAME_WIDTH, args.width)
    cap.set(cv2.CAP_PROP_FRAME_HEIGHT, args.height)

    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    det = GestureDetector()
    pose = mp.solutions.pose.Pose(model_complexity=0, min_detection_confidence=0.5, min_tracking_confidence=0.5) if use_mp else None
    print(f"[AiBridge] camera={args.camera} mode={'MediaPipe-Pose' if use_mp else 'OpenCV-Motion'} -> {args.host}:{args.port} ({args.sensor}/{args.zone})")

    present = False
    last_valid = 0.0
    last_point = 0.0
    bg = None
    prev = None

    try:
        while True:
            ok, frame = cap.read()
            if not ok:
                time.sleep(0.05)
                continue
            if args.flip_x:
                frame = cv2.flip(frame, 1)
            now = time.time()
            detected = False
            nx, ny = 0.5, 0.5
            hands_raised = False

            if use_mp:
                rgb = cv2.cvtColor(frame, cv2.COLOR_BGR2RGB)
                res = pose.process(rgb)
                if res.pose_landmarks:
                    lm = res.pose_landmarks.landmark
                    # 取双肩与双手腕平均作为主体交互点
                    lw, rw = lm[15], lm[16]
                    ls, rs = lm[11], lm[12]
                    if max(ls.visibility, rs.visibility) > 0.4:
                        detected = True
                        active_w = lw if lw.visibility >= rw.visibility else rw
                        nx = float(np.clip(active_w.x if active_w.visibility > 0.4 else (ls.x + rs.x) * 0.5, 0.0, 1.0))
                        ny = float(np.clip(active_w.y if active_w.visibility > 0.4 else (ls.y + rs.y) * 0.5, 0.0, 1.0))
                        hands_raised = (lw.visibility > 0.4 and rw.visibility > 0.4 and lw.y < ls.y - 0.05 and rw.y < rs.y - 0.05)
            else:
                gray = cv2.resize(cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY), (64, 48)).astype(np.float32) / 255.0
                if bg is None:
                    bg = gray.copy()
                    prev = gray.copy()
                    continue
                fg = (np.abs(gray - prev) >= 0.08) | (np.abs(gray - bg) >= 0.11)
                prev = gray
                bg = np.where(fg, bg * 0.996 + gray * 0.004, bg * 0.96 + gray * 0.04)
                ratio = float(fg.mean())
                top_ratio = float(fg[:17, :].mean())
                # 投影画面整体变化会让“整幅都算前景”，占比接近 1.0，此时不判为人，
                # 与 Unity 端 WebcamMotionProvider 的 GlobalChangeRatio 保持一致。
                if ratio > 0.55:
                    detected = False
                elif ratio >= (0.008 if present else 0.018):
                    detected = True
                    ys, xs = np.where(fg)
                    nx = float(xs.mean() / 64.0)
                    ny = float(ys.mean() / 48.0)
                    hands_raised = top_ratio >= 0.045

            if detected:
                last_valid = now
                if not present:
                    present = True
                    send_event(sock, args.host, args.port, {
                        "sensorId": args.sensor, "type": "presence", "zoneId": args.zone,
                        "hasPosition": False, "confidence": 0.9
                    })
                if now - last_point >= 0.1:
                    last_point = now
                    send_event(sock, args.host, args.port, {
                        "sensorId": args.sensor, "type": "point", "zoneId": args.zone,
                        "x": nx, "y": ny, "normalized": True, "hasPosition": True, "confidence": 0.85
                    })
                g = det.update(now, nx, ny, hands_raised)
                if g:
                    send_event(sock, args.host, args.port, {
                        "sensorId": args.sensor, "type": "gesture", "gesture": g, "zoneId": args.zone,
                        "x": nx, "y": ny, "normalized": True, "hasPosition": True, "confidence": 0.9
                    })
                    print(f"[AiBridge] gesture={g} xy=({nx:.2f},{ny:.2f})")
            elif present and now - last_valid > 0.6:
                present = False
                det.reset()
                send_event(sock, args.host, args.port, {
                    "sensorId": args.sensor, "type": "leave", "zoneId": args.zone,
                    "hasPosition": False, "confidence": 0.85
                })
    finally:
        cap.release()
        if pose is not None:
            pose.close()
        sock.close()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--camera", type=int, default=0)
    ap.add_argument("--sensor", default="S1")
    ap.add_argument("--zone", default="C01")
    ap.add_argument("--host", default="127.0.0.1")
    ap.add_argument("--port", type=int, default=3335)
    ap.add_argument("--width", type=int, default=640)
    ap.add_argument("--height", type=int, default=480)
    ap.add_argument("--no-flip", dest="flip_x", action="store_false")
    ap.add_argument("--self-test", action="store_true")
    args = ap.parse_args()
    if args.self_test:
        run_self_test()
    else:
        run_camera(args)


if __name__ == "__main__":
    main()
