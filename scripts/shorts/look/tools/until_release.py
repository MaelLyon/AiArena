"""Seconds until one minute after the next planned short; 0 when it is more than five and a half hours away, or when none is.
python3 until_release.py <calendar.json>"""
import json,sys,datetime as d
now=d.datetime.now(d.timezone.utc)
left=[(d.datetime.fromisoformat(s['at'].replace('Z','+00:00'))-now).total_seconds()+60 for s in json.load(open(sys.argv[1]))['shorts'] if s['planned']]
print(int(min([x for x in left if 0<x<5.6*3600],default=0)))
