# Independent football model evaluation, 2026-11-17 to 2026-11-18

## Boundaries

Work is in the staging football module and D:/codex/football-node-qa only.
No industrial detector, tracker, SDK or daily executable is modified or deployed.
Candidate weights remain local; no video or model redistribution is performed.
The existing acceptance thresholds are not changed.

## Training-source audit

Two new ONNX candidates were selected using their authors' training descriptions:

- [Dura-S/reco-yolo26s-football](https://huggingface.co/Dura-S/reco-yolo26s-football),
  revision d20231484951d4ebf3f9f2a7437aa922a4c1b395. Author describes private amateur
  games from a fixed two-camera rig, random initialization, hand-corrected teacher
  prelabels, and 1920-pixel tiles. This is not described as ISSIA training.
- [acatorcini/yolov9-soccer-ball](https://huggingface.co/acatorcini/yolov9-soccer-ball),
  revision b30df5abc9f3eda4a9d326d953be12b3541a14b4. Author describes custom amateur
  sideline footage and a single ball class, at 1280-pixel input.

Neither author publishes the training images or a complete auditable manifest.
Therefore non-overlap is AUTHOR-DECLARED source separation, not independently
proven zero overlap. Reco's teacher lineage is another audit limitation. We have
not found a model with both fully auditable non-overlap and passing local results.
Both model cards specify AGPL-3.0; local evaluation is not commercial clearance.
No serialized PT objects were loaded. Pinned ONNX weights were checked and their
SHA256 recorded in independent_20261117/models.json and pack provenance files.

The old FootAndBall candidate is excluded from independent model selection
because it explicitly used ISSIA cameras 1-4 for training.

## Node compatibility

Reco's ONNX has NMS output [1,300,6] but architecture metadata end2end=False.
The previous parser incorrectly treated that flag as a complete output contract.
A real-model test failed before the fix. The football node now honors explicit
vision_output_format=xyxy_score_class_v1 metadata for post-NMS rows. Only metadata
was added to the isolated model pack; weights and graph outputs were not changed.
Unmarked existing YOLO models retain their previous parser. No industrial parser
was edited. This is an output-layout contract, not a brand-specific UI branch.

## Original six-view screening

Before independent-media evaluation, both candidates also processed the same
130 selected six-view ISSIA groups (780 images) as the prior detector benchmark.
Single whole-frame passes yield 44/76 ball points and 0/17 far points for Reco,
40/76 and 2/17 for YOLOv9 at their primary thresholds. The previous YOLO11n
whole-frame benchmark yields 51/76 and 0/17; its full crop-search pipeline is
different and yields 59/76 and 1/17. These modes are not conflated. Source
samples are frozen, so these failures are not hidden by selecting another clip.
Both new candidates have zero hits in the same 100 frozen static-mark negatives;
that limited negative result is not whole-frame precision.

## Independent night/panorama video

[Official Alfheim dataset](https://datasets.simula.no/alfheim/) identifies elite
Norwegian matches at Tromso, not ISSIA or the candidate authors' described amateur
capture setups. We downloaded the first two chronological 3-second raw H.264
segments of the 2013-11-28 match, plus publisher ball coordinates. Native frames
are 4450x2000 at 25 FPS, without detector overlays. The data terms permit only
non-commercial research and prohibit player re-identification/performance
profiling. Consequently this material is used for BALL DETECTION ONLY, never
for our ReID or match-statistics tests, and is not redistributed.

Sample selection was frozen before prediction inspection: every fifth frame of
both clips, 30 frames total. Native crops around publisher coordinates were
reviewed before inference: 25 distinguishable orange small-ball positions were
accepted, five foot/ball overlaps left uncertain. Matching tolerance is 12 native
pixels. The silhouettes are approximately 6-12 pixels across. The two segments
are adjacent parts of ONE match, not two independent matches.

| Model | Whole-frame hits / 25 | Fixed-grid hits / 25 | Whole detector ms/view | Grid ms/view |
| --- | --- | --- | --- | --- |
| Existing YOLO11n, conf 0.1 | 0 | 0 | 6.98 | 209.81 |
| Reco, conf 0.1 | 0 | 0 | 74.80 | 441.90 |
| YOLOv9, conf 0.2 | 0 | 0 | 27.59 | 180.54 |

Grid search is independent of truth coordinates: the baseline uses native
640-pixel tiles (36 passes); new candidates use 1920-pixel tiles (6 passes),
all with 128-pixel overlap. Lowering YOLOv9 to 0.1 still yields zero hits and
introduces additional candidates. These are detector-only times, one run,
excluding five initial frames, NOT six-camera pipeline throughput.

All 14 unmatched in-field candidates across the scored configurations were
visually reviewed: 11 confirmed clothing/limb errors, three uncertain objects
or borderline foot localization. The latter were not forced into negatives.
At primary threshold the two new models emit no accepted in-field ball outputs;
precision is UNDEFINED, not 100 percent. Zero false positives with zero recall
does not constitute success. Review masks are approximate hand-drawn field
boundaries, not calibrated geometry; no whole-panorama precision is claimed.

This is a difficult source-domain shift: night lighting, an orange ball,
panoramic warping and very small silhouettes. It does not prove the candidates
fail universally; it does show neither is suitable for replacing our model on
this independent small-ball test. Reco's author also warns against panoramas.

## Additional conventional broadcast test

To avoid relying solely on the panorama domain, we downloaded 08fd33_0.mp4 from
the [official Roboflow soccer setup script](https://github.com/roboflow/sports/blob/main/examples/soccer/setup.sh).
It is DFL professional broadcast material, 1920x1080, distinct from the two
previously used clips 0bfacc and 2e57b9 and the candidates' described private
amateur data. The media remains local; official availability is not a general
redistribution or commercial licence. Training-source independence remains
subject to the author-only provenance limitation above.

Before inference, every 20th frame from 0 through 280 was selected (15 frames).
Native review accepted 12 visible small white-ball positions; frames 60,160,240
remain uncertain. Matching tolerance is unchanged at 12 pixels.

| Model / mode | Hits / 12 | Detector ms/view |
| --- | --- | --- |
| Existing YOLO11n whole / 0.1 | 5 | 6.37 |
| Existing YOLO11n native grid / 0.1 | 11 | 52.52 |
| Reco whole / 0.1 | 0 | 68.97 |
| YOLOv9 whole / 0.2 | 1 | 27.93 |

Nine unmatched output crops on accepted frames were reviewed. Five old-model
whole-frame candidates are clothing/limb errors. Four Reco candidates lie near
advertising or beyond the touchline and may be real spare balls; they are NOT
the in-play ball and are not all labeled semantic non-ball false positives.
The native-grid baseline has no additional unmatched candidate on these 12
accepted frames. These small selected samples are not full-clip accuracy.
The new candidates are not promoted over the existing native-grid option.

The YOLOv9 author's example uses direct square resizing, whereas the platform's
standard path uses letterboxing. A separate CPU ONNX reference checked that
published resizing recipe: at 0.2 it still finds 0/25 Alfheim and 0/12 broadcast;
at 0.1 it finds 0/25 and 4/12. Thus this alternative preprocessing does not
reverse the replacement decision. Results are retained separately rather than
retroactively replacing the frozen primary configuration.

## Six-camera speed experiments

The ISSIA six-view fixture remains separate from the restricted Alfheim data.
An unchanged 100-group cached-detection replay was used for three alternating
DirectML/CPU ReID repeats; first 25 groups are warm-up. Every repeat extracts
666 fresh descriptors and reuses 3950 cached descriptors, with no sampling or
refresh reduction. CPU settings use the existing four-thread implementation.

| Repeat | DirectML ReID ms | CPU ReID ms | DirectML fusion ms | CPU fusion ms |
| --- | --- | --- | --- | --- |
| 1 | 67.30 | 58.17 | 87.31 | 82.91 |
| 2 | 78.80 | 49.19 | 101.63 | 72.42 |
| 3 | 69.66 | 55.78 | 90.02 | 80.79 |

Median ReID time drops about 20%, fusion about 10%. This is a fusion-only
microbenchmark, not end-to-end FPS or proof CPU is always faster. A separate
safe ONNX FP16 conversion was also tried (float32 external IO, graph checked),
but its single probe was slower: ReID 104.41 versus 77.06 ms in the FP32 probe.
FP16 is rejected for this setup; originals are not overwritten.

### Full paired CPU/GPU check: CPU not adopted

Both configurations processed all 750 six-view groups without skips. Full
pipeline mean/P95 were 285.66/382.75 ms with DirectML ReID versus
300.33/431.67 ms with CPU ReID. The CPU microbenchmark advantage did NOT carry
through to complete pipeline latency; CPU is not promoted as a speed fix.
This is one full run per configuration, not repeated production acceptance.
Both retain 59/76 ball hits and zero hits in 100 frozen static-mark negatives.
The strict verifier confirms identical personnel track boxes, confidence, local
IDs, roles and per-frame fresh/cache counts. Selected identity truth remains
1728/1740 observations, 858/870 complete positive pairs, zero labeled duplicate
pairs and false merges, and five stable trajectories. This is not full-roster
identity validation. See provider_gpu18_* and provider_cpu18_* artifacts.

### Static-batch candidate

Since a backend-only change did not improve the full run, isolated FP32 ReID
variants with declared batch sizes 8,16,32 were created. Only input/output batch
shape metadata changes; graph operators and parameter tensors are unchanged.
The existing cross-camera SDK pads a final partial batch and discards padding
outputs. These variants are for the cross-camera appearance-batch interface,
not the separate single-camera Observe/jersey interface.

A real-model test compares two actual camera/player crops across 33 requests,
checks output order, expected chunk counts, retained descriptor counts and
cosine-distance error below 1e-5 for all three sizes. It passes. The first
100-group probes give ReID/fusion means of 53.05/98.74 ms (batch8),
30.03/75.93 ms (batch16), and 54.07/104.99 ms (batch32). Batch16's complete
global-target and unresolved-observation JSON matches the dynamic baseline for
all 100 groups. Effective fresh/cache counts stay at 666/3950, but padded
inference slots do add computational work; they are not extra physical people.
Batch16 was selected for the alternating repeats and full six-view run below,
not promoted on the strength of this probe alone.

### Static16 repeat results

Three alternating dynamic/static16 probes, with identical effective 666 fresh
and 3950 cached descriptors per run, gave the following times:

| Repeat | Dynamic ReID ms | Static16 ReID ms | Dynamic fusion ms | Static16 fusion ms |
| --- | --- | --- | --- | --- |
| 1 | 170.57 | 29.77 | 216.95 | 76.30 |
| 2 | 171.04 | 43.31 | 214.97 | 100.58 |
| 3 | 192.90 | 31.03 | 245.09 | 81.40 |

Dynamic-batch timings vary substantially across this session, including earlier
70-ms probes. These microbenchmarks must not be used to claim the same percentage
gain in the complete platform. The evidence is consistent with more favorable
DirectML runtime specialization/utilization at a stable batch shape, but no
operator-level GPU profiler has established the exact driver mechanism. Static16
uses 112 model calls and 1792 padded slots versus 102 dynamic calls for 666 valid
descriptors in this fixture. It is not faster because it computes fewer people.

## Completed final paired six-view run

Following the interrupted attempt, static16_retry18 and dynamic_retry18 each
completed all 750 timestamp groups / 4500 camera images. Same QA executable and
football DLL, same source frames and parameters, same original detector weights,
same descriptor refresh rate. Only the cross-camera ReID model batch declaration
differs. Processes ran sequentially; no other inference process from this task
was active. The desktop host was not locked down, and these are one full run
per configuration, not three production-length repetitions. Initial 25 groups
are excluded from timings.

| Metric | Dynamic ReID model | Static16 ReID model |
| --- | --- | --- |
| Mean six-view group ms | 241.85 | 215.59 |
| P95 six-view group ms | 324.97 | 302.42 |
| Frozen visible ball points | 59/76 | 59/76 |
| Frozen far ball points | 1/17 | 1/17 |
| Frozen static-mark false frames | 0/100 | 0/100 |
| Dropped input groups | 0 | 0 |

Mean group time is reduced about 10.9%; P95 about 6.9%. This is roughly
4.64 six-view groups/s, NOT 25 groups/s and not a live-camera latency claim.
The detector itself was not improved by this ReID optimization.

Recorded stages explain the bounded end-to-end gain: ReID model execution
averages 66.18 to 11.66 ms, while complete appearance sampling is 70.28 to
20.08 ms and fusion wall time 95.14 to 49.67 ms. Preprocessing rises from
2.33 to 6.37 ms due to padding, and detector/tracker wall time varies from
106.08 to 115.60 ms in the paired runs. Model-only speedup is therefore not
presented as whole-platform speedup.

The strict 4500-image verifier passes: personnel boxes, confidences, local IDs,
roles and per-frame fresh/cache counts are identical. In addition, full parsed
global_targets_json, unresolved_observations_json and identity_aliases_json
match on ALL 750 groups, not only their candidate counts. Selected physical
identity truth remains 1728/1740 observations, 858/870 complete positive pairs,
zero labeled duplicate/false-merge pairs and five stable trajectories. Twelve
missing-view pairs remain; no full-roster identity or whole-match accuracy is
claimed.

The fixed16 pack is at
D:/codex/football-node-qa/independent_20261117/reid_fixed16, for the existing
cross_reid_model folder setting only. It is not installed or made the default.
Do not use it through the separate single-camera Observe/jersey interface.
Original model SHA256:
3F8967B0D790F6F6B97CB761751ADA5A97280928FA0DED65C6947041DF4CC568.
Static16 model SHA256:
A988F07864DA89A8A76D80E20BA3C0B55CE943A20AF941B1C5B44DAEDE4C3B3A.
Evaluated football DLL SHA256:
E7C5E5392909F6C77B38E5E4FB07F2E597648C4559E2B96993094115F7894999.

Final verification, score, identity, full-association and stage-comparison JSONs
are under acceptance_20261116 with static16_retry18/dynamic_retry18 prefixes.
The verifier also confirms the protected daily industrial source/executable
hashes and frozen acceptance-criteria hash remain unchanged. No daily program,
desktop entry, industrial source, model selection or user recipe was replaced.

## Decision

Keep existing detector weights. The two author-declared independent candidates
failed the independent small-ball tests and are not replacement recommendations.
Retain the fixed16 ReID variant as a hardware-tested optional performance
experiment, with original files preserved. CPU-backend and FP16 attempts are
not promoted. Overall production acceptance still fails: independent far-ball
recall, exhaustive precision, full-roster identity truth, real-time throughput
and repeated long-run testing remain incomplete or below target.

## Regression status

Build and full suite: 647 passed, zero failed/skipped, with real-model flags
enabled for the new post-NMS model, heatmap model, ReID batch and fixed-batch
fixtures, including the new fixed8/16/32 feature/order test. No UI was changed
and no GUI acceptance is claimed.

The first final static/dynamic paired execution was interrupted by a tool-session
reset: dynamic_final18_batch_gpu_frames.jsonl stops at frame2182 and the second
process never started. It is retained as PARTIAL, excluded from acceptance and
not overwritten. New retry artifacts use different names. Model-only microbench
success does not substitute for this missing full comparison.

All raw media hashes, fixed sample rules, accepted/uncertain decisions, model
outputs, review sheets, negative classifications and timings are retained at
D:/codex/football-node-qa/independent_20261117. Do not publish that media directory.
