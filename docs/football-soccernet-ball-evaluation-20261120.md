# SoccerNet-only ball detector evaluation

## Candidate and provenance

Local evaluation uses the author's [yolo-sn-ball.pt](https://github.com/mguti97/SoccerNet-v3D#weights),
not the separately published ISSIA-fine-tuned model. Official training metadata
records YOLO11l, snv3.yaml, 1280 input and 200 epochs. The task has one class: ball.
Original checkpoint SHA256:
e8c1a900300893c34bf36c964c5854ed93603470e04a4a8eba73f70e4eea148b.
Exported ONNX SHA256:
7bc6b12b82d87873cc547e354dfc0f2272f333a85e818ad3e048a021cb739e81.

The author distinguishes SoccerNet-only and ISSIA-fine-tuned training. Downloaded
SNv3D manifests contain 3241 training/validation rows and 810 test rows, no exact
row intersection and no ISSIA/Film Role identifiers. This corroborates documented
non-ISSIA task training, not a complete audit of every upstream pretraining image.
The optimized-box manifest does not exhaust the full base SoccerNet-v3 training
inventory. Absolute zero-overlap certification is therefore not claimed.

The original PyTorch checkpoint was read with weights_only=True and a restricted
allowlist of installed torch/ultralytics layer classes. ONNX checker passed.
PyTorch versus CPU ONNX outputs agree on one real image from each evaluation
domain: maximum geometry difference below 0.001 pixels in model coordinates and
confidence difference below 0.0000002. No model was installed in the daily app.

## Frozen evaluation

Artifacts are under D:/codex/football-node-qa/independent_20261117.
Protocol: soccernet20_protocol.json. Primary confidence 0.1, secondary 0.25;
matching distance remains 12 native pixels. No threshold/tolerance adjustment
based on results. All crops are fixed full-image tiling, not truth-guided.

- ISSIA: same 780 images from all six cameras; 76 manually accepted visible
  ball points, including 17 distant-ball points; 100 stationary-mark negatives.
- Alfheim: 30 frames from the same two adjacent clips, 25 accepted visible ball
  points. Independent source/date domain relative to documented SoccerNet task
  training. Research ball detection only, no player identity or statistics.
- DFL 08fd33_0: 15 frames, 12 accepted visible ball points. Supplemental only;
  match overlap with SoccerNet remains unresolved.

The existing C# football plugin's Detect path is exercised with DirectML. These
are detector/crop-search benchmarks, not full tracking/fusion pipeline tests.
Single repetitions do not establish stable long-run throughput.

## Initial results

| Test, primary threshold | Existing whole frame | New whole frame | New fixed grid |
| --- | --- | --- | --- |
| ISSIA visible points | 51/76 | 69/76 | 71/76 |
| ISSIA distant points | 0/17 | 10/17 | 12/17 |
| Alfheim points | 0/25 | 0/25 | 11/25 |
| DFL supplemental points | 5/12 | 10/12 | 12/12 |

Existing complete temporal/crop pipeline previously achieved 59/76 and 1/17;
do not compare it as though it were the same whole-frame configuration above.
On ISSIA whole-frame, new versus freshly repeated existing detector-call means
are 63.52 versus 6.28 ms per image, excluding first five images. This is about
10 times slower, not a real-time six-camera improvement. New ISSIA grid uses
two passes, averaging 133.30 ms/image (P95 165.55 ms). Both ISSIA modes have
zero false detections in the 100 frozen stationary-mark regions, not a claim
of zero false detections over all 780 images. Alfheim fixed grid
requires eight 1280 passes and averages 534.38 ms/image. DFL grid requires two
passes and averages 124.13 ms/image. PNG-inclusive timing is retained separately.

## False-positive review and limits

All 45 unmatched independent/supplemental crops at confidence 0.1 were viewed:

- Alfheim: nine player-body false detections, 25 floodlight false detections,
  seven real-ball localization failures beyond frozen tolerance, one uncertain
  background object. Floodlights lie outside the existing field polygon.
- DFL: two advertisement-mark false detections, one uncertain board-side object.

Localization failures remain recall misses. Uncertain objects are not silently
counted as false. Full-frame precision and whole-sequence recall remain unknown;
these selected positive crops do not exhaustively label every visible object.
Raw outputs, review sheets, per-candidate review decisions and model hashes are
retained locally. Research-restricted media is not published.

## Same-day fixed-grid baseline

| Frozen subset, confidence 0.1 | Existing fixed grid | New fixed grid |
| --- | --- | --- |
| ISSIA visible points | 58/76 | 71/76 |
| ISSIA distant points | 0/17 | 12/17 |
| ISSIA mean detector-call time per image | 48.13 ms | 133.30 ms |
| Alfheim visible points | 0/25 | 11/25 |
| Alfheim mean detector-call time per image | 218.20 ms | 534.38 ms |

Grid edge is the native model input edge: 640 for existing weights and 1280 for
the new model, with the same 128-pixel overlap. This preserves native small-ball
detail without truth-guided tiles; the different model sizes and pass counts
are part of the measured configuration, not controlled architecture-only tests.
Fresh baseline files use the repeat20 suffix and do not overwrite historical
artifacts. Frozen temporal-pipeline results and fixed-grid results are separate
experiments. All 780 expected camera/frame IDs are verified before scoring.

## Decision

The candidate improves distant-ball recall and merits further football-only
testing, but does not pass production acceptance: independent recall remains
44%, false candidates occur, and inference is substantially slower. Keep the
current daily model and industrial nodes unchanged. Licensing of author GPL-2.0
materials versus upstream Ultralytics model obligations needs clarification
before distribution or commercial integration.

No production source/UI change was needed for this test. The isolated benchmark
built successfully. The daily industrial YoloNode.cs, ByteTrackNode.cs and daily
VisionInspection.exe/.dll hashes match the recorded baseline.
