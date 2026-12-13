# Football Physical-Identity Audit, 2026-11-16

## Scope and Protocol

The same six ISSIA sources and two continuous windows were retained: zero-based frames 1960..2119 and 2360..2519, 320 synchronized groups and 1920 camera images. Native-resolution decoded PNGs are used by the actual C# football detection, tracking, ReID and fusion nodes. No frames, raw detections, local IDs, models or calibration were changed to improve scores. This is not native six-AVI playback or UI acceptance.

Acceptance is based on anonymous event-local physical-player correspondences, distinct-person negatives and temporal anchors, not the total number of candidate IDs. No named identity, globally reliable XML ID, jersey OCR ground truth, or cross-clip identity bridge is assumed.

Manual pixels were inspected before matching the corresponding new anchors to predictions. Main labels were expanded iteratively after initial scoring, and the 1980 crossing anchors reuse prior independent review; these are development labels, not a blinded held-out benchmark. Uncertain composite silhouettes are excluded from binary truth assertions. No original images were edited and no media was published.

## Manual Evidence

Two complementary audits cover all six cameras:

- `D:/codex/football-node-qa/identity_audit_main_20261114/labels.json`: seven midfield players, including four same-team white players and three blue players; 52 approximate visible-center observations across cameras 3/4 and frames 1980, 2005, 2015, 2040 and 2100. Not every player has every anchor. Full-resolution frames and 5/20-frame contact sheets provide context; only the recorded anchors are scored.
- `D:/codex/football-node-qa/identity_audit_20261114/independent_labels.json`: independent review of 26 source PNGs through full frames/native-pixel crops, focused on cameras 1/2 and 5/6, plus a camera-3/4 pose anchor. Seven same-person pairs, five different-person pairs, one explicitly uncertain candidate, and eight three-sample camera-local goalkeeper anchors. No predictions were read when these labels were made. See the adjacent `audit.md` for precise inspected files and limitations.

Different-person negatives include simultaneous same-team people, opposite-goal goalkeepers, blue/white dyads and a rejected kit-color-only correspondence. They are not a balanced set of hard negatives or comprehensive coverage of every outfield player.

## Identity Results

| Check | Frozen original baseline | Previous candidate | Current candidate |
| --- | ---: | ---: | ---: |
| Midfield same-person pairs unified | 26/26 | 26/26 | 26/26 |
| Midfield different-person pairs mismerged | 0/63 | 0/63 | 0/63 |
| Midfield stable sampled trajectories | 4/7 | 7/7 | 7/7 |
| Midfield IDs reused across distinct labeled people | 1 | 0 | 0 |
| Independent same-person pairs unified | not rescored here | 7/7 | 7/7 |
| Independent different-person negatives | not rescored here | 4 decidable, 1 unmatched | 4 decidable, 1 unmatched |
| Independent goalkeeper camera-local anchor sequences stable | not rescored here | 8/8 | 8/8 |

Across the two audits, 33 same-person pairs are correctly unified, and 67 of 68 different-person pairs are decidable with no observed false merge. One negative remains unmatched: R01 camera-6 nearest raw center is 12.745 pixels from the manual center, outside its fixed 12-pixel tolerance. It is **not** counted as a correct negative, an established detection miss, or a mismerge. The separate uncertain U01 is excluded from these binary denominators. No tolerance was relaxed to force success.

The frozen baseline reuses ID 7 first for the white crossing player and later for the blue crossing player; crossing IDs also change 7 -> 51 and 15 -> 7. The near-touchline white changes 12 -> 147. The current candidate retains the seven event-local trajectories, including crossing white 5, crossing blue 13, midfield blues 16/17, center white 2, far white 18 and near white 10. These are sparse sampled trajectories, not proof of uninterrupted ID correctness between anchors.

The previous candidate already passes these manual samples. **No additional measured identity-accuracy gain on this real-video labeled sample is attributed to the new guard.** The new evidence verifies retained behavior and exposes baseline identity reuse; it does not justify a whole-match accuracy percentage.

## Narrow Algorithm Change

A previously skipped constructed fusion case was enabled and observed failing: two people recently visible separately in the same camera could be aliased when remaining cross-view observations overlapped in projection.

The football fusion now checks short-lived, same-view separation evidence before combining otherwise compatible clusters. It requires distinct local IDs observed at the same previous timestamp, confidence at least 0.5, and evidence no older than 0.12 seconds. The separation allowance is the existing association radius plus 20 m/s times elapsed time, an explicit engineering allowance for noise and two people closing at 10 m/s each, not a universally valid physical guarantee. Pair decisions are cached within the update.

This is **not** a permanent cannot-link graph. Evidence expires, and a new test confirms it does not prevent later reassociation. Existing appearance, role, team, geometry, ambiguity and one-observation-per-camera checks remain. No roster cap or forced merge was added. The diagnostic `recent_separation_rejections` counts unique prior-ID pairs rejected in an update, not proven real-video mistakes prevented.

The formerly skipped constructed case now passes, along with the expiry test. This narrowly addresses the tested case; it does not establish that all previously co-visible identities can never be falsely merged, especially after evidence expires or local tracking fails.

## Continuous Run and Recovery

`truthguard_batch_gpu_frames.jsonl` contains all 320 ordered groups. Verification confirms zero raw-box difference, unchanged classes/local IDs, exact observation accounting, all 579 tentative person observations still unresolved, and the recorded daily industrial-file hashes unchanged.

The new guard reports 150 rejected prior-ID pairs across the run; those decisions lack exhaustive human adjudication and are not counted as 150 avoided errors. Candidate IDs are 113/94 across the two clips, total 207 versus the previous 206. This is not an acceptance metric and is not described as accuracy regression or improvement by itself.

Actual full-run mean is 392.40 ms per six-frame group, P95 539.37 ms, versus the previous run's 310.39/439.85 ms. ReID sampling time also rose (137.02 versus 115.91 ms/group). These single runs do not isolate algorithm overhead from runtime variance. **A speed improvement is not established; the observed run is slower.** Six cameras at 25 groups/second is not achieved.

Separate controlled real-frame two-view dropout tests remove one actor's observations for 31 or 51 frames and force a new local ID on return. Both recover global ID 11 -> 11 on the first expected return frame, 2411/2431, without assigning the original ID to another actor during the missing interval. These are injected observation dropouts, not confirmed natural long full occlusions. The natural crossing supplies only short partial-occlusion evidence.

## Engineering Verification and Limits

Full affected engineering build/test run: **630 passed, zero skipped, zero failed**. The two existing nullable warnings in `FootballCameraMotion.cs` remain. The raw/classified confirmation-state tests, short-time separation test, expiry test, and earlier 31/51 recovery unit tests are included. No GUI interaction or live-camera acceptance was performed.

Only football module code, football tests, audit helpers/labels and this report were changed for this iteration. The daily industrial application was not replaced; protected industrial YOLO/ByteTrack sources and application EXE/host DLL match their recorded hashes. No GitHub push, media upload or model training was performed.

Evidence roots:

- `D:/codex/football-node-qa/identity_audit_main_20261114`: `score_truth.py`, `score_independent.py`, `original_baseline.json`, `truthguard.json`, `independent_truthguard.json` and manual labels.
- `D:/codex/football-node-qa/continuous_20261114`: `truthguard_batch_gpu_frames.jsonl`, `truthguard_evaluation.json`, `truthguard_drop31.json`, `truthguard_drop51.json`, `truthguard_verification.json`.

Remaining work is longer, denser, independently annotated outfield coverage, natural long occlusion/reappearance, adjudication of the rejected pairs and marking/ball errors, and controlled repeated speed measurements. Whole-match zero duplication, IDF1/HOTA accuracy and production readiness are not claimed.
