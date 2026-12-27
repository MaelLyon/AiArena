# Game 39: a village loses in three numbered mistakes: the Doctor protects a werewolf, the Hunter shoots the Seer, the Fox is right and voted out.
G='gpt_new';H=F=None  # several players are Mistral: the Hunter and the Fox go by their card only
s=Shot('accroche','row','red',lead=.05,tail=.3);s.card('a','doctor',None);s.card('b','hunter',None);s.card('c','fox',None);v=s.say(1);s.tear('a',v('lose'));s.tear('b',v('three'));s.tear('c',v('ai'))
s=Shot('regle','irt','night',tail=.35);s.card('w','wolf',None);s.card('z','wolf',None);s.card('x','back',None);v=s.say(2);s.move('w',v('kill',-.3),dy=-.4,dx=.2,d=.4);s.move('z',v('kill',-.2),dy=-.4,dx=-.2,d=.4,quiet=True)
s=Shot('un','two','night',tail=.5);s.card('g','doctor',G);s.card('m','wolf','mistral',down=True);v=s.say(3);s.focus('g',v('chatgpt',-.2),1.05);s.flip('m',v('werewolf',-.3))
s=Shot('deux','one','thought',tail=.3);s.card('h','hunter',H);s.say(4);s.say(38,thought=True)
s=Shot('tir','one','red',tail=.5);s.card('v','seer',None,down=True);v=s.say(5);s.flip('v',.36,loud=False);s.arrow('v',max(1.15,v('seer',.1)))
s=Shot('trois','one','night',tail=.35);s.card('f','fox',F);s.say(6)
s=Shot('renard','tri','day',tail=.35);s.card('m','wolf','mistral',down=True);s.card('g','doctor',G,down=True);s.card('e','wolf','gemini',down=True);v=s.say(78);s.move('m',v('mistral',-.2),dy=.18,d=.3);s.move('g',v('chatgpt',-.2),dy=.18,d=.3);s.move('e',v('gemini',-.2),dy=.18,d=.3)
s=Shot('juste','tri','red',tail=.2);s.card('m','wolf','mistral',down=True);s.card('g','doctor',G,down=True);s.card('e','wolf','gemini',down=True);v=s.say(7);s.flip('m',v('right',-.4));s.flip('e',v('right',-.25),loud=False)
s=Shot('objection','duo','warm',tail=.35);s.card('e','wolf','gemini');s.card('f','fox',F,tag='seal');s.say(84,'e')
s=Shot('vote','one','cold',tail=.45);s.card('f','fox',F);v=s.say(8);e=s.stones('f',v('believes',-.2),5);s.tear('f',max(e+.1,v('out',-.1)))
s=Shot('chat','duo','night',tail=.4);s.card('e','wolf','gemini');s.card('m','wolf','mistral',tag='seal');s.say(9);s.say(110,'e',label='chat')
s=Shot('fin','irt','red',tail=.6);s.card('m','wolf','mistral',tag='seal');s.card('e','wolf','gemini',tag='seal');s.card('g','doctor',G);v=s.say(10);s.tear('g',v('chatgpt'))
