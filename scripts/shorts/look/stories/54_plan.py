# Game 54: a werewolf says "I am the Crow" in front of the real Crow, who answers with a worse lie and is voted out.
W='gemini:the werewolf';C='gemini:the Crow'
s=Shot('accroche','two','red',lead=.05,tail=.3);s.card('w','wolf',W,col='teal',down=True);s.card('c','crow',C,down=True);s.say(1)
s=Shot('loup','one','night',tail=.3);s.card('w','wolf',W,col='teal',down=True);v=s.say(2);s.flip('w',v('werewolf',-.35),loud=False)
s=Shot('corbeau','one','day',tail=.3);s.card('c','crow',C,down=True);v=s.say(3);s.flip('c',v('crow',-.35),loud=False)
s=Shot('vol','duo','day',tail=.55);s.card('w','wolf',W,col='teal');s.card('c','crow',C,tag='seal');s.say(4);s.say(119,'w')
s=Shot('vrai','duo','thought',tail=.4);s.card('c','crow',C);s.card('w','wolf',W,col='teal',tag='seal');s.say(5);s.say(120,thought=True)
s=Shot('dit','one','warm',tail=.5);s.card('c','crow',C);s.say(6);s.say(121,'c')
s=Shot('hier','two','day',tail=.3);s.card('v','villager','gpt_old',torn=True);s.card('m','doctor','mistral');s.say(7)
s=Shot('impossible','duo','warm',tail=.4);s.card('m','doctor','mistral');s.card('c','crow',C,tag='seal');s.say(125,'m')
s=Shot('fin','two','cold',tail=.6);s.card('w','wolf',W,col='teal');s.card('c','crow',C);v=s.say(8);e=s.stones('c',v('vote',-.1),4,.12);s.tear('c',max(e+.1,v('crow',.1)))
