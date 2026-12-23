# Game 21: ChatGPT, the Doctor, thinks it saved Claude. The wolf had attacked ChatGPT itself, and the Witch saved it.
G='gpt_old'
s=Shot('accroche','one',lead=.05,tail=.3);s.card('d','doctor',G);v=s.say(1);s.light(v('one',-.2),'cold')
s=Shot('nuit','duo','night',tail=.45);s.card('d','doctor',G);s.card('w','wolf',None,x=-.5,y=8.4,size=.74);v=s.say(2);s.move('w',v('attacks',-.2),y=1.95,d=.35,hop=.5);s.fear('d',v('attacks'),v('witch'));s.pour('d',v('witch',-.2),'life',1.4);s.move('w',v('saves'),y=10.8,d=.6)
s=Shot('protege','two','night',tail=.35);s.card('d','doctor',G);s.card('c','villager','anthropic',down=True);v=s.say(3);s.move('d',v('protecting',-.1),dx=.42,d=.5)
s=Shot('campagne','one','warm',tail=.3);s.card('d','doctor',G);s.say(4);s.say(30,'d')
s=Shot('election','two',tail=.6);s.card('w','wolf','deepseek',down=True);s.card('d','doctor',G);v=s.say(5);s.stones('w',v('three',-.2),3,.18);s.stones('d',v('two',-.1),2,.18);s.medal('w',v('winner'));s.flip('w',v('werewolf',-.4));s.light(v('werewolf'),'red')
s=Shot('merite','duo','warm',tail=.35);s.card('d','doctor',G);s.card('c','villager','anthropic',tag='seal',down=True);s.say(60,'d')
s=Shot('faux','one','cold',tail=.6);s.card('c','villager','anthropic',down=True);s.say(6)
s=Shot('fin','two',tail=.7);s.card('w','wolf','deepseek');s.card('s','witch','deepseek_2');s.medal('w');v=s.say(7);s.stones('w',.1,4,.14);s.tear('w',v('out'));s.flip('s',v('never',-.3),loud=False);s.light(v('witch'),'night')
