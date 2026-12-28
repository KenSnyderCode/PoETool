import sys,re,glob,os,collections
exp={'59':['1.5%','0.8%','3.7%','1.1%','3.4%','1.1%'],'54':['2.9%','5.5%','2.7%','5.4%','0.9%','1.1%'],'52':['6.9%','12.9%','2.2%','3.3%','2.2%']}
tot=ok=wrong=0;times=[];nt=collections.Counter();bad=[]
for f in sorted(glob.glob(sys.argv[1]+'/*.txt')):
  t=open(f,encoding='utf-8').read(); n=int(re.search(r'found (\d+)',t).group(1)); nt[n]+=1
  if n: times.append(int(re.search(r'(\d+) ms  finished',t).group(1)))
  for b in re.split(r'\n(?=.*ms  (?:Rings|Boots|not a))',t)[1:]:
    m=re.search(r'LEVEL (59|54|52)\b',b); got=re.findall(r'ms    (~?[\d.]+%|\?)\n',b+'\n')
    if not m: bad.append((os.path.basename(f),'no level',b[:150].replace('\n','|')));continue
    e=exp[m.group(1)]; tot+=len(e); c=collections.Counter(got); ec=collections.Counter(e); hit=sum((c&ec).values()); ok+=hit
    w=[g for g in (c-ec).elements()]; wrong+=sum(g!='?' for g in w)
    if hit<len(e) or w: bad.append((os.path.basename(f),m.group(1),got))
times.sort(); print('tooltips per frame',dict(nt)); print(f'{ok}/{tot} right, {wrong} wrong numbers; ms median {times[len(times)//2]} max {times[-1]}')
for b in bad: print(b)
