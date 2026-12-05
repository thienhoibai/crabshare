"""Verify steady yellow illumination from fixed white rails.

Uses linear sensor-normalized R/B ratios (undoing ISP ColourGains) so classification
stays invariant whether AWB is locked or shifts with different crabs in the tray.
"""
from statistics import median


# Normalized coordinates in the full IMX219 4:3 frame, excluding the glare in the
# middle of the top rail. "top" is primary (away from claws); "right" cross-checks.
RAILS = {"top": (.30, .045, .38, .088), "right": (.716, .33, .732, .38)}
FIXED_AWB_GAINS = (1.6, 1.5)

# Linear pre-AWB R/B decision bands with wide safety margins:
# Measured across empty-tray & crab-in-tray captures:
#   purple: 0.00 - 0.09 | white: 0.51 - 1.35 | yellow: 2.03 - 3.84
PURPLE_MAX_RB = 0.25
WHITE_MIN_RB = 0.30
WHITE_MAX_RB = 1.55
YELLOW_MIN_RB = 1.85
SINGLE_RAIL_YELLOW_MIN_RB = 2.10
SINGLE_RAIL_MIN_SUPPORT = 0.70
DUAL_RAIL_MIN_SUPPORT = 0.60


def _extract_gains(actual):
    if isinstance(actual, dict):
        gains = actual.get("ColourGains")
        if isinstance(gains, (list, tuple)) and len(gains) == 2:
            rg, bg = gains
            if (not isinstance(rg, bool) and not isinstance(bg, bool)
                    and isinstance(rg, (int, float)) and isinstance(bg, (int, float))
                    and rg > 0 and bg > 0):
                return float(rg), float(bg)
    return FIXED_AWB_GAINS


def _pixel_metrics(rgb, gains):
    rg, bg = gains
    r_lin = (rgb[0] / 255.0) ** 2.2
    g_lin = (rgb[1] / 255.0) ** 2.2
    b_lin = (rgb[2] / 255.0) ** 2.2
    r_raw = r_lin / rg
    g_raw = g_lin
    b_raw = b_lin / bg
    rb = r_raw / max(b_raw, 1e-6)
    return rb, r_raw, g_raw, b_raw


def _classify_metrics(rb, r_raw, g_raw, b_raw, *, yellow_min_rb=YELLOW_MIN_RB):
    if rb <= PURPLE_MAX_RB and b_raw > g_raw:
        return "purple"
    if WHITE_MIN_RB <= rb <= WHITE_MAX_RB:
        return "white"
    if rb >= yellow_min_rb and g_raw < 0.14 * r_raw:
        return "red"
    if rb >= yellow_min_rb:
        return "yellow"
    return None


def read_rail(image, region, gains):
    width, height = image.size
    x0, y0, x1, y1 = (round(fraction * size)
                      for fraction, size in zip(region, (width, height, width, height)))
    patch = image.crop((x0, y0, x1, y1))
    pixels = list(patch.getdata())
    valid = [rgb for rgb in pixels if sum(rgb) >= 66 and min(rgb) < 245]
    if not valid or len(valid) < .75 * len(pixels):
        return {"reason": "dark_or_glare"}
    rgb = tuple(round(median(channel)) for channel in zip(*valid))
    rb, r_raw, g_raw, b_raw = _pixel_metrics(rgb, gains)
    colour = _classify_metrics(rb, r_raw, g_raw, b_raw)
    support = 0.0
    if colour is not None:
        matched = sum(_classify_metrics(*_pixel_metrics(px, gains)) == colour for px in valid)
        support = matched / len(valid)
    return {
        "rgb": rgb,
        "rb": round(rb, 3),
        "colour": colour,
        "support": round(support, 3),
    }


def read_soi_colour(path, actual=None):
    try:
        from PIL import Image
    except ImportError as exc:
        raise RuntimeError("Pi thiếu Pillow để kiểm tra màu đèn soi.") from exc
    gains = _extract_gains(actual)
    with Image.open(path) as jpeg:
        width, height = jpeg.size
        if width < 640 or height < 480 or abs(width / height - 4 / 3) > .025:
            return {"colour": None, "reason": "unexpected_frame"}
        jpeg.draft("RGB", (820, 616))
        image = jpeg.convert("RGB")
        readings = {name: read_rail(image, region, gains) for name, region in RAILS.items()}

    result = {
        "colour": None,
        "rails": readings,
        "gains_used": [round(gains[0], 3), round(gains[1], 3)],
        "method": "de_awb_rb",
    }
    valid_rails = {name: rail for name, rail in readings.items() if "rgb" in rail}
    if not valid_rails:
        result["reason"] = "no_valid_rail"
        return result

    if len(valid_rails) == 2:
        colours = {rail["colour"] for rail in valid_rails.values()}
        if len(colours) == 1:
            candidate = next(iter(colours))
            if candidate is not None and all(rail["support"] >= DUAL_RAIL_MIN_SUPPORT for rail in valid_rails.values()):
                result["colour"] = candidate
                return result
        # If one rail is inconclusive (borderline) while primary "top" rail is strongly
        # classified, never override an explicit conflict between two different colours.
        explicit = {rail["colour"] for rail in valid_rails.values() if rail["colour"] is not None}
        if len(explicit) > 1:
            result["reason"] = "rail_conflict"
            return result
        if len(explicit) == 1:
            primary = valid_rails.get("top")
            if (primary and primary["colour"] is not None
                    and primary["support"] >= SINGLE_RAIL_MIN_SUPPORT
                    and (primary["colour"] != "yellow" or primary["rb"] >= SINGLE_RAIL_YELLOW_MIN_RB)):
                result["colour"] = primary["colour"]
                result["single_rail_fallback"] = "top"
                return result
        result["reason"] = "inconclusive"
        return result

    # Single valid rail fallback (e.g., crab claw shadows the right rail).
    name, rail = next(iter(valid_rails.items()))
    candidate = rail["colour"]
    if (candidate is not None and rail["support"] >= SINGLE_RAIL_MIN_SUPPORT
            and (candidate != "yellow" or rail["rb"] >= SINGLE_RAIL_YELLOW_MIN_RB)):
        result["colour"] = candidate
        result["single_rail_fallback"] = name
    else:
        result["reason"] = "single_rail_weak"
    return result
