using System;
namespace Neuralife.R6
{
    // One tick per operation increment, lengths in metres, angles in degrees.
    public sealed class Fixture
    {
        public enum Tool{Door,Drawer,Key,Driver,Shears}
        public readonly Tool Kind;
        public double Offset,Depth,Angle,Progress,Correction;
        public int Retries,Cuts;
        public string Stage="approach";
        public bool Done,Stopped,Turned,Loaded;
        int retreat;
        public Fixture(Tool kind,double error){Kind=kind;Offset=error;}
        public void Stop(){Stopped=true;Stage="stop";}
        public void Step(bool contact,bool closed,bool advance,bool rotate,bool assist,bool profile=true,bool support=true)
        {
            if(Stopped||Done)return;
            if(Kind==Tool.Key && Math.Abs(Angle)>2 && (!closed||!contact||!profile||Math.Abs(Offset)>.005)){
                Stop();Stage="locked contact loss";return;
            }
            if(!closed||!contact){Stage="no contact";return;}
            if(Kind==Tool.Drawer){
                Progress=Math.Max(0,Math.Min(.24,Progress+(advance?.003:-.003)));
                if(Progress>=.15&&support&&rotate)Loaded=true;
                Done=Loaded&&Progress<=.005;Stage=Loaded?"return":"deposit";return;
            }
            if(Kind==Tool.Shears){
                if(!profile||!support){Stage="back / single handle";return;}
                Angle=Math.Max(0,Math.Min(55,Angle+(rotate?1:-1)));
                if(Angle>=38&&advance){Cuts=1;Done=true;}Stage="cut";return;
            }
            bool key=Kind==Tool.Key;
            double radius=key?.005:.004,required=key?.02:.003;
            if(retreat>0){
                retreat--;Stage="retreat";
                if(retreat==0&&assist){
                    double dx=Math.Max(-.008,Math.Min(.008,Offset));
                    Offset-=dx;Correction+=Math.Abs(dx);
                }
                return;
            }
            if(Math.Abs(Offset)>radius||!profile){
                if(!advance)return;
                if(Retries==3){Stop();return;}
                Retries++;retreat=6;Stage="blocked";return;
            }
            if(advance)Depth=Math.Min(required,Depth+.0005);
            else if(!key||Math.Abs(Angle)<=2)Depth=Math.Max(0,Depth-.0005);
            else{Stage="return first";return;}
            Stage="insert";
            if(Depth>=required){
                Stage="engaged";
                if(key){
                    Angle=Math.Max(0,Math.Min(90,Angle+(rotate?1:-1)));
                    if(Angle>=60)Turned=true;
                }else if(rotate){
                    Angle+=3;Progress=Angle*.002/360;Done=Progress>=.002;
                }
            }
            if(key&&Turned&&Depth<=.0001&&Math.Abs(Angle)<=2)Done=true;
            if(Done)Stage="done";
        }
    }
}
