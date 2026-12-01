using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace GuilinEye.Core
{
    /// <summary>
    /// 91 个画面元素 → 模块 slot，并支持正式美术资源热加载。
    /// 查找顺序：StreamingAssets/art/{asset} -> Resources/{asset}；缺素材时返回 null 并记录 missing，由模块回退占位。
    /// </summary>
    public class ArtSlotRegistry : MonoBehaviour
    {
        readonly Dictionary<string, Transform> _slots = new Dictionary<string, Transform>();
        readonly Dictionary<string, ArtSlotConfig> _configs = new Dictionary<string, ArtSlotConfig>();
        readonly Dictionary<string, Texture2D> _loadedTextures = new Dictionary<string, Texture2D>();
        readonly List<Texture2D> _ownedTextures = new List<Texture2D>();
        readonly List<string> _missing = new List<string>();

        public int Count { get { return _slots.Count; } }
        public int LoadedTextureCount { get { return _loadedTextures.Count; } }
        public IReadOnlyList<string> Missing { get { return _missing; } }

        public void Initialize(ModuleConfig module)
        {
            if (module == null || ConfigDatabase.Art == null) return;
            foreach (var a in ConfigDatabase.Art.elements)
            {
                if (a.module != module.id) continue;
                var go = new GameObject("Slot_" + a.elementId + "_" + a.slot);
                go.transform.SetParent(transform, false);
                go.transform.localPosition = Vector3.zero;
                _slots[a.elementId] = go.transform;
                _configs[a.elementId] = a;
                if (string.IsNullOrEmpty(a.asset)) _missing.Add(a.elementId);
            }
            if (_missing.Count > 0)
                Debug.LogWarning("[" + module.id + "] 缺少素材占位 " + _missing.Count + " 项：" + string.Join(",", _missing.ToArray()));
        }

        public Transform Get(string elementId)
        {
            Transform t = null;
            return elementId != null && _slots.TryGetValue(elementId, out t) ? t : null;
        }

        public void Bind(string elementId, Renderer renderer)
        {
            var t = Get(elementId);
            if (t != null && renderer != null) renderer.transform.SetParent(t, false);
        }

        /// <summary>
        /// 按 elementId 或 slot 关键字加载正式美术纹理。找到返回 Texture2D，缺失返回 null（不抛异常）。
        /// </summary>
        public Texture2D LoadTexture(string elementIdOrSlot)
        {
            if (string.IsNullOrEmpty(elementIdOrSlot)) return null;
            Texture2D cached;
            if (_loadedTextures.TryGetValue(elementIdOrSlot, out cached)) return cached;

            ArtSlotConfig cfg = null;
            if (!_configs.TryGetValue(elementIdOrSlot, out cfg))
            {
                foreach (var kv in _configs)
                {
                    if (kv.Value != null &&
                        (string.Equals(kv.Value.slot, elementIdOrSlot, StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(kv.Value.name, elementIdOrSlot, StringComparison.OrdinalIgnoreCase)))
                    {
                        cfg = kv.Value;
                        break;
                    }
                }
            }
            if (cfg == null || string.IsNullOrEmpty(cfg.asset)) return null;

            var tex = TryLoadFromDisk(cfg.asset) ?? TryLoadFromResources(cfg.asset);
            if (tex != null) _loadedTextures[elementIdOrSlot] = tex;
            return tex;
        }

        Texture2D TryLoadFromDisk(string assetPath)
        {
            var rel = assetPath.TrimStart('/', '\\');
            if (rel.Contains("..")) return null;
            var full = Path.Combine(Application.streamingAssetsPath, "art", rel);
            if (!File.Exists(full)) full = Path.Combine(Application.streamingAssetsPath, rel);
            if (!File.Exists(full)) return null;
            try
            {
                var bytes = File.ReadAllBytes(full);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(bytes))
                {
                    tex.name = Path.GetFileNameWithoutExtension(full);
                    tex.wrapMode = TextureWrapMode.Clamp;
                    _ownedTextures.Add(tex);
                    return tex;
                }
                Destroy(tex);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[ArtSlot] 加载纹理失败 " + full + "：" + e.Message);
            }
            return null;
        }

        static Texture2D TryLoadFromResources(string assetPath)
        {
            var rel = assetPath.TrimStart('/', '\\');
            var ext = Path.GetExtension(rel);
            if (!string.IsNullOrEmpty(ext)) rel = rel.Substring(0, rel.Length - ext.Length);
            return Resources.Load<Texture2D>(rel);
        }

        void OnDestroy()
        {
            for (var i = 0; i < _ownedTextures.Count; i++)
                if (_ownedTextures[i] != null) Destroy(_ownedTextures[i]);
            _ownedTextures.Clear();
            _loadedTextures.Clear();
        }
    }
}
