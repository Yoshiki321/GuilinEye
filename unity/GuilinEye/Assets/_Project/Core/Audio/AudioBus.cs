using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace GuilinEye.Core
{
    public enum AudioBusType { Bgm, Sfx, Voice }

    /// <summary>
    /// 三条总线：BGM / SFX / VOICE，48kHz。模块不得直接操作全局 AudioSource。
    /// 支持 StreamingAssets/audio/{id}.wav|.ogg|.mp3 与 Resources/Audio/{id} 加载、
    /// BGM 双通道平滑交叉淡变、定时 Duck/恢复与主音量统一缩放。
    /// </summary>
    public class AudioBus : MonoBehaviour
    {
        public static AudioBus Instance { get; private set; }

        readonly AudioSource[] _sources = new AudioSource[3];
        AudioSource _bgmAlt;
        bool _bgmUsingAlt;
        readonly float[] _volumes = { 1f, 1f, 1f };
        readonly float[] _ducks = { 1f, 1f, 1f };
        readonly Coroutine[] _duckRoutines = new Coroutine[3];
        Coroutine _bgmFadeRoutine;
        float _masterVolume = 1f;

        readonly Dictionary<string, AudioClip> _clipCache = new Dictionary<string, AudioClip>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _missingLogged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public float MasterVolume { get { return _masterVolume; } }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
            for (var i = 0; i < 3; i++)
            {
                var go = new GameObject("Bus_" + (AudioBusType)i);
                go.transform.SetParent(transform, false);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.loop = (i == 0);
                _sources[i] = src;
            }
            var altGo = new GameObject("Bus_Bgm_Alt");
            altGo.transform.SetParent(transform, false);
            _bgmAlt = altGo.AddComponent<AudioSource>();
            _bgmAlt.playOnAwake = false;
            _bgmAlt.loop = true;
            ApplyAllVolumes();
        }

        float EffectiveBusVolume(AudioBusType bus)
        {
            var idx = (int)bus;
            return Mathf.Clamp01(_masterVolume) * Mathf.Clamp01(_volumes[idx]) * Mathf.Clamp01(_ducks[idx]);
        }

        void ApplyAllVolumes()
        {
            var bgmVol = EffectiveBusVolume(AudioBusType.Bgm);
            if (_bgmFadeRoutine == null)
            {
                var activeBgm = _bgmUsingAlt ? _bgmAlt : _sources[0];
                var idleBgm = _bgmUsingAlt ? _sources[0] : _bgmAlt;
                if (activeBgm != null) activeBgm.volume = bgmVol;
                if (idleBgm != null && !idleBgm.isPlaying) idleBgm.volume = 0f;
            }
            if (_sources[1] != null) _sources[1].volume = EffectiveBusVolume(AudioBusType.Sfx);
            if (_sources[2] != null) _sources[2].volume = EffectiveBusVolume(AudioBusType.Voice);
        }

        public void Play(string audioId, AudioBusType bus, float gain = 1f, float fadeSeconds = 0f)
        {
            if (string.IsNullOrEmpty(audioId)) return;
            AudioClip cached;
            if (_clipCache.TryGetValue(audioId, out cached) && cached != null)
            {
                PlayLoadedClip(cached, bus, gain, fadeSeconds);
                return;
            }

            var resClip = Resources.Load<AudioClip>("Audio/" + audioId);
            if (resClip != null)
            {
                _clipCache[audioId] = resClip;
                PlayLoadedClip(resClip, bus, gain, fadeSeconds);
                return;
            }

            string path;
            AudioType audioType;
            if (TryFindStreamingAudio(audioId, out path, out audioType))
            {
                StartCoroutine(LoadAndPlayRoutine(audioId, path, audioType, bus, gain, fadeSeconds));
                return;
            }

            if (_missingLogged.Add(audioId))
                Debug.LogWarning("[Audio] 缺少音频 " + audioId + "（总线 " + bus + "）");
        }

        static bool TryFindStreamingAudio(string audioId, out string fullPath, out AudioType audioType)
        {
            var baseDir = Path.Combine(Application.streamingAssetsPath, "audio");
            var candidates = new[]
            {
                new KeyValuePair<string, AudioType>(".wav", AudioType.WAV),
                new KeyValuePair<string, AudioType>(".ogg", AudioType.OGGVORBIS),
                new KeyValuePair<string, AudioType>(".mp3", AudioType.MPEG)
            };
            if (Path.HasExtension(audioId))
            {
                var direct = Path.Combine(baseDir, audioId);
                if (File.Exists(direct))
                {
                    var ext = Path.GetExtension(audioId).ToLowerInvariant();
                    fullPath = direct;
                    audioType = ext == ".ogg" ? AudioType.OGGVORBIS : (ext == ".mp3" ? AudioType.MPEG : AudioType.WAV);
                    return true;
                }
            }
            for (var i = 0; i < candidates.Length; i++)
            {
                var p = Path.Combine(baseDir, audioId + candidates[i].Key);
                if (File.Exists(p))
                {
                    fullPath = p;
                    audioType = candidates[i].Value;
                    return true;
                }
            }
            fullPath = null;
            audioType = AudioType.UNKNOWN;
            return false;
        }

        IEnumerator LoadAndPlayRoutine(string audioId, string fullPath, AudioType audioType, AudioBusType bus, float gain, float fadeSeconds)
        {
            var uri = new Uri(fullPath).AbsoluteUri;
            using (var req = UnityWebRequestMultimedia.GetAudioClip(uri, audioType))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    if (_missingLogged.Add(audioId))
                        Debug.LogWarning("[Audio] 加载失败 " + audioId + ": " + req.error);
                    yield break;
                }
                var clip = DownloadHandlerAudioClip.GetContent(req);
                if (clip == null) yield break;
                clip.name = audioId;
                _clipCache[audioId] = clip;
                PlayLoadedClip(clip, bus, gain, fadeSeconds);
            }
        }

        void PlayLoadedClip(AudioClip clip, AudioBusType bus, float gain, float fadeSeconds)
        {
            if (clip == null) return;
            var clampedGain = Mathf.Clamp01(gain);
            if (bus == AudioBusType.Bgm)
            {
                var current = _bgmUsingAlt ? _bgmAlt : _sources[0];
                if (current != null && current.isPlaying && current.clip == clip)
                {
                    current.volume = EffectiveBusVolume(AudioBusType.Bgm) * clampedGain;
                    return;
                }
                var next = _bgmUsingAlt ? _sources[0] : _bgmAlt;
                _bgmUsingAlt = !_bgmUsingAlt;
                if (_bgmFadeRoutine != null) StopCoroutine(_bgmFadeRoutine);
                _bgmFadeRoutine = StartCoroutine(CrossfadeBgmRoutine(current, next, clip, clampedGain, Mathf.Max(0f, fadeSeconds)));
                return;
            }

            var src = _sources[(int)bus];
            if (src == null) return;
            src.volume = EffectiveBusVolume(bus);
            src.PlayOneShot(clip, clampedGain);
        }

        IEnumerator CrossfadeBgmRoutine(AudioSource from, AudioSource to, AudioClip nextClip, float gain, float duration)
        {
            to.clip = nextClip;
            to.loop = true;
            to.volume = duration > 0.01f ? 0f : EffectiveBusVolume(AudioBusType.Bgm) * gain;
            to.Play();

            if (duration > 0.01f)
            {
                var startFrom = from != null && from.isPlaying ? from.volume : 0f;
                var elapsed = 0f;
                while (elapsed < duration)
                {
                    elapsed += Time.unscaledDeltaTime;
                    var t = Mathf.Clamp01(elapsed / duration);
                    var targetTo = EffectiveBusVolume(AudioBusType.Bgm) * gain;
                    to.volume = Mathf.Lerp(0f, targetTo, t);
                    if (from != null && from.isPlaying)
                        from.volume = Mathf.Lerp(startFrom, 0f, t);
                    yield return null;
                }
            }

            if (from != null)
            {
                // 先把音量钉到 0 并让混音器吃进这一帧，再 Stop：直接 Stop 会把仍在发声的源硬切，产生爆音。
                from.volume = 0f;
                yield return null;
                from.Stop();
            }
            to.volume = EffectiveBusVolume(AudioBusType.Bgm) * gain;
            _bgmFadeRoutine = null;
        }

        public void PlaySfxWithFallback(string audioId, AudioClip fallback, float gain = 1f)
        {
            if (!string.IsNullOrEmpty(audioId))
            {
                AudioClip cached;
                if (_clipCache.TryGetValue(audioId, out cached) && cached != null)
                {
                    PlayOneShot(cached, AudioBusType.Sfx, gain);
                    return;
                }
                var resClip = Resources.Load<AudioClip>("Audio/" + audioId);
                if (resClip != null)
                {
                    _clipCache[audioId] = resClip;
                    PlayOneShot(resClip, AudioBusType.Sfx, gain);
                    return;
                }
                string path;
                AudioType audioType;
                if (TryFindStreamingAudio(audioId, out path, out audioType))
                {
                    StartCoroutine(LoadAndPlayRoutine(audioId, path, audioType, AudioBusType.Sfx, gain, 0f));
                    return;
                }
            }
            if (fallback != null) PlayOneShot(fallback, AudioBusType.Sfx, gain);
        }

        public void PlayOneShot(AudioClip clip, AudioBusType bus, float gain = 1f)
        {
            if (clip == null) return;
            var src = _sources[(int)bus];
            if (src == null) return;
            src.volume = EffectiveBusVolume(bus);
            src.PlayOneShot(clip, Mathf.Clamp01(gain));
        }

        public void StopBus(AudioBusType bus, float fadeSeconds = 0f)
        {
            if (bus == AudioBusType.Bgm)
            {
                if (_bgmFadeRoutine != null) { StopCoroutine(_bgmFadeRoutine); _bgmFadeRoutine = null; }
                if (fadeSeconds > 0.01f)
                {
                    StartCoroutine(FadeOutRoutine(_sources[0], fadeSeconds));
                    StartCoroutine(FadeOutRoutine(_bgmAlt, fadeSeconds));
                }
                else
                {
                    if (_sources[0] != null) _sources[0].Stop();
                    if (_bgmAlt != null) _bgmAlt.Stop();
                }
                return;
            }
            var src = _sources[(int)bus];
            if (src != null) src.Stop();
        }

        static IEnumerator FadeOutRoutine(AudioSource src, float duration)
        {
            if (src == null || !src.isPlaying) yield break;
            var start = src.volume;
            var elapsed = 0f;
            while (elapsed < duration && src != null && src.isPlaying)
            {
                elapsed += Time.unscaledDeltaTime;
                src.volume = Mathf.Lerp(start, 0f, Mathf.Clamp01(elapsed / duration));
                yield return null;
            }
            if (src != null)
            {
                src.Stop();
                src.volume = 0f;
            }
        }

        public void SetMasterVolume(float volume)
        {
            _masterVolume = Mathf.Clamp01(volume);
            ApplyAllVolumes();
        }

        public void SetBusVolume(AudioBusType bus, float volume)
        {
            _volumes[(int)bus] = Mathf.Clamp01(volume);
            ApplyAllVolumes();
        }

        public void Duck(AudioBusType bus, float target, float seconds)
        {
            var idx = (int)bus;
            var clamped = Mathf.Clamp01(target);
            if (_duckRoutines[idx] != null) StopCoroutine(_duckRoutines[idx]);
            if (seconds <= 0.01f)
            {
                _ducks[idx] = clamped;
                ApplyAllVolumes();
                return;
            }
            _duckRoutines[idx] = StartCoroutine(DuckRoutine(idx, clamped, seconds));
        }

        public void RestoreDuck(AudioBusType bus, float seconds = 0.5f)
        {
            Duck(bus, 1f, seconds);
        }

        IEnumerator DuckRoutine(int idx, float target, float duration)
        {
            var start = _ducks[idx];
            var elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                _ducks[idx] = Mathf.Lerp(start, target, Mathf.Clamp01(elapsed / duration));
                ApplyAllVolumes();
                yield return null;
            }
            _ducks[idx] = target;
            _duckRoutines[idx] = null;
            ApplyAllVolumes();
        }
    }
}
