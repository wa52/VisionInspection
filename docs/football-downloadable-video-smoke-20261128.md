# Downloaded football video smoke tests

## Downloaded files

Unlike the still unavailable Zhejiang raw recordings, these are actual local
video files, not download-page references. No production/industrial source or
installed model was changed.

### MUVY: five views of one penalty event

Source: https://zenodo.org/records/13883315
Publisher: https://swperfi-project.github.io/Pages-dev/MuvyDataset-page/
The source record lists CC BY 4.0. Attribution/source metadata is retained;
no media is republished by this task.

Local directory:
D:/codex/football-node-qa/research/muvy_20261128/soccer_event_01

| Camera | Frames decoded | Approximate duration | Resolution |
| --- | --- | --- | --- |
| 01 | 1064 | 35.61 s | 1280x720 |
| 02 | 2492 | 83.38 s | 1280x720 |
| 03 | 1085 | 36.20 s | 1280x720 |
| 04 | 1509 | 50.35 s | 636x360 |
| 05 | 450 | 15.02 s | 1280x720 |

All 6600 frames decoded successfully, including start/middle/end inspection.
Only the selected five videos and original video_info metadata were extracted
from the public ZIP using HTTP byte ranges; the 7.8-GB archive was not fully
downloaded. ZIP CRC checks and SHA256 records are saved in downloads.json.
The original publisher MD5 of the entire archive was not verified because the
entire archive was not downloaded. decode_report.json records actual frame
counts, frame-rate estimates and file paths. Frame-count/FPS durations are not
proof of constant frame timing.

Source titles describe the Brazil/Germany 2016 Olympic penalty event. A reviewed
15-frame contact sheet shows distinct stadium viewpoints, handheld motion,
spectator occlusion, pitch zoom changes, a hand covering one view and a black
ending in one recording. These are useful failure cases, not a six-camera full
match. Start frames are NOT synchronized. Calibration, offset/drift and identity
truth must be established before duplicate-count/ID-recovery scoring. Provided
detector annotations were not used as inference inputs or assumed to be truth.

### CrossViewID: two independently decoded input clips

Source repository:
https://github.com/sahniaditya007/CrossViewID-Multi-Camera-Player-Tracking
Pinned commit: 2fb2c9faa4208083d7befff0c602716cb9db5b2b.
No third-party project code or weights were executed. Public Git LFS media
were downloaded and matched to the exact pointer sizes and SHA256 values.
No redistribution or commercial rights are inferred from public availability.

Local directory: D:/codex/football-node-qa/research/crossview_20261128

- broadcast.mp4: 132/132 frames decoded, 1920x1080, approximately 5.32 seconds.
  SHA256 b9fe30a3f31f101747abe64aa897e7c859a5dce7ccc9f4048e540ed74f92d573.
- tacticam.mp4: 201/201 frames decoded, 1920x1080, approximately 8.16 seconds.
  SHA256 48467c883afa3a9230b14fa20a165dd58cf11680ff9488699640eac52edb7e39.

Visual review shows a close broadcast view and a tactical pitch view. Different
lengths, content and noninteger average frame rates mean synchronization cannot
be assumed from filenames or the repository description. Training overlap with
football models is also unresolved; these are functional smoke tests, not an
independent accuracy benchmark.

## Actual node execution

The isolated VideoSmoke tool references the current football plugin and uses
its public FootballDetectionNode and FootballTrackingNode interfaces.
Configuration: existing personnel detector, SoccerNet-only ball refiner,
DirectML, camera-motion compensation enabled, ReID disabled.

Both clips ran through all 333 frames without node exceptions. Checks included
frame-index propagation, valid JSON track output and no duplicate track ID
within a frame. This does not establish absence of duplicate physical people,
correct identities, role classification or accurate ball detections.

| Input | Frames | Mean node time | P95 node time |
| --- | --- | --- | --- |
| broadcast | 132 | 122.09 ms | 494.69 ms |
| tacticam | 201 | 111.47 ms | 474.94 ms |

First five frames excluded from timing summaries. Sequential per-camera node
timing includes detection, refinement, tracking and previews, but not decode;
it is not simultaneous multicamera FPS. No possession/goal or accuracy score is
claimed. Full per-frame outputs are retained in *_node_smoke.jsonl and timing
summaries in node_smoke_summary.json. Video, Mat and model resources were disposed
and test processes completed. The isolated test project built successfully;
two warnings, zero errors. No UI change or GUI acceptance is claimed.

## Next validation boundary

Use these local files for synchronization and calibrated failure-case debugging.
Do not silently feed unrelated frame-zero images to cross-camera fusion. Freeze
matched visible identities and ball visibility before calculating accuracy or
changing tracking/association behavior. The previously frozen ISSIA test remains
the controlled synchronized regression until new calibration and truth exist.
