using System;
using System.IO;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Security.Cryptography;
using System.Text.Json;

namespace IndependentOffice.Writer;
public static class PictureCodec
{
    public const int MaxBytes = 16 * 1024 * 1024;
    public static InlinePicture Load(string path)
    {
        if (new FileInfo(path).Length > MaxBytes) throw new InvalidDataException("图片超过 16 MB。");
        return FromBytes(File.ReadAllBytes(path));
    }
    public static InlinePicture FromBytes(byte[] bytes)
    {
        var (type, width, height) = Inspect(bytes);
        var factor = Math.Min(1, Math.Min(432 / (width * .75), 576 / (height * .75)));
        return new(Convert.ToBase64String(bytes), type, Math.Round(width * .75 * factor, 4), Math.Round(height * .75 * factor, 4));
    }
    private static (string Type, int Width, int Height) Inspect(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > MaxBytes) throw new InvalidDataException("图片为空或超过 16 MB。");
        using var stream = new MemoryStream(bytes);
        try
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnDemand);
            var type = decoder is PngBitmapDecoder ? "image/png" : decoder is JpegBitmapDecoder ? "image/jpeg" : throw new NotSupportedException("只支持 PNG/JPEG 图片。");
            var frame = decoder.Frames[0];
            if (decoder.Frames.Count != 1 || frame.PixelWidth < 1 || frame.PixelHeight < 1 || (long)frame.PixelWidth * frame.PixelHeight > 16000000)
                throw new InvalidDataException("图片须为单帧，且不超过 1600 万像素。");
            return (type, frame.PixelWidth, frame.PixelHeight);
        }
        catch (NotSupportedException) { throw; }
        catch (Exception ex) when (ex is FileFormatException or ArgumentException or IOException)
        { throw new InvalidDataException("图片数据损坏或格式不支持。", ex); }
    }
    public static byte[] Validate(InlinePicture picture)
    {
        if (!double.IsFinite(picture.WidthPoints) || !double.IsFinite(picture.HeightPoints) || picture.WidthPoints < 1 || picture.HeightPoints < 1 ||
            picture.WidthPoints > 720 || picture.HeightPoints > 720) throw new InvalidDataException("图片宽高须为 1–720 磅。");
        if (picture.Base64.Length > (long)MaxBytes * 4 / 3 + 4) throw new InvalidDataException("图片超过 16 MB。");
        byte[] bytes;
        try { bytes = Convert.FromBase64String(picture.Base64); } catch (FormatException ex) { throw new InvalidDataException("图片编码无效。", ex); }
        var info = Inspect(bytes);
        if (info.Type != picture.ContentType) throw new InvalidDataException("图片类型与实际内容不符。");
        return bytes;
    }
    private static BitmapSource SourceFor(InlinePicture picture)
    {
        var bytes = Validate(picture);
        // WPF's native undo serializes embedded UIElements to XAML. A stream-only
        // BitmapImage cannot be restored; retain a content-addressed app cache URI.
        var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IndependentOffice", "ImageCache");
        Directory.CreateDirectory(cache);
        var cacheFile = Path.Combine(cache, Convert.ToHexString(SHA256.HashData(bytes)) + (picture.ContentType == "image/png" ? ".png" : ".jpg"));
        if (!File.Exists(cacheFile) || !SHA256.HashData(File.ReadAllBytes(cacheFile)).AsSpan().SequenceEqual(SHA256.HashData(bytes))) File.WriteAllBytes(cacheFile, bytes);
        var bitmap = BitmapFrame.Create(new Uri(cacheFile), BitmapCreateOptions.None, BitmapCacheOption.OnLoad); bitmap.Freeze();
        return bitmap;
    }
    internal static InlineUIContainer ToInline(InlinePicture picture, TextPointer? position = null)
    {
        var image = new Image { Source = SourceFor(picture), Width = picture.WidthPoints * 4 / 3, Height = picture.HeightPoints * 4 / 3,
            Stretch = Stretch.Fill, Tag = JsonSerializer.Serialize(picture), ToolTip = "拖动边框等比调整；单击选中后也可使用图片尺寸" };
        System.Windows.Automation.AutomationProperties.SetName(image, "文档图片");
        var container = position == null ? new InlineUIContainer(image) : new InlineUIContainer(image, position);
        container.BaselineAlignment = System.Windows.BaselineAlignment.Bottom;
        return container;
    }
    internal static InlinePicture FromInline(InlineUIContainer container)
    {
        if (container.Child is not Image image || image.Tag is not string metadata) throw new NotSupportedException("当前仅支持通过插入图片功能加入的行内 PNG/JPEG。");
        InlinePicture picture;
        try { picture = JsonSerializer.Deserialize<InlinePicture>(metadata) ?? throw new JsonException(); }
        catch (JsonException ex) { throw new InvalidDataException("图片元数据无效。", ex); }
        // .NET 10 restrictive native undo may retain Image/Tag but omit Source.
        // Rebuild presentation from embedded bytes; never relax the XAML reader.
        if (image.Source == null) image.Source = SourceFor(picture);
        return picture with { WidthPoints = Math.Round(image.Width * .75, 4), HeightPoints = Math.Round(image.Height * .75, 4) };
    }
}
