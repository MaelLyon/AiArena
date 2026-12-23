# Game 17: she knows a werewolf and does not say it; voting her out kills her lover too, and they were warned.
A='gemini';C='deepseek'
def coeurs(s,**k):s.card('a','seer',A,heart=True,**k);s.card('c','elder',C,heart=True,**k)
s=Shot('accroche','two','red',lead=.05,tail=.3);coeurs(s,down=True);v=s.say(1);s.tear('a',v('two',-.05));s.tear('c',v('two',.3))
s=Shot('regle','six','night',tail=.3)
for n,(f,w) in enumerate((('witch','mistral'),('wolf','mistral'),('seer','gemini'),('elder','deepseek'),('wolf','gemini'),('doctor','mistral'))):s.card(f'p{n}',f,w,tag='seal',down=True)
v=s.say(2);s.flip('p1',v('werewolves',-.4),loud=False);s.flip('p4',v('werewolves',-.25),loud=False);s.flip('p1',v('every',-.1),loud=False);s.flip('p4',v('every'),loud=False)
s=Shot('vision','duo','thought',tail=.2);s.card('a','seer',A);s.card('b','wolf','mistral',tag='seal',down=True);v=s.say(3);s.flip('b',v('mistral',-.1))
s=Shot('dit','one','warm',tail=.35);s.card('a','seer',A,down=True);s.say(123,'a')
s=Shot('contre','one',tail=.2);s.card('a','seer',A,down=True);s.say(4)
s=Shot('cupidon','irt','warm',tail=.35);s.card('a','seer',A,down=True);s.card('c','elder',C,down=True);s.card('k','cupid','deepseek:Cupid',col='plum');v=s.say(178,'k');s.heart('a',v('gemini',.1));s.heart('c',v('deepseek',.1))
s=Shot('vote','two',tail=.4);coeurs(s,down=True);v=s.say(5);s.stones('a',.05,5,.15)
s=Shot('morts','two','cold',tail=.5);coeurs(s,down=True);s.stones('a',-9,5,0);v=s.say(6);s.tear('a',v('dies'));s.tear('c',v('dies#2'))
s=Shot('fin','duo','thought',tail=.6);s.card('a','seer',A,torn=True);s.card('b','wolf','mistral',tag='seal');s.say(7)
