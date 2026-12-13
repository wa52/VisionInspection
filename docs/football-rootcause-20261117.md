# Football root-cause investigation and pooled ReID

Date: 2026-11-17. Scope: football module only, staging workspace; no deployment.

## Ball misses

The fixed 17 accepted far-ball observations were evaluated before NMS using
the existing ONNX weights. YOLO11n's maximum matching raw confidence was
0.024046391; the other local model reached 0.018210202. Neither reached 0.10.
The official Ultralytics ONNX CPU path agreed on three near and three far
reference frames. This supports model scale/context/domain weakness on these
inputs, rather than attributing these misses to cross-camera identity fusion.
It does not establish universal model limitations or exact C# numerical parity.

Tight 128/256-pixel crops did not recover the accepted far balls and also
destroyed confidence for easy near balls. Enlarging crops is not automatically
an improvement: scene context and training distribution matter.

Whole-frame threshold diagnostic (not end-to-end recall or precision):

| Threshold | Far matches / 17 | Static-mark false-positive frames / 100 |
| --- | --- | --- |
| 0.001 | 5 | 10 |
| 0.005 | 3 | 0 |
| 0.01 | 1 | 0 |
| 0.02 | 1 | 0 |
| 0.05 | 0 | 0 |
| 0.10 | 0 | 0 |

Production thresholds and weights were not changed. Ground-plane projections
place these points inside cameras 3 and 5. Camera 5 crops were visually
inspected, but the ball could not be confidently separated from nearby players.
Projection is not visibility truth; a physical blind spot is not proven.

## Performance change

Cross-camera appearance extraction previously submitted separate small batches
per view. The sampler now gathers eligible uncached descriptors across views
and submits bounded pooled inference, while preserving camera/local-ID cache
keys, refresh rules, overlap eligibility, normalization and association rules.
Dynamic batches are bounded at 32. Fixed batches support padding the last chunk
without returning padded descriptors. Invalid output shapes do not partially
commit fresh cache entries. Temporary crop/image ownership is disposed on errors.

Three alternating old/new repeats used the same 100 consecutive six-view
groups, excluding 25 warm-up groups. Every repeat processed 665 fresh and 3950
cached descriptors; no frames or people were dropped to obtain the improvement.

| Repeat | Old ReID ms | New ReID ms | Old fusion ms | New fusion ms |
| --- | --- | --- | --- | --- |
| 1 | 131.765 | 75.916 | 153.567 | 97.741 |
| 2 | 128.872 | 74.867 | 149.857 | 96.328 |
| 3 | 136.445 | 83.075 | 158.990 | 105.585 |

Median ReID time improved about 42%; median fusion time about 36%. This is a
fusion microbenchmark, not a live six-camera throughput acceptance test.

## Full sequence regression

The new run processed frames 1960 through 2709: 750 consecutive timestamp groups,
4500 camera images, 30 seconds of source video. After 25 warm-up groups:

- Mean group time: 284.136 ms; P95: 379.280 ms.
- Prior recorded mean: 358.730 ms. Historical comparison is observational;
  only the bounded fusion benchmark above has three alternating repeats.
- Personnel boxes, confidence, local IDs and roles: exactly unchanged.
- Fresh/cache counts: unchanged per frame.
- Selected identity truth: 1728/1740 matched observations, 858/870 complete
  cross-view pairs, no duplicate among labeled pairs and no false merge among
  300 labeled distinct-person pairs; all five labeled trajectories stayed stable.
- Ball: unchanged at 59/76, including only 1/17 far points.
- Static-mark negative regions: 0/100 false-positive frames in the full pipeline.

These are selected-person and region annotations, not full-roster truth.
Twelve cross-view pairs still have a missing observation. Full-frame review,
natural occlusion coverage, whole-sequence precision/IDF1 and three full-run
performance repeats remain incomplete. Frozen acceptance criteria are unchanged;
the system does NOT pass acceptance, including ball recall and 25-group/s goals.

## Verification and artifacts

New tests cover multi-camera pooled callbacks, independent caches, malformed
output atomicity, duplicate camera rejection, real DirectML feature agreement,
33-descriptor chunking, invalid-input recovery and fixed batch 1/4 remainders.
Real model test flags: VISION_BATCH_REID_AUDIT=1 and
VISION_FIXED_REID_FIXTURES pointing at the generated ONNX fixtures directory.

Build and full test run completed: 637 passed, zero failed/skipped. Controlled
31- and 51-frame missing-observation tests both recovered ID 11 at the first
return (frames 2411 and 2431). These artificial tests are not natural-occlusion
acceptance evidence.

Artifacts are under D:/codex/football-node-qa/rootcause_20261117 and
D:/codex/football-node-qa/acceptance_20261116 (pooled_* results).
The pre-change runtime/source snapshot is D:/codex/football-reid-baseline-20261117.
Pre-change football DLL SHA256:
D30501F09B29D8224505EDCD5F0D6F3E7198DBE0C5ACE7609CC2AB572080904A.
New football DLL SHA256:
1CFB363CEB4B5D0EA58E87D4D7807D18BD0662AEDEDA198C09C8B72EF2467C38.

The verifier confirmed the protected daily industrial source files and installed
program hashes unchanged. No industrial-node or SDK changes were made by this
iteration. Existing unrelated workspace changes were retained. No GUI validation,
plugin deployment, model redistribution or GitHub push was performed.
