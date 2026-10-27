using System;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace IndependentOffice.Writer;
public static partial class DocxStore
{
    private static W.Run WritePicture(MainDocumentPart main, InlinePicture picture, uint id)
    {
        var bytes = PictureCodec.Validate(picture);
        var part = main.AddImagePart(picture.ContentType == "image/png" ? ImagePartType.Png : ImagePartType.Jpeg);
        using (var stream = new MemoryStream(bytes)) part.FeedData(stream);
        var cx = (long)Math.Round(picture.WidthPoints * 12700); var cy = (long)Math.Round(picture.HeightPoints * 12700);
        var pic = new PIC.Picture(
            new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = id, Name = "Picture " + id, Description = picture.AltText }, new PIC.NonVisualPictureDrawingProperties()),
            new PIC.BlipFill(new A.Blip { Embed = main.GetIdOfPart(part) }, new A.Stretch(new A.FillRectangle())),
            new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }),
                new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle }));
        return new W.Run(new W.Drawing(new DW.Inline(
            new DW.Extent { Cx = cx, Cy = cy }, new DW.EffectExtent { LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0 },
            new DW.DocProperties { Id = id, Name = "Picture " + id, Description = picture.AltText },
            new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
            new A.Graphic(new A.GraphicData(pic) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" })) {
                DistanceFromTop = 0U, DistanceFromBottom = 0U, DistanceFromLeft = 0U, DistanceFromRight = 0U }));
    }
    private static InlinePicture ReadPicture(MainDocumentPart main, W.Drawing drawing)
    {
        if (drawing.ChildElements.Count != 1 || drawing.GetFirstChild<DW.Inline>() is not DW.Inline inline)
            throw new NotSupportedException("当前仅支持行内图片，不支持浮动图片。");
        var pic = inline.Graphic?.GraphicData?.GetFirstChild<PIC.Picture>();
        var blips = inline.Descendants<A.Blip>().ToList();
        if (pic == null || blips.Count != 1 || blips[0].Link != null || string.IsNullOrWhiteSpace(blips[0].Embed?.Value))
            throw new NotSupportedException("当前仅支持嵌入的 PNG/JPEG 图片，不读取外部链接。");
        if (pic.BlipFill?.SourceRectangle != null || pic.ShapeProperties?.Transform2D?.Rotation?.Value is int rotation && rotation != 0 ||
            pic.ShapeProperties?.Transform2D?.HorizontalFlip?.Value == true || pic.ShapeProperties?.Transform2D?.VerticalFlip?.Value == true ||
            pic.ShapeProperties?.GetFirstChild<A.EffectList>() != null || blips[0].ChildElements.Count != 0)
            throw new NotSupportedException("暂不支持裁剪、旋转、翻转或图片效果。");
        var id = blips[0].Embed!.Value!;
        if (!main.TryGetPartById(id, out var referenced) || referenced is not ImagePart image || (image.ContentType != "image/png" && image.ContentType != "image/jpeg"))
            throw new InvalidDataException("图片引用丢失或格式不支持。");
        using var stream = image.GetStream(FileMode.Open, FileAccess.Read);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192]; int count;
        while ((count = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + count > PictureCodec.MaxBytes) throw new InvalidDataException("图片超过 16 MB。");
            buffer.Write(chunk, 0, count);
        }
        var picture = PictureCodec.FromBytes(buffer.ToArray());
        var extent = inline.Extent;
        if (extent?.Cx?.Value is not long cx || extent.Cy?.Value is not long cy) throw new InvalidDataException("图片缺少尺寸。");
        picture = picture with { ContentType = image.ContentType, WidthPoints = Math.Round(cx / 12700.0, 4), HeightPoints = Math.Round(cy / 12700.0, 4), AltText = inline.DocProperties?.Description?.Value ?? "" };
        PictureCodec.Validate(picture); return picture;
    }
}
