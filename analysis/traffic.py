"""Procedural, non-identifying test data. Boxes are (cx, cy, width, height)."""
import cv2
import numpy as np

W, H, S = 192, 96, 8
NAMES = ("car", "plate", "person")
BASE = np.float32([[54, 28], [34, 12], [10, 22]])


def glyph(digit):
    patch = np.full((10, 8), 245, np.uint8)
    cv2.putText(patch, digit, (0, 8), cv2.FONT_HERSHEY_SIMPLEX, .38, 9, 1)
    return patch


def traffic(rng, tick=None):
    image = np.full((H, W, 3), rng.integers(27, 56), np.uint8)
    image[:19] += 26
    image[77:] += 26
    for y in range(21, 76, 7):
        image[y:y+3, 142:166] += 61
    for x in range(0, W, 22):
        image[46:48, x:x+13] += 68
    boxes = {}
    code = "".join(map(str, rng.integers(10, size=4))) if tick is None else "4702"
    if tick is not None or rng.random() > .12:
        cx = int(rng.integers(31, W-30)) if tick is None else min(150, 32+tick*3)
        cy = int(rng.integers(23, H-21)) if tick is None else 59
        hw = int(rng.integers(24, 30)) if tick is None else 27
        cv2.rectangle(image, (cx-hw, cy-14), (cx+hw-1, cy+13), (178, 161, 46), -1)
        cv2.rectangle(image, (cx-hw+5, cy-12), (cx+hw-5, cy-6), (75, 62, 37), -1)
        for dx in [-hw+1, hw-6]:
            image[cy:cy+7, cx+dx:cx+dx+5] = (64, 81, 238)
        image[cy-3:cy+9, cx-17:cx+17] = 245
        for i, d in enumerate(code):
            x = cx-16+i*8
            image[cy-2:cy+8, x:x+8] = glyph(d)[:, :, None]
        boxes[0], boxes[1] = (cx, cy, 2*hw, 28), (cx, cy+3, 34, 12)
    if tick is not None or rng.random() > .12:
        cx = int(rng.integers(7, W-7)) if tick is None else 36
        cy = int(rng.integers(12, H-12)) if tick is None else min(83, 12+tick)
        if 0 in boxes and abs(cx-boxes[0][0]) < 39 and abs(cy-boxes[0][1]) < 28:
            cx = 15 if boxes[0][0] > W/2 else W-15
        cv2.circle(image, (cx, cy-8), 3, (81, 189, 248), -1)
        image[cy-5:cy+5, cx-5:cx+5] = (64, 169, 249)
        for dx in [-4, 1]:
            image[cy+5:cy+11, cx+dx:cx+dx+3] = (198, 119, 83)
        boxes[2] = (cx, cy, 10, 22)
    noise = rng.integers(-6, 7, image.shape, dtype=np.int16)
    return (image + noise).clip(0, 255).astype(np.uint8), boxes, code
