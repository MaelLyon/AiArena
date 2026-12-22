import sys;exec(open('takes_en.py').read().split("S=\"Native")[0])
m=Qwen3TTSModel.from_pretrained('qwenb',device_map='cpu',dtype=torch.float32)
p=m.create_voice_clone_prompt(ref_audio=f'en/ref_{sys.argv[1]}.wav',ref_text="Six AIs around a table. One of them is a werewolf.")
N=["Six AIs around a table. One of them is a werewolf.","Tonight, the wolf attacks Claude.","But GPT, the Doctor, saves Claude.","The village votes against GPT.","It was the real Doctor.","This time, the village found the wolf."]
for i,x in enumerate(N,1):
    for k in range(2):
        t=time.time();torch.manual_seed(20+k);w,sr=m.generate_voice_clone(text=x,language='English',voice_clone_prompt=p,temperature=.75,top_p=.9,max_new_tokens=110);save(f'n{i}_{k}',w[0],sr,t)
print('CLONE DONE',flush=True)
import glob
F=sorted(glob.glob('en/ds*.wav'))
E_={f:m.create_voice_clone_prompt(ref_audio=f,x_vector_only_mode=True)[0].ref_spk_embedding.flatten() for f in F}
for a in F:print('sim',a,[round(float(torch.nn.functional.cosine_similarity(E_[a],E_[b],dim=0)),2) for b in F],flush=True)
