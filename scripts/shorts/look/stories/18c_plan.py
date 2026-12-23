# Game 18, "the rumour": one Mistral makes up that another one claimed to be the Seer; three others repeat it.
H='mistral'
s=Shot('accroche','one',lead=.05,tail=.2);s.card('i','back','mistral_2');v=s.say(1);s.fear('i',v('nobody'),k=.6)
s=Shot('invente','duo',tail=.15);s.card('i','back','mistral_2');s.card('h','back',H,tag='seal');v=s.say(264,'i');s.fear('h',v('seer'))
s=Shot('jamais','one','cold',tail=.35);s.card('h','back',H);s.say(2)
s=Shot('un','oud',tail=.1);s.card('f','back','mistral_3',enter='down');s.card('h','back',H,tag='seal');s.say(273,'f');s.say(276,'h',gap=.2)
s=Shot('deux','duo',tail=.1);s.card('i','back','mistral_2',enter='down');s.card('h','back',H,tag='seal');s.say(281,'i')
s=Shot('prie','tri',tail=.15);s.card('h','back',H);s.card('i','back','mistral_2');s.card('f','back','mistral_3');w=s.say(294,'h');s.fear('h',w.t);s.move('i',w.t+.5,dy=.35,dx=.15,d=1.2);s.move('f',w.t+.8,dy=.35,dx=-.15,d=1.2)
s=Shot('prouve','oud',tail=.2);s.card('f','back','mistral_3');s.card('h','back',H,tag='seal');s.say(295,'f');s.fear('h',0)
s=Shot('vraie','one','warm',tail=.3);s.card('v','seer','gemini',down=True,enter='up');v=s.say(299,'v');s.flip('v',v.t-.1)
s=Shot('dehors','one',tail=.35);s.card('f','hunter','mistral_3',down=True);v=s.say(3);s.stones('f',v('loudest',-.3),7,.12)
s=Shot('chasseur','one','red',tail=.2);s.card('f','hunter','mistral_3',down=True,stones=7);v=s.say(4);s.flip('f',v('hunter',-.35));s.tear('f',v('dies'))
s=Shot('pense','one','thought',tail=.2);s.card('f','hunter','mistral_3',torn=True);s.say(332,thought=True)
s=Shot('tir','one',tail=.9);s.card('h','wolf',H,down=True);v=s.say(5);s.arrow('h',.25);s.flip('h',v('werewolf',-.45));s.light(v('werewolf'),'red');s.tear('h',v('right',-.25))
