"""
Makes one printable page of ArUco markers in a range of exact physical sizes (default
3 mm to 15 mm), each with a different ID and a label. 
Used to test how small the markers can be.
"""
import argparse

import cv2
import numpy as np

DICTIONARY = cv2.aruco.getPredefinedDictionary(cv2.aruco.DICT_4X4_50)
PAGE_MM = (215.9, 279.4)   # US Letter, width x height
MARGIN_MM = 15.0
CELLS = 6                  # a 4x4 marker is 6x6 cells including its black border


# convert millimeters to pixels at the given print dpi (25.4 mm per inch).
def mm_to_px(mm, dpi):
    return int(round(mm / 25.4 * dpi))

# marker image whose side is a whole number of cells, so edges print crisp. returns (image, actual_mm).
def make_marker(marker_id, target_mm, dpi):

    # round the side to a multiple of 6 px (at least 6) so every cell is the same whole number of pixels.
    px = max(CELLS, CELLS * round(mm_to_px(target_mm, dpi) / CELLS))
    try:
        img = cv2.aruco.generateImageMarker(DICTIONARY, marker_id, px)
    except AttributeError:
        img = cv2.aruco.drawMarker(DICTIONARY, marker_id, px)
    return img, px / dpi * 25.4  # size after rounding, converted back to mm


# build the page: scale bar on top, then a grid of labeled markers, saved as a png.
def main():
    # command-line options: which sizes, print resolution, output file.
    parser = argparse.ArgumentParser()
    parser.add_argument("--sizes", type=float, nargs="+",
                        default=[3, 4, 5, 6, 8, 10, 15], help="target marker sizes in mm")
    parser.add_argument("--dpi", type=int, default=600)
    parser.add_argument("--out", default="marker_size_ladder.png")
    args = parser.parse_args()

    dpi = args.dpi
    page_w, page_h = mm_to_px(PAGE_MM[0], dpi), mm_to_px(PAGE_MM[1], dpi)
    page = np.full((page_h, page_w), 255, np.uint8)  # blank white grayscale page

    # scale-check bar: 50 mm, with end ticks
    y = mm_to_px(10, dpi)
    x0 = mm_to_px(MARGIN_MM, dpi)
    x1 = x0 + mm_to_px(50, dpi)
    thick = max(2, dpi // 150)  # line thickness grows with dpi so it looks the same printed
    cv2.line(page, (x0, y), (x1, y), 0, thick)
    for x in (x0, x1):
        cv2.line(page, (x, y - mm_to_px(2, dpi)), (x, y + mm_to_px(2, dpi)), 0, thick)
    cv2.putText(page, "50 mm", (x1 + mm_to_px(4, dpi), y + mm_to_px(1.2, dpi)),
                cv2.FONT_HERSHEY_SIMPLEX, dpi / 250, 0, thick)

    # grid of markers: every cell fits the largest marker plus room for padding and its label.
    cell_mm = max(args.sizes) + 25
    cell = mm_to_px(cell_mm, dpi)
    cols = int((page_w - 2 * x0) // cell)  # columns between the side margins (x0 = margin)
    top = mm_to_px(25, dpi)  # grid starts below the scale bar
    rows_available = (page_h - top - x0) // cell  # rows down to the bottom margin
    if cols < 1 or len(args.sizes) > cols * rows_available:
        raise SystemExit("These sizes don't fit on one Letter page. Use fewer or smaller sizes.")

    print("ID -> actual printed size:")
    # each size gets its own id (0, 1, 2...), placed left to right, top to bottom.
    for i, target in enumerate(args.sizes):
        img, actual_mm = make_marker(i, target, dpi)
        r, c = divmod(i, cols)  # row and column for this marker
        ox = x0 + c * cell + mm_to_px(6, dpi)
        oy = top + r * cell + mm_to_px(6, dpi)
        page[oy:oy + img.shape[0], ox:ox + img.shape[1]] = img  # paste the marker onto the page

        # label under the marker with its actual printed size.
        label = f"ID {i}: {actual_mm:.1f} mm"
        ty = oy + img.shape[0] + mm_to_px(7, dpi)
        cv2.putText(page, label, (ox, ty), cv2.FONT_HERSHEY_SIMPLEX, dpi / 400, 0, thick)
        print(f"  {i} -> {actual_mm:.2f} mm")

    # save with pillow so the png stores its dpi (helps it print at true size). fall back to opencv.
    try:
        from PIL import Image
        Image.fromarray(page).save(args.out, dpi=(dpi, dpi))
    except ImportError:
        cv2.imwrite(args.out, page)
        print("(Pillow not installed: the PNG has no DPI info. Print at 100% and check the scale bar.)")
    print(f"\nWrote {args.out} at {dpi} dpi. Print at 100% scale, then measure the 50 mm bar.")


if __name__ == "__main__":
    main()
