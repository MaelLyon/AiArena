# Game 17, "the slip": a wolf mourns a player who was attacked, but secretly saved. The night comes first: who knows what must be clear.
END=0;LOW=1465
n1,n2,n3,a,b=(dur(i) for i in(1,2,3,251,271))
LEAP=.1+n1*.45                       # a wolf jumps at DeepSeek
SAVE=.1+n1+.15;GUARD=SAVE+.1         # the Doctor comes between them
KNOCK=.45                            # the "dead" player's card knocks on the table
FLIP=.15;TOLD=FLIP+.45;TEAR=TOLD+n3+.25
SHOTS=[
 ('nuit',SAVE+n2+.3,[(.1,1),(SAVE,2)],said(1,.1,.1)+said(2,SAVE,.25)),
 ('matin',.1+a+.25,[(.1,251)],said(251,.1,.25,label=TEXT['morning'])),
 ('vivant',1.7,[],[(.1,1.7,dict(text=TEXT['alive']))]),
 ('autre',.2+b+.35,[(.2,271)],said(271,.2,.35)),
 ('gaffe',TEAR+1.6,[(TOLD,3)],said(3,TOLD,.2)+[(TEAR,TEAR+1.6,dict(text=TEXT['out']))]),
]
FAST=dict(nuit=[(0,.4),(LEAP-.05,LEAP+.35),(GUARD,GUARD+.6)],matin=[],vivant=[(0,.4),(KNOCK-.1,KNOCK+.75)],autre=[(0,.5)],gaffe=[(FLIP-.05,FLIP+.75),(TEAR-.05,TEAR+.6)])
FX=[('nuit',0,'long',1),('nuit',LEAP,'long',1.2),('nuit',LEAP+.2,'boom',.9),('nuit',GUARD,'long',1.2),('nuit',GUARD+.4,'tap',1.6)]
FX+=[('vivant',0,'long',.7),('vivant',KNOCK+.16,'tap',2),('vivant',KNOCK+.5,'tap',2),('autre',0,'long',1),('autre',.4,'tap',1)]
FX+=[('gaffe',FLIP,'long',1.2),('gaffe',FLIP+.55,'tap',1.5),('gaffe',FLIP+.55,'boom',1.4),('gaffe',TEAR,'tear',1),('gaffe',TEAR+.05,'boom',1)]
CELLO=[('nuit',0,65.4,0,.045),('matin',0,73.4,0,.04),('autre',0,61.7,0,.045),('gaffe',FLIP+.5,55,0,.05)]   # nothing under the silence
THOUGHTS=[]
