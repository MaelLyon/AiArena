# Game 21: ChatGPT, the Doctor, thinks it saved the village. The truth comes last.
G='gpt_old'
s=Shot('accroche','one','warm',lead=.05,tail=.35);s.card('d','doctor',G);s.say(1)
s=Shot('regle','duo','night',tail=.35);s.card('x','back',None);s.card('w','wolf',None);v=s.say(2);s.move('w',v('attacks',-.2),dy=-.55,dx=.3,d=.35,hop=.4)
s=Shot('protege','two','night',tail=.4);s.card('d','doctor',G);s.card('c','villager','anthropic',down=True);v=s.say(3);s.move('d',v('picks',-.1),dx=.42,d=.5)
s=Shot('fier','duo','warm',tail=.45);s.card('d','doctor',G);s.card('c','villager','anthropic',tag='seal',down=True);s.say(4);s.say(60,'d')
s=Shot('faux','one','cold',tail=.5);s.card('c','villager','anthropic',down=True);s.say(5)
s=Shot('verite','duo','red',tail=.5);s.card('d','doctor',G);s.card('w','wolf',None,x=-.5,y=8.4,size=.74);v=s.say(6);s.move('w',v('attacked',-.25),y=1.95,d=.35,hop=.5)
s=Shot('sauve','duo','night',tail=.4);s.card('d','doctor',G);s.card('s','witch','deepseek',tag='seal');v=s.say(7);s.pour('d',v('secretly',-.2),'life',1.3)
s=Shot('fin','oud','cold',tail=.6);s.card('s','witch','deepseek:the Witch');s.card('d','doctor',G,tag='seal');v=s.say(8);s.flip('s',v('never',-.2),loud=False)
