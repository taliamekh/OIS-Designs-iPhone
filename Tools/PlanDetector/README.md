# OIS floor plan detector

The Unity app runs [OisPlanDetector.onnx](../../Assets/Resources/OisPlanDetector.onnx) locally. It estimates where walls, doors, windows and junctions appear on a plan. The C# recognizer checks that evidence against the drawing before proposing editable rooms.

## Train and export the detector

The included network starts with random weights. [The drawing generator](synthetic.py) creates the training examples locally. It varies the layout, symbols, dimensions, text, paper colour, stroke width, blur and noise. Training uses no downloaded plans, customer files or pretrained weights.

Run these commands from the project root with Python 3.12 and uv on Windows.

```powershell
uv venv --python 3.12 .venv-plan
uv pip install --python .venv-plan/Scripts/python.exe -r Tools/PlanDetector/requirements.txt
.venv-plan/Scripts/python.exe Tools/PlanDetector/train.py --steps 1500
```

- Seed `20261218` generates 9,000 training examples in batches of six. The input side cycles through 128, 160 and 192 pixels.
- [train.py](train.py) exports the model every 300 steps. Work in a copy if you want to keep the bundled weights.
- To resume an interrupted run, add `--resume .plan-training/checkpoint.pt` and keep the seed, batch size and target step count. Exact model bytes can vary by machine and library version.

## Check the detector in Unity

Run [the CPU reference generator](../../Assets/OIS/Tests/PlayMode/PlanDetectorReference.py) at both sizes. Start the Unity editor from the same terminal so it inherits the two environment variables.

```powershell
$env:OIS_MODEL_REFERENCE = Join-Path $env:TEMP 'ois-detector-512'
$env:OIS_MODEL_REFERENCE_1024 = Join-Path $env:TEMP 'ois-detector-1024'
.venv-plan/Scripts/python.exe Assets/OIS/Tests/PlayMode/PlanDetectorReference.py --output $env:OIS_MODEL_REFERENCE
.venv-plan/Scripts/python.exe Assets/OIS/Tests/PlayMode/PlanDetectorReference.py --side 1024 --output $env:OIS_MODEL_REFERENCE_1024
```

- Open **Window → General → Test Runner → Play Mode**. Run **LearnedPlanStructureTests** to compare GPU output with the CPU references.
- Run **PlanStructuralEvidenceTests** and **StructuralJunctionTests** in Edit Mode to check how the room builder uses the output.

## Read the model output

[The network](model.py) has 58,772 parameters. It uses convolutions, ReLU, max pooling, nearest-neighbour scaling and skip connections. Unity loads an ONNX opset 15 file.

- Input `image` contains one top-down RGB image in `[1, 3, 512, 512]` order. Each channel uses `pixel / 127.5 - 1`.
- Output `predictions` contains 20 independent probability maps. The model already applies sigmoid.
- X increases to the right and Y increases down the image. The first 13 maps follow [the wall direction mapping](../../Assets/OIS/Recognition/StructuralJunctionCandidate.cs).

- 0 down
- 1 left
- 2 up
- 3 right
- 4 up and left
- 5 up and right
- 6 right and down
- 7 down and left
- 8 right, down and left
- 9 down, left and up
- 10 left, up and right
- 11 up, right and down
- 12 all four directions
- 13 opening endpoint facing right
- 14 opening endpoint facing left
- 15 opening endpoint facing down
- 16 opening endpoint facing up
- 17 wall probability
- 18 door aperture probability
- 19 window aperture probability

## Recognition limits

[The validation report](validation.json) uses 24 separately generated plans at 256 × 256 pixels. At a probability threshold of 0.5, the overlap between predicted and labelled regions was 99.44% for walls, 89.52% for doors and 92.78% for windows. These scores measure pixel overlap on synthetic drawings. They do not measure room accuracy on customer plans.

- Training layouts use horizontal and vertical walls. Irregular rooms and unfamiliar symbols need review.
- The detector often suggests extra junctions. Check wall connections and openings before accepting a floor.
- The app uses 512 × 512 input by default. On a 1024 × 1024 test with oversized openings, door and window overlap dropped to 0.22% and 2.95%. Keep the larger size for testing.
