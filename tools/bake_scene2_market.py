"""从已有 Flow 透明序列重采样茶摊对视和转身步行，供 B02 离线构建使用。"""
from pathlib import Path

import cv2
import numpy as np
from PIL import Image
from scipy.interpolate import PchipInterpolator

TEXTURES = Path(__file__).resolve().parents[1] / "unity/GuilinEye/Assets/QingLan/Textures"


def source(folder: Path, n: int, walk: bool) -> np.ndarray:
    with Image.open(folder / f"frame_{n:03d}.png") as image:
        if walk:
            y, x = np.where(np.asarray(image.getchannel("A")) > 128)
            top = y.min()
            cx = round(x[y < top + 40].mean())
            box = cx-224, top-32, cx+224, top+512
            if not (x.min() > box[0]+4 and x.max() < box[2]-4 and y.max() < box[3]-4):
                raise ValueError(f"走路画幅不足 {n}")
            image = image.crop(box)
        return np.asarray(image.convert("RGBA"))


def motion(a: np.ndarray, b: np.ndarray) -> tuple[np.ndarray, ...]:
    # 预乘透明度以免抠像区的原绿幕被带进帽沿或蓑衣。
    def prepare(im: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        rgba = im.astype(np.float32)
        rgba[:,:,:3] *= rgba[:,:,3:] / 255
        lum = cv2.cvtColor(rgba[:,:,:3], cv2.COLOR_RGB2GRAY)
        return rgba, (lum*.78 + rgba[:,:,3]*.22).astype(np.uint8)

    p, g = prepare(a)
    q, h = prepare(b)
    dis = cv2.DISOpticalFlow_create(cv2.DISOPTICAL_FLOW_PRESET_MEDIUM)
    dis.setFinestScale(0)
    grid = np.indices(g.shape, dtype=np.float32)[::-1].transpose(1,2,0).copy()
    return p, q, grid, dis.calc(g,h,None), dis.calc(h,g,None)


def tween(pair: tuple[np.ndarray, ...], t: float) -> np.ndarray:
    p, q, grid, ab, ba = pair

    def project(im: np.ndarray, flow: np.ndarray, weight: float) -> np.ndarray:
        uv = grid - flow*weight
        uv = grid - cv2.remap(flow, uv, None, cv2.INTER_LINEAR)*weight
        return cv2.remap(im, uv, None, cv2.INTER_LINEAR)

    rgba = cv2.addWeighted(project(p,ab,t), 1-t, project(q,ba,1-t), t, 0)
    rgba[:,:,:3] *= 255 / np.maximum(rgba[:,:,3:], 1)
    return np.clip(np.rint(rgba), 0, 255).astype(np.uint8)


def bake(src: str, dst: str, schedule: np.ndarray, walk: bool) -> None:
    output = TEXTURES / dst
    output.mkdir(exist_ok=True)
    prev = -1
    pair = None
    for j, frame in enumerate(schedule):
        i = int(frame)
        if prev != i:
            a = source(TEXTURES / src, i, walk)
            pair = None
            prev = i
        if frame - i < 1e-6:
            buf = a
        else:
            if pair is None:
                pair = motion(a, source(TEXTURES / src, i+1, walk))
            buf = tween(pair, float(frame-i))
        Image.fromarray(buf).save(output / f"frame_{j:03d}.png", compress_level=2)
    print(dst, len(schedule), flush=True)


if __name__ == "__main__":
    cv2.setNumThreads(6)
    # 35→36、59→60 的动作跨度约为两帧，时间从首尾近乎不动的站姿里挪出。
    ticks = np.full(95, 2)
    ticks[[35,59]] = 4
    ticks[[0,1,94]] = 1
    timing = np.r_[0, ticks.cumsum()]
    assert timing[-1] == 191
    bake("Scene2_V10_W2_ToGirl_keyed", "Scene2_V18_Market_keyed",
         np.interp(np.arange(192),timing,np.arange(96)), True)
    # 保留抬眼与眨眼原速，对视期间轻微抬颏再回落，等船夫转身再看回同伴。
    tea = PchipInterpolator([0,27,32,49,69,86,99,105,115,155],
                            [0,27,31,36,31,37,42,45,55,95])(np.arange(156))
    bake("Scene2_V13_Tea_keyed", "Scene2_V18_Tea_keyed", tea, False)

