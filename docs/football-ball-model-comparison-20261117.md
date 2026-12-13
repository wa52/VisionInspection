# Far-ball model comparison, 2026-11-17

## Scope and limitations

This iteration changes only the football module in the staging workspace.
Industrial detection nodes and the daily installed program are not modified.
Models and source videos stay in the isolated football QA directory. No plugin
installation or public upload is included.

The fixed source is the same six ISSIA videos, frames 1960 through 2709,
750 synchronized groups / 4500 camera images. Labels remain frozen: 76 accepted
visible-ball points (17 far), with 12-pixel matching tolerance, and 100 negative
camera/frames around two stationary white marks. They are NOT exhaustive
full-frame labels. No whole-sequence ball precision is claimed.

## Model research

- [FootAndBall upstream](https://github.com/jac99/FootAndBall): a specialized
  fully convolutional detector that keeps high-resolution features and larger
  context. The upstream README supplies pretrained weights and documents its
  training data and default 0.7 ball threshold. Its code has an MIT license.
- Crucially, upstream weights were trained on ISSIA cameras 1-4 plus the
  SoccerPlayerDetection dataset. This is dataset/camera overlap with our six-view
  test. Frame-level training membership has not been independently audited.
  A good result here is diagnostic, NOT held-out or generalization acceptance.
- [mobadam football model](https://huggingface.co/mobadam/football-player-detection/tree/main)
  advertises ball/player/referee/goalkeeper classes, but supplies a serialized
  object-based PT model, not an immediately usable ONNX artifact. It was not
  loaded with unsafe pickle settings and was not included in measured results.
- [FULBO](https://github.com/varbelaiz/FULBO) describes a dedicated SoccerNet ball
  model with overlapping patches. Its inspected model tree provides training
  artifacts, not a verified ready-to-run ONNX weight for this comparison.

No published metrics from another dataset are substituted for local measurements.

## Safe conversion and optional node support

FootAndBall's small PTH was read with torch.load(weights_only=True), strictly
loaded into reviewed upstream architecture, then exported as a ball-only ONNX
heatmap. No unsafe full-object PT deserialization was used. ONNX checker passed.
PyTorch/ONNX CPU parity on input heights 1080 and 1088 had maximum absolute
error below 2.1e-9 on the deterministic random tensors. Actual image behavior is
additionally tested through the football node with DirectML.

The optional model pack declares vision_format=footandball_ball_heatmap_v1.
Only the football ball-refinement slot recognizes this format. Normal YOLO
models, saved settings, default paths, industrial OK/NG rules and personnel
detector behavior remain unchanged. The heatmap runs once per full-resolution
frame, using RGB ImageNet normalization and stride-four cell-center mapping.
Peaks within 12 pixels are merged, without forcing unrelated candidates into
one ball. Probabilities, shapes and image allocation bounds are validated.

Model pack SHA256 (best.onnx):
35F86BE57DCBBB60B9D64B1B678DB5B2F0CDF2EE450225F30F44C18B36CD24F1.
Original upstream weight SHA256:
42FBC1F457FC34D804B403E26138524FC40FACDE303CCD7B4BE73121E8DA4CD5.

## Evidence handling

The initial full 4500-image heatmap pass found all 76 frozen points at threshold
0.1 and 74/76 at upstream default 0.7 (15/17 far). Both had zero hits in the
100 frozen stationary-mark negatives. The initial pass used diagnostic tensor
preparation; its wall time is not used to compare optimized model performance.

All 279 initial sample candidate crops were viewed. Five false or mislocalized
low-score candidates in frames with frozen accepted ball locations were recorded:
two shoe-overlap peaks lie about 15 pixels from truth (outside the frozen
12-pixel tolerance), three body-part peaks lie 42-123 pixels away. Other-view
and ambiguous foot/ball crops remain unclassified. Two strong peaks eight pixels apart represented one ball
in camera 3 frame 2526. This motivated spatial peak suppression with a regression
test. These post-inference crop reviews are not exhaustive precision labels.

Comparison tools, raw traces, source snapshots, export metadata, review sheets
and decisions are under D:/codex/football-node-qa/model_search_20261117.
The independent detector benchmark separates preprocessing, model execution,
decode and PNG-inclusive group wall time. It does not include player tracking,
ReID or multi-camera fusion and cannot be presented as complete-platform FPS.

## Verification

Build and full regression: 645 passed, zero failed/skipped, with real heatmap,
ReID and fixed-batch model test flags enabled. New tests cover native RGB
normalization, dimension changes, probability/shape rejection, plateau behavior,
nearby-peak suppression, actual far-ball detection, unchanged personnel
candidates, disposal, reload and actual DirectML input-height changes. UI layout
is unchanged; no GUI acceptance is claimed.

The first complete node regression exposed a pre-existing coupling: the ReID
eligibility guard considered every overlapping box, including ball boxes, as
another person. A larger heatmap ball box therefore changed cache sampling even
though personnel detections and selected-person identity quality were unchanged.
The strict verifier correctly failed on the cached-observation count at frame
2053. A new test reproduced this failure before the fix. Only player/referee
boxes now contribute to the person-occlusion guard. Separate tests preserve
actual player/referee occlusion rejection. Both full pipeline configurations
are rerun after this fix; the failed comparison is not reported as passed.

## Matched detector-only comparison

Each model processed exactly 130 six-view groups / 780 images, frames 1960-2059
and 2520-2549, using the same independent Release/DirectML runner. The first
25 groups are excluded from timings. Runs were sequential; each configuration
has one repeat, so these are not three-repeat performance acceptance results.
This does not use truth coordinates to choose crops or seed search.

| Model / threshold | Frozen ball hits / 76 | Far / 17 | Mark false frames / 100 | Six-view inference sum ms |
| --- | --- | --- | --- | --- |
| Existing YOLO11n / 0.1 | 51 | 0 | 0 | 23.40 |
| Existing large Roboflow / 0.1 | 50 | 0 | 0 | 203.35 |
| FootAndBall + peak suppression / 0.1 | 76 | 17 | 0 | 86.42 |
| FootAndBall + peak suppression / 0.7 | 74 | 15 | 0 | 86.42 |

The table uses whole-frame single-pass ball detectors, NOT the previous full
pipeline's 59/76 result with extra crop searches. FootAndBall's inference is
slower than YOLO11n but faster than the large local model, on these inputs.
Its native preprocessing sum is 68.06 ms versus 18.07/17.69 ms for YOLO11n/the
large model. PNG-inclusive sequential group wall times were respectively
367.55, 272.40 and 430.24 ms; these must not be confused with parallel six-camera
platform latency. Pixel formats, native resolution and computational work differ
as required by each architecture.

At 0.7 the sample no longer has any image with multiple retained ball candidates;
at 0.1 there are still 17 such images. This is not a substitute for false-positive
annotation: multiple candidates can be wrong, but one candidate can also be wrong.
No model is declared a production winner from this overlapping dataset.

## Final complete-node comparison after the coupling fix

Both configurations were rebuilt from the same source and run sequentially on
all 750 groups, without frame skipping or internal stream resets. Each has one
run, with 25 warm-up groups excluded. Model settings are explicit: existing
YOLO-based pipeline at ball confidence 0.1 versus optional native heatmap
refinement at 0.7. These are operating-point comparisons, not equally calibrated
confidence probabilities. No other inference workload ran concurrently.

| Metric | Existing pipeline | Optional heatmap pipeline |
| --- | --- | --- |
| Frozen visible-ball hits | 59/76 (77.6%) | 74/76 (97.4%) |
| Frozen far-ball hits | 1/17 | 15/17 |
| Stationary-mark false-positive frames | 0/100 | 0/100 |
| Mean six-camera group wall ms | 241.06 | 305.80 |
| P95 six-camera group wall ms | 330.95 | 368.66 |

The far misses are camera3 frames 2538 and 2543. Their candidates fall below
0.7; they are retained as misses, not relabeled or recovered using truth seeds.
The new pipeline is about 27% slower in this single paired run. It is not a
speed improvement over the small YOLO pipeline and does not meet the 25-group/s
target. Earlier historical timings are not substituted for this control run.

The strict verifier now passes across all 4500 camera images: raw personnel
track boxes, confidence, local IDs and roles are numerically identical; fresh
and cached appearance counts also agree per group. Both identity reports match:
1728/1740 selected observations, 858/870 complete positive cross-view pairs,
zero labeled duplicate pairs, zero false merges in 300 distinct-person pairs,
five stable labeled trajectories. Twelve missing-view pairs remain unresolved.
This is not a full-roster identity guarantee.

Descriptive global ball candidate counts (not visibility truth): the old run
has 568 groups with zero, 170 with one, 11 with two and one with three. The new
run has 475 groups with zero and 275 with one; no group has multiple retained
global ball candidates. No maximum-one clamp was added. Zero-count groups are
not automatically classified as misses because ball visibility across the full
sequence is not exhaustively labeled. Conversely, they cannot be ignored when
planning full-sequence annotation. The 97.4% value applies ONLY to the frozen
76 points, not the whole clip or match.

The final verifier also confirms the protected industrial source and daily
executable/DLL hashes remain unchanged. The original acceptance criteria SHA256
is still 09d46de2638b5aabe7a6cfbd6dc5929b4af831986d3f55e2e562b847d47446a5.
No full acceptance claim, GUI claim or daily-program deployment is made.

Final raw artifacts in acceptance_20261116:

- ballcontrol17_batch_gpu_frames.jsonl and ballcontrol17_score.json
- heatmap17_batch_gpu_frames.jsonl and heatmap17_score.json
- ballcontrol17_identity_score.json and heatmap17_identity_score.json
- heatmap17_verification.json and heatmap17_candidate_diagnostic.json

Next validation should use independent footage without dataset/training overlap,
exhaustive ball visibility/false-positive labels, and repeated full-pipeline
latency measurements before recommending a default-model replacement.
