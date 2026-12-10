"""Tiny JSON-with-comments reader for YgoMaster data files (// and /* */ comments, trailing commas)."""
import json, re

def strip(text):
    out, i, n, in_str = [], 0, len(text), False
    while i < n:
        c = text[i]
        if in_str:
            out.append(c)
            if c == '\\' and i + 1 < n: out.append(text[i + 1]); i += 2; continue
            if c == '"': in_str = False
            i += 1; continue
        if c == '"': in_str = True; out.append(c); i += 1; continue
        if text.startswith('//', i):
            j = text.find('\n', i); i = n if j < 0 else j; continue
        if text.startswith('/*', i):
            j = text.find('*/', i + 2); i = n if j < 0 else j + 2; continue
        out.append(c); i += 1
    s = ''.join(out)
    s = re.sub(r',(\s*,)+', ',', s)  # empty list elements (", ,"), accepted by YgoMaster's MiniJSON
    return re.sub(r',(\s*[}\]])', r'\1', s)

def loads(text):
    return json.loads(strip(text.lstrip('﻿')), strict=False)

def load(path):
    with open(path, encoding='utf-8-sig') as f:
        return loads(f.read())
