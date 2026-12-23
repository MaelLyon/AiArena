"""What a viewer sees and hears in a short, shot by shot, to have it read by someone who knows nothing of it.
STORY=<name> python3 tools/script.py"""
import sys,os,json
sys.path.insert(0,os.path.dirname(os.path.dirname(os.path.abspath(__file__))));import plan
ROLE=dict(wolf='The Werewolf',doctor='The Doctor',hunter='The Hunter',seer='The Seer',witch='The Witch',girl='The Little Girl',fox='The Fox',crow='The Crow',elder='The Elder',cupid='Cupid',villager='The Villager',idiot='The Idiot',back='?')
NAME=dict(anthropic='Claude',openai='GPT',deepseek='DeepSeek',gemini='Gemini',mistral='Mistral',gpt='GPT')
def who(w):
    if not w:return 'no name'
    if ':' in w:a,_,b=w.partition(':');return NAME[a]+f' (label: "{b}")'
    a,_,b=w.partition('_');n='Old ChatGPT' if w=='gpt_old' else NAME.get(a,a);return n+({'2':' (label: "the other one")','3':' (label: "another one")'}.get(b,''))
print('TITLE:',json.load(open(f'{plan.HERE}/publish/{plan.STORY}.json'))['title']);t=0
for s in plan.KIT:
    see=[]
    for i,c in s.cards.items():
        d='torn card '+ROLE[c['face']] if c['was_torn'] else 'face-down card' if c['down'] or c['face']=='back' else 'card '+ROLE[c['face']]
        if c['flips']:d+=(' that turns and shows '+ROLE[c['face']]) if c['down'] else ' that turns face down'
        n=len(c['stones']);d+=f', {n} black vote stones' if n else '';d+=', a heart seal' if c['hearts'] else '';d+=', it gets torn' if c['tear'] and not c['was_torn'] else ''
        see.append(f"{who(c['who'])}: {d}")
    if s.medals:see.append('gold medal on '+' then '.join(who(s.cards[i]['who']) for _,i in s.medals))
    if s.pours:see.append('a bottle pours '+('a purple poison' if s.pours[0][3]=='poison' else 'a green potion'))
    if s.arrows:see.append('an arrow hits a card')
    print(f"\n[{t:.0f}s] SCREEN: "+' | '.join(see));t+=s.length
    for v,label,thought,_ in s.subs:
        say=plan.TEXT.get('voices',{}).get(v.i,['narrator'])[0];speaker=next((who(s.cards[c]['who']) for c in s.cards for a,b in s.cards[c]['talk'] if abs(a-v.t)<.01),None)
        text=' '.join(x[0] for x in plan.LINES[v.i]);print(f"  {'Narrator' if say=='narrator' else (speaker or say.rstrip(' 0123456789'))+(' (thinking)' if thought else '')}: {text}")
