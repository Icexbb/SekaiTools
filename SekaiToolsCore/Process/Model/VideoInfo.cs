using System.Drawing;
using Emgu.CV;
using Emgu.CV.CvEnum;

namespace SekaiToolsCore.Process.Model;

public class VideoInfo
{
    public readonly FrameRate Fps;
    public readonly int FrameCount;
    public readonly double FrameRatio;
    public readonly string Path;
    public readonly Size Resolution;

    internal VideoInfo(string path, VideoStateMetadata metadata)
    {
        Path = path;
        Resolution = new Size(metadata.Width, metadata.Height);
        FrameRatio = metadata.Height > 0 ? metadata.Width / (double)metadata.Height : 16.0 / 9.0;
        Fps = new FrameRate(metadata.Fps);
        FrameCount = metadata.FrameCount;
    }

    public VideoInfo(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("File not found", path);
        Path = path;

        using var video = new VideoCapture(Path);
        Resolution = new Size((int)video.Get(CapProp.FrameWidth), (int)video.Get(CapProp.FrameHeight));
        FrameRatio = Resolution.Height > 0 ? Resolution.Width / (double)Resolution.Height : 16.0 / 9.0;
        Fps = new FrameRate(video.Get(CapProp.Fps));
        FrameCount = (int)video.Get(CapProp.FrameCount);
    }
}