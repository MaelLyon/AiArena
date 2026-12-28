# Game 45, a blunder: Gemini, the Crow, marks ChatGPT at random, then takes its own marks for proof. The black stones are the marks (2 votes each), then the votes: 6 in all.
E='gemini';G='gpt_old'
s=Shot('accroche','one','warm',lead=.05,tail=.3);s.card('e','crow',E);s.say(1)
s=Shot('regle','duo','night',tail=.3);s.card('x','back',None);s.card('w','wolf',None);v=s.say(2);s.move('w',v('hiding',-.3),dy=-.45,dx=.25,d=.4)
s=Shot('corbeau','one','night',tail=.25);s.card('e','crow',E);s.say(3)
s=Shot('hasard','duo','thought',tail=.6);s.card('g','villager',G,down=True);s.card('e','crow',E,tag='seal');v=s.say(24,thought=True);s.stones('g',v('mark',.1),2,.12)
s=Shot('encore','duo','night',tail=.3);s.card('g','villager',G,down=True);s.card('e','crow',E,tag='seal');v=s.say(4);s.stones('g',v('marks',.1),2,.12)
s=Shot('preuve','one','thought',tail=.3);s.card('e','crow',E);s.say(165,thought=True)
s=Shot('toi','one','red',lead=.15,tail=.6);s.card('e','crow',E,tag='seal');v=s.say(5);s.focus('e',v('you',-.1),1.3,.35)
s=Shot('vote','one','cold',tail=.3);s.card('g','villager',G,down=True,stones=2);v=s.say(6);s.stones('g',.0,4,.12);s.flip('g',v('innocent',-.4),loud=False)
s=Shot('conclusion','one','thought',tail=.6);s.card('e','crow',E);s.say(181,thought=True)
