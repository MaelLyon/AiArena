# Game 21: a wolf elects itself mayor by one vote, its own, and that vote is what gives it away. The end leads back to the beginning.
s=Shot('accroche','one',lead=.05,tail=.25);s.card('w','wolf','deepseek',down=True);v=s.say(1);s.medal('w',v('election'));s.stones('w',v('own',-.15),1)
s=Shot('rival','two',tail=.15);s.card('w','wolf','deepseek',down=True);s.card('d','doctor','gpt_old',down=True,enter='right');v=s.say(2);s.focus('d',v('tells'),1.15)
s=Shot('campagne','one','warm',tail=.25);s.card('d','doctor','gpt_old',down=True);v=s.say(30,'d');s.flip('d',v('doctor',-.25))
s=Shot('election','two',tail=.5);s.card('w','wolf','deepseek',down=True);s.card('d','doctor','gpt_old');v=s.say(3);s.stones('d',.1,2,.25);s.stones('w',v('deepseek'),2,.2);s.stones('w',v('own',-.2),1);s.medal('w',v('mayor'))
s=Shot('question','duo',tail=.15);s.card('a','back','anthropic',enter='down');s.card('w','wolf','deepseek',tag='seal',down=True);s.medal('w');v=s.say(57,'a');s.fear('w',v.end-.4)
s=Shot('reponse','one',tail=.35);s.card('w','wolf','deepseek',down=True);s.medal('w');s.say(62,'w');s.say('62b','w')
s=Shot('volonte','one',tail=.45);s.card('w','wolf','deepseek',down=True);s.medal('w');v=s.say(4);s.stones('w',v('four',-.15),4,.24);s.fear('w',v('all'))
s=Shot('loup','one','day',tail=.12);s.card('w','wolf','deepseek',down=True,stones=4);s.medal('w');v=s.say(5);s.flip('w',v('werewolf',-.45));s.light(v('werewolf'),'red');s.tear('w',v('lost'));s.light(v('lost'),'day')
