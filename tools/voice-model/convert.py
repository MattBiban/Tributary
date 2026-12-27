"""Turns Ceva's DPDFNet model into src/Tributary.Core/Dsp/voice.bin, which VoiceNetwork.cs reads.

    pip install onnx numpy
    python tools/voice-model/convert.py dpdfnet2_48khz_hr.onnx src/Tributary.Core/Dsp/voice.bin

The model: https://huggingface.co/Ceva-IP/DPDFNet, revision dd6818d, onnx/dpdfnet2_48khz_hr.onnx, Apache License 2.0.
Changed on the way: large matrices are rounded to 16 bits, and all are reordered so that 64 outputs lie side by side.
"""
import sys, hashlib, numpy as np, onnx
from onnx import numpy_helper

src, dst = sys.argv[1:3]
sha = hashlib.sha256(open(src, 'rb').read()).hexdigest(); print('sha256', sha)
m = onnx.load(src); W = {i.name: numpy_helper.to_array(i) for i in m.graph.initializer}; meta = {p.key: p.value for p in m.metadata_props}
nodes = [(n.op_type, [W[k] for k in n.input if k in W], n) for n in m.graph.node]; out = bytearray(b'TRV1'); count = 0

def small(a): global count; a = np.asarray(a, np.float32).ravel(); count += a.size; out.extend(a.tobytes())
def big(a): global count; a = np.asarray(a, np.float32).ravel(); count += a.size; out.extend(a.astype(np.float16).tobytes())
def dense(w, b=None):  # w: inputs x outputs, and as many biases as outputs.
    for o in range(0, w.shape[1], 64): big(w[:, o:o + 64])
    small(np.zeros(w.shape[1]) if b is None else b)
def take(kind, shape):  # The next unused node of this kind; the shape makes sure that it is the expected one.
    for i, (op, w, n) in enumerate(nodes):
        if op == kind and w and list(w[0].shape) == shape: return nodes.pop(i)[1]
    raise SystemExit(f'No {kind} {shape} left')
def depthwise(): small(take('Conv', [64, 1, 1, 3])[0][:, 0, 0, :].T)
def pointwise(): w = take('Conv', [64, 64, 1, 1]); dense(w[0][:, :, 0, 0].T, w[1])
def grouped(shape, bias): big(take('MatMul', shape)[0]); small(take('Add', [bias])[0])
def order(a, h): return np.concatenate([a[h:2 * h], a[:h], a[2 * h:]])  # ONNX: update, reset, new. Here: reset, update, new.
def cell(h):
    for _ in range(2): w = take('Gemm', [3 * h, h]); dense(w[0].T, w[1])
def dprnn():
    for _ in range(2):
        w, r, b = take('GRU', [2, 192, 64])[:3]
        for d in range(2): dense(order(w[d], 64).T, order(b[d, :192], 64)); dense(order(r[d], 64).T, order(b[d, 192:], 64))
        dense(take('MatMul', [128, 64])[0], take('Add', [64])[0]); norm(); cell(64); w = take('Gemm', [64, 64]); dense(w[0].T, w[1]); norm()
def norm(): w = take('LayerNormalization', [64]); small(w[0]); small(w[1])

small([float(x) for x in meta['erb_norm_init'].split(',')]); small([float(x) for x in meta['spec_norm_init'].split(',')]); small(take('Div', [1, 1, 481])[0])
# Encoder: the loudness path (480 bins, then 160, 80, 40) and the path for the lowest 96 bins.
w = take('Conv', [64, 1, 3, 3]); dense(w[0].reshape(64, 9).T, w[1])
for _ in range(3): depthwise(); pointwise()
dprnn()
re, im = take('Conv', [32, 1, 3, 3])[0], take('Conv', [32, 1, 3, 3])[0]; both = np.zeros((18, 64), np.float32); both[:9, :32] = re.reshape(32, 9).T; both[9:, 32:] = im.reshape(32, 9).T; dense(both)
pointwise(); depthwise(); pointwise(); dprnn()
grouped([32, 96, 16], 512); grouped([32, 80, 16], 512); grouped([16, 64, 16], 256); cell(256); grouped([16, 16, 32], 512)
# Decoder of the mask.
grouped([16, 32, 16], 256); cell(256); cell(256); grouped([16, 16, 32], 512); grouped([32, 16, 80], 2560)
for shifts in (2, 2, 3):
    w = take('Conv', [64, 1, 1, 1]); small(w[0]); small(w[1])
    for _ in range(shifts): depthwise()
    pointwise()
w = take('Conv', [64, 1, 1, 1]); small(w[0]); small(w[1]); w = take('Conv', [1, 64, 1, 3]); small(w[0][0, :, 0, :].T); small(w[1])
# Decoder of the filter for the lowest 96 bins.
grouped([8, 64, 32], 256); cell(256); cell(256); grouped([16, 32, 16], 256)
for _ in range(2): small(take('Conv', [5, 32, 5, 1])[0][:, :, :, 0].transpose(0, 2, 1))
w = take('Conv', [10, 10, 1, 1]); small(w[0][:, :, 0, 0].T); small(w[1]); grouped([16, 16, 60], 960)
left = [(op, [list(x.shape) for x in w]) for op, w, n in nodes if any(x.size > 8 for x in w)]; assert not left, left
open(dst, 'wb').write(out); print(count, 'numbers,', len(out), 'bytes')
