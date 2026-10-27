"""Rasterize the authored Writer.svg geometry to a high-DPI Windows icon (Pillow)."""
from pathlib import Path
from PIL import Image, ImageDraw

root = Path(__file__).resolve().parent.parent
assets = root / 'src/IndependentOffice.Writer/Assets'
scale = 4
size = 256 * scale
canvas = Image.new('RGBA', (size, size))

def polygon(points, fill):
    ImageDraw.Draw(canvas).polygon([(int(x*scale),int(y*scale)) for x,y in points], fill=fill)

def gradient(a, b):
    img = Image.new('RGBA', (size,size))
    pixels = img.load()
    for y in range(size):
        for x in range(size):
            t = (x+y)/(2*(size-1))
            pixels[x,y] = tuple(round(a[i]+(b[i]-a[i])*t) for i in range(3))+(255,)
    return img

mask = Image.new('L',(size,size))
ImageDraw.Draw(mask).rounded_rectangle((8*scale,8*scale,248*scale,248*scale),radius=58*scale,fill=255)
canvas.paste(gradient((37,60,102),(16,28,54)),(0,0),mask)
edge=Image.new('RGBA',(size,size))
ImageDraw.Draw(edge).rounded_rectangle((int(9.5*scale),int(9.5*scale),int(246.5*scale),int(246.5*scale)),radius=int(56.5*scale),outline=(255,255,255,38),width=3*scale)
canvas=Image.alpha_composite(canvas,edge)
polygon([(72,60),(144,60),(184,100),(184,196),(72,196)],'#F5F8FF')
polygon([(144,60),(144,100),(184,100)],'#B9C9E4')
mint=Image.new('L',(size,size));d=ImageDraw.Draw(mint)
d.polygon([(x*scale,y*scale) for x,y in [(55,178),(82,122),(117,156),(63,186)]],fill=255)
d.polygon([(x*scale,y*scale) for x,y in [(82,122),(117,156),(169,90),(145,70)]],fill=255)
canvas.paste(gradient((160,245,218),(66,187,174)),(0,0),mint)
polygon([(67,174),(89,143),(101,155)],'#18344B')
d=ImageDraw.Draw(canvas);d.line((126*scale,176*scale,162*scale,176*scale),fill='#51688A',width=8*scale)
for x in (126,162): d.ellipse(((x-4)*scale,172*scale,(x+4)*scale,180*scale),fill='#51688A')
result=canvas.resize((256,256),Image.Resampling.LANCZOS)
result.save(assets/'Writer.png')
result.save(assets/'Writer.ico',sizes=[(s,s) for s in (16,20,24,32,40,48,64,128,256)])
print('Generated Writer.png and nine-size Writer.ico from original geometry')
