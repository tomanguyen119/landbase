#!/usr/bin/env python3
# A09 (ADR-120): liệt kê mọi lỗ nội suy {…} trong chuỗi SQL C# để rà SQL injection.
# Chạy: python3 docs/landcore-audit/tools/sqlscan.py src /tmp/holes.json  (in tần suất từng biểu thức; JSON có file:dòng)
import re,sys,os,collections
root=sys.argv[1]
SQLKW=re.compile(r'\b(SELECT|INSERT|UPDATE|DELETE|WHERE|FROM|JOIN|ORDER BY|EXEC|MERGE)\b')
# interpolated raw strings $"""...""" (also $$""") and regular $"..."
raw=re.compile(r'(\$+)"""(.*?)"""',re.S)
reg=re.compile(r'\$@?"((?:[^"\\\n]|\\.)*)"')
holes=collections.Counter(); out=[]
for dp,dn,fn in os.walk(root):
    if '/obj' in dp or '/bin' in dp: continue
    for f in fn:
        if not f.endswith('.cs'): continue
        p=os.path.join(dp,f); s=open(p,encoding='utf-8').read()
        for m in list(raw.finditer(s))+list(reg.finditer(s)):
            body=m.group(2) if m.re is raw else m.group(1)
            if not SQLKW.search(body): continue
            n=len(m.group(1)) if m.re is raw else 1
            hp=re.compile(r'\{'*n+r'([^{}]+?)'+r'\}'*n) if n>1 else re.compile(r'(?<!\{)\{([^{}]+?)\}(?!\})')
            for h in hp.findall(body):
                e=h.split(':')[0].strip()
                holes[e]+=1
                line=s.count('\n',0,m.start())+1
                out.append((p.replace(root+'/',''),line,e))
for e,c in sorted(holes.items(),key=lambda x:-x[1]): print(c,e)
print('----')
import json
json.dump(out,open(sys.argv[2],'w'))
