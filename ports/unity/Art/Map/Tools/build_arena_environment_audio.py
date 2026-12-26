"""Original non-musical environmental sound effects, deterministic PCM.
No samples, melody, songs or external audio. 16 kHz mono, bounded durations.
"""
import math,json,random,wave,struct,hashlib,pathlib,sys

OUT=pathlib.Path(sys.argv[1]);OUT.mkdir(parents=True,exist_ok=True)
SR=16000
def noise(n,seed,alpha):
    rng=random.Random(seed);y=0;v=[]
    for i in range(n):
        y+=alpha*(rng.uniform(-1,1)-y);v.append(y)
    return v
def wav(name,samples,peak=.48,loop=False):
    if loop:
        # overlap/crossfade final half second into the start of the period;
        # avoid a discontinuity at the loop point.
        m=SR//2
        for i in range(m):
            t=i/(m-1);samples[i]=samples[-m+i]*(1-t)+samples[i]*t
        samples=samples[:-m]
    else:
        n=len(samples)
        for i in range(n):
            samples[i]*=min(1,i/(.008*SR),(n-1-i)/(.08*SR))
    maximum=max(abs(v) for v in samples)
    path=OUT/(name+".wav")
    with wave.open(str(path),"wb") as w:
        w.setparams((1,2,SR,0,"NONE","not compressed"))
        w.writeframes(struct.pack("<"+"h"*len(samples),*(int(32767*peak*v/max(maximum,1e-8)) for v in samples)))
    return {"file":path.name,"sha256":hashlib.sha256(path.read_bytes()).hexdigest(),"frames":len(samples),"loop":loop}
rows=[]
n=SR*8
low=noise(n,1109,.004);mid=noise(n,2687,.065);high=noise(n,1777,.4)
# Wind and foliage rustles only: filtered stochastic air movement.
wind=[low[i]*.80+mid[i]*(.15+.09*math.sin(2*math.pi*i/(SR*2.75)))+high[i]*.012 for i in range(n)]
rows.append(wav("arena_wind",wind,.22,True))
leaf=[mid[i]*(.16+.15*math.sin(2*math.pi*i/(SR*1.7))**2)+high[i]*(.024+.025*math.sin(2*math.pi*i/(SR*.83))**4) for i in range(n)]
rows.append(wav("arena_leaves",leaf,.16,True))
def effect(name,seconds,seed,style):
    n=int(SR*seconds);a=noise(n,seed,.04);b=noise(n,seed+7,.6);c=noise(n,seed+19,.008)
    out=[]
    for i in range(n):
        t=i/SR
        if style=="rustle":
            env=math.sin(math.pi*i/n)**1.5;v=env*(a[i]*.5+b[i]*.2+c[i]*.4)
        elif style=="thud":
            env=math.exp(-t*12);v=env*(c[i]*1.3+b[i]*.27+a[i]*.45)
        elif style=="crumble":
            env=math.exp(-t*4);v=env*(c[i]*1.2+b[i]*(.25+.15*math.sin(t*41)**2)+a[i]*.5)
        else:
            env=math.sin(math.pi*i/n)**1.4;v=env*(c[i]*1.25+a[i]*.5)
        out.append(v)
    return wav(name,out,.44)
rows.extend([effect("camp_windup",.54,552,"rustle"),effect("camp_strike",.35,698,"thud"),
             effect("turtle_windup",.72,222,"rumble"),effect("turtle_strike",.57,847,"thud"),
             effect("tower_impact",.43,233,"thud"),effect("tower_rubble",.94,743,"crumble")])
(OUT/"environment-audio.json").write_text(json.dumps(rows,indent=2)+"\n")
print("ARENA_ENVIRONMENT_AUDIO_OK",len(rows))
