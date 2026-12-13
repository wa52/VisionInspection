# Bounded Visual Audit: Frames 2000 and 2400

## Scope and Sources

Read-only review of actual 1920x1080 source PNG pixels for cameras 3/4 at frames 2000/2400, compared with parsed `fusion.global_targets_json` and external sparse manual labels. No code changes, count-of-22 assumption, or globally equal XML-ID assumption.

- Replay: [body_replay_2.5.jsonl](D:/codex/football-node-qa/multicamera_20261114_detection/body_replay_2.5.jsonl), 3,420,398 bytes, last-write 2026-11-14 20:48:39; SHA256 `6E40128247194751762AEA40C58C50A588691F7651FB9EDF95C8CCAB4F4C42BE`.
- Pixels: [cam3_2000](D:/codex/football-node-qa/multicamera_20261114_detection/inputs/cam3_2000.png), [cam4_2000](D:/codex/football-node-qa/multicamera_20261114_detection/inputs/cam4_2000.png), [cam3_2400](D:/codex/football-node-qa/multicamera_20261114_detection/inputs/cam3_2400.png), [cam4_2400](D:/codex/football-node-qa/multicamera_20261114_detection/inputs/cam4_2400.png).
- Manual references: [heldout_correspondences.json](D:/codex/football-node-qa/multicamera_20261114_video_audit/heldout_correspondences.json) and [correspondences.json](D:/codex/football-node-qa/multicamera_20261114_video_audit/correspondences.json). These are sparse reviewer judgments, not exhaustive ground truth. Matches below use appearance, pose, ball and field-line geometry, not equal label IDs.

## Findings

**No confirmed cross-camera duplicate global groups in this snapshot.** Both requested frames contain zero singleton global targets whose sole member is cam3 or cam4. Thus the proposed separate-ID single-view cam3/cam4 candidates are absent from the supplied current replay; this does not resolve candidates from an earlier replay version.

| Frame | Specific group(s) | Pixel-supported interpretation |
| --- | --- | --- |
| 2000 | G333: cam3 local136, body center (44,492); cam4 local149, (1651,216); world (-15.12,11.22) | Red on-field official, not an extra team player. Both views show red shirt/shorts beside a blue player. Replay labels G333 `player`: confirmed role error. Camera-3 overlap limits exact box separation. |
| 2000 | G332: cam3 local134, (29,543); cam4 local151, (1634,204), also cam6 local216; world (-14.59,13.85) | Blue-kit player adjacent to the red official. G332/G333 are distinct people, not a duplicate pair, despite world separation about 2.68 units. The two actual source images show both bodies; no cam6 pixel review was performed. |
| 2400 | G363: cam3 local157, (818,187); cam4 local178, (1116,604); world (-2.70,-16.86) | White/striped ball carrier. Already paired correctly across cameras in this replay. |
| 2400 | G372: cam3 local167, (883,189); cam4 local180, (1029,598); world (-1.31,-16.54) | Blue pursuer immediately behind carrier. Distinct from G363, even though world separation is only about 1.43 units. Neither is a referee. The carrier/marker manual examples agree with the visible ball, kits and running arrangement. |

Additional positive correspondence checks: frame2000 manual ball-side white, halfway white, circle blue, near white and far white map respectively to already-paired G319, G318, G324, G316 and G322. At frame2400 the arms-extended striped player is already-paired G364 (679,661)/(1128,143), and the halfway-line white player is G370 (958,328)/(937,374). These support selected associations only.

## Limits and Verification

Inspected four actual source PNGs and both requested parsed replay records; rechecked zero cam3/cam4 singleton counts and recorded the replay hash. No crops or other files were created. The red touchline assistant visible near the top of cam4 is spatially distinct from the frame2000 on-field official; not every visible official or off-field person was mapped to a global target. No exhaustive all-camera identity accuracy, temporal persistence, recall, or total-player-count claim is made. Nearby coordinates alone are not grounds to merge. A pre-optimization replay containing the original singleton candidates would be needed to adjudicate those exact earlier IDs. Documentation-only change: no build or application/UI test was run. Repository `openwiki/quickstart.md` was not present.
