"""TikTok through Buffer, from GitHub Actions only (the secret BUFFER_API_KEY lives there). Standard library only.
TikTok refuses its own API to tools made for one account; Buffer is approved by TikTok. See ../TIKTOK.md.
tiktok.py check                         the TikTok account linked to Buffer, what is drafted, planned and sent
tiktok.py text <texts.json>             the caption, without sending anything
tiktok.py draft <video> <texts.json>              a draft in Buffer: nothing reaches TikTok
tiktok.py plan <video> <texts.json> <time>        public on TikTok at that time (2026-12-28T17:00:00Z)
tiktok.py move <texts.json> <time>       another time for a short already planned; "now", public at once
tiktok.py fill <folder of short-<n>.mp4>          sends what tiktok_plan.json lists while Buffer has room (10 planned, free plan)
tiktok.py stats                         the figures of the shorts already out"""
import base64,datetime,json,os,sys,urllib.error,urllib.request
def call(url,data,**headers):
    key=os.environ.get('BUFFER_API_KEY','').strip()
    if not key:sys.exit('Missing secret: BUFFER_API_KEY')
    r=urllib.request.Request(url,data,{'Authorization':'Bearer '+key,'User-Agent':'shorts/1.0',**{k.replace('_','-'):v for k,v in headers.items()}},method='POST')
    try:
        with urllib.request.urlopen(r,timeout=300) as a:return json.load(a)
    except urllib.error.HTTPError as e:sys.exit(f'Buffer {e.code}: {e.read().decode(errors="replace")[:800]}')
def ask(query,**variables):
    d=call('https://api.buffer.com',json.dumps(dict(query=query,variables=variables)).encode(),Content_Type='application/json')
    if d.get('errors'):sys.exit('Buffer: '+'; '.join(e.get('message','?') for e in d['errors']))
    return d['data']
def caption(t):
    """The YouTube texts, for TikTok: the title first, no link (dead in a caption), no #shorts, five hashtags at most.
    A "tiktok" text in publish/<short>.json replaces all of it."""
    if t.get('tiktok'):return t['tiktok']
    parts=[p.strip() for p in t['description'].split('\n\n')];tags=[]
    body=[p for p in parts if not p.startswith('#') and 'http' not in p]
    for p in parts:
        if p.startswith('#'):tags+=[w for w in p.split() if w.lower()!='#shorts']
    return '\n\n'.join([t['title'],*body,'Live 24/7 on Twitch: ai_arena_',' '.join(tags[:5])]).strip()
def account():
    orgs=ask('query{account{organizations{id name}}}')['account']['organizations']
    for o in orgs:
        for c in ask('query($i:ChannelsInput!){channels(input:$i){id name service isDisconnected isQueuePaused}}',i=dict(organizationId=o['id']))['channels']:
            if c['service']=='tiktok':
                for k,m in(('isDisconnected','disconnected: link TikTok again in Buffer'),('isQueuePaused','paused: nothing goes out until it is resumed in Buffer')):
                    if c[k]:print('Warning, the account is',m)
                return o['id'],c
    sys.exit('No TikTok account linked to Buffer yet.')
def posts(org,channel,status):
    q='query($i:PostsInput!){posts(first:50,input:$i){edges{node{id text status dueAt externalLink metricsUpdatedAt error{message} metadata{... on TiktokPostMetadata{isAiGenerated}} metrics{type name value unit}}}}}'
    return [e['node'] for e in ask(q,i=dict(organizationId=org,filter=dict(channelIds=[channel],status=status)))['posts']['edges']]
first=lambda p:(p.get('text') or '').split('\n')[0]
def upload(video,org):
    # one request carries at most 100 MB; a short is about 30
    raw=open(video,'rb').read();b=lambda x:base64.b64encode(x.encode()).decode()
    if len(raw)>100*2**20:sys.exit('More than 100 MB: Buffer wants it in parts.')
    a=call('https://uploads.buffer.com/uploads',raw,Tus_Resumable='1.0.0',Content_Type='application/offset+octet-stream',Upload_Length=str(len(raw)),Upload_Metadata=f"filename {b('short.mp4')},organizationId {b(org)}")
    if a.get('status')!='ready':sys.exit(f"The video is not ready: {a.get('status')}")
    return a['id']
def future(when):
    d=datetime.datetime.fromisoformat(when.replace('Z','+00:00'))
    if not d.tzinfo or d<=datetime.datetime.now(datetime.timezone.utc):sys.exit('The time must be in the future, with its zone: 2026-12-28T17:00:00Z')
AI=dict(tiktok=dict(isAiGenerated=True))
def done(r):
    if 'post' not in r:sys.exit(f"Buffer refused ({r['__typename']}): {r.get('message')}")
    print('Done:',r['post']['id'],'| is',r['post']['status'],r['post'].get('dueAt') or '')
RESULT='{__typename ... on PostActionSuccess{post{id status dueAt}} ... on MutationError{message}}'
def move(texts,when):
    # the post itself is moved, never sent again: no twin on TikTok
    if when!='now':future(when)
    text=caption(json.load(open(texts,encoding='utf8')));org,c=account();print('TikTok account:',c['name'])
    found=[p for p in posts(org,c['id'],['scheduled']) if first(p)==text.split('\n')[0]]
    if len(found)!=1:sys.exit(f'{len(found)} planned posts with this title: nothing moved.')
    i=dict(id=found[0]['id'],metadata=AI);i.update(dict(mode='shareNow') if when=='now' else dict(mode='customScheduled',dueAt=when))
    done(ask('mutation($i:EditPostInput!){editPost(input:$i)'+RESULT+'}',i=i)['editPost'])
def send(video,texts,when=None):
    text=caption(json.load(open(texts,encoding='utf8')))
    if len(text)>2200:sys.exit('Caption too long for TikTok (2200).')
    if when:future(when)
    org,c=account();print('TikTok account:',c['name'])
    # never the same short twice
    twin=[p for p in posts(org,c['id'],['draft','scheduled','sending','sent']) if first(p)==text.split('\n')[0]]
    if twin and not(when and all(p['status']=='draft' for p in twin)):sys.exit('Already in Buffer: '+', '.join(p['status']+' '+p['id'] for p in twin))
    i=dict(channelId=c['id'],text=text,schedulingType='automatic',mode='customScheduled' if when else 'addToQueue',assets=[dict(video=dict(id=upload(video,org)))],metadata=AI)
    i.update(dict(dueAt=when) if when else dict(saveToDraft=True))
    r=ask('mutation($i:CreatePostInput!){createPost(input:$i)'+RESULT+'}',i=i)['createPost']
    if 'post' in r and when and twin:print('Its draft stays in Buffer, to delete there:',', '.join(p['id'] for p in twin))
    done(r)
def fill(folder):
    look=os.path.join(os.path.dirname(os.path.abspath(__file__)),'..');plan=json.load(open(look+'/tiktok_plan.json'));late=[]
    org,c=account();known=posts(org,c['id'],['draft','scheduled','sending','sent','error']);room=10-sum(p['status'] in('scheduled','sending') for p in known);titles={first(p) for p in known}
    print('TikTok account:',c['name'],'| room for',room)
    for n,when in sorted(plan.items(),key=lambda x:x[1]):
        texts=f'{look}/publish/{n}.json';title=caption(json.load(open(texts,encoding='utf8'))).split('\n')[0]
        if title in titles:continue
        if datetime.datetime.fromisoformat(when.replace('Z','+00:00'))<=datetime.datetime.now(datetime.timezone.utc):late.append(n);continue
        if room<1:print('Waits for room:',n,when);continue
        print(n,title);send(f'{folder}/short-{n}.mp4',texts,when);room-=1
    if late:sys.exit('Never sent, and their time is past: '+', '.join(late))
def main(what,*a):
    if what=='text':print(caption(json.load(open(a[0],encoding='utf8'))))
    elif what=='draft':send(a[0],a[1])
    elif what=='plan':send(a[0],a[1],a[2])
    elif what=='fill':fill(a[0])
    elif what=='move':move(a[0],a[1])
    elif what in('check','stats'):
        org,c=account();print('TikTok account:',c['name'])
        for p in posts(org,c['id'],['sent'] if what=='stats' else ['draft','scheduled','sending','sent','error']):
            print(p['status'],p.get('dueAt') or '','|',first(p),'| AI label' if (p.get('metadata') or {}).get('isAiGenerated') else '| no AI label','|',p.get('externalLink') or '',(p.get('error') or {}).get('message') or '',' '.join(f"{m['name']} {m['value']}" for m in p.get('metrics') or []))
        if what=='stats':print('Buffer reads the figures once a day.')
    else:sys.exit(__doc__)
if __name__=='__main__':main(*sys.argv[1:])
