"""Independent read-only PDF checks; run with the bundled Python dependencies."""
import json
from pathlib import Path

from pypdf import PdfReader
import pypdfium2 as pdfium

root = Path(__file__).resolve().parent.parent / "evidence/writer/assistant"
results = []
for name in ("rich-a4", "rich-a3-landscape", "multipage", "objects", "desktop-ai"):
    path = root / (name + ".pdf")
    reader = PdfReader(path, strict=True)
    pdf = pdfium.PdfDocument(str(path))
    assert len(reader.pages) == len(pdf) and len(pdf) > 0
    for index, page in enumerate(reader.pages):
        assert len(page.images) == 1
        image = pdf[index].render(scale=1).to_pil().convert("RGB")
        assert image.getextrema()[0][0] < 100, (name, index, "blank page")
        if index == 0 or index == len(pdf) - 1:
            image.save(root / (name + "-" + str(index + 1) + ".png"))
        if name == "objects":
            # The locally generated 1px fixture has B,G,R = 80,140,200.
            pixels = image.tobytes()
            assert any(abs(r-200)<10 and abs(g-140)<10 and abs(b-80)<10 for r,g,b in zip(pixels[0::3], pixels[1::3], pixels[2::3])), "inline picture disappeared"
    width, height = map(float, reader.pages[0].mediabox[2:])
    if name == "rich-a3-landscape":
        assert width > height and abs(width - 1190.55) < 1
    else:
        assert width < height and abs(width - 595.3) < 1
    if name == "multipage":
        assert len(pdf) > 2
    results.append(dict(file=path.name, pages=len(pdf), size_points=[width,height], strict_parse=True, pdfium_render_nonblank=True))
    pdf.close()
(root / "pdf-independent.json").write_text(json.dumps(results, ensure_ascii=False, indent=2), encoding="utf-8")
print(json.dumps(results, ensure_ascii=False))
