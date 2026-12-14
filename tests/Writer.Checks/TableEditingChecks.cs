using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using IndependentOffice.Writer;

internal static class TableEditingChecks
{
    private static void Require(bool value,string message) { if(!value) throw new Exception(message); }
    private static string Json<T>(T value) => JsonSerializer.Serialize(value);
    private static void Equal(TextDocument a,TextDocument b) => Require(Json(a)==Json(b),"Table editing document differs: "+Json(b));
    private static DocumentTable Model(TextDocument doc) => doc.Blocks.OfType<DocumentTable>().Single();
    private static Table Flow(MainWindow w) => w.Editor.Document.Blocks.OfType<Table>().Single();
    private static void Locate(MainWindow w,int r=0,int c=0) => w.Editor.CaretPosition=Flow(w).RowGroups[0].Rows[r].Cells[c].Blocks.FirstBlock.ContentStart;
    private static TextDocument Capture(MainWindow w) => DocumentBridge.FromFlow(w.Editor.Document);
    private static string Outer(TextDocument d) => Json(d.Blocks.Where(b=>b is not DocumentTable).ToList());
    internal static List<string> Desktop(string root)
    {
        var original=DocxStore.Load(Path.GetFullPath(Path.Combine(root,"../tables/desktop-table.docx")));var old=Model(original);
        DocumentCell Cell(string text) => new(new(){new(ParagraphAlignment.Left,text.Length==0?new():new(){new(text,false)})});
        var rows=new List<DocumentRow>{new(new(){Cell("新增行"),Cell("新增列"),Cell("")})};
        rows.AddRange(old.Rows.Select(r=>new DocumentRow(new(){r.Cells[0],Cell(""),r.Cells[1]})));
        var expectedTable=new DocumentTable(new(){144,144,144},rows);
        var expected=TextDocument.FromBlocks(original.Blocks.Select(b=>b is DocumentTable?expectedTable:b));
        var path=Path.Combine(root,"desktop-table-edited.docx");Equal(expected,DocxStore.Load(path));Equal(expected,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));Schema(path);
        using var package=WordprocessingDocument.Open(path,false);XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var xml=XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
        Require(xml.Descendants(w+"tr").Count()==3 && xml.Descendants(w+"tc").Count()==9 && xml.Descendants(w+"gridCol").Select(c=>(string?)c.Attribute(w+"w")).SequenceEqual(new[]{"2880","2880","2880"}) &&
            xml.Descendants(w+"tcW").All(c=>(string?)c.Attribute(w+"w")=="2880"),"Desktop edited table independent dimensions differ");
        File.WriteAllText(Path.Combine(root,"desktop-table-edited.xml"),package.MainDocumentPart.Document.OuterXml);
        return new(){"PASS: actual desktop row/column insertion DOCX preserves old cell formatting and exact new Chinese/blank-cell positions",
            "PASS: desktop edited DOCX schema and independent XML assert 3x3 cells and unchanged 432-point total width"};
    }
    private static void Schema(string file)
    {
        using var package=WordprocessingDocument.Open(file,false);
        var errors=new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).ToList();
        Require(errors.Count==0,string.Join(";",errors.Select(e=>e.Description)));
    }
    internal static List<string> Run(string root,bool verify)
    {
        var results=new List<string>();var initial=DocxStore.Load(Path.GetFullPath(Path.Combine(root,"../tables/table-roundtrip.docx")));
        var basePath=Path.Combine(root,"table-edit-base.docx");
        if(verify)
        {
            var file=Path.Combine(root,"table-edit-roundtrip.docx");var expectedFromDisk=DocxStore.Load(Path.Combine(root,"expected-content.docx"));
            // Expected file is independently saved before the live editor mutation.
            Equal(expectedFromDisk,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(file))));Schema(file);
            results.Add("PASS: fresh process restores edited row/column order, Chinese formatting, image bytes and surrounding list blocks");
            var next=Path.Combine(root,"table-edit-second-generation.docx");DocxStore.Save(next,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(file))));Equal(expectedFromDisk,DocxStore.Load(next));Schema(next);
            results.Add("PASS: second-generation table structure edit DOCX preserves exact widths/cell content and remains schema valid");return results;
        }
        DocxStore.Save(basePath,initial);var w=new MainWindow();w.Editor.ApplyTemplate();
        foreach(var edit in new[]{TableEdit.RowBefore,TableEdit.RowAfter,TableEdit.ColumnBefore,TableEdit.ColumnAfter})
        {
            w.LoadDocument(basePath);Locate(w);w.EditTable(edit);var actual=Capture(w);var source=Model(initial);var table=Model(actual);
            var rowEdit=edit is TableEdit.RowBefore or TableEdit.RowAfter;
            Require(table.Rows.Count==(rowEdit?3:2) && table.ColumnWidths.Count==(rowEdit?2:3) && Outer(initial)==Outer(actual),"Insert changed outer blocks or dimensions: "+edit);
            for(var r=0;r<2;r++)for(var c=0;c<2;c++)
            {
                var nr=r+(edit==TableEdit.RowBefore || edit==TableEdit.RowAfter && r>=1?1:0);
                var nc=c+(edit==TableEdit.ColumnBefore || edit==TableEdit.ColumnAfter && c>=1?1:0);
                Require(Json(source.Rows[r].Cells[c])==Json(table.Rows[nr].Cells[nc]),"Existing cell content/format/image moved incorrectly: "+edit);
            }
            Require(Math.Abs(table.ColumnWidths.Sum()-432)<.0001,"Insert changed total width");
            Require(rowEdit || table.ColumnWidths.SequenceEqual(new double[]{144,144,144}),"Inserted columns not equalized");
            var target=MainWindow.CellAt(w.Editor.CaretPosition)!;
            Require(DocumentBridge.Text(target.ContentStart,target.ContentEnd).Trim().Length==0,"Caret did not enter inserted blank cell");
            var file=Path.Combine(root,edit+".docx");w.SaveDocument(file);Equal(actual,DocxStore.Load(file));Schema(file);
            Require(w.Editor.Undo(),"Insert undo unavailable");Equal(initial,Capture(w));Require(w.Title.EndsWith(" *"),"Undo after save should be dirty");
            Require(w.Editor.Redo(),"Insert redo unavailable");Equal(actual,Capture(w));Require(!w.Title.EndsWith(" *"),"Redo to save checkpoint not clean");
            results.Add("PASS: "+edit+" retains every prior cell/image/list, selects new blank cell and survives save/reopen with native undo/redo");
        }
        foreach(var edit in new[]{TableEdit.DeleteRow,TableEdit.DeleteColumn})
        {
            w.LoadDocument(basePath);Locate(w,0,0);w.EditTable(edit);var actual=Capture(w);var table=Model(actual);var source=Model(initial);
            Require(Outer(actual)==Outer(initial),"Delete changed outside text/list");
            if(edit==TableEdit.DeleteRow)Require(Json(table.Rows.Single())==Json(source.Rows[1]) && table.ColumnWidths.SequenceEqual(source.ColumnWidths),"Delete row lost retained row/image/widths");
            else Require(table.Rows.Select(r=>Json(r.Cells.Single())).SequenceEqual(source.Rows.Select(r=>Json(r.Cells[1]))) && table.ColumnWidths.SequenceEqual(new double[]{432}),"Delete column lost retained cells or total width");
            var file=Path.Combine(root,edit+".docx");w.SaveDocument(file);Equal(actual,DocxStore.Load(file));Schema(file);
            Require(w.Editor.Undo(),"Delete undo unavailable");Equal(initial,Capture(w));Require(w.Editor.Redo(),"Delete redo unavailable");Equal(actual,Capture(w));
            results.Add("PASS: "+edit+" removes only current axis, preserves retained cells/outer blocks, and undo restores deleted image/text/column widths");
        }
        w.LoadDocument(basePath);Locate(w);w.EditTable(TableEdit.DeleteTable);
        Require(!w.Editor.Document.Blocks.OfType<Table>().Any() && Outer(initial)==Outer(Capture(w)) && MainWindow.CellAt(w.Editor.CaretPosition)==null,"Delete table harmed outer content");
        Require(w.Editor.Undo(),"Whole-table undo missing");Equal(initial,Capture(w));Require(!w.Title.EndsWith(" *"),"Undo to imported checkpoint should be clean");
        results.Add("PASS: delete entire table preserves surrounding paragraphs/lists and one undo restores all cells/images and clean checkpoint");
        foreach(var edit in new[]{TableEdit.DeleteRow,TableEdit.DeleteColumn})
        {
            var table=TableBridge.Create(1,1);table.Rows[0].Cells[0].Paragraphs[0].Segments.Add(new("最后一格",true));
            var only=TextDocument.FromBlocks(new DocumentBlock[]{table});var file=Path.Combine(root,"only-"+edit+".docx");DocxStore.Save(file,only);w.LoadDocument(file);Locate(w);w.EditTable(edit);
            Require(!w.Editor.Document.Blocks.OfType<Table>().Any() && w.Editor.Document.Blocks.FirstBlock is Paragraph,"Last axis left invalid empty table or no typing paragraph");
            w.Editor.Undo();Equal(only,Capture(w));w.Editor.Redo();Require(Capture(w).Blocks.Count==1 && Capture(w).Blocks[0] is TextParagraph,"Last-axis redo failed");
        }
        results.Add("PASS: deleting final row/column removes a table-only document safely, creates typing paragraph and undo/redo restores exact last cell");
        w.LoadDocument(basePath);Locate(w);var cell=MainWindow.CellAt(w.Editor.CaretPosition)!;w.Editor.Selection.Select(cell.ContentStart,cell.ContentEnd);var before=Capture(w);
        bool selected=false;try{w.EditTable(TableEdit.RowAfter);}catch(InvalidOperationException){selected=true;}
        Require(selected,"Nonempty selection was accepted");Equal(before,Capture(w));w.Editor.CaretPosition=w.Editor.Document.Blocks.FirstBlock.ContentStart;
        bool outside=false;try{w.EditTable(TableEdit.DeleteTable);}catch(InvalidOperationException){outside=true;}
        Require(outside,"Outside-table command accepted");Equal(initial,Capture(w));
        var commands=w.TableActionsButton.ContextMenu!.Items.OfType<MenuItem>().Where(i=>i.Tag is TableEdit).ToList();
        Require(commands.Count==9 && commands.All(i=>!i.IsEnabled),"Outside-table menu not disabled");
        Locate(w);
        Require(commands.Where(i=>(TableEdit)i.Tag!=TableEdit.SplitCell).All(i=>i.IsEnabled) && !commands.Single(i=>(TableEdit)i.Tag==TableEdit.SplitCell).IsEnabled,"Caret table actions enablement mismatch");
        results.Add("PASS: selection/outside-table edits reject without changes and actual XAML menu enables valid table actions only at a cell caret");
        foreach(var config in new[]{(50,2,TableEdit.RowAfter),(2,12,TableEdit.ColumnAfter),(25,12,TableEdit.RowAfter)})
        {
            var limit=TextDocument.FromBlocks(new DocumentBlock[]{TableBridge.Create(config.Item1,config.Item2)});var file=Path.Combine(root,"limit.docx");DocxStore.Save(file,limit);w.LoadDocument(file);Locate(w);var instance=w.Editor.Document;
            bool rejected=false;try{w.EditTable(config.Item3);}catch(InvalidDataException){rejected=true;}
            Require(rejected && ReferenceEquals(instance,w.Editor.Document) && !w.Editor.CanUndo,"Limit rejection replaced document or polluted history");Equal(limit,Capture(w));
        }
        var narrow=new DocumentTable(new(){18},new(){new(new(){new(new(){new(ParagraphAlignment.Left,new(){new("窄列原文",false)})})})});
        var narrowFile=Path.Combine(root,"narrow.docx");var narrowDoc=TextDocument.FromBlocks(new DocumentBlock[]{narrow});DocxStore.Save(narrowFile,narrowDoc);w.LoadDocument(narrowFile);Locate(w);
        bool narrowRejected=false;try{w.EditTable(TableEdit.ColumnAfter);}catch(InvalidDataException){narrowRejected=true;}Require(narrowRejected,"Too narrow insert accepted");Equal(narrowDoc,Capture(w));
        results.Add("PASS: row/column/cell-budget and 18-point minimum width guards preserve document instance, content and undo history");
        w.LoadDocument(basePath);Locate(w,1,1);w.Editor.Selection.Text="追加";w.Editor.CaretPosition=w.Editor.Selection.End;var prior=Capture(w);w.EditTable(TableEdit.RowBefore);w.Editor.Undo();Equal(prior,Capture(w));w.Editor.Undo();Equal(initial,Capture(w));
        results.Add("PASS: structural table edit retains earlier typing history; two undos restore structure then prior cell text");
        var fractional=Model(initial) with { ColumnWidths=new(){143.95,288} };
        var fractionalDoc=TextDocument.FromBlocks(initial.Blocks.Select(b=>b is DocumentTable?fractional:b));
        var fractionalPath=Path.Combine(root,"fractional.docx");DocxStore.Save(fractionalPath,fractionalDoc);w.LoadDocument(fractionalPath);Locate(w);w.EditTable(TableEdit.ColumnAfter);
        var distributed=Capture(w);Require(Model(distributed).ColumnWidths.SequenceEqual(new double[]{144,144,143.95}) && Math.Abs(Model(distributed).ColumnWidths.Sum()-431.95)<.00001,"Twip remainder changed total width");
        var fractionalEdited=Path.Combine(root,"fractional-edited.docx");w.SaveDocument(fractionalEdited);Equal(distributed,DocxStore.Load(fractionalEdited));w.Editor.Undo();Equal(fractionalDoc,Capture(w));w.Editor.Redo();Equal(distributed,Capture(w));
        results.Add("PASS: unequal fractional widths distribute remaining twips exactly across new columns and native undo restores original widths");
        var spanned=TableBridge.Create(2,2);
        spanned.Rows[0].Cells.Clear();
        spanned.Rows[0].Cells.Add(new(new(){new(ParagraphAlignment.Left,new(){new("合并行",true)})},2));
        spanned.Rows[1].Cells[0]=new(new(){new(ParagraphAlignment.Left,new(){new("左格",false)})});
        spanned.Rows[1].Cells[1]=new(new(){new(ParagraphAlignment.Left,new(){new("右格",false)})});
        var spannedDoc=TextDocument.FromBlocks(new DocumentBlock[]{spanned});
        var spannedPath=Path.Combine(root,"spanned-row.docx"); DocxStore.Save(spannedPath,spannedDoc); w.LoadDocument(spannedPath); Locate(w,1,1);
        w.EditTable(TableEdit.DeleteRow);
        var deleted=Model(Capture(w));
        Require(deleted.Rows.Count==1 && deleted.Rows[0].Cells.Count==1 && deleted.Rows[0].Cells[0].ColumnSpan==2 &&
            string.Concat(deleted.Rows[0].Cells[0].Paragraphs[0].Segments.Select(s=>s.Text))=="合并行","Deleting the row under a horizontal span lost the merged cell");
        var caretCell=MainWindow.CellAt(w.Editor.CaretPosition);
        Require(caretCell!=null && caretCell.ColumnSpan==2,"Caret was not restored inside the remaining merged cell");
        w.LoadDocument(spannedPath); Locate(w,0,0); w.EditTable(TableEdit.RowAfter);
        var inserted=Model(Capture(w));
        Require(inserted.Rows.Count==3 && inserted.Rows[0].Cells.Count==1 && inserted.Rows[0].Cells[0].ColumnSpan==2 &&
            inserted.Rows[1].Cells.Count==2 && inserted.Rows[2].Cells.Count==2, "Inserting a row did not preserve the horizontal span");
        w.LoadDocument(spannedPath); Locate(w,0,0);
        bool blocked=false; try{w.EditTable(TableEdit.ColumnAfter);}catch(NotSupportedException){blocked=true;}
        Require(blocked,"Column insert on a horizontal span was accepted"); Equal(spannedDoc,Capture(w));
        w.LoadDocument(basePath); Locate(w,0,0);
        w.EditTable(TableEdit.MergeRight);
        var mergedModel=Model(Capture(w));
        Require(mergedModel.Rows[0].Cells.Count==1 && mergedModel.Rows[0].Cells[0].ColumnSpan==2,"MergeRight did not combine the first row cells");
        bool cannotMergeEdge=false; try{w.EditTable(TableEdit.MergeRight);}catch(InvalidOperationException){cannotMergeEdge=true;}
        Require(cannotMergeEdge,"MergeRight at row end was accepted");
        var mergedFile=Path.Combine(root,"merge-right.docx"); w.SaveDocument(mergedFile); Equal(Capture(w),DocxStore.Load(mergedFile)); Schema(mergedFile);
        w.EditTable(TableEdit.SplitCell);
        var splitModel=Model(Capture(w));
        Require(splitModel.Rows[0].Cells.Count==2 && splitModel.Rows[0].Cells.All(c=>c.ColumnSpan==1),"SplitCell did not restore separate cells");
        bool cannotSplitUnmerged=false; try{w.EditTable(TableEdit.SplitCell);}catch(InvalidOperationException){cannotSplitUnmerged=true;}
        Require(cannotSplitUnmerged,"SplitCell on an unmerged cell was accepted");
        Require(w.Editor.Undo(),"SplitCell undo unavailable"); Require(Model(Capture(w)).Rows[0].Cells[0].ColumnSpan==2,"SplitCell undo did not restore merge");
        Require(w.Editor.Undo(),"MergeRight undo unavailable"); Equal(initial,Capture(w));
        results.Add("PASS: MergeRight and SplitCell preserve content, round-trip through schema-valid DOCX, guard boundaries, and undo cleanly");
        results.Add("PASS: horizontal span keeps its merged cell when a neighboring row is deleted or inserted, and the caret stays in that cell");
        w.LoadDocument(basePath); Locate(w,0,0);
        var selectedCell=Flow(w).RowGroups[0].Rows[0].Cells[0];
        w.Editor.Selection.Select(selectedCell.ContentStart, selectedCell.ContentEnd);
        var menu=w.CreateTableContextMenu();
        var headers=menu.Items.OfType<MenuItem>().Select(i=>i.Header as string).ToList();
        Require(headers.Contains("在上方插入行") && headers.Contains("在下方插入行") && headers.Contains("删除当前行"),"Table context menu is missing row commands");
        menu.Items.OfType<MenuItem>().Single(i=>i.Header as string=="在下方插入行").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(Model(Capture(w)).Rows.Count==Model(initial).Rows.Count+1 && MainWindow.CellAt(w.Editor.CaretPosition)!=null,"Context insert-below did not add a row from a cell selection");
        menu.Items.OfType<MenuItem>().Single(i=>i.Header as string=="在上方插入行").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(Model(Capture(w)).Rows.Count==Model(initial).Rows.Count+2,"Context insert-above did not add a row");
        menu.Items.OfType<MenuItem>().Single(i=>i.Header as string=="删除当前行").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Require(Model(Capture(w)).Rows.Count==Model(initial).Rows.Count+1 && MainWindow.CellAt(w.Editor.CaretPosition)!=null,"Context delete-row removed the table or left the caret outside a cell");
        results.Add("PASS: table right-click commands insert a row above, insert a row below, and delete the current row");
        // Build expected contents without calling the production structural edit.
        var original=Model(initial);var expectedRows=new List<DocumentRow>{new(original.Rows[0].Cells.ToList()),new(new(){new(new(){new(ParagraphAlignment.Left,new())}),new(new(){new(ParagraphAlignment.Left,new())})}),new(original.Rows[1].Cells.ToList())};
        var expectedTable=new DocumentTable(original.ColumnWidths.ToList(),expectedRows);
        var expected=TextDocument.FromBlocks(initial.Blocks.Select(b=>b is DocumentTable?expectedTable:b));DocxStore.Save(Path.Combine(root,"expected-content.docx"),expected);
        w.LoadDocument(basePath);Locate(w);w.EditTable(TableEdit.RowAfter);w.SaveDocument(Path.Combine(root,"table-edit-roundtrip.docx"));Equal(expected,DocxStore.Load(Path.Combine(root,"table-edit-roundtrip.docx")));
        results.Add("PASS: independent expected block tree matches editor-saved row insertion for separate-process regression");
        return results;
    }
}
