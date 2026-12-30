"""Render the geometric SandVisor application mark at Windows icon sizes."""
from pathlib import Path
import sys
project=Path(__file__).resolve().parents[1]
sys.path.insert(0,str(project/'.work/py'))
from PIL import Image,ImageDraw
im=Image.new("RGBA",(512,512))
pen=ImageDraw.Draw(im)
pen.rounded_rectangle((0,0,511,511),radius=115,fill='#11223b')
def poly(data,color):
    pen.polygon([(x*16,y*16) for x,y in data],fill=color)
poly([(4,11),(16,4),(28,11),(16,18)],'#63e5cc')
poly([(4,15),(16,22),(28,15),(28,20),(16,27),(4,20)],'#e5fffa')
im.save(project/'src/Desktop/SandVisor.ico',sizes=[(s,s) for s in [16,20,24,32,40,48,64,96,128,256]])
