"""Compose two finished Jade 06A renders with Blender's native byte images.

blender --background --factory-startup --disable-autoexec --python-exit-code 2 -P pair06.py
For a separate render directory add -- "absolute or relative path"
The only output is Jade06-pair.png in the chosen source directory.
"""
from pathlib import Path
import sys
import bpy
import numpy as np

OUT=Path(__file__).resolve().parents[3]/'LL01-Sculpt-Preview'/'Jade'/'A06'
WIDTH,HEIGHT=768,1024

def pixels(image):
    w,h=image.size
    if image.channels!=4 or image.is_float:
        raise ValueError('Expected a display-referred 8-bit PNG: '+image.name)
    data=np.empty((h,w,4),dtype=np.float32)
    image.pixels.foreach_get(data.ravel())
    return data

def panel(path):
    if not path.is_file():
        raise FileNotFoundError(path)
    image=bpy.data.images.load(str(path),check_existing=False)
    try:
        w,h=image.size
        if image.file_format!='PNG' or not min(w,h):
            raise ValueError(f'Invalid input file {path}')
        # The draft renderer rounds each dimension down independently.
        # Allow at most one source pixel of aspect error, never reframe or crop.
        if abs(w*HEIGHT-h*WIDTH)>max(WIDTH,HEIGHT):
            raise ValueError(f'Expected a 3:4 camera frame, got {w}x{h} for {path.name}')
        print('PANEL',path.name,w,h,image.colorspace_settings.name,flush=True)
        if (w,h)!=(WIDTH,HEIGHT):
            image.scale(WIDTH,HEIGHT)
        return pixels(image),image.colorspace_settings.name
    finally:
        bpy.data.images.remove(image)

def pair(folder):
    front,cs_front=panel(folder/'Jade06-front.png')
    side,cs_side=panel(folder/'Jade06-side.png')
    if cs_front!=cs_side:
        raise ValueError('The source PNG color spaces must match')
    # The arrays are bottom-up in Blender, so joining on the horizontal axis
    # preserves exact orientation. Avoid save_render and its view transform.
    source=np.concatenate((front,side),axis=1)
    dst=folder/'Jade06-pair.png'
    image=bpy.data.images.new('Jade 06A paired views',width=2*WIDTH,height=HEIGHT,
                              alpha=True,float_buffer=False)
    try:
        image.colorspace_settings.name=cs_front
        image.file_format='PNG'
        image.filepath_raw=str(dst)
        image.pixels.foreach_set(source.ravel())
        image.update()
        image.save()
    finally:
        bpy.data.images.remove(image)
    check=bpy.data.images.load(str(dst),check_existing=False)
    try:
        saved=pixels(check)
        if check.colorspace_settings.name!=cs_front or saved.shape!=source.shape:
            raise ValueError('Reopened image has incorrect size or color space')
        if not np.array_equal(np.rint(saved*255),np.rint(source*255)):
            raise ValueError('Reopened image differs from the two scaled byte buffers')
        print('PAIR OK',dst,tuple(check.size),cs_front,'max byte delta',0,flush=True)
    finally:
        bpy.data.images.remove(check)

if __name__=='__main__':
    args=sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else []
    if len(args)>1:
        raise ValueError('Expected at most one render directory after --')
    pair(Path(args[0]).expanduser().resolve() if args else OUT)
