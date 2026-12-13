# ISSIA annotation indexing and cross-camera identity research

Checked 2026-11-14. Bounded primary-source research only. No video/model downloads, calibration download, local dataset validation, application changes, or changes to other contributors' work.

## Conclusions

- **FootAndBall's exact implemented conversion is `decoded_index_0 = xgtf_frame - 8`, with inclusive XGTF span endpoints.** This describes that loader, not independently verified alignment of the local videos.
- **ISSIA-3D CSV row index is not its frame number.** Its explicit `frame` column must be preserved. Its exact relationship to decoded video indices remains undocumented in the inspected author files.
- **Cross-camera global Person IDs are not established.** Equal numeric IDs must not be used as identity ground truth. This is an evidence limitation, not proof that every equal ID refers to different people.

## 1. FootAndBall implementation evidence

Source revision: `01261092a93de55026745e532a2e12188ad86801`.

The [parser and conversion](https://github.com/jac99/FootAndBall/blob/01261092a93de55026745e532a2e12188ad86801/data/issia_utils.py#L41-L203) read integer endpoints and expand `range(start_frame, end_frame+1)`. `_create_annotations` assigns `delta = -8` to ball, shot, interacting-player and Person entries. A preceding comment says positive 8 and one-based frames; executable code contradicts it.

The [extractor](https://github.com/jac99/FootAndBall/blob/01261092a93de55026745e532a2e12188ad86801/data/issia_utils.py#L408-L425) initializes its counter to -1 and increments after reading, saving the first decoded image as `0.png`. Thus XGTF frame 1182 maps to image `1174.png`, or ordinal video frame 1175. A closed span `[a,b]` maps to zero-based indices `[a-8,b-8]`; do not subtract another one.

The [dataset consumer](https://github.com/jac99/FootAndBall/blob/01261092a93de55026745e532a2e12188ad86801/data/issia_dataset.py) loads camera-specific annotations, uses their keys as image filenames, rejects missing images, and skips keys through `minimum + 50`. That training exclusion is not another alignment offset. Its non-ball-only expression uses Python `and`, not set intersection.

Person IDs come directly from XML object IDs. Annotations remain separated by camera, and detector targets discard identity in favor of a player class. Neither file establishes global correspondence. [Parser](https://github.com/jac99/FootAndBall/blob/01261092a93de55026745e532a2e12188ad86801/data/issia_utils.py#L138-L156), [consumer](https://github.com/jac99/FootAndBall/blob/01261092a93de55026745e532a2e12188ad86801/data/issia_dataset.py).

## 2. ISSIA-3D author files

Author repository revision: `4d7d7c4e350e2ea8a4885c038d793f7883883f7e`.

The [authors' README, ISSIA-3D section](https://github.com/mguti97/SoccerNet-v3D/blob/4d7d7c4e350e2ea8a4885c038d793f7883883f7e/README.md#issia-3d) documents six-camera calibration and 2D/3D **ball** annotations. Camera-number suffixes identify views, not people. It warns that downloadable cameras 2 and 6 are horizontally flipped relative to calibration and player/ball annotations; flip those images into original orientation before comparing coordinates. This is a spatial correction, not evidence for any temporal offset.

The README does not define the CSV `frame` column's origin or base, or provide a Person-ID mapping. Its upcoming-work list still names the data-generation pipeline; no inspected author implementation resolves that missing indexing contract.

### Direct small-file inspection

Inspected the authors' [v1.0.0 ISSIA-3D.csv](https://github.com/mguti97/SoccerNet-v3D/releases/download/v1.0.0/ISSIA-3D.csv) in memory, using a CSV parser. [Release metadata](https://api.github.com/repos/mguti97/SoccerNet-v3D/releases/tags/v1.0.0) reports 451,850 bytes; the response had that size. No CSV copy was written locally.

- SHA256: `7F4B33068498D537186F6541A232C0959A23ED0AF5BC3BD1EC924FFE8270DDC4`.
- 2,465 data rows and 2,465 unique `frame` values; minimum 358, maximum 3030. The range has gaps, so row ordinal cannot substitute for `frame`.
- The first header is empty, followed by `frame`; the unnamed index begins 0, 1, 2 while `frame` begins 358, 359, 360. The last index is 2464 while its `frame` is 3030.
- Columns are the unnamed index, `frame`, `x_cam1`/`y_cam1` through `x_cam6`/`y_cam6`, `num_cameras`, `ball_3D`, per-camera `err_cam`, `cam_list`, per-camera `opt_d_cam`, and per-camera `opt_e_cam`.
- No Person IDs, player boxes, or cross-camera person identity table occur in this CSV schema.
- First-row example: frame 358, camera 3 ball `(1389,156)`, camera 4 ball `(225,795)`, `cam_list=[3,4]`. This is a reproducible source anchor, **not** a claim of decoded-video alignment.

These observations do not establish whether CSV `frame` preserves XGTF numbering or has already been shifted. Do not automatically apply -8 to this CSV, or treat it as zero-based, without a separate alignment check.

## 3. Identity handling and handoff

Pending an explicit author correspondence specification or audited cross-view identity labels, use an observation key such as `(camera_id, object_type, local_object_id)`. Keep any inferred global identity separate, with provenance and uncertainty. Repeated numbers, synchronization, and camera calibration alone do not establish person identity. This is an implementation recommendation based on the evidence limits above.

The main agent should separately validate XGTF-to-video alignment, CSV-to-XGTF/video alignment, camera synchronization, and mirrored-view coordinates. Preserve original frame labels during that work. Calibration and ball triangulation do not supply missing player identity ground truth.

## Scope and limitations

Primary sources inspected: the two original FootAndBall loader files, ISSIA-3D authors' README, release metadata, and the small ball CSV. No third-party implementation was used as evidence. The original CNR dataset page was inaccessible through the web tool; the author-linked [ISSIA-Soccer download page](https://pspagnolo.jimdofree.com/download/) returned HTTP 403. Their unavailable contents are not claimed as inspected.

The referenced OpenWiki quickstart was absent at both the workspace and target-project locations checked. No generated wiki pages were edited. This is a documentation-only delivery: source logic and remote CSV structure were inspected, but local video alignment, calibration, and cross-view identities were deliberately not validated here.
