# Six-camera football fusion: implementation and actual evaluation

Date: 2026-11-14. Status: experimental implementation and real-data evaluation completed; accuracy and real-time acceptance FAILED. Not installed over the user's everyday application.

This is the pre-optimization baseline. See [the subsequent optimization comparison](football-multicamera-optimization-20261114.md) for the latest implementation and measured results; original figures below are retained as evidence.

## Scope and implementation

Added `FootballMultiCameraNode` and `FootballMultiCameraFusion` inside `Modules/Football` only, plus registration and dedicated tests. No changes to industrial YOLO, shared ByteTrack, host, SDK, existing football detector/tracker/analysis implementation, desktop entry or user recipes.

The new node accepts two to six different upstream football tracking or classified-analysis sources, an author-format calibration JSON and optional horizontal-flip camera numbers. Calibration paths resolve relative to the plugin initialization base directory. All source images must retain calibration dimensions; image orientation must match calibration, applying a flip exactly once. Timestamp spread defaults to a maximum 20 ms; reused stream identifiers, invalid matrices, duplicate per-camera local IDs, missing images/times and incompatible inputs raise node-local errors.

Personnel footpoints are projected onto the pitch plane. Association uses mutual nearest matches, ambiguity rejection, complete-link distance checks and at most one observation from each camera in a group. Known opposite teams and different roles do not merge. Football candidates use two-view triangulation, positive camera depth, reprojection checks and conservative multi-view grouping; airborne balls are not flattened onto the ground. Unassigned or bottom-truncated personnel and monocular/inconsistent football candidates remain explicit unresolved observations.

Outputs: `global_targets_json`, `unresolved_observations_json`, per-role `global_*_count`, `raw_observation_count`, `unresolved_count`, timestamp and validity descriptions. Every target retains camera/local-ID provenance. Counts are experimental candidates, not authoritative totals (`counts_authoritative=false`). Global IDs have bounded one-second association memory, can fragment, and MUST NOT be used to accumulate whole-match unique participants. No 22-player or one-ball cap is implemented. Preview is the first source image, not a stitched multi-camera overlay. Existing statistics do not consume this new protocol automatically.

## Video and identity evidence

See `football-issia-video-audit-20261114.md` and `football-issia-annotation-research-20261114.md` for author-pinned source links, actual pixel inspection, conventions and sparse correspondence labels. Six files are approximately two minutes each, not complete matches.

Inspected moving-ball samples support zero-based decoded video index = CSV frame and XML frame = CSV frame + 8. Some samples cannot distinguish a one-frame error. This does not certify subframe synchronization or all-frame alignment. Cameras 2/6 require horizontal correction. Original global Person-ID semantics remain unproven; camera-6 Person boxes visibly misalign under the ball convention. Only manually checked cross-view identities are used for scoring.

The deployed OpenCvSharp video backend failed reading the first requested AVI sample in the standalone C# harness. Python OpenCV decoded lossless PNG inputs at native dimensions; original videos were untouched. The actual C# football detector, tracker and fusion node then processed those images. Therefore this validates the algorithm chain on real video frames, NOT six live AVI-source nodes or live camera acquisition in the application.

## Actual model test

- 69 synchronized frame groups / 414 camera images: frames 350..650 every 5 frames, plus 1174, 1400, 1790, 2000, 2230, 2400, 2442, 2456.
- Main detector: existing `football_model_comparison/memryx/best.onnx`; ball refinement: existing `football_ball_models/yolo11n/best.onnx`.
- Actual C# detector and per-camera football tracker were instantiated separately for six views. CPU inference, one configured intra-op thread, serial camera execution. Captures/images/model resources released after test.
- Cached results were replayed through final fusion code for parameter comparisons; those replays do not rerun detection and cannot claim faster end-to-end inference.
- A separate classified replay reused the unchanged football analysis node on actual PNG pixels, with manually configured blue `#252050`, white `#F0F0F0` and red-referee `#D02030` samples. These are experiment settings, not universal team colors or trained role-model improvements.

## Sparse identity results

Nine high-confidence player pairs across two independently reviewed frame pairs, one ball pair and one medium-confidence referee pair were evaluated. Four player pairs at frame 2400 informed the 2.5 m radius experiment; five frame-2000 player pairs were held out from that tuning. Matching uses reviewed boxes (IoU >= 0.3) or independently labeled approximate centers (15 px held-out tolerance). Referee medium-confidence evidence is not part of strict accuracy claims.

| Experiment | Frame-2400 players resolved | Held-out frame-2000 players resolved | Ball pair resolved | Referee sample |
| --- | --- | --- | --- | --- |
| Raw tracking, 1.2 m baseline | 2/4 | 3/5 | 1/1 | merged, but wrongly classified player |
| Raw tracking, 2.5 m experiment | 4/4 | 5/5 | 1/1 | merged, but wrongly classified player |
| Classified upstream, 2.5 m | 3/4 | 3/5 | 1/1 | merged and classified referee |

No incorrect merges among the reviewed player identities were found in these two frames. Classified replay left three reviewed player observations unresolved; these are not counted as successful identity recovery. These tiny, sparse samples are NOT a full-scene accuracy percentage, a whole-match benchmark, or an ID-switch/HOTA/IDF1 evaluation. The referee label still needs an independent second reviewer.

## Failures retained, not hidden

- Across all 69 sampled groups, raw 1.2 m person candidate counts ranged 28..40. The 2.5 m replay ranged 19..31; classified replay ranged 16..25 with an average 15.8 unresolved observations per group. Lower counts alone do not prove correctness; unresolved observations are not absent people.
- Two groups (585 and 2000) contained two triangulated football candidates; 39 contained none and 28 contained one. Ball visibility is not comprehensively labeled, so these are observations, NOT miss rates.
- At frame 2000, inspection of the actual cam1 image shows the second candidate at approximately pixel (1293,403) is the penalty-spot marking. It triangulates near pitch (41.3,0.2,0), while another candidate is elsewhere on the pitch. Two cameras seeing the same painted mark is geometrically consistent but semantically false. Do not merge distant candidates or retain only the highest score to manufacture a single ball. The second candidate at frame 585 remains unreviewed.
- Temporal global IDs still fragment. In the first 61 sampled groups, the 2.5 m replay created 520 distinct candidate IDs (all roles, with per-camera tracking on subsampled input). This is a failure signal, NOT a count of physical people or an audited ID-switch count. Cross-view neural ReID and persistent identity reconciliation are not implemented by this geometric baseline.
- Mean end-to-end harness time was 4641.9 ms per six-camera group, approximately 0.22 synchronized groups/s, far below 25 groups/s. This includes PNG read/decode and serial CPU inference/tracking/fusion. Fusion-only cached replay averaged about 10.5 ms; that must not be substituted for end-to-end FPS. GPU/live-stream throughput was not tested.

## Validation and artifacts

- Football module builds. Final full automated regression: **603 passed**, including 15 new multi-camera cases; existing module nullable warnings remain. Tests cover players/referees/airborne ball across three cameras, one-to-one camera constraints, ambiguity, unknown observations, temporal local-ID reuse, multiple real ball candidates, no roster cap, duplicate IDs, timestamp skew and duplicate streams.
- Standalone harness builds at `D:\codex\football-multicamera-qa\MultiCameraQa.csproj` (outside the old QA project's compile glob).
- Auxiliary validation/extraction/scoring: `D:\codex\football-node-qa\multicamera_20261114\`.
- Raw frames, raw inference JSONL, geometry/classified replays and JSON scores: `D:\codex\football-node-qa\multicamera_20261114_detection\`.
- Manual labels/evidence: `D:\codex\football-node-qa\multicamera_20261114_video_audit\`.
- Actual installed industrial YOLO, shared ByteTrack, host EXE and host DLL SHA256 values still match their protected pre-task values. No binaries were deployed, no user's active process was interrupted, and no source videos/models/recipes were overwritten.
- No application GUI interaction or multi-camera editor visual acceptance was performed. This is not a UI-ready production release. Dataset redistribution/commercial rights remain unverified; no video or screenshot was pushed publicly.

## Next work required before acceptance

Improve calibrated personnel-foot uncertainty with cross-view appearance/identity evidence rather than widening distance indefinitely; reconcile fragmented global IDs without merging nearby teammates; validate role samples across cameras; build a ball hard-negative set containing penalty spots, flags, gloves and field paint; then repeat independent labeled sequences with duplicate, wrong-merge, missed-object and ID-recovery metrics. Resolve the AVI backend/live acquisition path and optimize inference concurrency/GPU before any real-time claim or deployment.
