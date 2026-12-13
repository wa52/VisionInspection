# Continuous Football Pixel Audit, 2026-11-14

## Scope and Sources

Minimal manual audit of original ISSIA AVI pixels, not exhaustive accuracy measurement. Source: `D:/codex/football-node-qa/multicamera_20261114/issia/filmrole3.avi` and `filmrole4.avi`. The six supplied AVIs remain unchanged. Cameras 2/6 require horizontal correction; neither is used for these labels.

Fixed zero-based decoded windows are 1960..2119 and 2360..2519, each 160 frames at 25 fps (6.4 seconds). Reviewed every 20th frame through 2100/2500 in both views, plus enlarged 1980..2025 samples every five frames. This does not establish behavior in unreviewed intervening or final 19 frames.

Existing context read without modification: `multicamera_20261114_video_audit/correspondences.json` and `heldout_correspondences.json` under the same QA root. These informed search location, not identity acceptance. Numeric XML IDs and detector IDs were not consulted or treated as globally identical. No named identification was performed.

## Findings

1. **Confirmed short natural person-person occlusion:** In camera 4 at frame 1995, the blue runner is largely concealed behind a striped white player. Camera 3 shows the corresponding crossing with distinguishable outlines. Samples 1980/1985 precede the crossing; 1990/1995/2000 show overlap; 2005/2010 show separation. This is real pixel-level obstruction, not an inferred model failure. Exact onset/end and full invisibility are not claimed. Evidence: `continuous_20261114/visual/cam4_overlap_detail.jpg` and `cam3_overlap_detail.jpg` under the QA root.
2. **Two event-local trajectories and cross-view pairs:** The white player and blue runner can be followed before/during/after that crossing. Camera-4 blue center at 1995 is deliberately null: hidden position is not a measured visible-body center. Correspondence uses relative geometry, reverse-view motion and temporal continuity, not jersey numbers or shared IDs.
3. **Second-clip visible control:** The isolated white player extending arms near camera-3 near side corresponds to the far-side player in camera 4. Sparse labels at 2360, 2400 and 2440 provide a small visible continuity/cross-view control. No natural occlusion event was confirmed for this trajectory.

Machine-readable labels: `D:/codex/football-node-qa/continuous_20261114/manual_labels.json`. Approximate centers use original 1920x1080 pixels, top-left origin, with 25-pixel tolerance. They are neither footpoints nor exact bounding boxes. Sparse track keys apply only to the reviewed event/window.

## Reproduction and Checks

Read-only extraction script: `D:/codex/football-node-qa/continuous_20261114/visual/review_pixels.py`; run with the installed Python/OpenCV. It releases each video capture and writes only its own contact sheets alongside the script. No network, downloads, public upload or application/UI screenshots were used. Evidence is decoded source-video content, not an application detection result.

Reviewed four overview sheets (`cam3_1960_overview.jpg`, `cam4_1960_overview.jpg`, `cam3_2360_overview.jpg`, `cam4_2360_overview.jpg`) and both enlarged crossing sheets. Extraction completed successfully. JSON parse, observation bounds and coordinate validity were checked separately. No C# files, original media or pre-existing labels were edited. No build was needed for these evidence/document-only additions.

## Limits

No detector output was examined, so no model miss, recovery rate, identity-switch count or improvement is established. An absent prediction for an unobstructed labeled person would need a separate matched model-output check; a missing prediction during natural overlap must not automatically count as an unobstructed detector miss. No long complete occlusion followed by re-identification was confirmed. All-camera identities, all frames and aggregate tracking accuracy remain unvalidated.

The prescribed OpenWiki quickstart was absent at `D:/codex/openwiki/quickstart.md`; no generated wiki pages were edited. This audit is intentionally small and does not claim exhaustive or industrial validation.

Git-based diff checking was unavailable: the exposed workspace paths were not recognized as Git working trees. Saved-file whitespace/conflict-marker checks were used instead; no commit or push was attempted.

## Follow-up: Frame 1995 Wrong-Merge Adjudication

**Verdict: the reported blue/white shared global ID is not a confirmed cross-camera wrong merge. The flag is consistent with a raw-box-to-label matching artifact during natural overlap. Treat it as ambiguous/occlusion-contaminated, not a verified wrong-merge count.** This does not certify correct fusion or rule out a local tracking error: the camera-3 box contains two people, so assigning it exclusively to either person at this instant is not well supported.

Sources read: `continuous_20261114/baseline_evaluation.json`, `optimized_evaluation.json`, `baseline_batch_gpu_frames.jsonl`, `optimized_batch_gpu_frames.jsonl`, and actual `inputs/cam3_1995.png` / `inputs/cam4_1995.png`, all relative to `D:/codex/football-node-qa/`. The matching logic was read in `evaluate_dense.py` without editing it. This follow-up supersedes only the earlier statement that no detector output was examined; it does not expand the audit into an accuracy benchmark.

### Exact Raw Predictions

Coordinates below are original-image pixels, with `xyxy = (cx-width/2, cy-height/2, cx+width/2, cy+height/2)`; displayed endpoints are rounded to six decimal places. Full original floating-point values are preserved in `visual/adjudication_1995_raw.json`.

| View | Local track | Raw center | Raw width, height | Derived xyxy | Confidence | Baseline global ID | Optimized global ID |
| --- | --- | --- | --- | --- | --- | --- | --- |
| t3 / cam3 | 4 | (1628.0637817382812, 323.6128234863281) | (53.369384765625, 113.36737060546875) | (1601.379089, 266.929138, 1654.748474, 380.296509) | 0.8766424059867859 | 51 | 7 |
| t4 / cam4 | 6 | (245.1650848388672, 372.1317443847656) | (48.03584289550781, 110.13771057128906) | (221.147163, 317.062889, 269.183006, 427.200600) | 0.8898999094963074 | 51 | 7 |

These two raw boxes, class values, confidences and local track IDs are identical between baseline and optimized at frame 1995. The global ID numbers differ between runs; that numerical difference alone has no identity-quality meaning. In each run its two members do share the same global target. There is only one returned person track in each inspected crossing region, not separate clean white and blue boxes there.

### Pixel Ownership and Evaluation Artifact

In cam3, box L4 spans the striped white player's head/upper body and the blue player's foreground torso/legs. Approximate pixel regions useful for direct inspection are the white head around (1623, 273), striped/white upper-body pixels around x=1608..1645, y=280..322, and blue foreground torso around x=1625..1650, y=309..350. These are visual region descriptions, not segmentation ground truth. The raw center (1628.06, 323.61) is inside the intertwined-body region. The box top follows the higher white head while its lower portion includes the blue runner: it cannot be accepted as an unambiguous blue-only detection.

In cam4, L6 primarily encloses the foreground striped white player; the blue player is substantially hidden behind/right of him. Thus shared G51 (baseline) or G7 (optimized) can simply retain the white player's cross-view association while the cam3 box is visually contaminated by the blue runner.

The evaluator uses one-to-one minimum center-distance assignment and a 25-pixel acceptance threshold, not pixel ownership or occlusion-aware matching. At cam3/frame1995 the existing approximate blue anchor (1605,333) is 24.900946 pixels from L4, so it receives that box. The white anchor (1596,310) is about 34.83 pixels away, outside the gate, and is unmatched (`distance=25.001` is the dummy-assignment cost, not its actual box distance). In cam4, the white anchor (234,370) matches L6 at distance 11.366770. The evaluator then flags the shared identity across those *assigned labels*. The arithmetic reproduces both reports but does not establish that L4 represents a different real person from L6.

As limited temporal corroboration, baseline cam3 L4 centers at 1980 / 1990 / 1995 / 2000 / 2010 are respectively (1645.472,310.435), (1632.830,320.039), (1628.064,323.613), (1626.589,325.486), (1614.380,330.969). The earlier pixel sheets show the white trajectory in this region before/after the crossing; this supports mixed-box continuity, but local track numbering is not itself proof of real identity. No center labels were changed to force a preferred result.

### Evidence and Checks

Evidence was generated directly from the supplied frame-1995 PNGs, not from recreated scenes: `visual/baseline_cam3_1995_pixels.png`, `baseline_cam4_1995_pixels.png` are unannotated 4x nearest-neighbor crops; corresponding `*_raw_boxes.png` overlay only the exact returned rectangles and IDs. Equivalent optimized evidence is also saved. Cam3 crop origin is (1510,235), size 170x175 original pixels; cam4 origin is (170,290), size 130x155. Crop display coordinates divide by four before adding the origin. The extraction/review helper is `visual/adjudicate_1995.py` and the raw evidence record is `visual/adjudication_1995_raw.json`.

Both evaluation flags and their three frame-1995 observations were inspected; both raw prediction records were parsed and compared; the actual cam3/cam4 pixels and box overlays were visually inspected. No separate count of verified wrong merges is inferred from this one ambiguous event. No C#, existing labels, input PNGs or original media were modified. No ablation, speed claims, download or public push was performed.
