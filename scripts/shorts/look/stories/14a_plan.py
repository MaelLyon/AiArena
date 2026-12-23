# Game 14, "own goals": six Geminis, one wolf, and a village that eliminates its own Seer, Doctor, and a villager.
R=[('seer','S'),('doctor','D'),('hunter','H'),('villager','K'),('villager','C'),('wolf','W')]
W=dict(S=None,D='teal',H='plum',K='olive',C='openai',W='rust')   # six Geminis: a wax each
def table(s,gone=(),up=(),**k):
    for f,i in R:s.card(i,'cupid' if i=='C' else f,'gemini',col=W[i],tag='seal',down=i not in up and i not in gone,torn=i in gone,**k)
    s.medal('H')
s=Shot('accroche','six',lead=.05,tail=.35);table(s);v=s.say(1);s.flip('W',v('werewolf',-.4));s.light(v('werewolf'),'red')
s=Shot('vote','six',tail=.25);table(s,up='W');v=s.say(2);s.stones('S',v('vote',-.1),5,.1)
s=Shot('voyante','one','cold',tail=.5);s.card('S','seer','gemini',down=True,stones=5);v=s.say(3);s.flip('S',v('seer',-.45));s.tear('S',v('the only',-.3))
s=Shot('indice','two',tail=.25);s.card('S','seer','gemini',torn=True,tag='seal');s.card('D','doctor','gemini',down=True,col=W['D']);v=s.say(4);s.stones('D',v('against'),1);s.fear('D',v('clue'))
s=Shot('maire','one','warm',tail=.15);s.card('H','hunter','gemini',down=True,enter='down',col=W['H']);s.medal('H');s.say(472,'H')
s=Shot('loup','one',tail=.2);s.card('W','wolf','gemini',down=True,enter='down',col=W['W']);v=s.say(474,'W');w=s.say(5,gap=.2);s.flip('W',w('wolf',-.45));s.light(w('wolf'),'red')
s=Shot('docteur','one','cold',tail=.5);s.card('D','doctor','gemini',down=True,stones=5,col=W['D']);v=s.say(6);s.flip('D',v('doctor',-.45));s.tear('D',v.end+.1)
s=Shot('chasseur','duo','night',tail=.25);s.card('H','hunter','gemini',down=True,col=W['H']);s.medal('H');s.card('W','wolf',None,x=-.35,y=8.4,size=.74);v=s.say(7);s.move('W',v('kills',-.3),y=1.9,d=.35,hop=.5);s.flip('H',v('hunter',-.35));s.fear('H',v('kills'),v('hunter'));s.move('W',v('shoots',-.5),y=10.5);s.tear('H',v('dying'))
s=Shot('dernier','one','thought',tail=.15);s.card('H','hunter','gemini',torn=True,col=W['H']);s.say(494,thought=True)
s=Shot('tir','one',tail=.6);s.card('K','villager','gemini',down=True,col=W['K']);v=s.say(8,gap=0);s.now=v.end;s.arrow('K',.22);s.flip('K',v('villager',-.1));s.light(v.end,'cold')
s=Shot('fin','six','red',tail=.8);table(s,gone='SDHK',up='W');s.medals.clear();v=s.say(9)
