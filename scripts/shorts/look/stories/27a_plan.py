# Game 27: ChatGPT, the Crow, is voted out because there is no mark. It had made one, and forgot. The truth comes last.
G='gpt_old'
s=Shot('accroche','one','warm',lead=.05,tail=.3);s.card('g','crow',G);v=s.say(1);s.tear('g',v('dies'))
s=Shot('regle','duo','night',tail=.35);s.card('x','back',None);s.card('w','wolf',None);v=s.say(2);s.move('w',v('werewolf',-.3),dy=-.45,dx=.25,d=.4)
s=Shot('pouvoir','one','night',tail=.4);s.card('g','crow',G);s.say(3)
s=Shot('question','duo','day',tail=.35);s.card('d','back','deepseek');s.card('g','crow',G,tag='seal');s.say(4);s.say(69,'d')
s=Shot('reponse','one','warm',tail=.45);s.card('g','crow',G);s.say(74,'g')
s=Shot('vote','one','cold',tail=.45);s.card('g','crow',G);v=s.say(5);e=s.stones('g',v('lying',-.3),6);s.tear('g',max(e+.15,v.end-.1))
s=Shot('pensee','one','thought',tail=.4);s.card('g','crow',G);s.say(6);s.say(11,'g',thought=True)
s=Shot('marque','two','night',tail=.4);s.card('g','crow',G);s.card('c','villager','anthropic',down=True);v=s.say(7);s.focus('c',v('claude',-.3))
s=Shot('mort','duo','red',tail=.5);s.card('c','villager','anthropic',down=True);s.card('w','wolf',None);v=s.say(8);s.move('w',v('killed',-.35),dy=-.35,dx=.15,d=.35,hop=.4);s.tear('c',v('claude'))
s=Shot('fin','one','warm',tail=.6);s.card('g','crow',G,torn=True);s.say(9)
