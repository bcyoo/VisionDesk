"""Binary stdin: signed UTC milliseconds + one 432 x 198 grayscale plane."""
import sys
import struct
import json
from collections import deque
import numpy as np
import cv2
from scenes import detect, scene, WIDTH, HEIGHT


class Motion:
    def __init__(self, polygon):
        self.poly = np.array(polygon, np.int32)
        if not 3 <= len(self.poly) <= 32 or self.poly.shape[1] != 2 or abs(cv2.contourArea(self.poly)) < 8:
            raise ValueError("invalid polygon")
        self.frames = deque(maxlen=3)
        self.last = -1
        self.active = False

    def step(self, stamp, gray):
        if not 0 < stamp - self.last <= 500:
            self.frames.clear()
            self.active = False
        self.frames.append((stamp, gray))
        self.last = stamp
        if len(self.frames) < 3:
            return 0
        moving = detect(*(v[1] for v in self.frames), self.poly)
        if moving == self.active:
            return 0
        self.active = moving
        # +1 avoids the signed-zero ambiguity at the first sample.
        return (self.frames[1][0] + 1) * (1 if moving else -1)


def test():
    test = Motion(scene(0, 0)[1])
    empty = Motion([[5, 5], [60, 5], [60, 30], [5, 30]])
    edges = []
    for i in range(100):
        image = cv2.cvtColor(scene(0, i)[0], cv2.COLOR_BGR2GRAY)
        assert empty.step(i * 100, image) == 0
        value = test.step(i * 100, image)
        if value:
            edges.append(value)
    assert len(edges) == 2 and edges[0] == 2301 and edges[1] < 0, edges
    assert test.step(100, image) == 0 and test.step(800, image) == 0
    print("PASS  three frames, outside ROI, edge timestamps, seek reset", edges)


if __name__ == "__main__":
    if sys.argv[1] == "--test":
        test()
    else:
        motion = Motion(json.loads(sys.argv[1]))
        while header := sys.stdin.buffer.read(8):
            plane = sys.stdin.buffer.read(WIDTH * HEIGHT)
            if len(plane) != WIDTH * HEIGHT:
                break
            print(motion.step(struct.unpack("<q", header)[0],
                              np.frombuffer(plane, np.uint8).reshape(HEIGHT, WIDTH)), flush=True)
