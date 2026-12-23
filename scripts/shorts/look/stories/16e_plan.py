# Game 16, a slip: a wolf names the target of a secret attack and gets away with it.
s=Shot('accroche','one','red',lead=.05,tail=.35);s.card('w','wolf','mistral');s.say(1)
s=Shot('nuit','duo','night',tail=.3);s.card('g','elder','gemini',down=True);s.card('l','wolf',None,x=-.5,y=8.2,size=.74);s.card('d','doctor',None,x=-7.5,y=2.45,size=.74,turn=.03);v=s.say(2);s.move('l',v('attacked',-.2),y=1.95,d=.3,hop=.6);s.move('l',v('saved',-.4),y=10.8,d=.5);s.move('d',v('saved',-.05),x=-.45,d=.5);s.light(v('village',-.2),'warm');s.move('d',v('village',-.2),x=-7.5,d=.6)
s=Shot('dit','one','warm',tail=.45);s.card('w','wolf','mistral',down=True);s.say(3);s.say(400,'w',gap=.15)
s=Shot('question','duo','warm',tail=.4);s.card('j','doctor','mistral:another player',down=True,col='olive');s.card('w','wolf','mistral',tag='seal',down=True);s.say(4);s.say(410,'j',gap=.15)
s=Shot('excuse','one',tail=.6,lead=.3);s.card('w','wolf','mistral',down=True);s.say(5);s.say(416,'w',gap=.25)
s=Shot('vote','two',tail=.45);s.card('w','wolf','mistral',down=True);s.card('h','seer','gemini:another player',down=True,col='teal');v=s.say(6);s.stones('h',v('somebody',-.2),6,.09);s.tear('h',v.end+.05)
s=Shot('victime','one','cold',tail=.55);s.card('g','elder','gemini',down=True);v=s.say(7);s.stones('g',v('gemini',-.1),4,.12);s.tear('g',v('victim'))
s=Shot('fin','one','red',tail=.7);s.card('w','wolf','mistral');s.say(8)
