# Football search latency optimization

## Scope

This is a measured football parameter optimization, not a change to industrial
detection or tracking source. The plugin already supports both search modes.
Only isolated QA tools and these notes changed; no installed model, saved user
workflow or UI was replaced. Use of the large SoccerNet-only model remains a
local research experiment, not commercial licensing clearance.

## Cause and controlled change

The previous quick search performs six overlapping crop inferences every 15
frames. With the 1280-input ball model, two native 1280 tiles cover these 1920x1080
images with the configured 128-pixel overlap. Switching ball_search_mode to
native tiling lowers the global-search spike without skipping input frames or
changing the detector, threshold, NMS, local refinement or 15-frame search period.
This is specific to the tested image/model dimensions, not a universal two-tile
guarantee and not a reason to change defaults for other models.

## Matched results

### Real downloaded clips: detection and tracking

All 333 frames were replayed for both configurations. Personnel detection JSON
is identical on every frame. Ball-positive frame counts are unchanged, but are
NOT accuracy labels. ReID was disabled; camera-motion compensation stayed on.

| Clip | Mean baseline/native | P95 baseline/native |
| --- | --- | --- |
| broadcast, 132 frames | 123.39 / 119.14 ms | 501.32 / 253.98 ms |
| tacticam, 201 frames | 123.39 / 111.07 ms | 480.99 / 255.84 ms |

Times include detection, refinement, tracking and previews, excluding decode;
first five frames excluded. Same hardware, sequential runs, one repetition.
Mean gains are only 3.4% and 10.0%, not a twofold average-FPS improvement.

### Frozen ISSIA: actual temporal detection path

Both configurations replayed the identical 780 camera/frame inputs with separate
per-camera state, but one resident model pair at a time. This is NOT simultaneous
six-camera throughput. Warmup excludes first five frames per camera.

| Metric | Quick / 15 | Native / 15 |
| --- | --- | --- |
| Visible ball points | 73/76 | 73/76 |
| Distant ball points | 14/17 | 14/17 |
| Frozen stationary-mark false frames | 0/100 | 0/100 |
| Mean detector wall time | 81.87 ms | 57.29 ms |
| P95 detector wall time | 447.42 ms | 151.15 ms |
| Total inference calls | 1476 | 1218 |

No frozen positive point was gained or lost. Mean time decreases 30.0%, P95
66.2%. Frozen matching tolerance remains 12 native pixels and confidence 0.1.
These temporal outputs must not be presented as the earlier single-pass model
benchmark. Full-frame precision and whole-match accuracy remain unknown.

## Resource-pressure diagnostic

An initial six-resident-model probe was stopped after 185 rows and is excluded
from acceptance. On 155 matching post-warmup input IDs, its mean detector time
was 164.98 ms versus 77.60 ms for one-resident camera-major execution. This
supports investigating session residency/resource pressure but does NOT prove
VRAM exhaustion without hardware counters. No production scheduler/session pool
was changed, and serial execution is not claimed as real-time multicamera speed.
The partial artifact is retained under its original temporal_quick28 tag.

## Remaining limits

A separate native/5 experiment also processed all 780 images: 73/76 visible
points, 14/17 far points, 0/100 stationary-mark false frames, mean 71.07 ms,
P95 207.16 ms and 1435 inference calls. No point was gained or lost. Reject
this higher-frequency setting: it costs more than native/15 without measurable
accuracy benefit. The misses are camera 3 frames 2523, 2526 and 2539. These IDs
are diagnostic references, not inputs to a truth-guided crop or tuned threshold.

This change reduces latency while preserving the measured detection recall;
it does not establish an accuracy increase. Three accepted distant-ball points
remain missed. Testing more frequent global search is a separate experiment,
not an unreported change to the matched 15-frame comparison. New handheld video
identities, synchronization, full-frame precision and long-run behavior remain
unvalidated. Daily industrial sources and executables must remain unchanged.

## Reproducibility

QA root: D:/codex/football-node-qa/research.
Protocol: search_opt28_protocol.json. Scores: search_opt28_scores.json.
Video raw logs: crossview_20261128/*_opt28.jsonl.
ISSIA logs: independent_20261117/*temporal_*serial28.jsonl.
The scoring tool asserts all expected camera/frame IDs, original visibility
labels and matching bounds, and reports point-level gains/losses, not just totals.
Both affected QA projects built successfully. No GUI acceptance is claimed.

The opt-in reference is research/football_native15_parameters.json. It is not a
complete flow or auto-import format, and no user recipe was changed. It applies
to the evaluated 1280-input ball model; do not silently apply it to other models.
