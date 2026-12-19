"""Generate independent CPU parity fixtures using only an original procedural plan.

Install numpy, Pillow, onnx, onnxruntime in a local environment, then from repo root:
python Assets/OIS/Tests/PlayMode/PlanDetectorReference.py --output C:/Temp/ois-reference
python Assets/OIS/Tests/PlayMode/PlanDetectorReference.py --side 1024 --output C:/Temp/ois-reference-1024
Set OIS_MODEL_REFERENCE and OIS_MODEL_REFERENCE_1024 to those output directories
before running LearnedPlanStructureTests in Unity PlayMode on a compute GPU.
The 1024 check runs 512, 1024, 512 to test cached model shape switching.
These are parity fixtures, not training data or a measure of model accuracy.
"""

import argparse
import hashlib
import json
from pathlib import Path

import numpy as np
import onnx
import onnxruntime as ort
from PIL import Image, ImageDraw


def generate(model_path, output, side):
    output.mkdir(parents=True, exist_ok=True)
    # Original two-room page with asymmetric door/window cuts and RGB ink.
    source = Image.new("RGBA", (640, 384), (255, 255, 255, 255))
    draw = ImageDraw.Draw(source)
    for segment in ((63, 47, 573, 47), (573, 47, 573, 327),
                    (573, 327, 63, 327), (63, 327, 63, 47), (283, 47, 283, 327)):
        draw.line(segment, fill=(24, 28, 32, 255), width=9)
    draw.rectangle((279, 181, 287, 235), fill="white")
    draw.arc((283, 181, 337, 289), 270, 360, fill=(45, 45, 45, 255), width=2)
    draw.line((283, 235, 337, 235), fill=(45, 45, 45, 255), width=2)
    draw.rectangle((397, 42, 478, 52), fill="white")
    draw.line((397, 45, 478, 45), fill=(80, 95, 105, 255), width=2)
    draw.line((397, 49, 478, 49), fill=(80, 95, 105, 255), width=2)
    source_path = (output / "source.png").resolve()
    source.save(source_path)
    rgb = Image.alpha_composite(Image.new("RGBA", source.size, "white"), source).convert("RGB")
    scale = min(side / rgb.width, side / rgb.height)
    size = (round(rgb.width * scale), round(rgb.height * scale))
    canvas = Image.new("RGB", (side, side), "white")
    canvas.paste(rgb.resize(size, Image.Resampling.BILINEAR),
                 ((side - size[0]) // 2, (side - size[1]) // 2))
    image = np.asarray(canvas, dtype=np.float32).transpose(2, 0, 1)[None] / np.float32(127.5) - np.float32(1)
    # Override H/W metadata only, just as the Unity adapter does for 1024.
    model = onnx.load(model_path)
    assert len(model.graph.input) == 1 and model.graph.input[0].name == "image"
    assert model.graph.output[0].name == "predictions"
    for value in (model.graph.input[0], model.graph.output[0]):
        for axis in (2, 3):
            value.type.tensor_type.shape.dim[axis].dim_value = side
    session = ort.InferenceSession(model.SerializeToString(), providers=["CPUExecutionProvider"])
    predictions = session.run(["predictions"], {"image": image})[0]
    assert predictions.shape == (1, 20, side, side), predictions.shape
    assert np.isfinite(predictions).all() and predictions.min() >= 0 and predictions.max() <= 1
    image.astype("<f4").tofile(output / "rgb.f32")
    predictions.astype("<f4").tofile(output / "predictions.f32")
    metadata = dict(engine="ois-plan-detector-v1", sourcePath=str(source_path), side=side,
                    modelSha256=hashlib.sha256(model_path.read_bytes()).hexdigest(),
                    provider="CPUExecutionProvider", onnxruntime=ort.__version__)
    (output / "metadata.json").write_text(json.dumps(metadata, indent=2))
    print(json.dumps(metadata, indent=2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model", type=Path, default=Path("Assets/Resources/OisPlanDetector.onnx"))
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--side", type=int, choices=(512, 1024), default=512)
    args = parser.parse_args()
    generate(args.model, args.output, args.side)
