using System;
namespace Neuralife.R6
{
    // Socket-local measurements only. This interlock cannot move the rigid body.
    public sealed class KeyGauge
    {
        public double Angle,Peak,Intrusion,Depth,Radial,Tilt;
        public DPoint Error;
        public bool Inserted,Turned,Returned,Withdrawn;
        public string Sensor="clear";
        public bool Passed=>Inserted&&Turned&&Returned&&Withdrawn;
        double? last;
        public string Read(ContactBody b,double offset,bool profile=true){
            // Port and shaft are both defined in world coordinates. 70 mm bow-to-tip.
            var tip=b.Position+b.Z*.07;
            var d=tip-new DPoint(.07-offset,b.Rest+.08,.09);
            return Sense(d,b.Z,b.Angle,profile,b.Owner!="");
        }
        public string Sense(DPoint tip,DPoint axis,double roll,bool profile=true,bool contact=true){
            if(!tip.Valid||!axis.Valid||!(Math.Abs(roll)<=180)||Math.Abs(axis.Length-1)>1e-5)return Sensor="tracking";
            Error=new DPoint(tip.X,tip.Y,0);Depth=tip.Z;Radial=Math.Sqrt(tip.X*tip.X+tip.Y*tip.Y);
            Tilt=Math.Acos(Math.Max(-1,Math.Min(1,axis.Z)))*180/Math.PI;
            bool valid=contact&&profile&&Radial<=.005+1e-10&&Tilt<=8+1e-9;
            if(Depth>=-1e-8&&(!valid||(!Inserted&&Math.Abs(roll)>5+1e-9))){
                Intrusion=Math.Max(Intrusion,Depth);last=null;return Sensor="blocked";
            }
            if(Depth<.02-1e-8){
                last=null;
                if(Inserted&&!Returned&&Math.Abs(Angle)>2)return Sensor="extraction_lock";
                if(Depth<-.003&&Returned)Withdrawn=true;
                return Sensor=Depth<-.000001?"clear":"mouth";
            }
            Peak=Math.Max(Peak,Depth);
            if(last.HasValue){
                double delta=(roll-last.Value+540)%360-180;
                if(Math.Abs(delta)>12)return Sensor="rotation_jump";
                Angle+=delta;
            }
            last=roll;Inserted=true;
            if(Angle>=60)Turned=true;
            if(Turned&&Math.Abs(Angle)<=2)Returned=true;
            return Sensor="engaged";
        }
    }
}
