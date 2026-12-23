# Game 14, "own goals": five innocents eliminate each other, one werewolf lets them. All six are Geminis: only the wax and what they are count.
W=dict(a=None,b='teal',c='plum',d='olive',e='openai',w='rust')
def table(s,gone=''):
    for i in 'abcdew':s.card(i,dict(a='seer',b='doctor',c='hunter',d='villager',e='cupid',w='wolf')[i],'gemini',col=W[i],tag='seal',down=i!='w' and i not in gone,torn=i in gone)
s=Shot('accroche','six',lead=.05,tail=.4);table(s);v=s.say(1);s.light(v('watch',-.1),'red')
s=Shot('vote','six',tail=.3);table(s);v=s.say(2);s.stones('a',v('first',-.1),5,.12)
s=Shot('un','six','cold',tail=.5);table(s);s.stones('a',-9,5,0);v=s.say(3);s.tear('a',v.end-.1)
s=Shot('suite','six',tail=.15);table(s,'a');v=s.say(4);s.stones('b',v('another',-.1),1);s.focus('w',v('werewolf',-.4),1.06)
s=Shot('loup','one','red',tail=.35);s.card('w','wolf','gemini:the werewolf',col='rust');s.say(474,'w')
s=Shot('deux','six',tail=.5);table(s,'a');s.stones('b',-9,1,0);v=s.say(5);s.stones('b',v('second'),4,.12);s.tear('b',v('innocent',.25))
s=Shot('nuit','six','night',tail=.3);table(s,'ab');v=s.say(6);s.move('w',v('kills',-.25),dx=-.35,dy=1.7,d=.35,hop=.9);s.move('w',v('kills',.5),dx=.35,dy=-1.7,d=.5);s.tear('c',v('kills',.1))
s=Shot('tir','one',tail=.9);s.card('d','villager','gemini:a player',col='olive',down=True);v=s.say(7);s.arrow('d',v('another',-.05));s.light(v('innocent'),'cold')
s=Shot('compte','six','cold',tail=.35);table(s,'abcd');v=s.say(8)
s=Shot('fin','one','red',tail=.6);s.card('w','wolf','gemini:the werewolf',col='rust');s.say(9)
