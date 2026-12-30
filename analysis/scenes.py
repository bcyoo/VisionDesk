"""Generate four fictional lanes and extract motion inside a per-camera polygon."""
from pathlib import Path
import json
import sys
import cv2
import numpy as np

WIDTH, HEIGHT, COUNT = 432, 198, 100
COLORS = [(199, 232, 55), (62, 177, 254), (254, 187, 83), (232, 151, 200)]


def scene(cam, tick):
    image = np.full((HEIGHT, WIDTH, 3), (39, 32, 22), np.uint8)
    tint = COLORS[cam]
    for x in range(10, WIDTH, 47):
        cv2.rectangle(image, (x, 7), (x + 37, 33), (65, 53, 39), -1)
        cv2.rectangle(image, (x, 7), (x + 37, 33), (90, 73, 58), 1)
        for j in range(x+4, x+35, 5):
            cv2.line(image, (j, 10), (j, 31), (80, 66, 49))
        cv2.rectangle(image, (x-7, 173), (x+30, 191), (62, 50, 40), -1)
    cv2.rectangle(image, (0, 49), (432, 158), (56, 44, 33), -1)
    for y in [48, 158]:
        cv2.line(image, (0,y), (431,y), (118, 103, 81), 2)
    for j in range(0, WIDTH, 35):
        cv2.line(image, (j,104), (j+16,104), (137, 124, 100), 2)
    for y in range(54, 152, 11):
        cv2.line(image, (322,y), (346,y), (94, 84, 67), 5)
    cv2.putText(image, "BAY %02d" % (cam+1), (16, 144),
                cv2.FONT_HERSHEY_DUPLEX, .58, (108, 94, 76), 1, cv2.LINE_AA)
    left = 133 + 12*cam
    polygon = np.int32([[left,54], [left+102,54], [left+80,147], [left-22,147]])
    x = -62 + ((tick*6 + [0, 126, 307, 520][cam]) % 600)
    y = 77 if cam % 2 == 0 else 128
    cv2.rectangle(image,(x-7,y-10),(x+54,y+17),(29,23,18),-1)
    cv2.rectangle(image,(x,y-13),(x+41,y+13),tint,-1)
    cv2.rectangle(image,(x+44,y-10),(x+58,y+10),(209,218,225),-1)
    cv2.rectangle(image,(x+53,y-8),(x+55,y+8),(88,75,61),-1)
    for j in range(3,40,4):
        cv2.line(image,(x+j,y-11),(x+j,y+11),tuple(int(v*.77) for v in tint))
    return image, polygon


def detect(a,b,c,polygon):
    mask = np.zeros_like(b)
    cv2.fillPoly(mask,[polygon],255)
    first = cv2.absdiff(a,b)
    last = cv2.absdiff(b,c)
    shared = cv2.bitwise_and(cv2.inRange(first,23,255),cv2.inRange(last,23,255))
    # Solid moving edges can be disjoint between two differences. Dilate only
    # within a bounded neighborhood before testing persistence.
    near = cv2.dilate(cv2.inRange(last,23,255),np.ones((3,15),np.uint8))
    persist = shared | (near & cv2.inRange(first,23,255))
    clean = cv2.morphologyEx(persist & mask,cv2.MORPH_OPEN,np.ones((3,3),np.uint8))
    return cv2.countNonZero(clean)>55


def generate(folder):
    folder.mkdir(parents=True, exist_ok=True)
    motion = []
    for cam in range(4):
        samples = [scene(cam,t) for t in range(COUNT)]
        gray = [cv2.cvtColor(img,cv2.COLOR_BGR2GRAY) for img,_ in samples]
        flags = []
        for i,(img,poly) in enumerate(samples):
            active = 0 < i < COUNT-1 and detect(gray[i-1],gray[i],gray[i+1],poly)
            flags.append(active)
            color = (85,185,255) if active else (158,158,97)
            tinted = img.copy()
            cv2.fillPoly(tinted,[poly],color)
            cv2.addWeighted(tinted,.14,img,.86,0,img)
            cv2.polylines(img,[poly],True,color,2,cv2.LINE_AA)
            cv2.putText(img,"MOTION" if active else "ROI", (poly[0][0],45),
                        cv2.FONT_HERSHEY_SIMPLEX, .43,color,1,cv2.LINE_AA)
            ok, data = cv2.imencode(".jpg",img,[cv2.IMWRITE_JPEG_QUALITY,88])
            if not ok:
                raise RuntimeError("JPEG")
            (folder/f"{cam}-{i}.jpg").write_bytes(data.tobytes())
        assert any(flags) and not all(flags)
        assert not detect(gray[0],gray[0],gray[0],samples[0][1])
        motion.append(flags)
    (folder/"events.json").write_text(json.dumps(motion),encoding="utf-8")
    print("OpenCV motion frames per camera",list(map(sum,motion)))


if __name__ == "__main__":
    generate(Path(sys.argv[1]))
