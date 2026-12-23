"""The voices of a short, from stories/<match>_voices.json and cast.json, one line at a time (a voice drifts over several).
<folder>/venv/bin/python tools/voices.py <folder> <match> [--lang en] [--only 3,211] [--takes 3] [--redo] [--hear]
Several takes of each line are written down again by a recogniser; the one heard best is kept, trimmed, in voix/<match>/.
--hear: chooses again among the takes already there, without making new ones.
Prints what was heard and when each word starts (as a share of the voice): the cuts of the subtitles in texts/<match>.json."""
import argparse,json,os,re,subprocess,sys,difflib
import numpy as np
os.environ['HF_HUB_DISABLE_XET']='1'   # before anything loads huggingface_hub
HERE=os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
p=argparse.ArgumentParser();p.add_argument('folder');p.add_argument('match');p.add_argument('--lang',default='en');p.add_argument('--only');p.add_argument('--takes',type=int,default=3);p.add_argument('--redo',action='store_true');p.add_argument('--hear',action='store_true')
a=p.parse_args();LANGUAGE={'en':'English','fr':'French','de':'German','es':'Spanish','it':'Italian','pt':'Portuguese'}[a.lang]
cast=json.load(open(f'{HERE}/cast.json',encoding='utf8'));suffix='' if a.lang=='en' else '_'+a.lang
own=f'{HERE}/stories/{a.match}_voices{suffix}.json'
if os.path.exists(own):lines=json.load(open(own,encoding='utf8'))
else:   # from the texts: "voices" says who speaks and how (the storyteller otherwise), "say" how a text is read when it is not as written
    t=json.load(open(f'{HERE}/texts/{a.match}.json',encoding='utf8'))[a.lang];clean=lambda x:re.sub(r'<[^>]+>|[“”\[\]]','',x if isinstance(x,str) else x[0]).replace('…','...')
    lines={i:dict(who=t.get('voices',{}).get(i,['narrator'])[0],text=t.get('say',{}).get(i) or ' '.join(clean(x) for x in l),acting=(t.get('voices',{}).get(i,['',''])+[''])[1]) for i,l in t['lines'].items()}
out=f'{HERE}/voix/{a.match}';work=f'{a.folder}/takes/{a.match}-{a.lang}';os.makedirs(out,exist_ok=True);os.makedirs(work,exist_ok=True)
ids=a.only.split(',') if a.only else list(lines);final=lambda i:f'{out}/{a.match}-{i}-{a.lang}.wav'
ids=[i for i in ids if a.redo or a.only or not os.path.exists(final(i))]
import torch,soundfile as sf
from qwen_tts import Qwen3TTSModel
torch.set_num_threads(os.cpu_count() or 4)
def takes(todo,make):
    for i in todo:
        for k in range(a.takes):
            torch.manual_seed(100+k);w,sr=make(lines[i],dict(language=LANGUAGE,temperature=.75,top_p=.9,max_new_tokens=int(60+3.2*len(lines[i]['text']))));sf.write(f'{work}/{i}_{k}.wav',w[0],sr);print('take',i,k,round(len(w[0])/sr,1),'s',flush=True)
told=[i for i in ids if not a.hear and lines[i]['who']=='narrator'];said=[i for i in ids if not a.hear and i not in told]
if said:
    m=Qwen3TTSModel.from_pretrained(f'{a.folder}/VoiceDesign',device_map='cpu',dtype=torch.float32)
    takes(said,lambda l,o:m.generate_voice_design(text=l['text'],instruct=' '.join((cast['manner'].get(a.lang,cast['manner']['en']),cast[l['who']],l.get('acting',''))),**o));del m
if told:
    m=Qwen3TTSModel.from_pretrained(f'{a.folder}/Base',device_map='cpu',dtype=torch.float32);r=cast['narrator'][a.lang];v=m.create_voice_clone_prompt(ref_audio=f"{HERE}/{r['wav']}",ref_text=r['text'])
    takes(told,lambda l,o:m.generate_voice_clone(text=l['text'],voice_clone_prompt=v,**o));del m
from faster_whisper import WhisperModel
ear=WhisperModel('small',device='cpu',compute_type='int8')
def hear(f):
    x=np.frombuffer(subprocess.run(['ffmpeg','-loglevel','error','-i',f,'-ac','1','-ar','16000','-f','f32le','-'],capture_output=True,check=True).stdout,np.float32)
    s,_=ear.transcribe(x,language=a.lang,word_timestamps=True);return [w for y in s for w in y.words],len(x)/16000
words_file=f'{out}/words-{a.lang}.json';WORDS=json.load(open(words_file)) if os.path.exists(words_file) else {}
flat=lambda t:re.sub(r'[^\w ]','',t.lower().replace('-',' ')).split()
for i in ids:
    best=None
    for k in range(a.takes):
        w,d=hear(f'{work}/{i}_{k}.wav');same=difflib.SequenceMatcher(None,flat(lines[i]['text']),flat(' '.join(x.word for x in w))).ratio();score=same+.3*(np.mean([x.probability for x in w]) if w else 0)-.02*max(0,d-len(lines[i]['text'])/12)
        if best is None or score>best[0]:best=(score,k,same)
    subprocess.run(['ffmpeg','-y','-loglevel','error','-i',f'{work}/{i}_{best[1]}.wav','-af','silenceremove=start_periods=1:start_threshold=-45dB,silenceremove=stop_periods=-1:stop_duration=0.3:stop_threshold=-42dB,loudnorm=I=-18:TP=-2','-ac','1','-ar','44100','-c:a','pcm_s16le',final(i)],check=True)
    w,d=hear(final(i));WORDS[i]=[[x.word.strip(),round(float(x.start/d),3)] for x in w];json.dump(WORDS,open(words_file,'w'),ensure_ascii=False);print(f"{i} take {best[1]} {d:.1f}s {'ok' if best[2]>.85 else 'CHECK'} | "+' '.join(f'{x.word.strip()}@{x.start/d:.2f}' for x in w),flush=True)
