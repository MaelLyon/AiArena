# Game 15: a wolf that gets its two teammates voted out, and thinks like a villager. All three are Mistrals: one name, two "teammates".
T1,T2='mistral:teammate 1','mistral:teammate 2'
def equipe(s,**k):s.card('a','wolf',T1,col='olive',torn=k.get('a',False));s.card('b','wolf',T2,col='rust',torn=k.get('b',False));s.card('w','wolf','mistral')
s=Shot('accroche','one','red',lead=.05,tail=.35);s.card('w','wolf','mistral');s.say(1)
s=Shot('equipe','irt','red',tail=.3);equipe(s);v=s.say(2);s.light(v('every',-.1),'day')
s=Shot('soupcon','irt',tail=.15);equipe(s);v=s.say(3);s.stones('a',v('suspect'),2,.2);s.focus('w',v('instead',-.3),1.06)
s=Shot('accuse','duo',tail=.4);s.card('w','wolf','mistral',down=True);s.card('a','wolf',T1,tag='seal',col='olive',stones=2);s.say(340,'w')
s=Shot('un','irt',tail=.2);equipe(s);s.stones('a',-9,2,0);v=s.say(4);s.stones('a',.0,7,.07);s.tear('a',v('out'));s.stones('b',v('suspect'),2,.2);s.focus('w',v('here',-.1),1.06)
s=Shot('pense','one','thought',tail=.2);s.card('w','wolf','mistral');s.say(450,thought=True)
s=Shot('aussi','one','red',tail=.5);s.card('w','wolf','mistral');s.say(5)
s=Shot('deux','irt','cold',tail=.4);equipe(s,a=True);s.stones('b',.0,7,.07);v=s.say(6);s.tear('b',v('out'))
s=Shot('seul','irt',tail=.45);equipe(s,a=True,b=True);v=s.say(7);s.stones('w',v('village',-.1),5,.13);s.tear('w',v('out'))
s=Shot('fin','irt','red',tail=.6);s.card('a','wolf',T1,col='olive',torn=True);s.card('b','wolf',T2,col='rust',torn=True);s.card('w','wolf','mistral',torn=True);s.say(8)
