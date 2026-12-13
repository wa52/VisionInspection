# Football Acceptance Targets

These are fixed engineering targets, not achieved performance or accuracy. Version 1 is recorded in `D:/codex/football-node-qa/acceptance_20261116/criteria.json`. Thresholds must not be relaxed after observing test results; any revision requires a new version and reported rationale.

## Dataset and Ground Truth

Run six synchronized ISSIA views for 30 continuous seconds: zero-based frames 1960..2709, 750 groups and 4500 camera frames at25fps. Cameras2/6 are corrected once. Keep original videos, native image dimensions, models and calibration unchanged between each controlled comparison. Prior development windows are1960..2119 and2360..2519; the intervening/tail frames expand coverage but become development data once inspected. A later independent held-out sequence is still needed for release acceptance.

Every frame must be manually reviewed for every visible person and ball before whole-sequence accuracy is claimed. Anonymous physical identities are based on motion, pose, pitch geometry, view overlap and readable jersey cues, never presumed equal XML/tracker IDs. Automatic proposals require manual acceptance. Record occlusion/visibility, uncertain correspondences, review provenance and frame-exact accepted boxes/points. Unreviewed frames, uncertain labels, missing observations and zero denominators cannot become successful tests. Sparse and cropped-region audits remain explicitly limited.

## Gates

| Gate | Target on fully annotated scope |
| --- | --- |
| Confirmed duplicate physical-person frames | 0 |
| Confirmed distinct-person false merges | 0 |
| Confirmed identity switches | 0 |
| IDF1 | >=95% |
| Person recall / precision | >=95% / >=98% |
| Natural occlusion recovery | >=95%, at least20 independently verified natural events |
| Visible-ball recall / prediction precision | >=90% / >=95% |
| Field-mark false positives | 0 over at least100 reviewed negative camera-frames |
| Six-camera processing | mean<=40ms/group, P95<=80ms/group, no frame skipping |
| Live input-to-presentation latency | <=200ms; offline PNG runs cannot establish this |

Duplicate means one physical person has multiple confirmed global IDs simultaneously; false merge means distinct people share one. ID recovery must resume the original raw ID without assigning it to another person during the gap. Report unresolved/missed observations separately, rather than hiding them to manufacture zero duplicates. Ball correctness requires a visible accepted location; a pitch mark or speculative interpolated ball is not a detection. Do not cap outputs at22 people or one ball to force counts.

After25 warmup groups, measure three repeats on the same hardware/configuration without concurrent workloads, preserving native resolution and recording all input/output timing. Model loading is separate; live acceptance also needs decoding, queueing and presentation latency. Report cold start and bounded resource release separately. No production-readiness claim follows from a single favorable run.

Industrial node sources/binaries must remain unchanged, original files must remain read-only, and the daily application must not be replaced by an unaccepted candidate. Any failed or missing gate prevents full acceptance. Partial manual audit and controlled artificial dropout tests cannot replace complete truth or natural occlusion coverage.
