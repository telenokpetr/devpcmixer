"""Draw a small code-defined microphone icon for the isolated test packages."""
from pathlib import Path
from PIL import Image, ImageDraw

root = Path(__file__).resolve().parent
image = Image.new('RGBA', (512, 512), '#19151f')
draw = ImageDraw.Draw(image)
draw.rounded_rectangle((20,20,492,492), radius=100, fill='#25202f', outline='#755489', width=8)
draw.rounded_rectangle((208,90,304,290), radius=48, fill='#cfa5f8')
draw.arc((166,172,346,350), 0, 180, fill='#cfa5f8', width=18)
draw.line((256,350,256,408), fill='#cfa5f8', width=18)
draw.rounded_rectangle((205,399,307,417), radius=8, fill='#cfa5f8')
for x, y in [(127,210),(384,210)]:
    draw.rounded_rectangle((x-7,y-30,x+7,y+30), radius=7, fill='#8dd9ca')
resources = root/'ipad/Resources'
resources.mkdir(parents=True,exist_ok=True)
for size in (60,120,72,144,76,152):
    image.resize((size,size),Image.Resampling.LANCZOS).convert('RGB').save(resources/f'AppIcon{size}.png')
assets = root/'assets'
assets.mkdir(exist_ok=True)
image.save(assets/'frodo.ico',sizes=[(16,16),(32,32),(48,48),(256,256)])
