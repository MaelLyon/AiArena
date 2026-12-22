# Game 19: the old ChatGPT, the Hunter, is voted out and takes the new one, a wolf, with it.
# The last words ("And it all started when...") lead back to the first ("ChatGPT killed ChatGPT"): no end card.
END=0;LOW=1430
n1,n2,n3,n4,n5,n6,n7,n8,n9,n10,a,g,d,e=(dur(i) for i in(1,2,3,4,5,6,7,8,9,10,55,203,243,323))
STONE=.13
HIT1=.2                              # the arrow is already flying on the first picture
SHOW=.1                              # the Hunter's card turns
SAY=.1+n2+.25                        # and says so
PUSH=.1+n3+.12;WHO=PUSH+d+.3
FALL=.15;TEAR=.2+n5*.52              # eleven votes, then the Hunter's card tears
LAST=.15;THINK=LAST+n6+.25;SHOT=THINK+e+.02
FLIP=.12+n7*.5;PIN=FLIP+.6           # the last card turns, the arrow nails it
WARN=.1+n8+.15;ANYWAY=WARN+g+.3;BALL=ANYWAY+n9*.62
LOST=.1;TEARS=LOST+n10*.3
SHOTS=[
 ('duel',.05+n1+.2,[(.05,1)],[(0,.05+n1*.62,dict(text=LINES['1'][0][0])),(.05+n1*.62,.05+n1+.2,dict(text=LINES['1'][1][0]))]),
 ('chasseur',SAY+a+.35,[(.1,2),(SAY,55)],said(2,.1,.2)+said(55,SAY,.35)),
 ('defi',WHO+n4+.3,[(.1,3),(PUSH,243),(WHO,4)],said(3,.1,.08,label=TEXT['next'])+said(243,PUSH,.2)+said(4,WHO,.3)),
 ('vote',.2+n5+.45,[(.2,5)],said(5,.2,.4)),
 ('tir',SHOT+.3,[(LAST,6),(THINK,323)],said(6,LAST,.15)+said(323,THINK,.3,thought=1)),
 ('loup',.12+n7+.75,[(.12,7)],said(7,.12,.7)),
 ('avis',ANYWAY+n9+.4,[(.1,8),(WARN,203),(ANYWAY,9)],said(8,.1,.1)+said(203,WARN,.2,label=TEXT['chat'])+said(9,ANYWAY,.35)),
 ('boucle',LOST+n10+.12,[(LOST,10)],said(10,LOST,.12)),
]
for _,_,_,l in SHOTS:
    for *_,x in l:
        if x.get('thought'):x['thought']=x['text'];x['text']=''
FAST=dict(duel=[(0,.7)],chasseur=[(0,.75)],defi=[(0,.5)],vote=[(FALL,FALL+11*STONE+.3),(TEAR-.05,TEAR+.55)],tir=[(SHOT-.35,SHOT+.3)],loup=[(FLIP-.05,PIN+.45)],avis=[(0,.6),(ANYWAY,ANYWAY+.55),(BALL-.2,BALL+.4)],boucle=[(0,.3),(TEARS-.05,TEARS+.6)])
FX=[('duel',0,'long',1.2),('duel',HIT1,'hit',1.3),('duel',HIT1,'boom',1.2),('chasseur',SHOW,'long',1.1),('chasseur',SHOW+.5,'tap',1.4),('defi',0,'long',1),('defi',.4,'tap',1)]
FX+=[('vote',FALL+.2+m*STONE,'stone',1) for m in range(11)]+[('vote',TEAR,'tear',1),('vote',TEAR+.05,'boom',1.1)]
FX+=[('tir',SHOT-.3,'long',.8),('tir',SHOT,'bow',1.2),('loup',FLIP,'long',1.2),('loup',PIN-.08,'long',1),('loup',PIN,'hit',1.4),('loup',PIN,'boom',1.4)]
FX+=[('avis',0,'long',1),('avis',.45,'tap',1),('avis',ANYWAY,'long',1),('avis',BALL,'stone',1.6),('avis',BALL,'tap',1)]+[('boucle',TEARS+m*.18,'tear',.8) for m in range(2)]+[('boucle',TEARS+.05,'boom',.9)]
CELLO=[('duel',0,73.4,0,.04),('chasseur',0,82.4,0,.03),('defi',0,73.4,0,.036),('vote',0,69.3,0,.04),('tir',0,61.7,0,.04),('loup',0,55,0,.05),('avis',0,65.4,0,.04),('boucle',0,73.4,0,.04)]
THOUGHTS=[323]
