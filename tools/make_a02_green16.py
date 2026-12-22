"""A02 绿幕 16:9 版: 绿幕视频强去溢色抠像 -> RGBA帧序列; 背景webp(竖画居中+绿两侧) -> 16:9烘焙背景.
用法: python make_a02_green16.py preview 1.0
      python make_a02_green16.py frames
"""
import cv2
import numpy as np
import sys
import os
from PIL import Image

BASE = r"D:\造物空间\GuilinEye\unity\GuilinEye\Assets\_Project\Modules\A02\Scenes"
BG_WEBP = os.path.join(BASE, "fc3acd8c-fca3-4442-9e2f-4fd0b566f59c.webp")
BG_PNG = os.path.join(BASE, "A02_Background.png")

LAYERS = [
    ("L1_StagePerformer", "不要移动、拉伸镜头，人物自然运动。不要缩放里面的任何元素_09b13fcb.mp4", 2.9, -492, -515),
    ("L2_Audience",       "不要移动、拉伸镜头，人物自然运动。_6dbbd2cc.mp4", 2.75, -553, -327),
    ("L3_FrontPeople",    "不要移动、拉伸镜头，人物自然运动。_54ac9cbb.mp4", 2.52, -482, -294),
]
CANVAS_W, CANVAS_H = 640, 360
STEP = 2
K3 = np.ones((3, 3), np.uint8)


def green_key(fr_bgr):
    """强去溢色抠像: dominant 阈值 + 小连通域清理 + 小孔填充 + 边缘腐蚀1px + 全局强去溢色."""
    f = fr_bgr.astype(np.float32)
    b, g, r = f[..., 0], f[..., 1], f[..., 2]
    maxrb = np.maximum(r, b)
    d = g - maxrb
    a_bg = np.clip((d - 45.0) / 65.0, 0, 1)
    a_bg = a_bg * a_bg * (3 - 2 * a_bg)
    alpha = 1.0 - a_bg

    m = (alpha > 0.5).astype(np.uint8)
    n, lab, stats, _ = cv2.connectedComponentsWithStats(m, 8)
    keep = np.zeros(m.shape, dtype=bool)
    for i in range(1, n):
        if stats[i, cv2.CC_STAT_AREA] >= 150:
            keep[lab == i] = True
    keep = cv2.morphologyEx(keep.astype(np.uint8), cv2.MORPH_CLOSE, K3).astype(bool)
    # 填小孔(绿衣误抠)
    inv = (~keep).astype(np.uint8)
    n2, lab2, stats2, _ = cv2.connectedComponentsWithStats(inv, 4)
    border = set(np.unique(np.concatenate([lab2[0, :], lab2[-1, :], lab2[:, 0], lab2[:, -1]])).tolist())
    for i in range(1, n2):
        if i not in border and stats2[i, cv2.CC_STAT_AREA] <= 3000:
            keep[lab2 == i] = True
    # 边缘腐蚀1px: 把带溢色的最外圈像素切掉
    core = cv2.erode(keep.astype(np.uint8), K3).astype(bool)
    alpha = np.where(core, np.maximum(alpha, 0.92), alpha * 0.35)
    alpha = cv2.GaussianBlur(alpha.astype(np.float32), (0, 0), 0.7)
    alpha = np.clip(alpha, 0, 1)

    # 强去溢色: 所有前景像素把绿通道 excess 压到 12%
    excess = np.clip(d, 0, None)
    out = fr_bgr.copy().astype(np.float32)
    out[..., 1] = np.clip(g - excess * 0.88, 0, 255)
    return alpha, out.astype(np.uint8)


def load_painting_bbox():
    im = Image.open(BG_WEBP).convert("RGB")
    arr = np.array(im).astype(np.int16)
    r, g, b = arr[..., 0], arr[..., 1], arr[..., 2]
    d = g - np.maximum(r, b)
    paint = d < 60
    colfrac = paint.mean(axis=0)
    cols = np.where(colfrac > 0.9)[0]
    x0, x1 = cols.min(), cols.max()
    return im.crop((x0, 0, x1 + 1, im.height)), (x0, x1)


def bake_bg(width=CANVAS_W):
    paint, bbox = load_painting_bbox()
    paint.save(r"C:\Users\DJ smart center\AppData\Local\Temp\opencode\a02g16_painting.jpg", quality=90)
    H = CANVAS_H if width == CANVAS_W else int(round(width * CANVAS_H / CANVAS_W))
    W = width
    pw, ph = paint.size
    # 两侧绿幕填充不显示: 输出 RGBA, 中央竖画不透明, 两侧 alpha=0 全透明
    sharp_w = int(round(H * pw / ph))
    sharp = paint.resize((sharp_w, H), Image.LANCZOS)
    canvas = np.zeros((H, W, 4), dtype=np.uint8)
    x0 = (W - sharp_w) // 2
    canvas[:, x0:x0 + sharp_w, :3] = np.array(sharp)
    canvas[:, x0:x0 + sharp_w, 3] = 255
    return cv2.cvtColor(canvas, cv2.COLOR_RGBA2BGRA), bbox, sharp_w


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
    if tw <= 0 or th <= 0:
        return canvas
    lr = cv2.resize(layer, (tw, th), interpolation=cv2.INTER_AREA)
    ar = cv2.resize(alpha, (tw, th), interpolation=cv2.INTER_AREA)
    x0, y0 = max(0, int(round(ox))), max(0, int(round(oy)))
    x1, y1 = min(W, int(round(ox)) + tw), min(H, int(round(oy)) + th)
    if x1 <= x0 or y1 <= y0:
        return canvas
    oxi, oyi = int(round(ox)), int(round(oy))
    sub_l = lr[y0 - oyi:y1 - oyi, x0 - oxi:x1 - oxi].astype(np.float32)
    sub_a = ar[y0 - oyi:y1 - oyi, x0 - oxi:x1 - oxi][..., None]
    canvas[y0:y1, x0:x1] = (sub_l * sub_a + canvas[y0:y1, x0:x1].astype(np.float32) * (1 - sub_a)).astype(np.uint8)
    return canvas


def composite_at(t):
    canvas, bbox, sharp_w = bake_bg()
    canvas = canvas.copy()
    print("painting bbox cols:", bbox, "sharp_w:", sharp_w)
    for name, fn, s, ox, oy in LAYERS:
        cap = cv2.VideoCapture(os.path.join(BASE, fn))
        fr = frame_at(cap, t)
        cap.release()
        a, col = green_key(fr)
        canvas = paste(canvas, col, a, s, ox, oy)
    return canvas


def gen_frames():
    bg1280, bbox, sharp_w = bake_bg(1280)
    Image.fromarray(cv2.cvtColor(bg1280, cv2.COLOR_BGR2RGB)).save(BG_PNG)
    print("bg png:", BG_PNG, "bbox:", bbox, "sharp_w@1280:", sharp_w)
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
    outd = r"C:\Users\DJ smart center\AppData\Local\Temp\opencode"
    if mode == "preview":
        t = float(sys.argv[2]) if len(sys.argv) > 2 else 1.0
        fr = composite_at(t)
        p = os.path.join(outd, f"a02g16_comp_{t}.jpg")
        cv2.imwrite(p, fr, [cv2.IMWRITE_JPEG_QUALITY, 92])
        print("saved", p, fr.shape)
        # L3 抠图边缘检查(洋红底) + 放大边缘裁剪
        cap = cv2.VideoCapture(os.path.join(BASE, LAYERS[2][1]))
        f = frame_at(cap, t)
        cap.release()
        a, col = green_key(f)
        mag = np.zeros_like(f); mag[:] = (255, 0, 255)
        prev = (col.astype(np.float32) * a[..., None] + mag.astype(np.float32) * (1 - a[..., None])).astype(np.uint8)
        p2 = os.path.join(outd, f"a02g16_key_{t}.jpg")
        cv2.imwrite(p2, prev, [cv2.IMWRITE_JPEG_QUALITY, 92])
        print("saved", p2)
        # 观众绿衣检查
        cap = cv2.VideoCapture(os.path.join(BASE, LAYERS[1][1]))
        f1 = frame_at(cap, t)
        cap.release()
        a1, col1 = green_key(f1)
        prev1 = (col1.astype(np.float32) * a1[..., None] + mag.astype(np.float32) * (1 - a1[..., None])).astype(np.uint8)
        p3 = os.path.join(outd, f"a02g16_keyaud_{t}.jpg")
        cv2.imwrite(p3, prev1, [cv2.IMWRITE_JPEG_QUALITY, 92])
        print("saved", p3)
    elif mode == "frames":
        gen_frames()


if __name__ == "__main__":
    main()
