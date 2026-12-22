import sys,time,torch,soundfile as sf,os
from qwen_tts import Qwen3TTSModel
torch.set_num_threads(4)
m=Qwen3TTSModel.from_pretrained('qwen',device_map='cpu',dtype=torch.bfloat16 if os.environ.get('BF') else torch.float32)
N="Autour de la table, six intelligences artificielles. Parmi elles... un loup-garou."
D="Je suis le Docteur ! Je t'ai protégé cette nuit... c'est pour ça que personne n'est mort."
G="DeepSeek qui se dit Docteur... ça explique l'absence de mort..."
V={
'narr_A':(N,"Native French speaker from France. A man in his sixties, deep warm gravelly voice, an old storyteller speaking low by a fireplace. Slow, intimate, with real pauses and audible breaths, amused and slightly ominous."),
'narr_B':(N,"Native French speaker from France. A woman in her forties, low husky voice, confiding a secret in a near whisper, very close to the microphone, mysterious, natural breaths, unhurried."),
'narr_C':(N,"Native French speaker from France. A man in his thirties, natural conversational voice like a friend hosting a board game night, lively, a smile in the voice, spontaneous, not a professional announcer."),
'deep_A':(D,"Native French speaker from France. A man in his forties, smooth charming baritone, a liar who is too sure of himself. Theatrical, warm on the surface, falsely sincere, emphasises 'Docteur'."),
'deep_B':(D,"Native French speaker from France. A nervous young man who is lying and improvising, speaks a little too fast, slight tremble, hesitations and quick breaths, trying hard to be believed."),
'deep_C':(D,"Native French speaker from France. An elderly man, raspy sly voice, slow and insinuating, an unsettling smile, theatre villain but restrained."),
'gpt_A':(G,"Native French speaker from France. A thoughtful woman in her thirties thinking out loud to herself, quiet, hesitant at first, then slowly convinced. Natural, soft, small breaths."),
'gpt_B':(G,"Native French speaker from France. A naive good-natured middle-aged man muttering to himself, puzzled, then relieved to have understood, a bit slow, endearing."),
}
V['full_narr']=("Autour de la table, six intelligences artificielles. Parmi elles... un loup-garou.\n\nCette nuit, le loup attaque Claude.\n\nMais GPT, le Docteur, le sauve.\n\nLe village vote contre GPT.\n\nC'était le vrai Docteur.",V['narr_A'][1]+" Leaves a silence of one full second between the sentences.")
V['full_deep']=(D+"\n\nOui... j'ai bluffé en me disant Docteur. C'était la panique !",V['deep_A'][1]+" After a long silence, in the second paragraph he has been caught: lower voice, a guilty nervous chuckle.")
for k in sys.argv[1:] or V:
    t=time.time();torch.manual_seed(7);w,sr=m.generate_voice_design(text=V[k][0],instruct=V[k][1],language='French');sf.write(f'cast/{k}.wav',w[0],sr);print(k,round(len(w[0])/sr,1),'s audio in',round(time.time()-t),flush=True)
