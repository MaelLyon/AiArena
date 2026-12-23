"""Draws the frames of the scene: python anim.py <part> <parts> [every]. See plan.py for its times."""
import sys,math
from lib import *
import plan
PART,PARTS=int(sys.argv[1]),int(sys.argv[2]);EVERY=int(sys.argv[3]) if len(sys.argv)>3 else 1
FROM=[f[1] for f in plan.frames].index(os.environ['FROM']) if os.environ.get('FROM') else 0
todo=[i for i in range(FROM,len(plan.frames),EVERY)]
todo=todo[PART::PARTS]   # each machine takes its share of the slow shots
if os.environ.get("ONLY"):todo=[int(x) for x in os.environ["ONLY"].split(",")][PART::PARTS]   # a few frames, to look at them closely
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

exec(open(os.path.join(HERE,'kit_draw.py') if plan.KITTED else os.path.join(HERE,'stories',plan.STORY+'_draw.py'),encoding='utf8').read())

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
    S.cycles.seed=tick;S.render.filepath=os.path.join(os.environ.get('OUT_DIR') or os.path.join(HERE,'out'),f'f{n:05d}.jpg');bpy.ops.render.render(write_still=True)
    for o in moving:o.animation_data_clear()
