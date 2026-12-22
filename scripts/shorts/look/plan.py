"""The times of the scene, from the voices of its language (LANG_, "en" by default): shots, subtitles, frames to draw."""
import os,wave,json
HERE=os.path.dirname(os.path.abspath(__file__));FPS=24;LANG=os.environ.get('LANG_') or 'en'
TEXT=json.load(open(os.path.join(HERE,'texts','23.json'),encoding='utf8'))[LANG];LINES=TEXT['lines']
V=lambda i:os.path.join(HERE,'voix','23',f'23-{i}-{LANG}.wav')
def dur(i):
    with wave.open(V(i)) as w:return w.getnframes()/w.getframerate()
n1,n2,n3,n4,n5,n6,a,b,c=(dur(i) for i in(1,2,3,4,5,6,197,198,241))
def said(i,at,late=.35,**more):
    """The subtitles of a voice that starts at a time, each part until the next one."""
    parts=LINES[str(i)];out=[];f=0
    for n,(text,to) in enumerate(parts):
        out.append((at+f*dur(i)-(.08 if n==0 else 0),at+to*dur(i)+(late if n==len(parts)-1 else 0),dict(text=text,**more)));f=to
    return out
STONE=.26
SWITCH=.5+n2+.35
FLIP=.5+a*LINES['197'][-2][1]
TEAR=.3+7*STONE+.95
# the votes against the wolf (4 in the match), then its card torn
FALL=.8+c+.45;TEAR2=FALL+4*STONE+.55
T1=1.1
# shot, seconds, and in it: voices (when, which), subtitles (from, to, text...)
SHOTS=[
 ('table',T1+n1+.5,[(T1,1)],said(1,T1)),
 ('nuit',1.1+n2+n3+.7,[(.5,2),(1.1+n2,3)],said(2,.5,.3)+said(3,1.1+n2,.6)),
 ('mensonge',.5+a+1.0,[(.5,197)],said(197,.5,.7)),
 ('gpt',.6+b+.5,[(.6,198)],said(198,.6,.4,thought=1)),
 ('vote',TEAR+.55+n5+.9,[(.2,4),(TEAR+.55,5)],[(.2,.3+7*STONE,dict(text=LINES['4'][0][0])),(.3+7*STONE,TEAR,dict(text=TEXT['votes']))]+said(5,TEAR+.55,.8)),
 ('aveu',TEAR2+.45+n6+1.1,[(.8,241),(TEAR2+.45,6)],said(241,.8,.4,top=TEXT['next'])+[(FALL+.1,TEAR2+.05,dict(text=TEXT['votes_wolf']))]+said(6,TEAR2+.45,.85)),
]
# Where things move fast every frame is drawn; elsewhere one in two, held, like stop-motion.
FAST=dict(table=[(0,2.1)],nuit=[(.2,.95),(SWITCH-.05,SWITCH+.9)],mensonge=[(FLIP-.05,FLIP+.7)],gpt=[],vote=[(.25,.3+7*STONE+.35),(TEAR-.05,TEAR+.6)],aveu=[(0,.7),(FALL-.05,FALL+4*STONE+.35),(TEAR2-.05,TEAR2+.6)])
frames=[];start={};tick=0
for name,s,_,_ in SHOTS:
    start[name]=tick/FPS;n=round(s*FPS)
    for k in range(n):
        if k%2==0 or any(x<=k/FPS<=y for x,y in FAST[name]):frames.append((tick+k,name,k/FPS,k/max(1,n-1)))
    tick+=n
TICKS=tick;END=2.0
