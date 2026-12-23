# What moves in each shot of game 25. Run inside anim.py.
COLS.update(gemini='#5b4aa0',other='#74304f')
def wax_of(n):return [o for o in n.children if o.type=='EMPTY'][0]
def other():
    """The other GPT: the same logo, a plum wax and "the other one" under its name."""
    n=put(card('name_gpt_2',.006,2.5,.64,.03),.12,-2.42,.05,.015);s=seal('openai','other');s.location=(-1.12,-2.42,.06);return group(n,s)
def halves(img):return [group(card(img,.012,half=q)) for q in(-1,1)]
def rip(h,x,y,r,s=1,turn=0,on=True):
    for g,dx,dy,a in((h[0],-.22,.1,.09),(h[1],.24,-.04,-.1)):at(g,x+dx*r*s,y+dy*r*s,(.06+.25*math.sin(math.pi*r)) if on else -9,turn+a*r)
def stones(n):return [(sphere(.25,st.m,(0,0,0),(1.1+random.random()*.25,.95,.52)),random.random()*3) for _ in range(n)]
def drop(t):
    f=min(1,max(0,t/.2));u=t/.2;return 4*(1-f**2)+(.16*abs(math.sin((u-1)*2.6))*math.exp(-(u-1)*1.5) if u>1 else 0)
def shake(t,p,i,k=.09):
    s=k*math.exp(-9*t) if t>0 else 0;return (p[0]+s*math.sin(i*5.1),p[1]+s*math.sin(i*6.7+1),p[2])
def small(*L,s=.74):
    for o in L:o.scale=(s,s,1)

def accroche():
    # the end of its story first: the Seer's card, and what the lie costs
    c=group(card('seer',.014));h=halves('seer');n=name('openai');dead=seal('openai','dead');wn=wax_of(n)
    def draw(i,t,k):
        T=t-plan.HIT;r=out(T/.45);cold=ease(T/.5);torn=T>=0;lit(i,-1.95,3.5,440-190*cold,'#ffbe78',1.15-.3*cold);right.data.energy=130+170*cold;right.data.color=mix(hexc('#cfdcf0'),hexc('#8fb0e0'),cold)
        look(shake(T,mix((.2,-7.1,9.0),(.05,-6.3,8.0),k),i),(.05,-1.15,0),53)
        at(c,0,.05,.06 if not torn else -9,-.02);rip(h,0,.05,r,1,-.02,torn);at(n,0,0,0);wn.location=(-1.12,-2.42,.06 if not torn else -9);at(dead,-1.05,-2.42,.06 if torn else -9,.4*r)
    return draw

def voyante():
    c=group(card('seer',.014));n=name('openai');g=group(card('back',.014));ng=name('gemini');small(g,ng,s=.8)
    glow=light('POINT',(0,3,1.6),(0,0,0),0,'#7fa8ff',.5)
    def draw(i,t,k):
        lit(i,-2.35,4.5,330,'#ff9f62',.55);look(mix((.1,-8.5,10.7),(.05,-7.9,10.0),k),(0,-1.45,0),45)
        u=out(t/.45);at(c,.05,-1.45-7*(1-u),.05,.02);at(n,.05,-1.5-7*(1-u),0)
        # the vision: a blue light, and in it Gemini's card
        v=ease((t-plan.SEE)/.5);x=.55;at(g,x,3.55,.05+1.6*(1-v) if v>0 else -9,-.05,0,.5*(1-v));at(ng,x,3.5,0 if v>.95 else -9);glow.location=(x,3.2,2.3);glow.data.energy=430*v*flicker(i*.4)
    return draw

def flair():
    m=group(card('back',.014));nm=name('mistral');a,b=group(card('seer',.014)),group(card('back',.014));na,nb=name('openai'),other();small(m,nm,s=.74);small(a,b,na,nb)
    def draw(i,t,k):
        lit(i,-2.5,4.6,450,'#ffb46c',.95);look(mix((0,-7.9,10.5),(0,-7.4,9.9),k),(0,.05,0),46)
        u=out(t/.45);sniff=ease((t-plan.TWO-.5)/.4);s=math.sin((t-plan.TWO-.5)*2.4)*sniff
        at(m,0,3.75+7*(1-u),.05,.05*s);at(nm,.0,3.7+7*(1-u),0)
        for o,nn,x,d in((a,na,-1.17,0),(b,nb,1.17,.12)):
            v=out((t-plan.TWO-d)/.5);at(o,x,-.75-8*(1-v),.05,(.03 if x<0 else -.02)+.3*(1-v));at(nn,x,-.8-8*(1-v),0)
    return draw

def double():
    # a cold light and a card that keeps to itself: a thought. Then it steps into the warm light: the words
    c=group(card('seer',.014));n=name('openai')
    def draw(i,t,k):
        w=ease((t-plan.SAY+.35)/.4);u=out(t/.4);early=1-ease((t-plan.THINK+.3)/.3)
        warm_=max(w,early);lit(i,-1.95,3.6,60+380*warm_,'#ffbe78',.2+.9*warm_);right.data.energy=300-190*warm_;right.data.color=mix(hexc('#7fa4e8'),hexc('#cfdcf0'),warm_)
        look(mix((.25,-7.6,9.7),(.05,-6.4,8.1),ease(t/(plan.SAY+.4))),(.05,-1.2,0),53)
        talk=w*ease((t-plan.SAY)/.2);h=talk*abs(math.sin((t-plan.SAY)*4.6))*.12;hide=(1-early)*(1-w)
        at(c,.0,.05-7*(1-u)+.12*hide,.06+h,-.02+.025*math.sin(t*5.5)*talk-.05*hide,-.4*h);at(n,0,-7*(1-u),0)
    return draw

def question():
    g=group(card('back',.014));n=name('gemini');c=group(card('seer',.014));z=seal('openai')
    def draw(i,t,k):
        lit(i,1.85,4.6,440,'#ffa765',.95);look(mix((.5,-7.7,7.9),(.4,-6.9,7.0),k),mix((.1,-1.7,0),(.15,-1.7,0),k),44)
        u=out(t/.45);lean=ease((t-.4)/1.2);at(g,.35,-.7-7*(1-u)+.28*lean,.05,.03+.04*lean);at(n,.35,-.75-7*(1-u),0)
        # it is asked in front of everyone: it backs away
        j=.02*lean*math.sin(i*2.7);at(c,-1.2-.1*lean+j,3.75+.3*lean,.05,.1+.08*lean+j);at(z,-1.95-.1*lean+j,1.75+.3*lean,.06)
    return draw

def vote():
    a,b=group(card('seer',.014)),group(card('back',.014));h=halves('seer');na,nb=name('openai'),other();dead=seal('openai','dead');S_=stones(7);wn=wax_of(na);small(a,b,na,nb,dead,*h)
    # six for GPT (the mayor's counts double), one for the other
    L=[(0,-.55,1.0),(0,.5,.85),(1,-.1,.3),(0,-.05,.2),(0,-.6,-.35),(0,.55,-.4),(0,.0,-1.0)];Q=[(-1.0,1.7),(1.0,1.5),None,(-1.15,.3),(-1.1,-.7),(1.05,-.6),(.1,-1.9)]
    def draw(i,t,k):
        T=t-plan.TEAR-.25;r=out(T/.45);cold=ease(T/.5);torn=T>=0;lit(i,0,4.8,450-150*cold,'#ffae5c',1-.3*cold);look(shake(T,mix((0,-7.5,10.1),(-.2,-7.0,9.5),k),i,.06),(0,.05,0),48)
        at(a,-1.17,.6,.05 if not torn else -9,.03);rip(h,-1.17,.6,r,.74,.03,torn);at(na,-1.17,.55,0);wn.location=(-1.12,-2.42,.06 if not torn else -9);at(dead,-2.0,-1.24,.06 if torn else -9,.4*r)
        at(b,1.17,.6,.05,-.02);at(nb,1.17,.55,0)
        for j,((o,q),(side,x,y)) in enumerate(zip(S_,L)):
            if side==0:x,y=mix((x,y),Q[j],r)
            u=t-plan.FALL-j*plan.STONE;o.location=((1.17 if side else -1.17)+x*.8,.6+y*.95,.18+drop(u)+(.5*math.sin(math.pi*r) if side==0 else 0));o.rotation_euler=(0,0,q);o.scale=(.8,.8,.8);o.hide_render=u<=0
    return draw

def loup():
    c=turned('wolf');h=halves('wolf');n=other();dead=seal('openai','dead');wn=wax_of(n);S_=stones(4);m,_=stones(1)[0]
    P=[(-.55,.8),(.5,1.0),(.05,.1),(-.4,-.7)];Q=[(-1.75,1.0),(1.7,1.6),(1.8,-.5),(-1.8,-.8)]
    def draw(i,t,k):
        f=ease((t-plan.FLIP)/.55);T=t-plan.LAST;r=out(T/.45);day=ease((t-plan.BALLS+.2)/.6);torn=T>=0;lit(i,-1.9,3.6,400+150*f-190*day,'#ff7a3c' if day<.4 and f>.5 else '#ffb46c',1-.4*f+.6*day)
        look(shake(T,mix((-.1,-7.4,9.4),(0,-6.3,8.0),k),i,.07),(0,-1.1,0),53)
        at(c,0,.05,.06+1.25*math.sin(math.pi*f) if not torn else -9,-.02,0,math.pi*(1-f));rip(h,0,.05,r,1,-.02,torn);at(n,0,0,0);wn.location=(-1.12,-2.42,.06 if not torn else -9);at(dead,-1.05,-2.42,.06 if torn else -9,.4*r)
        # Mistral's stone was almost on it: it comes, stops above the card, and goes to the side of GPT
        v=ease((t-plan.TURN)/.45);w=ease((t-plan.TURN-1.0)/.45);m.location=(mix((3.6,),(.35,),v)[0]-4.6*w,.55-.2*w,1.15+.05*math.sin(t*5));m.hide_render=v<=0 or w>=1
        for j,(o,q) in enumerate(S_):
            x,y=mix(P[j],Q[j],r);u=t-plan.BALLS-j*plan.STONE;o.location=(x,.05+y,.2+drop(u)+.5*math.sin(math.pi*r));o.rotation_euler=(r*3,0,q);o.hide_render=u<=0
    return draw
