"""Align, chroma-key, composite, and QA all Scene 2 layered sprites.

Windows-Unicode-safe: uses PIL.Image for all disk reads/writes (never cv2.imread/imwrite).
Outputs RGBA/RGB PNGs into:
  D:\\造物空间\\GuilinEye\\unity\\GuilinEye\\Assets\\QingLan\\Textures\\Scene2\\
"""

import argparse
import os
import cv2
import numpy as np
from PIL import Image, ImageDraw

MASTER_DEFAULT = r"C:\Users\DJ smart center\.gemini\antigravity\brain\566ff4d3-5267-4a41-80bc-0985358bafe6\.user_uploaded\media_1798268845747_43efff9f.jpg"
RAFT_REF_DEFAULT = r"D:\造物空间\GuilinEye\unity\GuilinEye\Assets\QingLan\Textures\Raft_poling_24fps_keyed\frame_000.png"
WALK_DIR_DEFAULT = r"D:\造物空间\GuilinEye\unity\GuilinEye\Assets\QingLan\Textures\Scene2_Boatman_Walk_flow_keyed"
OUT_DIR_DEFAULT = r"D:\造物空间\GuilinEye\unity\GuilinEye\Assets\QingLan\Textures\Scene2"
QA_SHEET_DEFAULT = r"C:\Users\DJ smart center\.gemini\antigravity\brain\566ff4d3-5267-4a41-80bc-0985358bafe6\scratch\scene2_layers_qa.png"


def load_rgb(path: str) -> np.ndarray:
    return np.array(Image.open(path).convert("RGB"))


def load_rgba(path: str) -> np.ndarray:
    return np.array(Image.open(path).convert("RGBA"))


def apply_chroma_key(rgb: np.ndarray, lo: float = 18.0, hi: float = 88.0, k_despill: float = 0.40, min_area: int = 120) -> np.ndarray:
    """Smooth green-excess alpha matte (1 = foreground, 0 = green background) + despill."""
    r = rgb[:, :, 0].astype(np.float32)
    g = rgb[:, :, 1].astype(np.float32)
    b = rgb[:, :, 2].astype(np.float32)
    max_rb = np.maximum(r, b)
    g_exc = g - max_rb

    alpha_f = np.clip(1.0 - (g_exc - lo) / max(1.0, hi - lo), 0.0, 1.0)
    alpha_u8 = np.clip(np.round(alpha_f * 255.0), 0, 255).astype(np.uint8)

    if min_area > 0:
        fg_bin = (alpha_u8 > 10).astype(np.uint8)
        num, labels, stats, _ = cv2.connectedComponentsWithStats(fg_bin, connectivity=8)
        keep = np.zeros_like(fg_bin)
        for i in range(1, num):
            if stats[i, cv2.CC_STAT_AREA] >= min_area:
                keep[labels == i] = 1
        alpha_u8 = alpha_u8 * keep

    g_clean = np.where(g_exc > 0, np.clip(g - k_despill * g_exc, 0, 255), g)
    semi = (alpha_u8 > 0) & (alpha_u8 < 230)
    g_clean = np.where(semi, np.minimum(g_clean, max_rb + 12.0), g_clean)

    return np.dstack([
        np.clip(r, 0, 255).astype(np.uint8),
        np.clip(g_clean, 0, 255).astype(np.uint8),
        np.clip(b, 0, 255).astype(np.uint8),
        alpha_u8,
    ])


def green_mask(rgb: np.ndarray, lo: float = 18.0, hi: float = 88.0) -> np.ndarray:
    """Return float mask in [0,1] where 1 = green screen."""
    r = rgb[:, :, 0].astype(np.float32)
    g = rgb[:, :, 1].astype(np.float32)
    b = rgb[:, :, 2].astype(np.float32)
    g_exc = g - np.maximum(r, b)
    return np.clip((g_exc - lo) / max(1.0, hi - lo), 0.0, 1.0)


def align_to_master(src_rgb: np.ndarray, master_rgb: np.ndarray, anchor_mask: np.ndarray, label: str) -> np.ndarray:
    """Align src_rgb onto master_rgb's exact (W, H) grid using ORB+RANSAC affine + optional ECC refine."""
    mh, mw = master_rgb.shape[:2]
    src_resized = np.array(Image.fromarray(src_rgb).resize((mw, mh), Image.Resampling.LANCZOS))

    m_gray = cv2.cvtColor(master_rgb, cv2.COLOR_RGB2GRAY)
    s_gray = cv2.cvtColor(src_resized, cv2.COLOR_RGB2GRAY)

    # Initial ORB+RANSAC partial affine on unmodified anchor region
    orb = cv2.ORB_create(4000)
    kp1, des1 = orb.detectAndCompute(s_gray, anchor_mask)
    kp2, des2 = orb.detectAndCompute(m_gray, anchor_mask)

    warp = np.eye(2, 3, dtype=np.float32)
    inliers = 0
    if des1 is not None and des2 is not None and len(kp1) >= 12 and len(kp2) >= 12:
        matcher = cv2.BFMatcher(cv2.NORM_HAMMING, crossCheck=True)
        matches = sorted(matcher.match(des1, des2), key=lambda m: m.distance)
        good = matches[:min(300, len(matches))]
        if len(good) >= 8:
            pts_src = np.float32([kp1[m.queryIdx].pt for m in good]).reshape(-1, 1, 2)
            pts_dst = np.float32([kp2[m.trainIdx].pt for m in good]).reshape(-1, 1, 2)
            mat, inl = cv2.estimateAffinePartial2D(pts_src, pts_dst, method=cv2.RANSAC, ransacReprojThreshold=4.0)
            if mat is not None and inl is not None:
                inliers = int(inl.sum())
                if inliers >= 12:
                    warp = mat.astype(np.float32)

    # Measure anchor shift & correlation after ORB affine
    dx, dy = float(warp[0, 2]), float(warp[1, 2])
    scale_est = float(np.hypot(warp[0, 0], warp[1, 0]))
    print(f"[align:{label}] src={src_rgb.shape[1]}x{src_rgb.shape[0]} -> master={mw}x{mh} | ORB inliers={inliers} dx={dx:.2f} dy={dy:.2f} scale={scale_est:.4f}")

    # Refine with ECC on anchor region (handles tiny sub-pixel / scale offsets cleanly)
    try:
        ecc_warp = warp.copy()
        crit = (cv2.TERM_CRITERIA_EPS | cv2.TERM_CRITERIA_COUNT, 80, 1e-4)
        cc, ecc_warp = cv2.findTransformECC(
            m_gray.astype(np.float32),
            s_gray.astype(np.float32),
            ecc_warp,
            cv2.MOTION_AFFINE,
            crit,
            anchor_mask,
            5,
        )
        print(f"[align:{label}] ECC refined cc={cc:.4f} dx={ecc_warp[0,2]:.2f} dy={ecc_warp[1,2]:.2f}")
        warp = ecc_warp
    except cv2.error as exc:
        print(f"[align:{label}] ECC skipped ({exc.__class__.__name__}); keeping ORB affine")

    # Apply warp to src_resized using inverse/direct convention cleanly:
    # findTransformECC with (template=m, input=s) maps template->input or warp used with WARP_INVERSE_MAP.
    aligned = cv2.warpAffine(
        src_resized,
        warp,
        (mw, mh),
        flags=cv2.INTER_LANCZOS4 | (cv2.WARP_INVERSE_MAP if "cc" in locals() else 0),
        borderMode=cv2.BORDER_REPLICATE,
    )

    # Verify mean absolute diff on anchor ROI against unwarped resize; pick best
    a_bool = anchor_mask > 0
    mae_raw = float(np.abs(src_resized[a_bool].astype(np.float32) - master_rgb[a_bool].astype(np.float32)).mean())
    mae_aln = float(np.abs(aligned[a_bool].astype(np.float32) - master_rgb[a_bool].astype(np.float32)).mean())
    print(f"[align:{label}] anchor MAE raw={mae_raw:.2f} aligned={mae_aln:.2f}")
    if mae_aln > mae_raw + 0.5:
        # Try opposite warp direction before falling back to raw resize
        aligned_fwd = cv2.warpAffine(src_resized, warp, (mw, mh), flags=cv2.INTER_LANCZOS4, borderMode=cv2.BORDER_REPLICATE)
        mae_fwd = float(np.abs(aligned_fwd[a_bool].astype(np.float32) - master_rgb[a_bool].astype(np.float32)).mean())
        print(f"[align:{label}] anchor MAE fwd={mae_fwd:.2f}")
        if mae_fwd < mae_raw:
            return aligned_fwd
        return src_resized
    return aligned


def register_fg_group_to_master(
    fg_keyed_rgba: np.ndarray,
    master_rgb: np.ndarray,
    group_mask_u8: np.ndarray,
    search_roi: tuple[int, int, int, int],
    label: str,
    diff_mask: np.ndarray | None = None,
) -> tuple[np.ndarray, np.ndarray]:
    """Align a foreground cutout group (pure green background, arbitrary aspect) to master RGB
    using masked template matching + fine scale search over its tight bounding box.
    Returns (aligned_rgb, aligned_alpha) on the exact (master_H, master_W) canvas.
    """
    mh, mw = master_rgb.shape[:2]
    ys, xs = np.where(group_mask_u8 > 20)
    if len(xs) == 0:
        raise RuntimeError(f"[fg_reg:{label}] empty group mask!")
    x0, y0, x1, y1 = int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1
    tpl_rgb = fg_keyed_rgba[y0:y1, x0:x1, :3].copy()
    tpl_a = group_mask_u8[y0:y1, x0:x1].copy()
    th, tw = tpl_a.shape[:2]

    sx0, sy0, sx1, sy1 = search_roi
    roi_rgb = master_rgb[sy0:sy1, sx0:sx1].copy()
    rh, rw = roi_rgb.shape[:2]

    # Estimate scale bounds from width/height relative to ROI & diff_mask if available
    s_min, s_max = 0.70, 1.85
    if diff_mask is not None:
        dm_roi = diff_mask[sy0:sy1, sx0:sx1] > 0.5
        dys, dxs = np.where(dm_roi)
        if len(dxs) > 100:
            est_sw = (dxs.max() - dxs.min()) / max(1.0, float(tw))
            est_sh = (dys.max() - dys.min()) / max(1.0, float(th))
            est_s = max(0.5, min(2.5, 0.5 * (est_sw + est_sh)))
            s_min = max(0.45, est_s * 0.78)
            s_max = min(2.60, est_s * 1.22)

    # First coarse sweep at 0.5x resolution
    c_roi = cv2.resize(roi_rgb, (max(1, rw // 2), max(1, rh // 2)), interpolation=cv2.INTER_AREA).astype(np.float32)
    best_coarse = (-1e9, 1.0, 0, 0)
    for sc in np.linspace(s_min, s_max, 25):
        ntw = int(round(tw * sc * 0.5))
        nth = int(round(th * sc * 0.5))
        if ntw < 12 or nth < 12 or ntw >= c_roi.shape[1] or nth >= c_roi.shape[0]:
            continue
        t_rs = cv2.resize(tpl_rgb, (ntw, nth), interpolation=cv2.INTER_AREA).astype(np.float32)
        m_rs = (cv2.resize(tpl_a, (ntw, nth), interpolation=cv2.INTER_AREA) > 180).astype(np.float32)
        if m_rs.sum() < 50:
            continue
        # Masked normalized cross-correlation via TM_CCOEFF_NORMED (with mask) or TM_SQDIFF_NORMED
        res = cv2.matchTemplate(c_roi, t_rs, cv2.TM_CCORR_NORMED, mask=np.dstack([m_rs, m_rs, m_rs]))
        if not np.isfinite(res).all():
            res = np.nan_to_num(res, nan=-1.0, posinf=-1.0, neginf=-1.0)
        _, max_val, _, max_loc = cv2.minMaxLoc(res)
        # Prefer tight visual match using masked L1 error on best loc
        bx, by = max_loc
        patch = c_roi[by : by + nth, bx : bx + ntw]
        m3 = m_rs[..., None]
        mae = float((np.abs(patch - t_rs) * m3).sum() / (m3.sum() * 3.0))
        score = -mae + max_val * 2.0
        if score > best_coarse[0]:
            best_coarse = (score, float(sc), bx * 2, by * 2)

    _, sc0, bx0, by0 = best_coarse
    # Fine full-res sweep around sc0
    best_fine = (1e9, sc0, bx0, by0)
    roi_f = roi_rgb.astype(np.float32)
    for sc in np.linspace(max(0.4, sc0 - 0.06), sc0 + 0.06, 13):
        ntw = int(round(tw * sc))
        nth = int(round(th * sc))
        if ntw < 16 or nth < 16 or ntw > rw or nth > rh:
            continue
        t_rs = cv2.resize(tpl_rgb, (ntw, nth), interpolation=cv2.INTER_LANCZOS4).astype(np.float32)
        m_rs = (cv2.resize(tpl_a, (ntw, nth), interpolation=cv2.INTER_LINEAR) > 200).astype(np.float32)
        # Search +/- 24 px around coarse anchor
        px0 = max(0, bx0 - 24)
        py0 = max(0, by0 - 24)
        px1 = min(rw, bx0 + ntw + 24)
        py1 = min(rh, by0 + nth + 24)
        sub_roi = roi_f[py0:py1, px0:px1]
        if sub_roi.shape[0] < nth or sub_roi.shape[1] < ntw:
            continue
        m3 = np.dstack([m_rs, m_rs, m_rs])
        res = cv2.matchTemplate(sub_roi, t_rs, cv2.TM_SQDIFF_NORMED, mask=m3)
        if not np.isfinite(res).all():
            res = np.nan_to_num(res, nan=1e9, posinf=1e9, neginf=1e9)
        min_val, _, min_loc, _ = cv2.minMaxLoc(res)
        gx, gy = px0 + min_loc[0], py0 + min_loc[1]
        patch = roi_f[gy : gy + nth, gx : gx + ntw]
        mae = float((np.abs(patch - t_rs) * m3).sum() / (m3.sum() * 3.0))
        if mae < best_fine[0]:
            best_fine = (mae, float(sc), gx, gy)

    best_mae, best_sc, best_x, best_y = best_fine
    ntw = int(round(tw * best_sc))
    nth = int(round(th * best_sc))
    print(f"[fg_reg:{label}] scale={best_sc:.4f} pos=({sx0 + best_x},{sy0 + best_y}) size={ntw}x{nth} core_RGB_MAE={best_mae:.2f}")

    out_rgb = np.zeros((mh, mw, 3), dtype=np.uint8)
    out_a = np.zeros((mh, mw), dtype=np.uint8)
    rs_rgb = np.array(Image.fromarray(tpl_rgb, "RGB").resize((ntw, nth), Image.Resampling.LANCZOS))
    rs_a = np.array(Image.fromarray(tpl_a, "L").resize((ntw, nth), Image.Resampling.LANCZOS))
    dx = sx0 + best_x
    dy = sy0 + best_y
    cx0, cy0 = max(0, dx), max(0, dy)
    cx1, cy1 = min(mw, dx + ntw), min(mh, dy + nth)
    if cx1 > cx0 and cy1 > cy0:
        out_rgb[cy0:cy1, cx0:cx1] = rs_rgb[cy0 - dy : cy1 - dy, cx0 - dx : cx1 - dx]
        out_a[cy0:cy1, cx0:cx1] = rs_a[cy0 - dy : cy1 - dy, cx0 - dx : cx1 - dx]
    return out_rgb, out_a


def remove_small_components(mask_u8: np.ndarray, min_area: int) -> np.ndarray:
    num, labels, stats, _ = cv2.connectedComponentsWithStats((mask_u8 > 10).astype(np.uint8), connectivity=8)
    keep = np.zeros_like(mask_u8, dtype=np.uint8)
    for i in range(1, num):
        if stats[i, cv2.CC_STAT_AREA] >= min_area:
            keep[labels == i] = 1
    return mask_u8 * keep


def align_empty_raft_to_ref(raft_rgba: np.ndarray, ref_rgba: np.ndarray) -> np.ndarray:
    """Resize/shift keyed empty raft so its horizontal span centroid & waterline bottom match Scene 1 frame_000."""
    rh, rw = ref_rgba.shape[:2]
    ys_ref, xs_ref = np.where(ref_rgba[:, :, 3] > 20)
    # Use bottom 15% of ref frame for raft deck horizontal span & waterline Y
    ref_x0, ref_x1 = int(xs_ref.min()), int(xs_ref.max())
    ref_w = ref_x1 - ref_x0
    col_bots = []
    for x in range(int(ref_x0 + 0.15 * ref_w), int(ref_x0 + 0.85 * ref_w), 4):
        ys_c = np.where(ref_rgba[:, x, 3] > 128)[0]
        if len(ys_c) > 0:
            col_bots.append(int(ys_c.max()))
    ref_water_y = int(round(float(np.median(col_bots)))) if col_bots else int(ys_ref.max())
    ref_cx = (ref_x0 + ref_x1) * 0.5

    ys_e, xs_e = np.where(raft_rgba[:, :, 3] > 20)
    if len(xs_e) == 0:
        raise RuntimeError("Empty raft chroma-key produced zero foreground pixels!")
    ex0, ey0, ex1, ey1 = int(xs_e.min()), int(ys_e.min()), int(xs_e.max()), int(ys_e.max())
    crop = raft_rgba[ey0 : ey1 + 1, ex0 : ex1 + 1]
    eh, ew = crop.shape[:2]

    scale = ref_w / max(1.0, float(ew))
    nw = max(1, int(round(ew * scale)))
    nh = max(1, int(round(eh * scale)))
    crop_rs = np.array(Image.fromarray(crop, mode="RGBA").resize((nw, nh), Image.Resampling.LANCZOS))

    # Align horizontal center to ref_cx and bottom median to ref_water_y
    cx_new = nw * 0.5
    col_bots_e = []
    for x in range(int(0.15 * nw), int(0.85 * nw), 4):
        ys_c = np.where(crop_rs[:, x, 3] > 128)[0]
        if len(ys_c) > 0:
            col_bots_e.append(int(ys_c.max()))
    bot_e = int(round(float(np.median(col_bots_e)))) if col_bots_e else nh - 1

    ox = int(round(ref_cx - cx_new))
    oy = int(round(ref_water_y - bot_e))

    canvas = np.zeros((rh, rw, 4), dtype=np.uint8)
    sx0 = max(0, -ox)
    sy0 = max(0, -oy)
    dx0 = max(0, ox)
    dy0 = max(0, oy)
    cw = min(nw - sx0, rw - dx0)
    ch = min(nh - sy0, rh - dy0)
    if cw > 0 and ch > 0:
        canvas[dy0 : dy0 + ch, dx0 : dx0 + cw] = crop_rs[sy0 : sy0 + ch, sx0 : sx0 + cw]

    print(f"[raft] matched empty raft w={ew}->{nw} (ref {ref_w}) waterline={ref_water_y} offset=({ox},{oy})")
    return canvas


def build_zero_shift_l3_mask(master_rgb: np.ndarray, bg_rgb: np.ndarray) -> np.ndarray:
    """Build a 0.00-px-error foreground alpha matte from pixel-aligned master vs bg_inpainted.
    Fills only small enclosed clothing/hair pinholes (<= 1400 px) while preserving true open gaps
    between characters (e.g. between the auntie and drinking man, so the boatman shows cleanly behind).
    """
    H, W = master_rgb.shape[:2]
    d_rgb = np.linalg.norm(master_rgb.astype(np.float32) - bg_rgb.astype(np.float32), axis=2)
    m_lab = cv2.cvtColor(master_rgb, cv2.COLOR_RGB2LAB).astype(np.float32)
    bg_lab = cv2.cvtColor(bg_rgb, cv2.COLOR_RGB2LAB).astype(np.float32)
    d_lab = np.linalg.norm(m_lab - bg_lab, axis=2)

    raw = ((d_rgb > 22.0) | (d_lab > 16.0)).astype(np.uint8)
    roi = np.zeros((H, W), dtype=np.uint8)
    roi[int(0.38 * H) :, int(0.58 * W) :] = 1
    roi[int(0.82 * H) :, int(0.36 * W) : int(0.53 * W)] = 1
    raw = raw * roi

    # Light morphological close bridges thin stroke gaps on stripes / fan rim
    k3 = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (3, 3))
    k5 = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (5, 5))
    raw = cv2.morphologyEx(raw, cv2.MORPH_CLOSE, k3)

    # Keep only the real foreground components (crowd + puppy + kitten)
    raw = remove_small_components((raw * 255).astype(np.uint8), min_area=400)
    fg_bin = (raw > 127).astype(np.uint8)

    # Fill ONLY small enclosed holes inside characters/clothing (not big gaps between people/legs)
    inv = (1 - fg_bin).astype(np.uint8)
    num, labels, stats, _ = cv2.connectedComponentsWithStats(inv, connectivity=4)
    for i in range(1, num):
        area = int(stats[i, cv2.CC_STAT_AREA])
        x, y, bw, bh = int(stats[i, 0]), int(stats[i, 1]), int(stats[i, 2]), int(stats[i, 3])
        touches_border = (x == 0 or y == 0 or x + bw >= W or y + bh >= H)
        if not touches_border and area <= 1400:
            fg_bin[labels == i] = 1

    # Remove tiny outer hairs of background smear via 1px open then gentle close
    fg_bin = cv2.morphologyEx(fg_bin, cv2.MORPH_OPEN, k3)
    fg_bin = cv2.morphologyEx(fg_bin, cv2.MORPH_CLOSE, k5)
    # Re-keep >= 400 px
    fg_bin = (remove_small_components((fg_bin * 255).astype(np.uint8), min_area=400) > 127).astype(np.uint8)

    # Smooth soft alpha edge (keeps interior solid 255, feathers boundary ~1 px)
    alpha_f = cv2.GaussianBlur(fg_bin.astype(np.float32), (0, 0), sigmaX=0.8)
    alpha_u8 = np.clip(np.round(alpha_f * 255.0), 0, 255).astype(np.uint8)
    # Keep tiny pure-interior eroded core strictly opaque
    core = cv2.erode(fg_bin, k3) > 0
    alpha_u8[core] = 255
    return alpha_u8


def key_crop_patch_to_master(
    patch_path: str,
    master_rgb: np.ndarray,
    crop_box: tuple[int, int, int, int],
    label: str,
    min_area: int = 80,
) -> tuple[np.ndarray, np.ndarray]:
    """Resize a 16:9 Nano Banana 3 chroma-key cutout back to its exact master crop box,
    key #09F612, refine sub-pixel shift via ECC on foreground edges, pull exact original master RGB
    inside the eroded solid core, and return (full_rgb, full_alpha) on the (H, W) canvas.
    """
    H, W = master_rgb.shape[:2]
    x0, y0, x1, y1 = crop_box
    cw, ch = x1 - x0, y1 - y0
    src_rgb = load_rgb(patch_path)
    rs_rgb = np.array(Image.fromarray(src_rgb).resize((cw, ch), Image.Resampling.LANCZOS))
    keyed = apply_chroma_key(rs_rgb, lo=18.0, hi=88.0, k_despill=0.40, min_area=min_area)
    alpha = keyed[:, :, 3].copy()

    # Sub-pixel ECC check between rs_rgb and master crop inside solid foreground
    m_crop = master_rgb[y0:y1, x0:x1]
    fg_mask = (alpha > 200).astype(np.uint8) * 255
    if fg_mask.sum() > 255 * 300:
        try:
            warp = np.eye(2, 3, dtype=np.float32)
            crit = (cv2.TERM_CRITERIA_EPS | cv2.TERM_CRITERIA_COUNT, 40, 1e-4)
            cc, warp = cv2.findTransformECC(
                cv2.cvtColor(m_crop, cv2.COLOR_RGB2GRAY).astype(np.float32),
                cv2.cvtColor(rs_rgb, cv2.COLOR_RGB2GRAY).astype(np.float32),
                warp,
                cv2.MOTION_TRANSLATION,
                crit,
                fg_mask,
                5,
            )
            dx, dy = float(warp[0, 2]), float(warp[1, 2])
            if abs(dx) <= 6.0 and abs(dy) <= 6.0 and cc > 0.80:
                print(f"[patch:{label}] ECC cc={cc:.4f} dx={dx:.2f} dy={dy:.2f}")
                keyed = cv2.warpAffine(keyed, warp, (cw, ch), flags=cv2.INTER_LINEAR | cv2.WARP_INVERSE_MAP, borderMode=cv2.BORDER_CONSTANT, borderValue=(0, 0, 0, 0))
                alpha = keyed[:, :, 3].copy()
        except cv2.error:
            pass

    # Zero-color-shift core composite
    solid = (alpha >= 220).astype(np.uint8)
    core = cv2.erode(solid, np.ones((5, 5), np.uint8)) > 0
    rgb_out = keyed[:, :, :3].copy()
    rgb_out[core] = m_crop[core]

    full_rgb = np.zeros((H, W, 3), dtype=np.uint8)
    full_a = np.zeros((H, W), dtype=np.uint8)
    full_rgb[y0:y1, x0:x1] = rgb_out
    full_a[y0:y1, x0:x1] = alpha
    print(f"[patch:{label}] box={crop_box} src={src_rgb.shape[1]}x{src_rgb.shape[0]} fg_px={(alpha > 10).sum()}")
    return full_rgb, full_a


def parse_box(spec: str) -> tuple[int, int, int, int]:
    parts = [int(x.strip()) for x in spec.split(",")]
    if len(parts) != 4:
        raise ValueError(f"Expected x0,y0,x1,y1, got: {spec}")
    return tuple(parts)


def main() -> None:
    parser = argparse.ArgumentParser(description="Build Scene 2 layered RGBA sprites from Nano Banana 3 outputs.")
    parser.add_argument("--master", default=MASTER_DEFAULT)
    parser.add_argument("--fg-green", default="")
    parser.add_argument("--crowd-16x9", default="")
    parser.add_argument("--pets-16x9", default="")
    parser.add_argument("--dock-16x9", default="")
    parser.add_argument("--crowd-box", default="1090,238,2000,750")
    parser.add_argument("--pets-box", default="700,525,1100,750")
    parser.add_argument("--dock-box", default="40,412,640,750")
    parser.add_argument("--trim-old-rock", action="store_true")
    parser.add_argument("--bg-inpainted", required=True)
    parser.add_argument("--water-green", required=True)
    parser.add_argument("--empty-raft", required=True)
    parser.add_argument("--raft-ref", default=RAFT_REF_DEFAULT)
    parser.add_argument("--walk-dir", default=WALK_DIR_DEFAULT)
    parser.add_argument("--out-dir", default=OUT_DIR_DEFAULT)
    parser.add_argument("--qa-sheet", default=QA_SHEET_DEFAULT)
    args = parser.parse_args()

    os.makedirs(args.out_dir, exist_ok=True)
    master = load_rgb(args.master)
    H, W = master.shape[:2]
    print(f"Master: {W}x{H}")

    # Build anchor masks (unmodified upper regions across all edits)
    anchor_all = np.zeros((H, W), dtype=np.uint8)
    anchor_all[int(0.02 * H) : int(0.36 * H), int(0.02 * W) : int(0.95 * W)] = 255
    anchor_water = np.zeros((H, W), dtype=np.uint8)
    anchor_water[:, int(0.50 * W) :] = 255
    anchor_water[: int(0.45 * H), :] = 255

    bg_raw = load_rgb(args.bg_inpainted)
    water_raw = load_rgb(args.water_green)
    raft_raw = load_rgb(args.empty_raft)
    raft_ref = load_rgba(args.raft_ref)

    bg_aln = align_to_master(bg_raw, master, anchor_all, "bg_inpainted")
    water_aln = align_to_master(water_raw, master, anchor_water, "water_green")

    # 1) L3_ForegroundCrowd.png — prefer exact 16:9 Nano Banana 3 cutouts when provided
    crowd_box = parse_box(args.crowd_box)
    pets_box = parse_box(args.pets_box)
    dock_box = parse_box(args.dock_box)
    if args.crowd_16x9 and args.pets_16x9:
        c_rgb, c_a = key_crop_patch_to_master(args.crowd_16x9, master, crowd_box, "crowd_16x9", min_area=180)
        p_rgb, p_a = key_crop_patch_to_master(args.pets_16x9, master, pets_box, "pets_16x9", min_area=120)
        alpha_fg = np.maximum(c_a, p_a)
        l3_rgb = np.where((c_a >= p_a)[..., None], c_rgb, p_rgb)
    else:
        alpha_fg = build_zero_shift_l3_mask(master, bg_aln)
        l3_rgb = master.copy()
    l3_rgba = np.dstack([l3_rgb, alpha_fg])
    l3_path = os.path.join(args.out_dir, "L3_ForegroundCrowd.png")
    Image.fromarray(l3_rgba, mode="RGBA").save(l3_path)
    print(f"Saved {l3_path} (fg coverage={(alpha_fg > 10).mean()*100:.2f}%)")

    # 2) Compute river cutout mask & L1_ShoreMarket.png FIRST so deterministic L2 can reuse l1_alpha
    fg_present = (alpha_fg > 8).astype(np.uint8)
    fg_dil = cv2.dilate(fg_present, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (17, 17)))
    inpaint_blend = cv2.GaussianBlur(fg_dil.astype(np.float32), (0, 0), sigmaX=3.0)
    inpaint_blend = np.clip(inpaint_blend, 0.0, 1.0)[..., None]
    l1_rgb = np.clip(
        master.astype(np.float32) * (1.0 - inpaint_blend) + bg_aln.astype(np.float32) * inpaint_blend,
        0, 255
    ).astype(np.uint8)

    # River cutout mask from water_aln restricted to left water basin
    w_green = green_mask(water_aln, lo=18.0, hi=88.0)
    water_roi = np.zeros((H, W), dtype=np.float32)
    water_roi[int(0.49 * H) :, : int(0.44 * W)] = 1.0
    w_mask = w_green * water_roi
    # Clean specks & keep largest river basin component
    w_bin = (w_mask > 0.35).astype(np.uint8)
    num, labels, stats, _ = cv2.connectedComponentsWithStats(w_bin, connectivity=8)
    if num > 1:
        areas = stats[1:, cv2.CC_STAT_AREA]
        keep = np.zeros_like(w_bin)
        for i in range(1, num):
            # Keep main river body and large gaps between reeds
            if stats[i, cv2.CC_STAT_AREA] >= max(300, int(0.01 * areas.max())):
                keep[labels == i] = 1
        w_mask = w_mask * keep
    w_mask = cv2.GaussianBlur(w_mask, (0, 0), sigmaX=1.2)
    w_mask = np.clip(w_mask, 0.0, 1.0)
    l1_alpha = np.clip(np.round((1.0 - w_mask) * 255.0), 0, 255).astype(np.uint8)
    # Remove any tiny disconnected floating reed tips in the left river basin
    left_fg = (l1_alpha[: int(0.78 * H), : int(0.25 * W)] > 40).astype(np.uint8)
    num_r, lab_r, stats_r, _ = cv2.connectedComponentsWithStats(left_fg, connectivity=8)
    for i in range(1, num_r):
        if stats_r[i, cv2.CC_STAT_AREA] < 180:
            sub = l1_alpha[: int(0.78 * H), : int(0.25 * W)]
            sub[lab_r == i] = 0
    l1_rgba = np.dstack([l1_rgb, l1_alpha])
    l1_path = os.path.join(args.out_dir, "L1_ShoreMarket.png")
    Image.fromarray(l1_rgba, mode="RGBA").save(l1_path)
    print(f"Saved {l1_path} (river cutout={(l1_alpha < 128).mean()*100:.2f}%)")

    # 1b) L2_DockBollardAndReeds.png — foreground sloping rocky peninsula, reeds, bollard & coiled rope
    if args.dock_16x9:
        d_rgb, d_a = key_crop_patch_to_master(args.dock_16x9, master, dock_box, "dock_16x9", min_area=60)
        if args.trim_old_rock:
            yy, xx = np.mgrid[0:H, 0:W]
            cut_x = 492.0 - 0.45 * np.maximum(0.0, yy - 640.0)
            in_rock = yy >= 638
            keep_rock = np.clip((xx - (cut_x - 3.0)) / 6.0, 0.0, 1.0)
            vert_t = np.clip((yy - 636.0) / 6.0, 0.0, 1.0)
            mask_mul = np.where(in_rock, 1.0 - vert_t * (1.0 - keep_rock), 1.0)
            d_a = np.clip(np.round(d_a.astype(np.float32) * mask_mul), 0, 255).astype(np.uint8)
        l2_dock_rgba = np.dstack([d_rgb, d_a])
    else:
        # Deterministic 0.00px-error extraction from master + l1_alpha using exact cove/peninsula polygon
        # Excludes upper-left distant shoreline and the 2 waterfront dock steps behind/right of bollard
        poly = np.array([
            [0, 560], [240, 560], [275, 485], [560, 485],
            [618, 575], [618, 635], [670, 675], [670, 750], [0, 750],
        ], dtype=np.int32)
        poly_mask = np.zeros((H, W), dtype=np.uint8)
        cv2.fillPoly(poly_mask, [poly], 255)
        poly_blur = cv2.GaussianBlur(poly_mask.astype(np.float32) / 255.0, (0, 0), sigmaX=1.2)
        poly_mask_f = np.where(np.arange(W)[None, :] >= 608, poly_blur, poly_mask.astype(np.float32) / 255.0)
        d_a = np.clip(np.round(l1_alpha.astype(np.float32) * poly_mask_f), 0, 255).astype(np.uint8)
        l2_dock_rgba = np.dstack([master.copy(), d_a])
        print("[dock:poly] deterministic extraction from master + l1_alpha")
    l2_path = os.path.join(args.out_dir, "L2_DockBollardAndReeds.png")
    Image.fromarray(l2_dock_rgba, mode="RGBA").save(l2_path)
    print(f"Saved {l2_path} (dock coverage={(d_a > 10).mean()*100:.2f}%)")

    # 3) L0_SkyCaveBackdrop.png (opaque backdrop for Crest OceanPlanarReflection)
    l0_path = os.path.join(args.out_dir, "L0_SkyCaveBackdrop.png")
    Image.fromarray(l1_rgb, mode="RGB").save(l0_path)
    print(f"Saved {l0_path}")

    # 4) EmptyRaft.png aligned to Scene 1 Raft_poling_24fps_keyed/frame_000.png
    raft_keyed = apply_chroma_key(raft_raw, lo=18.0, hi=88.0, k_despill=0.40, min_area=120)
    empty_raft = align_empty_raft_to_ref(raft_keyed, raft_ref)
    raft_path = os.path.join(args.out_dir, "EmptyRaft.png")
    Image.fromarray(empty_raft, mode="RGBA").save(raft_path)
    print(f"Saved {raft_path} size={empty_raft.shape[1]}x{empty_raft.shape[0]}")

    # 5) Visual QA 2x2 sheet
    os.makedirs(os.path.dirname(os.path.abspath(args.qa_sheet)), exist_ok=True)
    tw, th = 960, int(round(960 * H / W))
    magenta = Image.new("RGBA", (W, H), (255, 0, 255, 255))
    slate = Image.new("RGBA", raft_ref.shape[1::-1], (70, 95, 105, 255))

    tile_l1 = Image.alpha_composite(magenta, Image.fromarray(l1_rgba, "RGBA")).convert("RGB").resize((tw, th), Image.Resampling.LANCZOS)
    tile_l3 = Image.alpha_composite(magenta, Image.fromarray(l3_rgba, "RGBA")).convert("RGB").resize((tw, th), Image.Resampling.LANCZOS)

    # Simulated mid-crowd composite: L0 + L1 + boatman f048 behind L3
    sim = Image.fromarray(l1_rgb, "RGB").convert("RGBA")
    sim = Image.alpha_composite(sim, Image.fromarray(l1_rgba, "RGBA"))
    bm_path = os.path.join(args.walk_dir, "frame_048.png")
    if os.path.exists(bm_path):
        bm = Image.open(bm_path).convert("RGBA")
        # Target height ~ 19% of H (at oil-tea table distance)
        scale = (0.21 * H) / 515.0
        bm_rs = bm.resize((int(round(bm.width * scale)), int(round(bm.height * scale))), Image.Resampling.LANCZOS)
        # Paste behind auntie/table at u=0.69, feet v=0.73
        px = int(round(0.69 * W - bm_rs.width * 0.5))
        py = int(round(0.73 * H - bm_rs.height * (627.0 / 720.0)))
        sim.alpha_composite(bm_rs, (px, py))
    sim = Image.alpha_composite(sim, Image.fromarray(l3_rgba, "RGBA"))
    tile_sim = sim.convert("RGB").resize((tw, th), Image.Resampling.LANCZOS)

    er_vis = Image.alpha_composite(slate, Image.fromarray(empty_raft, "RGBA")).convert("RGB")
    er_scale = min(tw / er_vis.width, th / er_vis.height)
    er_rs = er_vis.resize((int(er_vis.width * er_scale), int(er_vis.height * er_scale)), Image.Resampling.LANCZOS)
    tile_raft = Image.new("RGB", (tw, th), (40, 52, 58))
    tile_raft.paste(er_rs, ((tw - er_rs.width) // 2, (th - er_rs.height) // 2))

    sheet = Image.new("RGB", (tw * 2, th * 2), (24, 24, 28))
    sheet.paste(tile_l1, (0, 0))
    sheet.paste(tile_l3, (tw, 0))
    sheet.paste(tile_sim, (0, th))
    sheet.paste(tile_raft, (tw, th))
    draw = ImageDraw.Draw(sheet)
    draw.text((12, 10), "L1_ShoreMarket (magenta = Crest 3D water cutout)", fill=(255, 255, 0))
    draw.text((tw + 12, 10), "L3_ForegroundCrowd (magenta = transparent)", fill=(255, 255, 0))
    draw.text((12, th + 10), "Simulated Occlusion: L1 + Boatman_f048 + L3", fill=(255, 255, 0))
    draw.text((tw + 12, th + 10), "EmptyRaft (aligned to Scene 1 frame_000 waterline)", fill=(255, 255, 0))
    sheet.save(args.qa_sheet)
    print(f"Saved QA sheet: {args.qa_sheet}")


if __name__ == "__main__":
    main()
