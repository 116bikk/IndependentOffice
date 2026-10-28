using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Documents;

namespace IndependentOffice.Writer;

// Pagination snapshot retaining live text positions in its own layout document.
// The editor integration must translate positions; these pointers must never be
// assigned to another FlowDocument or used to replace the editable document.
internal sealed class EditablePageLayout
{
    internal sealed record Page(int Number,TextPointer Start,TextPointer End);
    internal FlowDocument Document {get;}
    internal IReadOnlyList<Page> Pages {get;}
    internal EditablePageLayout(TextDocument model)
    {
        Document=DocumentBridge.ToFlow(model);
        Document.PageWidth=model.Page.WidthDip; Document.PageHeight=model.Page.HeightDip;
        Document.PagePadding=model.Page.Padding; Document.ColumnWidth=model.Page.WidthDip; Document.ColumnGap=0;
        var paginator=(DynamicDocumentPaginator)((IDocumentPaginatorSource)Document).DocumentPaginator;
        paginator.ComputePageCount();
        if(paginator.PageCount is <1 or >200)throw new InvalidDataException("分页编辑首版最多支持200页。");
        var starts=new List<TextPointer>();
        for(int i=0;i<paginator.PageCount;i++)
        {
            using var page=paginator.GetPage(i);
            if(paginator.GetPagePosition(page) is not TextPointer position)throw new InvalidDataException("无法取得页面文档位置。");
            if(starts.Count>0 && starts[^1].CompareTo(position)>0)throw new InvalidDataException("页面位置顺序无效。");
            starts.Add(position);
        }
        var pages=new List<Page>();
        for(int i=0;i<starts.Count;i++)pages.Add(new(i+1,starts[i],i+1<starts.Count?starts[i+1]:Document.ContentEnd));
        Pages=pages;
    }
    internal int FindPage(TextPointer position)
    {
        if(!Document.ContentStart.IsInSameDocument(position))throw new ArgumentException("位置不属于当前分页快照。");
        for(int i=Pages.Count-1;i>=0;i--)if(position.CompareTo(Pages[i].Start)>=0)return i+1;
        return 1;
    }
}
