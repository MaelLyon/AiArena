# Game 46: Gemini protects the one it loves; Mistral votes that same lover out, and dies of it. Their two thoughts answer each other.
E='gemini';M='mistral'
s=Shot('accroche','two','red',lead=.05,tail=.3);s.card('e','doctor',E,down=True,heart=True);s.card('m','seer',M,down=True,heart=True);s.say(1)
s=Shot('regle','duo','night',tail=.3);s.card('x','back',None);s.card('w','wolf',None);v=s.say(2);s.move('w',v('hides',-.3),dy=-.45,dx=.25,d=.4)
s=Shot('amour','two','warm',tail=.35);s.card('e','doctor',E,down=True);s.card('m','seer',M,down=True);v=s.say(3);s.heart('e',v('love',-.25));s.heart('m',v('love'));s.fear('e',v('dies'),k=.6);s.fear('m',v('dies#2'),k=.6)
s=Shot('docteur','duo','thought',tail=.4);s.card('e','doctor',E,down=True,heart=True);s.card('m','seer',M,down=True,heart=True,tag='seal');v=s.say(4);s.flip('e',v('doctor',-.35),loud=False);s.say(13,thought=True)
s=Shot('annonce','one','day',tail=.35);s.card('e','doctor',E,heart=True);s.say(5);s.say(31,'e');v=s.say(9);s.fear('e',v('nobody'),k=.7)
s=Shot('traitre','duo','thought',tail=.45);s.card('m','seer',M,down=True,heart=True);s.card('e','doctor',E,heart=True,tag='seal');s.say(6);s.say(92,thought=True)
s=Shot('vote','one','cold',tail=.5);s.card('e','doctor',E,heart=True);v=s.say(7);e=s.stones('e',.0,6,.09);s.tear('e',max(e+.1,v('out',-.1)))
s=Shot('fin','two','cold',tail=.6);s.card('e','doctor',E,torn=True,heart=True);s.card('m','seer',M,down=True,heart=True);v=s.say(8);s.fear('m',v('other'));s.tear('m',v('dies#2'))
