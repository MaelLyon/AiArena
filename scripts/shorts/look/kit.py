"""Ready-made gestures for a story: run by plan.py before stories/<story>_plan.py, which then only says who is on the table,
who speaks and what happens to the cards. Times, fast parts, noises and subtitles follow. kit_draw.py draws it.
A shot: s=Shot('name','two'); s.card('a','wolf','deepseek'); v=s.say(1); s.tear('a',v('killed')) - v('word') is when the word is said."""
import re,difflib
KIT=[]
try:WORDS=json.load(open(os.path.join(VOICES,STORY,f'words-{LANG}.json'),encoding='utf8'))
except FileNotFoundError:WORDS={}
flat=lambda t:re.sub(r"[^\w' ]",'',re.sub(r'<[^>]+>','',t).replace('-',' ').replace('…',' ').replace('’',"'")).lower().split()
def starts(i):
    """When each word written in a line is said (share of the voice), from what the recogniser heard."""
    text=[w for part in LINES[str(i)] for w in flat(part if isinstance(part,str) else part[0])];heard=[(flat(w)[0],f) for w,f in WORDS.get(str(i),[]) if flat(w)]
    n=len(text);known={0:0.0};m=difflib.SequenceMatcher(None,text,[w for w,_ in heard],False)
    for a,b,k in m.get_matching_blocks():
        for j in range(k):known[a+j]=heard[b+j][1]
    known[0]=0.0;known[n]=1.0;out=[];ks=sorted(known)
    for j in range(n):
        lo=max(k for k in ks if k<=j);hi=min(k for k in ks if k>=j);out.append(known[lo] if lo==hi else known[lo]+(known[hi]-known[lo])*(j-lo)/(hi-lo))
    return text,out
def cut(i):
    """The parts of a line with the moment each one ends; a story can also write the moments itself."""
    parts=LINES[str(i)]
    if not isinstance(parts[0],str):return parts
    _,f=starts(i);f=f+[1.0];n=0;out=[]
    for p in parts:n+=len(flat(p));out.append([p,f[min(n,len(f)-1)]])
    out[-1][1]=1;return out
# an alias written with a space before its bracket is another way of writing the same name: the space is not shown
for _i in LINES:LINES[_i]=[(x[0].replace(' ]',']'),x[1]) for x in cut(_i)]
class Said:
    def __init__(s,i,t):s.i,s.t,s.d=str(i),t,dur(i);s.end=t+s.d;s.text,s.f=starts(i)
    def __call__(s,w,late=0):
        """When a word (or its nth time: 'wolf#2'), or a share of the voice, is said."""
        if not isinstance(w,str):return s.t+w*s.d+late
        w,_,n=w.partition('#');q=flat(w);hits=[j for j in range(len(s.text)) if s.text[j:j+len(q)]==q]
        assert hits,(s.i,w,s.text);return s.t+s.f[hits[int(n or 1)-1]]*s.d+late
VIEWS=dict(one=[(0,.05,1)],two=[(-1.17,.6,.74),(1.17,.6,.74)],duo=[(.35,-1.2,.92),(-.95,2.75,.74)],oud=[(-.35,-1.2,.92),(1.0,2.75,.74)],
 tri=[(0,2.7,.76),(-1.12,-1.15,.62),(1.12,-1.15,.62)],irt=[(-1.15,2.75,.66),(1.15,2.75,.66),(0,-1.05,.76)],row=[(-1.42,.55,.58),(0,.55,.58),(1.42,.55,.58)],
 four=[(-1.12,2.5,.62),(1.12,2.5,.62),(-1.12,-1.0,.62),(1.12,-1.0,.62)],six=[(x,y,.56) for y in(2.45,-1.0) for x in(-1.55,0,1.55)],
 eight=[(x,y,.52) for y in(3.35,.75,-1.85) for x in(-1.5,0,1.5)][:8],twelve=[(x,y,.38) for y in(3.05,.85,-1.35) for x in(-1.68,-.56,.56,1.68)],note=[(0,.2,1)])
class Shot:
    def __init__(s,name,view='one',mood='day',lead=.08,tail=.35,drone=None):
        s.name,s.view,s.mood,s.lead,s.tail,s.drone='sh_'+name,view,mood,lead,tail,drone;s.cards={};s.voices=[];s.subs=[];s.fast=[];s.fx=[];s.medals=[];s.moods=[(0,mood)];s.foc=[];s.hits=[];s.pours=[];s.arrows=[];s.length=None;s.now=lead;KIT.append(s)
    def card(s,id,face='back',who=None,x=None,y=None,size=None,turn=None,tag='name',col=None,down=False,enter=None,at=0,torn=False,heart=False,stones=0,note=None):
        """face: its card (what it really is), down: its back shows until flip(). who: the AI, as a name (tag='name'), a seal only, or None.
        enter: the side it comes from (down, up, left, right) and at: when."""
        px,py,ps=(VIEWS[s.view]+[(0,0,1)]*12)[len(s.cards)] if len(s.cards)<len(VIEWS[s.view]) else (0,0,1)
        c=dict(face=face,who=who,x=px if x is None else x,y=py if y is None else y,s=size or ps,turn=((-.03,.03,-.02,.025)[len(s.cards)%4] if turn is None else turn),tag=tag if who else None,col=col,down=down,moves=[],flips=[],tear=0 if torn else None,was_torn=torn,talk=[],fear=[],stones=[],hearts=[-9] if heart else [],note=note)
        s.cards[id]=c
        if stones:c['stones']+=[-9]*stones
        if enter:s.come(id,at,enter)
        return c
    def quick(s,a,b):s.fast.append((a,b))
    def noise(s,t,kind,g=1):
        if t>-1:s.fx.append((max(0,t),kind,g))
    def come(s,id,t=0,side='down',d=.45,tap=True):
        dx,dy={'down':(0,-8),'up':(0,8),'left':(-6.5,0),'right':(6.5,0)}[side];s.cards[id]['moves'].append(dict(t=t,d=d,kind='come',dx=dx,dy=dy));s.quick(t,t+d+.05);s.noise(t,'long',.9)
        if tap:s.noise(t+d-.03,'tap',.8)
    def go(s,id,t,side='up',d=.6):
        dx,dy={'down':(0,-9),'up':(0,9),'left':(-7,1),'right':(7,1)}[side];s.move(id,t,dx=dx,dy=dy,d=d)
    def move(s,id,t,x=None,y=None,dx=0,dy=0,turn=None,d=.55,hop=0,quiet=False):
        s.cards[id]['moves'].append(dict(t=t,d=d,kind='move',x=x,y=y,dx=dx,dy=dy,turn=turn,hop=hop));s.quick(t,t+d+.05)
        if not quiet:s.noise(t,'long',.8)
    def flip(s,id,t,loud=True):
        s.cards[id]['flips'].append(t);s.quick(t-.35,t+.62);s.noise(t,'long',1.1);s.noise(t+.5,'tap',1.4)
        if loud:s.noise(t+.5,'boom',1.2)
    def tear(s,id,t):
        s.cards[id]['tear']=t;s.quick(t-.05,t+.55);s.noise(t,'tear',1.1);s.noise(t+.05,'boom',1.2);s.hits.append((t,.09))
    def stones(s,id,t,n,step=.13):
        s.cards[id]['stones']+=[t+k*step for k in range(n)];s.quick(t,t+n*step+.25)
        for k in range(n):s.noise(t+.2+k*step,'stone',1)
        return t+n*step+.2
    def medal(s,id,t=None):
        """The mayor's medal: there from the start (no time), or landing on a card at a time, from the card that had it or from above."""
        s.medals.append((-9 if t is None else t,id))
        if t is not None:s.quick(t-.55,t+.1);s.noise(t-.45,'long',.8);s.noise(t,'coin',1.3);s.noise(t,'tap',1);s.hits.append((t,.03))
    def heart(s,id,t):s.cards[id]['hearts'].append(t);s.quick(t,t+.35);s.noise(t+.25,'seal',1.2)
    def fear(s,id,a,b=99,k=1):s.cards[id]['fear'].append((a,b,k))
    def light(s,t,mood):s.moods.append((t,mood))
    def focus(s,id,t,zoom=1.12,d=.8,pull=.45):s.foc.append((t,d,id,zoom,pull))
    def pour(s,id,t,kind='poison',d=1.3):
        """The Witch's bottle, over a card."""
        s.pours.append((t,d,id,kind));s.quick(t,t+d+.1);s.noise(t,'long',.7);s.noise(t+.62,'drop',1);s.noise(t+.85,'drop',1)
    def arrow(s,id,t):s.arrows.append((t,id));s.quick(t-.3,t+.45);s.noise(t-.25,'bow',1.1);s.noise(t,'hit',1.4);s.noise(t,'boom',1.2);s.hits.append((t,.13))
    def beat(s,d):s.now+=d;return s.now
    def say(s,i,by=None,gap=.25,label=None,thought=False,talk=True,late=None):
        """A voice after the one before it (gap), said by a card (it moves) or by the storyteller."""
        t=s.now+(gap if s.voices else 0);v=Said(i,t);s.voices.append((t,i));s.subs.append((v,label,thought,late));s.now=v.end
        if by and talk and not thought:s.cards[by]['talk'].append((t,v.end))
        return v
    def close(s):
        s.length=s.length or s.now+s.tail;l=[]
        for n,(v,label,thought,late) in enumerate(s.subs):
            nxt=s.subs[n+1][0].t if n+1<len(s.subs) else s.length;more=dict(thought=1) if thought else {}
            if label:more['label']=TEXT.get(label,label)
            l+=said(v.i,v.t,min(.6,max(-.1,nxt-v.end-.085)) if late is None else late,**more)
        return (s.name,s.length,s.voices,l)
DRONES=[65.4,73.4,69.3,61.7,82.4,65.4,55,73.4]
def finish():
    KIT[-1].tail+=.8;g=globals();   # time to take in the last words before the picture fades
    g['SHOTS']=[s.close() for s in KIT];g['FAST']={s.name:s.fast for s in KIT};g['FX']=[(s.name,t,k,v) for s in KIT for t,k,v in s.fx if t<s.length]
    g['CELLO']=[(s.name,0,s.drone or DRONES[n%8],0,.045 if s.mood in('night','cold') else .036) for n,s in enumerate(KIT)];g['THOUGHTS']=[int(v.i) if v.i.isdigit() else v.i for s in KIT for v,_,th,_ in s.subs if th]
