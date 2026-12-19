"""Write opt-in CPU reference tensors for Unity's offline GPU validation tests.

Run with an isolated Python environment containing numpy, Pillow and onnxruntime.
This development tool is not used or shipped by the application.
"""
import argparse
import hashlib
import json
from pathlib import Path
import time

import numpy as np
import onnxruntime as ort
from PIL import Image


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", type=Path, required=True)
    parser.add_argument("--model-sha256", required=True)
    parser.add_argument("--source", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--side", type=int, choices=[512, 1024], required=True)
    args = parser.parse_args()
    digest = hashlib.sha256(args.model.read_bytes()).hexdigest()
    if digest != args.model_sha256.lower():
        raise ValueError("The model does not match the reviewed export.")
    if args.output.exists():
        raise FileExistsError("Use a new reference directory; existing evidence is preserved.")
    source = Image.open(args.source).convert("RGBA")
    image = Image.alpha_composite(Image.new("RGBA", source.size, "white"), source).convert("RGB")
    width, height = image.size
    scale = min(args.side / width, args.side / height)
    inner_width, inner_height = max(1, round(width * scale)), max(1, round(height * scale))
    left, top = (args.side - inner_width) // 2, (args.side - inner_height) // 2
    canvas = Image.new("RGB", (args.side, args.side), "white")
    canvas.paste(image.resize((inner_width, inner_height), Image.Resampling.BILINEAR), (left, top))
    rgb = np.ascontiguousarray(np.moveaxis(2 * (np.asarray(canvas, dtype=np.float32) / 255) - 1, -1, 0)[None])
    options = ort.SessionOptions()
    options.intra_op_num_threads = 2
    options.inter_op_num_threads = 1
    session = ort.InferenceSession(str(args.model), sess_options=options, providers=["CPUExecutionProvider"])
    start = time.perf_counter()
    predictions = session.run(["predictions"], {"rgb": rgb})[0]
    elapsed = time.perf_counter() - start
    if predictions.shape != (1, 44, args.side, args.side) or not np.isfinite(predictions).all():
        raise ValueError("The model output is invalid.")
    args.output.mkdir(parents=True)
    rgb.astype("<f4", copy=False).tofile(args.output / "rgb.f32")
    predictions.astype("<f4", copy=False).tofile(args.output / "predictions.f32")
    record = {
        "sourcePath": str(args.source.resolve()), "sourceSha256": hashlib.sha256(args.source.read_bytes()).hexdigest(),
        "modelPath": str(args.model.resolve()), "modelSha256": digest, "side": args.side,
        "sourceDimensions": [width, height], "innerDimensions": [inner_width, inner_height], "padding": [left, top],
        "inputShape": list(rgb.shape), "outputShape": list(predictions.shape), "cpuSeconds": elapsed,
        "providers": session.get_providers(), "onnxruntime": ort.__version__,
    }
    (args.output / "metadata.json").write_text(json.dumps(record, indent=2), encoding="utf-8")
    print(json.dumps(record, indent=2))


if __name__ == "__main__":
    main()
