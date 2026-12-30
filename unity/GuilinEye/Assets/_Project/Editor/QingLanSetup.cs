using System.Reflection;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;
using UnityEngine.Rendering;

namespace GuilinEye.Editor
{
    /// <summary>
    /// QingLan transplant first-open setup (GuilinEye project, Unity 6000.6):
    /// 1) adds the URP package (latest compatible with this Editor),
    /// 2) assigns the transplanted Assets/Settings/PC_RPAsset as the project pipeline.
    /// Run once from the menu after opening the project; re-run after the package resolves if step 2 logs a warning.
    /// </summary>
    public static class QingLanSetup
    {
        const string RpAssetPath = "Assets/Settings/PC_RPAsset.asset";

        [MenuItem("GuilinEye/QingLan/应用 URP 管线设置")]
        public static void ApplyUrpSetup()
        {
            Client.Add("com.unity.render-pipelines.universal");
            Debug.Log("[QingLanSetup] URP package add requested; waiting for Package Manager resolve.");

            var rp = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(RpAssetPath);
            if (rp == null)
            {
                Debug.LogWarning("[QingLanSetup] " + RpAssetPath + " not loaded yet (package may still be resolving). Re-run this menu item after the Editor finishes importing.");
                return;
            }

            // Property renamed across versions (renderPipelineAsset -> defaultRenderPipeline); set via reflection.
            var prop = typeof(GraphicsSettings).GetProperty("defaultRenderPipeline") ?? typeof(GraphicsSettings).GetProperty("renderPipelineAsset");
            if (prop != null && prop.CanWrite) prop.SetValue(null, rp);
            else Debug.LogWarning("[QingLanSetup] No writable GraphicsSettings pipeline property found; assign " + RpAssetPath + " in Project Settings > Graphics.");

            // Per-quality-level pipeline assignment differs across Unity versions; use reflection so this compiles everywhere.
            var setter = typeof(QualitySettings).GetMethod("SetQualityLevelCustomRenderPipeline", BindingFlags.Public | BindingFlags.Static);
            if (setter != null)
            {
                for (int i = 0; i < QualitySettings.names.Length; i++)
                    setter.Invoke(null, new object[] { i, rp });
            }
            else
            {
                Debug.LogWarning("[QingLanSetup] QualitySettings.SetQualityLevelCustomRenderPipeline not found on this Unity version; assign the pipeline per quality level in Project Settings > Graphics if needed.");
            }

            AssetDatabase.SaveAssets();
            Debug.Log("[QingLanSetup] URP pipeline assigned: " + rp.name + " (levels=" + QualitySettings.names.Length + ")");
        }
    }
}
