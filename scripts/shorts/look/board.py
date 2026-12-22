from lib import *
SHOT=os.environ['SHOT']
CAM={'7':((0,-7.6,10.6),(0,-.55,0),44),'8':((.1,-6.9,9.0),(.0,-.35,0),50),'9':((.1,-6.9,9.0),(.0,-.35,0),50),'1':((-.2,-6.4,8.6),(0,-.95,0),56),'2':((.1,-6.9,9.0),(.1,-.35,0),50),'3':((.5,-7.6,7.0),(.1,-.75,0),45),'4':((.3,-5.8,9.4),(0,-.95,0),55),'5':((-.3,-5.4,9.6),(0,-.95,0),55),'6':((.2,-7.2,7.6),(0,-1.0,0),56)}[SHOT]
reset(CAM[0],CAM[1],CAM[2],f=2.8,focus=(0,-.6,.1),exposure=.25);world(hexc('#1c2838'),.12)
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
    m=M('card'+img);tx=m.n('ShaderNodeTexImage');tx.image=bpy.data.images.load(os.path.join(HERE,'card_'+img+'.png'))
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
st=M('st').set(Roughness=.22);st.p.inputs['Base Color'].default_value=(.012,.012,.014,1);COLS={'deepseek':'#1d3a70','openai':'#1c6a50','anthropic':'#a3512c','mistral':'#b37a16'}
def player(logo,x,y,turn=0,seal=True):
    """Who it is, always the same way: a wax seal and a name under the card."""
    c,s=math.cos(turn),math.sin(turn);at=lambda a,b:(x+a*c-b*s,y+a*s+b*c)
    put(card('name_'+logo,.006,2.5,.64,.03),*at(.12,-2.42),.05,turn+.015)
    if seal:wax(*at(-1.12,-2.42),.06,COLS[logo],logo,turn-.1)
def stones(ps):
    for i,(x,y,z) in enumerate(ps):sphere(.25,st.m,(x,y,z),(1.1+random.random()*.25,.95,.52)).rotation_euler=(0,0,random.random()*3)

random.seed(3);CX,CY=-1.9,3.35;key=('#ffae5c',420);side=1
if SHOT=='7':
    CX,CY=0,5.0
    for i,l in enumerate(['openai','anthropic','deepseek','mistral','openai','mistral']):
        x=(i%3-1)*1.72;y=2.75 if i<3 else -1.75;t=random.uniform(-.09,.09)
        o=put(card('back',.012),x,y,.05,t);o.scale=(.62,.62,1);wax(x+.05,y-1.25,.07,COLS[l],l,t).scale=(.8,.8,1)
    for o in bpy.data.objects:
        if o.name.startswith('d') and o.type=='MESH' and len(o.data.polygons)==1:o.scale=(.8,.8,1);o.location.z-=.0
if SHOT in '89':
    player('anthropic',.1,-.75);put(card('back',.014),.1,-.7,.05,.03);CX,CY=1.75,4.3
    if SHOT=='8':put(card('wolf',.02),-.75,1.35,.3,.2,tx=math.radians(-6));key=('#ff8a4c',420);side=.35
    else:
        put(card('wolf',.012),-1.05,2.75,.05,.24);put(card('doctor',.02),.35,.1,.2,-.1);wax(1.35,-1.95,.2,COLS['openai'],'openai',-.2)
if SHOT=='1':
    player('deepseek',0,0);put(card('wolf',.012),.03,.02,.045,.03);put(card('doctor',.02),-.06,.02,.42,-.05,tx=math.radians(9),ty=math.radians(-4))
if SHOT=='2':
    player('deepseek',-.0,-.45);put(card('wolf',.012),.62,1.5,.045,-.13);put(card('doctor',.02),-.5,-.7,.1,.14);CX=-1.75;CY=3.9
if SHOT=='3':
    player('openai',.35,-.75,.0);put(card('doctor',.014),.35,-.7,.05,.03)
    put(card('doctor',.014),-1.15,3.75,.05,.1);wax(-1.9,1.75,.06,COLS['deepseek'],'deepseek',0);CX,CY=1.75,4.6
if SHOT=='4':
    player('openai',0,0);put(card('doctor',.014),0,.02,.05,.02)
    stones(([(-.55,.75,.2),(.3,1.05,.2),(.05,.25,.2),(.75,.35,.2),(-.75,-.15,.2),(.35,-.5,.2),(-.3,-.75,.2)])[:int(os.environ.get('N','7'))]);CX=-2.0
if SHOT=='5':
    player('openai',0,0,seal=False);put(card('doctor',.014,half=-1),-.22,.1,.05,.09);put(card('doctor',.014,half=1),.24,-.04,.05,-.1)
    stones([(-1.75,.9,.12),(1.8,1.2,.12),(1.75,-.3,.12),(-1.8,-.9,.12),(1.6,1.75,.12),(-1.6,1.7,.12),(1.85,-1.5,.12)]);wax(-1.05,-2.42,.06,'#26322d','openai',.5);key=('#8fb0e0',150);side=.6;CX=-9
if SHOT=='6':
    player('deepseek',0,0);put(card('wolf',.016),0,.05,.06,-.03);key=('#ff7a3c',560);CX=1.6;CY=3.2;side=.35
# a candle at the back
w=M('w').set(Roughness=.45,Subsurface_Weight=.6,Subsurface_Scale=.25);w.p.inputs['Base Color'].default_value=(*hexc('#efdcb0'),1)
obj(lathe(curve([(0,.0),(.42,0),(.42,1.1),(.38,1.22),(.3,1.16),(0,1.1)],5),64,wob=.05),w.m,(CX,CY,0))
br=M('br').set(Metallic=1,Roughness=.3);br.p.inputs['Base Color'].default_value=(*hexc('#b98a45'),1);obj(lathe(curve([(0,.04),(.8,.05),(.95,.16),(.98,.14),(.85,0),(0,0)],5),64),br.m,(CX,CY,0))
fl=M('fl');fl.p.inputs['Emission Color'].default_value=(*hexc('#ffb95e'),1);fl.p.inputs['Emission Strength'].default_value=22;obj(lathe(curve([(0,0),(.07,.08),(.085,.18),(.04,.36),(0,.5)],5),24),fl.m,(CX,CY,1.22))
light('POINT',(max(CX,-2.5),CY-.15,1.75),(0,0,0),key[1],key[0],.09)
light('AREA',(-4.5,-1,5),(0,0,0),230*side,'#ffd6a3',1.6);light('AREA',(4.5,-4,6),(0,0,0),130*side,'#cfdcf0',2.5)
render('S'+SHOT+os.environ.get('N',''))
