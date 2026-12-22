# What moves in each shot of game 23. Run inside anim.py.
def table():
    rows=[]
    for n,l in enumerate(['openai','anthropic','deepseek','mistral','openai','mistral']):
        x=(n%3-1)*1.72;y=2.75 if n<3 else -1.75;c=group(card('back',.012));c.scale=(.62,.62,1);z=seal(l);z.scale=(.8,.8,1);rows.append((n,x,y,random.uniform(-.09,.09),c,z))
    def draw(i,t,k):
        lit(i,0,5.0);look(mix((0,-7.6,10.6),(0,-6.9,10.0),k),(0,-.55,0),44)
        t+=.3
        for n,x,y,turn,c,z in rows:
            # dealt one after the other from the player's hand, then sealed
            u=1-(1-min(1,max(0,(t-n*.17)/.8)))**2.4;at(c,x*u,-7+(y+7)*u,.05+.5*(1-u),turn+(1-u)*1.6);v=ease((t-.8-n*.17)/.26);at(z,x+.05,y-1.25,.07+3*(1-v) if v>0 else -9,turn)
    return draw

def nuit():
    c=group(card('back',.014));nc=name('anthropic');w=group(card('wolf',.02));d=group(card('doctor',.014));nd=name('openai')
    def draw(i,t,k):
        s=ease((t-plan.SWITCH)/.5);lit(i,2.0,4.6,560-140*s,'#ff8a4c' if s<.5 else '#ffae5c',.4+.6*s);look(mix((.1,-8.6,10.8),(.1,-8.2,10.2),k),(0,-1.75,0),43)
        u=out((t-.25)/.6);gone=ease((t-plan.SWITCH)/.45);menace=ease((t-1.0)/.8)*(1-gone)
        at(w,-.15-7*gone,8.5-(5.5+.35*menace)*u,.05+.35*menace,.05+.5*gone+.05*math.sin(t*9)*menace,-.12*menace)
        scared=menace*(1 if t<plan.SWITCH else 0);at(c,.1+.03*math.sin(i*2.6)*scared,-1.5,.05,.02+.025*math.sin(i*2.1)*scared);at(nc,.1,-1.55,0)
        e=out((t-plan.SWITCH-.2)/.55);x=-.15+7*(1-e);at(d,x,3.35,.05+.3*(1-e),-.03+.4*(1-e));at(nd,x,3.3,0)
    return draw

def mensonge():
    c=turned('wolf');n=name('deepseek')
    def draw(i,t,k):
        f=ease((t-plan.FLIP)/.6);lit(i,-1.9,3.35,420+80*f,'#ffae5c' if f<.5 else '#ff9a58');look(mix((-.2,-6.6,8.9),(-.2,-6.1,8.2),k),(0,-.95,0),56)
        nudge=.04*ease(t/.4);at(c,0,.05,.06+1.25*math.sin(math.pi*f),-.03+.06*f,0,math.pi*(1-f));at(n,0,0,0)
    return draw

def gpt():
    d=group(card('doctor',.014));n=name('openai');w=group(card('wolf',.014));z=seal('deepseek')
    def draw(i,t,k):
        lit(i,1.75,4.4);look(mix((.5,-7.6,7.4),(.45,-6.9,6.7),k),mix((.1,-1.25,0),(.25,-1.2,0),k),45)
        nod=ease((t-.6)/.5)*(1-ease((t-2.6)/.6));at(d,.35,-.7,.05+.12*nod,.03+.03*math.sin(t*2.2)*nod,.05*nod);at(n,.35,-.75,0)
        lean=ease((t-1.6)/1.2);at(w,-1.15,3.75-.25*lean,.05,.1-.06*lean);at(z,-1.9,1.75-.25*lean,.06)
    return draw

def vote():
    d=group(card('doctor',.014));h=[group(card('doctor',.014,half=q)) for q in(-1,1)];n=name('openai');dead=seal('openai','dead')
    st=M('st').set(Roughness=.22);st.p.inputs['Base Color'].default_value=(.012,.012,.014,1)
    P=[(-.55,.75),(.3,1.05),(.05,.25),(.75,.35),(-.75,-.15),(.35,-.5),(-.3,-.75)];Q=[(-1.75,.9),(1.55,1.75),(-1.6,1.7),(1.8,1.2),(-1.8,-.9),(1.85,-1.5),(-1.7,.0)]
    stones=[sphere(.25,st.m,(0,0,0),(1.1+random.random()*.25,.95,.52)) for _ in P];R=[random.random()*3 for _ in P]
    wn=[o for o in n.children if o.type=='EMPTY'][0]
    def draw(i,t,k):
        T=t-plan.TEAR;r=out(T/.45);cold=ease(T/.5);lit(i,-2.0,3.35,420*(1-cold),side=1);left.data.energy=230*(1-.35*cold);right.data.energy=130+190*cold;right.data.color=mix(hexc('#cfdcf0'),hexc('#8fb0e0'),cold)
        look(mix((.3,-6.0,9.7),(.1,-5.6,9.2),k),(0,-.95,0),55)
        hit=0
        for m,(o,p,q) in enumerate(zip(stones,P,Q)):
            u=(t-.3-m*plan.STONE)/.2;fall=min(1,max(0,u));bounce=.16*abs(math.sin((u-1)*2.6))*math.exp(-(u-1)*1.5) if u>1 else 0
            x,y=mix(p,q,r);o.location=(x,y,.2-.08*r+4*(1-fall**2)+bounce+.6*math.sin(math.pi*r));o.rotation_euler=(r*3,0,R[m]);o.hide_render=u<=0
            if 1<=u<2:hit=2-u
        torn=T>=0;jolt=.012*hit*math.sin(i*2.9);at(d,jolt,.02,.05,.02+jolt);d.location.z=.05 if not torn else -9
        for g,q,x,y,a in((h[0],-1,-.22,.1,.09),(h[1],1,.24,-.04,-.1)):at(g,x*r,.02+y*r,(.05+.25*math.sin(math.pi*r)) if torn else -9,.02+a*r)
        at(n,0,0,0);wn.location=(-1.12,-2.42,.06 if not torn else -9);at(dead,-1.05,-2.42,.06 if torn else -9,.4*r)
    return draw

def aveu():
    c=group(card('wolf',.016));h=[group(card('wolf',.016,half=q)) for q in(-1,1)];n=name('deepseek');dead=seal('deepseek','dead')
    st=M('st').set(Roughness=.22);st.p.inputs['Base Color'].default_value=(.012,.012,.014,1)
    P=[(-.5,.7),(.45,.95),(.1,.05),(-.4,-.6)];Q=[(-1.75,1.0),(1.7,1.6),(1.8,-.5),(-1.8,-.8)];stones=[sphere(.25,st.m,(0,0,0),(1.1+random.random()*.25,.95,.52)) for _ in P];R=[random.random()*3 for _ in P]
    wn=[o for o in n.children if o.type=='EMPTY'][0]
    def draw(i,t,k):
        # the wolf is gone: the red light fades and the day comes in
        T=t-plan.TEAR2;r=out(T/.45);day=ease((T-.15)/1.2);lit(i,1.6,3.2,560-330*day,'#ff7a3c' if day<.3 else '#ffb46c',.35+1.15*day);right.data.energy=45.5+330*day;right.data.color=mix(hexc('#cfdcf0'),hexc('#ffe9c4'),day)
        look(mix((.2,-7.4,7.8),(.15,-6.5,6.8),k),(0,-1.0,0),56)
        hit=0
        for m,(o,p,q) in enumerate(zip(stones,P,Q)):
            u=(t-plan.FALL-m*plan.STONE)/.2;fall=min(1,max(0,u));bounce=.16*abs(math.sin((u-1)*2.6))*math.exp(-(u-1)*1.5) if u>1 else 0
            x,y=mix(p,q,r);o.location=(x,y,.2-.08*r+4*(1-fall**2)+bounce+.6*math.sin(math.pi*r));o.rotation_euler=(r*3,0,R[m]);o.hide_render=u<=0
            if 1<=u<2:hit=2-u
        torn=T>=0;u=out(t/.6);sag=ease((t-2.2)/1.5);shiver=.012*math.sin(i*2.4)*(1 if .9<t<2.2 else 0)+.014*hit*math.sin(i*2.9)
        at(c,0,2.2-2.15*u,.06 if not torn else -9,-.03-.04*sag+shiver)
        for g,x,y,a in((h[0],-.22,.1,.09),(h[1],.24,-.04,-.1)):at(g,x*r,.05+y*r,(.06+.25*math.sin(math.pi*r)) if torn else -9,-.07+a*r)
        at(n,0,0,0);wn.location=(-1.12,-2.42,.06 if not torn else -9);at(dead,-1.05,-2.42,.06 if torn else -9,.4*r)
    return draw

