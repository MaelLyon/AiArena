from lib import *
reset((0,-16,5.2),(0,0,5.05),47,f=5,focus=(0,-1,4),exposure=.15);world(hexc('#ffe9c8'),.12)
def paper(name,col,glow=0):
    m=M(name);v=m.coords();a=m.n('ShaderNodeTexNoise',Scale=26,Detail=10,Roughness=.8);m.l(v,a.inputs['Vector']);b=m.n('ShaderNodeTexNoise',Scale=1.3,Detail=4);m.l(v,b.inputs['Vector'])
    c=hexc(col);x=m.n('ShaderNodeMix');x.data_type='RGBA';x.inputs[6].default_value=(*[k*.72 for k in c],1);x.inputs[7].default_value=(*[min(1,k*1.18) for k in c],1);m.l(b.outputs[0],x.inputs[0]);m.l(x.outputs[2],m.p.inputs['Base Color'])
    m.set(Roughness=.95);m.bump(a.outputs[0],.55,.02)
    if glow:m.p.inputs['Emission Color'].default_value=(*c,1);m.p.inputs['Emission Strength'].default_value=glow
    return m.m
random.seed(4)
def rough(pts,amp=.018,step=.16):
    # edges cut with a blade: straight facets, never a perfect curve
    out=[]
    for a,b in zip(pts,pts[1:]+pts[:1]):
        d=math.dist(a,b);n=max(1,int(d/step))
        for k in range(n):
            t=k/n;j=amp if n>1 or d>.05 else 0
            out.append((a[0]+(b[0]-a[0])*t+random.uniform(-j,j),a[1]+(b[1]-a[1])*t+random.uniform(-j,j)))
    return out
def layer(pts,y,mat,scale=1,at=(0,0),mirror=False,holes=(),thick=.045,turn=0):
    f=lambda ps:[((-x if mirror else x)*scale+at[0],z*scale+at[1]) for x,z in ps]
    cu=flat(rough(f(pts)),thick,[rough(f(h),.006) for h in holes],bevel=.004);o=bpy.data.objects.new('p',cu);bpy.context.scene.collection.objects.link(o);cu.materials.append(mat)
    o.rotation_euler=(math.radians(90),0,turn);o.location=(0,y,0);return o
circle=lambda cx,cz,r,n=60:[(cx+r*math.cos(2*math.pi*k/n),cz+r*math.sin(2*math.pi*k/n)) for k in range(n)]
P=lambda n,c,g=0:paper(n,c,g)
sky=P('sky','#d9b978',.22);moon=P('moon','#f7ecd0',.55);far=P('far','#c08d4e',.16);mid=P('mid','#8d5630',.12);red=P('red','#a52a1e');ink=P('ink','#1c1a22');blue=P('blue','#2b4257');green=P('green','#37584a');dusk=P('dusk','#4a3f4c');cream=P('cream','#efe0bd')
layer([(-9,-3),(9,-3),(9,15),(-9,15)],5,sky);layer(circle(.55,7.1,2.55),4.2,moon)
def houses(y,mat,base,seed,w=1.25,h=1.5,win=None):
    random.seed(seed);x=-7;pts=[(-7,-3)];holes=[]
    while x<7:
        ww=w*random.uniform(.7,1.25);hh=base+h*random.uniform(.2,1);r=hh+ww*random.uniform(.5,1.0)
        pts+=[(x,hh),(x+ww/2,r)]
        if random.random()<.5:pts+=[(x+ww*.66,r-(r-hh)*.32),(x+ww*.66,r+.2),(x+ww*.8,r+.2),(x+ww*.8,r-(r-hh)*.6)]
        pts+=[(x+ww,hh)]
        if win:
            for q in(.3,.62):
                if random.random()<.6:holes.append([(x+ww*q,hh-.75),(x+ww*q+.2,hh-.75),(x+ww*q+.2,hh-.42),(x+ww*q,hh-.42)])
        x+=ww
    return layer(pts+[(7,-3)],y,mat,holes=holes)
houses(3.3,far,3.6,2);houses(2.5,mid,2.5,8,1.5,1.3,True)
# the wolf, in red, stands up behind the one who lies
layer([(x-5,z) for x,z in WOLF],1.5,red,.56,(-.35,3.5),holes=[[(3.3-5,6.15),(4.05-5,6.55),(4.0-5,6.15)]])
MAN=[(-2.0,0)]+curve([(-2.0,0),(-1.75,2.0),(-1.25,3.3),(-.45,3.95)],6)+[(-.35,4.3)]+curve([(-.35,4.3),(-.75,4.75),(-.7,5.3)],4)+curve([(-.7,5.3),(-1.35,5.3),(-1.75,5.62)],4)+curve([(-1.75,5.62),(-1.0,5.68),(-.62,5.75)],4)+[(-.5,6.75),(.55,6.6),(.62,5.7)]+curve([(.62,5.7),(1.1,5.55),(1.6,5.6)],4)+curve([(1.6,5.6),(1.1,5.3),(.66,5.25)],4)+[(.68,5.0),(.98,4.72),(.7,4.6),(.72,4.4),(.45,4.18),(.4,3.95)]+curve([(.4,3.95),(1.15,3.6),(1.65,2.9)],5)+[(2.6,3.85),(2.75,4.35),(2.95,4.4),(3.0,4.05),(3.3,4.2),(3.3,3.95),(3.05,3.6),(1.95,1.9)]+curve([(1.95,1.9),(2.05,1.0),(2.2,0)],4)
layer(MAN,.3,blue,.68,(-1.25,1.0))
def stick(img,size,x,z,y,col):o=decal(img,size,(x,y,z),(math.radians(90),0,0),col,.9);return o
stick('deepseek.png',1.05,-1.3,2.35,.24,'#efe0bd')
# the village listens
def head(x,z,s,k,m,y):
    hats=[[(-.95,.55),(-.35,.62),(-.3,1.35),(.4,1.3),(.42,.6),(1.0,.5),(1.0,.4),(.5,.35)],[(-.55,.35),(-.1,1.7),(.2,1.55),(.55,.3)],[(-.62,.3),(-.6,.75),(-.2,1.05),(.4,1.0),(.75,.55),(.55,.3)]][k]
    body=[(-1.35,-3)]+curve([(-1.35,-3),(-1.2,-1.3),(-.35,-.65)],5)+curve([(-.35,-.65),(-.6,-.2),(-.5,.35)],4)+hats+curve([(.5,.3),(.55,-.25),(.3,-.65)],4)+curve([(.3,-.65),(1.2,-1.3),(1.4,-3)],5)
    layer(body,y,m,s,(x,z))
ground=P('ground','#4b2a1c');layer([(-7,-3),(-7,1.15),(-4,1.0),(-1,1.2),(2,1.0),(7,1.25),(7,-3)],.75,ground)
layer([(x-4.7,z) for x,z in DOCTOR],-1.1,green,.44,(1.85,.45),mirror=True,holes=[circle(5.65-4.7,6.85,.36,20)])
stick('openai.png',.95,1.85,1.75,-1.16,'#efe0bd')
for a in[(-2.35,.95,.62,0),(-.85,.7,.6,2),(.45,.55,.6,1)]:head(*a,dusk,-1.9)
# the window we look through
arch=[(-7,-3),(7,-3),(7,15),(-7,15)];inn=[(-2.95,.5)]+[(-2.95,7.2)]+[( -2.95*math.cos(t),7.2+2.6*math.sin(t)) for t in[ k*math.pi/16 for k in range(17)]]+[(2.95,.5)]
def branch(side):
    pts=[]
    random.seed(9+side)
    for k in range(26):
        z=.3+k*.37;pts.append((side*(2.62+.12*math.sin(k*.45+side)),z))
    return pts
leaves=[(-7,-3),(7,-3),(7,15),(-7,15)]
hole=[(x,z) for x,z in branch(-1)]+[(-2.6,10.0),(-2.0,10.5),(-1.1,10.85),(0,11.0),(1.1,10.85),(2.0,10.5),(2.6,10.0)]+[(x,z) for x,z in reversed(branch(1))]
layer(leaves,-3.0,ink,holes=[hole],thick=.05)
light('AREA',(-4.5,-9,12),(0,1,4),1700,'#ffe6bf',1.6);light('AREA',(5,-10,5),(0,1,4),240,'#bcd0e6',3);render('B_papier')
