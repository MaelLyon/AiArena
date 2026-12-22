from lib import *
reset((.0,-6.6,8.9),(.0,.62,0),48,f=2.4,focus=(-.2,-.5,.1),exposure=.1);world(hexc('#1c2838'),.12)
t=wood('t','#120a07','#3a2115','#6a4329',grain=(.6,8,8),rough=.38,bump=.45,scale=1.4)
for i in range(-6,9):box((16,1.45,.3),(0,i*1.47,-.15),t,bev=.03)
def card(img,bend):
    W,H,R=2.4,3.68,.13;nx,ny=24,36;v=[];uv=[];f=[]
    for j in range(ny+1):
        for i in range(nx+1):
            u,w=i/nx,j/ny;px,py=(u-.5)*W,(w-.5)*H
            for sx in(-1,1):
                for sy in(-1,1):
                    cx,cy=sx*(W/2-R),sy*(H/2-R)
                    if px*sx>abs(cx) and py*sy>abs(cy):
                        d=math.hypot(px-cx,py-cy)
                        if d>R:px=cx+(px-cx)*R/d;py=cy+(py-cy)*R/d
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
put(card('wolf',.012),-1.12,1.45,.045,math.radians(12))
put(card('doctor',.018),-.72,-.72,.1,math.radians(4),ty=math.radians(-1))
put(card('doctor',.012),1.3,2.15,.09,math.radians(-9))
wax(-.6,-2.82,.12,'#1d3a70','deepseek',.2);wax(1.08,.12,.12,'#1c6a50','openai',-.25)
# black stones: the votes, all in front of the same card
st=M('st').set(Roughness=.22);st.p.inputs['Base Color'].default_value=(.012,.012,.014,1);random.seed(3)
for i,(x,y) in enumerate([(1.05,-.75),(1.6,-.6),(1.95,-1.05),(1.3,-1.25),(1.75,-1.6),(1.15,-1.8),(1.6,-2.15)]):sphere(.23,st.m,(x,y,.1),(1.1+random.random()*.25,.95,.52)).rotation_euler=(0,0,random.random()*3)
# a candle at the back
w=M('w').set(Roughness=.45,Subsurface_Weight=.6,Subsurface_Scale=.25);w.p.inputs['Base Color'].default_value=(*hexc('#efdcb0'),1)
obj(lathe(curve([(0,.0),(.42,0),(.42,1.1),(.38,1.22),(.3,1.16),(0,1.1)],5),64,wob=.05),w.m,(-1.6,4.75,0))
br=M('br').set(Metallic=1,Roughness=.3);br.p.inputs['Base Color'].default_value=(*hexc('#b98a45'),1);obj(lathe(curve([(0,.04),(.8,.05),(.95,.16),(.98,.14),(.85,0),(0,0)],5),64),br.m,(-1.6,4.75,0))
fl=M('fl');fl.p.inputs['Emission Color'].default_value=(*hexc('#ffb95e'),1);fl.p.inputs['Emission Strength'].default_value=22;obj(lathe(curve([(0,0),(.07,.08),(.085,.18),(.04,.36),(0,.5)],5),24),fl.m,(-1.6,4.75,1.22))
light('POINT',(-1.6,4.6,1.75),(0,0,0),420,'#ffae5c',.09)
light('AREA',(-4.5,-1,5),(0,0,0),190,'#ffd6a3',1.6);light('AREA',(5.5,-3,5),(.5,0,0),90,'#8fb2e0',2.5)
render('C_cartes')
