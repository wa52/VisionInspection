# Alfheim access and identity-test suitability

Research date: 2026-11-14. Scope: official Simula sources only; metadata research, no video downloads, no code changes.

## Decision summary

- **Individual simultaneous camera material: advertised, not decoded or alignment-validated here.** This is not merely a broadcast-video collection or panorama-only release. Do not interpret "raw" as uncompressed sensor video.
- **Whole matches: two advertised, with both halves listed.** Completeness at frame level, stoppage time, missing segments and usable overlap remain unverified.
- **Current download availability: public URLs remain indexed; successful live transfer is NOT established.** Direct requests failed in this environment. Do not label the dataset either confirmed downloadable today or definitively offline.
- **Anonymous global identity/de-duplication: permission unresolved.** Obtain written clarification before cross-camera identity association; anonymous output alone does not settle the restriction.

## Official description and restrictions

The [official Alfheim page](https://datasets.simula.no/alfheim/) describes midfield camera arrays, individual streams and a stitched full-field panorama. It advertises two complete games: Tromso IL versus Stromsgodset (2013-11-03) and Anzhi (2013-11-07), organized by half. Video uses timestamped three-second H.264 segments; the overall dataset exceeds 100 GB. ZXY player telemetry is supplied at 20 Hz, with randomized sensor identities. General tracking is allowed, but player re-identification and player/club performance profiling are prohibited; use is restricted to non-commercial research. No named standard license or explicit anonymous cross-camera exception was found in the retrieved page text.

## Exact download paths and advertised sizes

The [official download root](https://datasets.simula.no/downloads/alfheim/) lists 2013-11-03, 2013-11-07 and 2013-11-28. The extra date is not evidence of a third complete multicamera match. Its indexed [ball directory](https://datasets.simula.no/downloads/alfheim/2013-11-28/ball/) lists `Balltrack.zip` (395K), a README and a track directory; its full contents were not examined.

Each half directory below lists archives `0.tgz`, `1.tgz`, `2.tgz`, `panorama.tgz` and matching expanded subdirectories `0/`, `1/`, `2/`, `panorama/`. Sizes are Apache's rounded display values, not exact bytes or independently measured transfer sizes.

| Match / half | Official directory | Camera 0 | Camera 1 | Camera 2 | Panorama |
| --- | --- | --- | --- | --- | --- |
| 2013-11-03 first | https://datasets.simula.no/downloads/alfheim/2013-11-03/First%20Half/ | 884M | 1.0G | 891M | 9.5G |
| 2013-11-03 second | https://datasets.simula.no/downloads/alfheim/2013-11-03/Second%20Half/ | 839M | 1.0G | 922M | 9.6G |
| 2013-11-07 first | https://datasets.simula.no/downloads/alfheim/2013-11-07/First%20Half/ | 824M | 920M | 839M | 8.7G |
| 2013-11-07 second | https://datasets.simula.no/downloads/alfheim/2013-11-07/Second%20Half/ | 812M | 928M | 818M | 9.5G |

Example exact archive URL (not downloaded):
https://datasets.simula.no/downloads/alfheim/2013-11-03/First%20Half/0.tgz

Example exact expanded camera directory:
https://datasets.simula.no/downloads/alfheim/2013-11-03/First%20Half/2/

That [camera-2 listing](https://datasets.simula.no/downloads/alfheim/2013-11-03/First%20Half/2/) exposes individual timestamped H.264 files, for example `0056_2013-11-03 18:01:14.248366000.h264` (1.2M). The [panorama listing](https://datasets.simula.no/downloads/alfheim/2013-11-03/First%20Half/panorama/) similarly exposes segments, including `0035_2013-11-03 18:01:12.794293000.h264` (11M). Thus a bounded sample need not fetch a half-game archive, assuming live access succeeds. These example timestamps and sequence numbers differ: do not align cameras by equal filename index alone.

The four sets of three camera archives amount to roughly 10-11 GB using rounded listings; panoramas add roughly 37 GB. This is a planning estimate, not a replacement for the official overall size: expanded files and archives coexist, and the dataset includes other assets. Allow additional extraction/decoding space and avoid recursively mirroring everything.

## Availability evidence and limits

- The research service returned indexed content of the official landing page (reported crawled today), download root and half directories (generally reported crawled last month), plus expanded segment listings. Only Simula-hosted content was used as factual evidence, not third-party descriptions.
- Live opening of the landing page returned HTTP 502 through the research service on repeated attempts. Other directory opens returned timeout errors. A local `curl` request failed DNS resolution. These are observed access failures, not proof of server-wide removal.
- Public Apache listings show direct paths without a visible sign-in/request gate. This does not prove anonymous GET success, absence of rate limits, or a guaranteed service level. No bandwidth quota, rate limit, resumable-transfer behavior or checksum was verified.
- No video, archive or sensor payload was downloaded. No HEAD/range response, archive integrity, codec decoding, frame rate, resolution, calibration, synchronization accuracy, continuous match coverage or cross-camera overlap was verified.

## License ambiguity for the proposed test

Interpretation, not legal clearance: retaining a stable anonymous ID across cameras may be understood as ordinary object tracking, but may also fall within player re-identification. The retrieved restrictions do not define that boundary. Lack of real names is not an explicit exemption. A research-only experiment inside a commercial inspection-product effort also cannot automatically be classified as non-commercial.

Before use, ask the dataset custodian to confirm in writing:

1. Whether temporary, match-local anonymous global IDs and duplicate suppression across simultaneous cameras are permitted, with no real-world identity linkage.
2. Whether comparison against randomized ZXY IDs is permitted, and whether IDs are stable across cameras/halves; no camera-level identity ground-truth correspondence was established here.
3. Whether the intended organization's evaluation counts as non-commercial research, especially if it informs a commercial product.
4. Whether local derived labels/embeddings, retention, publication of aggregate metrics and redistribution of clips/annotations are permitted, and which attribution is required.

Conservative test boundary pending clarification: no real-name/roster linkage, no player or club performance profiles, no cross-match identity database, no commercial deployment and no redistribution. These precautions are a proposed scope, not evidence that permission has been granted. Do not assign a Creative Commons or other open-data license by inference from public download access or another Simula dataset.

## Verification of this deliverable

Documentation-only research. The requested file was added using apply_patch and checked after saving. Existing worktree changes were left untouched. No build or software functional test is relevant to this note; dataset download, decoding, synchronization and legal authorization remain explicitly unverified.
