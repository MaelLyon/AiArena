"""The times of a short (STORY, "23" by default) from the voices of its language (LANG_, "en" by default).
stories/<match>_plan.py gives its shots, subtitles and noises, stories/<match>_draw.py what moves in them."""
import os,wave,json
HERE=os.path.dirname(os.path.abspath(__file__));FPS=24;LANG=os.environ.get('LANG_') or 'en';STORY=os.environ.get('STORY') or '23'
TEXT=json.load(open(os.path.join(HERE,'texts',STORY+'.json'),encoding='utf8'))[LANG];LINES=TEXT['lines']
VOICES=os.environ.get('VOICES_DIR') or os.path.join(HERE,'voix')
V=lambda i:os.path.join(VOICES,STORY,f'{STORY}-{i}-{LANG}.wav')
def dur(i):
    with wave.open(V(i)) as w:return w.getnframes()/w.getframerate()
def said(i,at,late=.35,**more):
    """The subtitles of a voice that starts at a time, each part until the next one."""
    parts=LINES[str(i)];out=[];f=0
    for n,(text,to) in enumerate(parts):
        out.append((at+f*dur(i)-(.08 if n==0 else 0),at+to*dur(i)+(late if n==len(parts)-1 else 0),dict(text=text,**more)));f=to
    return out
END=2.0   # the end card; a story that loops sets it to 0
PLAN=os.path.join(HERE,'stories',STORY+'_plan.py');KITTED='Shot(' in open(PLAN,encoding='utf8').read()
if KITTED:END=0;LOW=1465;exec(open(os.path.join(HERE,'kit.py'),encoding='utf8').read())
exec(open(PLAN,encoding='utf8').read())
if KITTED:finish()
frames=[];start={};tick=0
for name,s,_,_ in SHOTS:
    start[name]=tick/FPS;n=round(s*FPS)
    for k in range(n):
        if k%2==0 or any(x<=k/FPS<=y for x,y in FAST[name]):frames.append((tick+k,name,k/FPS,k/max(1,n-1)))
    tick+=n
TICKS=tick
