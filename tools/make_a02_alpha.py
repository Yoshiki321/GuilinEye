"""A02 真抠图烘焙: 每层黑底视频 -> *_keyed.mp4(去污染颜色) + *_alpha.mp4(灰度alpha, limited range).
alpha 算法与 composite_a02.py 相同(阈值+连通域+边缘亮度软化), 即离线合成片同款.
用法: python make_a02_alpha.py
"""
import cv2
import numpy as np
import subprocess
import sys
import os

sys.path.insert(0, r"D:\造物空间\GuilinEye\tools")
from composite_a02 import key_alpha, decontaminate, V_STAGE, V_AUD, V_FRONT

CLIPS = [V_STAGE, V_AUD, V_FRONT]


def encode(frames_iter, out_path, crf):
    cmd = ["ffmpeg", "-y", "-v", "error",
           "-f", "rawvideo", "-pix_fmt", "bgr24", "-s", "640x360", "-r", "24", "-i", "-",
           "-an", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-crf", str(crf), "-preset", "medium", out_path]
    proc = subprocess.Popen(cmd, stdin=subprocess.PIPE)
    n = 0
    for fr in frames_iter:
        proc.stdin.write(fr.tobytes())
        n += 1
    proc.stdin.close()
    proc.wait()
    print("encoded", out_path, n, "frames", os.path.getsize(out_path) // 1024, "KB")


def main():
    for clip in CLIPS:
        base = clip[:-4]  # strip .mp4
        keyed_path = base + "_keyed.mp4"
        alpha_path = base + "_alpha.mp4"
        cap = cv2.VideoCapture(clip)
        nframes = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
        print("===", os.path.basename(clip), nframes, "frames")

        def gen():
            cap2 = cv2.VideoCapture(clip)
            while True:
                ok, fr = cap2.read()
                if not ok:
                    break
                a = key_alpha(fr)
                col = decontaminate(fr, a)
                mask = np.clip(a * 255.0, 0, 255).astype(np.uint8)
                mask3 = cv2.cvtColor(mask, cv2.COLOR_GRAY2BGR)
                yield col, mask3
            cap2.release()

        cols, masks_list = [], []
        # stream twice would need two passes; do single pass collecting via generators with tee-like lists in memory is heavy.
        # Instead: pass 1 colors, pass 2 masks (decode twice, acceptable).
        def gen_col():
            c = cv2.VideoCapture(clip)
            while True:
                ok, fr = c.read()
                if not ok:
                    break
                a = key_alpha(fr)
                yield decontaminate(fr, a)
            c.release()

        def gen_mask():
            c = cv2.VideoCapture(clip)
            while True:
                ok, fr = c.read()
                if not ok:
                    break
                a = key_alpha(fr)
                m = np.clip(a * 255.0, 0, 255).astype(np.uint8)
                yield cv2.cvtColor(m, cv2.COLOR_GRAY2BGR)
            c.release()

        encode(gen_col(), keyed_path, 16)
        encode(gen_mask(), alpha_path, 10)
        cap.release()
    print("done")


if __name__ == "__main__":
    main()
