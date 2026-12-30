using UnityEngine;
using UnityEngine.Video;

namespace GuilinEye.Modules.A02
{
    /// <summary>保持颜色视频与 alpha mask 视频同步(同源双解码, 起播/循环后用时间差纠偏).</summary>
    public class A02VideoSync : MonoBehaviour
    {
        public VideoPlayer mainPlayer;
        public VideoPlayer maskPlayer;

        void LateUpdate()
        {
            if (mainPlayer == null || maskPlayer == null) return;
            if (!mainPlayer.isPrepared || !maskPlayer.isPrepared) return;
            double diff = mainPlayer.time - maskPlayer.time;
            if (System.Math.Abs(diff) > 0.12)
                maskPlayer.time = mainPlayer.time;
        }
    }
}
