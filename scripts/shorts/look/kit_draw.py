# What moves in the shots written with kit.py: cards, seals, votes, medal, arrow, bottle. Run inside anim.py.
from mathutils import Euler
COLS.update(gemini='#5b4aa0',plum='#74304f',teal='#1f6470',rust='#7a3a1c',olive='#5c6326',heart='#a81f2b')
gold=M('gold').set(Metallic=.55,Roughness=.3);gold.p.inputs['Base Color'].default_value=(*hexc('#f0bd4a'),1)
shaft=wood('shaft','#4a2f18','#8a5f34','#b98a55',grain=(9,9,.6),rough=.5,scale=2)
iron=M('iron').set(Metallic=.9,Roughness=.35);iron.p.inputs['Base Color'].default_value=(.32,.33,.35,1)
quill=M('quill').set(Roughness=.8);quill.p.inputs['Base Color'].default_value=(*hexc('#6f8a4e'),1)
def medal():
    c=obj(lathe(curve([(0,.05),(.3,.05),(.34,.1),(.41,.1),(.44,.05),(.42,0),(0,0)],4),72),gold.m);return group(c,decal('star.png',.5,(0,0,.062),(0,0,0),'#5a2d0c',.5))
def arrow():
    p=[obj(lathe([(0,.3),(.052,.3),(.052,3.6),(0,3.6)],16),shaft),obj(lathe([(0,-.12),(.13,.36),(.05,.42),(0,.42)],16),iron.m)]
    for k in range(3):
        me=bpy.data.meshes.new('q');me.from_pydata([(.04,0,2.7),(.34,0,2.95),(.34,0,3.62),(.04,0,3.45)],[],[(0,1,2,3)]);o=obj(me,quill.m,(0,0,0),(0,0,k*2.094),smooth=False);o.modifiers.new('s','SOLIDIFY').thickness=.02;p.append(o)
    return group(*p)
def nail(o,x,y,t,z=.08,lean=(.5,-.62),speed=11):
    far=max(0,-t/.2)*speed;w=.09*math.exp(-9*t)*math.sin(t*70) if t>0 else 0;e=Euler((lean[0]+w,lean[1]+w*.6,0));v=Vector((0,0,1));v.rotate(e);at(o,x+v.x*far,y+v.y*far,z+v.z*far,0,e.x,e.y)
def bottle(kind):
    """The Witch's: its origin is its mouth, it stands along z below it."""
    g=M('glass').set(Roughness=.08,Transmission_Weight=.85,IOR=1.3);g.p.inputs['Base Color'].default_value=(.75,.86,.8,1)
    col={'poison':'#5a1f78','life':'#2f9a4a'}[kind];q=M('liquid'+kind).set(Roughness=.12);q.p.inputs['Base Color'].default_value=(*hexc(col),1);q.p.inputs['Emission Color'].default_value=(*hexc(col),1);q.p.inputs['Emission Strength'].default_value=.18
    a=obj(lathe(curve([(0,-1.5),(.42,-1.5),(.5,-1.36),(.48,-.95),(.3,-.62),(.17,-.45),(.16,-.08),(.22,0),(.13,0)],5),48),g.m);b=obj(lathe(curve([(0,-1.44),(.38,-1.44),(.44,-1.33),(.42,-.98),(.3,-.78),(0,-.76)],5),40),q.m);return group(a,b),[sphere(.09,q.m,(0,0,-9),(1,1,1.35)) for _ in range(5)]
def stones(n):return [(sphere(.25,st.m,(0,0,0),(1.1+random.random()*.25,.95,.52)),random.random()*3) for _ in range(n)]
def drop(t):
    f=min(1,max(0,t/.2));u=t/.2;return 4*(1-f**2)+(.16*abs(math.sin((u-1)*2.6))*math.exp(-(u-1)*1.5) if u>1 else 0)
PILE=[(-.55,1.0),(.5,.85),(-.05,.2),(-.6,-.35),(.55,-.4),(.0,-1.0),(.02,1.15),(-.75,.35),(.72,.2),(-.4,-1.2),(.45,-1.15),(.05,-.35)];AWAY=[(-1.0,1.7),(1.0,1.5),(-1.15,.3),(-1.1,-.7),(1.05,-.6),(.1,-1.9),(.2,1.9),(-1.3,.9),(1.25,.5),(-.7,-1.8),(.8,-1.7),(1.3,-1.1)]
SIDE=[(s*1.5,1.45-.58*k) for k in range(6) for s in(-1,1)]
# where the candle stands, and the camera: from, to, looking at (from, to), lens
CAM=dict(one=((-1.95,3.5),(.2,-7.0,8.9),(.05,-6.3,8.0),(.05,-1.15,0),(.05,-1.15,0),53),two=((0,4.8),(0,-7.5,10.1),(0,-7.0,9.5),(0,.05,0),(0,.05,0),48),
 duo=((1.5,4.0),(.35,-8.0,8.9),(.25,-7.4,8.2),(.1,-1.8,0),(.12,-1.8,0),46),oud=((-1.5,4.0),(-.35,-8.0,8.9),(-.25,-7.4,8.2),(-.1,-1.8,0),(-.12,-1.8,0),46),
 tri=((-2.15,4.1),(0,-7.9,10.6),(0,-7.3,9.9),(0,-.42,0),(0,-.42,0),45),irt=((0,5.4),(0,-7.9,10.6),(0,-7.3,9.9),(0,-.8,0),(0,-.8,0),45),row=((0,3.6),(0,-7.5,10.1),(0,-7.0,9.5),(0,-.2,0),(0,-.2,0),50),
 four=((0,4.75),(0,-7.9,10.6),(0,-7.3,9.9),(0,-.1,0),(0,-.1,0),45),six=((0,4.9),(0,-7.6,10.6),(0,-7.0,9.9),(0,-.1,0),(0,-.1,0),45),eight=((1.75,-1.95),(0,-7.6,10.6),(0,-7.0,9.9),(0,-.6,0),(0,-.6,0),43),twelve=((0,4.9),(0,-7.6,10.6),(0,-7.0,9.9),(0,.05,0),(0,.05,0),45),note=((-2.1,3.4),(.2,-6.6,9.2),(.05,-6.0,8.4),(.05,-.7,0),(.05,-.7,0),50))
# candle power and colour, side light, right light and its colour
MOOD=dict(day=(440,'#ffb46c',1.05,1,'#cfdcf0'),warm=(470,'#ffd09a',1.3,1,'#cfdcf0'),night=(530,'#ff8a4c',.42,1,'#cfdcf0'),red=(560,'#ff6a30',.5,1,'#cfdcf0'),cold=(230,'#ffae5c',.7,1.9,'#8fb0e0'),thought=(110,'#ffbe78',.42,2.4,'#7fa4e8'),dark=(120,'#ff9a58',.3,1.2,'#7fa4e8'))
def halves(img):return [group(card(img,.012,half=q)) for q in(-1,1)]
# the same AI several times at the table: each its own wax
VARIANT=dict(mistral_2='olive',mistral_3='rust',claude_2='teal',claude_3='plum',claude_4='olive',gemini_2='teal',deepseek_2='teal',gpt_new='plum',gpt_2='plum')
def tagged(c):
    if not c['who']:return None,None
    logo=c['who'].split(':')[0].split('_')[0];logo={'gpt':'openai','claude':'anthropic'}.get(logo,logo)
    c['col']=c['col'] or VARIANT.get(c['who']);s=seal(logo,c['col']);d=seal(logo,'dead') if c['tear'] is not None else None
    if c['tag']=='name':n=put(card('name_'+c['who'].replace(':','-').replace(' ','-'),.006,2.5,.64,.03),.12,-2.54,.05,.015);return (group(n),s),d
    return (None,s),d
def make(s):
    def shot_():
        A={}
        for id,c in s.cards.items():
            o=dict(c=c);img=c['face'];size=dict(W=c['note'][0],H=c['note'][1]) if c['note'] else {}
            if c['was_torn']:o['body']=None
            elif c['flips'] or c['down']:o['body']=turned(img)
            else:o['body']=group(card(img,.014,**size))
            o['half']=halves(img) if c['tear'] is not None else None;o['tag'],o['dead']=tagged(c)
            o['stones']=stones(len(c['stones']));o['hearts']=[seal('heart') for _ in c['hearts']];A[id]=o
            for x in[o['body'],o['dead'],*(o['half'] or[]),*(o['tag'] or[])]+o['hearts']:
                if x:x.scale=(c['s'],c['s'],1)
            for q,_ in o['stones']:q.scale=tuple(v*max(.6,min(1,c['s']*1.1)) for v in(1,1,1))
        md=medal() if s.medals else None;ar=[(t,id,arrow()) for t,id in s.arrows];po=[(t,d,id,kind,*bottle(kind)) for t,d,id,kind in s.pours]
        candle_,p0,p1,q0,q1,lens=CAM[s.view]
        def place(id,t):
            c=A[id]['c'];x,y,turn,z=c['x'],c['y'],c['turn'],0
            for m in c['moves']:
                u=t-m['t']
                if m['kind']=='come':
                    e=out(u/m['d']);x+=m['dx']*(1-e);y+=m['dy']*(1-e);turn+=.3*(1-e)*(1 if m['dx']>=0 else -1)
                else:
                    e=ease(u/m['d']);nx=(m['x'] if m['x'] is not None else x)+m['dx'];ny=(m['y'] if m['y'] is not None else y)+m['dy'];x+=(nx-x)*e;y+=(ny-y)*e
                    if m['turn'] is not None:turn+=(m['turn']-turn)*e
                    z+=m['hop']*math.sin(math.pi*min(1,max(0,e)))+.18*math.sin(math.pi*e)
            return x,y,turn,z
        def draw(i,t,k):
            # the light goes from one mood to the next in half a second
            a=b=MOOD[s.moods[0][1]];e=1
            for tm,name_ in s.moods[1:]:
                if t>=tm-.25:a,b,e=tuple(x if isinstance(x,str) else x for x in b),MOOD[name_],ease((t-tm+.25)/.5)
            num=lambda j:a[j]+(b[j]-a[j])*e;lit(i,*candle_,num(0),b[1] if e>.5 else a[1],num(2));right.data.energy=130*num(3);right.data.color=mix(hexc(a[4]),hexc(b[4]),e)
            p,q,l=mix(p0,p1,ease(k)*.6+k*.4),mix(q0,q1,k),lens
            for tf,d,id,zoom,pull in s.foc:
                e=ease((t-tf)/d);cx,cy=A[id]['c']['x'],A[id]['c']['y']-1.0*A[id]['c']['s'];dx,dy=(cx-q[0])*pull*.35*e,(cy-q[1])*pull*e;p=(p[0]+dx,p[1]+dy,p[2]);q=(q[0]+dx,q[1]+dy,0);l=l*(1+(zoom-1)*e)
            sx=sum(kk*math.exp(-9*(t-th)) for th,kk in s.hits if t>th);look((p[0]+sx*math.sin(i*5.1),p[1]+sx*math.sin(i*6.7+1),p[2]),q,l)
            for id,o in A.items():
                c=o['c'];S_=c['s'];x,y,turn,z=place(id,t);h=ti=0
                for ta,tb in c['talk']:
                    e=ease((t-ta)/.15)*(1-ease((t-tb+.1)/.2))
                    if e>0:h+=e*abs(math.sin((t-ta)*3.4))*.055;ti+=e*.01*math.sin((t-ta)*3.4)
                for ta,tb,kk in c['fear']:
                    e=ease((t-ta)/.25)*(1-ease((t-tb)/.25));x+=.009*kk*e*math.sin(i*1.9);ti+=.007*kk*e*math.sin(i*1.5)
                T=t-c['tear'] if c['tear'] is not None else -1
                if c['was_torn']:T=9
                torn=T>=0;r=out(T/.45) if torn else 0;f=0 if c['down'] else 1;hop=0;aa=0
                for n,tf in enumerate(c['flips']):
                    e=ease((t-tf)/.55);hop+=1.7*math.sin(math.pi*e);f=f+(1-2*f)*e if f in(0,1) else f
                o['up']=h*1.9*(0 if torn else 1)+2.9*S_*min(1,hop/1.7)
                if o['body']:at(o['body'],x,y,(.06+z+h+hop*S_) if not torn else -9,turn+ti,-.4*h,math.pi*(1-f))
                if o['half']:
                    for g,dx,dy,an in((o['half'][0],-.22,.1,.09),(o['half'][1],.24,-.04,-.1)):at(g,x+dx*r*S_,y+dy*r*S_,(.06+.25*math.sin(math.pi*r)+z) if torn else -9,turn+an*r)
                if o['tag']:
                    n,w=o['tag'];sx_,sy_=(-1.12,-2.54) if n else (-.75,-1.75)
                    if n:at(n,x,y-.05,z)
                    at(w,x+sx_*S_,y+sy_*S_,(.06+z+(.03 if not n else 0)) if not torn else -9)
                    if o['dead']:at(o['dead'],x+sx_*S_,y+sy_*S_,(.06+(.03 if not n else 0)) if torn else -9,.4*r)
                for (g,qz),tt,j in zip(o['stones'],c['stones'],range(99)):
                    u=t-tt;px,py=PILE[j%12];ax,ay=AWAY[j%12];lift=.07*(j//12)
                    # before the card turns, the stones on it roll to its sides, and stay there
                    turns=[tf for tf in c['flips'] if tf>tt]
                    if turns:e=ease((t-turns[0]+.3)/.3);px,py=mix((px,py),SIDE[j%12],e);ax,ay=mix((ax,ay),SIDE[j%12],e)
                    px,py=mix((px,py),(ax,ay),r)
                    at(g,x+px*S_*1.05,y+py*S_*1.15,.18+lift+(0 if turns and t>turns[0]-.3 else o['up'])+drop(u)+.5*math.sin(math.pi*r),qz);g.hide_render=u<=0
                for g,tt in zip(o['hearts'],c['hearts']):
                    v=ease((t-tt)/.26);at(g,x-.8*S_,y+1.35*S_,(.09+z+o['up']+3*(1-v)) if v>0 else -9,.15)
            if md:
                spot=lambda id:(lambda v,c:(v[0]+.72*c['s'],v[1]+1.45*c['s'],v[3]+A[id]['up']))(place(id,t),A[id]['c'])
                now=[m for m in s.medals if t>=m[0]-.5] or [None];m=now[-1]
                if m is None:at(md,0,0,-9)
                else:
                    x,y,z=spot(m[1]);v=min(1,max(0,(t-m[0]+.5)/.5));had_=s.medals[s.medals.index(m)-1][1] if s.medals.index(m)>0 else None
                    if had_ is None:at(md,x,y,.12+z+4*(1-v*v),.2+2.5*(1-v),1.2*(1-v))
                    else:e=ease(v);X,Y,_=spot(had_);at(md,X+(x-X)*e,Y+(y-Y)*e,.12+z+2.4*math.sin(math.pi*e),.2+6*e,(1-abs(2*e-1))*.9)
                    md.scale=(.95,.95,1) if A[m[1]]['c']['s']>.6 else (.7,.7,1)
            for tt,id,o in ar:x,y,_,_=place(id,t);S_=A[id]['c']['s'];o.scale=(min(1,S_*1.15),)*3;nail(o,x+.15*S_,y+.5*S_,t-tt)
            for tt,d,id,kind,b,drops in po:
                x,y,_,_=place(id,t);T=t-tt;e=out(T/.4)*(1-ease((T-d-.15)/.4));tilt=ease((T-.3)/.35)*(1-ease((T-d+.1)/.3));at(b,x+.55+5*(1-e),y+.35,1.75+.9*(1-e),0,0,-.25-1.75*tilt)
                for n,g in enumerate(drops):
                    u=(T-.55-n*.13)/.24;at(g,x+.42-.25*min(1,max(0,u)),y+.35,(1.75-1.6*u*u) if 0<u<1 else -9)
        return draw
    return shot_
for s in plan.KIT:globals()[s.name]=make(s)
