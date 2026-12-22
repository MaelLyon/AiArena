# What moves in each shot of game 19. Run inside anim.py.
COLS.update(gemini='#5b4aa0',new='#74304f')
LOGO=dict(gpt_old='openai',gpt_new='openai')
def who(k):
    """The two ChatGPT: the same logo, their own wax (green, plum) and their own name."""
    n=put(card('name_'+k,.006,2.5,.64,.03),.12,-2.42,.05,.015);s=seal('openai','openai' if k=='gpt_old' else 'new');s.location=(-1.12,-2.42,.06);return group(n,s)
def wax_of(n):return [o for o in n.children if o.type=='EMPTY'][0]
shaft=wood('shaft','#4a2f18','#8a5f34','#b98a55',grain=(9,9,.6),rough=.5,scale=2)
iron=M('iron').set(Metallic=.9,Roughness=.35);iron.p.inputs['Base Color'].default_value=(.32,.33,.35,1)
quill=M('quill').set(Roughness=.8);quill.p.inputs['Base Color'].default_value=(*hexc('#6f8a4e'),1)
def arrow():
    """The Hunter's: its origin is its point, the rest goes up."""
    p=[obj(lathe([(0,.3),(.052,.3),(.052,3.6),(0,3.6)],16),shaft),obj(lathe([(0,-.12),(.13,.36),(.05,.42),(0,.42)],16),iron.m)]
    for k in range(3):
        me=bpy.data.meshes.new('q');me.from_pydata([(.04,0,2.7),(.34,0,2.95),(.34,0,3.62),(.04,0,3.45)],[],[(0,1,2,3)]);o=obj(me,quill.m,(0,0,0),(0,0,k*2.094),smooth=False);o.modifiers.new('s','SOLIDIFY').thickness=.02;p.append(o)
    return group(*p)
def nail(o,x,y,t,z=.08,lean=(.5,-.62),speed=11):
    """It comes along its own line, stops dead at t=0 and trembles."""
    far=max(0,-t/.2)*speed;T=max(0,t);w=.09*math.exp(-9*T)*math.sin(T*70) if t>0 else 0
    v=Vector((0,0,1));from_=Euler3(lean[0]+w,lean[1]+w*.6);v.rotate(from_);at(o,x+v.x*far,y+v.y*far,z+v.z*far,0,from_.x,from_.y);return T
from mathutils import Euler
def Euler3(a,b):return Euler((a,b,0))
def shake(t,p,q,i,k=.09):
    s=k*math.exp(-9*t) if t>0 else 0;return (p[0]+s*math.sin(i*5.1),p[1]+s*math.sin(i*6.7+1),p[2]),q
def stones(n):return [(sphere(.25,st.m,(0,0,0),(1.1+random.random()*.25,.95,.52)),random.random()*3) for _ in range(n)]
def drop(t):
    f=min(1,max(0,t/.2));u=t/.2;return 4*(1-f**2)+(.16*abs(math.sin((u-1)*2.6))*math.exp(-(u-1)*1.5) if u>1 else 0)
def halves(img):return [group(card(img,.012,half=q)) for q in(-1,1)]
def rip(h,x,y,r,s=1,turn=0,on=True):
    for g,dx,dy,a in((h[0],-.22,.1,.09),(h[1],.24,-.04,-.1)):at(g,x+dx*r*s,y+dy*r*s,(.06+.25*math.sin(math.pi*r)) if on else -9,turn+a*r)

def duel():
    # the first picture: two ChatGPT, and an arrow already on its way
    a,b=group(card('back',.014)),group(card('back',.014));na,nb=who('gpt_old'),who('gpt_new');ar=arrow()
    for o in(a,b,na,nb):o.scale=(.74,.74,1)
    def draw(i,t,k):
        T=t-plan.HIT1;lit(i,-.1,4.6,460-60*ease(T/.5));look(*shake(T,mix((0,-7.6,9.9),(.55,-6.6,8.8),ease(t/2.6)),mix((0,.0,0),(.5,-.05,0),ease(t/2.6)),i,.13),48)
        j=math.exp(-7*T) if T>0 else 0
        at(a,-1.17,.6,.05,.04);at(na,-1.17,.55,0);at(b,1.17,.6-.08*j,.05,-.03-.07*j);at(nb,1.17,.55,0);nail(ar,1.25,.75,T,speed=3.6)
    return draw

def chasseur():
    c=turned('hunter');n=who('gpt_old')
    def draw(i,t,k):
        f=ease((t-plan.SHOW)/.55);lit(i,-1.95,3.5,420,'#ffbe78',1.15);look(mix((.2,-7.0,8.9),(.05,-6.3,8.0),k),(.05,-1.15,0),53)
        cry=ease((t-plan.SAY)/.3);h=cry*abs(math.sin((t-plan.SAY)*5))*.14
        at(c,0,.05,.06+1.25*math.sin(math.pi*f)+h,-.02+.03*math.sin(t*6)*cry,-.4*h,math.pi*(1-f));at(n,0,0,0)
    return draw

def defi():
    b=group(card('back',.014));n=who('gpt_new');h=group(card('hunter',.014));z=seal('openai')
    def draw(i,t,k):
        ask=ease((t-plan.PUSH)/.3)*(1-ease((t-plan.WHO+.2)/.3));mute=ease((t-plan.WHO)/.5)
        lit(i,1.85,4.5,430,'#ffa765',.95);look(mix((.5,-7.7,7.9),(.4,-7.0,7.1),k),mix((.1,-1.75,0),(.15,-1.75,0),k),44)
        u=out(t/.45);p=ask*abs(math.sin((t-plan.PUSH)*4.6))*.16;at(b,.35,-.7-7*(1-u)+.25*ask,.05+p,.03+.035*math.sin(t*5.5)*ask,-.5*p);at(n,.35,-.75-7*(1-u),0)
        # the Hunter's card backs away when it has no answer
        at(h,-1.2-.1*mute,3.75+.3*mute+.05*ask,.05,.1+.1*mute+.012*math.sin(i*2.7)*mute);at(z,-1.95-.1*mute,1.75+.3*mute,.06)
    return draw

def vote():
    a,b=group(card('hunter',.014)),group(card('back',.014));h=halves('hunter');na,nb=who('gpt_old'),who('gpt_new');dead=seal('openai','dead');S_=stones(11);wn=wax_of(na)
    for o in(a,b,na,nb,dead,*h):o.scale=(.74,.74,1)
    L=[(-.55,1.0),(.5,.85),(-.05,.2),(-.6,-.35),(.55,-.4),(.0,-1.0)];Q=[(-1.0,1.7),(1.0,1.5),(-1.15,.3),(-1.1,-.7),(1.05,-.6),(.1,-1.9)]
    def draw(i,t,k):
        T=t-plan.TEAR;r=out(T/.45);cold=ease(T/.5);lit(i,0,4.8,450-150*cold,'#ffae5c',1-.3*cold);look(*shake(T,mix((0,-7.5,10.1),(-.2,-7.0,9.5),k),(0,.05,0),i,.06),48);torn=T>=0
        at(a,-1.17,.6,.05 if not torn else -9,.03);rip(h,-1.17,.6,r,.74,.03,torn);at(na,-1.17,.55,0);wn.location=(-1.12,-2.42,.06 if not torn else -9);at(dead,-2.0,-1.24,.06 if torn else -9,.4*r)
        at(b,1.17,.6,.05,-.02);at(nb,1.17,.55,0)
        # one each in turn, and the eleventh is the Hunter's: six to five
        for j,(o,q) in enumerate(S_):
            left_=j%2==0;x,y=L[j//2];x,y=mix((x,y),Q[j//2],r) if left_ else (x,y);u=t-plan.FALL-j*plan.STONE
            o.location=((-1.17 if left_ else 1.17)+x*.8,.6+y*.95,.18+drop(u)+(.5*math.sin(math.pi*r) if left_ else 0));o.rotation_euler=(0,0,q);o.scale=(.8,.8,.8);o.hide_render=u<=0
    return draw

def tir():
    h=halves('hunter');n=who('gpt_old');wax_of(n).location=(0,0,-9);dead=seal('openai','dead');ar=arrow()
    def draw(i,t,k):
        lit(i,-2.0,3.6,150,'#ff9a58',.75);right.data.energy=300;right.data.color=hexc('#8fb0e0');look(mix((.3,-6.9,8.9),(.1,-6.2,8.0),k),(0,-1.1,0),54)
        rip(h,0,.02,1,1,.02);at(n,0,0,0);at(dead,-1.05,-2.42,.06,.4)
        # the arrow lies across the torn card, rises, aims, and is gone
        up=ease((t-plan.LAST-.2)/.9);aim=ease((t-plan.THINK-plan.e*.62)/.7);go=max(0,t-plan.SHOT);back=.45*ease((t-plan.SHOT+.35)/.33)*(go==0)
        x=1.75-back+60*go;at(ar,x,.35+.25*aim+go*14,.2+.75*up+.03*math.sin(t*3),.25*(1-aim)+.06*aim,0,-math.pi/2)
    return draw

def loup():
    c=turned('wolf');n=who('gpt_new');dead=seal('openai','dead');ar=arrow();wn=wax_of(n)
    def draw(i,t,k):
        f=ease((t-plan.FLIP)/.55);T=t-plan.PIN;lit(i,-1.9,3.6,380+170*f,'#ffae5c' if f<.5 else '#ff7a3c',1-.35*f);look(*shake(T,mix((-.1,-7.0,8.9),(0,-6.3,8.0),k),(0,-1.1,0),i,.13),54)
        fear=.02*math.sin(i*2.6)*(f==0);j=math.exp(-8*T) if T>0 else 0
        at(c,fear,.05-.06*j,.06+1.25*math.sin(math.pi*f),-.02+fear-.05*j,0,math.pi*(1-f));at(n,0,0,0);nail(ar,.15,.55,T)
        wn.location=(-1.12,-2.42,.06 if T<.1 else -9);at(dead,-1.12,-2.42,.06 if T>=.1 else -9)
    return draw

def avis():
    # Gemini to the new ChatGPT, by night; then its vote, by day
    a,b=group(card('wolf',.014)),group(card('wolf',.014));na=name('gemini');sb=who('gpt_new');h=group(card('hunter',.014));nh=who('gpt_old');s,_=stones(1)[0]
    for o in(a,b,na,sb):o.scale=(.74,.74,1)
    for o in(h,nh):o.scale=(.8,.8,1)
    def draw(i,t,k):
        day=ease((t-plan.ANYWAY)/.5);talk=ease((t-plan.WARN)/.4)*(1-day);u=out(t/.5);lit(i,0,5.0+2.6*day,520+60*day,'#ff8a4c' if day<.5 else '#ffb46c',.4+.7*day)
        look(mix((0,-7.5,10.1),(0,-7.0,9.6),k),(0,.05-.35*day,0),48)
        up=3.25*day;at(a,-1.17+.12*talk,.6+7*(1-u)+up,.05+.1*talk*abs(math.sin((t-plan.WARN)*4)),.03-.09*talk);at(na,-1.17,.55+7*(1-u)+up,0)
        at(b,1.17,.6+7.3*(1-u)+up,.05,-.02+.05*talk);at(sb,1.17,.55+7.3*(1-u)+up,0)
        v=out((t-plan.ANYWAY-.05)/.5);at(h,0,-.0-9*(1-v),.09,.02+.4*(1-v));at(nh,0,-.07-9*(1-v),.04)
        T=t-plan.BALL+.2;s.location=(.1,.25,.24+drop(T));s.hide_render=T<=0
    return draw

def boucle():
    # the pack: the new ChatGPT with its arrow, then the two others
    c=group(card('wolf',.014));n=who('gpt_new');dead=seal('openai','dead');wax_of(n).location=(0,0,-9);ar=arrow();W=[]
    for l,x in(('gemini',-1.25),('anthropic',1.25)):
        g=group(card('wolf',.014));h=halves('wolf');z=seal(l);d=seal(l,'dead')
        for o in(g,z,d,*h):o.scale=(.62,.62,1)
        W.append((g,h,z,d,x))
    def draw(i,t,k):
        day=ease((t-plan.TEARS)/.8);lit(i,0,6.2,520-120*day,'#ff7a3c' if day<.4 else '#ffb46c',.5+.6*day);look(mix((0,-7.9,10.3),(.25,-7.0,9.2),ease(k)),mix((0,.1,0),(.1,-.65,0),ease(k)),48)
        for m,(g,h,z,d,x) in enumerate(W):
            T=t-plan.TEARS-m*.18;torn=T>=0;at(g,x,3.4,.05 if not torn else -9,-.06*x);rip(h,x,3.4,out(T/.4),.62,-.06*x,torn);at(z,x-.6,2.15,.08 if not torn else -9);at(d,x-.6,2.15,.08 if torn else -9)
        for o in(c,n,dead):o.scale=(.8,.8,1)
        at(c,0,-.3,.07,-.02);at(n,0,-.38,.03);at(dead,-.9,-2.32,.09);nail(ar,.12,.1,9)
    return draw
