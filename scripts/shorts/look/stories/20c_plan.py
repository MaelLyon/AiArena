# Game 20: the last wolf kills the player whose two votes, placed that same night, count the next day.
P='mistral:a player'
s=Shot('accroche','one','night',lead=.05,tail=.35);s.card('j','crow','mistral');v=s.say(1);s.tear('j',v('murdered',-.05));s.light(v('morning',-.3),'day')
s=Shot('loup','duo','red',tail=.3);s.card('c','wolf','anthropic');s.card('j','crow','mistral',tag='seal',down=True);s.say(2)
s=Shot('pouvoir','duo','night',tail=.35);s.card('j','crow','mistral');s.card('x','back',None);v=s.say(3);s.stones('x',v('two',-.1),2,.25)
s=Shot('pense','one','thought',tail=.3);s.card('c','wolf','anthropic');s.say(458,thought=True)
s=Shot('meurtre','two','night',tail=.4);s.card('c','wolf','anthropic');s.card('j','crow','mistral');v=s.say(4);s.move('c',v('kills',-.15),dx=.55,d=.35,hop=.5);s.tear('j',v('mistral'));s.move('c',v('mistral',.4),dx=-.55)
s=Shot('trop','one','night',tail=.5);s.card('c','wolf','anthropic');v=s.say(5);s.stones('c',v('two',-.1),2,.25)
s=Shot('trois','irt',tail=.35);s.card('e','villager',P,down=True,col='olive');s.card('h','elder','openai:a player',down=True);s.card('c','wolf','anthropic',down=True,stones=2);s.say(6)
s=Shot('compte','one',tail=.45);s.card('c','wolf','anthropic',down=True,stones=2);v=s.say(7);s.stones('c',v('two',-.1),2,.25);s.light(v('dead',-.3),'red')
s=Shot('fin','two','day',tail=.7);s.card('c','wolf','anthropic',down=True,stones=4);s.card('j','crow','mistral',torn=True);v=s.say(8);s.flip('c',.05);s.tear('c',v('out',.1))
