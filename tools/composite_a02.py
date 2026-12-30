"""A02 四层视频叠加合成: 空舞台底图 + 舞者乐师 + 观众 + 前景人物(黑底抠像).
位置按《水月洞门》参考画的场景纵深与锚点(舞台地面/观众席/前景脚线)定.
用法: python composite_a02.py still 1.0   # 出一帧预览
      python composite_a02.py video      # 全片合成到 build/A02/A02_composite.mp4
"""
import cv2
import numpy as np
import subprocess
import sys
import os
from scipy import ndimage

BASE = r"D:\造物空间\GuilinEye\unity\GuilinEye\Assets\_Project\Modules\A02\Scenes"
V_BG = os.path.join(BASE, "不要移动、拉伸镜头，树叶自然运动_05788d64.mp4")      # 空舞台+地面(底)
V_STAGE = os.path.join(BASE, "不要移动、拉伸镜头，人物自然运动_3f87ff84.mp4")  # 红衣舞者+笛/鼓乐师
V_FRONT = os.path.join(BASE, "不要移动、拉伸镜头，人物自然运动_8bb289bb.mp4")  # 前景: 做饭/端碗/画扇/三弦
V_AUD = os.path.join(BASE, "不要移动、拉伸镜头，人物自然运动_9e9520b0.mp4")    # 中景: 看戏观众(背身)

# 每层: (文件, 缩放, 偏移x, 偏移y)  画布 640x360, 锚点见下
LAYERS = [
    (V_STAGE, 0.45, 185, 4),     # 舞者双脚落在舞台地面(~y122), 头顶近画框上沿
    (V_AUD,   0.75, 80, 66),     # 长凳脚线 ~y310, 头顶压舞台前沿下
    (V_FRONT, 0.74, 82, 118),    # 前景脚线出画底, 头顶 ~y165-195
]
W, H = 640, 360

KERNEL5 = np.ones((5, 5), np.uint8)
KERNEL3 = np.ones((3, 3), np.uint8)


def key_alpha(frame_bgr):
    """黑底抠像: 阈值掩膜 -> 去小连通域(虚线轮廓碎片) -> 闭合 -> 填洞 -> 轻膨胀+羽化."""
    m = frame_bgr.max(axis=2)
    mask = (m > 14).astype(np.uint8)
    n, lab, stats, _ = cv2.connectedComponentsWithStats(mask, 8)
    keep = np.zeros(mask.shape, dtype=bool)
    for i in range(1, n):
        if stats[i, cv2.CC_STAT_AREA] >= 250:
            keep[lab == i] = True
    keep = cv2.morphologyEx(keep.astype(np.uint8), cv2.MORPH_CLOSE, KERNEL3).astype(bool)
    # 不填孔: 人物间/肢体间的空洞是真背景须透出; 暗部(头发/衣褶outline)靠阈值本身覆盖
    # 开运算去掉粘连的虚线轮廓残片(细颈白点), 再羽化
    keep = cv2.morphologyEx(keep.astype(np.uint8), cv2.MORPH_OPEN, KERNEL3).astype(bool)
    keep = cv2.dilate(keep.astype(np.uint8), KERNEL3).astype(bool)
    alpha = keep.astype(np.float32)
    # 边缘带按亮度给半透明: 细烟/蒸汽等低亮细条不作实心块; 主体内核(头发暗部)保持实心
    core = cv2.erode(keep.astype(np.uint8), KERNEL3)
    core = cv2.erode(core, KERNEL3).astype(bool)
    lum_a = np.clip((m.astype(np.float32) - 6) / 64.0, 0, 1)
    alpha = np.where(core, alpha, alpha * lum_a)
    alpha = cv2.GaussianBlur(alpha, (0, 0), 0.9)
    return np.clip(alpha, 0, 1)


def decontaminate(frame_bgr, alpha):
    """源图=前景*a+黑*(1-a), 近似还原前景色, 去黑边."""
    a = np.clip(alpha[..., None], 0.15, 1.0)
    fg = frame_bgr.astype(np.float32) / a
    return np.clip(fg, 0, 255).astype(np.uint8)


def frame_at(cap, t):
    cap.set(cv2.CAP_PROP_POS_MSEC, t * 1000)
    ok, fr = cap.read()
    if not ok:
        cap.set(cv2.CAP_PROP_POS_FRAMES, 0)
        ok, fr = cap.read()
    return fr


def paste(canvas, layer, alpha, s, ox, oy):
    th, tw = int(round(layer.shape[0] * s)), int(round(layer.shape[1] * s))
    lr = cv2.resize(layer, (tw, th), interpolation=cv2.INTER_AREA)
    ar = cv2.resize(alpha, (tw, th), interpolation=cv2.INTER_AREA)
    x0, y0 = max(0, ox), max(0, oy)
    x1, y1 = min(W, ox + tw), min(H, oy + th)
    if x1 <= x0 or y1 <= y0:
        return canvas
    sub_l = lr[y0 - oy:y1 - oy, x0 - ox:x1 - ox].astype(np.float32)
    sub_a = ar[y0 - oy:y1 - oy, x0 - ox:x1 - ox][..., None]
    canvas[y0:y1, x0:x1] = (sub_l * sub_a + canvas[y0:y1, x0:x1].astype(np.float32) * (1 - sub_a)).astype(np.uint8)
    return canvas


def composite_at(t):
    caps = {}
    for p in [V_BG] + [l[0] for l in LAYERS]:
        caps[p] = cv2.VideoCapture(p)
    canvas = frame_at(caps[V_BG], t).copy()
    for path, s, ox, oy in LAYERS:
        fr = frame_at(caps[path], t)
        a = key_alpha(fr)
        canvas = paste(canvas, decontaminate(fr, a), a, s, ox, oy)
    for c in caps.values():
        c.release()
    return canvas


def main():
    mode = sys.argv[1] if len(sys.argv) > 1 else "still"
    out_dir = r"C:\Users\DJ smart center\AppData\Local\Temp\opencode"
    if mode == "still":
        t = float(sys.argv[2]) if len(sys.argv) > 2 else 1.0
        fr = composite_at(t)
        p = os.path.join(out_dir, f"a02_comp_{t}.jpg")
        cv2.imwrite(p, fr, [cv2.IMWRITE_JPEG_QUALITY, 92])
        print("saved", p)
        # 抠像边缘检查: V1 层放在洋红上
        cap = cv2.VideoCapture(V_STAGE)
        f1 = frame_at(cap, t)
        a = key_alpha(f1)
        mag = np.zeros_like(f1); mag[:] = (255, 0, 255)
        prev = (decontaminate(f1, a).astype(np.float32) * a[..., None] + mag.astype(np.float32) * (1 - a[..., None])).astype(np.uint8)
        p2 = os.path.join(out_dir, f"a02_key_{t}.jpg")
        cv2.imwrite(p2, prev, [cv2.IMWRITE_JPEG_QUALITY, 92])
        print("saved", p2)
        cap.release()
    elif mode == "video":
        cap_bg = cv2.VideoCapture(V_BG)
        nframes = int(cap_bg.get(cv2.CAP_PROP_FRAME_COUNT))
        fps = cap_bg.get(cv2.CAP_PROP_FPS) or 24
        caps = {V_BG: cap_bg}
        for pth in [l[0] for l in LAYERS]:
            caps[pth] = cv2.VideoCapture(pth)
        out = r"D:\造物空间\GuilinEye\build\A02\A02_composite.mp4"
        os.makedirs(os.path.dirname(out), exist_ok=True)
        cmd = ["ffmpeg", "-y", "-v", "error", "-f", "rawvideo", "-pix_fmt", "bgr24",
               "-s", f"{W}x{H}", "-r", str(fps), "-i", "-", "-an",
               "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", "17", "-preset", "medium", out]
        proc = subprocess.Popen(cmd, stdin=subprocess.PIPE)
        for i in range(nframes):
            canvas = None
            frames = {}
            for pth, c in caps.items():
                ok, fr = c.read()
                if not ok:
                    break
                frames[pth] = fr
            if len(frames) < len(caps):
                break
            canvas = frames[V_BG].copy()
            for path, s, ox, oy in LAYERS:
                a = key_alpha(frames[path])
                canvas = paste(canvas, decontaminate(frames[path], a), a, s, ox, oy)
            proc.stdin.write(canvas.tobytes())
            if i % 48 == 0:
                print("frame", i, "/", nframes)
        proc.stdin.close(); proc.wait()
        for c in caps.values():
            c.release()
        print("saved", out)


if __name__ == "__main__":
    main()
