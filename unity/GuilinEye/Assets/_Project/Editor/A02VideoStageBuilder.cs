using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Video;

namespace GuilinEye.EditorTools
{
    /// <summary>
    /// A02 四层视频叠加舞台: 空舞台底图 + 台上舞者乐师 + 中景观众 + 前景人物(黑底抠像).
    /// 布局参数与离线合成 tools/composite_a02.py 一致(画布 640x360 -> 世界 6.4x3.6).
    /// 每层是一个 Quad, 在 Scene 视图里直接拖动/缩放即可调整位置(编辑模式下会保存).
    /// </summary>
    public static class A02VideoStageBuilder
    {
        const string RootName = "A02VideoStage";
        const string SceneDir = "Assets/_Project/Modules/A02/Scenes";
        const string MatDir = "Assets/_Project/Modules/A02/Materials";
        const string KeyShaderPath = "Assets/_Project/Modules/A02/Shaders/A02BlackKey.shader";

        class LayerDef
        {
            public string goName;
            public string clipFile;
            public string stillFile; // 非空=静态图 Sprite(L0 背景)
            public bool keyed;
            public float scale;
            public float ox; // 画布像素左(画布 640x711)
            public float oy; // 画布像素上
            public float clipW = 640f;
            public float clipH = 360f;
            public float z;
            public int sortOrder;
        }

        static readonly LayerDef[] Layers =
        {
            new LayerDef { goName = "L0_Background",      stillFile = "Gemini_Generated_Image_af2e4a1f1445b813 (2).png", keyed = true,  scale = 1.00f, ox = 0,   oy = 0,   clipW = 640f, clipH = 360f, z = -2.0f, sortOrder = 0 },
            new LayerDef { goName = "L1_StagePerformer",  keyed = true,  scale = 2.9f, ox = -492, oy = -515, z = -2.5f, sortOrder = 10 },
            new LayerDef { goName = "L2_Audience",        keyed = true,  scale = 2.75f, ox = -553, oy = -327, z = -3.0f, sortOrder = 20 },
            new LayerDef { goName = "L3_FrontPeople",     keyed = true,  scale = 2.52f, ox = -482, oy = -294, z = -3.93f, sortOrder = 30 },
        };

        [MenuItem("GuilinEye/A02/Build Video Stage (4 layers)")]
        public static void Build()
        {
            AssetDatabase.Refresh();
            if (!Directory.Exists(MatDir)) Directory.CreateDirectory(MatDir);
            if (!AssetDatabase.IsValidFolder(MatDir))
                AssetDatabase.CreateFolder("Assets/_Project/Modules/A02", "Materials");

            var root = GameObject.Find(RootName);
            if (root == null)
            {
                root = new GameObject(RootName);
                Undo.RegisterCreatedObjectUndo(root, "Create A02VideoStage");
            }
            root.transform.position = Vector3.zero;
            root.transform.rotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            var keyShader = AssetDatabase.LoadAssetAtPath<Shader>(KeyShaderPath);
            var unlitShader = Shader.Find("Unlit/Texture");

            foreach (var def in Layers)
            {
                VideoClip clip = null;
                RenderTexture rt = null;
                Material mat = null;
                if (!def.keyed)
                {
                    string clipPath = Path.Combine(SceneDir, def.clipFile).Replace('\\', '/');
                    clip = AssetDatabase.LoadAssetAtPath<VideoClip>(clipPath);
                    if (clip == null)
                    {
                        Debug.LogError("[A02Stage] clip not found: " + def.clipFile);
                        continue;
                    }
                    rt = GetOrCreateRT(def.goName, "", true);
                    mat = GetOrCreateMaterial(def, rt, null, unlitShader);
                }

                var go = root.transform.Find(def.goName);
                GameObject layerGo;
                if (go == null)
                {
                    layerGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    layerGo.name = def.goName;
                    Undo.RegisterCreatedObjectUndo(layerGo, "Create " + def.goName);
                    layerGo.transform.SetParent(root.transform, false);
                    var col = layerGo.GetComponent<Collider>();
                    if (col != null) Undo.DestroyObjectImmediate(col);
                }
                else
                {
                    layerGo = go.gameObject;
                }

                ApplyLayout(layerGo.transform, def);

                if (def.keyed)
                {
                  try
                  {
                    // 真抠图帧序列路线(A01 船夫同款): SpriteRenderer + A02FrameSequencer 单时钟换帧
                    Sprite[] frames;
                    if (!string.IsNullOrEmpty(def.stillFile))
                    {
                        var one = LoadStillSprite(def.stillFile);
                        frames = one != null ? new[] { one } : new Sprite[0];
                    }
                    else
                    {
                        frames = LoadFrameSprites(def.goName);
                    }
                    if (frames.Length == 0)
                    {
                        Debug.LogError("[A02Stage] no frame sprites for " + def.goName);
                        continue;
                    }
                    var oldMr = layerGo.GetComponent<MeshRenderer>();
                    if (oldMr != null) Object.DestroyImmediate(oldMr);
                    var oldMf = layerGo.GetComponent<MeshFilter>();
                    if (oldMf != null) Object.DestroyImmediate(oldMf); // SpriteRenderer 与 MeshFilter 不能共存(AddComponent 返回 null)
                    foreach (var vpOld in layerGo.GetComponents<VideoPlayer>())
                        Object.DestroyImmediate(vpOld);
                    var oldSync = layerGo.GetComponent<GuilinEye.Modules.A02.A02VideoSync>();
                    if (oldSync != null) Object.DestroyImmediate(oldSync);

                    var sr = layerGo.GetComponent<SpriteRenderer>();
                    if (sr == null) sr = layerGo.AddComponent<SpriteRenderer>();
                    sr.sortingOrder = def.sortOrder;
                    sr.color = Color.white;
                    sr.sprite = frames[0];
                    ApplyLayout(layerGo.transform, def); // sprite 就绪后按其宽度重算缩放(L0)

                    if (!string.IsNullOrEmpty(def.stillFile))
                    {
                        var oldSeq = layerGo.GetComponent<GuilinEye.Modules.A02.A02FrameSequencer>();
                        if (oldSeq != null) Object.DestroyImmediate(oldSeq);
                    }
                    else
                    {
                        var seq = layerGo.GetComponent<GuilinEye.Modules.A02.A02FrameSequencer>();
                        if (seq == null) seq = layerGo.AddComponent<GuilinEye.Modules.A02.A02FrameSequencer>();
                        seq.frames = frames;
                        seq.framesPerSecond = 12f;
                        seq.startOffset = 0f;
                        seq.previewInEdit = false;
                        EditorUtility.SetDirty(seq);
                    }
                    EditorUtility.SetDirty(sr);
                    Debug.Log("[A02Stage] layer ready: " + def.goName + " frames=" + frames.Length);
                  }
                  catch (System.Exception ex)
                  {
                    Debug.LogError("[A02Stage] FAILED layer " + def.goName + ": " + ex);
                    continue;
                  }
                }
                else
                {
                    var mr = layerGo.GetComponent<MeshRenderer>();
                    if (mr == null) mr = layerGo.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = mat;
                    mr.sortingOrder = def.sortOrder;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;

                    var vp = layerGo.GetComponent<VideoPlayer>();
                    if (vp == null) vp = layerGo.AddComponent<VideoPlayer>();
                    ConfigurePlayer(vp, clip, rt);
                    Debug.Log("[A02Stage] layer ready: " + def.goName + " clip=" + clip.name);
                }

                EditorUtility.SetDirty(layerGo);
            }

            FrameCamera();
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Selection.activeGameObject = root;
            Debug.Log("[A02Stage] built. Drag L0-L3 quads in Scene view to adjust; Reset menu restores reference layout.");
        }

        [MenuItem("GuilinEye/A02/Reset Video Stage Layout")]
        public static void ResetLayout()
        {
            var root = GameObject.Find(RootName);
            if (root == null)
            {
                Debug.LogWarning("[A02Stage] " + RootName + " not found; run Build first.");
                return;
            }
            foreach (var def in Layers)
            {
                var t = root.transform.Find(def.goName);
                if (t != null) ApplyLayout(t, def);
            }
            EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            Debug.Log("[A02Stage] layout reset to reference (painting) positions.");
        }

        static void ApplyLayout(Transform t, LayerDef def)
        {
            Undo.RecordObject(t, "A02 layer layout");
            // 画布 640x360 px -> 世界 6.4 x 3.6 (100px=1单位), 中心在原点
            float cx = (def.ox + def.clipW * def.scale * 0.5f) / 100f - 3.2f;
            float cy = 1.8f - (def.oy + def.clipH * def.scale * 0.5f) / 100f;
            t.localPosition = new Vector3(cx, cy, def.z);
            t.localRotation = Quaternion.identity;
            float sprW = 6.4f;
            var sr = t.GetComponent<SpriteRenderer>();
            if (sr != null && sr.sprite != null) sprW = sr.sprite.rect.width / 100f;
            float s = (def.clipW * def.scale / 100f) / sprW;
            t.localScale = new Vector3(s, s, 1f);
        }

        static void FrameCamera()
        {
            var camGo = GameObject.Find("Camera");
            if (camGo == null) return;
            var cam = camGo.GetComponent<Camera>();
            if (cam == null) return;
            Undo.RecordObject(camGo.transform, "Frame A02 camera");
            Undo.RecordObject(cam, "Frame A02 camera");
            camGo.transform.position = new Vector3(0f, 0f, -10f);
            camGo.transform.rotation = Quaternion.identity;
            cam.orthographic = true;
            cam.orthographicSize = 1.8f;
            cam.aspect = 16f / 9f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.02f, 0.02f, 0.02f, 1f);
        }

        static Sprite LoadStillSprite(string file)
        {
            string path = (SceneDir + "/" + file).Replace('\\', '/');
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp != null && (imp.textureType != TextureImporterType.Sprite || imp.textureCompression != TextureImporterCompression.Uncompressed || !imp.mipmapEnabled))
            {
                imp.textureType = TextureImporterType.Sprite;
                imp.spritePixelsPerUnit = 100f;
                imp.textureCompression = TextureImporterCompression.Uncompressed; // 防 DXT 块压缩糊化
                imp.mipmapEnabled = true;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        static Sprite[] LoadFrameSprites(string layerName)
        {
            string dir = "Assets/_Project/Modules/A02/FrameSeq/" + layerName;
            var files = new System.Collections.Generic.List<string>();
            foreach (var g in AssetDatabase.FindAssets("t:Texture2D", new[] { dir }))
            {
                var p = AssetDatabase.GUIDToAssetPath(g);
                if (p.EndsWith(".png")) files.Add(p);
            }
            files.Sort();
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var p in files)
                {
                    var imp = AssetImporter.GetAtPath(p) as TextureImporter;
                    if (imp != null && (imp.textureType != TextureImporterType.Sprite || imp.textureCompression != TextureImporterCompression.Uncompressed || !imp.mipmapEnabled || imp.spritePixelsPerUnit != 100f))
                    {
                        imp.textureType = TextureImporterType.Sprite;
                        imp.spritePixelsPerUnit = 100f;
                        imp.textureCompression = TextureImporterCompression.Uncompressed; // 防 DXT 块压缩糊化
                        imp.mipmapEnabled = true;
                        imp.SaveAndReimport();
                    }
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            var list = new System.Collections.Generic.List<Sprite>();
            foreach (var p in files)
            {
                var sp = AssetDatabase.LoadAssetAtPath<Sprite>(p);
                if (sp != null) list.Add(sp);
            }
            Debug.Log("[A02Stage] LoadFrameSprites " + layerName + " files=" + files.Count + " sprites=" + list.Count);
            return list.ToArray();
        }

        static void ConfigurePlayer(VideoPlayer vp, VideoClip clip, RenderTexture rt)
        {
            vp.source = VideoSource.VideoClip;
            vp.clip = clip;
            vp.renderMode = VideoRenderMode.RenderTexture;
            vp.targetTexture = rt;
            vp.isLooping = true;
            vp.playOnAwake = true;
            vp.waitForFirstFrame = true;
            vp.playbackSpeed = 1f;
            EditorUtility.SetDirty(vp);
        }

        static RenderTexture GetOrCreateRT(string goName, string suffix, bool srgb)
        {
            string path = MatDir + "/A02_" + goName + suffix + "_RT.renderTexture";
            var want = srgb ? UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB
                            : UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm;
            var rt = AssetDatabase.LoadAssetAtPath<RenderTexture>(path);
            if (rt != null && rt.graphicsFormat == want) return rt;
            if (rt != null)
            {
                AssetDatabase.DeleteAsset(path);
                Debug.Log("[A02Stage] recreated RT with correct format: " + path);
            }
            int rtw = 5333, rth = 3000;
            if (GuilinEye.Core.ConfigDatabase.Canvas == null) GuilinEye.Core.ConfigDatabase.Load();
            GuilinEye.Core.OfficialResolution.TryGetForCanvas("A-WALL", out rtw, out rth);
            rt = new RenderTexture(rtw, rth, 0, want);
            rt.name = "A02_" + goName + suffix + "_RT";
            rt.antiAliasing = 1;
            AssetDatabase.CreateAsset(rt, path);
            Debug.Log("[A02Stage] created RT " + path + " fmt=" + want);
            return rt;
        }

        static Material GetOrCreateMaterial(LayerDef def, RenderTexture rt, RenderTexture maskRt, Shader shader)
        {
            string path = MatDir + "/A02_" + def.goName + (def.keyed ? "_BlackKey.mat" : "_Unlit.mat");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                mat.name = Path.GetFileNameWithoutExtension(path);
                AssetDatabase.CreateAsset(mat, path);
                Debug.Log("[A02Stage] created material " + path);
            }
            if (mat.shader != shader) mat.shader = shader;
            mat.SetTexture("_MainTex", rt);
            if (def.keyed)
            {
                if (mat.HasProperty("_MaskTex")) mat.SetTexture("_MaskTex", maskRt);
                if (mat.HasProperty("_MaskBlack")) mat.SetFloat("_MaskBlack", 0.03f);
                if (mat.HasProperty("_MaskWhite")) mat.SetFloat("_MaskWhite", 0.97f);
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
