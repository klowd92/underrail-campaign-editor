"""Recover the game's data model from the decompiled source.

Usage: python3 tools/model.py <decompiled game source folder> tools/model.json

For every class with a serialization tag ([eiz("TAG")]) it records the obfuscated class name, base types, file, and per field:
the serialization key (TAG:KEY), the field type, and the legacy keys of older formats. Legacy keys are the original,
unobfuscated field names ("Zone+_Areas", "_Waypoints", ...), so they tell what a field means.
"""
import os, re, json, sys
root = sys.argv[1]
model = {}
cls_re = re.compile(r'\[eiz\("([^"]+)"\)\][\s\S]{0,400}?(?:class|struct)\s+(\w+)\s*(?::\s*([^\r\n{]+))?')
assign = re.compile(r'this\.(\w+)\s*=\s*(?:\(([^)]*)\))?[^;]*?\(\s*"([^"]+)"')
for dp, dn, fn in os.walk(root):
    for f in fn:
        if not f.endswith('.cs'): continue
        t = open(os.path.join(dp, f), encoding='utf-8-sig', errors='replace').read()
        m = cls_re.search(t)
        if not m: continue
        tag, name, bases = m.group(1), m.group(2), (m.group(3) or '').strip()
        fields = {}
        for a in assign.finditer(t):
            fld, typ, key = a.groups()
            fields.setdefault(fld, {'type': typ, 'keys': []})
            if key not in fields[fld]['keys']: fields[fld]['keys'].append(key)
        out = {}
        for fld, d in fields.items():
            tagged = [k for k in d['keys'] if k.startswith(tag + ':')]
            legacy = [k for k in d['keys'] if not k.startswith(tag + ':')]
            out[fld] = {'type': d['type'], 'key': tagged[0] if tagged else None, 'legacy': legacy}
        model[tag] = {'class': name, 'bases': bases, 'file': os.path.relpath(os.path.join(dp, f), root), 'fields': out}
json.dump(model, open(sys.argv[2], 'w'), indent=1)
named = sum(1 for v in model.values() if any(x['legacy'] for x in v['fields'].values()))
print(len(model), 'tagged classes;', named, 'with legacy names')
