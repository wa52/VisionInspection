# Public football-ball model candidates

Research date: 2026-11-09. Scope: association football (soccer), especially a ball occupying few pixels; not tennis, American football, or generic COCO sports-ball detection. Research sidecar only: no model downloads to disk, checkpoint execution, export, application edits, or local accuracy evaluation were performed. The existing two-class acceptance model was not inspected or replaced.

## Decision for the evaluation harness

1. Evaluate the official Roboflow ball-only checkpoint using tiles, not just a full frame squeezed into 640 pixels. It is a large model for small objects, not a small/lightweight network.
2. Evaluate martinjolif's dedicated YOLO11n football-ball checkpoint as the lightweight independent training alternative. Its dataset is Roboflow-derived, so independent author/training does not imply independent data provenance.
3. Keep Dura-S's author-exported ONNX as an optional different-camera-domain comparison. It needs a different decoder and 1920-pixel input; it is not a drop-in replacement.

All three have concrete anonymous download endpoints below. Availability is not a safety certification or proof of suitability.

## 1. Official Roboflow sports football-ball checkpoint

- Provenance: Roboflow's [official setup script](https://github.com/roboflow/sports/blob/main/examples/soccer/setup.sh) explicitly downloads this Drive ID and saves it as `football-ball-detection.pt`.
- [Script's download URL](https://drive.google.com/uc?id=1isw4wx-MK9h9LMr36VvIWlJD6ppUvw7V).
- [Confirmed binary endpoint](https://drive.usercontent.google.com/download?id=1isw4wx-MK9h9LMr36VvIWlJD6ppUvw7V&export=download&confirm=t).
- Anonymous verification: the script URL returns a Google Drive virus-scan warning, not model bytes. Its confirmation identifies `football-ball-detection-v2.pt` (130M). HEAD against the confirmed endpoint returned HTTP 200, `application/octet-stream`, attachment filename `football-ball-detection-v2.pt`, length **136,786,099 bytes**, last modified 2024-07-25. No login or API token was used. Drive quotas/confirmation behavior can change; `gdown` is the author's intended downloader.
- Architecture/input/classes: the [author's training article](https://roboflow.com/blog/tracking-ball-sports-computer-vision) describes YOLOv8x, 50 epochs, soccer frames split into 2x2 tiles and resized to 640x640. It reports mAP50 0.925 and mAP50-95 0.57, while emphasizing false negatives, blur, distant balls and confusable objects. These are tutorial/model-version results, **not independently established metrics for the current Drive bytes**. The checkpoint's exact variant and single-class name/id must be inspected before integration.
- Runtime evidence: [official soccer source](https://github.com/roboflow/sports/blob/main/examples/soccer/main.py) loads this ball checkpoint with Ultralytics YOLO and uses 640x640 slices, `imgsz=640`, cross-tile NMS at 0.1, then temporal BallTracker filtering. Do not apply its separate four-class player-model mapping to the dedicated ball checkpoint.
- License: the [sports repository license](https://github.com/roboflow/sports/blob/main/LICENSE) is MIT for the software. It does not establish a separate, unambiguous MIT grant for externally hosted trained weights; underlying Ultralytics and dataset terms need review before redistribution/commercial embedding. Weight-specific license remains unconfirmed here.
- Format: author `.pt`, no official ONNX file verified. Ultralytics export is plausible from the official loader, but not tested here.

## 2. martinjolif/yolo-football-ball-detection: dedicated lightweight alternative

- [Author model card](https://huggingface.co/martinjolif/yolo-football-ball-detection), [file listing](https://huggingface.co/martinjolif/yolo-football-ball-detection/tree/main), [public metadata](https://huggingface.co/api/models/martinjolif/yolo-football-ball-detection).
- [Pinned checkpoint download](https://huggingface.co/martinjolif/yolo-football-ball-detection/resolve/63666b30e2a4973e089c982769f146af54530750/yolo-football-ball-detection.pt).
- Anonymous verification: metadata says `private=false`, `gated=false`, `disabled=false`; pinned binary HEAD returned HTTP 200, `application/octet-stream`, **5,535,706 bytes**. Revision: `63666b30e2a4973e089c982769f146af54530750`.
- Architecture/classes/license: author declares **YOLO11n**, fine-tuned for soccer, one class `ball`, **AGPL-3.0**. Numeric class mapping should still be checked in checkpoint/export metadata.
- Input: model card does not establish the trained input dimensions. The [author's dataset page](https://huggingface.co/datasets/martinjolif/football-ball-detection) illustrates training with `imgsz=640`, but that example is not proof of this checkpoint's training size. Start a controlled 640 export only after checking checkpoint args; evaluate tiles separately.
- Author test results: 125 images / 125 ball instances, precision 0.8879, recall 0.8000, F1 0.8417, mAP50 0.8910, mAP50-95 0.5510. Small size/motion blur remain difficult; the author warns of drops on non-broadcast footage, unusual angles and low resolution. These results cannot be compared directly with Roboflow's different split.
- Provenance caveat: its dataset points back to a Roboflow Universe football-ball dataset; avoid assuming zero overlap with Roboflow evaluation material. Author card's `wget .../blob/main/...` example targets HTML; use the `/resolve/<revision>/...` binary URL above instead.
- Format: public `.pt` only; no ONNX in the inspected file list. The listing exposes pickle imports including standard Ultralytics model classes. That is not proof of maliciousness or safety. Author documents `YOLO(...)` loading; export remains unverified.

## 3. Dura-S/reco-yolo26s-football: author ONNX fallback

[Author card](https://huggingface.co/Dura-S/reco-yolo26s-football), [public metadata](https://huggingface.co/api/models/Dura-S/reco-yolo26s-football).

- [Pinned ONNX download](https://huggingface.co/Dura-S/reco-yolo26s-football/resolve/d20231484951d4ebf3f9f2a7437aa922a4c1b395/best.onnx).
- [Pinned author PT download](https://huggingface.co/Dura-S/reco-yolo26s-football/resolve/d20231484951d4ebf3f9f2a7437aa922a4c1b395/best.pt).
- Metadata: public, ungated, enabled. ONNX HEAD: HTTP 200, binary, **39,537,789 bytes**. PT bytes were not separately checked.
- Author: YOLO26s, AGPL-3.0, trained from scratch on amateur soccer camera tiles; classes **0 person, 1 ball, 2 referee**. Input RGB float32 0..1 NCHW `1x3x1920x1920`; ONNX output `1x300x6`, rows `x1,y1,x2,y2,confidence,class_id`, author-described NMS included. Not a raw YOLOv8 tensor.
- Author ball validation: precision 0.751, recall 0.636, mAP50 0.682, mAP50-95 0.465. Validation selected the checkpoint. Separate match: two tiles found 64/94 balls at confidence 0.10 versus 52/94 whole-frame; under-12-pixel balls mostly missed. One rig type, fisheye camera frames rather than panoramas; transfer unmeasured. Low-threshold false positives include white footwear. Author uses temporal logic; detection alone is insufficient.

## Export and safety handoff

The [Ultralytics export documentation](https://docs.ultralytics.com/modes/export/) supports custom checkpoint to ONNX conversion and explicit image size/opset settings. Compatibility does not mean arbitrary downloaded pickle files are safe to load. Prefer the author ONNX when suitable; inspect and export PT only in a disposable, least-privilege environment without credentials, private files, or unnecessary network access. Pin source revision and dependencies; record local SHA-256 before loading. Do not disable loader safety checks globally in the workstation application.

For Roboflow/YOLO11n, a proposed sandbox export configuration is `format=onnx`, explicit `imgsz=640`, `batch=1`, `dynamic=False`, CPU, and an opset supported by the local runtime. Confirm the installed exporter version's NMS options, tensor shape, class names, normalization and letterboxing; compare PT/ONNX predictions on identical crops before accepting. No export command has been executed by this sidecar.

The harness should measure ball recall by original-image diameter (especially <12 px), false positives per frame, occluded/airborne balls, latency including all tiles, and temporal continuity. Keep raw detections separate from tracker output. Do not equate the three authors' aggregate metrics with acceptance performance or assume a fixed confidence threshold transfers between models.

## Excluded and verification limits

- [RajatDave soccer_ball.pt](https://huggingface.co/RajatDave/soccer-ball-detection/blob/main/soccer_ball.pt) was not selected: Hugging Face displayed Unsafe/Suspicious scan indicators, including a ClamAV signature. A scan flag is not a conclusive malware diagnosis, but it prevents treating this as a safely exportable fallback without separate security investigation.
- No tennis model is included. No Roboflow hosted-inference API or gated dataset export is required for these model URLs.
- Checks performed: primary author pages/source, public model metadata, anonymous binary HEAD responses, and Drive confirmation-page inspection. No full binary transfer, checksum validation, checkpoint introspection, ONNX graph check, inference, timing, or local footage evaluation. Direct artifact accessibility is verified only to the stated HTTP-header level.
- The instructed `openwiki/quickstart.md` was absent in both this project and `D:/codex`; no generated wiki page was edited. This document is the only intended file change.
