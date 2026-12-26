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


def market() -> np.ndarray:
    raw = measure("Scene2_V10_W2_ToGirl_keyed", 96)
    hat, top, bottom, height = raw[:, :4].T
    f = np.arange(96)
    # 起步与收脚保留原动作，在遮挡区间分摊第 36、60 帧的过大位移。
    scale = .525 / 6.58 * 1139 / 751 * 750 * 3.37 / 3.72 * 4.88 / 452
    dx = (hat - hat[0]) * scale
    dy = (bottom - bottom[0]) * scale
    x = np.interp(f, [0, 7, 16, 22, 32, 50, 64, 71, 76, 95],
                  [0, 1, 23, 43, 132, 301, 433, 493, dx[76]-20, dx[-1]-20])
    x[77:] = dx[77:] - 20
    x = fit(x, 5)
    # 保留帽子随迈步轻微起伏，落点与后续摸头镜头一致。
    y = np.interp(f, [0, 16, 23, 37, 50, 64, 73, 95],
                  [0, 0, -13, -24, -38, -56, dy[-1]+90, dy[-1]+90])
    y = fit(y, 5)
    h = fit(height * scale, 12)
    # 船夫先贴着茶桌后沿走，等女孩回应以后才离开前景。
    u = np.clip((f-9)/64, 0, 1)
    ease = u*u*(3-2*u)
    x -= 24*ease
    y -= 10*ease
    # 脚下路径独立于人像大小，沿茶桌后缘逐渐退到母女身旁。
    h = fit(h + (420 - h[0])*(1-ease) + (400 - h[-1])*ease, 16)
    sizes = h / fit(height, 12)
    start_x = 334.5
    origin_x = x + (hat[0]-start_x)*sizes[0] - (hat-start_x)*sizes
    origin_y = y - (bottom-649)*sizes
    return np.column_stack((f, origin_x, origin_y, sizes, x, y, h, np.zeros((96, 4))))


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
             "        internal readonly float x, y, scale, footX, footY, height;", "        internal readonly UnityEngine.Vector4 ankle;",
             "        internal Sample(int frame, float x, float y, float scale, float footX, float footY, float height, float dx, float dy, float split, float knee)",
             "        {", "            this.frame = frame; this.x = x; this.y = y; this.scale = scale;",
             "            this.footX = footX; this.footY = footY; this.height = height;", "            ankle = new UnityEngine.Vector4(dx, dy, split, knee);",
             "        }", "    }"]
    for key, data in (("Market", market()), ("Stage", recede(True)), ("Lane", recede(False))):
        lines.append(f"    internal static readonly Sample[] {key} = {{")
        for frame, *values in data:
            args = ", ".join(f"{v:.6f}f" for v in values)
            lines.append(f"        new({int(frame)}, {args}),")
        lines.append("    };")
    lines.append("}")
    (ROOT / "Scripts/Scene2Footsteps.cs").write_text("\n".join(lines)+"\n", encoding="utf-8")


if __name__ == "__main__":
    main()
