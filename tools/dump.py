"""Print a game data file (.uz, .uzl, .ue, .upeb, .mu, .udlg, ...) as an object tree.

Usage: python3 tools/dump.py <file> [root|TAG] [index] [depth] [list-items]
  root          start at the root object (default)
  TAG index     start at the index-th object with serialization tag TAG (e.g. ZTT 0, CEA 0)
  --hist        (as 2nd argument) print a histogram of object tags instead
Tags are annotated with the decompiled class name from tools/model.json (run tools/model.py first).
Back-references (owner, area, zone, event handlers) are skipped so the output stays readable.
"""
import sys, zlib, json
import os
sys.path.insert(0, os.environ.get('NRBF_PATH', os.path.dirname(os.path.abspath(__file__))))  # the folder holding nrbf.py (a .NET BinaryFormatter reader))
import nrbf
SKIP = {'A:C','E4:A','T:A','W:Z','A6:Z','E4:D1','E4:D2','E4:U','E4:U1','E4:D3','E4:D4','E4:VDC','E4:LC','E4:SC','E4:IFC','E4:IGC'}
MP = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'model.json')
M = json.load(open(MP)) if os.path.exists(MP) else {}
raw = open(sys.argv[1],'rb').read()
data = zlib.decompressobj(31).decompress(raw[24:]) if raw[24:26]==b'\x1f\x8b' else raw[24:]
r = nrbf.Reader(data); root = r.parse()
def deref(v):
    while isinstance(v, nrbf.Ref): v = r.objs.get(v.rid)
    return v
def label(o):
    c = str(o.cls); m = M.get(c)
    return f"{c}({m['class']})" if m else c
def show(o, ind, depth, seen):
    o = deref(o)
    if isinstance(o, nrbf.Obj):
        if id(o) in seen: print(' '*ind + f'<seen {label(o)}>'); return
        seen.add(id(o))
        if 'value__' in o: print(' '*ind + f"{label(o)}={o['value__']}"); return
        print(' '*ind + label(o))
        if depth <= 0: return
        for k, v in o.items():
            if k in SKIP or k.startswith(('E4:OT:','E2:I','T1:E')): continue
            d = deref(v)
            if isinstance(d, (nrbf.Obj, list)):
                print(' '*(ind+2) + k + ':'); show(d, ind+4, depth-1, seen)
            else: print(' '*(ind+2) + f'{k} = {d!r}'[:160])
    elif isinstance(o, list):
        print(' '*ind + f'[list len {len(o)}]')
        for i, x in enumerate(o[:int(sys.argv[5]) if len(sys.argv)>5 else 4]): show(x, ind+2, depth-1, seen)
    else: print(' '*ind + repr(o)[:160])
target = sys.argv[2] if len(sys.argv)>2 else 'root'
if target == '--hist':
    import collections
    c = collections.Counter(str(o.cls) for o in r.objs.values() if isinstance(o, nrbf.Obj))
    for k, v in c.most_common(): print(v, label(next(o for o in r.objs.values() if isinstance(o, nrbf.Obj) and str(o.cls) == k)))
    sys.exit()
depth = int(sys.argv[4]) if len(sys.argv)>4 else 3
if target == 'root': show(root, 0, depth, set())
else:
    objs = [o for o in r.objs.values() if isinstance(o, nrbf.Obj) and str(o.cls)==target]
    print(len(objs), 'objects of', target)
    show(objs[int(sys.argv[3]) if len(sys.argv)>3 else 0], 0, depth, set())
