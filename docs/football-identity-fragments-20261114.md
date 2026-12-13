# Football Identity Fragment Diagnosis, 2026-11-14

## Reproduction

This follows `football-continuous-evaluation-20261114.md`, not a new dataset or changed detector. The fixed inputs are six ISSIA views, frames 1960..2119 and 2360..2519: 320 ordered groups and 1920 images. The original frozen baseline emitted 369 distinct candidate IDs; the previous development candidate emitted 391. These are diagnostic identities, not physical player counts.

`D:/codex/football-node-qa/continuous_20261114/fragment_diagnosis.py` reproduced the regression with an assertion failure. It traces first emission of each ID and whether any member already had a known camera-local track. No XML ID is assumed globally equal across cameras.

| Diagnostic | Frozen baseline | Previous candidate |
| --- | ---: | ---: |
| New player identities without previously emitted member tracks | 191 | 274 |
| New player identities on previously emitted member tracks | 112 | 49 |
| Existing local-track global-ID changes, all roles | 348 | 197 |
| Ball candidate IDs | 33 | 33 |

Thus the aggregate regression was not more repeated renumbering of existing tracks. It was primarily first-emission tracks receiving new identities rather than associating to historical identities, partly offset by improved continuity of existing tracks. Of the 191/274 player births without previously emitted members, 183/271 are first observations and 8/3 were previously pending. These categories are trace diagnostics, not ground-truth identity error rates. The change totals include 109/67 current-frame alias reconciliations respectively; not every change is an erroneous ID switch.

## Controlled Hypotheses

1. Stale cached ReID samples: disabled caching while retaining the previous association logic. Candidate IDs rose to 399, so per-frame extraction did not resolve the regression. The 400 ms visible-track cache remains enabled.
2. Sequential assignment permits a new observation to claim the identity of another continuing observation before the latter is processed. A minimal real fusion-class test failed before the fix. Prioritizing continuing candidates reduced total IDs to 374 and local-track global-ID changes to 154 in a full 320-group replay.
3. The historical appearance gallery compares all views and old poses indiscriminately. A same-view preference fixes a constructed lookalike case but alone did not improve the replay total beyond 374. A separate failing test shows a recently updated identity's old appearance can make a new local track ambiguous against another person.
4. Among competing continuing candidates, a conflicting single-view candidate can consume an identity before a mutually consistent multi-view candidate. Another minimal test reproduced this. Multi-view candidates now win the continuation tie, while all existing compatibility checks remain active.
5. **Confirmation-state contract violation:** 579 raw person observations carry the upstream `person_observed` (identity unconfirmed) state. The raw-input adapter ignored it and promoted detections to players solely by class name; the classified-input adapter dropped such observations instead. In the frozen baseline, 164 new IDs were born using only unconfirmed members; in the previous candidate, this rose to 251. This 87-ID increase explains much of the changed birth pattern, offset by reductions elsewhere. It is not evidence that all those detections were false: they were being counted before upstream confirmation. Both adapters now preserve these observations as unresolved, promoting them normally once upstream confirmation arrives. No raw detections are deleted.

## Implementation

Only the football module and football regression tests were changed in the platform. Visible continuing candidates are assigned before unmatched candidates, with multi-view candidates breaking continuation ties. Recent identities use current appearance, preferring the same camera when available. After more than 0.5 seconds without an update, bounded historical camera-specific galleries support recovery. If no current appearance is available, historical evidence remains available. The node adapter preserves upstream unconfirmed status as unresolved. Existing geometric, role, team, appearance contradiction, ambiguity, and one-to-one checks remain; no player-count cap or forced nearest-person merge was added.

Four new tests exercise the actual fusion class: new-track identity theft, cross-view historical lookalikes, stale recent-gallery ambiguity, and conflicting single-view continuation. A two-case node-level test additionally covers raw/classified confirmation-state preservation and subsequent promotion. All six cases were observed failing before their corresponding fixes. The previously documented co-observation exclusion conflict remains explicitly skipped and unresolved. Current-appearance selection plus continuation priority alone produced 375 IDs, not an improvement over priority alone; adding multi-view priority produced 385 IDs but fewer local ID changes (143). These probes do not establish a video-count benefit for every individual change.

## Evidence Location

All private video-derived outputs remain under `D:/codex/football-node-qa/continuous_20261114`. The no-cache probe is `diagnosis_fresh_replay_2.5.jsonl`; assignment-order and same-view probes are `priority_replay_2.5.jsonl` and `viewgallery_replay_2.5.jsonl`. `recentgallery_replay_2.5.jsonl` tests current-vs-historical selection. Replay records inherit baseline `elapsed_ms`; these fields are not speed measurements. Only a full detection-plus-fusion run is used for end-to-end timing.

## Final Continuous Model Run

| Metric | Original frozen baseline | Previous candidate | Final candidate |
| --- | ---: | ---: | ---: |
| Ordered frame groups / camera images | 320 / 1920 | 320 / 1920 | 320 / 1920 |
| Candidate IDs, clip A | 166 | 184 | 112 |
| Candidate IDs, clip B | 203 | 207 | 94 |
| Total candidate IDs | 369 | 391 | 206 |
| Local-track global-ID changes, including aliases | 348 | 197 | 123 |
| Changes explained by current-frame aliases | 109 | 67 | 62 |
| New identities with only unconfirmed members | 164 | 251 | 0 |
| Mean six-frame group time | 504.69 ms | 336.49 ms | 310.39 ms |
| P95 group time | 550.35 ms | 471.87 ms | 439.85 ms |

The final candidate emits 155 player IDs, 18 referee IDs and 33 ball IDs across the two independent clips. These are still far above a stable physical-identity roster. Ball identities were not improved in this iteration. A lower total is not a measured 47% reduction in physical duplicates: the major change is a corrected confirmation contract, not deletion of raw evidence or proof that every rejected tentative track was a false detection.

Final fresh/cached descriptor counts remain 2435/12372. Timings are actual full C# detection, tracking, image-loading, ReID and fusion measurements, not replay timings. Model loading, log serialization and UI are excluded. This is one same-machine run, not a repeated statistical speed benchmark; throughput remains about 3.22 six-frame groups/second, not six cameras at 25 fps.

All three manually reviewed event-local trajectories retain their own before/after raw IDs: white crossing 5 -> 5, blue crossing 13 -> 13, isolated white control 12 -> 12. Seven decidable cross-view pairs remain correctly unified, with no duplicate IDs or known-distinct alias conflict among that reviewed sample. One composite detector box at frame 1995 remains ambiguous. This is sparse manual validation, not exhaustive identity truth for all frames.

The controlled real-frame 31/51 dropout diagnostics are separate two-view observation-removal tests, not natural full occlusions. Both recover ID 11 -> 11 on the first expected return frame (2411/2431), without emitting the original ID for another actor during the missing interval. `confirmedfix_verification.json` confirms ordered coverage, zero raw-box difference, unchanged raw classes/local IDs, exact observation accounting, and all 579 tentative person observations retained unresolved rather than promoted. The recorded protected industrial file hashes are unchanged.

Final evidence: `confirmedfix_batch_gpu_frames.jsonl`, `confirmedfix_evaluation.json`, `fragment_diagnosis_confirmedfix_batch_gpu_frames.json`, `confirmedfix_drop31.json`, `confirmedfix_drop51.json`, and `confirmedfix_verification.json`. The intermediate full model run before confirmation repair is retained as `fragmentfix_batch_gpu_frames.jsonl`; it produced 385 IDs and is not the delivered candidate.

## Remaining Limits and Delivery

Whole-clip zero duplication and accurate unique physical-person counting are not established. Output frames still contain more than 22 player candidates in places, due to role/detection/association uncertainty. The manually adjudicated composite detection and known skipped co-observation conflict remain unresolved. No identity-count cap, forced aliasing, new training, model replacement or industrial-node edits were used.

The affected engineering suite builds and runs with **628 passed, 1 explicitly skipped known-unresolved case, 629 total**. Two pre-existing nullable warnings in `FootballCameraMotion.cs` remain. Six-source native AVI playback, GUI interaction, full-match identity metrics, and live-camera acceptance were not performed. Sequentially extracted original-resolution PNGs are used from the actual videos.

This is a development candidate only. The daily industrial application was not replaced, and no GitHub push or media publication was performed. Hash verification covers the daily industrial YOLO/ByteTrack sources, application EXE and host DLL.

Final football module SHA256: `2A52B91446BBA3DE197E378D6DB0F4C55996512BE1379358DD048A193293F7B3`.
