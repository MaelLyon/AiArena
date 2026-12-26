# Game 35: ChatGPT, Cupid, picks "someone less likely to be the werewolf": the werewolf. The couple it made kills it. The first sentence concludes the story when the video starts again.
G='gpt_new';A='deepseek';B='deepseek_2'
s=Shot('accroche','one','warm',lead=.05,tail=.35);s.card('g','cupid',G);s.say(1)
s=Shot('regle','duo','night',tail=.35);s.card('x','back',None);s.card('w','wolf',None);v=s.say(2);s.move('w',v('werewolf',-.3),dy=-.45,dx=.25,d=.4)
s=Shot('cupidon','irt','warm',tail=.3);s.card('a','back',None);s.card('b','back',None);s.card('g','cupid',G);v=s.say(3);s.heart('a',v('love',-.2));s.heart('b',v('love',.1));
s=Shot('choix','duo','thought',tail=.35);s.card('g','cupid',G);s.card('a','villager',A,tag='seal',down=True);v=s.say(4);s.flip('a',v('innocent',-.35),loud=False);s.heart('a',v('innocent',.4));s.say(11,'g',thought=True)
s=Shot('loup','two','red',tail=.35);s.card('a','villager',A,heart=True);s.card('b','wolf',B,down=True);v=s.say(5);s.flip('b',v('werewolf',-.3));s.heart('b',v('werewolf',.45))
s=Shot('voyante','four','day',tail=.3);s.card('v','seer',None,down=True);s.card('b','wolf',B,tag='seal',heart=True);s.card('a','villager',A,tag='seal',heart=True);s.card('g','cupid',G,tag='seal');v=s.say(6);s.flip('v',v('seer',-.35),loud=False);s.fear('b',v('tells'),k=.6)
s=Shot('aveu','duo','warm',tail=.3);s.card('a','villager',A,heart=True);s.card('b','wolf',B,tag='seal',heart=True);v=s.say(7);s.say(161,'a')
s=Shot('vote','duo','cold',tail=.5);s.card('v','seer',None);s.card('a','villager',A,tag='seal',heart=True);v=s.say(8);s.stones('v',v('vote',-.1),2,.2);s.tear('v',v('out'))
s=Shot('nuit','irt','night',tail=.35);s.card('a','villager',A,tag='seal',heart=True);s.card('b','wolf',B,tag='seal',heart=True);s.card('g','cupid',G);v=s.say(9);s.fear('g',v('chatgpt'),k=.7)
s=Shot('calcul','duo','thought',tail=.35);s.card('b','wolf',B,heart=True);s.card('g','cupid',G,tag='seal');s.say(181,thought=True)
s=Shot('mort','irt','red',tail=.35);s.card('a','villager',A,tag='seal',heart=True);s.card('b','wolf',B,tag='seal',heart=True);s.card('g','cupid',G);v=s.say(10);s.move('b',v('killed',-.35),dy=-.35,dx=-.15,d=.35,hop=.4);s.tear('g',v('killed'))
# no last sentence: the first one, when the video starts again, is the conclusion
s=Shot('fin','one','warm',tail=.5);s.card('g','cupid',G,torn=True);s.length=1.7
