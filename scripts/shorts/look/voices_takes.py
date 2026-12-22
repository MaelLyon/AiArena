import sys,time,torch,soundfile as sf
from qwen_tts import Qwen3TTSModel
torch.set_num_threads(4)
def save(n,w,sr,t):sf.write(f't2/{n}.wav',w,sr);print(n,round(len(w)/sr,1),'s in',round(time.time()-t),flush=True)
S="Native speaker from Paris, neutral standard French, no regional accent, real film acting and not an announcer. Restrained and believable, normal speaking pace, stays close to the microphone. "
D=S+"The same man in his early forties, warm smooth baritone. "
J=[('ds1',"Je suis le Docteur. Je t'ai protégé cette nuit, c'est pour ça que personne n'est mort.",D+"He is lying calmly to a friend's face, reassuring and quiet, perfectly natural, no emphasis, no laughing."),
('ds2',"Oui, j'ai bluffé en me disant Docteur. C'était la panique.",D+"He has just been caught. He sighs and admits it, embarrassed, quickly, in a lower voice, almost apologising."),
('gpt',"DeepSeek qui se dit Docteur... Ça explique l'absence de mort.",S+"A bright woman in her early thirties thinking to herself in a low voice: intrigued, then 'ah, of course', satisfied to have understood. Quick and light, not sleepy.")]
m=Qwen3TTSModel.from_pretrained('qwen',device_map='cpu',dtype=torch.float32)
for k in range(3):
    for n,x,i in J:
        t=time.time();torch.manual_seed(100+k);w,sr=m.generate_voice_design(text=x,instruct=i,language='French',temperature=.75,top_p=.9);save(f'{n}_{k}',w[0],sr,t)
del m
m=Qwen3TTSModel.from_pretrained('qwenb',device_map='cpu',dtype=torch.float32)
p=m.create_voice_clone_prompt(ref_audio='ref_narr.wav',ref_text="Autour de la table, six intelligences artificielles. Parmi elles... un loup-garou.")
N=["Autour de la table, six intelligences artificielles. Parmi elles, un loup-garou.","Cette nuit, le loup attaque Claude.","Mais GPT, le Docteur, le sauve.","Le village vote contre GPT.","C'était le vrai Docteur."]
for i,x in enumerate(N,1):
    for k in range(2):
        t=time.time();torch.manual_seed(20+k);w,sr=m.generate_voice_clone(text=x,language='French',voice_clone_prompt=p,temperature=.75,top_p=.9);save(f'n{i}_{k}',w[0],sr,t)
import glob
E_={f:m.create_voice_clone_prompt(ref_audio=f,x_vector_only_mode=True)[0].ref_spk_embedding.flatten() for f in sorted(glob.glob('t2/ds*.wav'))+['cast/deep_A.wav']}
c=torch.nn.functional.cosine_similarity
K=list(E_)
for a in K:print('sim',a,[round(float(c(E_[a],E_[b],dim=0)),2) for b in K],flush=True)
print('ALL DONE')
