"""Train from random initialization, export opset 15, validate disjoint seeds."""
import argparse
import hashlib
import json
import time
from pathlib import Path
import numpy as np
import torch
from torch.nn import functional as F
from model import PlanDetector, Probabilities
from synthetic import sample


def loss_fn(logits, truth):
    # Gaussian-aware weighted BCE with soft targets encourages localized peaks.
    heat = logits[:, :17]
    target = truth[:, :17]
    weight = 1 + 50 * target
    h = (F.binary_cross_entropy_with_logits(heat, target, reduction='none') * weight).mean()
    seg = logits[:, 17:]
    t = truth[:, 17:]
    b = F.binary_cross_entropy_with_logits(seg, t, pos_weight=torch.tensor([3., 12., 12.]).view(1, 3, 1, 1))
    p = seg.sigmoid()
    dice = 1 - ((2 * (p * t).sum((0, 2, 3)) + 1) / ((p + t).sum((0, 2, 3)) + 1)).mean()
    return h * 2 + b + dice


def export(net, path):
    path.parent.mkdir(parents=True, exist_ok=True)
    torch.onnx.export(Probabilities(net.eval()), torch.zeros(1, 3, 512, 512), str(path),
                      input_names=['image'], output_names=['predictions'], opset_version=15,
                      do_constant_folding=True)


@torch.no_grad()
def validate(net, path, count=24):
    import onnx
    import onnxruntime as ort
    graph = onnx.load(str(path))
    onnx.checker.check_model(graph)
    assert graph.graph.input[0].name == 'image'
    assert graph.graph.output[0].name == 'predictions'
    assert [d.dim_value for d in graph.graph.input[0].type.tensor_type.shape.dim] == [1, 3, 512, 512]
    assert [d.dim_value for d in graph.graph.output[0].type.tensor_type.shape.dim] == [1, 20, 512, 512]
    assert graph.opset_import[0].version == 15
    options = ort.SessionOptions()
    options.intra_op_num_threads = 4
    def session_for_side(side):
        override = onnx.load(str(path))
        for tensor in (override.graph.input[0], override.graph.output[0]):
            tensor.type.tensor_type.shape.dim[2].dim_value = side
            tensor.type.tensor_type.shape.dim[3].dim_value = side
        return ort.InferenceSession(override.SerializeToString(), sess_options=options,
                                    providers=['CPUExecutionProvider'])
    session = session_for_side(256)
    tp = np.zeros(20)
    fp = np.zeros(20)
    fn = np.zeros(20)
    peak_hits = np.zeros(17)
    peak_total = np.zeros(17)
    detected = np.zeros(17)
    matched = np.zeros(17)
    error = 0.
    for i in range(count):
        x, y = sample(1000000 + i, 256)
        p = session.run(None, {'image': x[None]})[0][0]
        reference = Probabilities(net)(torch.from_numpy(x[None])).numpy()[0]
        error = max(error, float(np.max(np.abs(p - reference))))
        pred, target = p > .5, y > .5
        tp += (pred & target).sum((1, 2))
        fp += (pred & ~target).sum((1, 2))
        fn += (~pred & target).sum((1, 2))
        for ch in range(17):
            vertices = list(zip(*np.where(y[ch] == 1)))
            for yy, xx in vertices:
                peak_total[ch] += 1
                peak_hits[ch] += p[ch, max(0, yy-4):yy+5, max(0, xx-4):xx+5].max() > .2
            # Greedy local maxima with ten pixel suppression, matching app radius.
            scores = p[ch].copy()
            available = set(range(len(vertices)))
            for _ in range(100):
                yy, xx = np.unravel_index(scores.argmax(), scores.shape)
                if scores[yy, xx] <= .2:
                    break
                detected[ch] += 1
                nearby = [j for j in available if max(abs(vertices[j][0]-yy), abs(vertices[j][1]-xx)) <= 4]
                if nearby:
                    best = min(nearby, key=lambda j: (vertices[j][0]-yy)**2 + (vertices[j][1]-xx)**2)
                    available.remove(best)
                    matched[ch] += 1
                scores[max(0, yy-10):yy+11, max(0, xx-10):xx+11] = 0
    shapes = {}
    for side in (512, 1024):
        # Same input shape override used by the app. No learned tensors or ops change.
        session = (ort.InferenceSession(str(path), sess_options=options, providers=['CPUExecutionProvider'])
                   if side == 512 else session_for_side(side))
        x, y = sample(2000000 + side, side)
        start = time.time()
        p = session.run(None, {'image': x[None]})[0]
        assert p.shape == (1, 20, side, side) and np.isfinite(p).all()
        assert p.min() >= 0 and p.max() <= 1
        elapsed = time.time() - start
        a, b = p[0, 17:] > .5, y[17:] > .5
        shapes[str(side)] = {'shape': list(p.shape), 'seconds': elapsed,
                            'single_sample_semantic_iou': ((a & b).sum((1, 2)) /
                                np.maximum((a | b).sum((1, 2)), 1)).tolist()}
    blank = session_for_side(512).run(None, {'image': np.ones((1, 3, 512, 512), np.float32)})[0]
    return {'holdout_seed_start': 1000000, 'holdout_count': count, 'holdout_side': 256,
            'threshold': .5, 'precision': (tp / np.maximum(tp + fp, 1)).tolist(),
            'recall': (tp / np.maximum(tp + fn, 1)).tolist(),
            'iou': (tp / np.maximum(tp + fp + fn, 1)).tolist(),
            'junction_recall_within_4px_at_0.2': (peak_hits / np.maximum(peak_total, 1)).tolist(),
            'junction_peak_precision_at_0.2': (matched / np.maximum(detected, 1)).tolist(),
            'junction_peak_recall_at_0.2': (matched / np.maximum(peak_total, 1)).tolist(),
            'junction_count': peak_total.tolist(), 'onnx_max_abs_error': error,
            'shape_checks': shapes, 'operators': sorted(set(n.op_type for n in graph.graph.node)),
            'blank_max_per_channel': blank.max((0, 2, 3)).tolist(),
            'sha256': hashlib.sha256(path.read_bytes()).hexdigest()}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--steps', type=int, default=1200)
    parser.add_argument('--batch', type=int, default=6)
    parser.add_argument('--threads', type=int, default=6)
    parser.add_argument('--seed', type=int, default=20261218)
    parser.add_argument('--resume', type=Path)
    parser.add_argument('--output', type=Path, default=Path('Assets/Resources/OisPlanDetector.onnx'))
    parser.add_argument('--checkpoint', type=Path, default=Path('.plan-training/checkpoint.pt'))
    args = parser.parse_args()
    torch.set_num_threads(args.threads)
    torch.manual_seed(args.seed)
    np.random.seed(args.seed)
    net = PlanDetector()
    optimizer = torch.optim.Adam(net.parameters(), lr=.002)
    start_step = 0
    if args.resume:
        state = torch.load(args.resume, weights_only=True)
        net.load_state_dict(state['model'])
        optimizer.load_state_dict(state['optimizer'])
        start_step = state['step']
    start = time.time()
    for step in range(start_step, args.steps):
        net.train()
        side = (128, 160, 192)[step % 3]
        batch = [sample(args.seed + step * args.batch + j, side) for j in range(args.batch)]
        x = torch.from_numpy(np.stack([b[0] for b in batch]))
        y = torch.from_numpy(np.stack([b[1] for b in batch]))
        optimizer.zero_grad(set_to_none=True)
        loss = loss_fn(net(x), y)
        loss.backward()
        optimizer.step()
        if (step + 1) % 25 == 0:
            print(json.dumps({'step': step + 1, 'loss': float(loss.detach()), 'seconds': round(time.time()-start, 1)}), flush=True)
        if (step + 1) % 300 == 0 or step + 1 == args.steps:
            args.checkpoint.parent.mkdir(parents=True, exist_ok=True)
            torch.save({'model': net.state_dict(), 'optimizer': optimizer.state_dict(), 'step': step + 1}, args.checkpoint)
            export(net, args.output)
            report = validate(net, args.output)
            report.update({'step': step + 1, 'seed': args.seed, 'batch': args.batch,
                           'parameters': sum(p.numel() for p in net.parameters()),
                           'training_sides': [128, 160, 192],
                           'torch_version': torch.__version__, 'elapsed_seconds': time.time()-start})
            Path('Tools/PlanDetector/validation.json').write_text(json.dumps(report, indent=2) + '\n')
            print('EXPORTED ' + str(args.output), flush=True)


if __name__ == '__main__':
    main()
