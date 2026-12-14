using System.Drawing;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using SekaiToolsCore.Abstractions;
using SekaiToolsCore.Process.Model;
using SkiaSharp;

namespace SekaiToolsCore.Match.TemplateMatcher;

public enum TemplateUsage
{
    DialogNameTag,
    DialogContent,
    BannerContent,
    MarkerContent
}

public class TemplateManager(
    Size videoResolution,
    ITemplateResourceProvider resourceProvider,
    bool noScale = false) : IDisposable
{
    private const string MenuSignBase = "menu-107px.png";
    private const string DbFontBase = "FOT-RodinNTLGPro-DB.otf";
    private const string EbFontBase = "FOT-RodinNTLGPro-EB.otf";
    private readonly Dictionary<string, GaMat> _markerTemplates = new(StringComparer.Ordinal);
    private readonly object _matchLock = new();
    private readonly Dictionary<TemplateUsage, Dictionary<string, GaMat>?> _matchTemplate = new();

    private readonly Dictionary<TemplateUsage, Dictionary<string, Mat>?> _template = new();
    private SKTypeface? _dbTypeface;
    private SKTypeface? _ebTypeface;

    private Mat? _menuSign;

    public void Dispose()
    {
        foreach (var usageTemplates in _matchTemplate.Values)
        {
            if (usageTemplates == null) continue;
            foreach (var template in usageTemplates.Values)
                template.Dispose();
            usageTemplates.Clear();
        }

        _matchTemplate.Clear();
        foreach (var template in _markerTemplates.Values) template.Dispose();
        _markerTemplates.Clear();

        _menuSign?.Dispose();
        _menuSign = null;
        foreach (var usageTemplates in _template.Values)
        {
            if (usageTemplates == null) continue;
            foreach (var template in usageTemplates.Values)
                template.Dispose();
            usageTemplates.Clear();
        }

        _template.Clear();
        _dbTypeface?.Dispose();
        _ebTypeface?.Dispose();
        _dbTypeface = null;
        _ebTypeface = null;
    }

    public Mat GetMenuSign()
    {
        if (_menuSign != null) return _menuSign;
        var menuTemplatePath = resourceProvider.GetVideoProcessResourcePath(MenuSignBase);
        if (!File.Exists(menuTemplatePath)) throw new FileNotFoundException();
        var menuTemplate = CvInvoke.Imread(menuTemplatePath, ImreadModes.Unchanged)!;
        var menuSize = GetMenuSignSize(videoResolution);

        CvInvoke.Resize(menuTemplate, menuTemplate, new Size(menuSize, menuSize));
        _menuSign = menuTemplate;
        return menuTemplate;
    }

    public static int GetMenuSignSize(Size videoSize)
    {
        const double standardRatio = 16.0 / 9.0;
        var ratio = videoSize.Width / (double)videoSize.Height;
        var menuSize = ratio switch
        {
            < standardRatio => (int)(videoSize.Width * 0.0417),
            _ => (int)(videoSize.Height * 0.0741)
        };

        return menuSize;
    }

    public static int GetFontSize(Size videoSize, double scale = 0.95)
    {
        const double standardRatio = 16.0 / 9.0;
        var ratio = videoSize.Width / (double)videoSize.Height;
        var size = ratio switch
        {
            < standardRatio => (int)(videoSize.Width * 0.024),
            _ => (int)(videoSize.Height * 0.043)
        };
        var result = (int)(size * scale);
        return result;
    }

    public int GetFontSize(double fontScale = 0.95)
    {
        var size = GetFontSize(videoResolution, fontScale);
        var scale = noScale ? 1 : 5;
        var result = size * scale;
        return result;
    }

    private static Mat CropZero(Mat mat)
    {
        using var temp = new Mat();
        CvInvoke.CvtColor(mat, temp, ColorConversion.Bgr2Gray);
        CvInvoke.Threshold(temp, temp, 1, 255, ThresholdType.Binary);
        var rect = CvInvoke.BoundingRectangle(temp);
        return new Mat(mat, rect);
    }

    private static SKFont CreateFont(string fontFilePath, float fontSize)
    {
        var typeface = SKTypeface.FromFile(fontFilePath)
                       ?? throw new FileNotFoundException($"Font not found: {fontFilePath}");
        return new SKFont(typeface, fontSize);
    }

    private SKFont GetDbFont()
    {
        lock (_matchLock)
        {
            _dbTypeface ??= SKTypeface.FromFile(
                resourceProvider.GetVideoProcessResourcePath(DbFontBase));
            if (_dbTypeface == null) throw new FileNotFoundException($"Font not found: {DbFontBase}");
            return new SKFont(_dbTypeface, GetFontSize(0.95f));
        }
    }

    private SKFont GetEbFont()
    {
        lock (_matchLock)
        {
            _ebTypeface ??= SKTypeface.FromFile(
                resourceProvider.GetVideoProcessResourcePath(EbFontBase));
            if (_ebTypeface == null) throw new FileNotFoundException($"Font not found: {EbFontBase}");
            return new SKFont(_ebTypeface, GetFontSize(0.95f));
        }
    }

    private static Mat SkBitmapToMat(SKBitmap bitmap)
    {
        // Copy directly from Skia's native pixels. The clone owns its storage and
        // survives the bitmap without allocating another full-size managed array.
        using var view = new Mat(bitmap.Height, bitmap.Width, DepthType.Cv8U, 4,
            bitmap.GetPixels(), bitmap.RowBytes);
        return view.Clone();
    }

    /// <summary>Creates an uncached image. The caller owns and disposes the returned Mat.</summary>
    public Mat CreateTemplate(TemplateUsage usage, string text)
    {
        using var font = usage switch
        {
            TemplateUsage.DialogNameTag => GetEbFont(),
            TemplateUsage.DialogContent or TemplateUsage.BannerContent or TemplateUsage.MarkerContent => GetDbFont(),
            _ => throw new ArgumentOutOfRangeException(nameof(usage), usage, null)
        };
        var letterSpacingScale = usage switch
        {
            TemplateUsage.DialogNameTag => 0.02f,
            TemplateUsage.DialogContent => 0.04f,
            TemplateUsage.BannerContent => 0.04f,
            TemplateUsage.MarkerContent => 0.04f,
            _ => throw new ArgumentOutOfRangeException(nameof(usage), usage, null)
        };

        font.Edging = SKFontEdging.SubpixelAntialias;

        var fontSize = font.Size;
        var width = (int)(text.Length * fontSize * 2);
        var height = (int)(fontSize * 2);

        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);

        var metrics = font.Metrics;
        var textX = 10f;
        var textY = 10f - metrics.Ascent;

        const int fillGray = 255;
        var fillColor = new SKColor(fillGray, fillGray, fillGray);
        using var fillPaint = new SKPaint();
        fillPaint.Color = fillColor;
        fillPaint.IsAntialias = true;
        fillPaint.Style = SKPaintStyle.Fill;

        const int strokeGray = 80;

        using var strokePaint = new SKPaint();
        strokePaint.Color = new SKColor(strokeGray, strokeGray, strokeGray);
        strokePaint.IsAntialias = true;
        strokePaint.Style = SKPaintStyle.Stroke;
        strokePaint.StrokeWidth = fontSize / 5f;
        strokePaint.StrokeJoin = SKStrokeJoin.Round;

        var glyphs = font.GetGlyphs(text);
        var positions = font.GetGlyphPositions(glyphs, SKPoint.Empty);

        var letterSpacing = fontSize * letterSpacingScale;
        for (var i = 0; i < positions.Length; i++)
            positions[i].X += letterSpacing * i;

        using var textBlob = SKTextBlob.CreatePositioned(text.AsSpan(), font, positions);

        switch (usage)
        {
            case TemplateUsage.BannerContent:
                break;
            case TemplateUsage.DialogNameTag:
            case TemplateUsage.DialogContent:
            case TemplateUsage.MarkerContent:
                canvas.DrawText(textBlob, textX, textY, strokePaint);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(usage), usage, null);
        }

        canvas.DrawText(textBlob, textX, textY, fillPaint);

        canvas.Flush();

        using var mat = SkBitmapToMat(bitmap);
        using var cropped = CropZero(mat);

        // A ROI otherwise keeps the entire oversized text canvas alive.
        if (usage != TemplateUsage.BannerContent) return cropped.Clone();

        var extendPixel = (int)(fontSize / 16f);
        var extendSize = new Size(cropped.Width + extendPixel * 2, cropped.Height + extendPixel * 2);
        var expandedMat = new Mat(extendSize, cropped.Depth, cropped.NumberOfChannels);
        expandedMat.SetTo(new MCvScalar(0));
        const int bannerGrayScale = 80;
        using (var contentRegion = new Mat(expandedMat,
                   new Rectangle(extendPixel, extendPixel, cropped.Width, cropped.Height)))
        {
            cropped.CopyTo(contentRegion);
        }

        using var bgMat = new Mat(expandedMat.Size, expandedMat.Depth, expandedMat.NumberOfChannels);
        bgMat.SetTo(new MCvScalar(bannerGrayScale, bannerGrayScale, bannerGrayScale, 255));
        CvInvoke.BitwiseOr(bgMat, expandedMat, expandedMat);
        return expandedMat;
    }

    public Mat GetTemplate(TemplateUsage usage, string text)
    {
        var usageDict = _template.GetValueOrDefault(usage);
        if (usageDict == null) _template[usage] = usageDict = new Dictionary<string, Mat>();

        if (usageDict.TryGetValue(text, out var template)) return template;

        var mat = CreateTemplate(usage, text);
        usageDict[text] = mat;
        return mat;
    }

    public GaMat GetMatchTemplate(TemplateUsage usage, string text)
    {
        lock (_matchLock)
        {
            if (_matchTemplate.GetValueOrDefault(usage)?.TryGetValue(text, out var cached) == true) return cached;
        }

        using var source = CreateTemplate(usage, text);
        return Publish(usage, text, new GaMat(source), false);
    }

    internal GaMat CreateMarkerMatchTemplate(string text)
    {
        using var source = CreateTemplate(TemplateUsage.MarkerContent, text);
        using var resized = new Mat();
        CvInvoke.Resize(source, resized, new Size((int)(source.Width * 0.90), (int)(source.Height * 0.90)));
        return new GaMat(resized);
    }

    internal GaMat GetMarkerMatchTemplate(string text)
    {
        lock (_matchLock)
        {
            if (_markerTemplates.TryGetValue(text, out var cached)) return cached;
        }

        return Publish(TemplateUsage.MarkerContent, text, CreateMarkerMatchTemplate(text), true);
    }

    internal bool HasMatchTemplate(TemplateUsage usage, string text, bool marker)
    {
        lock (_matchLock)
        {
            return marker
                ? _markerTemplates.ContainsKey(text)
                : _matchTemplate.GetValueOrDefault(usage)?.ContainsKey(text) == true;
        }
    }

    internal GaMat Publish(TemplateUsage usage, string text, GaMat candidate, bool marker)
    {
        lock (_matchLock)
        {
            var cache = marker ? _markerTemplates : _matchTemplate.GetValueOrDefault(usage);
            if (cache == null) _matchTemplate[usage] = cache = new Dictionary<string, GaMat>(StringComparer.Ordinal);
            if (cache.TryGetValue(text, out var existing))
            {
                candidate.Dispose();
                return existing;
            }

            cache.Add(text, candidate);
            return candidate;
        }
    }
}