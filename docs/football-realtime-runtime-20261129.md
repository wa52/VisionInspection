# Football realtime execution layer

## Implemented scope

Football-only runtime APIs were added under Modules/Football/Runtime. They do
not modify industrial nodes, the shared SDK, PipelineRunner or saved workflows.
The existing platform GUI has NOT been wired to these APIs. This is an executable
runtime/demo implementation, not a claim of complete GUI delivery.

- FootballRealtimeRunner: independent acquisition/processing, one pending frame,
  newest-frame replacement, explicit captured/processed/dropped counts, errors,
  cancellation, image ownership and cleanup.
- FootballLiveSource: file replay paced at the file's reported average FPS;
  camera-index and RTSP input adapters. Each session gets a fresh stream ID.
- Frames retain original source indices/timestamps. Consumers clone images they
  retain; the runner disposes consumed, superseded and cancelled frames.

Realtime dropping is an explicit football latency policy. It is not suitable
for silently replacing the industrial workpiece trigger queue. Inference is not
faster merely because fewer frames are processed, and recall on dropped frames
is not measured. Camera internal/network buffering is outside the one-frame
application buffer guarantee.

## Actual execution

The isolated demo uses the existing FootballDetectionNode and
FootballTrackingNode, DirectML, the tested native/15 ball search configuration,
camera-motion compensation, and ReID disabled. It processes actual pixels, not
cached detections. No ground truth is supplied to inference.

Final sequential run, after the regression suite completed:

- File: research/crossview_20261128/tacticam.mp4.
- 201 captured, 89 processed, 112 dropped; frame accounting verified.
- Runtime 8.420 seconds; 10.57 processed FPS.
- Mean frame completion age 98.47 ms; P95 249.07 ms, including startup.
- Last processed frame 200. EOF consumed and all processing exited normally.

These ages start at source publication inside this process, not physical sensor
exposure or RTSP sender time. File timing is average-FPS simulation, not exact
variable-frame-rate PTS playback. This is NOT 25-FPS full-frame inference,
multicamera realtime acceptance, long-run performance or accuracy validation.
Previous paced_tacticam_retry output is diagnostic; only paced_tacticam_final
is used for the figures above. No field/referee/player count accuracy is claimed.

## Verification and known limits

Three new deterministic tests cover replacement under a blocked consumer,
exact dropping/image release, producer failure propagation, cancellation and
runner reuse after stopping/failure. Full regression: 658 passed, zero failed,
zero skipped, using the existing real-model test environment flags.

The first file-source attempt failed when forcing FFmpeg. File replay was fixed
to use the working automatic video backend; the failed output was not reused.
RTSP still explicitly requires FFmpeg. Its configured open/read timeouts are
the OpenCV open-only properties 53 and 54, documented for FFmpeg/GStreamer:
https://docs.opencv.org/4.13.0/d4/d15/group__videoio__flags__base.html
RTSP backend availability has NOT been established on the target deployment.
No RTSP server or physical USB camera was supplied/tested. Native camera-driver
reads may block beyond cancellation; bounded device shutdown must be verified
with the actual driver before unattended use. Automatic reconnect is not added.

No UI was changed or screenshot acceptance claimed. Existing industrial source
and installed executable hashes match the recorded baseline; no deployment or
daily shortcut replacement was performed.

## Demo invocation

From PowerShell:

```powershell
dotnet D:\codex\football-node-qa\research\realtime_20261129\bin\Debug\net8.0-windows\RealtimeDemo.dll VideoFile D:\codex\football-node-qa\research\crossview_20261128\tacticam.mp4 D:\codex\football-node-qa\research\realtime_20261129\new_run
```

Use a new output directory; previous runs are never overwritten. Ctrl+C requests
stop, after any current synchronous inference/read returns. Camera and Rtsp are
accepted adapter kinds but remain device/backend integration work, not tested
deployment modes. Do not put private RTSP credentials in public logs or chat.

Final evidence: D:/codex/football-node-qa/research/realtime_20261129/
paced_tacticam_final/summary.json and frames.jsonl.
