using Neuralife.Rehab;
static partial class Check
{
    public static void M07()
    {
        int calls=0;
        foreach(var k in new[]{"hold hold away hold","hold hold hold hold hold hold grid","scan","choose","hold hold hold hold hold hold confirm undo","hold hold hold hold hold hold loss"})
        {
            var n=Run(new SpeechBoard{LocalVoice=p=>{calls++;return true;}},k+" speak");
            Is(calls==0 && n.Spoken==0,"unconfirmed "+k);
        }
        foreach(var layout in new[]{"","grid "})
        foreach(var path in new[]{"scan choose ","hold hold hold hold hold hold "})
        {
            var b=Run(new SpeechBoard{LocalVoice=p=>true},layout+path+"confirm confirm speak speak");
            Is(b.Spoken==1 && b.Done && !b.Json("s",1).Contains("休息"),"one private submission");
        }
        var board=new SpeechBoard();
        Is(board.Hit(400,100)<0 && board.Hit(200,100)==0,"gutter");
        for(int i=0;i<=4;i++) board.Gaze(0,i*100,true,"eye");
        board.Gaze(0,500,false,"eye");board.Gaze(0,600,true,"eye");
        Is(board.Gate.Candidate<0,"blink");
        board.Gaze(0,1200,true,"eye"); Is(board.Gate.Candidate<0,"stale");
        for(int t=1300;t<2000;t+=100) board.Gaze(0,t,true,"eye");
        Is(board.Gate.Consume()==0,"dwell");
        for(int t=2000;t<2900;t+=100) board.Gaze(0,t,true,"eye");
        Is(board.Gate.Consume()==-1,"long hold");
        Is(Run(new SpeechBoard(),"hold hold hold hold hold hold font font confirm speak").Selected<0,"stale fixation");
    }
}
