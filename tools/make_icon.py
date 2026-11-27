"""Draws the tools' icons as multi-size .ico files.

Usage: python3 tools/make_icon.py <out.ico> [editor|studio]
  editor  an isometric tile with a wall block and a map pin (the map editor)
  studio  an isometric tile with a framed sprite and a brush (the asset studio)
  npc     an isometric tile with a person and a speech bubble (the NPC studio)
"""
import sys
from PIL import Image, ImageDraw

def draw(n):
    s = n / 256
    im = Image.new('RGBA', (n, n), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    P = lambda pts: [(x * s, y * s) for x, y in pts]
    # floor tile (isometric diamond) with a darker rim
    d.polygon(P([(128, 112), (244, 170), (128, 228), (12, 170)]), fill=(46, 58, 72, 255))
    d.polygon(P([(128, 122), (226, 170), (128, 218), (30, 170)]), fill=(70, 88, 108, 255))
    # wall block (isometric box) on the left half
    d.polygon(P([(52, 150), (52, 86), (100, 62), (100, 126)]), fill=(150, 160, 170, 255))      # left face
    d.polygon(P([(100, 126), (100, 62), (148, 86), (148, 150)]), fill=(110, 120, 132, 255))    # right face
    d.polygon(P([(52, 86), (100, 62), (148, 86), (100, 110)]), fill=(196, 204, 212, 255))      # top
    d.polygon(P([(52, 150), (100, 174), (148, 150), (100, 126)]), fill=(0, 0, 0, 0))
    # map pin (amber accent)
    d.ellipse(P([(152, 34), (220, 102)]), fill=(240, 160, 40, 255))
    d.polygon(P([(158, 82), (186, 150), (214, 82)]), fill=(240, 160, 40, 255))
    d.ellipse(P([(173, 55), (199, 81)]), fill=(46, 58, 72, 255))
    return im

def draw_studio(n):
    s = n / 256
    im = Image.new('RGBA', (n, n), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    P = lambda pts: [(x * s, y * s) for x, y in pts]
    d.polygon(P([(128, 112), (244, 170), (128, 228), (12, 170)]), fill=(46, 58, 72, 255))
    d.polygon(P([(128, 122), (226, 170), (128, 218), (30, 170)]), fill=(70, 88, 108, 255))
    # the sprite's frame (a light rectangle) with a crystal standing on the tile
    w = max(1, round(6 * s))
    d.rectangle(P([(64, 28), (176, 196)]), outline=(196, 204, 212, 255), width=w)
    d.polygon(P([(120, 182), (92, 120), (120, 52), (148, 120)]), fill=(150, 200, 230, 255))
    d.polygon(P([(120, 182), (120, 52), (148, 120)]), fill=(100, 150, 190, 255))
    # brush (amber accent)
    d.polygon(P([(236, 20), (250, 34), (186, 112), (168, 96)]), fill=(240, 160, 40, 255))
    d.polygon(P([(168, 96), (186, 112), (170, 140), (142, 128)]), fill=(196, 204, 212, 255))
    return im

def draw_npc(n):
    s = n / 256
    im = Image.new('RGBA', (n, n), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    P = lambda pts: [(x * s, y * s) for x, y in pts]
    d.polygon(P([(128, 140), (244, 198), (128, 252), (12, 198)]), fill=(46, 58, 72, 255))
    d.polygon(P([(128, 150), (226, 198), (128, 244), (30, 198)]), fill=(70, 88, 108, 255))
    # a person: head and body
    d.ellipse(P([(86, 40), (134, 88)]), fill=(196, 204, 212, 255))
    d.rounded_rectangle(P([(72, 96), (148, 216)]), radius=max(1, round(26 * s)), fill=(150, 160, 170, 255))
    # speech bubble (amber accent)
    d.rounded_rectangle(P([(140, 14), (246, 84)]), radius=max(1, round(18 * s)), fill=(240, 160, 40, 255))
    d.polygon(P([(160, 80), (150, 112), (190, 82)]), fill=(240, 160, 40, 255))
    for x in (166, 193, 220):
        d.ellipse(P([(x - 7, 42), (x + 7, 56)]), fill=(46, 58, 72, 255))
    return im

if len(sys.argv) > 2 and sys.argv[2] == 'studio':
    draw = draw_studio
if len(sys.argv) > 2 and sys.argv[2] == 'npc':
    draw = draw_npc
big = draw(256)
big.save(sys.argv[1], sizes=[(16, 16), (24, 24), (32, 32), (48, 48), (64, 64), (128, 128), (256, 256)])
draw(64).save(sys.argv[1].replace('.ico', '.png'))
