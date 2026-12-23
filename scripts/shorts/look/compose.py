"""The short from its frames: subtitles, voices, noises and music made here, the end card.
python compose.py <frames.mp4 or a folder of f*.jpg> <out.mp4>. Needs node + Playwright, ffmpeg, numpy, Pillow."""
import sys,os,json,subprocess,wave,glob,tempfile
import numpy as np
from PIL import Image
import plan
src,dst=sys.argv[1:3];HERE=plan.HERE;tmp=tempfile.mkdtemp();FPS=24;W,H=1080,1920;R=44100
# ---- texts
subs=[(plan.start[n]+a,plan.start[n]+b,x) for n,_,_,l in plan.SHOTS for a,b,x in l]
total=plan.TICKS/plan.FPS;full=total+plan.END
LOOP=not plan.END                   # no end card: the last words lead back to the first ones
if not LOOP:subs.append((total+.25,full,dict(end=1)))
elif 'channel' in plan.TEXT:         # the channel is on every picture, also between two subtitles
    t=0
    for a,b,_ in sorted(subs,key=lambda x:x[0])+[(full,full,0)]:
        if a>t:subs.append((t,a,{}))
        t=max(t,b)
json.dump(dict(text=plan.TEXT,low=getattr(plan,'LOW',1490),subs=[x for *_,x in subs]),open(f'{tmp}/subs.json','w'));subprocess.run(['node',f'{HERE}/subs.cjs',tmp],check=True)
imgs=[Image.open(f'{tmp}/sub{k}.png').convert('RGBA') for k in range(len(subs))]
# ---- sound
N=int(full*R);mix=np.zeros(N+R*3);rng=np.random.default_rng(5)
def put(t,x,g=1.):
    i=int(t*R);x=x[:max(0,len(mix)-i)];mix[i:i+len(x)]+=x*g
T=lambda d:np.arange(int(d*R))/R
def soft(x,k):return np.convolve(x,np.ones(k)/k,'same')
def swish(d=.34,g=.16):t=T(d);n=rng.normal(size=len(t));return (soft(n,6)-soft(n,40))*np.sin(np.pi*t/d)**2*g*2.2
def tap(g=.4):t=T(.12);return (np.sin(2*np.pi*(150*t-300*t*t))*np.exp(-45*t)+soft(rng.normal(size=len(t)),3)*np.exp(-160*t)*.5)*g
def stone(g=.34):t=T(.14);return (np.sin(2*np.pi*1650*t)*np.exp(-90*t)*.4+np.sin(2*np.pi*2380*t)*np.exp(-120*t)*.25+np.sin(2*np.pi*170*t)*np.exp(-40*t))*g
def seal(g=.3):t=T(.2);return np.sin(2*np.pi*(95*t))*np.exp(-26*t)*g
def tear(d=.42,g=.33):t=T(d);n=rng.normal(size=len(t));c=(rng.random(len(t))<.012)*rng.normal(size=len(t))*5;return (n*.35+c-soft(n,12)*.3)*np.minimum(1,t*30)*np.exp(-4*t)*g*.6
def boom(g=.5):t=T(1.3);return np.sin(2*np.pi*(42*t+3*(1-np.exp(-20*t))))*np.exp(-3.4*t)*g
def cello(f,d,g):
    t=T(d);v=1+.004*np.sin(2*np.pi*5.1*t);ph=2*np.pi*f*np.cumsum(v)/R;x=sum(np.sin(ph*k)/k**1.6 for k in range(1,9));return x*np.minimum(1,t/.7)*np.minimum(1,(d-t)/.9)*g
s=plan.start;long={n:d for n,d,*_ in plan.SHOTS}
def bow(g=.5):t=T(.3);return (np.sin(2*np.pi*(118*t+2.2*np.exp(-18*t)))*np.exp(-13*t)+soft(rng.normal(size=len(t)),4)*np.exp(-60*t))*g
def hit(g=.6):t=T(.35);return (np.sin(2*np.pi*(88*t+1.6*(1-np.exp(-40*t))))*np.exp(-17*t)+soft(rng.normal(size=len(t)),2)*np.exp(-90*t)*.8+np.sin(2*np.pi*31*t)*np.sin(2*np.pi*240*t)*np.exp(-12*t)*.25)*g
def coin(g=.22):t=T(.9);return sum(np.sin(2*np.pi*f*t)*np.exp(-d*t)*a for f,d,a in((2093,6,.5),(3140,8,.35),(5230,12,.2)))*g
def drip(g=.35):t=T(.25);return np.sin(2*np.pi*(620*t+900*t*t))*np.exp(-22*t)*g
KIND=dict(drop=drip,bow=bow,hit=hit,coin=coin,long=lambda:swish(.45),tap=tap,seal=seal,stone=stone,tear=tear,boom=boom)
for shot,t,kind,g in plan.FX:put(s[shot]+t,KIND[kind](),g)
if not LOOP:put(total+.1,boom(.6))
# a low cello line that leaves room to the voices
for shot,t,f,d,g in plan.CELLO:
    put(s[shot]+t,cello(f,d or long[shot]+.8,g))
    if not d:put(s[shot]+.4,cello(f*1.5,long[shot]+.2,g*.35))
if not LOOP:put(total,cello(73.4,plan.END+.4,.05));put(total,cello(110,plan.END+.4,.03))
mix*=.9
room=lambda x:x+sum(np.pad(x,(int(d*R),0))[:len(x)]*g for d,g in((.023,.10),(.041,.07),(.067,.05)))
for nm,_,voices,_ in plan.SHOTS:
    for t,i in voices:
        with wave.open(plan.V(i)) as w:v=np.frombuffer(w.readframes(w.getnframes()),np.int16)/32768
        v=np.pad(v,(0,R//5));v=v/np.abs(v).max()*.62
        if i in plan.THOUGHTS:v=v+sum(np.pad(v,(int(d*R),0))[:len(v)]*g for d,g in((.09,.2),(.18,.1)))
        put(s[nm]+t,room(v))
mix=mix[:N];SOFT=getattr(plan,'KITTED',False);q=int(R*.9) if SOFT else R//20 if LOOP else R//2;mix[-q:]*=np.linspace(1,0,q);mix/=max(1,np.abs(mix).max()/.9)
with wave.open(f'{tmp}/a.wav','wb') as w:w.setnchannels(1);w.setsampwidth(2);w.setframerate(R);w.writeframes((mix*32767).astype(np.int16).tobytes())
# ---- picture
if os.path.isdir(src):inp=['-framerate','12','-i',f'{src}/f%05d.jpg']
else:inp=['-i',src]
rd=subprocess.Popen(['ffmpeg','-loglevel','error',*inp,'-vf',f'scale={W}:{H}:flags=lanczos,unsharp=5:5:0.35','-f','rawvideo','-pix_fmt','rgb24','-'],stdout=subprocess.PIPE)
wr=subprocess.Popen(['ffmpeg','-y','-loglevel','error','-f','rawvideo','-pix_fmt','rgb24','-s',f'{W}x{H}','-r',str(FPS),'-i','-','-i',f'{tmp}/a.wav','-c:v','libx264','-preset','medium','-crf','19','-pix_fmt','yuv420p','-af','loudnorm=I=-15:TP=-1.5:LRA=11','-ar','44100','-c:a','aac','-b:a','192k','-shortest','-movflags','+faststart',dst],stdin=subprocess.PIPE)
frame=Image.new('RGB',(W,H));seen=-1
for f in range(int(full*FPS)):
    t=f/FPS
    while seen+1<len(plan.frames) and plan.frames[seen+1][0]<=f:
        b=rd.stdout.read(W*H*3);seen+=1
        if len(b)==W*H*3:frame=Image.frombytes('RGB',(W,H),b)
    o=frame.copy()
    if SOFT and t>=full-.5:o=Image.blend(o,Image.new('RGB',(W,H)),min(1,(t-full+.5)/.45))
    if not LOOP and t>=total-.35:o=Image.blend(o,Image.new('RGB',(W,H)),min(.9,(t-total+.35)/.6))
    for (a,b,_),im in zip(subs,imgs):
        if a<=t<b:o.paste(im,(0,0),im)
    wr.stdin.write(o.tobytes())
wr.stdin.close();wr.wait();print(dst,round(full,1),'s')
