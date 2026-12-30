"""重新编排 B02 的 Flow 猫狗原片，保留原始贴图，合成独立的前景循环。"""
from functools import lru_cache

import cv2
import numpy as np
from PIL import Image
from scipy.interpolate import PchipInterpolator

from bake_scene2_market import TEXTURES, motion, tween

OUT = TEXTURES / "Scene2_V19_Pets_keyed"
COUNT = 312


@lru_cache(maxsize=12)
def pet(index: int, dog: bool) -> np.ndarray:
    # 原片首尾包含朝向突变，只在两只动物都面向对方的区间取样。
    path = TEXTURES / "Scene2_FG1_Pets_flow_keyed" / f"frame_{index:03d}.png"
    with Image.open(path) as src:
        rect = (100,150,668,590) if dog else (668,150,1212,590)
        frame = np.array(src.crop(rect).convert("RGBA"))
    if frame[:,[0,-1],3].max() > 64:
        raise ValueError(f"前景轮廓越界 {index}")
    return frame


@lru_cache(maxsize=6)
def flow(start: int, end: int, dog: bool) -> tuple[np.ndarray, ...]:
    return motion(pet(start,dog),pet(end,dog))


def sample(pose: float, dog: bool) -> np.ndarray:
    # 猫咪的两次落地姿势接近，让它在重心站稳后衔接下一次动作。
    pose = float(pose)
    if pose <= 0:
        return tween(flow(32,63,False), -pose)
    i = int(pose)
    if pose-i < .00001:
        return pet(i,dog)
    return tween(flow(i,i+1,dog),pose-i)


def tracks() -> tuple[np.ndarray, ...]:
    t = np.arange(COUNT)/2
    dog = PchipInterpolator([0,14,29,39,49,59,69,75,83,92,101,112,126,144,156],
                            [5,16,26,35,44,53,62,62.8,55,45,36,26,17,10,5])(t)
    cat = PchipInterpolator([0,17,33,41,46,54,62,74,80,89,96,105,114,120,128,143,156],
                            [5,15,27,32,63,55,46,32,33,43,51,60,63,32,25,13,5])(t)
    for a,b,reverse in [(41,46,False),(114,120,True)]:
        mask = (t>=a)&(t<=b)
        u = (t[mask]-a)/(b-a)
        w = u*u*(3-2*u)
        cat[mask] = -(1-w if reverse else w)
    # 以近侧支撑爪的水平位移定步长，后腿蹬地和前爪接地之间允许腾空。
    dx = PchipInterpolator([4,10,16,20,24,26,29,32,35,38,41,44,46,50,53,56,59,62,64],
                           [-315,-311,-303,-293,-266,-254,-234,-202,-163,-124,-86,-47,-32,13,54,97,135,161,163])(dog)
    dy = PchipInterpolator([4,15,25,29,34,36,40,44,48,52,54,58,62,64],
                           [6,0,0,-2,-11,-13,0,2,0,-10,-13,0,0,0])(dog)
    cx = PchipInterpolator([0,40,46,50,54,58,62,66,76,87,92,96,100,106,114,120,156],
                           [-58,-58,-58,-32,-5,56,102,110,110,110,94,48,4,-42,-58,-58,-58])(t)
    cy = PchipInterpolator([0,49,54,59,62,70,86,92,97,101,107,112,156],
                           [0,0,-4,-16,-5,0,0,-5,-16,-4,0,0,0])(t)
    return dog,cat,dx,dy,cx,cy


def composite(canvas: np.ndarray, patch: np.ndarray, x: float, y: float) -> None:
    rgba = patch.astype(np.float32)
    rgba[:,:,:3] *= rgba[:,:,3:] / 255
    mat = np.float32([[.5,0,x*.5],[0,.5,y*.5]])
    small = cv2.warpAffine(rgba,mat,(canvas.shape[1],canvas.shape[0]),flags=cv2.INTER_LINEAR)
    canvas *= (1-small[:,:,3:]/255)
    canvas += small


def main() -> None:
    cv2.setNumThreads(5)
    OUT.mkdir(exist_ok=True)
    dog,cat,dx,dy,cx,cy = tracks()
    yy,xx = np.indices((244,800),dtype=np.float32)
    gaps = []
    for i in range(COUNT):
        puppy,kitty = sample(dog[i],True),sample(cat[i],False)
        # 画布在原素材坐标中的范围为 (-260,120) 至 (1340,608)。
        left, right = 360+dx[i], 928+cx[i]
        gap = right + np.where(kitty[:,:,3]>100)[1].min() - left - np.where(puppy[:,:,3]>100)[1].max()
        gaps.append(gap)
        out = np.zeros((244,800,4),np.float32)
        for patch,x,y,radius,ground in [(puppy,left,dy[i],77,553),(kitty,right,cy[i],60,559)]:
            py,px = np.where(patch[:,:,3]>100)
            if x+px.min()<3 or x+px.max()>1596 or py.min()+y+30<3:
                raise ValueError(f"宠物越界 {i}")
            center = x+px[py>210].mean()
            lift = max(0,ground-py.max()-150-y)
            falloff = ((xx-center*.5)/radius)**2+((yy-(ground-117)*.5)/11)**2
            shadow = np.maximum(0,1-falloff)**3 * (57-.55*lift)
            out[:,:,3] += shadow
        out[:,:,:3] = out[:,:,3:]*np.array([.25,.15,.07],np.float32)
        composite(out,puppy,left,30+dy[i])
        composite(out,kitty,right,30+cy[i])
        out[:,:,:3] *= 255/np.maximum(out[:,:,3:],1)
        result = np.clip(np.rint(out),0,255).astype(np.uint8)
        Image.fromarray(result).save(OUT/f"frame_{i:03d}.png", compress_level=2)
    print("最小轮廓间距及帧号",min(gaps),np.argmin(gaps))
    if min(gaps)<0:
        raise ValueError("猫狗轮廓重叠")


if __name__ == "__main__":
    main()

