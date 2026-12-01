#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
桂林之眼全馆 48kHz 音频资产生成器：
- 生成 24 个 48kHz 16-bit 立体声互动音效（sfx_*.wav）
- 生成 8 个 48kHz 立体声无缝循环分区/分幕氛围 BGM（bgm_*.ogg）
- 输出至 unity/GuilinEye/Assets/StreamingAssets/audio/
"""
import math
import pathlib
import subprocess
import tempfile
import wave
import numpy as np

SR = 48000
ROOT = pathlib.Path(__file__).resolve().parents[1]
OUT_DIR = ROOT / "unity" / "GuilinEye" / "Assets" / "StreamingAssets" / "audio"

# D major / Guilin pentatonic frequencies (D, E, F#, A, B)
PENTA = {
    "D3": 146.83, "E3": 164.81, "F#3": 185.00, "A3": 220.00, "B3": 246.94,
    "D4": 293.66, "E4": 329.63, "F#4": 369.99, "A4": 440.00, "B4": 493.88,
    "D5": 587.33, "E5": 659.25, "F#5": 739.99, "A5": 880.00, "B5": 987.77,
    "D6": 1174.66, "E6": 1318.51, "A6": 1760.00,
}


def normalize(stereo, peak=0.82):
    m = float(np.max(np.abs(stereo)))
    if m > 1e-6:
        stereo = stereo * (peak / m)
    return np.clip(stereo, -1.0, 1.0)


def to_stereo(mono, pan=0.0):
    # pan in [-1, 1]
    l = math.cos((pan + 1.0) * math.pi / 4.0)
    r = math.sin((pan + 1.0) * math.pi / 4.0)
    return np.stack([mono * l, mono * r], axis=1)


def one_pole_lp(x, cutoff_hz):
    rc = 1.0 / (2.0 * math.pi * max(20.0, cutoff_hz))
    dt = 1.0 / SR
    alpha = dt / (rc + dt)
    y = np.empty_like(x)
    acc = 0.0
    for i in range(len(x)):
        acc += alpha * (x[i] - acc)
        y[i] = acc
    return y


def simple_reverb(stereo, wet=0.22):
    out = stereo.copy()
    delays = [(int(0.031 * SR), 0.42), (int(0.053 * SR), 0.30), (int(0.089 * SR), 0.20)]
    for d, g in delays:
        if d < len(stereo):
            out[d:, 0] += stereo[:-d, 1] * g * wet
            out[d:, 1] += stereo[:-d, 0] * g * wet
    return out


def pluck_string(freq, dur, brightness=0.55, seed=1):
    """Karplus-Strong plucked guqin/guzheng string synthesis."""
    rng = np.random.default_rng(seed)
    n = int(dur * SR)
    period = max(2, int(round(SR / freq)))
    buf = rng.uniform(-1.0, 1.0, period)
    # Soften initial excitation
    buf = np.convolve(buf, np.array([0.25, 0.5, 0.25]), mode="same")
    out = np.zeros(n, dtype=np.float64)
    damp = 0.992 + 0.006 * brightness
    idx = 0
    for i in range(n):
        out[i] = buf[idx]
        nxt = (idx + 1) % period
        buf[idx] = damp * 0.5 * (buf[idx] + buf[nxt])
        idx = nxt
    t = np.arange(n) / SR
    fade = np.minimum(1.0, t / 0.006) * np.minimum(1.0, (dur - t) / 0.08)
    return out * np.clip(fade, 0.0, 1.0)


def chime_tone(freq, dur, harmonics=(1.0, 2.01, 2.98, 4.12), decay=2.4):
    t = np.arange(int(dur * SR)) / SR
    sig = np.zeros_like(t)
    for k, h in enumerate(harmonics):
        amp = 1.0 / (1.0 + k * 1.45)
        sig += amp * np.sin(2.0 * np.pi * freq * h * t) * np.exp(-t * decay * (1.0 + 0.55 * k))
    attack = np.minimum(1.0, t / 0.008)
    release = np.minimum(1.0, (dur - t) / 0.05)
    return sig * attack * np.clip(release, 0.0, 1.0)


def water_drop(dur=0.7, f0=620.0, f1=1480.0):
    t = np.arange(int(dur * SR)) / SR
    # Cavity bubble pitch-up chirp
    freq = f0 + (f1 - f0) * (1.0 - np.exp(-t * 28.0))
    phase = 2.0 * np.pi * np.cumsum(freq) / SR
    env = np.exp(-t * 14.0) * np.minimum(1.0, t / 0.003)
    tail = 0.12 * np.sin(2.0 * np.pi * f1 * 0.5 * t) * np.exp(-t * 4.5)
    return np.sin(phase) * env + tail


def noise_burst(dur, cutoff=1200.0, attack=0.05, decay=3.5, seed=7):
    rng = np.random.default_rng(seed)
    n = int(dur * SR)
    t = np.arange(n) / SR
    white = rng.uniform(-1.0, 1.0, n)
    filt = one_pole_lp(white, cutoff)
    env = np.minimum(1.0, t / max(0.003, attack)) * np.exp(-t * decay)
    release = np.minimum(1.0, (dur - t) / 0.04)
    return filt * env * np.clip(release, 0.0, 1.0)


def write_wav(path, stereo):
    stereo = normalize(stereo, 0.80)
    pcm = (stereo * 32767.0).astype(np.int16)
    with wave.open(str(path), "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(SR)
        wf.writeframes(pcm.tobytes())


def write_ogg(path, stereo):
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tmp:
        tmp_path = pathlib.Path(tmp.name)
    try:
        write_wav(tmp_path, stereo)
        subprocess.run(
            ["ffmpeg", "-y", "-loglevel", "error", "-i", str(tmp_path),
             "-c:a", "libvorbis", "-q:a", "5", "-ar", str(SR), str(path)],
            check=True,
        )
    finally:
        tmp_path.unlink(missing_ok=True)


def make_loop_bgm(dur, drone_freqs, melody_notes, wind_cutoff=520.0, wind_gain=0.14, seed=42):
    """Generates a strictly seamless 48kHz stereo loop via crossfade wrap."""
    xfade = 2.0
    total = dur + xfade
    n = int(total * SR)
    t = np.arange(n) / SR
    rng = np.random.default_rng(seed)

    # Warm harmonic drone bed
    left = np.zeros(n, dtype=np.float64)
    right = np.zeros(n, dtype=np.float64)
    for idx, f in enumerate(drone_freqs):
        lfo = 0.75 + 0.25 * np.sin(2.0 * np.pi * (0.12 + idx * 0.05) * t + idx)
        s1 = np.sin(2.0 * np.pi * f * t) * lfo
        s2 = np.sin(2.0 * np.pi * (f * 1.0018) * t + 0.7) * lfo
        w = 0.22 / (1.0 + 0.4 * idx)
        left += s1 * w
        right += s2 * w

    # Filtered river/wind ambience
    w_l = one_pole_lp(rng.uniform(-1.0, 1.0, n), wind_cutoff) * wind_gain
    w_r = one_pole_lp(rng.uniform(-1.0, 1.0, n), wind_cutoff * 0.92) * wind_gain
    swell = 0.72 + 0.28 * np.sin(2.0 * np.pi * (1.0 / dur) * t)
    left += w_l * swell
    right += w_r * swell

    # Sparse pentatonic plucks / chimes placed safely inside loop
    for step_i, (start_s, note_name, kind, pan) in enumerate(melody_notes):
        pos = int(start_s * SR)
        freq = PENTA[note_name]
        if kind == "pluck":
            seg = pluck_string(freq, 2.8, brightness=0.5, seed=seed + step_i) * 0.45
        else:
            seg = chime_tone(freq, 3.0, decay=1.4) * 0.26
        end = min(n, pos + len(seg))
        seg_st = to_stereo(seg[: end - pos], pan=pan)
        left[pos:end] += seg_st[:, 0]
        right[pos:end] += seg_st[:, 1]

    st = simple_reverb(np.stack([left, right], axis=1), wet=0.28)
    # Seamless wraparound crossfade
    m = int(dur * SR)
    xf = int(xfade * SR)
    loop = st[:m].copy()
    tail = st[m : m + xf]
    ramp = np.linspace(0.0, 1.0, xf)[:, None]
    loop[:xf] = loop[:xf] * ramp + tail * (1.0 - ramp)
    return normalize(loop, 0.65)


def build_all():
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    sfx_defs = {}

    # A01 / A03 greet: guqin harmonic arpeggio + gentle breeze
    a01 = np.zeros((int(2.6 * SR), 2))
    for i, (t0, n, p) in enumerate([(0.0, "D4", -0.25), (0.18, "A4", 0.0), (0.38, "D5", 0.25), (0.62, "F#5", 0.1)]):
        s = pluck_string(PENTA[n], 1.9, brightness=0.6, seed=10 + i)
        idx = int(t0 * SR)
        a01[idx : idx + len(s)] += to_stereo(s, p)
    a01 += to_stereo(noise_burst(2.6, cutoff=680.0, attack=0.3, decay=1.4, seed=11) * 0.16, 0.0)
    sfx_defs["sfx_a01_greet"] = simple_reverb(a01, 0.30)

    # A04 ink fade: silky wind brush + low harmonic
    a04 = to_stereo(noise_burst(1.8, cutoff=900.0, attack=0.12, decay=2.0, seed=14) * 0.55, 0.0)
    a04 += to_stereo(chime_tone(PENTA["A3"], 1.8, decay=2.2) * 0.35, 0.1)
    sfx_defs["sfx_a04_ink_fade"] = simple_reverb(a04, 0.25)

    # B01 water drip
    sfx_defs["sfx_b01_water_drip"] = simple_reverb(to_stereo(water_drop(0.75, 580.0, 1420.0), 0.0), 0.35)

    # B01 dissolve
    b01d = to_stereo(noise_burst(2.0, cutoff=1800.0, attack=0.06, decay=1.8, seed=21) * 0.5, -0.15)
    b01d += to_stereo(noise_burst(2.0, cutoff=950.0, attack=0.1, decay=1.5, seed=22) * 0.5, 0.15)
    sfx_defs["sfx_b01_dissolve"] = simple_reverb(b01d, 0.25)

    # B01 moon glide
    sfx_defs["sfx_b01_moon_glide"] = simple_reverb(
        to_stereo(chime_tone(PENTA["E5"], 1.6, harmonics=(1.0, 2.0, 3.0), decay=2.0), 0.0), 0.32
    )

    # B01 easter egg (3-person harmonic chord)
    b01e = np.zeros((int(3.2 * SR), 2))
    for i, (t0, n, p) in enumerate([(0.0, "D4", -0.4), (0.12, "A4", 0.0), (0.24, "F#5", 0.4), (0.45, "D6", 0.0)]):
        s = chime_tone(PENTA[n], 2.7, decay=1.2)
        idx = int(t0 * SR)
        b01e[idx : idx + len(s)] += to_stereo(s, p)
    sfx_defs["sfx_b01_easter_egg"] = simple_reverb(b01e, 0.35)

    # B02 hover card (bamboo woodblock)
    t_wb = np.arange(int(0.32 * SR)) / SR
    wb = np.sin(2 * np.pi * 760 * t_wb) * np.exp(-t_wb * 26) + 0.5 * np.sin(2 * np.pi * 1140 * t_wb) * np.exp(-t_wb * 34)
    sfx_defs["sfx_b02_hover_card"] = simple_reverb(to_stereo(wb, 0.0), 0.15)

    # B02 steam chime
    b02s = to_stereo(noise_burst(1.2, cutoff=2400.0, attack=0.1, decay=2.8, seed=25) * 0.35, -0.1)
    b02s += to_stereo(chime_tone(PENTA["A5"], 1.2, decay=3.0) * 0.55, 0.15)
    sfx_defs["sfx_b02_steam_chime"] = simple_reverb(b02s, 0.22)

    # B03 stone chisel
    t_st = np.arange(int(0.45 * SR)) / SR
    chisel = noise_burst(0.45, cutoff=3200.0, attack=0.003, decay=18.0, seed=31) * 0.9
    chisel += np.sin(2 * np.pi * 430 * t_st) * np.exp(-t_st * 22) * 0.45
    sfx_defs["sfx_b03_stone_chisel"] = simple_reverb(to_stereo(chisel, 0.0), 0.20)

    # B03 duel gong
    gong = chime_tone(PENTA["D3"], 2.8, harmonics=(1.0, 1.58, 2.24, 3.11), decay=1.1)
    sfx_defs["sfx_b03_duel_gong"] = simple_reverb(to_stereo(gong, 0.0), 0.32)

    # B04 poetry drop
    sfx_defs["sfx_b04_poetry_drop"] = simple_reverb(
        to_stereo(pluck_string(PENTA["A4"], 1.5, brightness=0.7, seed=34), 0.0), 0.28
    )

    # C01 score pop
    c01p = np.zeros((int(0.55 * SR), 2))
    s1 = chime_tone(PENTA["A5"], 0.45, decay=6.0)
    s2 = chime_tone(PENTA["D6"], 0.42, decay=5.5)
    c01p[: len(s1)] += to_stereo(s1, -0.1)
    c01p[int(0.08 * SR) : int(0.08 * SR) + len(s2)] += to_stereo(s2, 0.15)
    sfx_defs["sfx_c01_score_pop"] = c01p

    # C01 combo fanfare
    c01f = np.zeros((int(1.6 * SR), 2))
    for i, n in enumerate(["D5", "E5", "F#5", "A5", "D6"]):
        s = pluck_string(PENTA[n], 0.9, brightness=0.85, seed=40 + i)
        idx = int(i * 0.09 * SR)
        c01f[idx : idx + len(s)] += to_stereo(s, -0.3 + 0.15 * i)
    sfx_defs["sfx_c01_combo_fanfare"] = simple_reverb(c01f, 0.24)

    # C02 cloud whoosh
    sfx_defs["sfx_c02_cloud_whoosh"] = simple_reverb(
        to_stereo(noise_burst(1.4, cutoff=750.0, attack=0.22, decay=2.0, seed=45), 0.0), 0.22
    )

    # C02 river splash
    c02r = to_stereo(noise_burst(1.2, cutoff=1500.0, attack=0.04, decay=3.0, seed=46) * 0.7, 0.0)
    c02r[: int(0.7 * SR)] += to_stereo(water_drop(0.7, 450.0, 1100.0) * 0.45, 0.2)
    sfx_defs["sfx_c02_river_splash"] = simple_reverb(c02r, 0.25)

    # C02 rain chime
    c02n = to_stereo(noise_burst(1.5, cutoff=2800.0, attack=0.1, decay=1.8, seed=47) * 0.42, 0.0)
    for i, (t0, n) in enumerate([(0.05, "E5"), (0.22, "B5"), (0.42, "E6")]):
        s = chime_tone(PENTA[n], 0.9, decay=3.5) * 0.45
        idx = int(t0 * SR)
        c02n[idx : idx + len(s)] += to_stereo(s, -0.25 + 0.25 * i)
    sfx_defs["sfx_c02_rain_chime"] = simple_reverb(c02n, 0.28)

    # C03 lantern launch
    c03 = to_stereo(chime_tone(PENTA["F#4"], 2.0, decay=1.8) * 0.65, 0.0)
    c03[: int(0.7 * SR)] += to_stereo(water_drop(0.7, 480.0, 980.0) * 0.35, -0.15)
    sfx_defs["sfx_c03_lantern_launch"] = simple_reverb(c03, 0.32)

    # C04 brush scroll
    c04 = to_stereo(noise_burst(1.1, cutoff=1100.0, attack=0.08, decay=2.6, seed=51) * 0.6, 0.0)
    c04 += to_stereo(pluck_string(PENTA["E4"], 1.1, brightness=0.5, seed=52) * 0.45, 0.1)
    sfx_defs["sfx_c04_brush_scroll"] = simple_reverb(c04, 0.24)

    # C05 seal stamp (low thump + crisp chime)
    t_se = np.arange(int(0.85 * SR)) / SR
    thump = np.sin(2 * np.pi * (120.0 * np.exp(-t_se * 12.0) + 55.0) * t_se) * np.exp(-t_se * 14.0)
    ring = chime_tone(PENTA["D5"], 0.85, decay=4.0) * 0.35
    sfx_defs["sfx_c05_seal_stamp"] = simple_reverb(to_stereo(thump + ring, 0.0), 0.18)

    # D01 water ripple
    d01 = to_stereo(water_drop(0.9, 520.0, 1280.0) * 0.75, -0.1)
    d01 += to_stereo(chime_tone(PENTA["D5"], 0.9, decay=3.6) * 0.32, 0.15)
    sfx_defs["sfx_d01_water_ripple"] = simple_reverb(d01, 0.32)

    # D02 flower burst
    d02 = np.zeros((int(1.6 * SR), 2))
    for i, (t0, n, p) in enumerate([(0.0, "F#5", -0.35), (0.07, "A5", 0.0), (0.14, "B5", 0.35), (0.24, "E6", 0.1)]):
        s = chime_tone(PENTA[n], 1.2, decay=3.0) * 0.5
        idx = int(t0 * SR)
        d02[idx : idx + len(s)] += to_stereo(s, p)
    d02 += to_stereo(noise_burst(1.6, cutoff=1900.0, attack=0.06, decay=2.4, seed=62) * 0.25, 0.0)
    sfx_defs["sfx_d02_flower_burst"] = simple_reverb(d02, 0.30)

    # D03 moon shimmer
    d03 = to_stereo(chime_tone(PENTA["A4"], 2.2, harmonics=(1.0, 2.0, 3.0), decay=1.5) * 0.6, -0.15)
    d03 += to_stereo(chime_tone(PENTA["E5"], 2.2, harmonics=(1.0, 2.0), decay=1.8) * 0.4, 0.2)
    sfx_defs["sfx_d03_moon_shimmer"] = simple_reverb(d03, 0.38)

    # D04 mountain line
    d04 = to_stereo(pluck_string(PENTA["D3"], 1.8, brightness=0.45, seed=64) * 0.7, -0.1)
    d04 += to_stereo(chime_tone(PENTA["A4"], 1.8, decay=2.0) * 0.45, 0.15)
    sfx_defs["sfx_d04_mountain_line"] = simple_reverb(d04, 0.34)

    # D05 butterfly chime
    d05 = np.zeros((int(1.8 * SR), 2))
    for i, (t0, n, p) in enumerate([(0.0, "B5", -0.4), (0.11, "D6", 0.25), (0.22, "E6", -0.2), (0.36, "A6", 0.35)]):
        s = chime_tone(PENTA[n], 1.3, decay=3.2) * 0.42
        idx = int(t0 * SR)
        d05[idx : idx + len(s)] += to_stereo(s, p)
    sfx_defs["sfx_d05_butterfly_chime"] = simple_reverb(d05, 0.32)

    for name, stereo in sorted(sfx_defs.items()):
        write_wav(OUT_DIR / f"{name}.wav", stereo)

    # 8 seamless 16-second ambient BGM loops (OGG Vorbis 48kHz stereo)
    bgm_specs = {
        "bgm_area_a": ([PENTA["D3"], PENTA["A3"]], [(1.0, "D4", "pluck", -0.2), (4.8, "A4", "chime", 0.2), (9.2, "F#4", "pluck", -0.1), (12.8, "E4", "chime", 0.25)], 480.0, 0.14, 101),
        "bgm_area_b": ([PENTA["D3"], PENTA["E3"], PENTA["A3"]], [(1.5, "E4", "chime", 0.2), (5.5, "A4", "pluck", -0.25), (10.5, "D5", "chime", 0.15)], 620.0, 0.16, 102),
        "bgm_area_c": ([PENTA["D3"], PENTA["A3"], PENTA["D4"]], [(0.8, "F#4", "pluck", -0.2), (3.2, "A4", "pluck", 0.2), (6.0, "B4", "pluck", -0.15), (9.0, "D5", "chime", 0.2), (12.2, "A4", "pluck", 0.0)], 560.0, 0.10, 103),
        "bgm_d01_seasons": ([PENTA["D3"], PENTA["A3"]], [(1.2, "F#4", "pluck", -0.3), (5.2, "A4", "chime", 0.3), (9.6, "D5", "pluck", -0.15), (13.0, "E5", "chime", 0.2)], 650.0, 0.18, 104),
        "bgm_d02_flowers": ([PENTA["E3"], PENTA["B3"]], [(0.9, "B4", "chime", -0.3), (3.8, "D5", "chime", 0.3), (7.4, "F#5", "chime", -0.2), (11.2, "E5", "pluck", 0.25)], 720.0, 0.12, 105),
        "bgm_d03_moon": ([PENTA["D3"]], [(2.4, "A4", "chime", -0.2), (8.6, "E5", "chime", 0.2)], 360.0, 0.14, 106),
        "bgm_d04_mountain": ([PENTA["D3"], PENTA["A3"], PENTA["E3"]], [(1.8, "D4", "pluck", -0.2), (6.4, "A4", "pluck", 0.2), (11.4, "F#4", "chime", 0.0)], 440.0, 0.15, 107),
        "bgm_d05_butterflies": ([PENTA["A3"], PENTA["E4"]], [(0.8, "A5", "chime", -0.35), (3.6, "B5", "chime", 0.35), (6.8, "D6", "chime", -0.25), (10.2, "E6", "chime", 0.25), (13.2, "A5", "chime", 0.0)], 680.0, 0.10, 108),
    }

    for name, (drones, notes, wc, wg, seed) in sorted(bgm_specs.items()):
        loop = make_loop_bgm(16.0, drones, notes, wind_cutoff=wc, wind_gain=wg, seed=seed)
        write_ogg(OUT_DIR / f"{name}.ogg", loop)

    total_bytes = sum(p.stat().st_size for p in OUT_DIR.glob("*"))
    print(f"GENERATED {len(sfx_defs)} SFX (.wav) + {len(bgm_specs)} BGM (.ogg) = {len(sfx_defs)+len(bgm_specs)} files in {OUT_DIR.relative_to(ROOT)} ({total_bytes/1024/1024:.2f} MB)")


if __name__ == "__main__":
    build_all()
