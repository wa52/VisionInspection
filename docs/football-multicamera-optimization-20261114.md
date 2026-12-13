# Multi-camera football optimization and paired-video results

Date: 2026-11-14. Development build only. Industrial detection sources, SDK, host binaries, active recipes and original media/models were not modified. No application release or deployment was performed.

## Changes

All runtime changes are confined to `Modules/Football`:

- Keep camera-local identity history for five seconds instead of overwriting it when a view temporarily disappears. Reconcile confirmed split identities onto the older global ID; emit `identity_aliases_json` so consumers need not count aliases as new people.
- Cache pitch projections per frame. For bounded footpoint disagreement, optionally check triangulated body centers, realistic torso height and reprojection consistency. Continue to enforce one observation per camera, role/team compatibility, complete-link consistency and ambiguity rejection. Never merge nearby targets solely to reach 22.
- Add optional cross-camera ONNX ReID using the existing football identity model. Appearance can recover new local IDs, reject strong contradictions and help bounded cross-view matching. Similarity margins and spatial constraints remain required. Default is OFF; model licensing is not cleared for a commercial deployment here.
- Quarantine ground-level, motion-unconfirmed candidates near configured penalty spots. Preserve the observations in `unresolved_observations_json` and `suspected_field_mark_json`; do not permanently mask the region. Moving or airborne balls can remain/recover confirmed candidates. The guard can be disabled for manual inspection.
- Add independent `FootballCameraBatch` plugin node for 2..6 synchronized image sources: separate detector/tracker state per camera, bounded parallel scheduling, CPU/DirectML selection and existing fusion output. Intermediate native images are released after all workers join, including error paths. No global thread settings or industrial engine scheduling were changed.
- Correct calibration parameter metadata to the host-supported `path` control, which selects the existing file-browser route. No custom application editor layout was changed or visually accepted in this task.

The parallel node uses the same football detector/model parameters, not a reduced image size or a silently higher detection threshold. CPU intra-op default is 1 for this new node only; the existing football detector default remains 0. GPU and ReID remain explicit choices.

## Red/green diagnosis

Concrete regression cases were run failing before fixes, then passing:

1. Two camera-local observations briefly split into two global IDs, then geometrically reunite: the old code could allocate a third ID.
2. One camera disappears while another sees nearby people; when the first returns, overwriting the remembered member list caused unnecessary new IDs.
3. A painted penalty spot observed in two cameras passes triangulation and was accepted as a football.
4. New local IDs near two existing people cannot be resolved by position alone, even with distinctive supplied appearance evidence.
5. A reused local ID or unique-nearest fallback must not override a strong appearance contradiction.
6. Bounding-box footpoint bias can separate valid cross-view observations despite consistent body triangulation.

The final dedicated suite also covers real-ball motion/airborne cases, disabling the mark guard, model-independent node defaults, unknown observations, timestamp skew, repeated streams, no roster cap and multiple distinct balls. Final complete regression: **614 tests passed**, including **26 multi-camera cases**. The module builds; two pre-existing nullable warnings in `FootballCameraMotion` remain.

## Paired Test Material

Same six ISSIA videos and native-size PNG extracts as the previous evaluation: 69 synchronized groups / 414 camera images, frames 350..650 every 5 frames plus 1174, 1400, 1790, 2000, 2230, 2400, 2442, 2456. This is sampled footage, not every frame or a whole match. Cameras 2/6 were corrected once during extraction; C# fusion was configured not to flip those PNGs again.

Main model is the unchanged `football_model_comparison/memryx/best.onnx`; ball refinement is the unchanged `football_ball_models/yolo11n/best.onnx`. Optional identity model is `D:\codex\football-node-qa\reid_models\osnet_soccernet\reid.onnx`. No weights were retrained or replaced.

Hardware inspection identified NVIDIA GeForce RTX 5060 Laptop GPU. DirectML was selected explicitly. ONNX Runtime warned that some ReID operations remain assigned to CPU; these are not pure-GPU timing claims. Final speed runs were separate from the regression-test load. Model loading is outside measured frame-group time, as in the previous baseline; first-run kernel warm-up is included.

## End-to-end Speed

Times include PNG read/decode, detector, per-camera tracking, fusion, preview clone and optional ReID; exclude model loading, GUI drawing and JSON log serialization/storage. A group means all six cameras, not one image.

| Mode | Mean ms / group | Median ms | P95 ms | Synchronized groups/s |
| --- | --- | --- | --- | --- |
| Previous serial CPU, actual baseline | 4641.9 | see previous raw log | see previous raw log | 0.22 |
| Final parallel DirectML, ReID off | 201.8 | 194.8 | 250.6 | 4.95 |
| Final parallel DirectML, ReID on | 628.5 | 615.6 | 693.9 | 1.59 |

Fast mode is approximately 23 times faster than the previous serial CPU baseline. The difference combines backend selection and bounded parallel execution, not a fusion-only optimization. All 414 per-camera, per-class tracking observation counts matched the original detector/tracker run in the checked initial GPU comparisons; final checks are recorded below. This is not proof that every confidence/coordinate bit is identical.

Final automated comparison (`compare_optimized.py`, exit 0) checked both final runs: all 69 expected groups and six cameras present; zero per-class count mismatches and zero local-ID-set mismatches over 414 camera frames; maximum matched bounding-box coordinate difference from the CPU baseline 0.0003663 pixels. Every input observation appears exactly once as a target member or pending observation, no target repeats a camera, per-frame global IDs are unique, and quarantined mark observations remain pending. These are protocol/inference parity checks, not proof of physical identity correctness. `optimization_summary.json` records the results and protected industrial hashes.

Six cameras at 25 FPS require 25 complete groups/s. Neither mode meets that full-frame real-time target. The sample interval of five video frames must not be presented as processing all source frames. ReID trades throughput for less identity fragmentation, so it remains optional rather than silently enabled.

## Identity and De-duplication

For identity comparison, retain the prior 2.5 m replay as the parameter-matched baseline. The raw CPU latency above came from the earlier actual model run; the 2.5 m baseline is a cached association replay, not a separately timed end-to-end CPU rerun.

| Same first 61 sampled groups | Distinct emitted candidate IDs, all roles |
| --- | --- |
| Previous 2.5 m association | 520 |
| Final geometric/history/body association | 230 |
| Final optional cross-camera ReID | 189 |

These are fragmentation proxies, NOT counts of physical participants, audited ID switches, IDF1 or HOTA. Reductions can also hide wrong merges without adequate ground truth. ReID reduced this proxy by about 64%, but 189 still demonstrates that whole-sequence identity stability is not solved. Alias events remain available; counts above do not retroactively collapse them.

Same sparse manually reviewed positives: nine player pairs (four tuning-frame pairs plus five previously held-out pairs), one football pair and one medium-confidence referee example. Final modes resolved all nine reviewed player pairs and the football pair, with no incorrect merge among reviewed player identities. This is not a full-scene accuracy percentage. The referee example is associated across views but still mislabeled player when raw detector roles are used; color-classified upstream input can help, as the previous separate experiment showed, but was not silently enabled here.

Independent pixel review in `football-multicamera-optimization-visual-audit-20261114.md` found no remaining cam3/cam4 singleton duplicate groups in frames 2000/2400 of the inspected replay. It confirmed a red official mislabeled player and two adjacent, distinct carrier/pursuer players that must not be merged. This does not establish all-camera/all-frame duplicate-free operation. Candidate player ranges remain 19..31 in fast mode and 20..30 with ReID; they are not validated totals.

## Penalty-spot Result and Tradeoff

At frame 2000, the old pipeline emitted two football candidates: a real football observed by cameras 3/4, and the penalty-spot paint observed by cameras 1/2. Both are geometrically self-consistent. Final modes retain only the real football as a confirmed candidate at approximately pitch (6.80,15.10); the two paint observations remain explicitly pending. No one-ball cap was introduced.

Across 69 groups, the guard quarantined 12 observations. Only the frame-2000 paint example was positively reviewed as paint; do NOT report all 12 as proven false positives. A genuine stationary ball at a penalty spot is visually ambiguous under this geometric/motion guard and also remains pending without additional appearance or manual evidence. The guard is not a trained paint-versus-ball classifier. Tests show that plausible motion, airborne height and the disable switch do not permanently erase a real ball.

Frame 585 still emits two football candidates, including the previously unreviewed near-goal candidate. Other false positives and ball misses remain unquantified. No whole-match ball recall or precision claim is made.

## Reproduction and Artifacts

Standalone harness: `D:\codex\football-multicamera-qa\MultiCameraQa.csproj`. Data/results directory: `D:\codex\football-node-qa\multicamera_20261114_detection`.

```powershell
dotnet run --project D:\codex\football-multicamera-qa\MultiCameraQa.csproj --no-restore -- --batch-node --gpu --tag final
dotnet run --project D:\codex\football-multicamera-qa\MultiCameraQa.csproj --no-restore -- --batch-node --gpu --cross-reid --tag final_reid
```

Original `frames.jsonl` and `replay_2.5.jsonl` were retained. Final outputs are `final_batch_gpu_frames.jsonl`, `final_reid_batch_gpu_frames.jsonl`, `score_final_fast.json` and `score_final_reid.json`. Earlier isolated history/body/ReID replays and CPU/GPU stage profiles are retained separately. The dataset's C# AVI decoding limitation is unchanged: this is a real-video-frame algorithm test through the actual C# plugin nodes, not live six-stream capture/UI validation.

No GUI acceptance, process interruption, desktop entry update, public media upload, GitHub push or production replacement occurred. Original industrial YOLO/shared ByteTrack/host EXE/host DLL hashes are unchanged. Data/model redistribution and commercial rights remain unverified.

## Remaining Acceptance Work

Need longer, densely labeled cross-camera trajectories including close same-team crossings and occlusion, plus role labels and ball hard negatives. Reconcile remaining ID fragments without incorrect merges; verify stationary penalty-ball foreground appearance rather than silently masking field paint; address other ball candidates and uncertain roles. Native/live acquisition, GUI controls and six-stream 25-FPS throughput require separate acceptance before release. Do not bump/deploy the everyday application as if these experimental candidate counts were authoritative.
