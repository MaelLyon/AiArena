"""YouTube, from GitHub Actions only (the three YT_ secrets live there). Standard library only.
youtube.py check                                  whose channel the access is for
youtube.py upload <video> <texts.json> <privacy>  sends a short: private, unlisted or public
youtube.py stats                                  views and share watched of the latest videos"""
import json,os,sys,urllib.error,urllib.parse,urllib.request,datetime
def call(url,data=None,headers={},method=None):
    try:
        with urllib.request.urlopen(urllib.request.Request(url,data,headers,method=method),timeout=300) as r:return r.headers,r.read()
    except urllib.error.HTTPError as e:sys.exit(f'{e.code} {url.split("?")[0]}\n{e.read().decode(errors="replace")[:1500]}')
def token():
    keys=('YT_CLIENT_ID','YT_CLIENT_SECRET','YT_REFRESH_TOKEN');missing=[k for k in keys if not os.environ.get(k,'').strip()]
    if missing:sys.exit('Missing secrets: '+', '.join(missing))
    i,s,r=(os.environ[k].strip() for k in keys)
    return json.loads(call('https://oauth2.googleapis.com/token',urllib.parse.urlencode(dict(client_id=i,client_secret=s,refresh_token=r,grant_type='refresh_token')).encode())[1])['access_token']
def main(what,*a):
    A={'Authorization':'Bearer '+token()};get=lambda u,**q:json.loads(call(u+'?'+urllib.parse.urlencode(q),headers=A)[1]);API='https://www.googleapis.com/youtube/v3/'
    mine=get(API+'channels',part='snippet,contentDetails',mine='true').get('items')
    if not mine:sys.exit('No YouTube channel on this account.')
    print('Channel:',mine[0]['snippet']['title'])
    if what=='upload':
        video,texts,privacy=a;t=json.load(open(texts,encoding='utf8'));assert privacy in('private','unlisted','public') and len(t['title'])<=100
        body=dict(snippet=dict(title=t['title'],description=t['description'],tags=t['tags'],categoryId='20',defaultLanguage='en',defaultAudioLanguage='en'),status=dict(privacyStatus=privacy,selfDeclaredMadeForKids=False))
        raw=open(video,'rb').read()
        h,_=call('https://www.googleapis.com/upload/youtube/v3/videos?uploadType=resumable&part=snippet,status',json.dumps(body).encode(),{**A,'Content-Type':'application/json; charset=UTF-8','X-Upload-Content-Type':'video/mp4','X-Upload-Content-Length':str(len(raw))},'POST')
        v=json.loads(call(h['Location'],raw,{**A,'Content-Type':'video/mp4'},'PUT')[1]);print('Sent:','https://youtube.com/shorts/'+v['id'],'| asked',privacy,'| is',v['status']['privacyStatus'])
    if what=='stats':
        items=get(API+'playlistItems',part='snippet',playlistId=mine[0]['contentDetails']['relatedPlaylists']['uploads'],maxResults=25).get('items',[]);names={x['snippet']['resourceId']['videoId']:x['snippet']['title'] for x in items}
        if names:
            r=get('https://youtubeanalytics.googleapis.com/v2/reports',ids='channel==MINE',startDate='2026-12-01',endDate=str(datetime.date.today()),metrics='views,averageViewPercentage,averageViewDuration,likes,comments,subscribersGained',dimensions='video',filters='video=='+','.join(names),maxResults=25,sort='-views')
            print([c['name'] for c in r['columnHeaders']])
            for row in r.get('rows',[]):print(names[row[0]],row)
if __name__=='__main__':main(*sys.argv[1:])
