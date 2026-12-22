import json,subprocess
C=[('narr_A','S7','Conteur A','vieux conteur au coin du feu'),('narr_B','S7','Conteur B','une femme, tout bas'),('narr_C','S7','Conteur C','un ami qui anime la soirée'),
('deep_A','S1','DeepSeek A','menteur sûr de lui'),('deep_B','S1','DeepSeek B','menteur nerveux'),('deep_C','S1','DeepSeek C','vieux rusé'),('gpt_A','S3','GPT A','réfléchie, à voix basse'),('gpt_B','S3','GPT B','brave homme naïf')]
json.dump([dict(top=a+f'<div style="position:static;font-size:52px;color:#f6ead0">{b}</div>') for _,_,a,b in C],open('subs.json','w'));subprocess.run(['node','subs.cjs'],check=True)
from PIL import Image
L=[]
for k,(w,im,_,_) in enumerate(C):
    i=Image.open(f'out/{im}.png').convert('RGB').resize((1080,1920));i=Image.blend(i,Image.new('RGB',i.size),.35);s=Image.open(f'sub{k}.png');i.paste(s,(0,0),s);i.save(f'cz{k}.png')
    subprocess.run(['ffmpeg','-y','-loglevel','error','-loop','1','-framerate','24','-i',f'cz{k}.png','-i',f'../tts/cast/{w}.wav','-af','loudnorm=I=-18:TP=-2,adelay=700:all=1,apad=pad_dur=0.6','-ar','44100','-ac','1','-shortest','-c:v','libx264','-preset','veryfast','-tune','stillimage','-pix_fmt','yuv420p','-c:a','aac','-b:a','160k',f'cz{k}.mp4'],check=True);L.append(f"file 'cz{k}.mp4'")
open('cz.txt','w').write('\n'.join(L));subprocess.run('ffmpeg -y -loglevel error -f concat -safe 0 -i cz.txt -c copy -movflags +faststart out/casting-voix.mp4',shell=True,check=True)
