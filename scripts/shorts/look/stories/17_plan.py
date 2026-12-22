# Game 17, "the slip": a wolf mourns a player who is sitting right there. No narrator, one line, one silence, one answer.
END=0;LOW=1465
a,b=dur(251),dur(271)
KNOCK=.75                            # the "dead" player's card knocks on the table
FLIP=.15;TEAR=1.75
SHOTS=[
 ('matin',.1+a+.25,[(.1,251)],said(251,.1,.25,label=TEXT['morning'])),
 ('vivant',2.5,[],[(.15,1.0,dict(text=TEXT['alive'])),(1.0,2.6,dict(text=TEXT['saved']))]),
 ('autre',.2+b+.35,[(.2,271)],said(271,.2,.35)),
 ('gaffe',3.5,[],[(FLIP+.45,TEAR-.05,dict(text=TEXT['wolf'])),(TEAR,3.5,dict(text=TEXT['out']))]),
]
FAST=dict(matin=[],vivant=[(0,.45),(KNOCK-.1,KNOCK+.75)],autre=[(0,.5)],gaffe=[(FLIP-.05,FLIP+.75),(TEAR-.05,TEAR+.6)])
FX=[('vivant',0,'long',.7),('vivant',KNOCK+.16,'tap',2),('vivant',KNOCK+.5,'tap',2),('autre',0,'long',1),('autre',.4,'tap',1)]
FX+=[('gaffe',FLIP,'long',1.2),('gaffe',FLIP+.55,'tap',1.5),('gaffe',FLIP+.55,'boom',1.4),('gaffe',TEAR,'tear',1),('gaffe',TEAR+.05,'boom',1)]
CELLO=[('matin',0,73.4,0,.04),('autre',0,61.7,0,.045),('gaffe',FLIP+.5,55,0,.05)]   # nothing under the silence
THOUGHTS=[]
