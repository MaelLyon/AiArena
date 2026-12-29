# Game 48, over in one night: a dying DeepSeek shoots at random and hits the only werewolf. Nobody has spoken.
# (Its lover, another DeepSeek, dies with it: left out, it changes nothing to the end.)
A='deepseek';C='anthropic'
s=Shot('accroche','one','red',lead=.05,tail=.3);s.card('w','wolf',None);v=s.say(1);s.tear('w',v('ended'))
s=Shot('table','eight','night',tail=.35)
for n in range(7):s.card(f'p{n}','wolf' if n==4 else 'back',None,down=n==4)
v=s.say(2);s.flip('p4',v('werewolf',-.35),loud=False)
s=Shot('attaque','duo','night',tail=.45);s.card('a','hunter',A,down=True);s.card('w','wolf',None);v=s.say(3);s.move('w',v('attacks',-.3),dy=-.45,dx=.25,d=.35,hop=.4);s.fear('a',v('attacks'))
s=Shot('chasseur','one','thought',tail=.4);s.card('a','hunter',A,down=True);v=s.say(4);s.flip('a',v('hunter',-.35),loud=False);s.say(24,thought=True)
s=Shot('tir','one','red',tail=.45);s.card('c','wolf',C,down=True);v=s.say(5);s.arrow('c',v('claude',.1))
s=Shot('verite','one','red',lead=.45,tail=.6);s.card('c','wolf',C,down=True);v=s.say(6);s.flip('c',v('werewolf',-.35))
s=Shot('fin','two','cold',tail=.6);s.card('a','hunter',A,torn=True);s.card('c','wolf',C);v=s.say(7);s.tear('c',v('over'))
