"""Flag atlas (#77): 256 colours, no dither, optimized PNG (about 30 KB instead of 110 KB). See art/flags/README.md.

    python -I -B art/flags/pack.py <in.png> <out.png>
"""
import sys

from PIL import Image

im = Image.open(sys.argv[1]).convert("RGBA")
im.quantize(256, method=Image.Quantize.FASTOCTREE, dither=Image.Dither.NONE).save(sys.argv[2], optimize=True)
