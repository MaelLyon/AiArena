"""A match to read: who plays what, then everything said, thought, voted, by item number.
python3 -I read_match.py <shorts-data folder> [match]   (without a match: the list of matches)"""
import json,sys
D=sys.argv[1];L=json.load(open(D+'/matches.json'))
if len(sys.argv)<3:
    for m in L:print(m['number'],m.get('endedAt','')[:16],m.get('outcome'),f"{m['players']} players",','.join(sorted({x.split(':')[1] for x in m['models']})))
    sys.exit()
m=next(x for x in L if x['number']==int(sys.argv[2]));t=json.load(open(f"{D}/matches/{m['id']}.json"));N={s['seat']:s for s in t['seats']}
f=lambda i:'' if i is None else f"{N[i]['name']}({N[i].get('role','?')}/{N[i]['model'].split(':')[1]})"
print('Match',t['number'],t.get('outcome'),t.get('reason'),'| language',t['seats'][0]['language'])
for s in t['seats']:print(f"  {s['name']}: {s.get('role')} played by {s['model']}")
skip={'player_ready','player_unready','message_interrupted','role_assigned','discussion_started','discussion_ended'}
for i in t['items']:
    if 'event' in i:
        e=i['event']
        if e['type'] not in skip:print(f"{i['index']} {e['phase']}{e['round']} {e['type']} {f(e.get('actor'))} -> {f(e.get('target'))} {e.get('text') or e.get('data') or ''}")
    elif i['decision'].get('thought'):
        d=i['decision'];print(f"   {i['index']} ~{f(d['actor'])} {d['kind']} THINKS {d['thought']}")
