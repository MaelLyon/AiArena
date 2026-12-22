import json,subprocess,os,wave
from PIL import Image
V='../voices/23-%d-fr.wav';dur=lambda i:(lambda w:w.getnframes()/w.getframerate())(wave.open(V%i))
a,b,c=dur(197),dur(198),dur(241)
# (image, seconds, subtitle)
cut=[('S1',.25+a*.27,dict(text='« Je suis le Docteur :')),('S1',a*.33,dict(text='je t’ai protégé cette nuit,')),('S2',a*.40+.9,dict(text='c’est pour ça que personne n’est mort. »')),
('S3',.9,dict()),('S3',b*.5,dict(thought=1,text='« [DeepSeek] qui se dit Docteur,')),('S3',b*.5+.5,dict(thought=1,text='ça explique l’absence de mort… »'))]
votes=[(f'S4{n}',.22,dict()) for n in range(1,8)]
cut+=votes+[('S47',.9,dict(text='7 votes contre GPT')),('S5',2.2,dict(text='Éliminé. C’était le vrai Docteur.')),
('S6',.35+c*.52,dict(top='Le lendemain',text='« Oui, j’ai bluffé en me disant Docteur ;')),('S6',c*.48+1.0,dict(top='Le lendemain',text='c’était la panique. »'))]
json.dump([x[2] for x in cut],open('subs.json','w'));subprocess.run(['node','subs.cjs'],check=True)
F=24;at=0;rows=[];start={}
for k,(im,s,_) in enumerate(cut):
    g=im[:2];start.setdefault(g,at);rows.append((im,g,at,at+s,k));at+=s
end={g:max(r[3] for r in rows if r[1]==g) for g in start};total=at
beats=[dict(type='line',at=0,seconds=end['S2'],wolf=True,voice=dict(**{'from':.25},seconds=a,file=os.path.abspath(V%197))),
dict(type='line',at=start['S3'],seconds=end['S3']-start['S3'],thought=True,voice=dict(**{'from':.9},seconds=b,file=os.path.abspath(V%198))),
dict(type='votes',at=start['S4'],seconds=7*.22/.72,voters=list(range(7))),dict(type='reveal',at=start['S5']-.5,seconds=2),
dict(type='line',at=start['S6'],seconds=end['S6']-start['S6'],wolf=True,voice=dict(**{'from':.35},seconds=c,file=os.path.abspath(V%241)))]
json.dump(dict(beats=beats,seconds=total),open('play.json','w'))
open('snd.mjs','w').write("import {playSound} from '/home/user/AiArena/scripts/shorts/theatre/sound.mjs';import fs from 'fs';fs.writeFileSync('snd.wav',playSound(JSON.parse(fs.readFileSync('play.json'))))");subprocess.run(['node','snd.mjs'],check=True)
p=subprocess.Popen(['ffmpeg','-y','-loglevel','error','-f','rawvideo','-pix_fmt','rgb24','-s','1080x1920','-r',str(F),'-i','-','-i','snd.wav','-c:v','libx264','-preset','veryfast','-crf','20','-pix_fmt','yuv420p','-c:a','aac','-shortest','-movflags','+faststart','out/cartes-brouillon.mp4'],stdin=subprocess.PIPE)
imgs={};done=set();subs=[Image.open(f'sub{k}.png') for k in range(len(cut))]
for f in range(int(total*F)):
    t=f/F;im,g,_,_,k=next(r for r in rows if t<r[3])
    if im not in imgs:imgs[im]=Image.open(f'out/{im}.png').convert('RGB').resize((1080,1920),Image.LANCZOS)
    up={'S2':130,'S3':150}.get(im,0)
    if up and im not in done:
        done.add(im);src=imgs[im];n=Image.new('RGB',(1080,1920));n.paste(src.crop((0,up,1080,1920)),(0,0));n.paste(src.crop((0,1920-up,1080,1920)).transpose(Image.FLIP_TOP_BOTTOM),(0,1920-up));imgs[im]=n
    z=1+.05*(t-start[g])/(end[g]-start[g]);w,h=1080/z,1920/z;x,y=(1080-w)/2,(1920-h)*.45
    fr=imgs[im].transform((1080,1920),Image.BICUBIC,resample=Image.BICUBIC,data=None) if False else imgs[im].resize((1080,1920),Image.BICUBIC,box=(x,y,x+w,y+h))
    fr.paste(subs[k],(0,0),subs[k])
    if f in [int((r[2]+r[3])/2*F) for r in rows if r[0] in('S1','S2','S3','S47','S5','S6')]:fr.save(f'out/key_{k:02d}.png')
    p.stdin.write(fr.tobytes())
p.stdin.close();p.wait();print(total)
