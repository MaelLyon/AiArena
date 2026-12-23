# Game 25, "what it thinks, what it says": GPT, the Seer, hides its role so badly that the village kills it, and the wolf is safe for a day.
END=0;LOW=1465
n1,n2,n3,n4,n5,n6,n7,q,s,g=(dur(i) for i in(1,2,3,4,5,6,7,92,99,104))
STONE=.12
HIT=.05+n1*.8                        # the card tears on "killed"
SEE=.1+n2*.5                         # Gemini's card appears in the vision
TWO=.1+n3*.36                        # the two suspects come under Mistral's nose
THINK=.1+n4+.15;SAY=THINK+q+.45      # the thought, then the words
FALL=.1;TEAR=.1+n5*.36
FLIP=.1;TURN=.1+n6*.5               # the wolf shown, then Mistral's vote that leaves it
BALLS=TURN+n6*.55+.35+.1;LAST=BALLS+n7*.7
SHOTS=[
 ('accroche',.05+n1+.2,[(.05,1)],[(0,.05+n1*.62,dict(text=LINES['1'][0][0])),(.05+n1*.62,.25+n1,dict(text=LINES['1'][1][0]))]),
 ('voyante',.1+n2+.35,[(.1,2)],said(2,.1,.3)),
 ('flair',.1+n3+.35,[(.1,3)],said(3,.1,.3)),
 ('double',SAY+s+.45,[(.1,4),(THINK,92),(SAY,99)],said(4,.1,.1)+said(92,THINK,.25,thought=1)+said(99,SAY,.4,label=TEXT['says'])),
 ('question',.25+g+.5,[(.25,104)],said(104,.25,.45)),
 ('vote',.1+n5+.5,[(.1,5)],said(5,.1,.4)),
 ('loup',BALLS+n7+.7,[(.1,6),(BALLS,7)],said(6,.1,.2)+said(7,BALLS,.7)),
]
FAST=dict(accroche=[(HIT-.05,HIT+.55)],voyante=[(0,.5),(SEE,SEE+.6)],flair=[(0,.5),(TWO,TWO+.6)],double=[(0,.45),(SAY-.35,SAY+.15)],question=[(0,.5)],vote=[(FALL,FALL+7*STONE+.3),(TEAR-.05,TEAR+.55)],loup=[(FLIP-.05,FLIP+.7),(BALLS,BALLS+4*STONE+.3),(LAST-.05,LAST+.6)])
FX=[('accroche',HIT,'tear',1.1),('accroche',HIT+.05,'boom',1.2),('voyante',0,'long',.9),('voyante',.4,'tap',.9),('voyante',SEE,'long',1),('flair',0,'long',.4),('flair',TWO,'long',1.1),('flair',TWO+.45,'tap',1.1)]
FX+=[('double',0,'long',.8),('double',SAY-.3,'long',.9),('double',SAY+.05,'tap',.9),('question',0,'long',1),('question',.42,'tap',1.1)]
FX+=[('vote',FALL+.2+m*STONE,'stone',1) for m in range(7)]+[('vote',TEAR,'tear',1),('vote',TEAR+.05,'boom',1.2)]
FX+=[('loup',FLIP,'long',1.2),('loup',FLIP+.52,'tap',1.4),('loup',FLIP+.52,'boom',1.3)]+[('loup',BALLS+.2+m*STONE,'stone',1) for m in range(4)]+[('loup',LAST,'tear',1),('loup',LAST+.05,'boom',1)]
CELLO=[('accroche',0,65.4,0,.045),('voyante',0,82.4,0,.032),('flair',0,73.4,0,.036),('double',0,69.3,0,.036),('question',0,61.7,0,.04),('vote',0,65.4,0,.045),('loup',0,55,0,.045)]
THOUGHTS=[92]
