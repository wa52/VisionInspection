# Full-match multiview football source audit

Checked 2026-11-28. Requirement: independent simultaneous camera files from the
same match, with a common match timeline and continuous half/full-match coverage.
A broadcast program with camera cuts or a stitched panorama is not equivalent.
No production code, industrial nodes, desktop entry or installed model changed.

## Closest acquisition candidate: Zhejiang / True-Think

[Author paper](https://www.mdpi.com/2076-3417/13/9/5361) describes 5-7 static
camera systems, calibrated overlapping fields of view and over 1100 minutes of
multiview recordings. Its released annotated benchmark is 17 two-minute groups;
11-a-side examples use seven cameras. The main view has 20-fps tracking labels,
auxiliary views use 1-fps identity annotation. These are not dense per-view ball
labels. Long-recording total does not prove downloadable complete matches.

The paper points to [True-Think](https://www.true-think.com). The homepage and
its first-party application bundle were retrieved read-only, but no public
benchmark archive or full-match file inventory was verified. No restricted
account, private match resource or authentication endpoint was queried.
Status: best-fitting source to request; no footage downloaded, full-match
coverage and data-use permission still unverified.

Request: one or more 11-a-side matches, all seven separate camera recordings,
both complete halves, common timestamps/offsets, FPS and dropped-frame notes,
intrinsics/extrinsics/distortion, camera IDs, and cross-view player/referee IDs.
Ask explicitly for usage permission covering software development and whether
any test images were used to train proposed detector/ReID checkpoints.

## MUVS: real simultaneous views, short periods, currently blocked

[Official metadata release](https://zenodo.org/records/20708683) and
[download instructions](https://swperfi-project.github.io/Pages-dev/MuvsDataset-page/)
provide independent phone-camera views. The metadata ZIP was downloaded and its
published MD5 verified: 8fd1d426e0b4308655ea71884d1b0c8e.
Three football events were located. The selected period metadata spans are:

| Event | Period | Cameras | Approximate per-camera metadata span |
| --- | --- | --- | --- |
| ChicagoFireFC_vs_AtlantaUnited_20240727 | 36 | 2,3 | 138-141 s |
| chicagoFire_vs_charlotteFC_20240515 | 15 | 1,2,3 | 333-336 s |
| naperville_kids_soccer_match_20240608 | 4 | 1,2 | 222-225 s |

These are metadata spans, not decoded video durations or verified shared frame
intervals. Fragment CSVs repeat sensor rows; unique fragment IDs were counted
instead of treating every CSV row as a video fragment. Original source-relative
start times differ, so alignment must use annotation offsets, not frame zero.
Periods must not be concatenated across gaps and presented as a complete match.

Seven representative video HEAD requests returned 403. A limited GET request
also returned 403 with `UserProjectAccountProblem`: the owning Google Cloud
project's billing account is closed. This is a publisher hosting problem, not
an invitation to bypass access controls or a request for a user token. No
videos were downloaded, decoded, synchronized or tested. The Zenodo record
lists CC BY 4.0 but its bundled README license section remains a placeholder;
clarify video terms before redistribution.

## Metrica full match: two feeds, not a synchronized multicamera benchmark

[Official data description](https://github.com/metrica-sports/more-than-a-hack-2027/blob/main/DATA.md)
offers Barcelona versus Athletic Club 2024-25: a tactical full-match stream and
a broadcast stream. Access requires enrollment and accepting the terms. The
publisher explicitly states that the streams are not synchronized; the broadcast
has cuts and replays. Useful for long-run possession and alignment research,
not plug-and-play simultaneous full-pitch duplicate-count acceptance. Automatic
tracking provided by the publisher is uncorrected, not manual identity truth.
No enrollment was submitted and no files downloaded.

## SoccerTrack v2: full matches, panorama rather than separate raw feeds

[Official dataset card](https://huggingface.co/datasets/atomscott/soccertrack-v2)
lists ten matches, twenty panoramic half-match videos and associated game-state
annotations. Acknowledging access conditions is required. Its public file
description does not establish a full set of independent raw camera streams.
Use for long-run tracking/statistics, not a claim of independent synchronized
camera fusion. Its auxiliary ball trajectory is event-anchored interpolation,
not measured frame-by-frame ball detection truth. No access gate was bypassed.

## Existing ISSIA fixture

[Author source](https://pspagnolo.jimdofree.com/download/) provides six
synchronized camera sequences with approximately two minutes of labels, not a
new full-match collection. Retain it as the reproducible short regression.
SoccerNet action/replay frame pairs and SpiideoSynLoc image sets are also not
complete simultaneous camera video feeds.

## Acquisition gate before optimization

No newly verified, directly downloadable full-match synchronized multiview set
was acquired in this search. Best next acquisition is the True-Think long raw
recordings with explicit full-half coverage; MUVS can supplement short real-view
testing only after the hosting issue is fixed. Gated full-match panoramas or
cut broadcasts must not silently replace the requested test scenario.

After acquiring footage: verify decoded durations/FPS/timestamps, measure drift
at start/middle/end, calibrate cameras, freeze visible-ball and cross-view
identity truth, then compare duplicate counts, false merges, ID recovery,
ball recall/false alarms and end-to-end six/seven-view latency. Evaluation
truth is not inference input. Entire-match precision remains unknown until
the relevant identities and visibility intervals have been reviewed.

## Local evidence

Read-only research artifacts and scripts:
D:/codex/football-node-qa/research/multiview_20261128.
Includes original metadata ZIP, inventory, HEAD checks and limited GET XML
failure response. Research scripts passed syntax compilation and inventory
checks; no application source was changed, so no application build/UI QA is
claimed. No new accuracy result is claimed from undownloaded video.
