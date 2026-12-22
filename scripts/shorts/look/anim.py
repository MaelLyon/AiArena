"""Draws the frames of the scene: python anim.py <part> <parts> [every]. See plan.py for its times."""
import sys,math
from lib import *
import plan
PART,PARTS=int(sys.argv[1]),int(sys.argv[2]);EVERY=int(sys.argv[3]) if len(sys.argv)>3 else 1
FROM=[f[1] for f in plan.frames].index(os.environ['FROM']) if os.environ.get('FROM') else 0
todo=[i for i in range(FROM,len(plan.frames),EVERY)]
size=math.ceil(len(todo)/PARTS);todo=todo[PART*size:(PART+1)*size]
reset((0,-6,9),(0,0,0),50,f=2.8,focus=(0,-.6,.1),exposure=.25);world(hexc('#1c2838'),.12)
S=bpy.context.scene;S.render.use_persistent_data=True
t=wood('t','#120a07','#3a2115','#6a4329',grain=(.6,8,8),rough=.38,bump=.45,scale=1.4)
for i in range(-6,9):box((16,1.45,.3),(0,i*1.47,-.15),t,bev=.03)
def card(img,bend,W=2.4,H=3.68,R=.13,half=0):
    jag=lambda y:.12*math.sin(y*2.1)+.09*math.sin(y*7.3+1)+.045*math.sin(y*23);nx,ny=24,36;v=[];uv=[];f=[]
    for j in range(ny+1):
        for i in range(nx+1):
            u,w=i/nx,j/ny;px,py=(u-.5)*W,(w-.5)*H
            for sx in(-1,1):
                for sy in(-1,1):
                    cx,cy=sx*(W/2-R),sy*(H/2-R)
                    if px*sx>abs(cx) and py*sy>abs(cy):
                        d=math.hypot(px-cx,py-cy)
                        if d>R:px=cx+(px-cx)*R/d;py=cy+(py-cy)*R/d
            if half:
                lo,hi=(-W/2,jag(py)) if half<0 else (jag(py),W/2);px=lo+(px/W+.5)*(hi-lo)
            v.append((px,py,bend*(px*px*.5+py*py*.25)));uv.append((px/W+.5,py/H+.5))
    for j in range(ny):
        for i in range(nx):a=j*(nx+1)+i;f.append((a,a+1,a+nx+2,a+nx+1))
    me=bpy.data.meshes.new('card');me.from_pydata(v,[],f);l=me.uv_layers.new()
    for p in me.loops:l.uv[p.index].vector=uv[p.vertex_index]
    m=M('card'+img);tx=m.n('ShaderNodeTexImage');tx.image=bpy.data.images.load(tex_of(img))
    # handled for years: stains, and edges worn pale
    q=m.coords(kind='UV');n=m.n('ShaderNodeTexNoise',Scale=3.2,Detail=11,Roughness=.68);m.l(q,n.inputs['Vector']);g=ramp(m,n.outputs[0],[(.32,'#b08d5c'),(.6,'#fff6e2')])
    x=m.n('ShaderNodeMix');x.data_type='RGBA';x.blend_type='MULTIPLY';x.inputs[0].default_value=.75;m.l(tx.outputs[0],x.inputs[6]);m.l(g,x.inputs[7]);m.l(x.outputs[2],m.p.inputs['Base Color'])
    n2=m.n('ShaderNodeTexNoise',Scale=90,Detail=6);m.l(q,n2.inputs['Vector']);m.bump(n2.outputs[0],.22,.01);m.set(Roughness=.62)
    o=obj(me,m.m)
    s=o.modifiers.new('s','SOLIDIFY');s.thickness=.035;s.offset=-1
    return o
def put(o,x,y,z,turn,tx=0,ty=0):o.location=(x,y,z);o.rotation_euler=(tx,ty,turn);return o
def wax(x,y,z,col,logo,turn):
    m=M('wax'+col);m.p.inputs['Base Color'].default_value=(*hexc(col),1);m.set(Roughness=.28,Subsurface_Weight=.25,Subsurface_Scale=.05,Coat_Weight=.3)
    o=obj(lathe(curve([(0,.1),(.36,.1),(.4,.15),(.47,.17),(.55,.1),(.57,.02),(.5,0)],5),96,wob=.2,seed=x*3),m.m,(x,y,z),(0,0,turn))
    d=decal(logo+'.png',.62,(x,y,z+.112),(0,0,turn),'#e8cf9a',.35,.8);return o
st=M('st').set(Roughness=.22);st.p.inputs['Base Color'].default_value=(.012,.012,.014,1);
COLS={'deepseek':'#1d3a70','openai':'#1c6a50','anthropic':'#a3512c','mistral':'#b37a16','dead':'#26322d'}
def group(*things):
    """Things moved as one: where they stand now is kept, around their group."""
    g=bpy.data.objects.new('g',None);S.collection.objects.link(g)
    for o in things:o.parent=g
    return g
def seal(logo,col=None):
    before=set(bpy.data.objects);wax(0,0,0,COLS[col or logo],logo,0);return group(*[o for o in bpy.data.objects if o not in before])
def name(logo,col=None):
    """Who it is: a wax seal and a name under the card. Its origin is the card's."""
    n=put(card('name_'+logo,.006,2.5,.64,.03),.12,-2.42,.05,.015);s=seal(logo,col);s.location=(-1.12,-2.42,.06);return group(n,s)
def turned(img):
    """A card with its back: face up when its turn around y is 0."""
    f=card(img,.004);b=card('back',.004);b.rotation_euler=(0,math.pi,0);b.location=(0,0,-.05);return group(f,b)
tex_of=lambda img:next(p for p in(os.path.join(HERE,'tex',f'card_{img}_{plan.LANG}.png'),os.path.join(HERE,'tex',f'card_{img}.png')) if os.path.exists(p))
ease=lambda x:(lambda v:v*v*(3-2*v))(min(1,max(0,x)))
out=lambda x:1-(1-min(1,max(0,x)))**3
mix=lambda p,q,k:tuple(a+(b-a)*k for a,b in zip(p,q))
def at(o,x,y,z,turn=0,tx=0,ty=0):o.location=(x,y,z);o.rotation_euler=(tx,ty,turn)
had=set(bpy.data.objects)
w=M('w').set(Roughness=.45,Subsurface_Weight=.6,Subsurface_Scale=.25);w.p.inputs['Base Color'].default_value=(*hexc('#efdcb0'),1)
obj(lathe(curve([(0,.0),(.42,0),(.42,1.1),(.38,1.22),(.3,1.16),(0,1.1)],5),64,wob=.05),w.m,(0,0,0))
br=M('br').set(Metallic=1,Roughness=.3);br.p.inputs['Base Color'].default_value=(*hexc('#b98a45'),1);obj(lathe(curve([(0,.04),(.8,.05),(.95,.16),(.98,.14),(.85,0),(0,0)],5),64),br.m,(0,0,0))
fl=M('fl');fl.p.inputs['Emission Color'].default_value=(*hexc('#ffb95e'),1);fl.p.inputs['Emission Strength'].default_value=22;obj(lathe(curve([(0,0),(.07,.08),(.085,.18),(.04,.36),(0,.5)],5),24),fl.m,(0,0,1.22))
candle=group(*[o for o in bpy.data.objects if o not in had])

flame=[o for o in candle.children if o.data.materials and o.data.materials[0]==fl.m][0];FZ=flame.location.z
warm=light('POINT',(0,0,2),(0,0,0),420,'#ffae5c',.09);left=light('AREA',(-4.5,-1,5),(0,0,0),230,'#ffd6a3',1.6);right=light('AREA',(4.5,-4,6),(0,0,0),130,'#cfdcf0',2.5)
# i counts twelfths of a second
def flicker(i):return 1+.07*math.sin(i*1.9)+.05*math.sin(i*4.3+1)+.03*math.sin(i*7.7)
def lit(i,x,y,power=420,col='#ffae5c',side=1):
    k=flicker(i);candle.location=(x,y,0);warm.location=(x+.03*math.sin(i*2.3),y-.15,1.75);warm.data.energy=power*k;warm.data.color=hexc(col);left.data.energy=230*side;right.data.energy=130*side
    flame.scale=(1,1,.85+.3*(k-.9)*2) if power>0 else (0,0,0);flame.rotation_euler=(.12*math.sin(i*1.3),.15*math.sin(i*2.1),0)
def look(p,q,lens):
    c=S.camera;c.location=p;c.rotation_euler=(Vector(q)-Vector(p)).to_track_quat('-Z','Y').to_euler();c.data.lens=lens;c.data.dof.focus_distance=(Vector((0,-.6,.1))-Vector(p)).length
def closer(p,q,k):return mix(p,q,k)
random.seed(3)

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

shot=None
S.render.image_settings.file_format='JPEG';S.render.image_settings.quality=94
S.render.motion_blur_shutter=.5;S.render.motion_blur_position='CENTER';bpy.context.preferences.edit.keyframe_new_interpolation_type='LINEAR'
permanent=set(bpy.data.objects);STEP=1/plan.FPS
def pose(draw,i,t,k):draw(i,t,k);return {o:(o.location.copy(),o.rotation_euler.copy()) for o in things}
for n in todo:
    tick,nm,t,k=plan.frames[n];i=tick/2
    if nm!=shot:
        for o in [o for o in bpy.data.objects if o not in permanent]:bpy.data.objects.remove(o)
        random.seed(3);shot=nm;right.data.color=hexc('#cfdcf0');draw=globals()[nm]();things=[o for o in bpy.data.objects if o not in permanent]
    # Motion blur: where each thing was one frame before and will be one after. What jumps out of the picture is not blurred.
    was,will,now=pose(draw,i,t-STEP,k),pose(draw,i,t+STEP,k),pose(draw,i,t,k);moving=[]
    for o in things:
        (p,r),(q,u),(m,_)=was[o],will[o],now[o]
        if min(p.z,q.z,m.z)>-5 and (p-q).length<6 and ((p-q).length>.02 or max(abs(x-y) for x,y in zip(r,u))>.02):
            for f,(l,e) in((0,was[o]),(2,will[o])):
                o.location=l;o.rotation_euler=e;o.keyframe_insert('location',frame=f);o.keyframe_insert('rotation_euler',frame=f)
            moving.append(o)
    S.render.use_motion_blur=bool(moving);S.frame_set(1)
    S.cycles.seed=tick;S.render.filepath=os.path.join(HERE,'out',f'f{n:05d}.jpg');bpy.ops.render.render(write_still=True)
    for o in moving:o.animation_data_clear()
