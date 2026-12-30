from prepare import *
with (here/'manifest.csv').open(encoding='utf8',newline='') as fp: rows=list(csv.DictReader(fp))
for r in rows:
 p=here/'candidate'/r['path']
 data=p.read_bytes()
 if p.suffix=='.meta':
  data=re.sub(rb'(?m)[ \t]+(?=\r?$)',b'',data)
  p.write_bytes(data)
  r['candidate']=sha(data)
 assert sha(data)==r['candidate']
with (here/'manifest.csv').open('w',encoding='utf8',newline='') as fp:
 w=csv.DictWriter(fp,fieldnames=list(rows[0]))
 w.writeheader()
 w.writerows(rows)
