# ISSIA multi-camera footage intake

Checked 2026-11-14. No application code or industrial detection nodes changed.

## Source and local artifact

- [FootAndBall author's dataset link](https://github.com/jac99/FootAndBall#datasets) points to [issia.7z](https://drive.google.com/file/d/1Pj6syLRShNQWQaunJmAZttUw2jDh8L_f/view).
- Successfully downloaded the approximately 300 MB archive to `D:\codex\football-node-qa\multicamera_20261114\issia.7z` and extracted into its `issia` sibling directory.
- SHA256: `6921988AFB79BC15945B09DEAA8D6B81B0BBCECB4C3FA279B0C1C19852DAC0C6`.
- Archive contains six AVI videos and six XGTF annotation files (plus an annotation directory). No executable was run from this archive.
- Public download access is not evidence of unrestricted commercial rights. FootAndBall's MIT license describes its code, not an independent license grant for these videos. Redistribution and deployment permission remain unverified.

## Actual sequential decode check

OpenCV decoded each video from start until its first read failure, releasing every capture. All report 25 FPS and 3002 frames in their headers. Each first frame decoded; seeking directly to header frame 3001 failed for all six.

| Camera | Decoded dimensions | Sequentially readable frames |
| --- | --- | --- |
| 1 | 1920 x 1088 | 2998 |
| 2 | 1920 x 1088 | 2998 |
| 3 | 1920 x 1080 | 2999 |
| 4 | 1920 x 1080 | 2999 |
| 5 | 1920 x 1080 | 2999 |
| 6 | 1920 x 1080 | 3000 |

This establishes approximately two minutes per camera, not a complete match. It does not prove frame-level synchronization. Do not use header length as an end-of-stream guarantee, or silently crop cameras 1/2 to 1080 rows before checking calibration coordinates.

## Annotation and calibration cautions

- All six XGTF files parse as XML. They contain 42, 79, 279, 218, 72 and 59 object elements respectively; these are annotation objects, NOT counts of unique players.
- Object names include `BALL` and `Person`. Camera 5 contains both a BALL object and a Person object with numeric ID 0: numeric ID alone is not a unique object key.
- Example BALL framespans end at 3021, 3028, 3033, 3024, 3020 and 3026, beyond decoded frame counts. Frame offsets, inclusive span semantics, object visibility and synchronization must be verified before scoring. Do not simply truncate and claim alignment.
- Cross-camera person-ID equivalence has not been established by this intake check. It must not be assumed from equal numbers.
- [ISSIA-3D authors](https://github.com/mguti97/SoccerNet-v3D#issia-3d) provide separate calibration JSON and ball-position CSV. They explicitly warn that downloadable cameras 2 and 6 are horizontally flipped relative to annotations/calibration. Those separate assets have not yet been downloaded or validated here.
- An airborne ball cannot safely be fused using only a ground-plane homography. Use camera projection/triangulation with uncertainty and correspondence checks.

## Next acceptance boundary

1. Validate calibration against decoded dimensions and camera 2/6 orientation; verify synchronized events and annotation frame offsets visually.
2. Establish a small audited cross-view identity ground truth, including players, referee and ball; account for invisible targets.
3. Run existing football detection per view, then evaluate a separate football-only global association component. Preserve camera-local observations and provenance.
4. Report duplicate identities, incorrect merges, misses, ID recovery and processing time independently. Never enforce a 22-player or one-ball count cap to fabricate correctness.

Current result: raw multi-view material is downloaded and decode-checked. Cross-camera fusion, referee-switch GUI acceptance, detector accuracy on this material and full-match validation are NOT completed.

## Calibration and annotation audit follow-up

Downloaded the author release `issia_calibration.json` (7508 bytes) and `ISSIA-3D.csv` (451850 bytes) from the links in the ISSIA-3D README. Auxiliary validator and four unit tests are in `D:\codex\football-node-qa\multicamera_20261114`; generated report and three six-view contact sheets are in `D:\codex\football-node-qa\multicamera_20261114_audit`.

All six rotation matrices are orthonormal with determinant +1 within 1e-6. Supplied distortion coefficients are zero. Using `R * (worldPoint - cameraCenter)` and supplied focal length/principal point gives the following median ball reprojection error against the CSV's 2D annotations:

| Camera | Reprojection samples | Median error (pixels) | XML minus CSV frame | Exact 2D coordinate matches |
| --- | --- | --- | --- | --- |
| 1 | 411 | 2.158 | +8 | 509 |
| 2 | 354 | 2.079 | +8 | 517 |
| 3 | 1104 | 4.192 | +8 | 1377 |
| 4 | 973 | 5.019 | +8 | 1292 |
| 5 | 312 | 1.476 | +8 | 327 |
| 6 | 233 | 2.409 | +8 | 253 |

The +8 correspondence was tested across offsets -40 through +40. All 4275 matched points have zero coordinate difference at +8. This establishes XML-to-CSV indexing, NOT video-to-annotation indexing or physical camera synchronization. The CSV is derived from the original labels, so this is not an independent accuracy benchmark. Do not apply the +8 offset to video frames without visual validation.

Independent source inspection of the [FootAndBall loader](https://github.com/jac99/FootAndBall/blob/01261092a93de55026745e532a2e12188ad86801/data/issia_utils.py#L41-L203) found its implemented rule is zero-based video index = XML frame - 8. Combined with the local coordinate audit, CSV frame equals the loader's intended zero-based video index. This is converging evidence for the intended convention, not visual proof that all six downloaded streams are aligned. See `football-issia-annotation-research-20261114.md` for source and identity limitations.

Generated contact sheets at video indices 358, 1200 and 2000 use the author-specified horizontal corrections for cameras 2/6 and are explicitly marked alignment pending. They were inspected as footage, not presented as application screenshots or detection results.

Validation: four unit tests pass (projection convention, behind-camera rejection, namespaced BALL extraction with inclusive spans and colliding Person ID, output/source path separation). Full real-data validator exits 0, saves a JSON report and three readable contact sheets, and releases image captures/files. No application build or UI acceptance was performed because application files were unchanged.
