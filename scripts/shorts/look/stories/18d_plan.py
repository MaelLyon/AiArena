# Game 18, "the math is clear": a player who counts everything wrong and still gets the right answer. Very short.
Q=[('e','cupid','mistral_2'),('w','wolf','mistral'),('i','doctor','mistral_3'),('l','crow','mistral_3')]
def table(s,**k):
    for i,f,n in Q:s.card(i,f,n,tag='seal',down=True,col='teal' if i=='l' else None)
    s.medal('w')
s=Shot('accroche','four',lead=.05,tail=.25);table(s)
for n,(i,_,_) in enumerate(Q):s.move(i,.1+n*.16,dy=.12,d=.2,hop=.3,quiet=True);s.noise(.28+n*.16,'tap',1)
s.say(1)
s=Shot('dernier','duo','warm',tail=.35);s.card('e','cupid','mistral_2',down=True,enter='down');s.card('w','wolf','mistral',tag='seal',down=True);s.say(466,'e')
s=Shot('quatre','four','cold',tail=.5);table(s);s.say(2)
s=Shot('corrige','one','warm',tail=.3);s.card('w','wolf','mistral',down=True);s.medal('w');s.say(473,'w')
s=Shot('calcul','one','warm',tail=.35);s.card('e','cupid','mistral_2',down=True);s.say(477,'e')
s=Shot('vrai','row','red',tail=.35);s.card('a','wolf','gemini',torn=True,tag='seal');s.card('b','wolf','mistral',torn=True,tag='seal');s.card('w','wolf','mistral',down=True,tag='seal');v=s.say(3);s.fear('w',v('two'))
s=Shot('vote','one',tail=.15);s.card('w','wolf','mistral',down=True);s.medal('w');v=s.say(4);s.stones('w',v('vote',-.1),5,.13)
s=Shot('loup','one','red',tail=.35);s.card('w','wolf','mistral',down=True,stones=5);v=s.say(5);s.flip('w',v('werewolf',-.4))
s=Shot('fin','one','day',tail=.8);s.card('e','cupid','mistral_2',down=True);s.say(6)
