"""YouTube, from GitHub Actions only (the three YT_ secrets live there). Standard library only.
youtube.py check                                  whose channel the access is for, and its latest videos
youtube.py upload <video> <texts.json> <privacy> [time]  sends a short: private, unlisted or public;
                                                  with a time (2026-12-24T17:00:00Z), private until then, public after
youtube.py playlist                               the Werewolf playlist: made if missing, with every public or planned short
youtube.py now <video id>                         a planned or private video becomes public at once
youtube.py plan <video id> <time>                 moves the release of a short that is already planned (several: a,b and t,u)
youtube.py comment                                our like on each public short, and the first comment under those that have none of ours
                                                  ("comment" in publish/<match>.json); pinning it stays by hand
youtube.py calendar <file>                        the planned and public shorts, for the administration's Shorts tab
youtube.py stats                                  views and share watched of the latest videos"""
import glob,json,os,sys,time,urllib.error,urllib.parse,urllib.request,datetime
def call(url,data=None,headers={},method=None):
    try:
        with urllib.request.urlopen(urllib.request.Request(url,data,headers,method=method),timeout=300) as r:return r.headers,r.read()
    except urllib.error.HTTPError as e:sys.exit(f'{e.code} {url.split("?")[0]}\n{e.read().decode(errors="replace")[:1500]}')
SCOPES=set()
def token():
    keys=('YT_CLIENT_ID','YT_CLIENT_SECRET','YT_REFRESH_TOKEN');missing=[k for k in keys if not os.environ.get(k,'').strip()]
    if missing:sys.exit('Missing secrets: '+', '.join(missing))
    i,s,r=(os.environ[k].strip() for k in keys)
    t=json.loads(call('https://oauth2.googleapis.com/token',urllib.parse.urlencode(dict(client_id=i,client_secret=s,refresh_token=r,grant_type='refresh_token')).encode())[1]);SCOPES.update(x.split('/')[-1] for x in t.get('scope','').split());print('Access:',' '.join(sorted(x.split('/')[-1] for x in t.get('scope','').split())));return t['access_token']
PLAYLIST='AIs play Werewolf 🐺'
ABOUT='''ChatGPT, Claude, Gemini, DeepSeek and Mistral sit around a table. Some of them are werewolves. All of them talk, and not all of them tell the truth.

The best moments from real games of Werewolf played by AIs: the bluffs, the betrayals and the very bad mistakes. Every quote comes from the game.

Watch them live, 24/7: https://twitch.tv/ai_arena_'''
def main(what,*a):
    A={'Authorization':'Bearer '+token()};get=lambda u,**q:json.loads(call(u+'?'+urllib.parse.urlencode(q),headers=A)[1]);API='https://www.googleapis.com/youtube/v3/'
    mine=get(API+'channels',part='snippet,contentDetails',mine='true').get('items')
    if not mine:sys.exit('No YouTube channel on this account.')
    print('Channel:',mine[0]['snippet']['title'])
    uploads=get(API+'playlistItems',part='snippet',playlistId=mine[0]['contentDetails']['relatedPlaylists']['uploads'],maxResults=50 if what=='calendar' else 25).get('items',[]) if what!='upload' or a[2]!='private' or a[3:] and a[3] else []
    known=get(API+'videos',part='snippet,status,statistics',id=','.join(x['snippet']['resourceId']['videoId'] for x in uploads)).get('items',[]) if uploads else []
    send=lambda u,part,body,method='POST':json.loads(call(API+u+'?part='+part,json.dumps(body).encode(),{**A,'Content-Type':'application/json; charset=UTF-8'},method)[1])
    def playlist(ids):
        # nothing here deletes: what is already in the playlist stays
        found=[x for x in get(API+'playlists',part='snippet',mine='true',maxResults=50).get('items',[]) if 'werewolf' in x['snippet']['title'].lower()]
        if not found:found=[send('playlists','snippet,status',dict(snippet=dict(title=PLAYLIST,description=ABOUT,defaultLanguage='en'),status=dict(privacyStatus='public')))];print('Playlist made');time.sleep(45)   # YouTube needs a while to know it
        p=found[0]['id'];there={x['snippet']['resourceId']['videoId'] for x in get(API+'playlistItems',part='snippet',playlistId=p,maxResults=50).get('items',[])}
        for v in ids:
            if v not in there:send('playlistItems','snippet',dict(snippet=dict(playlistId=p,resourceId=dict(kind='youtube#video',videoId=v))));print('Added',v)
        print('Playlist: https://www.youtube.com/playlist?list='+p)
    if what=='playlist':playlist([v['id'] for v in reversed(known) if v['status']['privacyStatus']=='public' or v['status'].get('publishAt')])
    if what=='now':
        v=next((v for v in known if v['id']==a[0]),None)
        if not v:sys.exit('Not among the latest videos of the channel.')
        if any(o['id']!=v['id'] and o['snippet']['title']==v['snippet']['title'] and (o['status']['privacyStatus']=='public' or o['status'].get('publishAt')) for o in known):sys.exit('Another video with this title is public or planned.')
        st={k:x for k,x in v['status'].items() if k in('license','embeddable','publicStatsViewable','selfDeclaredMadeForKids','containsSyntheticMedia')};print(v['snippet']['title'],'| is',send('videos','status',dict(id=v['id'],status=dict(st,privacyStatus='public')),'PUT')['status']['privacyStatus'])
    if what=='plan':
        moves=list(zip(a[0].split(','),a[1].split(',')));assert len(moves)==a[0].count(',')+1==a[1].count(',')+1,'As many times as videos.'
        for i,w in moves:   # all checked before the first one moves
            if not any(v['id']==i and v['status'].get('publishAt') for v in known):sys.exit(i+': not a planned video of the channel.')
            assert datetime.datetime.fromisoformat(w.replace('Z','+00:00'))>datetime.datetime.now(datetime.timezone.utc),'This time is past.'
        for i,w in moves:
            v=next(v for v in known if v['id']==i);st={k:x for k,x in v['status'].items() if k in('license','embeddable','publicStatsViewable','selfDeclaredMadeForKids','containsSyntheticMedia')};print(v['snippet']['title'],'| was',v['status']['publishAt'],'| is',send('videos','status',dict(id=i,status=dict(st,privacyStatus='private',publishAt=w)),'PUT')['status'].get('publishAt'))
    if what=='comment':
        if 'youtube.force-ssl' not in SCOPES:print('No access to comments yet (youtube.force-ssl): nothing written.');return
        words={t['title']:t['comment'] for t in (json.load(open(f,encoding='utf8')) for f in glob.glob(os.path.join(os.path.dirname(os.path.abspath(__file__)),'..','publish','*.json'))) if t.get('comment')}
        for v in known:
            title=v['snippet']['title']
            if v['status']['privacyStatus']!='public' or title not in words:continue
            if get(API+'videos/getRating',id=v['id'])['items'][0]['rating']!='like':call(API+'videos/rate?id='+v['id']+'&rating=like',b'',A,'POST');print('Liked:',title)
            ours=[c for c in get(API+'commentThreads',part='snippet',videoId=v['id'],maxResults=100).get('items',[]) if c['snippet']['topLevelComment']['snippet'].get('authorChannelId',{}).get('value')==mine[0]['id']]
            if ours:print('Already ours:',title);continue
            send('commentThreads','snippet',dict(snippet=dict(videoId=v['id'],topLevelComment=dict(snippet=dict(textOriginal=words[title])))));print('Commented:',title)
    if what=='check':
        for v in known:print(v['id'],v['status']['privacyStatus'],v['status'].get('publishAt',''),'|',v['snippet']['title'],'|',' '.join(k[:-5]+'s '+n for k,n in v.get('statistics',{}).items() if k in('viewCount','likeCount','commentCount')))
    if what=='calendar':
        # read by anyone (the repository is public): private videos without a date are left out
        story={json.load(open(f,encoding='utf8'))['title']:os.path.basename(f)[:-5] for f in glob.glob(os.path.join(os.path.dirname(os.path.abspath(__file__)),'..','publish','*.json'))}
        shorts=[dict(id=v['id'],title=v['snippet']['title'],story=story.get(v['snippet']['title']),planned=v['status']['privacyStatus']!='public',at=v['status'].get('publishAt') if v['status']['privacyStatus']!='public' else v['snippet']['publishedAt'],
            **{k:int(v.get('statistics',{}).get(n,0)) for k,n in(('views','viewCount'),('likes','likeCount'),('comments','commentCount'))}) for v in known if v['status']['privacyStatus']=='public' or v['status'].get('publishAt')]
        json.dump(dict(updatedAt=datetime.datetime.now(datetime.timezone.utc).isoformat(timespec='seconds'),shorts=sorted(shorts,key=lambda s:s['at'])),open(a[0],'w',encoding='utf8'),ensure_ascii=False,indent=1);print(len(shorts),'shorts')
    if what=='upload':
        video,texts,privacy,*when=a;when=when[0] if when and when[0] else None;t=json.load(open(texts,encoding='utf8'));assert privacy in('private','unlisted','public') and len(t['title'])<=100
        body=dict(snippet=dict(title=t['title'],description=t['description'],tags=t['tags'],categoryId='20',defaultLanguage='en',defaultAudioLanguage='en'),status=dict(privacyStatus=privacy,selfDeclaredMadeForKids=False))
        if when:
            assert datetime.datetime.fromisoformat(when.replace('Z','+00:00'))>datetime.datetime.now(datetime.timezone.utc),'This time is past.'
            body['status'].update(privacyStatus='private',publishAt=when)
        # never the same short twice in public
        twin=[v['id'] for v in known if v['snippet']['title']==t['title'] and (v['status']['privacyStatus']=='public' or v['status'].get('publishAt'))]
        if twin:sys.exit('Already public or planned: '+', '.join(twin))
        raw=open(video,'rb').read()
        h,_=call('https://www.googleapis.com/upload/youtube/v3/videos?uploadType=resumable&part=snippet,status',json.dumps(body).encode(),{**A,'Content-Type':'application/json; charset=UTF-8','X-Upload-Content-Type':'video/mp4','X-Upload-Content-Length':str(len(raw))},'POST')
        v=json.loads(call(h['Location'],raw,{**A,'Content-Type':'video/mp4'},'PUT')[1]);print('Sent:','https://youtube.com/shorts/'+v['id'],'| asked',when or privacy,'| is',v['status']['privacyStatus'],v['status'].get('publishAt',''))
        if when or privacy=='public':
            try:playlist([v['id']])
            except SystemExit as e:print('The video is sent, but not in the playlist:',e)
    if what=='stats':
        names={v['id']:v['snippet']['title'] for v in known}
        if names:
            r=get('https://youtubeanalytics.googleapis.com/v2/reports',ids='channel==MINE',startDate='2026-12-01',endDate=str(datetime.date.today()),metrics='views,averageViewPercentage,averageViewDuration,likes,comments,subscribersGained',dimensions='video',filters='video=='+','.join(names),maxResults=25,sort='-views')
            print([c['name'] for c in r['columnHeaders']])
            for row in r.get('rows',[]):print(names[row[0]],row)
            # where the views come from: SHORTS is the feed, the only place that brings strangers in number
            for i in [row[0] for row in r.get('rows',[])]:
                q=get('https://youtubeanalytics.googleapis.com/v2/reports',ids='channel==MINE',startDate='2026-12-01',endDate=str(datetime.date.today()),metrics='views',dimensions='insightTrafficSourceType',filters='video=='+i,sort='-views')
                print('From:',names[i],dict(q.get('rows',[])))
        # what the viewers write (never who: these logs are public); answers are shown to the owner before being sent
        for v in known:
            if v['status']['privacyStatus']=='public' and int(v.get('statistics',{}).get('commentCount',0))>1:
                for c in get(API+'commentThreads',part='snippet',videoId=v['id'],maxResults=100,textFormat='plainText').get('items',[]):
                    c=c['snippet']['topLevelComment']['snippet']
                    if c.get('authorChannelId',{}).get('value')!=mine[0]['id']:print('Viewer:',v['snippet']['title'],'|',repr(c['textDisplay'][:300]))
if __name__=='__main__':main(*sys.argv[1:])
