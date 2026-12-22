using System.Collections.Generic;
using UnityEngine;

namespace GuilinEye.Core
{
    /// <summary>
    /// 正式版分辨率统一入口：所有画质档/通道分辨率只从 config/quality.json 与 config/canvas.json 读取，
    /// 不在代码里写死预览分辨率。ProjectionRig 通道 RT、A02 内嵌视频 RT、Player 输出窗口均走这里。
    /// </summary>
    public static class OfficialResolution
    {
        /// <summary>取画布上各通道 output 中像素面积最大的一路正式上屏分辨率（如 A-WALL=5333×3000，D-FLOOR=5882×3309）。</summary>
        public static bool TryGetForCanvas(string canvasId, out int width, out int height)
        {
            width = height = 0;
            if (ConfigDatabase.Canvas == null) return false;
            var canvas = ConfigDatabase.GetCanvas(canvasId);
            if (canvas == null) return false;
            long best = 0;
            if (canvas.channels != null)
            {
                foreach (var ch in canvas.channels)
                {
                    if (ch == null || ch.output == null || ch.output.Length < 2) continue;
                    int w = ch.output[0], h = ch.output[1];
                    long area = (long)w * h;
                    if (area > best) { best = area; width = w; height = h; }
                }
            }
            if (best > 0) return true;
            if (canvas.width > 0 && canvas.height > 0)
            {
                width = Mathf.RoundToInt(canvas.width);
                height = Mathf.RoundToInt(canvas.height);
                return true;
            }
            return false;
        }

        /// <summary>按模块画面所在画布取正式上屏分辨率；多画面取像素面积最大的一路。</summary>
        public static bool TryGetForModule(ModuleConfig module, out int width, out int height)
        {
            width = height = 0;
            if (module == null || module.surfaces == null) return false;
            long best = 0;
            foreach (var s in module.surfaces)
            {
                if (s == null) continue;
                int w, h;
                if (!TryGetForCanvas(s.canvas, out w, out h)) continue;
                long area = (long)w * h;
                if (area > best) { best = area; width = w; height = h; }
            }
            return best > 0;
        }

        /// <summary>按当前场景已装配模块取正式上屏分辨率；无模块时退回 T2 输出档（5800×3260）。</summary>
        public static bool TryGetForModules(IEnumerable<InstallationBase> modules, out int width, out int height)
        {
            width = height = 0;
            long best = 0;
            if (modules != null)
            {
                foreach (var m in modules)
                {
                    if (m == null || m.Cfg == null) continue;
                    int w, h;
                    if (!TryGetForModule(m.Cfg, out w, out h)) continue;
                    long area = (long)w * h;
                    if (area > best) { best = area; width = w; height = h; }
                }
            }
            if (best > 0) return true;
            if (ConfigDatabase.Quality != null)
            {
                var t2 = ConfigDatabase.GetTier("T2") ?? ConfigDatabase.GetTier("T3");
                if (t2 != null && t2.output != null && t2.output.Length >= 2)
                {
                    width = t2.output[0];
                    height = t2.output[1];
                    return true;
                }
            }
            width = 5800;
            height = 3260;
            return true;
        }

        /// <summary>
        /// Player 输出窗口使用正式上屏分辨率：优先全屏窗口（显示设备/EHE 输出设为正式分辨率时即原生 1:1）；
        /// Editor 的 Game 视图由编辑器自行管理，不改写。命令行 -windowed 可临时保留开发窗口。
        /// </summary>
        public static void ApplyPlayerResolution(IEnumerable<InstallationBase> modules)
        {
            if (Application.isEditor) return;
            var args = System.Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length; i++)
                if (string.Equals(args[i], "-windowed", System.StringComparison.OrdinalIgnoreCase)) return;
            int w, h;
            if (!TryGetForModules(modules, out w, out h)) return;
            if (Screen.width == w && Screen.height == h && Screen.fullScreenMode == FullScreenMode.FullScreenWindow)
            {
                Debug.Log("[Resolution] 正式版输出 " + w + "×" + h + "（全屏窗口）");
                return;
            }
            Screen.SetResolution(w, h, FullScreenMode.FullScreenWindow);
            Debug.Log("[Resolution] 正式版输出请求 " + w + "×" + h + "（FullScreenWindow / native 上屏）");
        }
    }
}
