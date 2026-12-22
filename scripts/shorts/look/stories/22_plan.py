# Game 22: two wolves, one of them mayor, choose the next day's victim, and it works.
n1,n2,n3,n4,n5,n6,n7,a,b,c=(dur(i) for i in(1,2,3,4,5,6,7,165,211,216))
STONE=.24
T1=1.0
MEDAL=T1+n1*.88                     # the medal lands on the mayor's card
SLIDE=.4+n2*LINES['2'][0][1]-.15     # Mistral's card comes into the light when it is named
TIE=.4+8*STONE+.35                  # eight votes, then the tie is said
DECIDE=TIE+n4+.45                   # the mayor decides
LAND=DECIDE+n5*.42                  # its medal falls on Mistral's card
FLIP=.35;TEAR=.35+.75+n6*LINES['6'][0][1]
SHOTS=[
 ('table',T1+n1+.6,[(T1,1)],said(1,T1)),
 ('complot',.4+n2+.45+a+.8,[(.4,2),(.85+n2,165)],said(2,.4,.3)+said(165,.85+n2,.5,label=TEXT['chat'])),
 ('jour',.4+n3+.4+b+.6,[(.4,3),(.8+n3,211)],said(3,.4,.25)+said(211,.8+n3,.45)),
 ('appel',.5+c+.7,[(.5,216)],said(216,.5,.5)),
 ('egalite',DECIDE+n5+.8,[(TIE,4),(DECIDE,5)],said(4,TIE,.3)+said(5,DECIDE,.6)),
 ('fin',FLIP+.75+n6+1.0,[(FLIP+.75,6)],said(6,FLIP+.75,.8)),
 ('loups',.75+n7+1.0,[(.75,7)],said(7,.75,.9)),
]
FAST=dict(table=[(0,2.1),(MEDAL-.4,MEDAL+.1)],complot=[(0,.6),(SLIDE,SLIDE+.7)],jour=[(0,.5)],appel=[(0,.5),(.4,1.3)],egalite=[(.3,.4+8*STONE+.35),(LAND-.55,LAND+.15)],fin=[(FLIP-.05,FLIP+.7),(TEAR-.05,TEAR+.6)],loups=[(0,1.0)])
FX=[x for n in range(6) for x in(('table',max(0,n*.17-.25),'long',.75),('table',.37+n*.17,'tap',.5),('table',.74+n*.17,'seal',1))]+[('table',MEDAL,'coin',1),('table',MEDAL,'tap',1)]
FX+=[('complot',0,'long',1),('complot',SLIDE,'long',1.1),('complot',SLIDE+.5,'tap',1),('jour',0,'long',.9),('appel',0,'long',.8),('appel',.55,'long',.9),('appel',1.1,'tap',.8)]
FX+=[('egalite',.6+m*STONE,'stone',1) for m in range(8)]+[('egalite',LAND-.5,'long',.8),('egalite',LAND,'coin',1.3),('egalite',LAND,'boom',1.3)]
FX+=[('fin',FLIP,'long',1.1),('fin',FLIP+.55,'tap',1.3),('fin',TEAR,'tear',1),('fin',TEAR+.05,'boom',1.1),('loups',.1,'long',1),('loups',.45,'tap',1.4),('loups',.35,'long',1),('loups',.7,'tap',1.4),('loups',.7,'boom',1.3)]
CELLO=[('table',0,73.4,0,.03),('complot',0,65.4,0,.042),('jour',0,82.4,0,.03),('appel',0,69.3,0,.034),('egalite',0,65.4,0,.036),('fin',0,69.3,0,.036),('loups',0,55,0,.05)]
THOUGHTS=[]
