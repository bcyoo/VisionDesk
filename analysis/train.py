"""Tiny one-stage YOLO-style grid detector trained without external weights."""
import sys
from pathlib import Path
import numpy as np
import torch
from torch import nn
from torch.nn import functional as F
import onnxruntime as ort
from traffic import traffic, W, H, S, BASE


def make_model():
    layers = []
    channels = 3
    for depth, stride in [(12, 2), (20, 2), (32, 2), (40, 1), (40, 1)]:
        layers += [nn.Conv2d(channels, depth, 3, stride, 1, bias=False),
                   nn.BatchNorm2d(depth), nn.LeakyReLU(.1)]
        channels = depth
    layers.append(nn.Conv2d(channels, 15, 1))
    return nn.Sequential(*layers)


def train(path, count=480, size=12):
    torch.set_num_threads(4)
    torch.manual_seed(761)
    rng = np.random.default_rng(761)
    net = make_model()
    optimizer = torch.optim.AdamW(net.parameters(), lr=.004)
    images = np.empty((size, H, W, 3), np.uint8)
    labels = np.zeros((size, 3, 5, H//S, W//S), np.float32)
    for step in range(count):
        if step == 360:
            optimizer.param_groups[0]["lr"] = .001
        labels.fill(0)
        for b in range(size):
            images[b], boxes, _ = traffic(rng)
            for cls, (x, y, w, h) in boxes.items():
                labels[b, cls, :, y//S, x//S] = (1., x % S / S, y % S / S,
                    w / BASE[cls, 0] - 1, h / BASE[cls, 1] - 1)
        batch = torch.from_numpy(images).permute(0, 3, 1, 2).float() / 255
        target = torch.from_numpy(labels)
        pred = net(batch).view_as(target)
        positive = target[:, :, 0]
        logits = pred[:, :, 0]
        obj = F.binary_cross_entropy_with_logits(logits, positive, reduction="none")
        box = ((pred[:, :, 1:] - target[:, :, 1:])**2).sum(2)
        loss = (obj * (1+positive*28) + 12*box*positive).sum() / (size * 3)
        optimizer.zero_grad(set_to_none=True)
        loss.backward()
        optimizer.step()
        if step % 100 == 0:
            print("batch", step, "loss", round(loss.item(), 4), flush=True)
    net.eval()
    path.parent.mkdir(parents=True, exist_ok=True)
    image = batch[:1].contiguous()
    torch.onnx.export(net, image, path.as_posix(), input_names=["bgr"], output_names=["grid"], opset_version=17)
    sample = ort.InferenceSession(str(path), providers=["CPUExecutionProvider"])
    output = sample.run(None, {"bgr": image.numpy()})[0]
    np.testing.assert_allclose(output, net(image).detach().numpy(), rtol=.001, atol=.0001)
    print("PASS PyTorch -> ONNX", output.shape)


if __name__ == "__main__":
    train(Path(sys.argv[1]))
