import json
import shutil
from collections import deque
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw


def chroma_key_green(img: Image.Image) -> Image.Image:
    """High-quality green-screen (#00FF00) chroma key with flood-fill and despill."""
    rgba = img.convert("RGBA")
    arr = np.array(rgba, dtype=np.float32) / 255.0
    r, g, b = arr[:, :, 0], arr[:, :, 1], arr[:, :, 2]

    max_rb = np.maximum(r, b)
    g_excess = g - max_rb
    h, w = g_excess.shape

    bg_candidate = g_excess > 0.075
    visited = np.zeros((h, w), dtype=bool)
    q = deque()

    for x in range(w):
        if bg_candidate[0, x]:
            visited[0, x] = True
            q.append((0, x))
        if bg_candidate[h - 1, x] and not visited[h - 1, x]:
            visited[h - 1, x] = True
            q.append((h - 1, x))
    for y in range(h):
        if bg_candidate[y, 0] and not visited[y, 0]:
            visited[y, 0] = True
            q.append((y, 0))
        if bg_candidate[y, w - 1] and not visited[y, w - 1]:
            visited[y, w - 1] = True
            q.append((y, w - 1))

    while q:
        cy, cx = q.popleft()
        for ny, nx in ((cy - 1, cx), (cy + 1, cx), (cy, cx - 1), (cy, cx + 1)):
            if 0 <= ny < h and 0 <= nx < w and not visited[ny, nx] and bg_candidate[ny, nx]:
                visited[ny, nx] = True
                q.append((ny, nx))

    interior_green = (g_excess > 0.24) & (g > 0.42) & (~visited)
    if np.any(interior_green):
        ys, xs = np.where(interior_green)
        for y, x in zip(ys, xs):
            if not visited[y, x]:
                visited[y, x] = True
                q.append((int(y), int(x)))
        while q:
            cy, cx = q.popleft()
            for ny, nx in ((cy - 1, cx), (cy + 1, cx), (cy, cx - 1), (cy, cx + 1)):
                if 0 <= ny < h and 0 <= nx < w and not visited[ny, nx] and bg_candidate[ny, nx]:
                    visited[ny, nx] = True
                    q.append((ny, nx))

    fringe = visited.copy()
    for _ in range(3):
        padded = np.pad(fringe, 1, mode="edge")
        fringe = padded[:-2, 1:-1] | padded[2:, 1:-1] | padded[1:-1, :-2] | padded[1:-1, 2:] | fringe

    alpha = np.ones((h, w), dtype=np.float32)
    ramp = np.clip((0.26 - g_excess) / (0.26 - 0.05), 0.0, 1.0)
    ramp = ramp * ramp * (3.0 - 2.0 * ramp)
    alpha[fringe] = ramp[fringe]
    alpha[visited & (g_excess > 0.22)] = 0.0

    despill_mask = fringe | (g_excess > 0.03)
    new_g = np.where(despill_mask, np.minimum(g, max_rb * 0.96 + 0.005), g)

    semi = fringe & (alpha > 0.02) & (alpha < 0.95)
    darken = np.where(semi, 0.72 + 0.28 * alpha, 1.0)

    out = np.zeros_like(arr)
    out[:, :, 0] = r * darken
    out[:, :, 1] = new_g * darken
    out[:, :, 2] = b * darken
    out[:, :, 3] = alpha
    out[alpha < 0.02] = 0.0

    return Image.fromarray(np.clip(out * 255.0 + 0.5, 0, 255).astype(np.uint8), mode="RGBA")


def extract_8_sprites_smart(sheet_path: Path) -> list[Image.Image]:
    keyed = chroma_key_green(Image.open(sheet_path))
    arr = np.array(keyed)
    h, w, _ = arr.shape
    arr[max(0, h - 68) :, max(0, w - 68) :] = 0

    mask = arr[:, :, 3] > 24
    labels = np.zeros((h, w), dtype=np.int32)
    cur = 0
    comps = []

    for y in range(h):
        for x in range(w):
            if mask[y, x] and labels[y, x] == 0:
                cur += 1
                q = deque([(y, x)])
                labels[y, x] = cur
                x0 = x1 = x
                y0 = y1 = y
                cnt = 0
                while q:
                    cy, cx = q.popleft()
                    cnt += 1
                    if cx < x0: x0 = cx
                    if cx > x1: x1 = cx
                    if cy < y0: y0 = cy
                    if cy > y1: y1 = cy
                    for ny, nx in ((cy - 1, cx), (cy + 1, cx), (cy, cx - 1), (cy, cx + 1)):
                        if 0 <= ny < h and 0 <= nx < w and mask[ny, nx] and labels[ny, nx] == 0:
                            labels[ny, nx] = cur
                            q.append((ny, nx))
                if cnt >= 40:
                    comps.append((cur, cnt, x0, y0, x1, y1, (x0 + x1) * 0.5, (y0 + y1) * 0.5))

    comps.sort(key=lambda c: c[1], reverse=True)
    main8 = comps[:8]
    mid_y = h * 0.5
    top_row = sorted([c for c in main8 if c[7] < mid_y], key=lambda c: c[6])
    bot_row = sorted([c for c in main8 if c[7] >= mid_y], key=lambda c: c[6])
    ordered_main = top_row + bot_row

    if len(ordered_main) != 8:
        raise RuntimeError(f"Expected 8 sprites in {sheet_path.name}, found {len(ordered_main)}")

    groups = [[c[0]] for c in ordered_main]
    main_ids = {c[0] for c in ordered_main}
    for c in comps:
        if c[0] in main_ids:
            continue
        best_i, best_d = -1, 1e9
        for i, m in enumerate(ordered_main):
            # Must stay in the same row (top or bottom) so floating companion mice attach to their own frame!
            if (c[7] < mid_y) != (m[7] < mid_y):
                continue
            dx = max(0.0, max(m[2] - c[4], c[2] - m[4]))
            dy = max(0.0, max(m[3] - c[5], c[3] - m[5]))
            d = (dx * dx + dy * dy) ** 0.5
            if d < best_d:
                best_d, best_i = d, i
        if best_i >= 0 and best_d < 95.0:
            groups[best_i].append(c[0])

    sprites = []
    for lbl_list in groups:
        sel = np.isin(labels, lbl_list)
        ys, xs = np.where(sel)
        y0, y1 = int(ys.min()), int(ys.max()) + 1
        x0, x1 = int(xs.min()), int(xs.max()) + 1
        sub_arr = np.zeros((y1 - y0, x1 - x0, 4), dtype=np.uint8)
        sub_sel = sel[y0:y1, x0:x1]
        sub_arr[sub_sel] = arr[y0:y1, x0:x1][sub_sel]
        sprites.append(Image.fromarray(sub_arr, mode="RGBA"))

    return sprites


def place_head_locked(
    sprite: Image.Image,
    scale: float,
    out_w: int = 300,
    out_h: int = 264,
    anchor_x: int = 160,
    foot_y: int = 246,
    bob_offset_y: int = 0,
    use_foot_center_x: bool = False,
) -> Image.Image:
    """
    Align horizontally by head/ears centroid (or feet/body centroid for wide cotton-candy spin frames
    so the giant floating cotton candy never pulls the rotation axis off-center!).
    """
    cw, ch = sprite.size
    eff_scale = min(scale, (out_w - 12) / cw, (foot_y - 8) / ch)
    nw = max(1, int(round(cw * eff_scale)))
    nh = max(1, int(round(ch * eff_scale)))
    resized = sprite.resize((nw, nh), Image.Resampling.LANCZOS)

    arr = np.array(resized)
    if use_foot_center_x:
        # Bottom 26% is pure feet/legs directly under Vikala's spine -> rock-solid 360° pirouette axis!
        bot_band = arr[int(nh * 0.74) :, :, 3] > 30
        _, xs_b = np.where(bot_band)
        axis_cx = float(xs_b.mean()) if len(xs_b) > 10 else nw * 0.5
    else:
        top_band = arr[: max(1, int(nh * 0.40)), :, 3] > 30
        _, xs_h = np.where(top_band)
        axis_cx = float(xs_h.mean()) if len(xs_h) > 10 else nw * 0.5

    px = int(round(anchor_x - axis_cx))
    px = max(4, min(out_w - nw - 4, px))
    py = max(4, min(out_h - nh - 2, foot_y - nh + bob_offset_y))

    canvas = Image.new("RGBA", (out_w, out_h), (0, 0, 0, 0))
    canvas.paste(resized, (px, py), resized)
    return canvas


def recolor_back_mouse_ears(sprite: Image.Image) -> Image.Image:
    """
    Recolor the dark chocolate-brown backs of the two round mouse ears on back-view frames
    into soft pearly creamy-white with warm silver shading (matching Vikala's official white ear shells),
    preserving the original spherical lighting gradient, highlights, and dark ink outline.
    """
    arr = np.array(sprite.convert("RGBA")).copy()
    h, w, _ = arr.shape
    top_h = int(h * 0.34)
    top = arr[:top_h, :, :]
    r = top[:, :, 0].astype(np.float32)
    g = top[:, :, 1].astype(np.float32)
    b = top[:, :, 2].astype(np.float32)
    a = top[:, :, 3]
    lum = 0.299 * r + 0.587 * g + 0.114 * b

    # Seed pixels: warm dark-brown ear interior (excludes red bow r-g>=34, silver hair r-b<6, pure black ink r-b<5 & lum<36)
    brown = (a > 180) & (lum > 22) & (lum < 215) & ((r - g) < 34) & ((r - b) >= 6) & ((g - b) >= 0)

    # Connected components to isolate strictly the 2 round mouse-ear back disks (ignore tiny stray pixels)
    labels = np.zeros((top_h, w), dtype=np.int32)
    cur = 0
    comp_sizes = []
    for y in range(top_h):
        for x in range(w):
            if brown[y, x] and labels[y, x] == 0:
                cur += 1
                q = deque([(y, x)])
                labels[y, x] = cur
                cnt = 0
                while q:
                    cy, cx = q.popleft()
                    cnt += 1
                    for ny, nx in ((cy - 1, cx), (cy + 1, cx), (cy, cx - 1), (cy, cx + 1)):
                        if 0 <= ny < top_h and 0 <= nx < w and brown[ny, nx] and labels[ny, nx] == 0:
                            labels[ny, nx] = cur
                            q.append((ny, nx))
                comp_sizes.append((cnt, cur))

    comp_sizes.sort(reverse=True)
    ear_ids = {cid for cnt, cid in comp_sizes[:4] if cnt >= 350}
    if not ear_ids:
        return sprite

    ear_mask = np.isin(labels, list(ear_ids))

    # Dilate slightly (2px) into the warm dark shadow rim right inside the black ink outline
    for _ in range(2):
        padded = np.pad(ear_mask, 1, mode="constant", constant_values=False)
        dilated = padded[:-2, 1:-1] | padded[2:, 1:-1] | padded[1:-1, :-2] | padded[1:-1, 2:] | ear_mask
        ear_mask = dilated & (a > 160) & (lum > 28) & ((r - g) < 34) & (((r - b) >= 4) | (lum > 140))

    # Map original brown luminance [28..205] -> clean pearl creamy-white [192..254] with soft warm-silver cel shading
    t = np.clip((lum - 28.0) / (192.0 - 28.0), 0.0, 1.0)
    t = np.power(t, 0.65)
    new_r = np.clip(192.0 + t * 62.0, 0, 255)
    new_g = np.clip(186.0 + t * 67.0, 0, 255)
    new_b = np.clip(190.0 + t * 64.0, 0, 255)

    # Smooth feather only right against the black ink line (lum 28..46)
    blend = np.clip((lum - 28.0) / 18.0, 0.0, 1.0)
    out_r = r * (1.0 - blend) + new_r * blend
    out_g = g * (1.0 - blend) + new_g * blend
    out_b = b * (1.0 - blend) + new_b * blend

    top[:, :, 0] = np.where(ear_mask, np.round(out_r).astype(np.uint8), top[:, :, 0])
    top[:, :, 1] = np.where(ear_mask, np.round(out_g).astype(np.uint8), top[:, :, 1])
    top[:, :, 2] = np.where(ear_mask, np.round(out_b).astype(np.uint8), top[:, :, 2])
    arr[:top_h, :, :] = top
    return Image.fromarray(arr, mode="RGBA")


def main():
    raw = Path(r"C:\code\mouse-pet\raw_assets")
    s_idle = extract_8_sprites_smart(raw / "gemini_sheet_1_locomotion.jpg")
    s_react = extract_8_sprites_smart(raw / "gemini_sheet_2_reactions.jpg")
    s_walk = extract_8_sprites_smart(raw / "gemini_sheet_3_walk8.jpg")
    s_run = extract_8_sprites_smart(raw / "gemini_sheet_4_run8.jpg")
    s_dizzy_sleep = extract_8_sprites_smart(raw / "gemini_sheet_5_dizzy_sleep.jpg")
    s_specials = extract_8_sprites_smart(raw / "gemini_sheet_6_specials_v2.jpg")
    s_cotton = extract_8_sprites_smart(raw / "gemini_sheet_7_cotton8.jpg")

    # Lock consistent visual height across all 7 sheets!
    target_stand_h = 210.0
    scale_idle = target_stand_h / float(s_idle[0].height)
    scale_walk = target_stand_h / float(np.median([im.height for im in s_walk]))
    scale_run = (target_stand_h * 0.96) / float(np.median([im.height for im in s_run]))
    scale_react = (target_stand_h * 0.99) / float(s_react[1].height)
    scale_seated = (target_stand_h * 0.82) / float(np.median([im.height for im in s_dizzy_sleep]))
    scale_special = target_stand_h / float(s_specials[0].height)
    scale_cotton = target_stand_h / float(s_cotton[0].height)

    print(f"Scales -> idle:{scale_idle:.3f} walk:{scale_walk:.3f} run:{scale_run:.3f} react:{scale_react:.3f} seated:{scale_seated:.3f} special:{scale_special:.3f} cotton:{scale_cotton:.3f}")

    # Build geometrically TRUE 8-frame 360° turnaround (every 45°!):
    # 0° Front -> 45° Front-R -> 90° Side-R -> 135° Back-R -> 180° Full Back (candy left)
    # -> 225° Back-L (mirrored 135°) -> 270° Side-L (mirrored 90°) -> 315° Front-L smile (mirrored 45°/smile)
    def flip_x(im: Image.Image) -> Image.Image:
        return im.transpose(Image.Transpose.FLIP_LEFT_RIGHT)

    s_cotton_back_r = recolor_back_mouse_ears(s_cotton[3])
    s_cotton_back = recolor_back_mouse_ears(s_cotton[4])

    cotton_360 = [
        s_cotton[7],             # 0° Front ecstatic laughing twirl (arms open!)
        s_cotton[1],             # 45° Front-Right bright smile
        s_cotton[2],             # 90° Pure Side-Right
        s_cotton_back_r,         # 135° Back-Right (soft pearl-white mouse ear backs!)
        s_cotton_back,           # 180° Full Back (soft pearl-white mouse ear backs!)
        flip_x(s_cotton_back_r), # 225° Back-Left
        flip_x(s_cotton[2]),     # 270° Pure Side-Left
        flip_x(s_cotton[6]),     # 315° Front-Left happy curved eyes (^ ^)
    ]

    out_dir = Path(r"C:\code\mouse-pet\assets\skins\vikala_yukata")
    if out_dir.exists():
        shutil.rmtree(out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    # Extra vertical headroom (284px) so the chubby mouse on head & high pink cotton candy NEVER clip!
    out_w, out_h, anchor_x, foot_y = 310, 284, 160, 266

    # Subtle natural vertical gait bob on walk/run airborne & down frames so the cycle feels super alive!
    walk_bobs = [0, 2, 0, -3, 0, 2, 0, -3]
    run_bobs = [0, 3, -2, -7, 0, 3, -2, -7]

    clips_spec = {
        "wait":        ([(s_idle[0], scale_idle, 0)] * 4 + [(s_idle[1], scale_idle, 1), (s_idle[0], scale_idle, 0), (s_idle[0], scale_idle, 0), (s_idle[2], scale_idle, 0), (s_idle[2], scale_idle, 0), (s_idle[0], scale_idle, 0)], 4.0),
        "curious":     ([(s_idle[0], scale_idle, 0), (s_idle[2], scale_idle, 0), (s_idle[2], scale_idle, 0), (s_idle[2], scale_idle, 0), (s_idle[0], scale_idle, 0)], 4.5),
        "cheer_hop":   ([(s_idle[0], scale_idle, 0), (s_idle[3], scale_idle, -5), (s_idle[3], scale_idle, -3), (s_idle[0], scale_idle, 0)], 5.5),
        "walk":        ([(s_walk[i], scale_walk, walk_bobs[i]) for i in range(8)], 11.5),
        "run":         ([(s_run[i], scale_run, run_bobs[i]) for i in range(8)], 15.0),
        "jump_up":     ([(s_react[0], scale_react, -6)], 8.0),
        "jump_land":   ([(s_react[1], scale_react, 2)], 8.0),
        "happy_dance": ([(s_react[0], scale_react, -5), (s_idle[3], scale_idle, -3), (s_react[1], scale_react, 1), (s_react[0], scale_react, -5), (s_idle[3], scale_idle, -3), (s_react[1], scale_idle, 1)], 5.5),
        "grab":         ([(s_react[2], scale_react, 0), (s_react[3], scale_react, 0)], 7.5),
        "dizzy":        ([(s_dizzy_sleep[i], scale_seated, 0) for i in range(4)], 5.5),
        "sleep":        ([(s_dizzy_sleep[4], scale_seated, 0)], 1.0),
        # Right-Click Special: Summon official cheese-hugging chubby mouse -> lift -> place on head + overhead heart!
        "summon_mouse": ([
            (s_specials[0], scale_special, 0),
            (s_specials[0], scale_special, 0),
            (s_specials[1], scale_special, 0),
            (s_specials[1], scale_special, 0),
            (s_specials[2], scale_special, 0),
            (s_specials[3], scale_special, -2),
            (s_specials[2], scale_special, 0),
            (s_specials[3], scale_special, -2),
            (s_specials[2], scale_special, 0),
        ], 5.5),
        # Scroll-Wheel Special: True 8-frame 360° cotton-candy pirouette (45° per frame, foot-axis centered!)
        "cotton_spin":  ([(cotton_360[i], scale_cotton, -2 if i in (2, 3, 5, 6) else 0) for i in range(8)], 11.5),
    }

    meta = {
        "id": "vikala_yukata",
        "name": "祭夜的子神",
        "shortName": "祭夜的子神",
        "accentColor": "#EC5E8B",
        "cursorCoreColor": "#EC5C80",
        "cursorGlowColor": "#FFC676",
        "rightClickLabel": "比心",
        "wheelSpinLabel": "转圈",
        "canvasW": out_w,
        "canvasH": out_h,
        "originX": anchor_x,
        "originY": foot_y,
        "charHeight": int(round(target_stand_h)),
        "motions": {},
    }

    for name, (items, fps) in clips_spec.items():
        mdir = out_dir / name
        mdir.mkdir(parents=True, exist_ok=True)
        use_foot = (name == "cotton_spin")
        for idx, (sp, sc, bob) in enumerate(items):
            norm = place_head_locked(sp, sc, out_w=out_w, out_h=out_h, anchor_x=anchor_x, foot_y=foot_y, bob_offset_y=bob, use_foot_center_x=use_foot)
            norm.save(mdir / f"frame_{idx:03d}.png")
        meta["motions"][name] = {"frames": len(items), "fps": fps}

    # Save crisp 128x128 avatar icon for the skin switcher
    avatar_src = place_head_locked(s_idle[0], scale_idle, out_w=out_w, out_h=out_h, anchor_x=anchor_x, foot_y=foot_y)
    bbox = avatar_src.getbbox()
    if bbox:
        cropped = avatar_src.crop(bbox)
        side = max(cropped.width, cropped.height) + 12
        sq = Image.new("RGBA", (side, side), (0, 0, 0, 0))
        sq.paste(cropped, ((side - cropped.width) // 2, (side - cropped.height) // 2), cropped)
        sq.resize((128, 128), Image.Resampling.LANCZOS).save(out_dir / "icon.png")

    (out_dir / "skin.json").write_text(json.dumps(meta, indent=2, ensure_ascii=False), encoding="utf-8")

    # Build crisp QA contact sheet for the 8 Walk + 8 Run frames with vertical head-axis alignment guide!
    preview_frames = (
        [(f"walk_{i+1}", place_head_locked(s_walk[i], scale_walk, out_w, out_h, anchor_x, foot_y, walk_bobs[i])) for i in range(8)]
        + [(f"run_{i+1}", place_head_locked(s_run[i], scale_run, out_w, out_h, anchor_x, foot_y, run_bobs[i])) for i in range(8)]
    )
    cols, rows, cw, ch, pad = 4, 4, 220, 194, 8
    W, H = cols * cw + (cols + 1) * pad, rows * ch + (rows + 1) * pad
    sheet = Image.new("RGBA", (W, H), (34, 36, 46, 255))
    draw = ImageDraw.Draw(sheet)
    for i, (lbl, im) in enumerate(preview_frames):
        r, c = i // cols, i % cols
        ox, oy = pad + c * (cw + pad), pad + r * (ch + pad)
        draw.rectangle([ox, oy, ox + cw - 1, oy + ch - 1], fill=(48, 46, 62, 255), outline=(112, 98, 78, 255))
        # Cyan vertical head-axis guide + red foot baseline guide
        hx = ox + int(anchor_x * (cw / out_w))
        by = oy + int(foot_y * (ch / out_h))
        draw.line([(hx, oy + 24), (hx, oy + ch - 4)], fill=(80, 220, 255, 110), width=1)
        draw.line([(ox + 6, by), (ox + cw - 6, by)], fill=(255, 100, 128, 160), width=1)
        sheet.alpha_composite(im.resize((cw, ch), Image.Resampling.LANCZOS), (ox, oy))
        draw.rectangle([ox + 4, oy + 4, ox + 96, oy + 22], fill=(18, 16, 26, 215))
        draw.text((ox + 8, oy + 6), lbl, fill=(250, 222, 138, 255))

    preview_out = Path(r"C:\code\mouse-pet\assets\walk_run_16_preview.png")
    sheet.convert("RGB").save(preview_out, quality=95)

    # Also build QA preview for the new 4-frame Dizzy + 4-frame Sleep set!
    ds_frames = (
        [(f"dizzy_{i+1}", place_head_locked(s_dizzy_sleep[i], scale_seated, out_w, out_h, anchor_x, foot_y, 0)) for i in range(4)]
        + [(f"sleep_{i+1}", place_head_locked(s_dizzy_sleep[4 + i], scale_seated, out_w, out_h, anchor_x, foot_y, 0)) for i in range(4)]
    )
    cols2, rows2 = 4, 2
    W2, H2 = cols2 * cw + (cols2 + 1) * pad, rows2 * ch + (rows2 + 1) * pad
    ds_sheet = Image.new("RGBA", (W2, H2), (34, 36, 46, 255))
    ds_draw = ImageDraw.Draw(ds_sheet)
    for i, (lbl, im) in enumerate(ds_frames):
        r, c = i // cols2, i % cols2
        ox, oy = pad + c * (cw + pad), pad + r * (ch + pad)
        ds_draw.rectangle([ox, oy, ox + cw - 1, oy + ch - 1], fill=(48, 46, 62, 255), outline=(112, 98, 78, 255))
        hx = ox + int(anchor_x * (cw / out_w))
        by = oy + int(foot_y * (ch / out_h))
        ds_draw.line([(hx, oy + 24), (hx, oy + ch - 4)], fill=(80, 220, 255, 110), width=1)
        ds_draw.line([(ox + 6, by), (ox + cw - 6, by)], fill=(255, 100, 128, 160), width=1)
        ds_sheet.alpha_composite(im.resize((cw, ch), Image.Resampling.LANCZOS), (ox, oy))
        ds_draw.rectangle([ox + 4, oy + 4, ox + 98, oy + 22], fill=(18, 16, 26, 215))
        ds_draw.text((ox + 8, oy + 6), lbl, fill=(250, 222, 138, 255))
    ds_out = Path(r"C:\code\mouse-pet\assets\dizzy_sleep_8_preview.png")
    ds_sheet.convert("RGB").save(ds_out, quality=95)

    # Preview the true 8-frame 360° cotton-candy turnaround (every 45° around foot spine axis)!
    sp_labels = [
        "0° Front", "45° Front-R", "90° Side-R", "135° Back-R",
        "180° Back", "225° Back-L", "270° Side-L", "315° Front-L",
    ]
    sp_frames = [place_head_locked(cotton_360[i], scale_cotton, out_w, out_h, anchor_x, foot_y, 0, use_foot_center_x=True) for i in range(8)]
    sp_sheet = Image.new("RGBA", (W2, H2), (34, 36, 46, 255))
    sp_draw = ImageDraw.Draw(sp_sheet)
    for i, (lbl, im) in enumerate(zip(sp_labels, sp_frames)):
        r, c = i // cols2, i % cols2
        ox, oy = pad + c * (cw + pad), pad + r * (ch + pad)
        sp_draw.rectangle([ox, oy, ox + cw - 1, oy + ch - 1], fill=(48, 46, 62, 255), outline=(112, 98, 78, 255))
        hx = ox + int(anchor_x * (cw / out_w))
        by = oy + int(foot_y * (ch / out_h))
        sp_draw.line([(hx, oy + 24), (hx, oy + ch - 4)], fill=(80, 220, 255, 110), width=1)
        sp_draw.line([(ox + 6, by), (ox + cw - 6, by)], fill=(255, 100, 128, 160), width=1)
        sp_sheet.alpha_composite(im.resize((cw, ch), Image.Resampling.LANCZOS), (ox, oy))
        sp_draw.rectangle([ox + 4, oy + 4, ox + 126, oy + 22], fill=(18, 16, 26, 215))
        sp_draw.text((ox + 8, oy + 6), lbl, fill=(250, 222, 138, 255))
    sp_out = Path(r"C:\code\mouse-pet\assets\cotton_360_8_preview.png")
    sp_sheet.convert("RGB").save(sp_out, quality=95)
    print(f"All 44 custom frames packed! Cotton 360 preview: {sp_out}")


if __name__ == "__main__":
    main()
