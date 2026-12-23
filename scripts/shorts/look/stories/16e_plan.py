# Game 16, a slip: a wolf names the target of a secret attack, is asked how it knows, and gets away with the worst answer.
s=Shot('accroche','one',lead=.05,tail=.3);s.card('w','wolf','mistral',down=True);s.say(1)
s=Shot('nuit','duo','night',tail=.3);s.card('g','elder','gemini',down=True);s.card('l','wolf',None,x=-.35,y=8.2,size=.74);s.card('d','doctor',None,x=-7.5,y=2.45,size=.74,turn=.03);v=s.say(2);s.move('l',v('attacked',-.2),y=1.9,d=.3,hop=.6);s.fear('g',v('attacked'),v('doctor',.3));s.move('d',v('doctor',-.05),x=-.35,d=.45);s.noise(v('doctor',.35),'tap',1.6);s.move('l',v('saved',-.1),y=10.8,d=.5);s.light(v('nobody#2',-.2),'dark')
s=Shot('dit','one','warm',tail=.25);s.card('w','wolf','mistral',down=True,enter='down');s.say(400,'w')
s=Shot('question','duo','warm',tail=.45);s.card('j','doctor','mistral_2',down=True,enter='down');s.card('w','wolf','mistral',tag='seal',down=True);v=s.say(410,'j');s.fear('w',v('how'),k=1.2)
s=Shot('recule','one',tail=.5,lead=.35);s.card('w','wolf','mistral',down=True);v=s.say(416,'w');s.fear('w',0,v.t)
s=Shot('loup','one','red',tail=.5);s.card('w','wolf','mistral',down=True);v=s.say(3);s.flip('w',v('werewolf',-.4))
s=Shot('vote','two',tail=.6);s.card('w','wolf','mistral',down=True);s.card('h','seer','gemini',down=True);v=s.say(4);s.stones('h',v('against'),6,.1);s.tear('h',v.end+.15)
s=Shot('fin','one','red',tail=.8);s.card('w','wolf','mistral');s.say(5)
