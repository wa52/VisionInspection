# ISSIA decoded-video visual audit

Checked 2026-11-14. Research/validation sidecar only; no C# or source-media changes, no downloads. Primary context: [intake](football-issia-intake-20261114.md) and [annotation research](football-issia-annotation-research-20261114.md). These retain author/source revision links and calibration checks; this note adds actual pixel inspection, not another annotation-consistency claim.

## Reproduction and evidence

- Data: `D:\codex\football-node-qa\multicamera_20261114` (six original AVI, XGTF, CSV, calibration JSON).
- Script: `verify_video.py` in that directory. Run `python D:\codex\football-node-qa\multicamera_20261114\verify_video.py`.
- External output: `D:\codex\football-node-qa\multicamera_20261114_video_audit`. Contains full-resolution raw decoded frames, ball/Person overlays, 18 offset sheets (90 decoded samples), `manifest.json`, and manually audited `correspondences.json`.
- Each camera samples the nearest available CSV row to 450, 1400, 2400. Repeated nearest rows overwrite identical image names but manifest retains the requested sample entries. Offset sheets use decoded indices `CSV frame + {-8,-1,0,1,8}`. Crops are centered on the CSV coordinate, 181 pixels square, enlarged 2x without smoothing; black border is padding, not video content. Person boxes use XML frame = CSV frame + 8, solely as a candidate overlay.
- Cameras 2/6 are flipped horizontally before comparison, following the [ISSIA-3D authors](https://github.com/mguti97/SoccerNet-v3D/blob/4d7d7c4e350e2ea8a4885c038d793f7883883f7e/README.md#issia-3d). Original heights are retained, including 1088 rows for cameras 1/2.

## Actual visual findings

All 18 unique offset sheets and four full-view overlays (c3/c4 f2400, c5/c6 f450) were visually inspected.

| Camera | Samples inspected | Pixel-based judgment |
| --- | --- | --- |
| 1 | 1174, 1400, 2230 | f1400 ball visible near bottom boundary at offset 0; f2230 ball at left boundary near crop center at 0. +/-8 clearly displaces it. f1174 ball not independently resolved among players. |
| 2 | 1174, 1397, 1790 | f1790 visible ball at right edge at 0, displaced inward at -1 and outside at +1; +/-8 unsuitable. f1174 spectators/edge ambiguity and f1397 bright advertising prevent reliable ball scoring. |
| 3 | 383, 1172, 2400 | Clearly visible moving balls near crop center at 0; +/-8 displaced. f383 is especially useful: airborne ball changes height across adjacent frames. |
| 4 | 423, 1200, 2400 | f2400 ball visibly meets white carrier's boot at 0; +/-8 moves well away. f423 and f1200 are not independently visible-ball positives (player overlap/occlusion). |
| 5 | 450, 2045, 2442 | f450 small ball near touchline; f2442 ball beside blue player near right boundary supports 0. f2045 coordinate is around keeper's hand, not a separable ball, so excluded. |
| 6 | 450, 800, 2456 | f450 and f2456 show clear balls centered at 0; +/-8 substantially displaced. **f800 CSV (129,903) lands on the assistant's extended flag**, not a visually separable ball. Exclude it. |

Working convention supported by the inspected moving-ball pixels: **decoded zero-based index = CSV frame**, not CSV frame - 8. This agrees with the separately established XML = CSV + 8 relation and author loader convention. Some samples cannot distinguish 0 from +/-1 because of blur, ball diameter, rounding and occlusion; this is not proof of exact synchronization at every instant, nor a calibrated timing-error estimate. No exhaustive temporal sweep or independent subframe synchronization was performed.

## Cross-view labels and Person IDs

`correspondences.json` is a deliberately small manually reviewed set, not detector output: c3/c4 at decoded frame 2400 contain the same visible ball, white carrier (local ID 8), blue pursuer (108), white arms-extended player (20), and white player at halfway inside center circle (11). Opposite field geometry, neighboring players and distinctive poses support these matches independently of equal numeric labels. Ball coordinates are visually accepted CSV values, not newly measured subpixel centers.

One medium-confidence referee match is supplied at frame 450: red on-field official in c5 (ID 200, approximate center 1620,331) and c6 (manual approximate center 306,369). The red touchline assistant is a separate person; c6 XML ID is intentionally unset. This match needs a second reviewer before strict benchmark use.

**Global Person-ID reliability remains unresolved.** In the corrected c6 f450 image, many candidate XML boxes lie on empty grass while real people stand elsewhere. Ball coordinates align, so a blanket reuse of the same spatial convention for Person boxes is unsafe. This may reflect a different annotation orientation or another Person-coordinate issue; no cause is asserted without testing. Successful c3/c4 matches do not establish all-camera/all-time ID semantics. Keep `(camera, object type, local ID)` provenance, and do not convert equal IDs into unconditional ground truth.

## Validation and limits

Script completed with exit 0; six captures released in `finally`; source videos/annotations were read only. Generated images were actually opened for inspection. No detector, fusion, tracking metrics, C# build, UI screenshot, full-match acceptance, or general annotation correctness is claimed. This is footage evidence, not application UI evidence. No screenshots/media were published or pushed; redistribution permission remains unverified. The supplied calibration was not independently refitted; see prior intake for its numerical reprojection audit.

## Held-out frame 2000 addendum

Manually inspected the actual full-resolution `cam3_2000.png` and `cam4_2000.png` supplied under `D:\codex\football-node-qa\multicamera_20261114_detection\inputs`. Added external `multicamera_20261114_video_audit\heldout_correspondences.json`: five high-confidence player pairs, each with approximate full-body center coordinates in both 1920x1080 source images and a specific visual rationale. Centers are not ground-contact points; nominal manual localization tolerance is 15 pixels, not a measured confidence interval.

The five anchors are the isolated ball-side white player, white player beside halfway within the center-circle configuration, isolated blue player at the opposite circle arc, and two isolated white players near opposite touchlines. Opposite-view field geometry, neighboring people/ball and stance distinguish them. No XML, detector or global identity IDs were consulted or stored. The two visually similar central blue runners and partly overlapped edge referee are explicitly excluded as uncertain; no referee label is asserted.

These labels use a different time from frame-2400 tuning and should remain held out from subsequent tuning. They support scoring only this sparse frame pair, not full trajectories or global-ID semantics. Validation: JSON parsed, five pairs/two observations each and coordinate bounds checked against the actual images; source images left unchanged. No C# changes or detector/fusion scoring performed by this sidecar.
