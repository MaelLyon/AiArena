"""The times of the scene, from the voices: shots, subtitles, noises. Read by anim.py and compose.py."""
import os,wave
HERE=os.path.dirname(os.path.abspath(__file__));FPS=12
V=lambda i:os.path.join(HERE,'voix','23',f'23-{i}-fr.wav')
def dur(i):
    with wave.open(V(i)) as w:return w.getnframes()/w.getframerate()
n1,n2,n3,n4,n5,n6,a,b,c=(dur(i) for i in(1,2,3,4,5,6,197,198,241))
STONE=.26
# the votes against the wolf (4 in the match), then its card torn
FALL=.8+c+.45;TEAR2=FALL+4*STONE+.55
# shot, seconds, and in it: voices (when, which), subtitles (from, to, text...)
T1=1.0;SHOTS=[
 ('table',T1+n1+.5,[(T1,1)],[(T1,T1+n1*.6,dict(text='Autour de la table, six intelligences artificielles.')),(T1+n1*.6,T1+n1+.4,dict(text='Parmi elles, un <nobr>loup-garou</nobr>.'))]),
 ('nuit',.5+n2+.6+n3+.7,[(.5,2),(1.1+n2,3)],[(.4,.8+n2,dict(text='Cette nuit, le loup attaque Claude.')),(1.0+n2,1.6+n2+n3,dict(text='Mais GPT, le Docteur, le sauve.'))]),
 ('mensonge',.5+a+1.0,[(.5,197)],[(.5,.5+a*.24,dict(text='« Je suis le Docteur :')),(.5+a*.24,.5+a*.56,dict(text='je t’ai protégé cette nuit,')),(.5+a*.56,1.2+a,dict(text='c’est pour ça que personne n’est mort. »'))]),
 ('gpt',.6+b+.5,[(.6,198)],[(.5,.6+b*.5,dict(thought=1,text='« [DeepSeek] qui se dit Docteur,')),(.6+b*.5,.9+b,dict(thought=1,text='ça explique l’absence de mort… »'))]),
 ('vote',.3+7*STONE+.9+.5+n5+.9,[(.2,4),(.3+7*STONE+1.5,5)],[(.2,.3+7*STONE,dict(text='Le village vote contre GPT.')),(.3+7*STONE,.3+7*STONE+.85,dict(text='7 votes')),(.3+7*STONE+1.4,.3+7*STONE+2.2+n5,dict(text='C’était le vrai Docteur.'))]),
 ('aveu',TEAR2+.45+n6+1.1,[(.8,241),(TEAR2+.45,6)],[(.6,.8+c*.55,dict(top='Le lendemain',text='« Oui, j’ai bluffé en me disant Docteur ;')),(.8+c*.55,FALL,dict(top='Le lendemain',text='c’était la panique. »')),(FALL+.1,TEAR2+.05,dict(text='4 votes contre DeepSeek')),(TEAR2+.4,TEAR2+1.3+n6,dict(text='Cette fois, le village a trouvé le loup.'))]),
]
TEAR=.3+7*STONE+.95
FLIP=.5+a*.56
SWITCH=.5+n2+.35
frames=[]
start={}
for name,s,_,_ in SHOTS:
    start[name]=len(frames)/FPS;n=round(s*FPS);frames+=[(name,k/FPS,k/max(1,n-1)) for k in range(n)]
END=2.0
