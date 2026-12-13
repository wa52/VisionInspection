using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using OpenCvSharp;

namespace VisionInspection.Modules.Football;

public enum FootballLiveSourceKind { VideoFile, Camera, Rtsp }

public sealed record FootballLiveSource(FootballLiveSourceKind Kind, string Address)
{
    public async IAsyncEnumerable<FootballLiveFrame> Read([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(Kind)) throw new ArgumentOutOfRangeException(nameof(Kind));
        if (string.IsNullOrWhiteSpace(Address)) throw new ArgumentException("请选择视频、相机或RTSP地址。");
        if (Kind == FootballLiveSourceKind.VideoFile && !File.Exists(Address)) throw new FileNotFoundException("视频文件不存在。", Address);
        if (Kind == FootballLiveSourceKind.Camera && (!int.TryParse(Address, out var id) || id < 0)) throw new ArgumentException("相机编号需要非负整数。");
        if (Kind == FootballLiveSourceKind.Rtsp && (!Uri.TryCreate(Address, UriKind.Absolute, out var uri) || uri.Scheme != "rtsp")) throw new ArgumentException("请输入有效RTSP地址。");
        cancellationToken.ThrowIfCancellationRequested();
        using var capture = Kind switch
        {
            FootballLiveSourceKind.Camera => new VideoCapture(int.Parse(Address), VideoCaptureAPIs.DSHOW),
            FootballLiveSourceKind.Rtsp => new VideoCapture(Address, VideoCaptureAPIs.FFMPEG,
                // OpenCV 53/54 are open-only FFmpeg timeout properties missing from this managed enum.
                [53, 3000, 54, 1000]),
            _ => new VideoCapture(Address)
        };
        if (!capture.IsOpened()) throw new IOException("无法打开实时图像来源。");
        var fps = capture.Fps;
        if (!double.IsFinite(fps) || fps <= 0)
        {
            if (Kind == FootballLiveSourceKind.VideoFile) throw new InvalidDataException("视频帧率未知，不能模拟实时播放。");
            fps = 0;
        }
        var streamId = Guid.NewGuid().ToString("N");
        var clock = Stopwatch.StartNew();
        long index = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var image = new Mat();
            var handedOff = false;
            try
            {
                if (!capture.Read(image) || image.Empty())
                {
                    if (Kind == FootballLiveSourceKind.VideoFile) yield break;
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new IOException("实时图像读取失败或超时；会话已停止。");
                }
                var timestamp = Kind == FootballLiveSourceKind.VideoFile ? index * 1000d / fps : clock.Elapsed.TotalMilliseconds;
                if (Kind == FootballLiveSourceKind.VideoFile)
                {
                    var delay = timestamp - clock.Elapsed.TotalMilliseconds;
                    if (delay > 0) await Task.Delay(TimeSpan.FromMilliseconds(delay), cancellationToken).ConfigureAwait(false);
                }
                var frame = new FootballLiveFrame(image, index++, timestamp, fps, streamId, Stopwatch.GetTimestamp());
                handedOff = true;
                yield return frame;
            }
            finally { if (!handedOff) image.Dispose(); }
        }
    }
}
