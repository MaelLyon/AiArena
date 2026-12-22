# What moves in each shot of game 22. Run inside anim.py.
COLS.update(gemini='#5b4aa0')
gold=M('gold').set(Metallic=.55,Roughness=.3);gold.p.inputs['Base Color'].default_value=(*hexc('#f0bd4a'),1)
def medal():
    """The mayor's medal: a gold coin with a star, on whatever its owner is."""
    c=obj(lathe(curve([(0,.05),(.3,.05),(.34,.1),(.41,.1),(.44,.05),(.42,0),(0,0)],4),72),gold.m)
    d=decal('star.png',.5,(0,0,.062),(0,0,0),'#5a2d0c',.5);return group(c,d)
def dark_stones(n):
    st=M('st').set(Roughness=.22);st.p.inputs['Base Color'].default_value=(.012,.012,.014,1)
    return [(sphere(.25,st.m,(0,0,0),(1.1+random.random()*.25,.95,.52)),random.random()*3) for _ in range(n)]
def drop(t,at_,step,m):
    u=(t-at_-m*step)/.2;f=min(1,max(0,u));return u,4*(1-f**2)+(.16*abs(math.sin((u-1)*2.6))*math.exp(-(u-1)*1.5) if u>1 else 0)

def table():
    rows=[]
    for n,l in enumerate(['mistral','deepseek','mistral','anthropic','mistral','gemini']):
        x=(n%3-1)*1.72;y=2.75 if n<3 else -1.75;c=group(card('back',.012));c.scale=(.62,.62,1);z=seal(l);z.scale=(.8,.8,1);rows.append((n,x,y,random.uniform(-.09,.09),c,z))
    md=medal()
    def draw(i,t,k):
        lit(i,0,5.0);look(mix((0,-7.6,10.6),(0,-6.7,9.7),k),(0,mix((-.55,),(-.2,),k)[0],0),44);T=t+.3
        for n,x,y,turn,c,z in rows:
            u=1-(1-min(1,max(0,(T-n*.17)/.8)))**2.4;at(c,x*u,-7+(y+7)*u,.05+.5*(1-u),turn+(1-u)*1.6);v=ease((T-.8-n*.17)/.26);at(z,x+.05,y-1.25,.07+3*(1-v) if v>0 else -9,turn)
        v=(t-plan.MEDAL+.35)/.35;f=min(1,max(0,v));at(md,0,2.95,.1+4*(1-f**2) if v>0 else -9,2.5*(1-f),1.2*(1-f))
    return draw

def complot():
    a=group(card('wolf',.014));b=group(card('wolf',.014));sa,sb=seal('deepseek'),seal('gemini');md=medal();v=group(card('back',.014));nv=name('mistral')
    for o in(a,b):o.scale=(.78,.78,1)
    def draw(i,t,k):
        talk=ease((t-plan.n2-.6)/.6);lit(i,.1,5.6,520,'#ff8a4c',.4);look(mix((.1,-8.6,10.8),(.1,-8.0,10.0),k),(0,-1.55,0),43)
        u=out(t/.55);lean=.14*talk
        at(a,-1.12+lean,7.5-4.4*u,.05+.12*talk,.08-.1*talk);at(sa,-1.6+lean,7.5-6.0*u,.09+.12*talk);at(md,-.72+lean,7.5-3.25*u,.09+.14*talk,.2)
        at(b,1.12-lean,7.7-4.6*u,.05,-.07+.09*talk);at(sb,1.55-lean,7.7-6.2*u,.09)
        w=out((t-plan.SLIDE)/.6);y=-9+7.5*w;fear=talk*.022*math.sin(i*2.3);at(v,.1+fear,y,.05,.02+fear+.5*(1-w));at(nv,.1,y-.05,0)
    return draw

def jour():
    c=group(card('back',.014));n=name('mistral');torn=[group(card('back',.012,half=q)) for q in(-1,1)]
    for o in torn:o.scale=(.6,.6,1)
    def draw(i,t,k):
        # the torn card of the dead player whose clue it is, that Mistral's leans to
        for g,x,y,a in((torn[0],1.12,3.28,.2),(torn[1],1.42,3.2,-.06)):at(g,x,y,.05,a)
        seek=.09*ease((t-plan.n3*.45)/.6)*(1-ease((t-plan.n3-.6)/.4))
        cry=ease((t-plan.n3-.75)/.3);lit(i,-1.9,3.5,330,'#ffc07a',1.25);look(mix((-.1,-6.9,9.2),(0,-6.2,8.4),k),(.05,-.75,0),50)
        u=out(t/.45);h=cry*abs(math.sin(t*5.2))*.2;at(c,seek,-6*(1-u)+.05+seek*2,.06+h,-.03+.035*math.sin(t*7.5)*cry+.4*(1-u)-seek*.8,-.5*h);at(n,0,-6*(1-u),0)
    return draw

def appel():
    d=group(card('wolf',.014));n=name('deepseek');md=medal();e=group(card('back',.014));z=seal('anthropic')
    def draw(i,t,k):
        lit(i,1.75,4.4,440,'#ff9a58',.8);look(mix((.5,-7.6,7.4),(.4,-6.8,6.6),k),mix((.1,-1.25,0),(.2,-1.2,0),k),45)
        tilt=.05*ease((t-.5)/.5);at(d,.35,-.7,.05+1.95*tilt,.03+.03*math.sin(t*2.1),tilt);at(n,.35,-.75,0);at(md,1.28,.78,.17+2.1*tilt,.2+.02*math.sin(t*2.1))
        # Claude's card is won over: it comes closer
        u=ease((t-.6)/1.0);x=-3.3+2.15*u;at(e,x,3.75-.3*u,.05,.25-.17*u);at(z,x-.75,1.75-.3*u,.06)
    return draw

def egalite():
    m=group(card('back',.014));d=group(card('wolf',.014));nm,nd=name('mistral'),name('deepseek');md=medal();S_=dark_stones(8)
    for o in(m,d,nm,nd):o.scale=(.74,.74,1)
    L=[(-.45,.75),(.35,.3),(-.35,-.35),(.4,-.75)]
    def draw(i,t,k):
        T=t-plan.LAND;fall=ease((T+.55)/.5);lit(i,0,5.3,440-120*ease(T/.6),'#ffae5c' if T<0 else '#ff7a3c',1-.45*ease(T/.6))
        f=ease((t-plan.DECIDE)/1.2);look(mix((0,-7.1,10.8),(0,-6.8,10.3),f),(0,.5,0),51)
        hit=1.0-min(1,max(0,T)/.25) if T>=0 else 0
        at(m,-1.17,.6-.03*hit,.05,.03+.03*hit*math.sin(i*2.9));at(nm,-1.17,.55,0);at(d,1.17,.6,.05,-.02);at(nd,1.17,.55,0)
        for j,(o,r) in enumerate(S_):
            u,z=drop(t,.4,plan.STONE,j);x,y=L[j//2];o.location=((-1.17 if j%2==0 else 1.17)+x*.8,.75+y*.85,.18+z);o.rotation_euler=(0,0,r);o.scale=(.8,.8,.8);o.hide_render=u<=0
        # The medal leaves the mayor's card for Mistral's: that is the vote that counts
        x=1.75-3.0*fall;at(md,x,1.75-1.0*fall,.12+2.6*math.sin(math.pi*fall)+(.32 if fall>.8 else 0)*fall,.2+6*fall,(1-abs(2*fall-1))*.9)
    return draw

def fin():
    c=turned('doctor');h=[group(card('doctor',.004,half=q)) for q in(-1,1)];n=name('mistral');COLS['dead']='#26322d';dead=seal('mistral','dead');wn=[o for o in n.children if o.type=='EMPTY'][0];md=medal()
    def draw(i,t,k):
        f=ease((t-plan.FLIP)/.6);T=t-plan.TEAR;r=out(T/.45);cold=ease(T/.5);lit(i,-2.0,3.35,420*(1-cold));left.data.energy=230*(1-.35*cold);right.data.energy=130+190*cold;right.data.color=mix(hexc('#cfdcf0'),hexc('#8fb0e0'),cold)
        look(mix((.3,-6.2,9.4),(.1,-5.6,8.9),k),(0,-.95,0),55);torn=T>=0
        at(c,0,.02,.06+1.25*math.sin(math.pi*f) if not torn else -9,.02,0,math.pi*(1-f))
        for g,x,y,a in((h[0],-.22,.1,.09),(h[1],.24,-.04,-.1)):at(g,x*r,.02+y*r,(.06+.25*math.sin(math.pi*r)) if torn else -9,.02+a*r)
        at(n,0,0,0);wn.location=(-1.12,-2.42,.06 if not torn else -9);at(dead,-1.05,-2.42,.06 if torn else -9,.4*r)
        # the medal slides off as the card turns
        at(md,.3+1.75*ease((t-plan.FLIP+.2)/.35),.9+.6*ease((t-plan.FLIP+.2)/.35),.12,.4)
    return draw

def loups():
    a=group(card('wolf',.014));b=group(card('wolf',.014));na,nb=name('deepseek'),name('gemini');md=medal()
    for o in(a,b,na,nb):o.scale=(.74,.74,1)
    def draw(i,t,k):
        lit(i,0,5.3,560,'#ff6a30',.5);look(mix((0,-7.1,10.8),(0,-6.8,10.3),k),(0,.5,0),51)
        for q,(c,n,s) in enumerate(((a,na,-1),(b,nb,1))):
            v=min(1,max(0,(t-.12-q*.25)/.32));z=3.2*(1-v*v);at(c,s*1.17,.6,.05+z,-s*.03+.5*s*(1-v));at(n,s*1.17,.55,z)
        v=min(1,max(0,(t-.12)/.32));at(md,-.62,1.7,.1+3.2*(1-v*v),.2)
    return draw
