from lib import *
reset((.38,-11.4,3.2),(.38,0,2.7),46,f=2.2,focus=(0,-1.7,1.6),exposure=.2);world(hexc('#223044'),.10)
table=wood('table','#1c0f08','#4a2c18','#7d5230',grain=(9,.7,9),rough=.42,bump=.4,scale=1.3)
for i in range(-6,7): box((1.18,14,.3),(i*1.2+.1,0,-.15),table,bev=.025)
wall=M('wall');v=wall.coords();a=wall.n('ShaderNodeTexNoise',Scale=1.1,Detail=12,Roughness=.65);wall.l(v,a.inputs['Vector']);wall.l(ramp(wall,a.outputs[0],[(.25,'#9c8565'),(.75,'#b59b74')]),wall.p.inputs['Base Color']);wall.set(Roughness=.95);wall.bump(a.outputs[0],.5,.08)
box((16,.2,14),(0,3.1,6),wall.m,bev=0)
bare=wood('bare','#8a5c34','#c79560','#e2bb86',grain=(5,5,1),rough=.45,bump=.12,scale=2)
ink=M('ink').set(Roughness=.35);ink.p.inputs['Base Color'].default_value=(.008,.006,.005,1)
def peg(x,y,turn,col,logo,hat=None,hatcol='#222222',s=1.0,seed=0,la=0):
    root=bpy.data.objects.new('r',None);bpy.context.scene.collection.objects.link(root)
    parts=[]
    body=[(0,0),(.55,0),(.6,.04),(.6,.1),(.56,.5),(.47,.95),(.36,1.25),(.27,1.38),(.0,1.42)]
    parts.append(obj(lathe(curve(body,5),72),painted('p'+col,col,amount=.63)))
    parts.append(sphere(.43,bare,(0,0,1.72),(1,1,.98)))
    for e in(-.145,.145):parts.append(sphere(.042,ink.m,(e,-.405,1.78),(1,.5,1.25)))
    # a felt scarf
    parts.append(obj(lathe(curve([(.25,1.3),(.4,1.28),(.44,1.36),(.38,1.45),(.25,1.46)],5),72,wob=.12,seed=seed),felt('s'+hatcol,hatcol)))
    if logo:parts.append(decal(logo+'.png',.62,(.575*math.sin(la),-.575*math.cos(la),.68),(math.radians(82),0,la),'#ead9b8',.6))
    if hat=='hood':parts.append(obj(lathe(curve([(.0,2.62),(.07,2.5),(.2,2.25),(.36,2.05),(.47,1.86),(.5,1.84)],6),72,wob=.12,seed=seed),felt('h'+hatcol,hatcol)))
    if hat=='brim':
        parts.append(obj(lathe(curve([(0,2.5),(.28,2.5),(.33,2.44),(.36,2.08),(.42,2.03),(.68,2.05),(.7,2.02),(.4,1.95)],5),72,wob=.05,seed=seed),felt('h'+hatcol,hatcol)))
    if hat=='flat':parts.append(obj(lathe(curve([(0,2.25),(.35,2.22),(.52,2.1),(.47,1.98),(.4,1.96)],5),72,wob=.08,seed=seed),felt('h'+hatcol,hatcol)))
    if hat=='doctor':
        parts.append(obj(lathe(curve([(0,2.62),(.3,2.62),(.33,2.56),(.35,2.08),(.4,2.03),(.86,2.0),(.88,1.97),(.4,1.97)],5),72,wob=.03,seed=seed),felt('h'+hatcol,hatcol)))
        beak=lathe(curve([(.17,0),(.16,.25),(.1,.6),(.0,.95)],6),32);b=obj(beak,wood('beak','#b39a70','#d9c49a','#efe0bd',rough=.6),(0,-.33,1.66),(math.radians(102),0,0));parts.append(b)
    for p in parts:p.parent=root
    root.location=(x,y,0);root.rotation_euler=(0,0,turn);root.scale=(s,)*3;return parts
liar=peg(-.62,-.9,.12,'#24395c','deepseek','brim','#2b2b33',1.12,1)
peg(-2.15,.95,.5,'#a5562c','anthropic','flat','#6d3a22',1,2)
peg(.62,1.5,-.15,'#b98a2b','mistral','hood','#5d2020',1,3)
peg(-2.75,1.7,.6,'#5d6b4a',None,'hood','#3b4a33',1,5)
peg(2.6,1.2,-.7,'#6b5a7a','gemini','flat','#40364d',1,4)
# the real Doctor, close to us, seen from behind: it is listening
peg(1.72,-2.5,-1.3,'#3d7a64','openai','doctor','#26262b',1.02,6,.95)
# its flask
glass=M('glass').set(Roughness=.02,Transmission_Weight=1,IOR=1.45);glass.p.inputs['Base Color'].default_value=(.75,.9,.8,1)
obj(lathe(curve([(0,.0),(.2,.0),(.27,.1),(.24,.3),(.1,.45),(.09,.62),(.13,.66),(.08,.68)],6),48),glass.m,(.5,-3.6,0));sphere(.09,bare,(.5,-3.6,.7),(1,1,1.1))
liq=M('liq').set(Roughness=.1,Transmission_Weight=.6);liq.p.inputs['Base Color'].default_value=(*hexc('#a3251c'),1);obj(lathe(curve([(0,.02),(.18,.02),(.24,.1),(.22,.25),(0,.26)],5),48),liq.m,(.5,-3.6,0))
# the key light, low; the liar's shadow on the wall is cut out as a wolf
cut=flat([((x-5.6)*.262,y*.262) for x,y in WOLF],.02);w=obj_cut=bpy.data.objects.new('w',cut);bpy.context.scene.collection.objects.link(w)
w.location=(-.1,-.5,.95);w.rotation_euler=(math.radians(90),0,0);w.visible_camera=False;w.visible_diffuse=False;w.visible_glossy=False;w.visible_transmission=False
for p in liar:p.visible_shadow=False
light('SPOT',(-.5,-6.2,.62),(-.1,3,3.3),2300,'#ffcf9c',.05).data.spot_size=math.radians(75)
light('AREA',(-5,-3,5),(0,0,1),120,'#ffe2c0',2);light('AREA',(5,1,4.5),(0,0,1.4),150,'#8fb0dc',1.5)
light('AREA',(3.6,-5.5,3.4),(1.5,-2.5,1.3),70,'#a9c4e6',1.2)
render('A_bois')
