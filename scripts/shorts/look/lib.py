import bpy, bmesh, math, random, sys, os
from mathutils import Vector, noise
HERE=os.path.dirname(os.path.abspath(__file__))
WOLF=[(0.3,5.2),(0.45,5.75),(2.0,6.25),(3.2,6.8),(3.9,7.5),(4.2,8.0),(4.55,9.9),(5.5,8.2),(6.35,9.4),(6.6,7.8),(7.6,6.5),(7.25,6.5),(8.5,4.7),(8.05,4.8),(9.3,2.7),(8.8,2.9),(10,0),(3.0,0),(3.5,1.3),(2.9,1.35),(3.7,2.6),(3.1,2.75),(3.7,3.6),(2.6,3.35),(1.0,3.35),(0.75,3.85),(1.05,4.1),(1.2,4.5),(1.4,4.1),(2.95,4.55),(2.35,4.75),(2.2,4.3),(1.95,4.85),(1.3,4.95),(1.1,4.4),(0.85,5.0)]
def curve(pts,n=8):
    out=[]
    for i in range(len(pts)-1):
        p0=pts[max(0,i-1)];p1=pts[i];p2=pts[i+1];p3=pts[min(len(pts)-1,i+2)]
        for k in range(n):
            t=k/n
            out.append(tuple(0.5*(2*p1[a]+(p2[a]-p0[a])*t+(2*p0[a]-5*p1[a]+4*p2[a]-p3[a])*t*t+(3*p1[a]-p0[a]-3*p2[a]+p3[a])*t**3) for a in (0,1)))
    return out+[pts[-1]]
BEAK=curve([(6.35,7.3),(7.4,7.0),(8.7,6.1),(9.7,4.7)],8)+curve([(9.7,4.7),(8.4,5.35),(7.2,5.55),(6.2,5.5)],8)
DOCTOR=[(1,0)]+curve([(1.0,0),(1.5,2.4),(2.4,4.0),(3.5,4.9)],6)+[(3.3,6.2),(3.3,7.75)]+curve([(3.3,7.75),(2.2,7.7),(1.3,8.0)],5)+curve([(1.3,8.0),(2.4,8.15),(3.3,8.3)],5)+[(3.55,9.9),(6.05,9.9),(6.3,8.3)]+curve([(6.3,8.3),(7.4,8.15),(8.3,7.85)],5)+curve([(8.3,7.85),(7.2,7.6),(6.35,7.7)],5)+BEAK+[(6.0,4.9)]+curve([(6.0,4.9),(7.1,4.0),(8.0,2.4),(8.5,0)],6)
def reset(cam_loc,cam_to,lens=50,f=None,focus=None,samples=160,exposure=0,res=(1080,1920)):
    s=bpy.context.scene
    d=bpy.data.cameras.new('c');c=bpy.data.objects.new('c',d);s.collection.objects.link(c);s.camera=c
    c.location=cam_loc;c.rotation_euler=(Vector(cam_to)-Vector(cam_loc)).to_track_quat('-Z','Y').to_euler();d.lens=lens;d.sensor_fit='VERTICAL';d.sensor_height=36
    if f: d.dof.use_dof=True;d.dof.aperture_fstop=f;d.dof.focus_distance=(Vector(focus or cam_to)-Vector(cam_loc)).length
    r=s.render;r.engine='CYCLES';r.resolution_x,r.resolution_y=res;r.resolution_percentage=int(os.environ.get('PCT','40'))
    s.cycles.samples=int(os.environ.get('SPP','48'));s.cycles.use_denoising=True;s.cycles.use_adaptive_sampling=True;s.cycles.max_bounces=6
    s.view_settings.view_transform='AgX';s.view_settings.look='AgX - Medium High Contrast';s.view_settings.exposure=exposure
    w=bpy.data.worlds.new('w');s.world=w;w.use_nodes=True;return s
def world(col,strength):
    b=bpy.context.scene.world.node_tree.nodes['Background'];b.inputs[0].default_value=(*col,1);b.inputs[1].default_value=strength
def hexc(h):
    h=h.lstrip('#');return tuple(((int(h[i:i+2],16)/255+0.055)/1.055)**2.4 if int(h[i:i+2],16)>10 else int(h[i:i+2],16)/255/12.92 for i in (0,2,4))
class M:
    def __init__(s,name):
        s.m=bpy.data.materials.new(name);s.m.use_nodes=True;s.t=s.m.node_tree;s.p=s.t.nodes['Principled BSDF']
    def n(s,k,**inp):
        x=s.t.nodes.new(k)
        for a,b in inp.items(): x.inputs[a].default_value=b
        return x
    def l(s,a,b): s.t.links.new(a,b)
    def set(s,**k):
        for a,b in k.items(): s.p.inputs[a.replace('_',' ')].default_value=b
        return s
    def coords(s,scale=(1,1,1),kind='Object'):
        c=s.n('ShaderNodeTexCoord');m=s.n('ShaderNodeMapping');m.inputs['Scale'].default_value=scale;s.l(c.outputs[kind],m.inputs['Vector']);return m.outputs[0]
    def bump(s,h,strength=.3,dist=.02):
        b=s.n('ShaderNodeBump',Strength=strength,Distance=dist);s.l(h,b.inputs['Height']);s.l(b.outputs[0],s.p.inputs['Normal'])
def ramp(m,fac,stops):
    r=m.n('ShaderNodeValToRGB');e=r.color_ramp.elements
    while len(e)<len(stops): e.new(.5)
    for x,(p,c) in zip(e,stops): x.position=p;x.color=(*hexc(c),1)
    m.l(fac,r.inputs[0]);return r.outputs[0]
def wood(name,dark,mid,light,grain=(1,14,14),rough=.5,bump=.25,scale=2.2):
    m=M(name);v=m.coords(grain);a=m.n('ShaderNodeTexNoise',Scale=scale,Detail=9,Roughness=.62,Distortion=.8);m.l(v,a.inputs['Vector'])
    m.l(ramp(m,a.outputs[0],[(.3,dark),(.5,mid),(.72,light)]),m.p.inputs['Base Color']);m.set(Roughness=rough);m.bump(a.outputs[0],bump,.015);return m.m
def painted(name,col,wear='#7b5533',amount=.62,rough=.55):
    # old paint, rubbed off in places down to the wood
    m=M(name);v=m.coords();a=m.n('ShaderNodeTexNoise',Scale=5,Detail=10,Roughness=.72);m.l(v,a.inputs['Vector'])
    g=m.n('ShaderNodeNewGeometry');add=m.n('ShaderNodeMath');add.operation='ADD';s2=m.n('ShaderNodeMath');s2.operation='MULTIPLY';s2.inputs[1].default_value=.9
    sub=m.n('ShaderNodeMath');sub.operation='SUBTRACT';sub.inputs[1].default_value=.5
    m.l(g.outputs['Pointiness'],sub.inputs[0]);m.l(sub.outputs[0],s2.inputs[0]);s2.inputs[1].default_value=3.5
    m.l(a.outputs[0],add.inputs[0]);m.l(s2.outputs[0],add.inputs[1])
    c=ramp(m,add.outputs[0],[(amount,col),(amount+.025,wear)]);m.l(c,m.p.inputs['Base Color']);m.set(Roughness=rough);m.bump(a.outputs[0],.2,.012);return m.m
def felt(name,col):
    m=M(name);v=m.coords();a=m.n('ShaderNodeTexNoise',Scale=38,Detail=8,Roughness=.75);m.l(v,a.inputs['Vector'])
    r=hexc(col);mix=m.n('ShaderNodeMix');mix.data_type='RGBA';mix.inputs[6].default_value=(*[x*.55 for x in r],1);mix.inputs[7].default_value=(*[min(1,x*1.35) for x in r],1)
    m.l(a.outputs[0],mix.inputs[0]);m.l(mix.outputs[2],m.p.inputs['Base Color']);m.set(Roughness=1,Sheen_Weight=.7,Sheen_Roughness=.6);m.p.inputs['Sheen Tint'].default_value=(*[min(1,x*1.6+.05) for x in r],1);m.bump(a.outputs[0],.7,.02);return m.m
def obj(me,mat=None,loc=(0,0,0),rot=(0,0,0),scale=1,smooth=True):
    o=bpy.data.objects.new(me.name,me);bpy.context.scene.collection.objects.link(o);o.location=loc;o.rotation_euler=rot;o.scale=(scale,)*3 if not isinstance(scale,tuple) else scale
    if mat: me.materials.append(mat)
    if smooth:
        for p in me.polygons:p.use_smooth=True
    return o
def lathe(prof,seg=64,wob=0,seed=0,folds=0,fold_from=9,name='lathe'):
    v=[];f=[];n=len(prof)
    for i,(r,z) in enumerate(prof):
        for k in range(seg):
            a=2*math.pi*k/seg;d=0
            if wob:d+=wob*noise.noise(Vector((math.cos(a)*1.6+seed,math.sin(a)*1.6,z*1.6)))
            if folds and z<fold_from:d+=folds*(fold_from-z)*(math.sin(a*7+seed)+.5*math.sin(a*13+seed*2))
            q=max(.0001,r*(1+d));v.append((q*math.cos(a),q*math.sin(a),z))
    for i in range(n-1):
        for k in range(seg):f.append((i*seg+k,i*seg+(k+1)%seg,(i+1)*seg+(k+1)%seg,(i+1)*seg+k))
    me=bpy.data.meshes.new(name);me.from_pydata(v,[],f);me.update();return me
def flat(pts,thick=.05,holes=(),name='flat',bevel=0):
    cu=bpy.data.curves.new(name,'CURVE');cu.dimensions='2D';cu.fill_mode='BOTH';cu.extrude=thick/2;cu.bevel_depth=bevel
    for ring in [pts,*holes]:
        sp=cu.splines.new('POLY');sp.points.add(len(ring)-1)
        for p,(x,y) in zip(sp.points,ring):p.co=(x,y,0,1)
        sp.use_cyclic_u=True
    return cu
def light(kind,loc,to,energy,col,size=1,size_y=None):
    d=bpy.data.lights.new('l',kind);o=bpy.data.objects.new('l',d);bpy.context.scene.collection.objects.link(o);o.location=loc
    o.rotation_euler=(Vector(to)-Vector(loc)).to_track_quat('-Z','Y').to_euler();d.energy=energy;d.color=hexc(col)
    if kind=='AREA':
        d.size=size
        if size_y:d.shape='RECTANGLE';d.size_y=size_y
    elif kind!='SUN':d.shadow_soft_size=size
    return o
def box(dim,loc,mat,rot=(0,0,0),bev=.02):
    bm=bmesh.new();bmesh.ops.create_cube(bm,size=1)
    for v in bm.verts:v.co=Vector((v.co.x*dim[0],v.co.y*dim[1],v.co.z*dim[2]))
    if bev:bmesh.ops.bevel(bm,geom=bm.edges[:],offset=bev,segments=3,affect='EDGES')
    me=bpy.data.meshes.new('box');bm.to_mesh(me);return obj(me,mat,loc,rot,smooth=False)
def sphere(r,mat,loc,scale=(1,1,1)):
    bm=bmesh.new();bmesh.ops.create_uvsphere(bm,u_segments=48,v_segments=32,radius=r);me=bpy.data.meshes.new('s');bm.to_mesh(me);return obj(me,mat,loc,scale=scale)
def render(name):
    s=bpy.context.scene;s.render.image_settings.file_format='PNG';s.render.filepath=os.path.join(HERE,'out',name+'.png');bpy.ops.render.render(write_still=True)
def decal(img,size,loc,rot,col,rough=.5,metal=0,name='decal'):
    m=M(name);t=m.n('ShaderNodeTexImage');t.image=bpy.data.images.load(os.path.join(HERE,'tex',img));m.l(t.outputs['Alpha'],m.p.inputs['Alpha']);m.set(Roughness=rough,Metallic=metal);m.p.inputs['Base Color'].default_value=(*hexc(col),1)
    me=bpy.data.meshes.new('d');s=size/2;me.from_pydata([(-s,-s,0),(s,-s,0),(s,s,0),(-s,s,0)],[],[(0,1,2,3)]);uv=me.uv_layers.new();
    for l,c in zip(uv.data,[(0,0),(1,0),(1,1),(0,1)]):l.uv=c
    return obj(me,m.m,loc,rot,smooth=False)
bpy.ops.wm.read_factory_settings(use_empty=True)
