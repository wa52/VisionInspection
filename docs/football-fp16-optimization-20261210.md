# Football realtime FP16 optimization

## Change

Converted the existing SoccerNet-only 1280 ball refiner to FP16 weights/compute
using the installed ORT converter, retaining float32 input/output. No retraining,
test-label-guided inference, personnel model change, industrial source change,
SDK change or installed application replacement was performed.

Original ONNX SHA256:
7bc6b12b82d87873cc547e354dfc0f2272f333a85e818ad3e048a021cb739e81.
FP16 ONNX SHA256:
269b24b4978295b4886e4f7a04db0b774628de69dd30620fac63c8d280808701.
Disk sizes: 101923831 versus 51071549 bytes. This is disk footprint, not a
measurement of GPU memory consumption or six-camera capacity.

Both artifacts remain local under:
D:/codex/football-node-qa/independent_20261117/models/
soccernet20/pack and soccernet20_fp16dec10/pack.
The derivative retains the original training provenance and licensing limits;
conversion does not provide new commercial rights or prove zero pretraining
overlap. It is for the ball_model_dir parameter, not the personnel model folder.

## Matched detection tests

Confidence remains 0.1, NMS and native 1280 tiling unchanged, global search every
15 frames, same per-frame local refinement and original frozen labels. Runs
use DirectML sequentially, not simultaneous GPU jobs.

| Test | FP32 | FP16 |
| --- | --- | --- |
| ISSIA temporal, visible points | 73/76 | 73/76 |
| ISSIA temporal, far points | 14/17 | 14/17 |
| ISSIA stationary-mark false frames | 0/100 | 0/100 |
| ISSIA mean detector wall time | 56.80 ms | 36.38 ms |
| ISSIA P95 detector wall time | 158.20 ms | 85.69 ms |
| ISSIA inference calls | 1218 | 1218 |
| Alfheim independent visible points | 11/25 | 11/25 |
| Alfheim unmatched candidates on accepted frames | 32 | 32 |
| Alfheim mean fixed-grid time | 540.91 ms | 266.10 ms |
| Supplemental broadcast visible points | 12/12 | 12/12 |
| Broadcast unmatched candidates on accepted frames | 2 | 2 |
| Broadcast mean fixed-grid time | 123.03 ms | 74.52 ms |

All expected 780 ISSIA camera/frame IDs are checked. First five frames per
camera are excluded from ISSIA timing; independent tests exclude first five
images. Independent grid calls are also identical: 240 over 30 Alfheim frames,
30 over 15 broadcast frames. No accepted positive point was gained or lost.
No added/removed candidate beyond a 2-pixel paired-center tolerance was found.
This is not a claim of bit-identical tensors or perfect full-frame precision.

The personnel model and search cadence were unchanged. Thus the measured
reduction is not obtained by skipping more inference calls. Camera-major serial
ISSIA timing is not six-camera concurrent throughput. Alfheim use remains ball
detection research only; no person identity or player statistics were processed.
The supplemental DFL video's match-level training independence is unresolved.

## Benchmark correction

An initial independent comparison incorrectly used 1920 crops for the renamed
FP16 candidate because the QA tool chose tile edge by model name. This produced
6 instead of 8 Alfheim calls and 1 instead of 2 broadcast calls per image.
Those *_fp16_dec10 independent outputs are retained but EXCLUDED. The tool now
reads actual validated model input dimensions. Accepted independent FP16 files
use *_fp16_matched_dec10. The scorer rejects different inference-call totals.
The ISSIA temporal path already used actual model input size and was unaffected.

## Realtime simulation: three alternating pairs

Actual tacticam.mp4 replayed at its reported average input FPS. Same latest-frame
buffer, native/15 configuration, thresholds, motion compensation and ReID-off
setting. Order: FP32 A, FP16 A, FP16 B, FP32 B, FP32 C, FP16 C. New process and
fresh model state per run; model loading occurs before capture starts. Frame
completion ages include first-inference startup but not initial model loading.

| Metric | FP32 | FP16 |
| --- | --- | --- |
| Processing FPS range | 10.96-11.77 | 13.88-15.85 |
| Median processing FPS | 11.44 | 14.93 |
| Median mean frame age | 90.32 ms | 82.20 ms |
| Median P95 frame age | 239.87 ms | 138.95 ms |
| Median dropped frames | 104 | 77 |

Each run captured exactly 201 frames and output frame 200. Captured equals
processed plus dropped; all processed indices are unique and increasing.
Median processing FPS rises 30.5%; P95 age decreases 42.1%. Retained frame sets
differ because faster inference takes newer frames more often, so realtime
outputs alone cannot establish accuracy equivalence. Fixed all-input tests above
provide the separate nonregression check.

This is only three short prerecorded runs. It is not 25-FPS full-frame inference,
live camera latency, long-match stability, synchronized multicamera acceptance
or verified possession/goal accuracy. Known distant-ball misses and independent
false detections remain; no accuracy improvement is claimed.

## Integration and verification

Only the isolated realtime demo now defaults to the validated FP16 pack. The
VISION_REALTIME_BALL_MODEL environment override retains the FP32 comparison path.
No platform GUI connection or daily recipe/model selection was changed. No CPU
performance claim is made; the validation backend is DirectML.

Added an explicitly enabled real-model regression test using the public football
node interface. It loads the new refiner, executes a real frame, checks finite
outputs, two search tiles and a valid preview. Full-suite flags included the
new model plus the prior real-model fixtures. Result: 659 passed, zero failed,
zero skipped. QA projects build; no UI was changed or visually accepted.

Scoring/validation evidence:
D:/codex/football-node-qa/research/fp16_20261210_scores.json,
fp16_20261210_validation.json and realtime_fp16_20261210/.
Optional parameter reference: football_native15_fp16_parameters.json, not a
complete importable flow. Original weights, raw results and failed comparison
artifacts are preserved. Industrial source/executable hashes remain unchanged.
