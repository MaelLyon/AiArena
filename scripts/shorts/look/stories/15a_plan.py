# Game 15: the Doctor tells the wolf it was attacked, and the wolf believes it. No AI name is said: both are Mistrals.
D='mistral:the Doctor';L='mistral:the wolf'
s=Shot('accroche','one','red',lead=.05,tail=.35);s.card('w','wolf',L);s.say(1)
s=Shot('regle','two','night',tail=.35);s.card('w','wolf',None);s.card('d','doctor',None);v=s.say(2);s.focus('d',v('doctor',-.3),1.05)
s=Shot('protege','duo','night',tail=.35);s.card('d','doctor',D,col='olive');s.card('w','wolf',L,tag='seal',down=True);v=s.say(3);s.move('d',v('protects'),dy=.5,dx=-.3,d=.6);s.flip('w',v('werewolf',-.4));s.light(v('werewolf'),'red')
s=Shot('matin','two','warm',tail=.2);s.card('d','doctor',D,col='olive');s.card('w','wolf',L,down=True);s.say(4)
s=Shot('dit','duo','warm',tail=.3);s.card('d','doctor',D,col='olive');s.card('w','wolf',L,tag='seal',down=True);s.say(90,'d')
s=Shot('faux','one','red',tail=.15);s.card('w','wolf',L);s.say(5)
s=Shot('croit','one','thought',tail=.45);s.card('w','wolf',L);s.say(92,thought=True);v=s.say(6,gap=.3);s.light(v.t,'red')
s=Shot('victime','one','warm',tail=.25);s.card('w','wolf',L,down=True);s.say(101,'w')
s=Shot('vote','two',tail=.7);s.card('d','doctor',D,down=True,col='olive');s.card('w','wolf',L,down=True);v=s.say(7);s.stones('d',v('vote',-.1),4,.14);s.flip('d',v('doctor',-.35));s.tear('d',v.end+.15)
s=Shot('fin','one','red',tail=.6);s.card('w','wolf',L);s.say(8)
