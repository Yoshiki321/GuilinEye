"""依据原片足底、斗笠和镜头透视，离线生成 B02 走路轨迹。只读原图，运行时不做像素分析。"""
from pathlib import Path
import numpy as np
from PIL import Image

ROOT = Path(__file__).resolve().parents[1] / "unity/GuilinEye/Assets/QingLan"
CONTACTS = [(0, 13, 1), (20, 29, 0), (35, 44, 1), (50, 60, 0), (66, 75, 1),
            (81, 91, 0), (97, 106, 1), (112, 122, 0), (128, 137, 1),
            (143, 149, 0), (158, 165, 0), (170, 174, 1)]
# 46 与 77 同相位，均为左脚着地、右脚抬跟。只在原片背对镜头时增加两对左右步。
ALLEY = np.r_[0:77, 46:77, 46:120]


def measure(name: str, count: int) -> np.ndarray:
    directory = ROOT / "Textures" / name
    rows = []
    for i in range(count):
        with Image.open(directory / f"frame_{i:03d}.png") as image:
            y, x = np.where(np.asarray(image.getchannel("A")) > 128)
        top, bottom = y.min(), y.max()
        h = bottom - top + 1
        # 蓑衣和手臂摆动会引起包围盒宽度变化，跟踪斗笠而非包围盒中心。
        hat = x[y < top + h * .15].mean()
        center = np.median(x[(y >= top + h * .26) & (y < top + h * .48)])
        row = [hat, top, bottom, h]
        for side in (x < center, x >= center):
            shoe = (y > top + .84 * h) & side
            sole = y[shoe].max()
            row.extend([x[shoe & (y > sole - .022 * h)].mean(), sole])
        rows.append(row)
    return np.array(rows)


def fit(target: np.ndarray, weight: float) -> np.ndarray:
    """锁定首尾位置，抑制重心加速度的尖峰。"""
    n = len(target)
    identity = np.eye(n)
    delta = np.diff(identity, axis=0)
    a = [identity, weight * np.diff(delta, axis=0), 1000 * identity[[0, -1]]]
    b = [target, np.zeros(n - 2), 1000 * target[[0, -1]]]
    matrix = np.vstack(a)
    return np.linalg.solve(matrix.T @ matrix, matrix.T @ np.concatenate(b))


def shore() -> np.ndarray:
    """依次跟踪布鞋前掌，换脚时保留原片的脚跟滚动和肩胯起伏。"""
    f = np.arange(96)
    directory = ROOT / "Textures/Scene2_V17_Shore_keyed"
    if not all((directory / f"frame_{i:03d}.png").is_file() for i in f):
        raise ValueError("上岸动作需要完整 96 帧")

    def curve(keys: list[int], values: list[float]) -> np.ndarray:
        return np.interp(f, keys, values)

    # 这版原画本身已沿纵深放大，额外的透视只需补齐站姿的首尾比例。
    u = np.clip((f-10)/73, 0, 1)
    scale = 305.45/372 + (420/488-305.45/372)*u*u*(3-2*u)
    pivot = np.array([487.5, 563])
    end = np.array([252.35, 70.69]) - (np.array([307, 86])*scale[-1])
    keys = [0, 10, 20, 29, 38, 47, 55, 62, 67, 74, 82, 89, 95]
    root = np.column_stack((
        fit(curve(keys, [0,0,-4,-10,-16,-24,-27,-30,-32,-25,-15,end[0],end[0]]), 9),
        fit(curve(keys, [0,0,-2,-3,-4,-5,-6,-6,-5,-4,-3,end[1],end[1]]), 9)))

    # 每段跟踪点均为原片中同一只鞋前掌的像素坐标。末步的双脚必须与打招呼首帧重合。
    def lock(times: list[int], xs: list[int], ys: list[int], target: tuple[float,float]) -> np.ndarray:
        src = np.column_stack((curve(times,xs), curve(times,ys)))
        return np.array(target) - root - (src-pivot)*scale[:,None]

    a = lock([0,12,20,24,28,30], [544,544,545,545,545,546], [553,553,557,559,562,563], (46.4,-8.2))
    b = lock([27,30,34,38,42,44,46,48,50], [636,638,636,632,628,626,624,621,617],
             [586,594,598,602,605,607,608,609,608], (112,26))
    c = lock([45,48,50,54,58,60,62,64,66,68], [767,766,764,756,751,744,737,733,729,727],
             [604,611,614,616,620,620,620,620,621,621], (196,38))
    d = lock([64,66,68,70,72,74,76,78,80,82,84,95], [831,828,824,820,814,808,802,796,790,787,783,783],
             [642,648,648,649,649,648,648,648,648,648,648,648],
             tuple(end+([783,648]-pivot)*scale[-1]))
    e = lock([81,82,84,86,90,95], [873,876,874,872,870,870], [633,635,635,635,635,635],
             tuple(end+([870,635]-pivot)*scale[-1]))

    # 交叉时共用承重脚位移，避免切开重叠的腿。分离以后才转移到下一只脚。
    def mix(x: np.ndarray, y: np.ndarray, start: int, stop: int) -> np.ndarray:
        v = np.clip((f-start)/(stop-start), 0, 1)[:,None]
        return x + (y-x)*v*v*(3-2*v)

    left = mix(mix(mix(a,b,30,36),c,48,56),d,66,73)
    right = mix(mix(mix(mix(a,b,22,28),c,38,45),d,59,65),e,76,82)
    # 着地后的两脚间隙随校正量变化，分界取校正后的中点。
    split = curve([0,22,25,28,32,36,38,40,41,45,48,54,58,60,62,64,66,70,74,78,80,95],
                  [490,555,565,573,585,610,635,639,653,674,671,668,723,744,756,761,756,750,785,802,810,808])
    split += .5*(left[:,0]+right[:,0])/scale
    for lo,hi,err in [(0,22,right-a),(22,30,left-a),(28,38,right-b),(36,48,left-b),
                       (45,59,right-c),(56,66,left-c),(65,76,right-d),(73,95,left-d),(82,95,right-e)]:
        if np.abs(err[lo:hi+1]).max() > .01:
            raise ValueError(f"落点约束异常 {lo}..{hi}")
    shadow = np.column_stack((fit(curve([0,14,28,45,65,82,95],[0,26,89,162,220,252,252]),14),
                              fit(curve([0,14,28,45,65,82,95],[0,-5,17,30,63,68,68]),14)))
    height = scale * fit(curve([0,12,28,40,54,65,82,95],[372,372,398,430,450,480,488,488]),12)
    units = scale[:,None]*[1280,-720]
    knee = curve([0,28,48,66,95],[.407,.371,.348,.31,.31])
    return np.column_stack((f,root,scale,shadow,height,right/units,split/1280,-knee,left/units))



def market() -> np.ndarray:
    """以斗笠和肩部的连续运动确定重心，脚离地时不再拿鞋底当作地平线。"""
    directory = ROOT / "Textures/Scene2_V18_Market_keyed"
    f = np.arange(192)
    points = []
    for i in f:
        with Image.open(directory / f"frame_{i:03d}.png") as image:
            if image.size != (448,544):
                raise ValueError(f"茶摊行走帧尺寸异常 {i}")
            y, x = np.where(np.asarray(image.getchannel("A")) > 128)
        top = y.min()
        hat = x[y < top+40].mean()
        shoulder = x[(y >= top+95) & (y < top+175)].mean()
        points.append([hat,top,shoulder])
    hat,top,shoulder = np.array(points).T
    # 斗笠的旋转会改变轮廓，肩线只参与滤掉相邻帧的横向抖动。
    center = .6*hat + .4*shoulder
    jitter = center - fit(center, 11)
    def curve(ticks: list[int], values: list[float], smoothing: float) -> np.ndarray:
        return fit(np.interp(f, ticks, values), smoothing)

    # 转身和收步慢于中段。画面中的高度变化由实测尺度和纵深决定。
    x = curve([0,8,20,34,44,63,103,130,143,152,169,181,191],
              [0,.4,10,24,47,127,295,415,463,482,495,498,498], 26)
    y = curve([0,30,45,82,110,145,170,191],[0,0,-14,-33,-52,-73,-74.5,-74.5], 32)
    size = curve([0,21,40,60,84,103,125,143,156,191],
                 [420/452,.929,.947,.992,1.042,1.098,1.18,1.223,1.219,400/328], 32)
    crown = curve([0,14,28,36,47,59,68,79,92,101,111,123,132,142,154,170,191],
                  [-419,-419,-417,-419,-431,-436,-442,-463,-472,-474,-471,-470,
                   -466,-469,-475,-473,-473.3], 12)
    # 裁去绿幕空白后，锚点为画幅中心。只修正像素取整，不抹平原有转身。
    ox = x + 12 - jitter*size
    oy = crown - (top-272)*size
    if np.abs(np.diff(x,2)).max() > .3 or np.abs(np.diff(crown,2)).max() > .3:
        raise ValueError("茶摊行走重心速度突变")
    print("茶摊行走，最大横向步进、纵向步进",np.max(np.diff(x)),np.max(abs(np.diff(crown))))
    return np.column_stack((f,ox,oy,size,x,y,y-crown+1,np.zeros((len(f),4))))



def recede(stage: bool) -> np.ndarray:
    raw = measure("Scene2_V10_W4_AlleyCorner_keyed", 120)
    # 看戏前用同一背影迈步，末尾倒放起步的半步收脚。
    order = np.r_[0:46, 6:-1:-1] if stage else ALLEY
    hat, top, bottom, height = raw[order, :4].T
    f = np.arange(len(order))
    if stage:
        u = np.clip((f-4)/45, 0, 1)
        progress = u*u*(3-2*u)
        h = 400 - (400-291.152586)*progress
        y = -25*progress
        x = 24.57*progress
    else:
        h0 = .525 / 6.58 * 1139 / 751 * 750 * 3.37 / 3.72 * 4.88 / 4.52 * 3.28 / 4.64 * 3.60
        t = [0, 6, 16, 32, 47, 63, 78, 94, 109, 125, 140, 155, 169, 181]
        h = fit(np.interp(f, t, [h0, 225, 213, 192, 173, 154, 137, 121, 106, 92, 79, 65, 54, 51]), 38)
        y = (h-h0) * (152 / (h0-51))
        x = np.interp(f, [0, 15, 45, 80, 110, 140, 151, 158, 166, 175, 181],
                      [0, 1, 5, 10, 16, 23, 25, 30, 40, 53, 63])
    # 透视与重心连续推进。不能把鞋底锁定误差加给整个身体，否则每次换脚会向前冲。
    scale = h / fit(raw[:, 3], 16)[order]
    sway = (hat - fit(raw[:, 0], 35)[order]) * scale
    x = fit(x + .58*sway, 6)
    x += (hat[0]-563.5)*scale[0] - x[0]
    origin_x = x - (hat - 563.5) * scale
    origin_y = y - (bottom - 649) * scale
    # 只在承重小腿上分摊足底误差，膝盖上方不受约束，摆动脚保留原画。
    feet = raw[order, 4:].reshape(-1, 2, 2)
    sole = (feet - [563.5, 649])*scale[:,None,None]
    screen = sole + np.column_stack((origin_x, origin_y))[:,None,:]
    offsets = np.zeros((len(order),4))
    for start, end, side in CONTACTS:
        if end >= len(f):
            break
        track = screen[:,side]
        section = track[start:end+1]
        anchor = section.mean(axis=0) if start else track[0]
        adjust = anchor-section
        for i in range(max(0,start-2), min(len(f),end+3)):
            j = np.clip(i,start,end)
            weight = (1, .70, .26)[abs(i-j)]
            offset = adjust[j-start]*weight/scale[i]
            # 纹理坐标从下往上，中心线分开左右两脚。
            offsets[i] = [* (offset*[1/1280,-1/720]),
                          (feet[i,:,0].mean()/1280)*(1 if side else -1), (720-bottom[i]+height[i]*.24)/720]
    speed = -np.diff(y)
    print('戏台' if stage else '巷子', '最大帧位移',speed.max(),'最大速度变化',abs(np.diff(speed)).max(),
          '鞋底调整峰值',np.max(abs(offsets[:,:2]*[1280,720])*scale[:,None]))
    if not stage and (speed.max()>1.35 or np.max(abs(np.diff(speed)))>.12):
        raise ValueError('巷子纵深速度不连续')
    return np.column_stack((order, origin_x, origin_y, scale, x, y, h, offsets))


def main() -> None:
    lines = ["// 由 tools/bake_scene2_walks.py 根据已抠像的序列帧生成，须随原片同步更新。",
             "internal static class Scene2Footsteps", "{",
             "    internal readonly struct Sample", "    {",
             "        internal readonly int frame;",
             "        internal readonly float x, y, scale, footX, footY, height;", "        internal readonly UnityEngine.Vector4 ankle;", "        internal readonly UnityEngine.Vector4 otherAnkle;",
             "        internal Sample(int frame, float x, float y, float scale, float footX, float footY, float height, float dx, float dy, float split, float knee, float lx = 0, float ly = 0)",
             "        {", "            this.frame = frame; this.x = x; this.y = y; this.scale = scale;",
             "            this.footX = footX; this.footY = footY; this.height = height;", "            ankle = new UnityEngine.Vector4(dx, dy, split, knee);", "            otherAnkle = new UnityEngine.Vector4(lx, ly, 0, 0);",
             "        }", "    }"]
    for key, data in (("Shore", shore()), ("Market", market()), ("Stage", recede(True)), ("Lane", recede(False))):
        lines.append(f"    internal static readonly Sample[] {key} = {{")
        for frame, *values in data:
            args = ", ".join(f"{v:.6f}f" for v in values)
            lines.append(f"        new({int(frame)}, {args}),")
        lines.append("    };")
    lines.append("}")
    (ROOT / "Scripts/Scene2Footsteps.cs").write_text("\n".join(lines)+"\n", encoding="utf-8")


if __name__ == "__main__":
    main()
