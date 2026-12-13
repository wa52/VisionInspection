# Football Continuous Six-View Evaluation, 2026-11-14

## Scope

Development changes are confined to the football module and its tests. No daily application replacement, industrial node changes, UI acceptance, or public media upload was performed.

The same ISSIA six-camera inputs were processed for frames 1960..2119 and 2360..2519: two separate continuous 160-frame clips, 320 synchronized groups and 1920 camera images per run. Each clip is 6.4 seconds at 25 fps. No frames were skipped. Native resolution was retained; cameras 2/6 were horizontally corrected once. Original videos and models were not modified.

The frozen baseline runtime is `D:/codex/football-continuous-baseline-20261114`. Its football DLL SHA256 is `B3DD9183174DC52FCD1E51E342FFE37D85698610A169E5DD638C30A3DE4728AB`. Runs used identical detection models/settings and OSNet SoccerNet ReID on the same RTX 5060 Laptop GPU through DirectML. Some ReID operations still fall back to CPU.

## Changes

- Cache eligible, visible local-track appearance samples for up to 400 ms. Motion, size, color, stream, time and image-dimension checks invalidate reuse. Tentative tracks and substantially occluded crops are excluded. Cache entries retain no native image resources.
- Retain a bounded, camera-specific historical appearance gallery: at most two descriptors per camera, five-second horizon. Invisible historical targets are not emitted as current observations.
- Prefer established cross-view correspondences within existing geometric, appearance, team and one-to-one constraints; cache repeated identity lookup work.
- Expose fresh/cached descriptor counts and ReID duration for diagnosis. A zero refresh interval retains per-frame extraction.

## Continuous Comparison

| Metric | Frozen baseline | Final candidate |
| --- | ---: | ---: |
| Frame groups / camera images | 320 / 1920 | 320 / 1920 |
| Mean group time | 504.69 ms | 336.49 ms |
| P95 group time | 550.35 ms | 471.87 ms |
| Fresh appearance descriptors | 14807 | 2435 |
| Cached appearance descriptors | 0 | 12372 |
| Distinct emitted candidate IDs, clip A | 166 | 184 |
| Distinct emitted candidate IDs, clip B | 203 | 207 |

Mean processing time decreased by approximately 33.3% (1.50x throughput). Fresh descriptor extraction decreased by 83.6%; this is not a measurement of ONNX invocation count. Timings include PNG loading, inference, tracking and fusion, but exclude model loading, log serialization and UI rendering. Throughput remains only about 2.97 six-frame groups/second, not 25 groups/second.

Candidate-ID totals worsened from 369 to 391. These are fragmentation/association diagnostics, not physical player counts. The iteration does not establish whole-clip zero duplication or globally improved identity accuracy.

Verification confirmed identical raw detections, classes and local IDs across all 1920 camera frames, with zero box-coordinate difference. Every observation was accounted for exactly once in fused members or pending observations. Global IDs are unique per output frame and each fused target has at most one member per camera; these structural checks do not prove physical identity correctness.

## Identity Evidence

Independent sparse pixel review covers three event-local trajectories and eight cross-view pairs; see `football-continuous-visual-audit-20261114.md`. Seven pairs are decidable and correctly associated in both runs. One pair contains a composite detector box covering two people and is uncertain, not a proven correct or incorrect merge.

Before/after IDs for the reviewed short natural crossing and visible control:

| Trajectory | Baseline | Final |
| --- | --- | --- |
| White crossing player | 7 -> 51 | 7 -> 7 |
| Blue crossing player | 15 -> 7 | 15 -> 15 |
| Isolated white control | 14 -> 14 | 14 -> 14 |

Thus raw-ID endpoint continuity improves from 1/3 to 3/3 in this small reviewed sample. Baseline alias canonicalization incorrectly collapsed two distinct reviewed people, so alias equality alone was not accepted as recovery evidence. This is not dense IDF1/HOTA evaluation or whole-match accuracy.

Separate controlled tests used real frames from cameras 3/4, removed the selected actor's detections from both views for 31 or 51 frames, and assigned a new local ID on return. Original pixels were not altered. These are injected observation dropouts, not naturally observed full occlusions or six-camera full-visibility tests.

| Dropout | Baseline return | Final return |
| --- | --- | --- |
| 31 frames | 14 -> 51 | 14 -> 14 |
| 51 frames | 14 -> 60 | 14 -> 14 |

The original ID was not emitted for another actor during either masked interval. Both final cases recover on the first expected return frame.

## Rejected Experiments and Remaining Risks

A hard historical co-observation exclusion rule passed a constructed case but regressed real-video association, producing a duplicate reviewed identity and breaking natural-crossing recovery. It was removed. Its counterexample remains an explicitly skipped known-unresolved test, rather than a claimed fix. A 120 ms refresh replay also worsened reviewed associations and was not adopted; replay timing fields must not be interpreted as measured end-to-end speed.

Whole-clip identity fragmentation, duplicate physical identities, role mistakes, missed balls and marking false positives remain unproven or unresolved. Longer annotated sequences and wider camera coverage are needed. Candidate-count caps are not used to manufacture a 22-player result.

## Verification and Reproduction

Full affected test build/run: **622 passed, 1 explicitly skipped known-unresolved case, 623 total**. Two existing nullable warnings remain in `FootballCameraMotion.cs`. This does not constitute GUI or live-camera acceptance.

The original daily industrial YOLO source, ByteTrack source, application EXE and host DLL retained their recorded SHA256 values. No deployment was performed.

Evidence root: `D:/codex/football-node-qa/continuous_20261114`:

- `baseline_batch_gpu_frames.jsonl`, `final_batch_gpu_frames.jsonl`: full continuous outputs.
- `baseline_evaluation.json`, `final_evaluation.json`, `manual_labels.json`: sparse manual scoring.
- `baseline_drop31.json`, `baseline_drop51.json`, `final_drop31.json`, `final_drop51.json`: controlled real-frame dropout diagnostics.
- `comparison_verification.json`, `verify_comparison.py`: parity, ordering, accounting, dropout and protected-file checks.
- `rejected_exclusion_batch_gpu_frames.jsonl`, `rejected_exclusion_evaluation.json`: rejected-rule evidence.
- `refresh120_replay_2.5.jsonl`: rejected cache-interval replay, not a speed benchmark.

The standalone driver is `D:/codex/football-multicamera-qa/MultiCameraQa.csproj`, using `--batch-node --gpu --cross-reid --dense --tag final`. AVI decoding currently uses external sequential extraction into unchanged-resolution PNGs; native six-video C# playback, full-match statistics, and UI interactions remain unverified.
