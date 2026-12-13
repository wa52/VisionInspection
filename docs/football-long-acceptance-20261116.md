# Thirty-Second Six-View Acceptance Work

## Status

**Not accepted.** This iteration fixes engineering targets, extends continuous processing to30seconds, adds dense selected-person/ball/mark review, and reduces detector allocation/copying. Far-ball detection has not improved, complete roster truth is still missing, and real-time performance is not achieved. The daily industrial application was not replaced.

Targets are in `football-acceptance-targets-20261116.md` and `D:/codex/football-node-qa/acceptance_20261116/criteria.json`, version1, SHA256 `09d46de2638b5aabe7a6cfbd6dc5929b4af831986d3f55e2e562b847d47446a5`. They were fixed before inspecting this comparison and not relaxed afterward. The executable gate rejects sparse clean samples, missing metrics and invalid denominators rather than converting them into success.

## Dataset and Review

The six original ISSIA AVIs provide zero-based frames1960..2709:750 uninterrupted groups and4500 camera images at25fps. Native sizes are retained, with cameras2/6 horizontally corrected once. All36 previously reviewed pixel anchors match exactly. Stream identity stays continuous across the old2200 split; there is no hidden mid-sequence tracker reset. Source videos/models remain read-only.

The following were manually inspected before scoring their new locations against predictions:

- One white player across **every one of750 frames in cameras3/4**,1500 selected-person observations. All ten150-frame native-pixel sheets were viewed. Camera3's visible jersey20, continuous motion, and camera4's matching reverse-view geometry/extended-arm sequence support identity. Local XML boxes propose centers; numeric XML equality is not accepted as proof. Centers are approximate, not independently redrawn exact boxes. No full natural occlusion was established for this player.
- Four other selected players in cameras3/4 for30 consecutive frames2005..2034,240 observations. This includes the same-team blue crossing. Eight native crop sheets were reviewed, including partial overlap, not a full disappearance.
- **76 accepted visible-ball points**:59 in camera3/4 frames2005..2034, plus17 far-ball camera3 frames2520..2549. All proposed native crops were viewed. Camera4 frame2033 and13 far-ball foot/ball-overlap frames remain uncertain. Empty camera4 far-window tiles are missing proposals, not evidence of ball absence.
- **100 stationary-mark negative regions**, cameras5/6 for50 consecutive frames1960..2009. Both crop sheets were viewed; moving goalkeeper limbs do not turn the stationary spot into a ball.

Prior sparse independent audits in cameras1/2/5/6 remain additional regression evidence, not dense30second truth. No complete full-frame/all-player annotation was completed. The4500-entry full-frame review queue remains pending even where a selected person's crop was reviewed. No IDF1/HOTA, whole-sequence person recall/precision or whole-sequence ball precision is inferred from this partial review.

## Implemented Changes

Only football module code and football tests were changed in the platform:

1. Scheduled global ball searches no longer stop indefinitely while an anchor exists. A real-model test reproduced the old failure and passes after repair. On global-search frames, a stale anchor's motion gate does not silently delete distant new candidates. Competing candidates still need downstream verification; this is not a one-ball cap or a claim of improved precision.
2. Already8-bit BGR inputs are borrowed read-only rather than cloned solely for normalization in the football detector and multi-view ReID adapter. Other channel formats retain conversion behavior.
3. Internal batch detection omits the unused detector preview clone. Public single-node execution still produces an independently owned preview.
4. Each detector/refiner reuses its own float input buffer. Contiguous float planes are copied directly into it instead of allocating three managed plane arrays and a new large tensor buffer per inference. The buffer is cleared on disposal. No new concurrent-call guarantee is implied; detector instances already contain per-stream mutable state and batch cameras use independent instances.
5. Camera diagnostics retain detector search mode, pass count, search tiles and detector duration, making the work performed inspectable.

Actual ONNX tests verify global reacquisition despite an anchor, unchanged input pixels, public-preview ownership, batch/public detection equality on the controlled input, buffer reuse and disposal. Industrial YOLO/ByteTrack implementations were not edited.

## Continuous Comparison

Every full run processes the same750groups/4500images without skipping. Warmup25groups are excluded from the displayed compute summaries.

| Metric | Frozen pre-change baseline | Search/copy intermediate | Final buffer-reuse candidate |
| --- | ---: | ---: | ---: |
| Mean six-frame group time | 467.64ms | 542.61ms | 358.73ms |
| P95 group time | 720.10ms | 762.13ms | 550.15ms |
| Accepted ball-point hits | 59/76 | 59/76 | 59/76 |
| Accepted far-ball hits | 1/17 | 1/17 | 1/17 |
| Mark-region false-positive frames | 0/100 | 0/100 | 0/100 |
| Selected-person observations matched | 1728/1740 | not combined-scored | 1728/1740 |
| Selected-person cross-view pairs complete | 858/870 | not combined-scored | 858/870 |
| Confirmed duplicates among labeled people | 0 | not combined-scored | 0 |
| Different labeled people falsely merged | 0/300 | not combined-scored | 0/300 |
| Selected trajectories retaining global ID | 5/5 | not combined-scored | 5/5 |

The selected white player retains ID10 throughout all750 timestamps through at least one accepted view;11 timestamps lack an accepted matched observation in the second view. Another missing view occurs for the blue midfielder at2014. Those12 incomplete cross-view pairs are not counted as complete successes. They do not mean the global ID was lost in the other view.

All4500 raw person-image results match the frozen baseline exactly in boxes, confidence, local IDs, role and team. Thus allocation optimization did not alter personnel inference/tracking input in this comparison. Selected-person success does not rule out merges with unlabeled people in other cameras.

The final observed mean is about23.3% lower than this run's baseline. **This is not the required three-repeat isolated benchmark.** Runtime warmup/thermal conditions vary, and contact-sheet preparation overlapped part of the final observational run. PNG loading, detection, tracking, ReID and fusion are included; original-AVI decoding, live queueing and UI presentation are not. Do not attribute the full timing difference solely to the buffer change or claim live25fps. The final observed throughput is only about2.79 six-frame groups/second.

## Ball Diagnostics and Rejected Interpretations

Restoring periodic search did not improve the fixed ball sample. A camera3 probe on frames2480..2559 compared the existing lightweight YOLO11n refiner and local Roboflow refiner, fast and native-resolution tiled modes:

- YOLO11n: fast1/17 far-ball hits; native0/17.
- Roboflow: fast1/17; native1/17.
- Approximate single-camera detector-only means were30.14/30.54ms for lightweight fast/native and55.68/59.64ms for Roboflow. These exclude input-file loading and model loading, are single probes without the formal repeated benchmark, and are not six-camera throughput.

The larger model/native mode was not installed or made default. No improvement is attributed to model size or tiling.

A separate **oracle-location diagnostic**, using accepted ball positions to center128/256/384/640 crops, produced0/17 hits for the lightweight ball-only model at confidence0.10 in each size. This uses truth to choose input regions, loses contextual information, and is **not** deployable inference or system recall. It shows that merely increasing search frequency or these crop scales did not solve the tested examples under this configuration; it does not prove that no model/context could identify them.

The accepted focused-ball recall remains77.6%, below the90% target. Whole-frame ball precision is unknown:100 reviewed mark regions do not establish the rate of shoe, spectator or advertising false positives elsewhere. Thresholds were not lowered to manufacture extra detections. No training on this evaluation sequence was performed.

## Checks and Remaining Work

- Full affected build/test suite: **632 passed, zero failed/skipped**. Some existing integration tests are environment-gated; separately, the two new ONNX model tests were explicitly executed with the real model configured and passed. Two existing nullable warnings in `FootballCameraMotion.cs` remain.
- Acceptance gate tests:7passed. `acceptance_result.json` is **FAIL**, with missing complete truth, natural recovery evidence and live latency, inadequate speed/repeats/isolation, and incomplete annotation coverage. Partial statistics are not substituted into full-sequence metrics.
-31/51frame controlled dropout recovery both pass:11 ->11 at the first expected return frame2411/2431. The reports are `D:/codex/football-node-qa/continuous_20261114/acceptance_final_drop31.json` and `acceptance_final_drop51.json`. These are two-view observation-removal tests, not natural long-occlusion acceptance or20natural events.
- Protected daily industrial YOLO/ByteTrack sources and application EXE/host DLL retain their recorded SHA256 values. The staging worktree already contained unrelated industrial edits; those were left untouched. No user changes were reverted, no daily application replaced, no original media/models overwritten, and no GitHub/media publication performed.

Full acceptance still requires complete multi-person truth across the six views, long natural occlusion/reappearance coverage, a far-ball model/input strategy that actually improves the held-fixed hard cases without excess false positives, and isolated repeated speed/live-input tests. This report deliberately does not declare those requirements complete.

## Evidence

Root: `D:/codex/football-node-qa/acceptance_20261116`.

- `criteria.json`, `gate.py`, `test_gate.py`, `acceptance_report.json`, `acceptance_result.json`.
- `extraction_manifest.json`, `full_frame_review_queue.jsonl`, `verification.json`.
- `baseline_batch_gpu_frames.jsonl`, `candidate_batch_gpu_frames.jsonl`, `final_batch_gpu_frames.jsonl`, corresponding score files.
- `identity_review_decisions.json`, `long_person_review_decisions.json`, `combined_identity_labels.json`, `baseline_long_identity.json`, `final_long_identity.json`, and the actual reviewed native crop sheets.
- `ball_review_decisions.json`, `mark_review_decisions.json`, crop sheets, `probe_ball_probe.jsonl`, `probe_large_ball_probe.jsonl`, `scale_oracle_probe.jsonl`.

Frozen pre-change runtime: `D:/codex/football-long-baseline-20261116`, football DLL SHA256 `16CB571FD6B8B0A0FE1B6CA3C6483E1F5AC03151070B4070F46DEBA625F8AC9A`.

Final football DLL SHA256: `3ADA309A675A3799783B1092F5165F97B58693F5EE9F343DC25C78912E5A686B`.
