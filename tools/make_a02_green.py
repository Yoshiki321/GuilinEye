"""A02 绿幕版: 绿幕视频 -> RGBA 帧序列(12fps) + 竖版画布(640x711)离线合成预览.
绿键: 以 G-max(R,B)  dominant 阈值抠像 + 溢色去除 + 小连通域清理/小孔填充.
用法: python make_a02_green.py preview 1.0   # 出一帧合成预览
      python make_a02_green.py frames        # 生成 FrameSeq PNG + 背景 PNG
"""
import cv2
import numpy as np
import subprocess
import sys
import os
from PIL import Image
from scipy import ndimage

BASE = r"D:\造物空间\GuilinEye\unity\GuilinEye\Assets\_Project\Modules\A02\Scenes"
BG_WEBP = os.path.join(BASE, "79049596-e675-4113-a033-22f697b84fc8.webp")
BG_PNG = os.path.join(BASE, "A02_Background.png")

# 层: (源文件, FrameSeq子目录, 缩放s, ox, oy)  画布 640x711
LAYERS = [
    ("L1_StagePerformer", "不要移动、拉伸镜头，人物自然运动。_27bd4dd8.mp4", 0.55, 182, 159),
    ("L2_Audience",       "不要移动、拉伸镜头，人物自然运动。_3e8baeb4.mp4", 0.72, 70, 202),
    ("L3_FrontPeople",    "不要移动、拉伸镜头，人物自然运动。_b827742f.mp4", 1.18, -57, 286),
]
CANVAS_W, CANVAS_H = 640, 711
STEP = 2

K3 = np.ones((3, 3), np.uint8)


def green_key(frame_bgr):
    """返回 (alpha 0-1 float32, decontaminated BGR)."""
    f = frame_bgr.astype(np.float32)
    b, g, r = f[..., 0], f[..., 1], f[..., 2]
    maxrb = np.maximum(r, b)
    d = g - maxrb                      # 绿幕 dominant: 幕布 ~200+, 衣物上的绿 ~<50
    a_bg = np.clip((d - 55.0) / 75.0, 0, 1)
    a_bg = a_bg * a_bg * (3 - 2 * a_bg)  # smoothstep 化
    alpha = 1.0 - a_bg
    # 清理: 去小连通域(溢色噪点), 填小孔(衣服绿块误抠)
    m = (alpha > 0.5).astype(np.uint8)
    n, lab, stats, _ = cv2.connectedComponentsWithStats(m, 8)
    keep = np.zeros(m.shape, dtype=bool)
    for i in range(1, n):
        if stats[i, cv2.CC_STAT_AREA] >= 150:
            keep[lab == i] = True
    keep = cv2.morphologyEx(keep.astype(np.uint8), cv2.MORPH_CLOSE, K3).astype(bool)
    inv = (~keep).astype(np.uint8)
    n2, lab2, stats2, _ = cv2.connectedComponentsWithStats(inv, 4)
    border = set(np.unique(np.concatenate([lab2[0, :], lab2[-1, :], lab2[:, 0], lab2[:, -1]])).tolist())
    for i in range(1, n2):
        if i not in border and stats2[i, cv2.CC_STAT_AREA] <= 3000:
            keep[lab2 == i] = True
    # alpha 融合: 掩膜内用原 alpha 的边缘过渡, 主体内部强制 1
    alpha = np.where(keep, np.maximum(alpha, 0.85), alpha * 0.15)
    alpha = cv2.GaussianBlur(alpha.astype(np.float32), (0, 0), 0.8)
    alpha = np.clip(alpha, 0, 1)
    # 溢色去除: 绿通道向 max(R,B) 拉回; 用膨胀过的 a_bg 让边缘带(主体内侧)也强力去溢色, 内部衣物轻度处理
    excess = np.clip(d, 0, None)
    a_bg_d = cv2.GaussianBlur(a_bg.astype(np.float32), (0, 0), 3.0)
    g2 = g - excess * (0.15 + 0.85 * a_bg_d)
    out = frame_bgr.copy().astype(np.float32)
    out[..., 1] = np.clip(g2, 0, 255)
    return alpha, out.astype(np.uint8)


def load_bg(width=CANVAS_W):
    im = Image.open(BG_WEBP).convert("RGB")
    h = int(round(width * im.height / im.width))
    im = im.resize((width, h), Image.LANCZOS)
    return cv2.cvtColor(np.array(im), cv2.COLOR_RGB2BGR), h


def frame_at(cap, t):
    cap.set(cv2.CAP_PROP_POS_MSEC, t * 1000)
    ok, fr = cap.read()
    if not ok:
        cap.set(cv2.CAP_PROP_POS_FRAMES, 0)
        ok, fr = cap.read()
    return fr


def paste(canvas, layer, alpha, s, ox, oy):
    H, W = canvas.shape[:2]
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
    canvas, h = load_bg()
    canvas = canvas.copy()
    for name, fn, s, ox, oy in LAYERS:
        cap = cv2.VideoCapture(os.path.join(BASE, fn))
        fr = frame_at(cap, t)
        cap.release()
        a, col = green_key(fr)
        canvas = paste(canvas, col, a, s, ox, oy)
    return canvas


def gen_frames():
    # 背景 PNG (1280 宽)
    im = Image.open(BG_WEBP).convert("RGB")
    h = int(round(1280 * im.height / im.width))
    im.resize((1280, h), Image.LANCZOS).save(BG_PNG)
    print("bg png:", BG_PNG, 1280, h)
    out_root = r"D:\造物空间\GuilinEye\unity\GuilinEye\Assets\_Project\Modules\A02\FrameSeq"
    for name, fn, s, ox, oy in LAYERS:
        outdir = os.path.join(out_root, name)
        os.makedirs(outdir, exist_ok=True)
        cap = cv2.VideoCapture(os.path.join(BASE, fn))
        idx = out_i = 0
        while True:
            ok, fr = cap.read()
            if not ok:
                break
            if idx % STEP == 0:
                a, col = green_key(fr)
                rgba = cv2.cvtColor(col, cv2.COLOR_BGR2RGBA)
                alpha = np.clip(a * 255, 0, 255).astype(np.uint8)
                rgba[..., 3] = alpha
                rgba[alpha == 0] = 0
                Image.fromarray(rgba).save(os.path.join(outdir, f"f{out_i:03d}.png"))
                out_i += 1
            idx += 1
        cap.release()
        print(name, "frames:", out_i)


def main():
    mode = sys.argv[1] if len(sys.argv) > 1 else "preview"
    outdir = r"C:\Users\DJ smart center\AppData\Local\Temp\opencode"
    if mode == "preview":
        t = float(sys.argv[2]) if len(sys.argv) > 2 else 1.0
        fr = composite_at(t)
        p = os.path.join(outdir, f"a02g_comp_{t}.jpg")
        cv2.imwrite(p, fr, [cv2.IMWRITE_JPEG_QUALITY, 92])
        print("saved", p, fr.shape)
        # L1 抠图边缘检查(洋红底)
        cap = cv2.VideoCapture(os.path.join(BASE, LAYERS[0][1]))
        f0 = frame_at(cap, t)
        cap.release()
        a, col = green_key(f0)
        mag = np.zeros_like(f0); mag[:] = (255, 0, 255)
        prev = (col.astype(np.float32) * a[..., None] + mag.astype(np.float32) * (1 - a[..., None])).astype(np.uint8)
        p2 = os.path.join(outdir, f"a02g_key_{t}.jpg")
        cv2.imwrite(p2, prev, [cv2.IMWRITE_JPEG_QUALITY, 92])
        print("saved", p2)
        # L2 观众(绿衣女性检查)
        cap = cv2.VideoCapture(os.path.join(BASE, LAYERS[1][1]))
        f1 = frame_at(cap, t)
        cap.release()
        a1, col1 = green_key(f1)
        prev1 = (col1.astype(np.float32) * a1[..., None] + mag.astype(np.float32) * (1 - a1[..., None])).astype(np.uint8)
        p3 = os.path.join(outdir, f"a02g_keyaud_{t}.jpg")
        cv2.imwrite(p3, prev1, [cv2.IMWRITE_JPEG_QUALITY, 92])
        print("saved", p3)
    elif mode == "frames":
        gen_frames()


if __name__ == "__main__":
    main()
