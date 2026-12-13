# Soccer-ball detector provenance audit - 2026-11-20

## Scope and decision

Desk research only. Existing evaluation fixture, supplied by the user: ISSIA Film Role-0 ID-1..6. No models or media were downloaded, no checkpoint was deserialized, and no project code, inference, export or build was run. Only this report was written. Public web text and release metadata were inspected; binary download links are references, not byte-integrity verification.

**Shortlist both requested SoccerNet checkpoints for a future controlled evaluation, but do not certify zero overlap or recommend replacement on this research alone.** Their documented training excludes ISSIA; a complete training-lineage and image-level non-overlap audit remains unfinished. Exclude the separate ISSIA-fine-tuned checkpoint from independent six-camera evaluation.

## Checkpoints and download references

The authors' [weights table](https://github.com/mguti97/SoccerNet-v3D#weights) distinguishes these configurations:

| Checkpoint | Documented training | Disposition |
| --- | --- | --- |
| `yolo-sn-ball.pt` | SoccerNet-v3; no further fine-tuning listed | Candidate |
| `yolo-sn-ball-opt.pt` | SoccerNet-v3, then SoccerNet-v3D optimized boxes | Candidate |
| `yolo-issia-ball-opt.pt` | SoccerNet-v3, then ISSIA-3D optimized boxes | Exclude |

The same source states ISSIA training/validation uses cameras 3-6, with cameras 1-2 held out. Thus the excluded checkpoint has documented training-camera overlap with four views of the user's six-camera fixture. Holding out cameras 1-2 does not establish independent-match testing.

Canonical author-published URLs:

- [Base weights](https://github.com/mguti97/SoccerNet-v3D/releases/download/v1.0.0/yolo-sn-ball.pt)
- [SoccerNet optimized-box weights](https://github.com/mguti97/SoccerNet-v3D/releases/download/v1.0.0/yolo-sn-ball-opt.pt)
- [Release page](https://github.com/mguti97/SoccerNet-v3D/releases/tag/v1.0.0)

The [expanded release asset listing](https://github.com/mguti97/SoccerNet-v3D/releases/expanded_assets/v1.0.0) confirms both candidate filenames, each displayed as 48.9 MB, uploaded on 2025-04-16. It also lists the excluded ISSIA checkpoint at 146 MB. Asset size does not prove architecture or parameter count. No SHA256, model contents, successful complete binary transfer or runtime compatibility was verified here. Release asset URLs are not immutable content hashes.

## Training manifests: published, not fully verified

The README publishes [SNv3D-train.txt](https://github.com/mguti97/SoccerNet-v3D/releases/download/v1.0.0/SNv3D-train.txt) for combined training/validation image-and-annotation membership and [SNv3D-test.txt](https://github.com/mguti97/SoccerNet-v3D/releases/download/v1.0.0/SNv3D-test.txt) for test membership. It also describes a `set` train/test field in [SNv3D.csv](https://github.com/mguti97/SoccerNet-v3D/releases/download/v1.0.0/SNv3D.csv). [Source](https://github.com/mguti97/SoccerNet-v3D#weights)

The release listing independently confirms manifest assets of 156 KB and 37.7 KB, respectively. However, the web reader returned stale signed release-asset redirects; a query-qualified attempt returned a cache miss. **Manifest bodies were not read.** No row counts, match lists, internal disjointness, hashes, or separate train-versus-validation allocation are asserted. This is verified publication of manifests, not verification of their contents.

The [paper, section 4.4](https://openaccess.thecvf.com/content/CVPR2025W/CVSPORTS/papers/Gutierrez-Perez_SoccerNet-v3D_Leveraging_Sports_Broadcast_Replays_for_3D_Scene_Understanding_CVPRW_2025_paper.pdf) identifies YOLOv11-l: base training uses the **full SoccerNet-v3 training set**, followed by optimized-box fine-tuning for the SoccerNet variant. Consequently a future audit must reconcile the published SNv3D manifest with the full base-training set, not assume the fine-tuning subset exhausts the lineage. Initial pretrained-checkpoint identity, its complete upstream data lineage, and a reproducible checkpoint-to-run binding were not established in the inspected materials.

These are detectors of small soccer balls, not demonstrated lightweight/nano models. Section 4.5 reports inadequate ISSIA generalization for the SoccerNet-trained models. Table 2 reports base AP@0.5 of 0.39 on ISSIA-3D versus 0.65 for the ISSIA-fine-tuned detector; the latter is ineligible for the independent test. This is published benchmark evidence, not performance on the local fixture. Do not confuse 3D localization precision with 2D detection recall. [Paper](https://openaccess.thecvf.com/content/CVPR2025W/CVSPORTS/papers/Gutierrez-Perez_SoccerNet-v3D_Leveraging_Sports_Broadcast_Replays_for_3D_Scene_Understanding_CVPRW_2025_paper.pdf)

## Independence of evaluation media

### ISSIA six-camera fixture

The author documents SoccerNet-only training for the two candidates, separately from ISSIA fine-tuning. This supports **documented non-ISSIA task training**. It does not prove that every upstream pretraining image, unreported training input or model-selection decision avoided ISSIA. Publication of ISSIA evaluation also means ISSIA is not an unseen benchmark to the authors. [Configuration source](https://github.com/mguti97/SoccerNet-v3D#weights)

### Alfheim

The [official Alfheim publisher](https://datasets.simula.no/alfheim/) identifies Norwegian stadium recordings from November 2013, including Tromso-Tottenham on 2013-11-28 with panorama ball-position annotations. The [original SoccerNet-v3 paper](https://orbi.uliege.be/bitstream/2268/292503/1/Cioppa2022ScalingUp.pdf) describes its source corpus as European broadcast matches from 2014-2017.

**Inference:** those dates and acquisition descriptions support source-level separation of Alfheim from the documented SoccerNet task-training corpus. They are not a hash/perceptual comparison of actual training images and cannot certify the entire upstream checkpoint lineage. Alfheim remains the stronger independent-domain candidate here, subject to that qualification. Its publisher restricts use to non-commercial research and prohibits player re-identification and player/club performance profiling; keep its use confined to the permitted ball-detection research task.

### Roboflow DFL `08fd33_0.mp4`

Roboflow's [official setup script](https://github.com/roboflow/sports/blob/main/examples/soccer/setup.sh) maps this filename to Google Drive ID `1OG8K6wqUw9t7lp9ms1M48DxRhwTYciK-`. Its [official football notebook](https://colab.research.google.com/github/roboflow-ai/notebooks/blob/main/notebooks/football-ai.ipynb) identifies these samples as DFL Bundesliga Data Shootout competition material. This verifies distribution provenance, not training exclusion or a general media license.

The [SoccerNet publisher's corpus description](https://huggingface.co/datasets/SoccerNet/SoccerNet_raw_HQ/blob/main/README.md) includes `germany_bundesliga`, seasons 2014-2015 through 2016-2017. Shared competition alone does not prove overlap, but different filenames, platforms or clip encodings do not disprove it. The DFL clip's match/date/time was not resolved against the actual base-training and fine-tuning manifests. **Status: unresolved possible match/event/frame overlap, not certified independent and not confirmed contaminated.** Even different frames of the same match can compromise a strict independent-match claim.

## Licensing and deployment gate

- The [author repository LICENSE](https://github.com/mguti97/SoccerNet-v3D/blob/main/LICENSE) is GPL-2.0. A repository license label alone is not a separately verified weight-specific grant or clearance for source footage.
- The architecture provider's [licensing statement](https://www.ultralytics.com/license) says its trained models fall under AGPL-3.0 by default, with an Enterprise alternative. Treat this as the provider's stated position; the interaction with the author's GPL-2.0 repository requires clarification, not an assumption of permissive deployment rights.
- [SoccerNet's official data access page](https://www.soccer-net.org/data) requires NDA acceptance for protected video datasets. Public checkpoint availability does not transfer broadcast rights. Obtain explicit weight-license and upstream-rights clarification before redistribution or proprietary integration. This report is not legal clearance.

## Remaining evidence required

1. Inspect both text manifests and the full SoccerNet-v3 base-training membership; reconcile fine-tuning membership and validation splits.
2. Obtain training configuration, initialization lineage and a checkpoint/run binding from the authors; record exact artifact hashes during a separately authorized download.
3. Resolve DFL clip match/date/time and compare match identities, events and near-duplicate frames across all relevant training stages. Check actual Alfheim samples as well before claiming independently proven zero overlap.
4. Evaluate both candidates on frozen ISSIA and independent-media samples without changing acceptance thresholds. No local accuracy, latency, export or integration claim is made here.

Verification of this deliverable: primary README, release metadata, paper and dataset/provider pages reviewed; manifest-body access failures explicitly retained. No source changes, model downloads or executable checks were needed or performed. The referenced OpenWiki quickstart was absent from both the workspace root and this project; no generated wiki pages were edited.

## Subsequent local verification

The parent task subsequently downloaded the base checkpoint and both manifests,
inspected their contents and completed real inference. The access limitations
above describe this desk-research stage only, not the final task outcome. See
[local evaluation](football-soccernet-ball-evaluation-20261120.md) for artifact
hashes, manifest row checks, ONNX parity, frozen-video scores and limitations.
The author-level non-ISSIA training evidence is stronger than an unverified model
card, but still does not certify every upstream pretraining image.
