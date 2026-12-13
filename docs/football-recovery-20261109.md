# Football identity recovery, 2026-11-09

## Scope

Football plugin 1.6.1 only. Industrial YOLO, shared ByteTrack, SDK and host executable are unchanged. ReID and jersey recognition remain optional and disabled by default. Research model licensing restrictions from the 1.6 report still apply.

## Root cause and fix

The installed ByteTrack.NET 1.0.0 LAPJV wrapper pads a rectangular assignment matrix with half-limit costs, including its dummy-to-dummy block. On the observed one-row recovery matrix `[0.3444866321, 0.2256448790, 10, 10, 10, 10, 10]`, `Solve(matrix, 0.25)` returns unmatched although the unique admissible candidate costs 0.2256. A failing unit test reproduced this before the fix.

Source: [installed package revision, Lapjv.cs](https://github.com/arturbuszka/ByteTrack.NET/blob/cc5965d8a14e06ca4f1a63f87423a09df06255ce/src/ByteTrack/Matching/Lapjv.cs).

Football appearance recovery now uses its own mutual-distinct-best matcher with the original 0.25 limit and 0.08 bidirectional ambiguity margin. This does not alter the package, industrial tracking, appearance model, spatial gates or jersey voting. Ambiguous candidates remain unmatched; no synthetic boxes are produced.

Correction to the earlier report: raw cosine similarity alone was insufficient to diagnose ambiguity. A visually similar competitor failed the spatial/colour gate and had final cost 10. The actual valid cost matrix exposed the assignment defect; it was not necessary to relax the appearance threshold.

## Same-video controlled comparison

Video: `runs/football_acceptance/0bfacc_0.mp4`, 1920x1080, 25 FPS. Actual images and identical cached model detections are used. The selected player's detections are removed for frames 130..160 (31 frames) or 130..180 (51 frames). Identity is checked before and after the gap. Both tests assert the exact number removed and retain the original ID when identity recovery is enabled.

| Gap | Before fix, ReID | After fix, ReID | After fix, ReID + jersey | ReID disabled |
| --- | --- | --- | --- | --- |
| 31 frames | 9 -> 31 | 9 -> 9 | 9 -> 9 | 9 -> 31 |
| 51 frames | 9 -> 35 | 9 -> 9 | 9 -> 9 | 9 -> 34 |

These are two controlled dropout cases, not a labelled natural-occlusion benchmark, IDF1 score or guarantee for all players. Jersey recognition did not need to provide a confirmed number for this recovery.

Evidence: `D:/codex/football-node-qa/recovery_v17/fixed31/dropout_summary.json` and `fixed51/dropout_summary.json`. `VISION_REQUIRE_RECOVERY=1` enables the strict recovery assertion in `RealVideo_ControlledMissingDetectionComparison`.

## Duplicate personnel

Actual frame 177 contains nearly identical referee/player boxes at approximately (1704, 860), with confidences 0.860 and 0.397. Class-specific NMS leaves both. Football-only postprocessing now retains the higher-confidence personnel candidate if IoU >= 0.8, centre offsets <= 15% of the smaller dimensions, and both dimension ratios <= 1.25. Nearby but distinct players are retained. This resolves duplicate hypotheses, not necessarily their correct role classification under severe occlusion.

Replaying 650 cached frames removed 70 duplicate candidates in 69 frames; ball candidates were unchanged. Actual-frame, nearby-player and ball-preservation tests cover this path. New output value: `person_duplicates_removed`.

## Ball experiment: rejected

Reference implementation: [Roboflow soccer pipeline](https://github.com/roboflow/sports/blob/main/examples/soccer/main.py) separates ball detection with tiled search. We tested periodic full-frame search in fast mode even when a local anchor exists, without lowering confidence or fabricating ball observations.

| Video, frames 100..749 | Fast baseline: candidate frames / multi-candidate frames | Experimental periodic search | Mean / P95 ms, baseline -> experiment |
| --- | --- | --- | --- |
| 0bfacc_0 | 482 / 26 | 469 / 23 | 40.93 / 46.77 -> 58.57 / 127.55 |
| 2e57b9_0 | 469 / 25 | 478 / 30 | 51.84 / 56.18 -> 65.30 / 135.89 |

Both 650-frame runs completed, but candidate coverage is not ball recall. Extra candidates can be false positives, and ball tracking/possession can remain unavailable. The experiment did not improve both clips and was reverted. Timing is local detector/tracker/analysis processing, not end-to-end live-camera FPS; the historical first baseline was not a same-session timing run.

Second clip was downloaded from the [Roboflow official setup script](https://github.com/roboflow/sports/blob/main/examples/soccer/setup.sh), [public download](https://drive.google.com/uc?id=19PGw55V8aA6GZu5-Aac5_9mCy3fNxmEf), into `D:/codex/football-node-qa/recovery_v17/2e57b9_0.mp4`. It is a different broadcast match with moving camera, blue/white kits and a blacked-out broadcast overlay. At frame 200 the visible ball at approximately (1426, 629) was detected at confidence 0.748. This is an inspected example, not aggregate labelled accuracy.

The existing audit's red/white team configuration is not calibrated for this blue/white clip. Its possession/team statistics must not be used as validation; only detection/tracking execution and candidate measurements are compared here. No claim of reliable possession, goals or fully resolved ball misses is made.

## Checks and remaining work

Focused football regression: 72 tests passed before the release version bump. Full serial regression: 574 passed, zero failed. The staging and actual football projects both built with zero errors and two warnings. `git diff --check` passed for the affected paths. No UI controls or layout changed in this update; no new GUI visual acceptance is claimed.

After the user closed the running platform, only the installed football DLL, dependency manifest and plugin manifest were replaced with 1.6.1. All three installed file hashes matched their build outputs. Backup: `D:/codex/node-debug-backups/football-recovery_20261109/`. The hashes of industrial `YoloNode.cs`, shared `ByteTrackNode.cs`, host EXE and host DLL were unchanged before/after deployment. The desktop entry and host filenames were not changed.

Post-deployment acceptance explicitly loaded the actual `bin/Debug/net8.0-windows/plugins` directory, created and executed the football event node without rebuilding the host: one test passed. Test processes completed and released their resources.

Remaining work: manually label ball positions and difficult same-team occlusions on both clips, score true ball recall/false positives and ID switches, then evaluate a dedicated ball model and adaptive native-resolution search. A larger gallery or lower ReID threshold must not be adopted without checking same-kit false reassociations. [Deep SORT nearest-neighbour gallery reference](https://github.com/nwojke/deep_sort/blob/master/deep_sort/nn_matching.py).
