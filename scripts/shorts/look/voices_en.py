import time,torch,soundfile as sf
from qwen_tts import Qwen3TTSModel
torch.set_num_threads(3)
def save(n,w,sr,t):sf.write(f'en/{n}.wav',w,sr);print(n,round(len(w)/sr,1),'s in',round(time.time()-t),flush=True)
S="Native English speaker, real film acting and not an announcer. Restrained and believable, normal speaking pace, close to the microphone. "
D=S+"American man in his early forties, warm smooth baritone. "
N0="Six AIs around a table. One of them is a werewolf."
J=[('ref',N0,"Native British English speaker. A man in his sixties, deep warm gravelly voice, an old storyteller speaking low by a fireplace, intimate, slightly ominous, amused. Steady lively pace, not slow, short pauses only."),
('ds1',"I'm the Doctor. I protected you last night, which is why nobody died.",D+"He is lying calmly to a friend's face, reassuring and quiet, perfectly natural, no laughing."),
('ds2',"Yes, I bluffed Doctor. That was panic.",D+"He has just been caught. He sighs and admits it, embarrassed, quickly, in a lower voice, almost apologising."),
('gpt',"DeepSeek's Doctor claim... explains the no-kill.",S+"A bright woman in her early thirties thinking to herself in a low voice: intrigued, then satisfied to have understood. Quick and light, not sleepy.")]
m=Qwen3TTSModel.from_pretrained('qwen',device_map='cpu',dtype=torch.float32)
for k in range(3):
    for n,x,i in J:
        t=time.time();torch.manual_seed(100+k);w,sr=m.generate_voice_design(text=x,instruct=i,language='English',temperature=.75,top_p=.9,max_new_tokens=140);save(f'{n}_{k}',w[0],sr,t)
print('DESIGN DONE',flush=True)
