"""CPU inference, per-class NMS, track association, recognition and review candidates."""
import json
from pathlib import Path
from collections import Counter
import sys
import time
import cv2
import numpy as np
import onnxruntime as ort
from traffic import traffic, glyph, NAMES, S, W, H, BASE


def iou(a, b):
    d = np.maximum(0, np.minimum(a[:2]+a[2:]/2, b[:2]+b[2:]/2) -
                   np.maximum(a[:2]-a[2:]/2, b[:2]-b[2:]/2))
    return d.prod() / (a[2:].prod()+b[2:].prod()-d.prod())


class Detector:
    def __init__(self, model):
        cfg = ort.SessionOptions()
        cfg.intra_op_num_threads = 2
        self.session = ort.InferenceSession(str(model), cfg, providers=["CPUExecutionProvider"])

    def __call__(self, image):
        x = np.ascontiguousarray(image.transpose(2, 0, 1)[None], np.float32) / 255
        pred = self.session.run(None, {"bgr": x})[0].reshape(3, 5, H//S, W//S)
        detections = []
        for cls, head in enumerate(pred):
            score = 1 / (1 + np.exp(-head[0].clip(-40, 40)))
            accepted = []
            for y, x in sorted(zip(*np.where(score > .25)), key=lambda p: -score[p]):
                center = (np.array([x, y]) + head[1:3, y, x]) * S
                dims = BASE[cls] * (1+head[3:5, y, x]).clip(.6, 1.4)
                box = np.r_[center, dims]
                if not any(iou(box, other) > .35 for other in accepted):
                    detections.append((cls, float(score[y, x]), box))
                    accepted.append(box)
        return detections


variants = np.array([[glyph(str(i)), cv2.GaussianBlur(glyph(str(i)), (3, 3), 1)]
                    for i in range(10)], dtype=np.float32)
templates = variants - variants.mean(axis=(2, 3), keepdims=True)
templates /= np.linalg.norm(templates, axis=(2, 3), keepdims=True).clip(1)


def read_plate(image, box):
    # Rectify a small localization error in the detector crop, then decode four glyphs.
    x, y, w, h = np.rint(box).astype(int)
    clip = image[max(0, y-h//2-4):y+h//2+5, max(0, x-w//2-5):x+w//2+6]
    if not clip.size:
        return ""
    gray = cv2.cvtColor(clip, cv2.COLOR_BGR2GRAY)
    bright = np.percentile(gray, 95)
    shapes, _ = cv2.findContours((gray > bright * .76).astype(np.uint8), cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    if not shapes:
        return ""
    left, top, width, height = cv2.boundingRect(max(shapes, key=cv2.contourArea))
    if width < 30 or height < 10:
        return ""
    digits = cv2.resize(gray[top:top+height, left:left+width], (34, 12))[1:-1, 1:-1]
    # Compare normalized intensity patterns against both clear and blurred glyphs.
    result = []
    for p in np.hsplit(digits, 4):
        p = p.astype(np.float32)-p.mean()
        scores = (p * templates).sum(axis=(2, 3)).max(axis=1)/max(1., np.linalg.norm(p))
        if scores.max() < .55:
            return ""
        result.append(str(np.argmax(scores)))
    return "".join(result)


def evaluate(detector, count=200, stress=False):
    rng = np.random.default_rng(9621)
    totals = np.zeros((3, 3), dtype=int)
    truth = Counter()
    ranked = [[] for _ in NAMES]
    ocr = []
    millis = []
    for _ in range(count):
        image, objects, code = traffic(rng)
        if stress:
            image = cv2.convertScaleAbs(cv2.GaussianBlur(image, (3, 3), 1), alpha=.8)
        start = time.perf_counter()
        found = detector(image)
        millis.append((time.perf_counter()-start)*1000)
        truth.update(objects.keys())
        used = set()
        for c, score, box in found:
            ok = c in objects and c not in used and iou(box, np.asarray(objects[c], float)) >= .5
            ranked[c].append((score, ok))
            if not ok:
                totals[c, 1] += 1
                continue
            used.add(c)
            totals[c, 0] += 1
            if c == 1:
                ocr.append(read_plate(image, box) == code)
        for c in set(objects)-used:
            totals[c, 2] += 1
    aps = []
    for c, rows in enumerate(ranked):
        correct = np.cumsum([int(v) for _, v in sorted(rows, reverse=True)])
        precision = correct / np.arange(1, len(correct)+1)
        recall = correct / max(1, truth[c])
        aps.append(round(np.mean([precision[recall >= r].max(initial=0) for r in np.linspace(0, 1, 101)]), 5))
    result = dict(stress=stress, seed=9621, frames=count, tp_fp_fn=dict(zip(NAMES, totals.tolist())),
                  ap50=aps, map50=round(float(np.mean(aps)), 5), exact=sum(ocr), plates=truth[1],
                  p95_ms=round(float(np.percentile(millis, 95)), 3), fps=round(count*1000/sum(millis), 1))
    print(json.dumps(result))
    return result


class Tracks:
    """Greedy IoU matching. Lower confidence detections can only continue an existing track."""
    def __init__(self):
        self.active = {}
        self.seq = 0

    def step(self, tick, detections):
        self.active = {k: v for k, v in self.active.items() if tick-v[2] <= 4}
        available = set(self.active)
        result = []
        for cls, score, box in sorted(detections, key=lambda v: -v[1]):
            overlap, key = max(((iou(box, self.active[k][1]), k) for k in available
                                if self.active[k][0] == cls), default=(0, 0))
            if overlap >= .25:
                available.remove(key)
            elif score >= .55:
                self.seq += 1
                key = self.seq
            else:
                continue
            self.active[key] = (cls, box, tick)
            result.append((key, cls, box))
        return result


def demo(detector, path):
    rng = np.random.default_rng(5039)
    paths = Tracks()
    events, frames, seen, origins, dwell = [], [], set(), set(), {}
    road = np.int32([[0, 19], [191, 19], [191, 76], [0, 76]])
    crossing = np.int32([[142, 19], [166, 19], [166, 76], [142, 76]])
    parking = np.int32([[114, 40], [191, 40], [191, 76], [114, 76]])
    ids = [set() for _ in NAMES]
    def emit(kind, info):
        if (key, kind) not in seen:
            seen.add((key, kind))
            events.append(dict(camera=0, kind=kind, stamp=tick*100, detail=f"#{key} {info}"))
    for tick in range(100):
        raw, _, _ = traffic(rng, tick)
        objects = paths.step(tick, detector(raw))
        image = cv2.resize(raw, (W*4, H*4), interpolation=cv2.INTER_NEAREST)
        for poly in [road, crossing, parking]:
            cv2.polylines(image, [poly*4], True, (136, 124, 98), 1)
        for key, c, box in objects:
            ids[c].add(key)
            point = tuple(map(float, box[:2]))
            def inside(poly):
                return cv2.pointPolygonTest(poly, point, False) >= 0
            name = f"{NAMES[c]} {key}"
            if c == 2:
                if point[1] < 19:
                    origins.add(key)
                if inside(road) and inside(crossing):
                    origins.discard(key)
                if key in origins and point[1] > 76:
                    emit("crossing", "review")
            if c == 0:
                start, previous = dwell.get(key, (tick, box[:2]))
                if not inside(parking) or np.linalg.norm(previous-box[:2]) > 3:
                    start, previous = tick, box[:2]
                dwell[key] = (start, previous)
                if inside(parking) and tick-start >= 20:
                    emit("parking", "2 s")
            if c == 1:
                value = read_plate(raw, box)
                if value:
                    emit("plate", value)
                    name = value
            a = np.rint((box[:2]-box[2:]/2)*4).astype(int)
            b = np.rint((box[:2]+box[2:]/2)*4).astype(int)
            color = [(115, 239, 168), (90, 215, 251), (232, 200, 100)][c]
            cv2.rectangle(image, a, b, color, 2)
            cv2.putText(image, name, (a[0], min(H*4-5, b[1]+18) if c == 1 else max(17, a[1]-7)),
                        cv2.FONT_HERSHEY_SIMPLEX, .54, color, 1, cv2.LINE_AA)
        canvas = cv2.copyMakeBorder(image, 0, 32, 0, 0, cv2.BORDER_CONSTANT, value=(34, 25, 19))
        text = "  /  ".join(e["kind"] + " " + e["detail"] for e in events)
        cv2.putText(canvas, f"{tick/10:.1f}s    {text}", (10, 406), cv2.FONT_HERSHEY_SIMPLEX, .5,
                    (200, 225, 235), 1, cv2.LINE_AA)
        frames.append(canvas)
    print(events, ids)
    path.mkdir(parents=True, exist_ok=True)
    (path/"events.json").write_text(json.dumps(events), encoding="utf-8")
    for i, frame in enumerate(frames):
        ok, data = cv2.imencode(".jpg", frame, [cv2.IMWRITE_JPEG_QUALITY, 90])
        if not ok:
            raise RuntimeError("encoding")
        (path/f"{i:03}.jpg").write_bytes(data.tobytes())
    return events, ids


if __name__ == "__main__":
    engine = Detector(Path(sys.argv[1]))
    stats = evaluate(engine)
    evaluate(engine, stress=True)
    case, tracks = demo(engine, Path(sys.argv[2]))
    if stats["map50"] < .85 or stats["exact"] < .8*stats["plates"]:
        raise RuntimeError("regression in held-out set")
    assert len(case) == 3 and set(e["kind"] for e in case) == {"plate","parking","crossing"}
    assert any("4702" in e["detail"] for e in case)
    assert all(len(s) == 1 for s in tracks)
