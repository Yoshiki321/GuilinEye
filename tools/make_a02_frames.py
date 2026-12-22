"""A02 真抠图帧序列: 黑底视频每隔2帧抽1帧 -> RGBA PNG (12fps, 每层120帧), 供 SpriteRenderer 帧序列播放.
输出: Assets/_Project/Modules/A02/FrameSeq/<Layer>/f000.png ...
"""
import cv2
import numpy as np
import sys
import os
from PIL import Image  # cv2.imwrite 在中文路径下静默失败, 用 PIL

sys.path.insert(0, r"D:\造物空间\GuilinEye\tools")
from composite_a02 import key_alpha, decontaminate, V_STAGE, V_AUD, V_FRONT

OUT_ROOT = r"D:\造物空间\GuilinEye\unity\GuilinEye\Assets\_Project\Modules\A02\FrameSeq"
LAYERS = [
    ("L1_StagePerformer", V_STAGE),
    ("L2_Audience", V_AUD),
    ("L3_FrontPeople", V_FRONT),
]
STEP = 2  # 24fps 源每2帧取1 -> 12fps


def main():
    for name, clip in LAYERS:
        outdir = os.path.join(OUT_ROOT, name)
        os.makedirs(outdir, exist_ok=True)
        cap = cv2.VideoCapture(clip)
        idx = 0
        out_i = 0
        while True:
            ok, fr = cap.read()
            if not ok:
                break
            if idx % STEP == 0:
                a = key_alpha(fr)
                col = decontaminate(fr, a)
                alpha = np.clip(a * 255.0, 0, 255).astype(np.uint8)
                rgba = cv2.cvtColor(col, cv2.COLOR_BGR2RGBA)
                rgba[..., 3] = alpha
                # alpha 为0区域颜色置0, 便于压缩与干净边缘
                rgba[alpha == 0] = 0
                Image.fromarray(rgba).save(os.path.join(outdir, f"f{out_i:03d}.png"))
                out_i += 1
            idx += 1
        cap.release()
        print(name, "frames:", out_i, "dir:", outdir)


if __name__ == "__main__":
    main()
