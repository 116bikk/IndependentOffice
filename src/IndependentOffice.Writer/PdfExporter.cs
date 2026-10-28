using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IndependentOffice.Writer;

// A self-contained appearance export. PDF pages contain losslessly compressed 192-DPI
// raster images of WPF pagination; they do not provide searchable text or PDF/UA tags.
internal static class PdfExporter
{
    internal static int Save(string destination, TextDocument document)
    {
        PageLayout.Validate(document.Page);
        var flow=DocumentBridge.ToFlow(document);
        flow.PageWidth=document.Page.WidthDip; flow.PageHeight=document.Page.HeightDip;
        flow.PagePadding=document.Page.Padding; flow.ColumnWidth=flow.PageWidth; flow.ColumnGap=0;
        var paginator=((IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.PageSize=new Size(flow.PageWidth,flow.PageHeight); paginator.ComputePageCount();
        int count=paginator.PageCount;
        if(count<1 || count>200) throw new InvalidDataException("PDF 首版支持最多 200 页，请分段导出。");
        var full=Path.GetFullPath(destination); var temp=full+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))
            {
                var offsets=new List<long>{0};
                void Write(string text) { var bytes=Encoding.ASCII.GetBytes(text); output.Write(bytes); }
                void Object(int id,string body) { offsets.Add(output.Position); Write($"{id} 0 obj\n{body}\nendobj\n"); }
                void StreamObject(int id,string properties,byte[] bytes)
                { offsets.Add(output.Position); Write($"{id} 0 obj\n<< {properties} /Length {bytes.Length} >>\nstream\n"); output.Write(bytes); Write("\nendstream\nendobj\n"); }
                string Number(double n)=>n.ToString("0.#####",CultureInfo.InvariantCulture);
                int fontId=3+count*3; var characters=new Dictionary<string,int>();
                var w=Number(flow.PageWidth*0.75); var h=Number(flow.PageHeight*0.75);
                Write("%PDF-1.4\n% IndependentOffice\n");
                Object(1,"<< /Type /Catalog /Pages 2 0 R >>");
                var kids=new StringBuilder(); for(int i=0;i<count;i++) kids.Append($"{3+i*3} 0 R ");
                Object(2,$"<< /Type /Pages /Count {count} /Kids [ {kids} ] >>");
                for(int i=0;i<count;i++)
                {
                    using var page=paginator.GetPage(i);
                    if(page==System.Windows.Documents.DocumentPage.Missing) throw new InvalidDataException("页面排版未完成，PDF 未生成。");
                    int width=(int)Math.Ceiling(flow.PageWidth*2),height=(int)Math.Ceiling(flow.PageHeight*2);
                    var bitmap=new RenderTargetBitmap(width,height,192,192,PixelFormats.Pbgra32); bitmap.Render(page.Visual);
                    var bgra=new byte[width*height*4]; bitmap.CopyPixels(bgra,width*4,0);
                    var rgb=new byte[width*height*3];
                    for(int p=0,q=0;p<bgra.Length;p+=4,q+=3)
                    { int white=255-bgra[p+3]; rgb[q]=(byte)Math.Min(255,bgra[p+2]+white); rgb[q+1]=(byte)Math.Min(255,bgra[p+1]+white); rgb[q+2]=(byte)Math.Min(255,bgra[p]+white); }
                    using var compressed=new MemoryStream();
                    using(var zip=new ZLibStream(compressed,CompressionLevel.Fastest,true)) zip.Write(rgb);
                    int id=3+i*3;
                    Object(id,$"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w} {h}] /Resources << /Font << /TextFont {fontId} 0 R >> /XObject << /PageImage {id+1} 0 R >> >> /Contents {id+2} 0 R >>");
                    StreamObject(id+1,$"/Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode",compressed.ToArray());
                    var content=new StringBuilder($"q\n{w} 0 0 {h} 0 0 cm\n/PageImage Do\nQ\n");
                    foreach(var fragment in PdfTextCollector.Collect(page.Visual))
                    {
                        var codes=new StringBuilder(); int length=0;
                        foreach(var rune in fragment.Text.EnumerateRunes())
                        {
                            var value=rune.ToString();
                            if(!characters.TryGetValue(value,out int code)) {code=characters.Count+1; if(code>65535) throw new InvalidDataException("PDF 字符种类过多。"); characters.Add(value,code);}
                            codes.Append(code.ToString("X4")); length++;
                        }
                        var bounds=fragment.Bounds;
                        double size=Math.Max(1,bounds.Height*0.75);
                        double stretch=Math.Max(1,bounds.Width*0.75/Math.Max(1,length)/size*100);
                        content.Append($"BT /TextFont {Number(size)} Tf 3 Tr {Number(stretch)} Tz 1 0 0 1 {Number(bounds.Left*0.75)} {Number((flow.PageHeight-bounds.Bottom)*0.75)} Tm <{codes}> Tj ET\n");
                    }
                    StreamObject(id+2,"",Encoding.ASCII.GetBytes(content.ToString()));
                }
                Object(fontId,$"<< /Type /Font /Subtype /Type0 /BaseFont /RecoveryText /Encoding /Identity-H /DescendantFonts [{fontId+1} 0 R] /ToUnicode {fontId+3} 0 R >>");
                Object(fontId+1,$"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /RecoveryText /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {fontId+2} 0 R /DW 1000 /CIDToGIDMap /Identity >>");
                Object(fontId+2,"<< /Type /FontDescriptor /FontName /RecoveryText /Flags 4 /FontBBox [0 -200 1000 1000] /ItalicAngle 0 /Ascent 800 /Descent -200 /CapHeight 700 /StemV 80 >>");
                var cmap=new StringBuilder("/CIDInit /ProcSet findresource begin 12 dict begin begincmap /CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def /CMapName /TextUnicode def /CMapType 2 def 1 begincodespacerange <0000> <FFFF> endcodespacerange\n");
                foreach(var batch in characters.Chunk(100))
                {
                    cmap.Append($"{batch.Length} beginbfchar\n");
                    foreach(var entry in batch) cmap.Append($"<{entry.Value:X4}> <{Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(entry.Key))}>\n");
                    cmap.Append("endbfchar\n");
                }
                cmap.Append("endcmap CMapName currentdict /CMap defineresource pop end end");
                StreamObject(fontId+3,"",Encoding.ASCII.GetBytes(cmap.ToString()));
                long xref=output.Position; Write($"xref\n0 {offsets.Count}\n0000000000 65535 f \n");
                for(int i=1;i<offsets.Count;i++) Write(offsets[i].ToString("D10",CultureInfo.InvariantCulture)+" 00000 n \n");
                Write($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
            }
            File.Move(temp,full,true); return count;
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }
}
