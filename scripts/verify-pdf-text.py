"""Independent Unicode extraction checks for generated PDF fixtures."""
from pathlib import Path
from pypdf import PdfReader
import pypdfium2 as pdfium

root = Path(__file__).resolve().parent.parent / "evidence/writer/assistant"
for name in ("rich-a4", "rich-a3-landscape", "multipage", "objects"):
    path = root / f"{name}.pdf"
    reader = PdfReader(path, strict=True)
    pdf = pdfium.PdfDocument(str(path))
    expected = "多页中文" if name == "multipage" else "纸张测试" if name == "objects" else "让想法"
    text = "".join(page.extract_text() or "" for page in reader.pages)
    assert expected in text, (name, "pypdf Unicode extraction")
    extracted = []
    for index in range(len(pdf)):
        page = pdf[index]
        textpage = page.get_textpage()
        extracted.append(textpage.get_text_range())
        textpage.close()
        page.close()
    assert expected in "".join(extracted), (name, "PDFium Unicode extraction")
    pdf.close()
    print(f"PASS: {name}: two independent readers extract Chinese from {len(reader.pages)} pages")
