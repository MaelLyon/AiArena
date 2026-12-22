# What moves in each shot of game 17. Run inside anim.py.
def wax_of(n):return [o for o in n.children if o.type=='EMPTY'][0]
def nuit():
    # which wolf it is stays unsaid: no name, no seal
    c=group(card('back',.014));n=name('deepseek');w=group(card('wolf',.018));d=group(card('doctor',.014))
    for o in(c,n):o.scale=(.92,.92,1)
    def draw(i,t,k):
        s=ease((t-plan.GUARD)/.5);lit(i,2.45,4.9,560-90*s,'#ff8a4c' if s<.5 else '#ffb46c',.4+.6*s);look(mix((.1,-8.4,10.6),(.05,-7.8,9.9),k),(0,-1.35,0),43)
        u=out(t/.4);leap=ease((t-plan.LEAP)/.22);gone=ease((t-plan.GUARD-.12)/.45);prowl=.05*math.sin(t*7)*(1-leap)
        at(w,-.1+prowl-6.5*gone,6.0-2.3*u-1.35*leap*(1-gone),.06+.75*leap*(1-gone),.05+.5*gone,-.2*leap*(1-gone))
        fear=(leap*(1-s)+.35*(1-leap))*.03;at(c,.1+fear*math.sin(i*2.6),-1.45-.12*leap*(1-s),.05,.02+fear*math.sin(i*2.1));at(n,.1,-1.5,0)
        e=out((t-plan.GUARD)/.5);at(d,.1+7.5*(1-e),2.75,.08+.3*(1-e),-.03+.4*(1-e))
    return draw
def matin():
    c=group(card('back',.014));n=name('mistral')
    def draw(i,t,k):
        lit(i,-1.9,3.5,420,'#ffbe78',1.1);look(mix((-.2,-7.4,9.4),(0,-6.4,8.1),k),(.05,-1.15,0),53)
        h=abs(math.sin(t*4.4))*.13*ease(t/.3);at(c,0,.05,.06+h,-.02+.03*math.sin(t*5.5),-.45*h);at(n,0,0,0)
    return draw
def vivant():
    # the "dead" one, whole and well lit, at the same table as Mistral
    c=group(card('back',.014));n=name('deepseek');m=group(card('back',.014));z=seal('mistral')
    def draw(i,t,k):
        u=out(t/.45);lit(i,-2.0,4.6,470,'#ffd09a',1.3);look(mix((-.5,-7.7,7.9),(-.35,-6.9,7.0),k),mix((-.1,-1.7,0),(-.1,-1.7,0),k),44)
        at(c,-.3,-.7-7*(1-u),.05,-.03);at(n,-.3,-.75-7*(1-u),0);at(m,1.35,3.75,.05,-.09);at(z,.62,1.75,.06)
    return draw
def autre():
    d=group(card('back',.014));n=put(card('name_deepseek_2',.006,2.5,.64,.03),.12,-2.42,.05,.015);s=seal('deepseek');s.location=(-1.12,-2.42,.06);n=group(n,s);m=group(card('back',.014));z=seal('mistral')
    def draw(i,t,k):
        lit(i,1.85,4.6,420,'#ff9f5c',.8);look(mix((.5,-7.7,7.9),(.4,-6.9,7.0),k),mix((.1,-1.7,0),(.15,-1.7,0),k),44)
        u=out(t/.45);lean=ease((t-.4)/1.6);at(d,.35,-.7-7*(1-u)+.3*lean,.05,.03+.05*lean);at(n,.35,-.75-7*(1-u),0)
        # Mistral's card feels it coming
        j=.03*lean*math.sin(i*2.7);at(m,-1.2+j,3.75+.2*lean,.05,.1+j);at(z,-1.95+j,1.75+.2*lean,.06)
    return draw
def gaffe():
    c=turned('wolf');h=[group(card('wolf',.004,half=q)) for q in(-1,1)];n=name('mistral');dead=seal('mistral','dead');wn=wax_of(n)
    def draw(i,t,k):
        f=ease((t-plan.FLIP)/.6);T=t-plan.TEAR;r=out(T/.45);day=ease(T/.8);lit(i,-1.9,3.5,420+130*f-200*day,'#ffae5c' if f<.5 else '#ff7a3c',1-.4*f+.5*day)
        look(mix((-.1,-7.2,9.1),(0,-6.3,8.0),k),(0,-1.1,0),54);torn=T>=0
        at(c,0,.05,.06+1.25*math.sin(math.pi*f) if not torn else -9,-.02,0,math.pi*(1-f))
        for g,x,y,a in((h[0],-.22,.1,.09),(h[1],.24,-.04,-.1)):at(g,x*r,.05+y*r,(.06+.25*math.sin(math.pi*r)) if torn else -9,-.02+a*r)
        at(n,0,0,0);wn.location=(-1.12,-2.42,.06 if not torn else -9);at(dead,-1.05,-2.42,.06 if torn else -9,.4*r)
    return draw
