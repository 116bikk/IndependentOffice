using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using IndependentOffice.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;

internal static class PictureChecks
{
    private static void Require(bool value,string message) { if(!value) throw new Exception(message); }
    private static void Equal(TextDocument expected,TextDocument actual) => Require(JsonSerializer.Serialize(expected)==JsonSerializer.Serialize(actual),"Picture document differs: "+JsonSerializer.Serialize(actual));
    private static InlinePicture Fixture(string root,bool jpeg=false)
    {
        var path=Path.Combine(root,jpeg?"sample.jpg":"sample.png");
        if(!File.Exists(path))
        {
            var pixels=new byte[480*240*4];
            for(int y=0;y<240;y++) for(int x=0;x<480;x++) {var offset=(y*480+x)*4;pixels[offset]=(byte)(160+x/8);pixels[offset+1]=(byte)(80+y/2);pixels[offset+2]=(byte)(x<240?35:230);pixels[offset+3]=255;}
            var bitmap=BitmapSource.Create(480,240,96,96,PixelFormats.Bgra32,null,pixels,480*4);
            BitmapEncoder encoder=jpeg?new JpegBitmapEncoder():new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file=File.Create(path);encoder.Save(file);
        }
        return PictureCodec.Load(path);
    }
    private static TextDocument Sample(string root) => new(new(){
        new(ParagraphAlignment.Center,new(){new("图片前",true),new("",false,Picture:Fixture(root)),new("图片后",false,true)},6,12),
        new(ParagraphAlignment.Left,new(){new("JPEG列表",false),new("",false,Picture:Fixture(root,true) with {WidthPoints=120,HeightPoints=60})},ListKind:ListKind.Bullet,ListId:1) });
    internal static List<string> Run(string root,bool verify)
    {
        var results=new List<string>();var sample=Sample(root);var path=Path.Combine(root,"picture-roundtrip.docx");
        if(verify)
        {
            Equal(sample,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));
            results.Add("PASS: separate process reopens exact PNG/JPEG bytes, dimensions, image order, surrounding typography and list paragraph layout");
            var next=Path.Combine(root,"picture-second-generation.docx");DocxStore.Save(next,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));Equal(sample,DocxStore.Load(next));
            using var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(next,false);
            Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(),"Second generation image schema invalid");
            results.Add("PASS: second-generation image DOCX preserves original binary data and schema-valid image relationships");return results;
        }
        Equal(sample,DocumentBridge.FromFlow(DocumentBridge.ToFlow(sample)));
        results.Add("PASS: WPF inline image/model roundtrip preserves PNG/JPEG bytes, point dimensions and mixed text/list order");
        DocxStore.Save(path,sample);Equal(sample,DocxStore.Load(path));
        using(var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(path,false))
        {
            var errors=new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).ToList();
            Require(errors.Count==0,"Picture schema invalid: "+string.Join(";",errors.Select(e=>e.Description)));
            XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main",a="http://schemas.openxmlformats.org/drawingml/2006/main",r="http://schemas.openxmlformats.org/officeDocument/2006/relationships",wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
            var xml=XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
            Require(xml.Descendants(w+"drawing").Count()==2 && xml.Descendants(a+"blip").All(b=>b.Attribute(r+"embed")!=null && b.Attribute(r+"link")==null) &&
                xml.Descendants(wp+"extent").First().Attribute("cx")?.Value=="4572000" && package.MainDocumentPart.ImageParts.Count()==2,"Independent image XML assertions failed");
            File.WriteAllText(Path.Combine(root,"picture-document.xml"),package.MainDocumentPart.Document.OuterXml);
        }
        results.Add("PASS: DOCX image schema, embedded relationships and independent drawing extent XML match PNG/JPEG fixtures");
        var plain=Path.Combine(root,"picture-plain.docx");var baseline=new TextDocument(new(){new(ParagraphAlignment.Left,new(){new("前后",false)})});DocxStore.Save(plain,baseline);
        var window=new MainWindow();window.Editor.ApplyTemplate();window.LoadDocument(plain);
        var run=(Run)((Paragraph)window.Editor.Document.Blocks.FirstBlock).Inlines.FirstInline;
        var position=run.ContentStart.GetPositionAtOffset(1)!;window.Editor.Selection.Select(position,position);
        window.InsertPicture(Path.Combine(root,"sample.png"));var inserted=DocumentBridge.FromFlow(window.Editor.Document);
        Require(inserted.Paragraphs[0].Segments.Count==3 && inserted.Paragraphs[0].Segments[1].Picture==Fixture(root) && inserted.Paragraphs[0].Segments[2].Text=="后","Image insertion moved adjacent text");
        Require(window.SelectedPicture()!=null && window.ResizePictureButton.IsEnabled && window.CharacterCount.Text=="2 字符","Image selection/state/character count incorrect");
        results.Add("PASS: actual editor insertion at a Chinese text position retains adjacent text, selects picture and excludes it from character count");
        var serializedImage=System.Windows.Markup.XamlWriter.Save(window.SelectedPicture()!.Child);
        var restoredImage=(System.Windows.Controls.Image)System.Windows.Markup.XamlReader.Parse(serializedImage,true);
        PictureCodec.FromInline(new InlineUIContainer(restoredImage));
        Require(restoredImage.Source!=null && restoredImage.Tag is string,"WPF restrictive undo image restoration lost bitmap or metadata");
        Require(window.Editor.Undo(),"Insert undo missing");Equal(baseline,DocumentBridge.FromFlow(window.Editor.Document));Require(!window.Title.EndsWith(" *"),"Insert undo not clean");
        Require(window.Editor.Redo(),"Insert redo missing");Equal(inserted,DocumentBridge.FromFlow(window.Editor.Document));
        window.SelectPicture(DocumentBridge.Paragraphs(window.Editor.Document).SelectMany(p=>MainWindow.Pictures(p.Inlines)).Single());
        window.ResizePicture(180);var resized=DocumentBridge.FromFlow(window.Editor.Document);
        Require(resized.Paragraphs[0].Segments[1].Picture?.HeightPoints==90,"Aspect ratio not preserved");
        Require(window.Editor.Undo(),"Resize undo missing");Equal(inserted,DocumentBridge.FromFlow(window.Editor.Document));
        Require(window.Editor.Redo(),"Resize redo missing");Equal(resized,DocumentBridge.FromFlow(window.Editor.Document));
        results.Add("PASS: picture insertion and proportional resize each undo/redo with original bytes and exact dimensions restored");
        window.SelectPicture(DocumentBridge.Paragraphs(window.Editor.Document).SelectMany(p=>MainWindow.Pictures(p.Inlines)).Single());window.DeletePicture();
        Require(!DocumentBridge.FromFlow(window.Editor.Document).Paragraphs[0].Segments.Any(s=>s.Picture!=null),"Delete retained picture");
        Require(window.Editor.Undo(),"Delete undo missing");Equal(resized,DocumentBridge.FromFlow(window.Editor.Document));
        window.SaveDocument(Path.Combine(root,"picture-editor.docx"));Equal(resized,DocxStore.Load(Path.Combine(root,"picture-editor.docx")));
        results.Add("PASS: image delete/undo and editor save restore embedded data without changing surrounding Chinese text");
        var searchFlow=DocumentBridge.ToFlow(sample);
        Require(DocumentSearch.Find(searchFlow,"图片前图片后",true).Count==0,"Search crossed a picture boundary");
        var match=DocumentSearch.Find(searchFlow,"图片后",true).Single();DocumentSearch.Replace(match,"替换后");
        Require(DocumentBridge.FromFlow(searchFlow).Paragraphs[0].Segments.Any(s=>s.Picture==Fixture(root)),"Replacement deleted image");
        results.Add("PASS: pictures block cross-image text matches while replacement on adjacent text retains image data");
        var before=DocumentBridge.FromFlow(window.Editor.Document);window.SelectPicture(DocumentBridge.Paragraphs(window.Editor.Document).SelectMany(p=>MainWindow.Pictures(p.Inlines)).Single());
        foreach(var width in new[]{double.NaN,0,721}) {var rejected=false;try{window.ResizePicture(width);}catch(InvalidDataException){rejected=true;}Require(rejected,"Invalid width accepted");}
        var corrupt=Path.Combine(root,"corrupt.png");File.WriteAllText(corrupt,"not a picture");var failed=false;
        try{window.InsertPicture(corrupt);}catch(Exception e) when(e is InvalidDataException or NotSupportedException){failed=true;}
        Require(failed,"Corrupt picture accepted");Equal(before,DocumentBridge.FromFlow(window.Editor.Document));Require(!window.Title.EndsWith(" *"),"Rejected picture changed clean state");
        results.Add("PASS: invalid dimensions and corrupt image insertion reject before modifying selected content or saved state");
        var original=File.ReadAllBytes(path);failed=false;
        try{DocxStore.Save(path,new(new(){new(ParagraphAlignment.Left,new(){new("",false,Picture:Fixture(root) with {ContentType="image/jpeg"})})}));}catch(InvalidDataException){failed=true;}
        Require(failed && original.SequenceEqual(File.ReadAllBytes(path)) && !Directory.EnumerateFiles(root,"*.tmp").Any(),"Invalid image damaged target or leaked temporary file");
        results.Add("PASS: mismatched picture content type cannot truncate existing DOCX and leaves no temporary package");
        var unsupported=Path.Combine(root,"unsupported-floating.docx");File.Copy(path,unsupported,true);
        using(var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(unsupported,true)) {
            var drawing=package.MainDocumentPart!.Document.Descendants<W.Drawing>().First();drawing.RemoveAllChildren();drawing.Append(new DW.Anchor());package.MainDocumentPart.Document.Save();
        }
        failed=false;try{window.LoadDocument(unsupported);}catch(NotSupportedException){failed=true;}Require(failed,"Floating image silently accepted");Equal(before,DocumentBridge.FromFlow(window.Editor.Document));
        results.Add("PASS: unsupported floating picture rejects import while current document and embedded picture remain intact");
        window.LoadDocument(plain);window.Close();return results;
    }
    internal static List<string> Desktop(string root)
    {
        var expected=Sample(root);
        var first=expected.Paragraphs[0];first.Segments[1]=first.Segments[1] with { Picture=first.Segments[1].Picture! with {WidthPoints=180,HeightPoints=90} };
        var path=Path.Combine(root,"desktop-pictures.docx");Equal(expected,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));
        using var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(path,false);
        Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(),"Desktop picture schema invalid");
        XNamespace wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        var xml=XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
        Require(package.MainDocumentPart.ImageParts.Count()==2 && xml.Descendants(wp+"extent").First().Attribute("cx")?.Value=="2286000" &&
            xml.Descendants(wp+"extent").First().Attribute("cy")?.Value=="1143000","Desktop picture XML dimensions differ");
        File.WriteAllText(Path.Combine(root,"desktop-document.xml"),package.MainDocumentPart.Document.OuterXml);
        return new(){"PASS: actual desktop-saved resized PNG and JPEG retain original embedded bytes, 180x90 points, surrounding text and list formatting",
            "PASS: desktop picture DOCX has schema-valid embedded media and independently asserted EMU dimensions"};
    }
}
