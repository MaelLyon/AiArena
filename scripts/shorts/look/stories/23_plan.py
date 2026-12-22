# Game 23: DeepSeek, a wolf, claims to be the Doctor in front of the real one.
n1,n2,n3,n4,n5,n6,a,b,c=(dur(i) for i in(1,2,3,4,5,6,197,198,241))
STONE=.26
SWITCH=.5+n2+.35
FLIP=.5+a*LINES['197'][-2][1]
TEAR=.3+7*STONE+.95
# the votes against the wolf (4 in the match), then its card torn
FALL=.8+c+.45;TEAR2=FALL+4*STONE+.55
T1=1.1
# shot, seconds, and in it: voices (when, which), subtitles (from, to, text...)
SHOTS=[
 ('table',T1+n1+.5,[(T1,1)],said(1,T1)),
 ('nuit',1.1+n2+n3+.7,[(.5,2),(1.1+n2,3)],said(2,.5,.3)+said(3,1.1+n2,.6)),
 ('mensonge',.5+a+1.0,[(.5,197)],said(197,.5,.7)),
 ('gpt',.6+b+.5,[(.6,198)],said(198,.6,.4,thought=1)),
 ('vote',TEAR+.55+n5+.9,[(.2,4),(TEAR+.55,5)],[(.2,.3+7*STONE,dict(text=LINES['4'][0][0])),(.3+7*STONE,TEAR,dict(text=TEXT['votes']))]+said(5,TEAR+.55,.8)),
 ('aveu',TEAR2+.45+n6+1.1,[(.8,241),(TEAR2+.45,6)],said(241,.8,.4,top=TEXT['next'])+[(FALL+.1,TEAR2+.05,dict(text=TEXT['votes_wolf']))]+said(6,TEAR2+.45,.85)),
]
# Where things move fast every frame is drawn; elsewhere one in two, held, like stop-motion.
FAST=dict(table=[(0,2.1)],nuit=[(.2,.95),(SWITCH-.05,SWITCH+.9)],mensonge=[(FLIP-.05,FLIP+.7)],gpt=[],vote=[(.25,.3+7*STONE+.35),(TEAR-.05,TEAR+.6)],aveu=[(0,.7),(FALL-.05,FALL+4*STONE+.35),(TEAR2-.05,TEAR2+.6)])
# noises: shot, time in it, kind, loudness
FX=[x for n in range(6) for x in(('table',max(0,n*.17-.25),'long',.75),('table',.37+n*.17,'tap',.5),('table',.74+n*.17,'seal',1))]
FX+=[('nuit',.25,'long',1),('nuit',.8,'tap',1),('nuit',SWITCH,'long',1),('nuit',SWITCH+.25,'long',1),('nuit',SWITCH+.7,'tap',1)]
FX+=[('mensonge',FLIP,'long',1.2),('mensonge',FLIP+.55,'tap',1.5),('mensonge',FLIP+.55,'boom',1)]
FX+=[('vote',.5+m*STONE,'stone',1) for m in range(7)]+[('vote',TEAR,'tear',1),('vote',TEAR+.05,'boom',1.2),('vote',TEAR+.2,'long',.7)]
FX+=[('aveu',0,'long',1),('aveu',.5,'tap',1)]+[('aveu',FALL+.2+m*STONE,'stone',1) for m in range(4)]+[('aveu',TEAR2,'tear',1),('aveu',TEAR2+.05,'boom',1.2),('aveu',TEAR2+.2,'long',.7)]
# the cello: shot, time, note, seconds (0: the shot), loudness
CELLO=[('table',0,73.4,0,.03),('nuit',0,69.3,0,.04),('mensonge',0,65.4,0,.036),('gpt',0,73.4,0,.024),('vote',0,69.3,0,.04),('aveu',0,65.4,0,.028),('aveu',TEAR2+.3,110,4.2,.035),('aveu',TEAR2+.3,138.6,4.2,.022)]
THOUGHTS=[198]
