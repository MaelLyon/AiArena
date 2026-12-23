# Game 18, the rumour: a power that nobody claimed.
H='mistral:the accused';A='mistral:a player';F='mistral:the accuser'
s=Shot('accroche','one',lead=.05,tail=.35);s.card('h','back',H,col='olive');s.say(1)
s=Shot('pouvoir','duo',tail=.2);s.card('s','seer',None);s.card('h','back',H,tag='seal',col='olive');s.say(2)
s=Shot('invente','duo',tail=.3);s.card('i','back',A);s.card('h','back',H,tag='seal',col='olive');s.say(264,'i')
s=Shot('jamais','one','cold',tail=.35);s.card('h','back',H,col='olive');s.say(3);s.say(276,'h')
s=Shot('croit','oud',tail=.4);s.card('f','back',F,col='rust');s.card('h','back',H,tag='seal',col='olive');s.say(4);s.say(295,'f')
s=Shot('vraie','one','warm',tail=.4);s.card('v','seer','gemini',down=True);v=s.say(6);w=s.say(299,'v');s.flip('v',w.t-.2)
s=Shot('dehors','one',tail=.35);s.card('f','hunter',F,down=True,col='rust');v=s.say(5);s.stones('f',v('votes',-.1),7,.1);s.flip('f',v('before',-.1),loud=False);s.tear('f',v.end+.05)
s=Shot('cible','duo','cold',tail=.35);s.card('f','hunter',F,torn=True,col='rust');s.card('h','back',H,tag='seal',col='olive');s.say(7)
s=Shot('tir','one',tail=.6);s.card('h','wolf',H,down=True,col='olive');v=s.say(8);s.flip('h',v('werewolf',-.4));s.light(v('werewolf'),'red');s.arrow('h',v('right',-.1));s.tear('h',v('completely',-.05))
