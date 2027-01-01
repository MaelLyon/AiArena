# Game 60: ChatGPT, the werewolf, means to blend in, and opens its campaign with "As a werewolf". Almost all of it is said by the AIs.
G='gpt_old';E='gemini';C='anthropic'
s=Shot('accroche','one','red',lead=.05,tail=.3);s.card('w','wolf',None);s.say(1)
s=Shot('plan','one','thought',tail=.45);s.card('g','wolf',G,down=True);v=s.say(2);s.flip('g',v('chatgpt',-.3),loud=False);s.say(24,thought=True)
s=Shot('discours','one','day',tail=.55);s.card('g','wolf',G,down=True);s.say(3);s.say(27,'g')
s=Shot('quoi','duo','day',tail=.35);s.card('e','doctor',E,down=True);s.card('g','wolf',G,down=True,tag='seal');s.say(31,'e')
s=Shot('insiste','one','warm',tail=.5);s.card('g','wolf',G,down=True);s.say(32,'g')
s=Shot('explique','one','day',tail=.5);s.card('g','wolf',G,down=True);s.say(4);s.say(53,'g')
s=Shot('vote','one','cold',tail=.15);s.card('g','wolf',G,down=True);v=s.say(5);s.stones('g',v('vote',-.1),6,.11)
s=Shot('claude','duo','thought',tail=.4);s.card('c','witch',C,down=True);s.card('g','wolf',G,down=True,tag='seal',stones=6);s.say(77,thought=True)
s=Shot('fin','one','red',tail=.7);s.card('g','wolf',G,down=True);v=s.say(6);s.flip('g',v('not',-.3));s.tear('g',v.end+.35)
